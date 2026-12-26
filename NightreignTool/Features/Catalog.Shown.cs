using System;
using System.Linq;

namespace NightreignTool.Features;

/// <summary>What the other players of a run see of each function. Whatever this game does to a character it leads goes to all, and so do
/// effects, drops and what one wears; tables, sizes, the ring's clock, weather and event flags are each game's own.</summary>
public sealed partial class Catalog
{
    private const string OwnClock = "Each player's game runs its own ring: yours no longer fits theirs", OwnNumbers = "Your game counts with these numbers, theirs keep their own", OwnFlags = "Each game keeps its own weather and events",
        StandStill = "They see them stand; a move that had begun may run on in their games", NearYou = "For the enemies within 60 m of you", SizesNot = "Sizes and shapes are seen only by you",
        NotYou = "They see the creature walk and fight; their games do not tell them that it is you";

    private static readonly string[] ToAll =
    [
        "e.noattack", "e.nomove", "e.noai", "e.kill", "e.gladius", "e.edgladius", "e.lionlightning", "e.lionfrost", "e.lionwind",
        "t.kill", "t.maxhp", "t.customhp", "t.freezehp", "t.noai", "t.others", "t.nomove", "t.noattack", "t.reset", "t.repeat", "t.actup", "t.actdown", "t.act0", "t.act", "t.acts", "t.anim",
        "c.spawn", "c.target", "c.near", "c.keep", "k.field", "k.gaol", "k.night", "k.lord", "k.place", "k.twin", "k.all", "c.nightfarers", "c.invade", "c.war", "c.allies", "c.turn",
        "c.companion", "c.waves", "c.gifts", "g.hole", "g.wave", "g.chairs", "g.plague", "g.pull", "g.places", "g.launch", "g.health", "g.clone", "g.contagion", "g.domino", "g.lucky", "g.necro", "g.thorns", "g.aura", "g.hunted", "g.nemesis",
        "g.rush", "g.wanted", "g.scarab", "g.box", "g.supply", "g.wolves", "g.countout", "g.behind"
    ];

    private static readonly (string Id, string Note)[] InPart =
    [
        ("e.nodeath", NearYou), ("e.nodamage", NearYou), ("e.nohit", NearYou), ("e.gladiuslock", "They see the phases your game plays"), ("e.edgladiuslock", "They see the phases your game plays"), ("e.lionlock", "They see the phases your game plays"),
        ("t.on", "What you change on your target is shared; what this shows is for you"), ("t.nostagger", "It holds while your game leads the target"), ("t.speedtoggle", StandStill), ("t.speedup", StandStill), ("t.speed", StandStill), ("t.speeddown", StandStill),
        ("f.team", "The creatures on your side get it for everybody to see; the other players' heroes do not get it"),
        ("g.time", StandStill), ("g.float", StandStill), ("g.duel", StandStill), ("g.switch", StandStill), ("g.slow", "They see them move slowly; their blows may look faster than they are"), ("g.hydra", SizesNot),
        ("g.unseen", "Your line in their team list stays; whoever looks straight up may see your name in the sky"),
        ("b.become", NotYou), ("b.random", NotYou), ("b.target", NotYou), ("b.shift", NotYou), ("b.thief", NotYou), ("b.kill", NotYou), ("b.killboss", NotYou),
        ("c.surprises", SizesNot), ("c.surprise", SizesNot), ("g.roll", SizesNot), ("g.wheel", SizesNot), ("p.hero", "They see the garb and the weapons; the hero's own moves and skills only from the next expedition on"),
        ("p.randomhero", "They see the garb and the weapons; the hero's own moves and skills only from the next expedition on")
    ];

    private static readonly (string Id, string Note)[] OnlyHere =
    [
        ("r.freeze", OwnClock), ("r.speed", OwnClock), ("u.rain", "The waves go on in their games"), ("v.weather", OwnFlags), ("v.set", OwnFlags), ("v.disable", OwnFlags), ("c.enemysize", ""), ("c.mysize", ""), ("g.shape", ""), ("g.mirrors", "")
    ];

    /// <summary>Functions that touch the run and of which nobody has found out what the others see.</summary>
    public static readonly string[] NotFoundOut = ["e.deload", "u.end", "a.list"];

    private void SayWhatIsShown()
    {
        foreach (var id in ToAll) ById[id].Shown = Shown.ToAll;
        foreach (var (list, shown) in new[] { (InPart, Shown.InPart), (OnlyHere, Shown.OnlyHere) })
            foreach (var (id, note) in list)
                (ById[id].Shown, ById[id].ShownNote) = (shown, note);
        foreach (var rule in _all.Where(f => f.Id.StartsWith("rule.", StringComparison.Ordinal))) (rule.Shown, rule.ShownNote) = (Shown.OnlyHere, OwnNumbers);
    }
}
