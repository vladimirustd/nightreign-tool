using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using NightreignTool.Utilities;

namespace NightreignTool.Mods;

/// <summary>Where the game lies on this computer. It is only read.</summary>
public static class GamePlace
{
    private const string AppId = "2622380", Exe = "nightreign.exe";

    /// <summary>"" when it is not known: not installed through Steam, and never seen running.</summary>
    public static string Folder => IsGame(SettingsManager.Default.GameFolder) ? SettingsManager.Default.GameFolder : FromSteam();

    public static bool IsGame(string folder) => folder != "" && File.Exists(Path.Combine(folder, Exe)) && File.Exists(Path.Combine(folder, "regulation.bin"));

    /// <summary>The game that runs knows best where it lies.</summary>
    public static void Seen(string exe)
    {
        if (Path.GetDirectoryName(exe) is not { } folder || !IsGame(folder) || folder == SettingsManager.Default.GameFolder) return;
        SettingsManager.Default.GameFolder = folder;
        SettingsManager.Default.Save();
    }

    /// <summary>From Steam's list of libraries.</summary>
    private static string FromSteam()
    {
        if (Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) is not string steam) return "";
        try
        {
            var list = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            var libraries = new List<string> { steam };
            if (File.Exists(list)) libraries.AddRange(Regex.Matches(File.ReadAllText(list), "\"path\"\\s*\"(.+?)\"").Select(m => m.Groups[1].Value.Replace(@"\\", @"\")));
            return libraries.Where(l => File.Exists(Path.Combine(l, "steamapps", $"appmanifest_{AppId}.acf"))).Select(l => Path.Combine(l, "steamapps", "common", "ELDEN RING NIGHTREIGN", "Game")).FirstOrDefault(IsGame, "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return "";
        }
    }
}
