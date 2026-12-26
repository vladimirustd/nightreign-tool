using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Windows.Media;
using NightreignTool.GameData;

namespace NightreignTool.ViewModels;

/// <summary>What each panel could say: for its picture on the Overlay page, and while it is moved without a game.</summary>
public static class PanelSamples
{
    private static readonly Dictionary<Panel, PanelContent> Made = [];

    public static PanelContent Of(Panel panel) => Made.TryGetValue(panel, out var made) ? made : Made[panel] = Make(panel);

    private static ImageSource? Status(int nth) => Pack.Current.Data.Powers.Select(p => Pack.Current.Status(p.Icon)).Where(p => p != null).Skip(nth).FirstOrDefault();
    private static ImageSource? Church => Pack.Current.Menu(42000);

    private static PanelContent Make(Panel panel) => panel switch
    {
        Panel.Target => new([
            new("Crucible Knight", "12 m", Tone.Title), new("4,210 of 9,800", "43 %", Tone.Bad, 0.43), new("Poise", "57", Tone.Warn, 0.7),
            .. OverlayViewModel.Weaknesses([1, 1.1f, 0.9f, 1, 1.2f, 0.6f, 1.35f, 1]), new("Scarlet Rot", "60 %", Tone.Warn, 0.6), new("Frost", "87 %", Tone.Warn, 0.87)
        ]),
        Panel.Boss => new([new("Tree Sentinel", "24,310 of 38,900   62 %", Tone.Bad, 0.62), new("Poise", "80", Tone.Warn, 0.8)]),
        Panel.Bosses => new([new("Tree Sentinel", "62 %", Tone.Bad, 0.62), new("Bell Bearing Hunter", "7 %", Tone.Bad, 0.07)]),
        Panel.Team => new([new("Player 2", "34 m", Tone.Good, 0.9, -40), new("Player 3", "down, 128 m", Tone.Bad, 0, 150)]),
        Panel.Guide => new([new("Next ring", "85 m to go", Tone.Warn, null, 20), new("Church", "64 m", Tone.Plain, null, -90, Church), new("Field boss: Tree Sentinel", "310 m", Tone.Plain, null, 175)]),
        Panel.Meter => new([new("This fight", "1:24", Tone.Title), new("Damage", "48,230"), new("Per second", "574"), new("Enemies fallen", "41, 3 bosses", Tone.Dim), new("You have fallen", "1", Tone.Dim)]),
        Panel.Effects => new([new("Uplifting Aromatic", "4 s", Tone.Warn, null, null, Status(0)), new("Golden Vow", "52 s", Tone.Plain, null, null, Status(3))]),
        Panel.Health => new([new("Low health", "18 %", Tone.Bad, 0.18)]),
        Panel.You => new([new("Health", "820 of 1,120", Tone.Good, 0.73), new("Focus", "96 of 140", Tone.Cool, 0.69), new("Skill", "ready", Tone.Good), new("Ultimate art", "64 %", Tone.Dim, 0.64)]),
        Panel.Buildup => new([new("Bleeding", "72 %", Tone.Warn, 0.72), new("Frost", "31 %", Tone.Warn, 0.31)]),
        Panel.Active => new([new("On now", "3", Tone.Title), new("No Death"), new("Auto Heal"), new("Ring Speed", "0.5x")]),
        Panel.Clock => new([new("The ring moves in 2:41", "14:32", Tone.Title), new("Night 1: Godfrey", "South of Castle", Tone.Dim)]),
        Panel.Moves => new([
            new("Starscourge Radahn", "73 %", Tone.Title, 0.73), new("Leaping overhead slash +2", Keys: "LMB"), new("Slash from the left", Keys: "Ctrl+LMB"), new("Slow charging overhead slash, right hand", Keys: "Q"),
            new("Meteor", Keys: "R"), new("Page 1 of 5", "", Tone.Dim)
        ]),
        Panel.Radar => new([]) { Blips = [new Blip(10, 20, Tone.Warn, false), new Blip(18, 24, Tone.Warn, false), new Blip(-30, 5, Tone.Bad, true), new Blip(4, -12, Tone.Good, true)] },
        Panel.Compass => new([])
        {
            Marks = [new(-70, Tone.Title, "W"), new(-25, Tone.Dim, "NW"), new(20, Tone.Title, "N"), new(65, Tone.Dim, "NE"), new(-48, Tone.Plain, "64", Church), new(-8, Tone.Bad), new(38, Tone.Good, "34"), new(80, Tone.Warn, "85")]
        },
        Panel.Map => new([])
        {
            Map = new Spot(Pack.Current.Map(0), new Vector2(620, 700), 0.6f, MapPlaces.Of(Pack.Current.Data, Pack.Current.Data.Map.Patterns.First().Value).Where(p => Vector2.Distance(p.At, new Vector2(620, 700)) < 260).Select(p => (p.At, Pack.Current.Menu(p.Icon))).ToList(),
                [(new Vector2(660, 640), Tone.Good), (new Vector2(700, 745), Tone.Bad)], (new Vector2(690, 640), 120))
        },
        _ => new([])
    };
}
