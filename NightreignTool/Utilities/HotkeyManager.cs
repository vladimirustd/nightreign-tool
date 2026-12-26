using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Windows;
using NightreignTool.Enums;
using NightreignTool.Features;
using NightreignTool.Interfaces;

namespace NightreignTool.Utilities;

/// <summary>Which key does what. A key can run several functions (a macro).</summary>
public sealed class HotkeyManager : IDisposable
{
    private const string FileName = "hotkeys.json";
    private readonly IMemoryService _memory;
    private readonly KeyboardHook _hook;
    private readonly Dictionary<HotkeyActions, Action> _actions = new();
    private Dictionary<string, string> _keys = new(); // function -> key
    private volatile Dictionary<KeyCombo, Feature[]> _map = new();
    private IReadOnlyDictionary<string, Feature> _features = new Dictionary<string, Feature>();

    public HotkeyManager(IMemoryService memory)
    {
        _memory = memory;
        _hook = new KeyboardHook(OnPressed);
        try
        {
            if (AppPaths.Load(FileName) is { } json) _keys = JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new();
        }
        catch (JsonException)
        {
            // a damaged file: start without hotkeys, the file is written again with the next one
        }
    }

    public bool Enabled
    {
        get => _hook.IsRunning;
        set
        {
            if (value) _hook.Start();
            else _hook.Stop();
            SettingsManager.Default.EnableHotkeys = value;
            SettingsManager.Default.Save();
        }
    }

    /// <summary>The game does not see a key that runs a function here.</summary>
    public bool Swallow { get => SettingsManager.Default.BlockHotkeysFromGame; set { SettingsManager.Default.BlockHotkeysFromGame = value; SettingsManager.Default.Save(); } }

    /// <summary>A function ran through its key; the window shows it, since the game is in front.</summary>
    public event Action<Feature>? Ran;

    /// <summary>The base tool's view models name their actions here; the catalog takes over those it lists.</summary>
    public void RegisterAction(HotkeyActions id, Action action) => _actions[id] = action;

    public Action Registered(HotkeyActions id) => () => { if (_actions.TryGetValue(id, out var a)) a(); };

    public void Connect(IReadOnlyDictionary<string, Feature> features)
    {
        _features = features;
        foreach (var (id, key) in _keys) if (features.TryGetValue(id, out var f)) f.Hotkey = key;
        Rebuild();
        if (SettingsManager.Default.EnableHotkeys) _hook.Start();
    }

    public void Set(Feature feature, KeyCombo combo)
    {
        feature.Hotkey = combo.ToString();
        if (feature.Hotkey == "") _keys.Remove(feature.Id);
        else _keys[feature.Id] = feature.Hotkey;
        Rebuild();
        AppPaths.Save(FileName, JsonSerializer.Serialize(_keys, new JsonSerializerOptions { WriteIndented = true }));
        if (feature.Hotkey != "" && !Enabled) Enabled = true;
    }

    public IEnumerable<Feature> UsedBy(KeyCombo combo) => _map.TryGetValue(combo, out var f) ? f : [];

    public void ClearAll()
    {
        foreach (var f in _features.Values) f.Hotkey = "";
        _keys.Clear();
        Rebuild();
        AppPaths.Save(FileName, "{}");
    }

    private void Rebuild() => _map = _features.Values.Where(f => f.Hotkey != "").GroupBy(f => KeyCombo.Parse(f.Hotkey)).ToDictionary(g => g.Key, g => g.ToArray());

    private bool OnPressed(KeyCombo combo)
    {
        if (!_map.TryGetValue(combo, out var features) || !IsGameInFront()) return false;
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            foreach (var f in features)
            {
                f.Trigger();
                Ran?.Invoke(f);
            }
        });
        return Swallow;
    }

    private bool IsGameInFront()
    {
        var game = _memory.TargetProcess;
        if (game == null) return false;
        User32.GetWindowThreadProcessId(User32.GetForegroundWindow(), out var process);
        return process == (uint)game.Id;
    }

    public void Dispose() => _hook.Dispose();
}
