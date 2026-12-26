using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using NightreignTool.GameData;
using NightreignTool.Utilities;

namespace NightreignTool.Mods;

/// <summary>
/// The mods the tool has seen on this computer. Each has a folder in "data\mods": the pack made from its files, and what the user keeps for it (sets, stars, the keys of creatures), for a number means another
/// thing in another mod.
/// </summary>
public static class ModLibrary
{
    private const string PackName = "mod.pack", New = ".next"; // the one that is open cannot be written over: the new one takes its place at the next start

    public static string PackOf(RunningMod mod) => PackOf(mod.Key);
    public static string PackOf(string key) => Path.Combine(AppPaths.FolderOf(key), PackName);

    /// <summary>The folders in which something lies that the pack is made of.</summary>
    private static readonly string[] Folders = ["chr", "event", "map/mapstudio", "menu", "msg/engus", "script", "action/script"];
    private static readonly string[] GameFiles = ["nightreign.exe", "regulation.bin", "data0.bhd", "data2.bhd", "data3.bhd", "dlc01.bhd"];

    /// <summary>Changes with every file of the mod or the game that the pack is made of. Their names, sizes and times are enough: nothing is read, so it takes no time.</summary>
    public static string Fingerprint(RunningMod mod, string gameFolder)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var package in mod.Packages)
        {
            Add("package");
            Note(package, new FileInfo(Path.Combine(package, "regulation.bin")));
            foreach (var folder in Folders.Select(f => new DirectoryInfo(Path.Combine(package, f))).Where(d => d.Exists))
                foreach (var file in folder.EnumerateFiles().OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)) Note(package, file);
        }

        Add("game");
        foreach (var file in GameFiles) Note(gameFolder, new FileInfo(Path.Combine(gameFolder, file)));
        return Convert.ToHexString(hash.GetHashAndReset())[..32].ToLowerInvariant();

        void Add(string text) => hash.AppendData(Encoding.UTF8.GetBytes(text + "\n"));
        void Note(string root, FileInfo file)
        {
            if (file.Exists) Add($"{Path.GetRelativePath(root, file.FullName).ToLowerInvariant()}|{file.Length}|{file.LastWriteTimeUtc.Ticks}");
        }
    }

    /// <summary>Its pack is there and was made from the files as they are now.</summary>
    public static bool IsReady(RunningMod mod, string gameFolder)
    {
        var mark = PackBuilder.Mark(Fingerprint(mod, gameFolder));
        return Pack.MarkOf(PackOf(mod)) == mark || HasNew(mod.Key) && Pack.MarkOf(PackOf(mod) + New) == mark;
    }

    /// <summary>A pack was made that is not in its place yet.</summary>
    public static bool HasNew(string key) => File.Exists(PackOf(key) + New);

    /// <summary>Puts it there; nobody may have the old one open.</summary>
    public static void TakeNew(string key)
    {
        if (HasNew(key)) File.Move(PackOf(key) + New, PackOf(key), true);
    }

    /// <summary>Makes its pack; the mod's files and the game's are only read. The old pack stays until the new one is whole.</summary>
    /// <returns>What it holds.</returns>
    public static ModData Make(RunningMod mod, string gameFolder, Action<double, string>? progress = null, CancellationToken cancel = default)
    {
        var fingerprint = Fingerprint(mod, gameFolder); // before the files are read: one that changes meanwhile is noticed the next time
        var data = new PackBuilder(mod.Packages, gameFolder, progress, cancel).Build(PackOf(mod) + New, mod.Name, fingerprint);
        if (mod.Key != AppPaths.Mod) TakeNew(mod.Key);
        return data;
    }
}
