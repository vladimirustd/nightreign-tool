using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Input;

namespace NightreignTool.Utilities;

/// <summary>A key with its modifiers, written as "Ctrl+Shift+F5".</summary>
public readonly record struct KeyCombo(Key Key, ModifierKeys Modifiers)
{
    public override string ToString()
    {
        if (Key == Key.None) return "";
        var s = new StringBuilder();
        if (Modifiers.HasFlag(ModifierKeys.Control)) s.Append("Ctrl+");
        if (Modifiers.HasFlag(ModifierKeys.Alt)) s.Append("Alt+");
        if (Modifiers.HasFlag(ModifierKeys.Shift)) s.Append("Shift+");
        return s.Append(Key switch
        {
            >= Key.D0 and <= Key.D9 => ((int)Key - (int)Key.D0).ToString(),
            >= Key.NumPad0 and <= Key.NumPad9 => $"Num{(int)Key - (int)Key.NumPad0}",
            Key.Next => "PageDown", Key.Prior => "PageUp", Key.Oem3 => "`", Key.OemMinus => "-", Key.OemPlus => "=",
            _ => Key.ToString()
        }).ToString();
    }

    public static KeyCombo Parse(string text)
    {
        var modifiers = ModifierKeys.None;
        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return default;
        foreach (var p in parts[..^1])
            modifiers |= p switch { "Ctrl" => ModifierKeys.Control, "Alt" => ModifierKeys.Alt, "Shift" => ModifierKeys.Shift, _ => ModifierKeys.None };
        var name = parts[^1];
        var key = name switch
        {
            "`" => Key.Oem3, "-" => Key.OemMinus, "=" => Key.OemPlus,
            _ when name.Length == 1 && char.IsDigit(name[0]) => Key.D0 + (name[0] - '0'),
            _ when name.StartsWith("Num") && name.Length == 4 && char.IsDigit(name[3]) => Key.NumPad0 + (name[3] - '0'),
            _ => Enum.TryParse<Key>(name, out var k) ? k : Key.None
        };
        return new KeyCombo(key, modifiers);
    }
}

/// <summary>Sees key presses in every program. Runs on a thread of its own, so a busy window never delays the keyboard.</summary>
public sealed partial class KeyboardHook(Func<KeyCombo, bool> pressed) : IDisposable
{
    private Thread? _thread;
    private uint _threadId;
    private readonly ManualResetEventSlim _started = new();
    private HookProc? _proc; // kept, or the garbage collector takes it while Windows still calls it
    private Key _down;
    private bool _isKept; // the game has not been told of the key that is down

    public bool IsRunning => _thread != null;

    public void Start()
    {
        if (_thread != null) return;
        _started.Reset();
        _thread = new Thread(Run) { IsBackground = true, Name = "hotkeys", Priority = ThreadPriority.Highest }; // every key press waits for it; the program itself runs low
        _thread.Start();
        _started.Wait(); // from here on the thread has a queue, so Stop always reaches it
    }

    public void Stop()
    {
        if (_thread == null) return;
        PostThreadMessageW(_threadId, 0x0012, 0, 0); // WM_QUIT
        _thread = null;
    }

    public void Dispose() => Stop();

    private void Run()
    {
        _threadId = GetCurrentThreadId();
        _proc = OnKey;
        var hook = SetWindowsHookExW(13, Marshal.GetFunctionPointerForDelegate(_proc), GetModuleHandleW(null), 0); // WH_KEYBOARD_LL
        PeekMessageW(out _, 0, 0, 0, 0); // makes the thread's message queue
        _started.Set();
        while (GetMessageW(out _, 0, 0, 0) > 0) { }
        UnhookWindowsHookEx(hook);
    }

    private nint OnKey(int code, nint message, nint data)
    {
        if (code >= 0)
        {
            var key = KeyInterop.KeyFromVirtualKey(Marshal.ReadInt32(data));
            var isDown = message is 0x0100 or 0x0104;
            if (!isDown && key == _down) (_down, _isKept) = (Key.None, false);
            if (isDown && key == _down && _isKept) return 1; // nor of its repeats
            if (isDown && key != _down && key is not (Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin))
            {
                _down = key; // a held key counts once
                _isKept = pressed(new KeyCombo(key, Held()));
                if (_isKept) return 1;
            }
        }

        return CallNextHookEx(0, code, message, data);
    }

    private static ModifierKeys Held()
    {
        var m = ModifierKeys.None;
        if (GetAsyncKeyState(0x11) < 0) m |= ModifierKeys.Control;
        if (GetAsyncKeyState(0x12) < 0) m |= ModifierKeys.Alt;
        if (GetAsyncKeyState(0x10) < 0) m |= ModifierKeys.Shift;
        return m;
    }

    private delegate nint HookProc(int code, nint message, nint data);

    [StructLayout(LayoutKind.Sequential)] private struct Msg { public nint Hwnd; public uint Message; public nint W, L; public uint Time; public int X, Y; }

    [LibraryImport("user32.dll")] private static partial nint SetWindowsHookExW(int kind, nint proc, nint module, uint thread);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool UnhookWindowsHookEx(nint hook);
    [LibraryImport("user32.dll")] private static partial nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [LibraryImport("user32.dll")] private static partial int GetMessageW(out Msg message, nint window, uint min, uint max);
    [LibraryImport("user32.dll")] private static partial int PeekMessageW(out Msg message, nint window, uint min, uint max, uint remove);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool PostThreadMessageW(uint thread, uint message, nint w, nint l);
    [LibraryImport("user32.dll")] private static partial short GetAsyncKeyState(int key);
    [LibraryImport("kernel32.dll")] private static partial uint GetCurrentThreadId();
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial nint GetModuleHandleW(string? name);
}
