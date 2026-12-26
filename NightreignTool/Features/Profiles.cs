using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NightreignTool.Utilities;

namespace NightreignTool.Features;

/// <summary>Named sets of switches and numbers. One of them can be the start profile, which is put on when the first character loads.</summary>
public sealed class Profiles
{
    private const string FileName = "profiles.json";
    private readonly Catalog _catalog;
    private readonly Dictionary<string, Dictionary<string, double>> _all = new(StringComparer.OrdinalIgnoreCase);

    public Profiles(Catalog catalog)
    {
        _catalog = catalog;
        try
        {
            if (AppPaths.Load(FileName) is { } json && JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double>>>(json) is { } read)
                foreach (var (name, values) in read) _all[name] = values;
        }
        catch (JsonException)
        {
            // a damaged file: start without profiles, it is written again with the next one
        }
    }

    public IReadOnlyList<string> Names => _all.Keys.Order(StringComparer.OrdinalIgnoreCase).ToList();
    public bool Has(string name) => _all.ContainsKey(name);
    public event Action? Changed;

    /// <summary>Keeps what is on now, and the numbers that belong to it.</summary>
    public int Save(string name)
    {
        var values = Capture();
        _all[name] = values;
        Store();
        return values.Count;
    }

    /// <summary>What is on now, by the functions' names.</summary>
    public Dictionary<string, double> Capture()
    {
        var values = new Dictionary<string, double>();
        foreach (var f in _catalog.All)
            switch (f)
            {
                case Toggle { On: true, IsOption: false } t when t.Tab != "Settings":
                    values[t.Id] = 1;
                    foreach (var n in t.Values) values[n.Id] = n.Value;
                    break;
                case Number n when !double.IsNaN(n.Default) && Math.Abs(n.Value - n.Default) > 1e-3:
                    values[n.Id] = n.Value;
                    break;
                case Choice { IsSwitch: true, Index: > 0 } c:
                    values[c.Id] = c.Index;
                    break;
            }

        return values;
    }

    /// <summary>Puts a profile on: its switches on, all others off; its speeds, all others normal.</summary>
    public bool Apply(string name)
    {
        if (!_all.TryGetValue(name, out var values)) return false;
        Put(values);
        return true;
    }

    public void Put(IReadOnlyDictionary<string, double> values)
    {
        foreach (var f in _catalog.All)
            switch (f)
            {
                case Toggle { IsOption: false } t when t.Tab != "Settings":
                    foreach (var n in t.Values) if (values.TryGetValue(n.Id, out var v)) n.Value = v;
                    t.On = values.ContainsKey(t.Id);
                    break;
                case Number n when values.TryGetValue(n.Id, out var v):
                    n.Value = v;
                    break;
                case Number { Default: 1 } n: // as with "turn everything off": the frames per second stay
                    n.Value = n.Default;
                    break;
                case Choice { IsSwitch: true } c:
                    c.Index = (int)values.GetValueOrDefault(c.Id);
                    break;
            }
    }

    public void Delete(string name)
    {
        if (_all.Remove(name)) Store();
    }

    private void Store()
    {
        AppPaths.Save(FileName, JsonSerializer.Serialize(_all, new JsonSerializerOptions { WriteIndented = true }));
        Changed?.Invoke();
    }
}
