using System;
using System.IO;
using System.Linq;

namespace NightreignTool.Utilities;

/// <summary>A copy of the game's save before the tool changes something that stays in it. Once per run of the tool.</summary>
public static class SaveBackup
{
    private const int Kept = 10;
    private static bool _done;

    /// <summary>The save in use is the one written last. "" when it worked or was done before, else what went wrong.</summary>
    public static string Once()
    {
        if (_done || AppPaths.Override != null) return "";
        try
        {
            var root = new DirectoryInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Nightreign"));
            var save = root.Exists ? root.EnumerateFiles("NR0000.*", SearchOption.AllDirectories).Where(f => f.Extension != ".bak").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault() : null;
            if (save == null) return "no save was found to copy first";
            var folder = Directory.CreateDirectory(AppPaths.PathOf("save copies"));
            save.CopyTo(Path.Combine(folder.FullName, $"{DateTime.Now:yyyy-MM-dd_HHmmss}_{save.Name}"));
            foreach (var old in folder.EnumerateFiles().OrderByDescending(f => f.Name).Skip(Kept)) old.Delete();
            _done = true;
            return "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"the save could not be copied first ({e.Message})";
        }
    }
}
