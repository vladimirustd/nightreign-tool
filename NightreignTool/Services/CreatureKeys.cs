using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NightreignTool.Utilities;

namespace NightreignTool.Services;

/// <summary>
/// Which moves the user has put on which key of each creature he can be, and what he calls them. Kept by the creature's model, for its attacks belong to that; a creature that fights
/// another way after a change of its phase can have other keys for that, else those of its first way count.
/// </summary>
public sealed class CreatureKeys
{
    private const string File = "creature keys.json";

    /// <summary>In the file the keys have names, for whoever wants to look into it.</summary>
    private static readonly Dictionary<int, string> Names = new()
    {
        [BodyService.R1] = "Attack", [BodyService.R2] = "StrongAttack", [BodyService.L1] = "Guard", [BodyService.L2] = "Skill", [BodyService.Skill] = "CharacterSkill", [BodyService.Ultimate] = "UltimateArt",
        [BodyService.Jump] = "Jump", [BodyService.Item] = "UseItem", [BodyService.Step] = "Dodge", [BodyService.NextRight] = "SwitchRight", [BodyService.NextLeft] = "SwitchLeft"
    };

    private sealed record Kept(Dictionary<string, Dictionary<string, int[]>> Keys, Dictionary<string, Dictionary<int, string>> Moves);

    private readonly Dictionary<string, Dictionary<int, int[]>> _keys = [];
    private readonly Dictionary<int, Dictionary<int, string>> _names = [];

    public CreatureKeys()
    {
        try
        {
            if (AppPaths.LoadForMod(File) is not { } json || JsonSerializer.Deserialize<Kept>(json) is not { } kept) return;
            foreach (var (who, keys) in kept.Keys ?? [])
                _keys[who] = keys.Where(k => k.Value != null && Names.ContainsValue(k.Key)).ToDictionary(k => Names.First(n => n.Value == k.Key).Key, k => Fit(k.Value));
            foreach (var (who, moves) in kept.Moves ?? [])
                if (int.TryParse(who, out var model)) _names[model] = moves.Where(m => !string.IsNullOrWhiteSpace(m.Value)).ToDictionary(m => m.Key, m => m.Value);
        }
        catch (JsonException)
        {
            // a damaged file: every key as it is dealt; the file is written anew with the next change
        }
    }

    private static string Place(int model, int set) => set == 0 ? $"{model}" : $"{model}/{set}";

    /// <summary>More than one key can hold is left out.</summary>
    private static int[] Fit(IEnumerable<int> moves) => moves.Where(m => m is > 0 and < 1_000_000).Take(BodyService.Longest).ToArray();

    /// <summary>The user's keys for this creature in this way of fighting: button, and its moves one after the other. No moves: the key does nothing. A button that is not there is dealt by the tool.</summary>
    public IReadOnlyDictionary<int, int[]> Of(int model, int set) => _keys.GetValueOrDefault(Place(model, set)) ?? _keys.GetValueOrDefault(Place(model, 0)) ?? [];

    /// <summary>It has keys of its own for this way of fighting, and does not only use those of the first one.</summary>
    public bool HasOwn(int model, int set) => _keys.ContainsKey(Place(model, set));

    /// <param name="moves">null: the tool deals this key again.</param>
    public void Put(int model, int set, int button, IEnumerable<int>? moves)
    {
        if (!Names.ContainsKey(button)) return;
        var place = Place(model, set);
        if (!_keys.TryGetValue(place, out var keys)) _keys[place] = keys = Of(model, set).ToDictionary(k => k.Key, k => k.Value); // the second way of fighting begins with the keys of the first one
        if (moves == null) keys.Remove(button);
        else keys[button] = Fit(moves);
        if (keys.Count == 0 && set == 0) _keys.Remove(place);
        Store();
    }

    /// <summary>All keys of this creature are dealt by the tool again, in every way it fights: those of the first one would else count in the others.</summary>
    public void Forget(int model)
    {
        var its = _keys.Keys.Where(k => k == Place(model, 0) || k.StartsWith($"{model}/", StringComparison.Ordinal)).ToList();
        foreach (var place in its) _keys.Remove(place);
        if (its.Count > 0) Store();
    }

    /// <summary>What the user calls a move; "": he has not named it.</summary>
    public string NameOf(int model, int move) => _names.GetValueOrDefault(model)?.GetValueOrDefault(move) ?? "";

    public void Call(int model, int move, string name)
    {
        name = name.Trim();
        if (name == NameOf(model, move)) return;
        if (name == "")
        {
            if (_names.TryGetValue(model, out var had) && had.Remove(move) && had.Count == 0) _names.Remove(model);
        }
        else
        {
            if (!_names.TryGetValue(model, out var names)) _names[model] = names = [];
            names[move] = name;
        }

        Store();
    }

    private void Store() => AppPaths.SaveForMod(File, JsonSerializer.Serialize(new Kept(_keys.ToDictionary(k => k.Key, k => k.Value.OrderBy(b => b.Key).ToDictionary(b => Names[b.Key], b => b.Value)), _names.ToDictionary(n => $"{n.Key}", n => n.Value)),
        new JsonSerializerOptions { WriteIndented = true }));
}
