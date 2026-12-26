using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using NightreignTool.Core;
using NightreignTool.Enums;
using NightreignTool.Features;
using NightreignTool.GameData;
using NightreignTool.Interfaces;
using NightreignTool.Mods;
using NightreignTool.Utilities;

namespace NightreignTool.ViewModels;

public sealed class SettingsViewModel : BaseViewModel
{
    private readonly ISettingsService _game;
    private readonly HotkeyManager _hotkeys;
    private bool _isAttached;
    private static SettingsManager Kept => SettingsManager.Default;

    public SettingsViewModel(ISettingsService game, HotkeyManager hotkeys, IStateService states, ModFollower mods)
    {
        _game = game;
        _hotkeys = hotkeys;
        Mods = mods;
        mods.Told += TellOfMod;
        states.Subscribe(State.Attached, () =>
        {
            _isAttached = true;
            if (IsNoLogoEnabled) _game.ToggleNoLogo(true);
            if (IsNoQuitMessageEnabled) _game.ToggleQuitMessage(true);
            if (IsCrashGuardOn) Guard();
        });
        states.Subscribe(State.Detached, () => _isAttached = false);
        ClearHotkeysCommand = new DelegateCommand(() =>
        {
            if (!MsgBox.ShowYesNo("Remove the hotkey of every function?", "Clear hotkeys")) return;
            _hotkeys.ClearAll();
            Functions?.Refresh();
        });
        ChooseFolderCommand = new DelegateCommand(ChooseFolder);
        ForgetFolderCommand = new DelegateCommand(() => _ = Mods.Choose(""));
        RebuildCommand = new DelegateCommand(() => _ = Mods.Prepare(Shown, true));
        OpenDataCommand = new DelegateCommand(() => System.Diagnostics.Process.Start("explorer.exe", $"\"{AppPaths.Data}\"")?.Dispose());
    }

    public ICommand ClearHotkeysCommand { get; }
    public ICommand ChooseFolderCommand { get; }
    public ICommand ForgetFolderCommand { get; }
    public ICommand RebuildCommand { get; }
    public ICommand OpenDataCommand { get; }

    #region Tool and game

    private bool Keep(bool changed)
    {
        if (changed) Kept.Save();
        return changed;
    }

    public bool IsAlwaysOnTopEnabled
    {
        get => Kept.AlwaysOnTop;
        set
        {
            if (Kept.AlwaysOnTop == value) return;
            Kept.AlwaysOnTop = value;
            Kept.Save();
            if (Application.Current?.MainWindow is { } window) window.Topmost = value;
            OnPropertyChanged();
        }
    }

    public bool ShowNotices { get => Kept.ShowNotices; set { Keep(Kept.ShowNotices != (Kept.ShowNotices = value)); OnPropertyChanged(); } }

    /// <summary>Puts the guard into the game's code or takes it out; false when that code is another one.</summary>
    public Func<bool, bool>? SetCrashGuard { get; set; }

    private string _guardNote = "";
    public string GuardNote { get => _guardNote; private set => SetProperty(ref _guardNote, value); }

    public bool IsCrashGuardOn
    {
        get => Kept.CrashGuard;
        set
        {
            if (Kept.CrashGuard == value) return;
            Kept.CrashGuard = value;
            Kept.Save();
            Guard();
            OnPropertyChanged();
        }
    }

    public bool IsMemoryRecorded
    {
        get => Kept.MemoryRecord;
        set
        {
            if (Kept.MemoryRecord == value) return;
            Kept.MemoryRecord = value;
            Kept.Save();
            OnPropertyChanged();
        }
    }

    private void Guard() => GuardNote = SetCrashGuard?.Invoke(IsCrashGuardOn) == false && _isAttached ? "The Crash Guard does not fit this game's code and stays off." : "";

    public bool IsNoLogoEnabled
    {
        get => Kept.NoLogo;
        set
        {
            if (Kept.NoLogo == value) return;
            Kept.NoLogo = value;
            Kept.Save();
            _game.ToggleNoLogo(value);
            OnPropertyChanged();
        }
    }

    public bool IsNoQuitMessageEnabled
    {
        get => Kept.NoQuitMessage;
        set
        {
            if (Kept.NoQuitMessage == value) return;
            Kept.NoQuitMessage = value;
            Kept.Save();
            _game.ToggleQuitMessage(value);
            OnPropertyChanged();
        }
    }

    #endregion

    #region Hotkeys

    public bool AreHotkeysEnabled { get => _hotkeys.Enabled; set { _hotkeys.Enabled = value; OnPropertyChanged(); } }
    public bool AreKeysKeptFromGame { get => _hotkeys.Swallow; set { _hotkeys.Swallow = value; OnPropertyChanged(); } }

    private bool _onlyUsed;
    public bool OnlyUsed { get => _onlyUsed; set { if (SetProperty(ref _onlyUsed, value)) Functions?.Refresh(); } }

    private string _find = "";
    public string Find { get => _find; set { if (SetProperty(ref _find, value)) Functions?.Refresh(); } }

    /// <summary>Every function, by tab, to give it a key.</summary>
    public ICollectionView? Functions { get; private set; }

    public void Connect(Catalog catalog)
    {
        var view = new ListCollectionView(catalog.All.ToList());
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(Feature.Place)));
        view.Filter = o => o is Feature f && (!OnlyUsed || f.Hotkey != "") && (Find == "" || f.Name.Contains(Find, StringComparison.OrdinalIgnoreCase) || f.Place.Contains(Find, StringComparison.OrdinalIgnoreCase) || f.Hotkey.Contains(Find, StringComparison.OrdinalIgnoreCase));
        Functions = view;
        OnPropertyChanged(nameof(Functions));
        MissingText = catalog.MissingText;
    }

    /// <summary>Gives a function a key; says which others have it too.</summary>
    public string SetHotkey(Feature feature, KeyCombo combo)
    {
        var others = _hotkeys.UsedBy(combo).Where(f => f != feature).Select(f => f.Name).ToList();
        _hotkeys.Set(feature, combo);
        OnPropertyChanged(nameof(AreHotkeysEnabled));
        return others.Count == 0 ? "" : $"{combo} also runs {string.Join(", ", others)}: one key can do several things.";
    }

    #endregion

    #region The mod

    /// <summary>Which mod runs and what the tool knows of it.</summary>
    public ModFollower Mods { get; }

    private RunningMod Shown => Mods.Running ?? Mods.Mod;

    public string ModText => Shown.Name + (Shown.Others.Count > 0 ? " + " + string.Join(", ", Shown.Others) : "");
    public string OnlineText => Shown.Source == "" ? "No game was seen yet: start it as you always do while this tool runs." : (Mods.Running != null ? "It runs now, " : "Played last, ") + Shown.OnlineText + (Shown.SaveFile == "" ? "" : $", save {Shown.SaveFile}") + ".";
    public string SourceText => Shown.Source == "" ? "" : Shown.Source + (Shown.IsGuess ? " (a guess)" : "") + ".";
    public string FolderText => Shown.IsPlain ? GamePlace.Folder is var game and not "" ? game : "The game was not found: start it once while the tool runs" : string.Join("\n", Shown.Packages);
    public bool IsChosen => Kept.ModFolder != "";

    public bool HasLaunchers => Mods.Launchers.Count > 0;
    public IReadOnlyList<string> Launchers => Mods.Launchers.Select(Path.GetFileName).ToList()!;
    public string? Launcher
    {
        get => Path.GetFileName(Mods.Launcher);
        set
        {
            if (Mods.Launchers.FirstOrDefault(l => Path.GetFileName(l) == value) is not { } file) return;
            Mods.Launcher = file;
            OnPropertyChanged();
        }
    }

    public string DataText => Pack.Current.IsEmpty ? "none yet" : $"{Pack.Current.Data.Label}, made {Pack.Current.Data.Built}";

    private string _missing = "";
    /// <summary>The functions that this mod has nothing for, and why.</summary>
    public string MissingText { get => _missing; private set => SetProperty(ref _missing, value); }

    private void ChooseFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "The mod's folder (the one with chr, msg, regulation.bin ...)", InitialDirectory = Shown.MainPackage };
        if (dialog.ShowDialog() != true) return;
        if (RunningMod.PackageIn(dialog.FolderName) is not { } package)
        {
            MsgBox.Show("In that folder is nothing that a mod puts over the game's files, such as regulation.bin or the folders “chr” and “msg”.", "The mod's folder");
            return;
        }

        _ = Mods.Choose(package);
    }

    private void TellOfMod()
    {
        foreach (var p in new[] { nameof(ModText), nameof(OnlineText), nameof(SourceText), nameof(FolderText), nameof(IsChosen), nameof(HasLaunchers), nameof(Launchers), nameof(Launcher), nameof(DataText) }) OnPropertyChanged(p);
    }

    #endregion
}
