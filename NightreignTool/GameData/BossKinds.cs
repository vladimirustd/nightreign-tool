using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace NightreignTool.GameData;

/// <summary>What part a boss plays in a run.</summary>
public enum BossKind
{
    None,

    /// <summary>Stands in the open.</summary>
    Field,

    /// <summary>A prisoner behind a seal.</summary>
    Evergaol,

    /// <summary>Ends the first or the second day.</summary>
    Night,

    /// <summary>Ends the expedition.</summary>
    Nightlord,

    /// <summary>Holds a camp, a fort, a ruin, a church or a basement.</summary>
    Place
}

/// <summary>Which boss is of which kind, from the mod authors' own names of the rows.</summary>
public static partial class BossKinds
{
    [GeneratedRegex(@"Evergaol|Oldest Gaol", RegexOptions.IgnoreCase)] private static partial Regex Gaol();
    [GeneratedRegex(@"Sovereign|Expedition|Phase \d|Everdark|Enhanced Boss|Shrouded, Boss|\(Boss\b|Shape of Night|- (Halberd|Spear|Mace)$", RegexOptions.IgnoreCase)] private static partial Regex Lord();
    [GeneratedRegex(@"Night (Group )?Boss|\(NB\d|Duo Night", RegexOptions.IgnoreCase)] private static partial Regex Night();
    [GeneratedRegex(@"Prelude|Spirit\)|Boss Add|Invis|Clone", RegexOptions.IgnoreCase)] private static partial Regex OnlyBeside();
    [GeneratedRegex(@"Field Boss|Random Encounter|Remembrance", RegexOptions.IgnoreCase)] private static partial Regex Field();
    [GeneratedRegex(@"\b(Basement|Blacksmith|Ruins|Fort|Church|Castle|Camp|Encampment|Cathedral|Group) (Group )?Boss\b|\((Fort|Cathedral|Castle|Castle Basement|GH Ruin)\b", RegexOptions.IgnoreCase)] private static partial Regex Place();

    private static readonly string[] Nightlords = ["Gladius", "Adel", "Gnoster", "Faurtis", "Animus", "Maris", "Libra", "Fulghor", "Caligo", "Heolstor", "Harmonia", "Straghess"];

    public static BossKind Of(string name)
    {
        if (OnlyBeside().IsMatch(name)) return BossKind.None;
        if (Gaol().IsMatch(name)) return BossKind.Evergaol;
        if (Field().IsMatch(name)) return BossKind.Field;
        if (Night().IsMatch(name)) return BossKind.Night;
        if (Nightlords.Any(n => name.Contains(n, StringComparison.Ordinal)) && Lord().IsMatch(name)) return BossKind.Nightlord;
        return Place().IsMatch(name) ? BossKind.Place : BossKind.None;
    }

    private static readonly OfPack<Dictionary<int, BossKind>> All = new(d =>
        d.EnemyNames.Select(e => (e.Key, Kind: KindIn(d, e.Key))).Where(e => e.Kind != BossKind.None).ToDictionary(e => e.Key, e => e.Kind));

    /// <summary>By the authors' name, else by where he stands.</summary>
    private static BossKind KindIn(ModData d, int npc) => Of(d.EnemyNames.GetValueOrDefault(npc, "")) is var kind and not BossKind.None ? kind : d.BossesByPlace.GetValueOrDefault(npc);

    /// <summary>A herald, a helper or a likeness of a boss, never the boss himself.</summary>
    public static bool IsOnlyBeside(int npc) => OnlyBeside().IsMatch(Pack.Current.Data.EnemyNames.GetValueOrDefault(npc, ""));

    /// <summary>The mod has some of this kind that can be brought.</summary>
    public static bool HasBosses(this ModData data, BossKind kind) => kind != BossKind.None && data.Creatures.Any(c => KindIn(data, c.Npc) == kind);

    /// <param name="npc">NpcParam.</param>
    public static BossKind Of(int npc) => All.Value.GetValueOrDefault(npc);
}
