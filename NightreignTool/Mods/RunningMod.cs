using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace NightreignTool.Mods;

/// <summary>By what the players of a mod find each other.</summary>
public enum OnlinePart
{
    /// <summary>Neither of the two is loaded: the game is played alone.</summary>
    None,

    /// <summary>The game's own online play, on another server.</summary>
    OtherServer,

    /// <summary>A session of the mod's own, without the game's servers.</summary>
    OwnSession
}

/// <summary>What the game that runs is made of: folders of files that lie over its own, DLLs, a save of its own.</summary>
public sealed partial record RunningMod
{
    /// <summary>The game as it was bought.</summary>
    public const string PlainName = "Nightreign";

    /// <summary>The folders with the mod's files. Where two have the same file, the later one counts, as in me3.</summary>
    public IReadOnlyList<string> Packages { get; init; } = [];

    /// <summary>The mod's own DLLs that the game has loaded.</summary>
    public IReadOnlyList<string> Dlls { get; init; } = [];

    /// <summary>NR0000.co2, NR0000.db2 ...; "": the game's own, NR0000.sl2.</summary>
    public string SaveFile { get; init; } = "";

    public OnlinePart Online { get; init; }

    /// <summary>The me3 profile it was started with, without its ending; "": not known.</summary>
    public string Profile { get; init; } = "";

    /// <summary>How the tool knows, for the page Settings.</summary>
    public string Source { get; init; } = "";

    /// <summary>Its folders are not known for certain: only a guess, or nothing at all although a mod runs.</summary>
    public bool IsGuess { get; init; }

    public bool IsPlain => Packages.Count == 0;

    /// <summary>The package that the mod is named after: the last one that brings tables of its own, else the last one with files of the game (a manager's folders of DLLs and logs are packages too).</summary>
    public string MainPackage => Packages.LastOrDefault(p => File.Exists(Path.Combine(p, "regulation.bin"))) ?? Packages.LastOrDefault(HasGameFiles) ?? Packages.LastOrDefault() ?? "";

    /// <summary>The package that somebody means who chooses this folder: it, or the one inside; null: there is none.</summary>
    public static string? PackageIn(string folder) =>
        new[] { folder, Path.Combine(folder, "mod"), Path.Combine(folder, "mods") }.FirstOrDefault(f => Directory.Exists(f) && (File.Exists(Path.Combine(f, "regulation.bin")) || HasGameFiles(f)));

    private static bool HasGameFiles(string package) => GameFolders.Any(f => Directory.Exists(Path.Combine(package, f)));
    private static readonly string[] GameFolders = ["chr", "parts", "msg", "map", "event", "menu", "action", "asset", "script", "sd", "sfx", "param", "material", "cutscene", "movie", "font", "shader"];

    /// <summary>What it is called: after its folder, which for most mods says the version too.</summary>
    public string Name => IsPlain ? PlainName : NameOf(MainPackage) is var name and not "" ? name : Profile != "" ? Profile : "Unnamed mod";

    /// <summary>What else lies over the game beside the main package.</summary>
    public IReadOnlyList<string> Others => [.. Packages.Where(p => p != MainPackage && (HasGameFiles(p) || File.Exists(Path.Combine(p, "regulation.bin")))).Select(NameOf).Where(n => n != "" && n != Name).Distinct()];

    /// <summary>Folders that say nothing about whose they are.</summary>
    private static readonly HashSet<string> Plain = new(StringComparer.OrdinalIgnoreCase) { "mod", "mods", "modfiles", "package", "packages", "files", "data", "game", "me3", "nightreign", "nightreign-mods", "" };

    /// <summary>The nearest folder from here upwards that has a name of its own.</summary>
    public static string NameOf(string folder)
    {
        for (var at = new DirectoryInfo(Path.GetFullPath(folder)); at?.Parent != null; at = at.Parent)
            if (!Plain.Contains(at.Name)) return Download().Replace(at.Name, "").Trim();
        return "";
    }

    [GeneratedRegex(@"[ -]\d{2,5}[ -]v?\d[\w.\- ]*?(-\d{10}| \d{4}-\d\d-\d\dT\d\d-\d\dZ \w+)$", RegexOptions.IgnoreCase)] private static partial Regex Download(); // what a download page puts behind the name of a file

    /// <summary>The same for every version of a mod: under this name the tool keeps what belongs to it (sets, stars, keys).</summary>
    public string Key
    {
        get
        {
            var plain = Version().Replace(Name, " ");
            plain = string.Concat(plain.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? ' ' : c));
            plain = Blanks().Replace(plain, " ").Trim(' ', '-', '_', '.', '&', '+');
            return plain != "" ? plain.Length > 60 ? plain[..60].Trim() : plain : "mod-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Name)))[..8].ToLowerInvariant();
        }
    }

    [GeneratedRegex(@"(?<![A-Za-z0-9])(v(er(sion)?)?\.?\s*)?\d+(\.\d+)+[a-z]?(-?\w*(fix|beta|alpha|rc|release)\w*)*|(?<![A-Za-z0-9])v\d+\w*|\b(hot-?fix|beta|alpha|release|rc|hf|playtest)[ -]?\d*\b", RegexOptions.IgnoreCase)] private static partial Regex Version();
    [GeneratedRegex(@"\s+")] private static partial Regex Blanks();

    public string OnlineText => Online switch
    {
        OnlinePart.OtherServer => "online on a server of its own",
        OnlinePart.OwnSession => "co-op in a session of its own",
        _ => "played alone"
    };
}
