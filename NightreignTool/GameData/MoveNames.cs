using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace NightreignTool.GameData;

/// <summary>
/// What the moves of the creatures are called. No file of the game names a move, so most of the names in <c>Assets/names.txt</c> tell how it swings in the creature's own animations. They hold wherever a creature
/// has these same animations (<c>names.marks.txt</c>); with others, as a mod's own creatures have, its moves are described by what is known of them. No creature has two moves of one name.
/// </summary>
public sealed class MoveNames
{
    private readonly Dictionary<(int Npc, int Set), Dictionary<int, string>> _tables = [];
    private readonly Dictionary<int, int> _first = []; // the set of moves a creature comes with: what another set does not name itself is called as there

    private static MoveNames? _current;
    public static MoveNames Current => _current ??= Open();

    private static MoveNames Open() => Read(Asset("names.txt"));
    private static string Asset(string name) => System.Text.Encoding.UTF8.GetString(PackBuilder.Asset(name));

    /// <summary>The model of each creature of this mod whose animations are those that the names were made for.</summary>
    private static readonly OfPack<HashSet<int>> Same = new(d =>
    {
        var made = Marks(Asset("names.marks.txt"));
        var own = Marks(System.Text.Encoding.UTF8.GetString(Pack.Current.Bytes(PackBuilder.MarksEntry) ?? []));
        var models = own.Where(m => made.GetValueOrDefault(m.Key) == m.Value).Select(m => m.Key).ToHashSet();
        return d.Creatures.Where(c => models.Contains(c.Model)).Select(c => c.Npc).ToHashSet();
    });

    private static Dictionary<int, string> Marks(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(l => l[0] != '#').Select(l => l.Split(' ')).Where(l => l.Length == 2).ToDictionary(l => int.Parse(l[0]), l => l[1]);

    private static readonly OfPack<ConcurrentDictionary<(int Npc, int Set), Dictionary<int, string>>> Described = new(_ => new());

    /// <summary>What a creature's move is called, in every mod.</summary>
    public static string NameOf(CreatureInfo who, int set, int move) =>
        Known(who.Npc, set, move) ?? Described.Value.GetOrAdd((who.Npc, set), _ => Describe(who, set)).GetValueOrDefault(move) ?? MoveTable.NameOf(move, MoveTable.Current.Of(who.Model)?.GetValueOrDefault(move, MoveTable.Blow) ?? MoveTable.Blow);

    /// <summary>By what its files say of a move: whether it leaves the ground, how far it goes, how hard it hits beside the creature's middle blow. Those of one kind are counted.</summary>
    private static Dictionary<int, string> Describe(CreatureInfo who, int set)
    {
        var words = (MoveTable.Current.Of(who.Model) ?? new Dictionary<int, char>()).Keys.Order().Where(m => Known(who.Npc, set, m) == null).Select(m => (Move: m, Word: Word(KeyPlanner.FeelOf(who, set, m)))).ToList();
        var names = new Dictionary<int, string>();
        foreach (var same in words.GroupBy(w => w.Word))
        {
            var count = same.Count();
            foreach (var ((move, word), i) in same.Select((w, i) => (w, i))) names[move] = count == 1 ? word : $"{word} {i + 1}";
        }

        return names;
    }

    private static string Word(KeyPlanner.Feel f) => f.Kind switch
    {
        MoveTable.End => "Its own end",
        MoveTable.Phase => "Change of phase",
        MoveTable.Grab => f.High >= 1.2f ? "Leaping grab" : "Grab",
        MoveTable.Shot => f.High >= 1.2f ? "Shot from the air" : f.Hard >= 1.6f ? "Heavy shot" : "Shot",
        MoveTable.Effect => f.IsRite ? "Roar or blessing" : f.IsEvasion ? "Way out" : "Something for itself",
        _ when f.High >= 6 => "Blow from high above",
        _ when f.IsLeap => "Leaping blow",
        _ when f.IsDash => "Charge",
        _ when f.Seconds >= 6 => "Long series of blows",
        _ => f.Hard switch { >= 1.8f => "Crushing blow", >= 1.3f => "Heavy blow", > 0 and <= 0.6f => "Light blow", > 0 => "Blow", _ => "Move without a blow" }
    };

    /// <summary>W every name once; T table, move:name for each; C table, set of moves, the creatures that have it.</summary>
    public static MoveNames Read(string text)
    {
        var names = new MoveNames();
        string[] words = [];
        var tables = new Dictionary<int, Dictionary<int, string>>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith("W ", StringComparison.Ordinal))
            {
                words = line[2..].Split('|');
                continue;
            }

            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts[0] == "T") tables[int.Parse(parts[1])] = parts.Skip(2).Select(p => p.Split(':')).ToDictionary(p => int.Parse(p[0]), p => words[int.Parse(p[1])]);
            else if (parts[0] == "C")
                foreach (var npc in parts.Skip(3).Select(int.Parse))
                {
                    var set = int.Parse(parts[2]);
                    names._tables[(npc, set)] = tables[int.Parse(parts[1])];
                    names._first.TryAdd(npc, set);
                }
        }

        return names;
    }

    /// <summary>What the table calls it; null: it does not know it, or the creature has other animations in this mod.</summary>
    public static string? Known(int npc, int set, int move) => Same.Value.Contains(npc) ? Current.Of(npc, set, move) : null;

    /// <summary>What a creature's move is called while it fights in this way; null: the table does not know it.</summary>
    public string? Of(int npc, int set, int move) =>
        (_tables.GetValueOrDefault((npc, set)) ?? (_first.TryGetValue(npc, out var first) ? _tables[(npc, first)] : null))?.GetValueOrDefault(move);
}
