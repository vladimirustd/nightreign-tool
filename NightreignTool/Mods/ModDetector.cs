using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace NightreignTool.Mods;

/// <summary>
/// Finds out which mod a running game has. The game itself says which DLLs it has loaded, and so how its players find each other; me3 says which folders lie over the game's files. Where neither is enough
/// the tool looks beside the mod's DLLs and says that this is a guess.
/// </summary>
public static class ModDetector
{
    private const string SessionDll = "nrsc.dll", ServerDll = "cl_server_redirector.dll", Tables = "regulation.bin";
    private const int StartsWithin = 90; // seconds from me3's record to the game's process

    /// <param name="home">me3's folder of records and logs (<see cref="Me3.Home"/>).</param>
    /// <param name="chosen">A folder that the user has chosen himself; "": none.</param>
    public static RunningMod Find(ProcessFacts game, string home, string chosen = "")
    {
        var own = game.Modules.Where(m => !IsForeign(m, game.Exe)).ToList();
        var log = Me3.FromLogs(home, game.Id, game.Started);
        var profile = log?.Profile ?? "";
        RunningMod mod;
        if (chosen != "" && Directory.Exists(chosen)) mod = new RunningMod { Packages = [chosen], Source = "Its folder was chosen in Settings", SaveFile = log?.Record.SaveFile ?? "" };
        else if (game.Variables.GetValueOrDefault(Me3.RecordVariable) is { Length: > 0 } file && Record(file) is { } given) mod = From(given, "me3's record of this start");
        else if (log is { } l) mod = From(l.Record, "me3's log of this start");
        else if (!game.Modules.Any(m => Is(m, Me3.HostDll)) && !own.Any(m => Is(m, SessionDll) || Is(m, ServerDll))) mod = new RunningMod { Source = "The game has no mod loaded" };
        else if (Newest(home, game) is { } last) mod = From(last, "me3's newest record");
        else mod = Beside(own);
        return mod with { Profile = profile, Dlls = own.Count > 0 ? own : mod.Dlls, Online = OnlineOf(own.Count > 0 ? own : mod.Dlls) };
    }

    private static RunningMod From(LaunchRecord r, string source) => new() { Packages = [.. r.Packages.Where(Directory.Exists)], Dlls = r.Dlls, SaveFile = r.SaveFile, Source = source };

    public static OnlinePart OnlineOf(IEnumerable<string> dlls)
    {
        var names = dlls.Select(Path.GetFileName).ToList();
        return names.Any(n => SessionDll.Equals(n, StringComparison.OrdinalIgnoreCase)) ? OnlinePart.OwnSession
            : names.Any(n => n?.Contains("server_redirector", StringComparison.OrdinalIgnoreCase) == true) ? OnlinePart.OtherServer : OnlinePart.None;
    }

    private static bool Is(string file, string name) => Path.GetFileName(file).Equals(name, StringComparison.OrdinalIgnoreCase);

    private static LaunchRecord? Record(string file)
    {
        try
        {
            return File.Exists(file) ? Me3.ReadRecord(File.ReadAllText(file)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The record that was written just before this game began, when its DLLs are the ones the game has.</summary>
    private static LaunchRecord? Newest(string home, ProcessFacts game)
    {
        var cache = new DirectoryInfo(Path.Combine(home, "cache"));
        if (!cache.Exists) return null;
        var loaded = game.Modules.Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return cache.EnumerateFiles(".tmp*").Where(f => f.LastWriteTime <= game.Started.AddSeconds(5) && f.LastWriteTime >= game.Started.AddSeconds(-StartsWithin)).OrderByDescending(f => f.LastWriteTime)
            .Select(f => Record(f.FullName)).FirstOrDefault(r => r != null && r.Dlls.All(d => loaded.Contains(Path.GetFileName(d))));
    }

    /// <summary>No record: another program has put the mod into the game. Its folder is mostly near its DLLs.</summary>
    private static RunningMod Beside(IReadOnlyList<string> dlls)
    {
        foreach (var dll in dlls)
        {
            var at = new FileInfo(dll).Directory;
            for (var up = 0; at?.Parent != null && up < 4; up++, at = at.Parent)
                foreach (var folder in new[] { "", "mod", "mods" }.Select(n => Path.Combine(at.FullName, n)))
                    if (File.Exists(Path.Combine(folder, Tables))) return new RunningMod { Packages = [Path.TrimEndingDirectorySeparator(folder)], Source = $"Found near {Path.GetFileName(dll)}", IsGuess = true };
        }

        return new RunningMod { Source = "The game has DLLs of a mod, but its folder is not known", IsGuess = true };
    }

    /// <summary>Windows' own files, the game's and those of programs that hang themselves into every game: nothing that belongs to a mod.</summary>
    private static bool IsForeign(string module, string exe)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (windows != "" && module.StartsWith(windows + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return true;
        if (exe != "" && string.Equals(Path.GetDirectoryName(module), Path.GetDirectoryName(exe), StringComparison.OrdinalIgnoreCase)) return !Is(module, SessionDll) && !Is(module, ServerDll);
        return Is(module, Me3.HostDll) || Others.Any(o => module.Contains(o, StringComparison.OrdinalIgnoreCase));
    }

    private static readonly string[] Others =
        [@"\Steam\", @"\RivaTuner", @"\MSI Afterburner", @"\Overwolf\", @"\Discord", @"\NVIDIA", @"\obs-", @"\ReShade", @"\Microsoft\", @"\Common Files\", @"\GOG Galaxy\", @"\Epic Games\", @"\AMD\", @"\Intel\"];
}
