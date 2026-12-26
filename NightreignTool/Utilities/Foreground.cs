using System.Runtime.InteropServices;

namespace NightreignTool.Utilities;

/// <summary>Which program the user has in front.</summary>
public static partial class Foreground
{
    /// <summary>The process of the window in front; 0: there is none.</summary>
    public static int Process
    {
        get
        {
            var window = GetForegroundWindow();
            if (window == 0) return 0;
            GetWindowThreadProcessId(window, out var process);
            return process;
        }
    }

    [LibraryImport("user32.dll")] private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] private static partial uint GetWindowThreadProcessId(nint window, out int process);
}
