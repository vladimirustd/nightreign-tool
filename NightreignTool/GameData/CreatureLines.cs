using System.Collections.Generic;
using System.Linq;

namespace NightreignTool.GameData;

/// <summary>The creatures as the lists show them: whoever has the same name, model, health and look stands there once. The table has such rows by the dozen, one for each place and each group they
/// fight in. All rows stay known: an ID, a star or an enemy in the world still finds its own.</summary>
public sealed class CreatureLines
{
    private readonly Dictionary<int, CreatureInfo[]> _same = [];

    public CreatureLines(IReadOnlyList<CreatureInfo> all)
    {
        foreach (var group in all.GroupBy(c => (c.Name, c.Model, c.Hp, LookOf(c))))
        {
            var rows = group.OrderBy(c => c.IsMindless).ToArray(); // one with a mind of its own stands for all
            foreach (var c in rows) _same[c.Npc] = rows;
        }

        foreach (var kind in all.GroupBy(c => (c.Name, c.Model)))
        {
            var looks = kind.Select(LookOf).Distinct().ToList();
            foreach (var c in kind) c.Look = looks.Count > 1 ? $"look {looks.IndexOf(LookOf(c)) + 1} of {looks.Count}" : "";
        }

        All = all.Where(c => Of(c) == c).ToList();
    }

    /// <summary>One for each line, in the order of the names.</summary>
    public IReadOnlyList<CreatureInfo> All { get; }

    /// <summary>Everybody on the line of this one, the one who stands for them first.</summary>
    public IReadOnlyList<CreatureInfo> Same(CreatureInfo c) => _same.TryGetValue(c.Npc, out var rows) ? rows : [c];

    /// <summary>Who stands on the list for this one.</summary>
    public CreatureInfo Of(CreatureInfo c) => Same(c)[0];

    private static (uint Parts, int Clothes) LookOf(CreatureInfo c) => (c.Parts, c.Chara);
}
