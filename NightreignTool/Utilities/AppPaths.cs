using System;
using System.IO;

namespace NightreignTool.Utilities;

/// <summary>Where the tool keeps its files: beside the program, so the folder can be moved; in %APPDATA% only when that folder
/// cannot be written to.</summary>
public static class AppPaths
{
    private static readonly Lazy<string> Root = new(() =>
    {
        var beside = Path.Combine(AppContext.BaseDirectory, "data");
        try
        {
            Directory.CreateDirectory(beside);
            var probe = Path.Combine(beside, ".write");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return beside;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            var roaming = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NightreignTool");
            Directory.CreateDirectory(roaming);
            return roaming;
        }
    });

    /// <summary>Tests and the off-screen renderer use a folder of their own.</summary>
    public static string? Override { get; set; }

    public static string Data
    {
        get
        {
            if (Override == null) return Root.Value;
            Directory.CreateDirectory(Override);
            return Override;
        }
    }

    public static string PathOf(string name) => Path.Combine(Data, name);

    /// <summary>Writes a file whole or not at all, so a crash never leaves half a settings file.</summary>
    public static void Save(string name, string text)
    {
        var path = PathOf(name);
        File.WriteAllText(path + ".new", text);
        File.Move(path + ".new", path, true);
    }

    public static string? Load(string name) => File.Exists(PathOf(name)) ? File.ReadAllText(PathOf(name)) : null;

    #region What belongs to one mod

    /// <summary>The mod whose sets, stars and keys are in use (<see cref="Mods.RunningMod.Key"/>).</summary>
    public static string Mod { get; set; } = Mods.RunningMod.PlainName;

    public static string FolderOf(string mod) => Path.Combine(Data, "mods", mod);

    /// <summary>A file of the mod in use; its folder is made.</summary>
    public static string ForMod(string name) => Path.Combine(Directory.CreateDirectory(FolderOf(Mod)).FullName, name);

    public static void SaveForMod(string name, string text)
    {
        ForMod(name);
        Save(Path.Combine("mods", Mod, name), text);
    }

    public static string? LoadForMod(string name) => Load(Path.Combine("mods", Mod, name));

    #endregion
}
