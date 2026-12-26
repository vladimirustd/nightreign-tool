using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace NightreignTool.GameData;

/// <summary>
/// How hard the creatures' moves hit before anything scales them. The pack has it from the mod's own files (<see cref="PackBuilder"/>): the raw damage of the hardest single hit of each move, and the middle one
/// of those that a creature's mind uses, its typical blow.
/// </summary>
public sealed class BlowTable
{
    /// <param name="Typical">0: it has no blow of its own.</param>
    public sealed record Blows(int Typical, IReadOnlyDictionary<int, int> Moves)
    {
        /// <summary>How hard this move hits, beside the typical one; null: it does no damage.</summary>
        public float? Of(int move) => Typical > 0 && Moves.TryGetValue(move, out var damage) ? (float)damage / Typical : null;
    }

    private static readonly Blows None = new(0, new Dictionary<int, int>());
    private readonly Dictionary<int, Blows> _byNpc = [];

    private static readonly OfPack<BlowTable> Opened = new(_ => Read(System.Text.Encoding.UTF8.GetString(Pack.Current.Bytes(PackBuilder.BlowsEntry) ?? [])));
    public static BlowTable Current => Opened.Value;

    /// <summary>V group, typical damage, move:damage for each; N group, the creatures that have it.</summary>
    public static BlowTable Read(string text)
    {
        var table = new BlowTable();
        var groups = new Dictionary<int, Blows>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts[0] == "V") groups[int.Parse(parts[1])] = new Blows(int.Parse(parts[2]), parts.Skip(3).Select(p => p.Split(':')).ToDictionary(p => int.Parse(p[0]), p => int.Parse(p[1])));
            else if (parts[0] == "N")
                foreach (var npc in parts.Skip(2)) table._byNpc[int.Parse(npc)] = groups[int.Parse(parts[1])];
        }

        return table;
    }

    public Blows Of(int npc) => _byNpc.GetValueOrDefault(npc, None);
}
