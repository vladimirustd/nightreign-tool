using System;
using System.Collections.Generic;
using System.Linq;
using NightreignTool.GameData;

namespace NightreignTool.Features;

/// <summary>What a function needs of the mod that runs. Without it the function is on no page and in no search, no key runs it, and Settings says why.</summary>
public sealed partial class Catalog
{
    /// <param name="Lacks">What the mod has not.</param>
    private sealed record Need(string Lacks, Func<ModData, bool> IsThere, params string[] Functions);

    private static readonly Need[] Needs =
    [
        new("the Dancing Lion in his arena", d => HasBoss(d, Entity.Lion), "e.lionlock", "e.lionlightning", "e.lionfrost", "e.lionwind"),
        new("Gladius in his arena", d => HasBoss(d, Entity.Gladius), "e.gladiuslock", "e.gladius"),
        new("Everdark Gladius in his arena", d => HasBoss(d, Entity.EverdarkGladius), "e.edgladiuslock", "e.edgladius"),
        new("a way to call this earth", d => CanCall(d, 6071), "u.mountain"), new("a way to call this earth", d => CanCall(d, 6070), "u.crater"), new("a way to call this earth", d => CanCall(d, 6072), "u.woods"),
        new("a way to call this earth", d => CanCall(d, 6073), "u.noklateo"), new("a way to call this earth", d => CanCall(d, 6074), "u.hollow"), new("a way to call an earth", d => d.Earths.Any(e => e.CanBeCalled), "u.pass"),
        new("creatures", d => d.Creatures.Count > 0, "c.spawn", "c.target", "c.near", "c.keep", "c.clear", "c.companion", "c.keepup", "c.waves", "c.surprises", "c.surprise", "b.become", "b.random", "b.target", "b.next", "b.back", "b.stay", "b.shift", "b.thief", "b.kill", "b.killboss",
            "b.strength", "b.health", "b.damage", "b.taken", "b.poise", "b.resist", "b.onehealth", "b.side", "o.moves", "g.clone", "g.necro", "g.hydra", "g.hunted", "g.rush", "g.roll", "g.wheel"),
        new("Nightfarers who fight on their own", d => d.Creatures.Count(c => c.Chara > 0) >= 3, "c.nightfarers", "c.invade", "g.nemesis"),
        new("scarabs", d => d.Creatures.Any(c => c.Model == ViewModels.CreaturesViewModel.ScarabModel), "g.scarab"),
        new("wolves", d => ViewModels.PlayViewModel.WolfOf(d) != null, "g.wolves"),
        new("bosses of that kind", d => d.HasBosses(BossKind.Field), "k.field"), new("bosses of that kind", d => d.HasBosses(BossKind.Evergaol), "k.gaol"), new("bosses of that kind", d => d.HasBosses(BossKind.Night), "k.night"),
        new("bosses of that kind", d => d.HasBosses(BossKind.Nightlord), "k.lord"), new("bosses of that kind", d => d.HasBosses(BossKind.Place), "k.place"),
        new("bosses that the tool can tell apart", d => Enum.GetValues<BossKind>().Any(d.HasBosses), "k.all", "k.twin", "k.fair", "k.once", "c.loot"),
        new("an effect that turns enemies against each other", d => d.Means is { Frenzy: > 0, NoFrenzy: > 0 }, "c.war"),
        new("an effect that charms enemies", d => d.Means is { Charm: > 0, NoFrenzy: > 0 }, "c.allies", "c.turn"),
        new("poison, rot and the like as effects of their own", d => d.Means.Ailments.Any(a => a > 0), "g.plague", "g.ailment", "g.contagion", "g.aura"),
        new("weapons", d => d.Weapons.Count > 0, "i.give", "i.giveset", "i.random", "c.gifts", "g.lucky", "g.box", "g.wanted"),
        new("things to throw, eat and smear on", d => d.Goods.Any(g => g.Cut == ""), "g.supply"),
        new("powers of a run", d => d.Powers.Count > 0, "g.powers", "g.three"),
        new("relics", d => d.Relics.Count > 0, "x.next", "x.previous", "x.random", "x.back"),
        new("effects", d => d.Effects.Count > 0, "f.apply", "f.team", "f.remove"),
        new("maps of its expeditions", d => d.Map.Patterns.Count > 0, "o.map", "o.guide", "o.guide.kind", "q.near", "q.near.kind"),
        new("other heroes", d => d.Heroes.Count > 1, "p.hero", "p.randomhero")
    ];

    private static bool CanCall(ModData d, int flag) => d.Earths.Any(e => e.CanBeCalled && e.Flag == flag);
    private static bool HasBoss(ModData d, int entity) => d.Entities.Contains(entity);

    private readonly List<(Feature What, string Lacks)> _missing = [];

    /// <summary>For Settings: what this mod has nothing for; "": everything is there.</summary>
    public string MissingText => Pack.Current.IsEmpty || _missing.Count == 0 ? "" : string.Join("\n", _missing.GroupBy(m => m.Lacks).Select(g => $"{string.Join(", ", g.Select(m => m.What.Name))}: no {g.Key}"));

    public IReadOnlyList<Feature> Missing => [.. _missing.Select(m => m.What)];

    /// <summary>Every function that some need names is one: a word that nobody knows is a mistake in the list above.</summary>
    internal static IEnumerable<string> Needing => Needs.SelectMany(n => n.Functions);

    /// <summary>Leaves out what the mod has nothing for; its place on a line with others goes too.</summary>
    private void Fit(ModData data)
    {
        foreach (var need in Needs.Where(n => !n.IsThere(data)))
            foreach (var id in need.Functions)
                if (_all.FirstOrDefault(f => f.Id == id) is { } f)
                {
                    _missing.Add((f, need.Lacks));
                    _all.Remove(f);
                }

        foreach (var f in _all.Where(f => f.Chips.Any(c => !_all.Contains(c)))) f.Chips = [.. f.Chips.Where(_all.Contains)];
    }
}
