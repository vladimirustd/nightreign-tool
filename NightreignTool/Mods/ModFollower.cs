using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NightreignTool.GameData;
using NightreignTool.Utilities;
using NightreignTool.ViewModels;

namespace NightreignTool.Mods;

/// <summary>
/// Follows the game: finds out which mod it has, makes the pack of one that is new or was updated, and says when another pack than the open one is to be used. The window and everything behind it are made for
/// one mod; for another one the program starts anew.
/// </summary>
public sealed class ModFollower : BaseViewModel
{
    private const int SecondLook = 8000; // milliseconds: some DLLs are loaded late

    private CancellationTokenSource? _building;

    /// <summary>me3's records and logs; a folder of their own in tests.</summary>
    public string Home { get; init; } = Me3.Home;

    public Func<Process, ProcessFacts?> Look { get; init; } = ProcessFacts.Of;

    /// <summary>Makes a pack (<see cref="ModLibrary.Make"/>); replaced in tests.</summary>
    public Action<RunningMod, string, Action<double, string>, CancellationToken> Make { get; init; } = (mod, game, progress, cancel) => ModLibrary.Make(mod, game, progress, cancel);

    #region Which one

    /// <summary>The one whose lists are shown.</summary>
    public RunningMod Mod { get; private set; } = new();

    /// <summary>The one in the running game; null: no game runs, or nobody has looked yet.</summary>
    public RunningMod? Running { get; private set; }

    /// <summary>No mod was ever seen and none is being read: the lists are empty.</summary>
    public bool IsNew => Pack.Current.IsEmpty;

    /// <summary>Another pack is ready than the one that is open.</summary>
    public event Action? Changed;

    /// <summary>Opens what was used last. When the tool is new, me3 still knows what was played last: its pack is made at once, so it is there when the game starts.</summary>
    /// <param name="isAgain">The program has just started anew to use another pack.</param>
    public void Start(bool isAgain = false)
    {
        Mod = Recall(SettingsManager.Default.LastMod) ?? Newest() ?? new RunningMod();
        AppPaths.Mod = Mod.Key;
        var file = ModLibrary.PackOf(Mod);
        try
        {
            try
            {
                ModLibrary.TakeNew(Mod.Key);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // somebody still reads the old one: its lists are better than none, and the new one waits until the user starts the tool again
                _isHeld = isAgain;
            }

            if (File.Exists(file)) Pack.Open(file);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or JsonException or UnauthorizedAccessException)
        {
            // damaged, or made by an older tool: it is made anew below, but the program does not start again and again for it
            if (isAgain)
            {
                Note = $"The data of {Mod.Name} could not be opened: {e.Message}";
                return;
            }
        }

        if (GamePlace.Folder != "" && (Mod.IsPlain || Mod.Packages.All(Directory.Exists))) _ = Prepare(Mod);
        Tell();
    }

    /// <summary>The last game that me3 started, when its folders are still there.</summary>
    private RunningMod? Newest()
    {
        var logs = new DirectoryInfo(Path.Combine(Home, "data", "logs"));
        if (!logs.Exists) return null;
        foreach (var log in logs.EnumerateFiles("*.log", SearchOption.AllDirectories).OrderByDescending(f => f.LastWriteTime).Take(40))
            if (Me3.ReadLast(log.FullName) is { } record && record.Packages.Count > 0 && record.Packages.All(Directory.Exists))
                return new RunningMod { Packages = record.Packages, Dlls = record.Dlls, SaveFile = record.SaveFile, Profile = log.Directory!.Name, Online = ModDetector.OnlineOf(record.Dlls), Source = "me3 started it last" };
        return null;
    }

    /// <summary>A game was found. Asks it which mod it has, and soon once more.</summary>
    public async Task See(Process game)
    {
        await Ask(game);
        await Task.Delay(SecondLook);
        if (Running != null) await Ask(game);
    }

    private async Task Ask(Process game)
    {
        if (await Task.Run(() => Look(game)) is not { } facts) return;
        GamePlace.Seen(facts.Exe);
        var mod = await Task.Run(() => ModDetector.Find(facts, Home, SettingsManager.Default.ModFolder));
        var isKnown = Running is { } before && before.Packages.SequenceEqual(mod.Packages) && before.Online == mod.Online;
        Running = mod;
        if (isKnown) return;
        if (mod.Key == Mod.Key) Mod = mod;
        Tell();
        // a mod whose folder is not known would show the plain game's things as its own
        if (mod is { IsPlain: true, IsGuess: true, Online: not OnlinePart.OwnSession }) return;
        await Prepare(mod);
    }

    /// <summary>The game has ended.</summary>
    public void Gone()
    {
        Running = null;
        Tell();
    }

    /// <summary>The user says himself where the mod lies; "": the tool finds it.</summary>
    public async Task Choose(string folder)
    {
        SettingsManager.Default.ModFolder = folder;
        SettingsManager.Default.Save();
        var mod = folder != "" ? new RunningMod { Packages = [folder], Source = "Its folder was chosen in Settings", Online = Running?.Online ?? OnlinePart.None, SaveFile = Running?.SaveFile ?? "" } : Newest() ?? new RunningMod();
        Tell();
        await Prepare(mod);
    }

    #endregion

    #region Its pack

    private double _progress;
    public double Progress { get => _progress; private set => SetProperty(ref _progress, value); }

    private bool _isBuilding;
    public bool IsBuilding { get => _isBuilding; private set => SetProperty(ref _isBuilding, value); }

    private string _note = "";
    /// <summary>What goes on, or what went wrong; "": nothing to say.</summary>
    public string Note { get => _note; private set { if (SetProperty(ref _note, value)) Tell(); } }

    /// <summary>The mod whose pack is ready while the window still shows another one.</summary>
    public RunningMod? Next { get; private set; }

    /// <summary>Sees to it that the mod's pack is there and fits its files.</summary>
    /// <param name="anew">Also when it does.</param>
    public async Task Prepare(RunningMod mod, bool anew = false)
    {
        var game = GamePlace.Folder;
        if (game == "")
        {
            Note = "The game was not found. Start it once while this tool runs.";
            return;
        }

        try
        {
            if (!anew && await Task.Run(() => ModLibrary.IsReady(mod, game)))
            {
                Remember(mod);
                Note = "";
                if (mod.Key != AppPaths.Mod || Pack.Current.IsEmpty || ModLibrary.HasNew(mod.Key)) Offer(mod);
                return;
            }

            if (IsBuilding && Next == null && _wanted?.Key == mod.Key && !anew) return; // it is being made
            _wanted = mod;
            _building?.Cancel();
            var cancel = _building = new CancellationTokenSource();
            IsBuilding = true;
            var progress = new Progress<(double Share, string Text)>(p =>
            {
                if (cancel.IsCancellationRequested || !IsBuilding) return;
                Progress = p.Share * 100;
                Note = $"Getting to know {mod.Name}: {p.Text}";
            });
            // the game comes first: this may take a little longer
            await Task.Factory.StartNew(() =>
            {
                Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                Make(mod, game, (p, t) => ((IProgress<(double, string)>)progress).Report((p, t)), cancel.Token);
            }, cancel.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            if (cancel.IsCancellationRequested) return;
            IsBuilding = false;
            Remember(mod);
            Note = "";
            Offer(mod);
        }
        catch (OperationCanceledException)
        {
            // another mod is wanted
        }
        catch (Exception e) // whatever is wrong with a mod's files: nobody waits for lists that never come
        {
            if (_wanted != mod) return; // it is about one that nobody waits for any more
            IsBuilding = false;
            Note = $"The files of {mod.Name} could not be read: {(e as AggregateException)?.InnerException?.Message ?? e.Message}";
        }
    }

    private RunningMod? _wanted;
    private bool _isHeld; // a start of its own could not put the new pack in its place: another would not either

    private void Offer(RunningMod mod)
    {
        Next = mod;
        Tell();
        if (!_isHeld) Changed?.Invoke();
    }

    #endregion

    #region What is kept of a mod

    private const string KeptFile = "mod.json";

    private sealed record Kept(string[] Packages, string[] Dlls, string SaveFile, string Profile, OnlinePart Online);

    private static void Remember(RunningMod mod)
    {
        var folder = AppPaths.FolderOf(mod.Key);
        Directory.CreateDirectory(folder);
        AppPaths.Save(Path.Combine("mods", mod.Key, KeptFile), JsonSerializer.Serialize(new Kept([.. mod.Packages], [.. mod.Dlls], mod.SaveFile, mod.Profile, mod.Online)));
        if (SettingsManager.Default.LastMod == mod.Key) return;
        SettingsManager.Default.LastMod = mod.Key;
        SettingsManager.Default.Save();
    }

    private static RunningMod? Recall(string key)
    {
        try
        {
            if (key == "" || AppPaths.Load(Path.Combine("mods", key, KeptFile)) is not { } json || JsonSerializer.Deserialize<Kept>(json) is not { } kept) return null;
            var mod = new RunningMod { Packages = kept.Packages, Dlls = kept.Dlls, SaveFile = kept.SaveFile, Profile = kept.Profile, Online = kept.Online, Source = "It ran last" };
            return mod.Key == key ? mod : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    #endregion

    #region Starting it

    /// <summary>The me3 profiles that start this mod.</summary>
    public IReadOnlyList<string> Launchers => Me3.ProfilesOf(Home, Mod.MainPackage, Mod.Profile);

    public string Launcher
    {
        get
        {
            var all = Launchers;
            return all.FirstOrDefault(l => l.Equals(SettingsManager.Default.Launcher, StringComparison.OrdinalIgnoreCase)) ?? all.FirstOrDefault() ?? "";
        }
        set
        {
            if (value == "" || value == SettingsManager.Default.Launcher) return;
            SettingsManager.Default.Launcher = value;
            SettingsManager.Default.Save();
            OnPropertyChanged();
        }
    }

    /// <summary>Starts the mod the way a double click on its launcher does. "" when it worked.</summary>
    public string Launch()
    {
        var file = Launcher;
        if (file == "") return "No launcher of this mod was found. Start it as you always do: the tool finds the game by itself.";
        try
        {
            Process.Start(new ProcessStartInfo(file) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(file)! })?.Dispose();
            return "";
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            return $"Windows could not open {Path.GetFileName(file)}: {e.Message}";
        }
    }

    #endregion

    /// <summary>For the page and the window: whatever they show of it may have changed.</summary>
    public event Action? Told;
    private void Tell() => Told?.Invoke();
}
