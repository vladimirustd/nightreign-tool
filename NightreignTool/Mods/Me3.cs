using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace NightreignTool.Mods;

/// <summary>What me3 was told to put into a game.</summary>
/// <param name="Packages">Folders with files, in me3's order: a later one wins.</param>
public sealed record LaunchRecord(string Game, IReadOnlyList<string> Packages, IReadOnlyList<string> Dlls, string SaveFile);

/// <summary>
/// Mod Engine 3, with which nearly every mod for this game is started. For each start it writes a record of everything it puts into the game, hands it to its launcher, and names both the record and the
/// number of the game's process in its log. So nobody has to guess which mod runs. Only read, never changed.
/// </summary>
public static partial class Me3
{
    public const string HostDll = "me3_mod_host.dll";

    /// <summary>The launcher gets the place of the record in this variable, and the game inherits it.</summary>
    public const string RecordVariable = "ME3_LAUNCHER_HOST_CONFIG_PATH";

    private const string Nightreign = "nightreign";
    private const int LogHead = 1 << 18; // everything about the start stands in the first lines

    /// <summary>Where me3 keeps its records and logs, wherever me3 itself lies.</summary>
    public static string Home => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "garyttierney", "me3");

    #region The record

    /// <summary>null: it is none, or of another game.</summary>
    public static LaunchRecord? ReadRecord(string text)
    {
        try
        {
            var all = Toml.Read(text);
            if (all.GetValueOrDefault("game") is not string game || !game.Equals(Nightreign, StringComparison.OrdinalIgnoreCase)) return null;
            return new LaunchRecord(game, Paths(all, "packages"), [.. Paths(all, "early_natives"), .. Paths(all, "natives")], all.GetValueOrDefault("savefile") as string ?? "");
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static List<string> Paths(Dictionary<string, object> all, params string[] lists) =>
        [.. lists.SelectMany(l => all.GetValueOrDefault(l) as List<object> ?? []).OfType<Dictionary<string, object>>().Where(p => p.GetValueOrDefault("enabled") is not false)
            .Select(p => (p.GetValueOrDefault("path") ?? p.GetValueOrDefault("source")) as string ?? "").Where(p => p != "").Select(Tidy).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>me3 writes both strokes into one path.</summary>
    private static string Tidy(string path)
    {
        try
        {
            return Path.IsPathRooted(path) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) : path;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    #endregion

    #region The log

    /// <summary>The record of a game by the number of its process; the profile's name is that of the folder the log lies in.</summary>
    public static (LaunchRecord Record, string Profile)? FromLogs(string home, int process, DateTime started)
    {
        var logs = new DirectoryInfo(Path.Combine(home, "data", "logs"));
        if (!logs.Exists) return null;
        // the number of a process comes again some day: a log that ended before this game began is another one's
        foreach (var file in logs.EnumerateFiles("*.log", SearchOption.AllDirectories).Where(f => f.LastWriteTime >= started.AddMinutes(-2)).OrderByDescending(f => f.LastWriteTime))
            if (ReadLog(Head(file.FullName), process) is { } record) return (record, file.Directory!.Name);
        return null;
    }

    /// <summary>The start of a log; it is still being written.</summary>
    private static string Head(string file)
    {
        try
        {
            using var log = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bytes = new byte[Math.Min(LogHead, log.Length)];
            return Encoding.UTF8.GetString(bytes, 0, log.ReadAtLeast(bytes, bytes.Length, false));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    /// <summary>What the log says was put into this process; null: it is about another one.</summary>
    public static LaunchRecord? ReadLog(string text, int process)
    {
        if (!Attached().Matches(text).Any(m => int.Parse(m.Groups[1].Value) == process)) return null;
        if (Record().Match(text) is not { Success: true } line) return null;
        var record = line.Groups[1].Value;
        if (Game().Match(record) is not { Success: true } game || !game.Groups[1].Value.Equals(Nightreign, StringComparison.OrdinalIgnoreCase)) return null;
        // natives, early_natives and packages follow one another; only packages are folders with files
        var packages = record.IndexOf(" packages: [", StringComparison.Ordinal);
        if (packages < 0) return null;
        return new LaunchRecord(game.Groups[1].Value, On(Package(), record[packages..]), On(Native(), record[..packages]), Save().Match(record) is { Success: true } save ? Plain(save.Groups[1].Value) : "");
    }

    /// <summary>What a log says was put into its game, whichever process that was.</summary>
    public static LaunchRecord? ReadLast(string file) => Head(file) is var text && Attached().Match(text) is { Success: true } m ? ReadLog(text, int.Parse(m.Groups[1].Value)) : null;

    private static List<string> On(Regex one, string text) =>
        [.. one.Matches(text).Where(m => m.Groups["on"].Value != "false").Select(m => Tidy(Plain(m.Groups["path"].Value))).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>A text as Rust writes it for programmers.</summary>
    private static string Plain(string text) => Escaped().Replace(text, m => m.Value[1] switch
    {
        'n' => "\n", 't' => "\t", 'r' => "\r", '0' => "\0",
        'u' => char.ConvertFromUtf32(Convert.ToInt32(m.Groups[1].Value, 16)),
        var c => c.ToString()
    });

    [GeneratedRegex(@"attaching to process pid=(\d+)")] private static partial Regex Attached();
    [GeneratedRegex(@"attach_config=(AttachConfig \{.*\})")] private static partial Regex Record();
    [GeneratedRegex(@"\bgame: (\w+)")] private static partial Regex Game();
    [GeneratedRegex(@"Package \{ id: (?:None|Some\(""(?:[^""\\]|\\.)*""\)), enabled: (?<on>\w+), path: (?:\w+\()?""(?<path>(?:[^""\\]|\\.)*)""")] private static partial Regex Package();
    [GeneratedRegex(@"Native \{ path: (?:\w+\()?""(?<path>(?:[^""\\]|\\.)*)""\)?, optional: \w+, enabled: (?<on>\w+)")] private static partial Regex Native();
    [GeneratedRegex(@"savefile: Some\(""((?:[^""\\]|\\.)*)""\)")] private static partial Regex Save();
    [GeneratedRegex(@"\\(?:u\{([0-9a-fA-F]+)\}|.)")] private static partial Regex Escaped();

    #endregion

    #region Profiles

    /// <summary>A profile (.me3) as people write it: paths count from its own folder, a list is called by one or by many, whatever is missing on the disk is left out by me3 too.</summary>
    public static LaunchRecord? ReadProfile(string file)
    {
        try
        {
            var all = Toml.Read(File.ReadAllText(file));
            var games = all.GetValueOrDefault("supports") as List<object> ?? [];
            if (games.Count > 0 && !games.OfType<Dictionary<string, object>>().Any(g => Nightreign.Equals(g.GetValueOrDefault("game") as string, StringComparison.OrdinalIgnoreCase))) return null;
            var folder = Path.GetDirectoryName(Path.GetFullPath(file))!;
            string Whole(string path) => Path.IsPathRooted(path) ? path : Tidy(Path.Combine(folder, path));
            return new LaunchRecord(Nightreign, [.. Paths(all, "packages", "package").Select(Whole).Where(Directory.Exists)], [.. Paths(all, "natives", "native").Select(Whole).Where(File.Exists)], all.GetValueOrDefault("savefile") as string ?? "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException)
        {
            return null;
        }
    }

    /// <summary>The profiles that put this package into the game, those of the wanted name first. They lie beside the mod, or among me3's own.</summary>
    public static IReadOnlyList<string> ProfilesOf(string home, string package, string name = "")
    {
        if (package == "") return [];
        var folders = new List<string>();
        for (var at = new DirectoryInfo(package); at?.Parent != null && folders.Count < 3; at = at.Parent) folders.Add(at.FullName);
        folders.Add(Path.Combine(home, "config", "profiles"));
        var all = new List<string>();
        foreach (var folder in folders.Where(Directory.Exists))
            try
            {
                all.AddRange(Directory.EnumerateFiles(folder, "*.me3").Where(f => ReadProfile(f)?.Packages.Contains(package, StringComparer.OrdinalIgnoreCase) == true));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // a folder that may not be read has no launcher for us
            }

        return [.. all.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => !Path.GetFileNameWithoutExtension(f).Equals(name, StringComparison.OrdinalIgnoreCase)).ThenBy(f => f, StringComparer.OrdinalIgnoreCase)];
    }

    #endregion
}
