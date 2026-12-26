using System;
using System.Collections.Generic;
using System.Linq;
using NightreignTool.Interfaces;

namespace NightreignTool.Services;

/// <summary>What is pressed for one action of the game. A key or a button of the controller that is not set is -1, a mouse button that is not set 0; what is held with it: 0 nothing, 1 Ctrl, 2 Alt, 3 Shift.</summary>
public readonly record struct Binding(int Pad, int Key, int KeyWith, int Mouse, int MouseWith);

/// <summary>
/// The real names of the keys for the game's actions, with everything the user has changed in the game's own settings. The game keeps them in one object, in two trees by the row of
/// KeyAssignParam: the user's, and the defaults for what he has left alone. It shows the keys of the controller, or those of keyboard and mouse, whichever was used last, and so does this.
/// The numbers of the keys and what the game calls them are from its own code (game 1.3.3: 0x1E8950 mouse, 0x79E318 keyboard, 0x1E897C controller) and from its pictures' names. It only reads.
/// </summary>
public sealed class GameKeys(IMemoryService memory)
{
    private const int Settings = 0x3C075D8, Devices = 0x4707D40;

    // in the settings: which device's keys are shown (0 controller, 1 keyboard and mouse, 0xFF whichever was used last), the head of either tree, whose controller it is
    private const int Shows = 0x04, DefaultsAt = 0x10, OwnAt = 0x28, PadKind = 0x68;
    private const int LastDevice = 0x898;
    private const byte ByUse = 0xFF;

    // a node of a tree
    private const int Left = 0x00, Root = 0x08, Right = 0x10, IsEnd = 0x19, Row = 0x1C, Keys = 0x20, NodeSize = 0x34, MostNodes = 300, MostRow = 1000;

    private const int EventAction = 122;

    /// <summary>The action of each button that the game's action module counts.</summary>
    private static readonly Dictionary<int, int> RowOf = new()
    {
        [BodyService.R1] = 117, [BodyService.R2] = 118, [BodyService.L1] = 119, [BodyService.L2] = 120, [BodyService.Step] = 106, [BodyService.Jump] = 107, [BodyService.Item] = 113,
        [BodyService.NextRight] = 115, [BodyService.NextLeft] = 116, [BodyService.Skill] = 127, [BodyService.Ultimate] = 126
    };

    /// <summary>On a controller these have no button of their own: it is that of another action, pressed together with the event action's.</summary>
    private static readonly Dictionary<int, int> Together = new() { [124] = 117, [125] = 119, [126] = 118, [127] = 120, [128] = 105, [129] = 113, [130] = 114, [131] = 115, [132] = 116 };

    /// <summary>As the game itself has them: what is shown before a game runs.</summary>
    private static readonly Dictionary<int, Binding> Known = new()
    {
        [105] = new(2010, 125, 0, 0, 0), [106] = new(2005, 111, 0, 0, 0), [107] = new(2004, 126, 0, 0, 0), [113] = new(2000, 103, 0, 0, 0), [114] = new(2001, 72, 0, 0, 0), [115] = new(2003, -1, 0, 9, 0),
        [116] = new(2002, -1, 0, 10, 0), [117] = new(2009, -1, 0, 2, 0), [118] = new(3001, -1, 0, 2, 1), [119] = new(2008, -1, 0, 1, 0), [120] = new(3000, 85, 0, 0, 0), [EventAction] = new(2007, 102, 0, 0, 0),
        [126] = new(-1, 88, 0, 0, 0), [127] = new(-1, 87, 0, 0, 0)
    };

    private Dictionary<int, Binding> _keys = Known;
    private bool _isPad, _isPlayStation;

    /// <summary>The controller was used last, and the game shows its buttons.</summary>
    public bool IsPad => _isPad;

    /// <summary>They are the running game's; false: the defaults.</summary>
    public bool AreRead { get; private set; }

    /// <summary>Reads them again: the user may have changed them, or taken the controller. True: something is another one now.</summary>
    public bool Look()
    {
        var (keys, isPad, isPlayStation, areRead) = (Known, false, false, false);
        if (memory.IsAttached && memory.Read<nint>(memory.BaseAddress + Settings) is var settings and not 0)
        {
            var own = Tree(memory.Read<nint>(settings + OwnAt));
            var all = Tree(memory.Read<nint>(settings + DefaultsAt));
            foreach (var (row, binding) in own) all[row] = binding;
            if (RowOf.Values.Any(all.ContainsKey))
            {
                foreach (var (row, binding) in Known) all.TryAdd(row, binding);
                (keys, areRead) = (all, true);
            }

            var shows = memory.Read<byte>(settings + Shows);
            isPad = shows == ByUse ? memory.Read<nint>(memory.BaseAddress + Devices) is var devices and not 0 && memory.Read<int>(devices + LastDevice) is not (1 or 2) : shows == 0;
            isPlayStation = memory.Read<byte>(settings + PadKind) is 3 or 4;
        }

        if (areRead == AreRead && isPad == _isPad && isPlayStation == _isPlayStation && keys.Count == _keys.Count && keys.All(k => _keys.TryGetValue(k.Key, out var had) && had == k.Value)) return false;
        (_keys, _isPad, _isPlayStation, AreRead) = (keys, isPad, isPlayStation, areRead);
        return true;
    }

    /// <summary>All entries of a tree. The game may change it meanwhile: what cannot be an entry is left out, and there is an end to the looking.</summary>
    private Dictionary<int, Binding> Tree(nint head)
    {
        var found = new Dictionary<int, Binding>();
        if (head == 0) return found;
        var open = new Stack<nint>();
        open.Push(memory.Read<nint>(head + Root));
        Span<byte> node = stackalloc byte[NodeSize];
        for (var looks = 0; open.Count > 0 && looks < MostNodes; looks++)
        {
            var at = open.Pop();
            if (at == 0 || at == head || !memory.TryReadBytes(at, node) || node[IsEnd] != 0) continue;
            int Number(ReadOnlySpan<byte> from, int place) => BitConverter.ToInt32(from[place..]);
            if (Number(node, Row) is > 0 and < MostRow and var row) found[row] = new Binding(Number(node, Keys), Number(node, Keys + 4), Number(node, Keys + 8), Number(node, Keys + 12), Number(node, Keys + 16));
            open.Push((nint)BitConverter.ToInt64(node[Left..]));
            open.Push((nint)BitConverter.ToInt64(node[Right..]));
        }

        return found;
    }

    /// <summary>What the user presses for one of the buttons of <see cref="BodyService"/>; "": nothing is set for it.</summary>
    public string Of(int button) => RowOf.TryGetValue(button, out var row) ? OfRow(row) : "";

    public string OfRow(int row)
    {
        if (!_keys.TryGetValue(row, out var binding)) return "";
        if (_isPad && binding.Pad < 0 && Together.TryGetValue(row, out var other)) return $"{OfRow(EventAction)} + {OfRow(other)}";
        return Name(binding, _isPad, _isPlayStation);
    }

    #region Names

    public static string Name(Binding b, bool isPad, bool isPlayStation = false) =>
        isPad ? PadName(b.Pad, isPlayStation) : b.Key != -1 && KeyName(b.Key) is var key and not "" ? With(b.KeyWith) + key : b.Mouse != 0 && MouseName(b.Mouse) is var mouse and not "" ? With(b.MouseWith) + mouse : "";

    private static string With(int held) => held switch { 1 => "Ctrl + ", 2 => "Alt + ", 3 => "Shift + ", _ => "" };

    private static string MouseName(int button) => button switch { 1 => "RMB", 2 => "LMB", 8 => "MMB", 9 => "Wheel up", 10 => "Wheel down", >= 3 and <= 7 => $"Mouse {button + 1}", _ => "" };

    private const int FirstKey = 70;

    /// <summary>From 70 on, in the order of the keyboard's own codes.</summary>
    private static readonly string[] KeyNames =
    [
        "Esc", "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-", "=", "Backspace", "Tab", "Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P", "[", "]", "Enter", "Ctrl", "A", "S", "D", "F", "G", "H", "J", "K", "L", ";", "'", "`",
        "Shift", "\\", "Z", "X", "C", "V", "B", "N", "M", ",", ".", "/", "Right Shift", "Num *", "Alt", "Space", "Caps Lock", "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "Num Lock", "Scroll Lock",
        "Num 7", "Num 8", "Num 9", "Num -", "Num 4", "Num 5", "Num 6", "Num +", "Num 1", "Num 2", "Num 3", "Num 0", "Num .", "", "F11", "F12"
    ];

    private static string KeyName(int key) => key switch
    {
        175 => "Num Enter", 176 => "Right Ctrl", 185 => "Num /", 187 => "Right Alt", 189 => "Home", 190 => "Up", 191 => "Page Up", 192 => "Left", 193 => "Right", 194 => "End", 195 => "Down", 196 => "Page Down", 197 => "Insert", 198 => "Delete",
        _ => key >= FirstKey && key - FirstKey < KeyNames.Length ? KeyNames[key - FirstKey] : ""
    };

    private static string PadName(int button, bool isPlayStation) => button switch
    {
        2000 => "D-pad up", 2001 => "D-pad down", 2002 => "D-pad left", 2003 => "D-pad right",
        2004 => isPlayStation ? "Cross" : "A", 2005 => isPlayStation ? "Circle" : "B", 2006 => isPlayStation ? "Square" : "X", 2007 => isPlayStation ? "Triangle" : "Y",
        2008 => isPlayStation ? "L1" : "LB", 2009 => isPlayStation ? "R1" : "RB", 2010 => "L3", 2011 => "R3", 2012 => isPlayStation ? "Touchpad" : "View", 2013 => isPlayStation ? "Options" : "Menu",
        3000 => isPlayStation ? "L2" : "LT", 3001 => isPlayStation ? "R2" : "RT", 3002 or 3003 => "Left stick", 3004 or 3005 => "Right stick",
        _ => ""
    };

    #endregion
}
