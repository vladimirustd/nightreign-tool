using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Windows.Media;
using NightreignTool.Enums;
using NightreignTool.GameData;
using NightreignTool.Interfaces;
using NightreignTool.Services;
using NightreignTool.Utilities;

namespace NightreignTool.ViewModels;

/// <summary>The small panels that can lie over the game.</summary>
public enum Panel { Target, Bosses, Team, Radar, Guide, Meter, Effects, Health, Cross, Moves, Boss, You, Buildup, Active, Compass, Map, Clock }

/// <summary>How a line of a panel is meant.</summary>
public enum Tone { Plain, Title, Dim, Good, Warn, Bad, Cool }

/// <summary>One line of a panel.</summary>
/// <param name="Side">At its right end.</param>
/// <param name="Share">Length of a bar under it, 0 to 1.</param>
/// <param name="Turn">Degrees of an arrow, 0 is straight ahead, clockwise.</param>
/// <param name="Keys">What is pressed for it, before the text: all lines of a panel have the same room for that.</param>
/// <param name="IsPad">They are the controller's.</param>
public sealed record PanelLine(string Text, string Side = "", Tone Tone = Tone.Plain, double? Share = null, double? Turn = null, ImageSource? Icon = null, string Keys = "", bool IsPad = false);

/// <summary>Somebody on the radar: metres to the right of the player and ahead of him.</summary>
public sealed record Blip(float Right, float Ahead, Tone Tone, bool IsBig);

/// <summary>Something on the compass or the small map.</summary>
/// <param name="Turn">Degrees from straight ahead, clockwise.</param>
/// <param name="Name">A direction's letter, or how far it is.</param>
public sealed record Mark(double Turn, Tone Tone, string Name = "", ImageSource? Icon = null);

/// <summary>The small map: the picture, where the player stands on it and looks to, the places near, the ring.</summary>
public sealed record Spot(ImageSource? Picture, Vector2 Me, float Angle, IReadOnlyList<(Vector2 At, ImageSource? Icon)> Places, IReadOnlyList<(Vector2 At, Tone Tone)> Others, (Vector2 At, float Radius)? Ring);

/// <summary>What a panel has to show; which part of it depends on the panel.</summary>
public sealed record PanelContent(IReadOnlyList<PanelLine> Lines)
{
    public IReadOnlyList<Blip> Blips { get; init; } = [];
    public IReadOnlyList<Mark> Marks { get; init; } = [];
    public Spot? Map { get; init; }

    public bool Equals(PanelContent? other) => other != null && Lines.SequenceEqual(other.Lines) && Blips.SequenceEqual(other.Blips) && Marks.SequenceEqual(other.Marks)
        && (Map == other.Map || Map is { } a && other.Map is { } b && a.Picture == b.Picture && a.Me == b.Me && Math.Abs(a.Angle - b.Angle) < 0.01f && a.Ring == b.Ring && a.Places.SequenceEqual(b.Places) && a.Others.SequenceEqual(b.Others));
    public override int GetHashCode() => Lines.Count;
}

public sealed record OverlayParts(IPlayerService Player, IChrInsService Characters, ISpEffectService Effects, ITargetService Target, TargetViewModel TargetPage, EffectsViewModel EffectsPage, EnemyWatch Foes, FightMeter Meter,
    RunViewModel Run, Action<string> Tell)
{
    /// <summary>What the player is, and what his keys do as that; null: he is himself.</summary>
    public Func<Shape?>? Shape { get; init; }

    /// <summary>What the tool has on: a name, and its number or choice.</summary>
    public Func<IEnumerable<(string Name, string State)>>? OnNow { get; set; }
}

/// <summary>What the panels over the game say. All of it is only read; a panel that is off costs nothing.</summary>
public sealed class OverlayViewModel : BaseViewModel
{
    private const string File = "overlay.json";
    private const int DrawEveryTicks = 3, EffectsEveryTicks = 12, MostBosses = 4, MostPlaces = 4, MostEffects = 9, LowHealthPercent = 30, MostOnNow = 10, SoonSeconds = 30;
    public const float RadarReach = 60;
    private const float BossReach = 90, AnnounceReach = 70, Visited = 30, MapReach = 260;

    private readonly OverlayParts _p;

    public Func<IEnumerable<(string Name, string State)>>? OnNow { set => _p.OnNow = value; }

    private readonly HashSet<long> _announced = [];
    private readonly HashSet<int> _visited = [];
    private bool _ready;
    private int _tick, _pattern = -1;
    private IReadOnlyList<MapPlace> _places = [];
    private IReadOnlyList<PanelLine> _effects = [];

    public OverlayViewModel(OverlayParts parts, IStateService states, IGameTickService ticks)
    {
        _p = parts;
        _on[(int)Panel.Moves] = true; // nobody can know a creature's keys: this one is only there while the player is a creature
        Read();
        states.Subscribe(State.FadedIn, () =>
        {
            _ready = true;
            if (IsOn(Panel.Target)) FollowTarget();
        });
        states.Subscribe(State.NotLoaded, () =>
        {
            _ready = false;
            _announced.Clear();
            Moved?.Invoke();
        });
        parts.Foes.Askers.Add(() => AnnouncesBosses || TellsOfFalls || IsOn(Panel.Boss) || IsOn(Panel.Compass) || IsOn(Panel.Map) || IsOn(Panel.Target) || IsOn(Panel.Bosses) || IsOn(Panel.Team) || IsOn(Panel.Radar) || IsOn(Panel.Meter));
        parts.Run.ExpeditionStarted += () =>
        {
            parts.Meter.Restart();
            _visited.Clear();
        };
        ticks.Subscribe(Tick);
    }

    /// <summary>The panels have something new to say, or one went on or off.</summary>
    public event Action? Moved;

    #region Which panels

    private readonly bool[] _on = new bool[Enum.GetValues<Panel>().Length];

    public bool IsOn(Panel panel) => _on[(int)panel];

    /// <summary>It has something to show now.</summary>
    public bool IsWanted(Panel panel) => IsOn(panel) && (IsArranging || _ready && _p.Player.GetPlayerIns() != 0 && (panel != Panel.Moves || _p.Shape?.Invoke() != null));

    private void Set(Panel panel, bool on, string property)
    {
        if (_on[(int)panel] == on) return;
        _on[(int)panel] = on;
        if (panel == Panel.Target && on && _ready) FollowTarget();
        OnPropertyChanged(property);
        Keep();
        Moved?.Invoke();
    }

    /// <summary>The target is only known while the Target page follows it.</summary>
    private void FollowTarget()
    {
        if (!_p.TargetPage.IsTargetOptionsEnabled) _p.TargetPage.IsTargetOptionsEnabled = true;
    }

    public bool ShowsTarget { get => IsOn(Panel.Target); set => Set(Panel.Target, value, nameof(ShowsTarget)); }
    public bool ShowsBosses { get => IsOn(Panel.Bosses); set => Set(Panel.Bosses, value, nameof(ShowsBosses)); }
    public bool ShowsTeam { get => IsOn(Panel.Team); set => Set(Panel.Team, value, nameof(ShowsTeam)); }
    public bool ShowsRadar { get => IsOn(Panel.Radar); set => Set(Panel.Radar, value, nameof(ShowsRadar)); }
    public bool ShowsGuide { get => IsOn(Panel.Guide); set => Set(Panel.Guide, value, nameof(ShowsGuide)); }
    public bool ShowsMeter { get => IsOn(Panel.Meter); set => Set(Panel.Meter, value, nameof(ShowsMeter)); }
    public bool ShowsEffects { get => IsOn(Panel.Effects); set => Set(Panel.Effects, value, nameof(ShowsEffects)); }
    public bool WarnsOfLowHealth { get => IsOn(Panel.Health); set => Set(Panel.Health, value, nameof(WarnsOfLowHealth)); }
    public bool ShowsCross { get => IsOn(Panel.Cross); set => Set(Panel.Cross, value, nameof(ShowsCross)); }
    public bool ShowsBoss { get => IsOn(Panel.Boss); set => Set(Panel.Boss, value, nameof(ShowsBoss)); }
    public bool ShowsYou { get => IsOn(Panel.You); set => Set(Panel.You, value, nameof(ShowsYou)); }
    public bool ShowsBuildup { get => IsOn(Panel.Buildup); set => Set(Panel.Buildup, value, nameof(ShowsBuildup)); }
    public bool ShowsActive { get => IsOn(Panel.Active); set => Set(Panel.Active, value, nameof(ShowsActive)); }
    public bool ShowsCompass { get => IsOn(Panel.Compass); set => Set(Panel.Compass, value, nameof(ShowsCompass)); }
    public bool ShowsMap { get => IsOn(Panel.Map); set => Set(Panel.Map, value, nameof(ShowsMap)); }
    public bool ShowsClock { get => IsOn(Panel.Clock); set => Set(Panel.Clock, value, nameof(ShowsClock)); }
    public bool ShowsMoves { get => IsOn(Panel.Moves); set => Set(Panel.Moves, value, nameof(ShowsMoves)); }

    private bool _announcesBosses;
    public bool AnnouncesBosses { get => _announcesBosses; set { if (SetProperty(ref _announcesBosses, value)) Keep(); } }

    private bool _tellsOfFalls;
    /// <summary>A line when another player goes down.</summary>
    public bool TellsOfFalls { get => _tellsOfFalls; set { if (SetProperty(ref _tellsOfFalls, value)) Keep(); } }

    private bool _tellsOfRing;
    /// <summary>A line half a minute before the ring moves.</summary>
    public bool TellsOfRing { get => _tellsOfRing; set { if (SetProperty(ref _tellsOfRing, value)) Keep(); } }

    /// <summary>Panels that go well together.</summary>
    public static IReadOnlyList<(string Name, string Hint, Panel[] Panels)> Sets { get; } =
    [
        ("Quiet", "Only what one needs to know: the clock, and a line when your health is low", [Panel.Clock, Panel.Health]),
        ("Explorer", "For the way: compass, small map, clock, your team", [Panel.Compass, Panel.Map, Panel.Clock, Panel.Team, Panel.Health]),
        ("Boss Fight", "For a fight: the boss's bar, what you lock on to, your build-up and effects, the fight meter", [Panel.Boss, Panel.Target, Panel.Buildup, Panel.Effects, Panel.Meter, Panel.Health]),
        ("Everything", "Every panel at once, to see what there is", [.. Enum.GetValues<Panel>()]),
        ("Nothing", "No panel at all; your creature's moves stay", [])
    ];

    /// <summary>Exactly these panels; that of a creature's moves stays as it is.</summary>
    public void Use(IReadOnlyCollection<Panel> panels)
    {
        foreach (var panel in Enum.GetValues<Panel>())
            if (panel != Panel.Moves) Set(panel, panels.Contains(panel), PropertyOf(panel));
    }

    private static string PropertyOf(Panel panel) => panel switch { Panel.Health => nameof(WarnsOfLowHealth), _ => $"Shows{panel}" };

    #endregion

    #region How they look

    private double _scale = 1;
    public double Scale { get => _scale; set { if (SetProperty(ref _scale, Math.Clamp(value, 0.7, 2))) KeepAndMove(); } }

    private double _strength = 0.75;
    /// <summary>How dark the panels' ground is.</summary>
    public double Strength { get => _strength; set { if (SetProperty(ref _strength, Math.Clamp(value, 0, 1))) KeepAndMove(); } }

    private void KeepAndMove()
    {
        Keep();
        Moved?.Invoke();
    }

    private bool _isArranging;
    /// <summary>The panels can be taken with the mouse and moved.</summary>
    public bool IsArranging { get => _isArranging; set { if (SetProperty(ref _isArranging, value)) Moved?.Invoke(); } }

    /// <summary>Shares of the game's window: that point of a panel lies on that point of the window.</summary>
    private static readonly Dictionary<Panel, Vector2> Home = new()
    {
        [Panel.Target] = new(0.5f, 0.075f), [Panel.Bosses] = new(0.99f, 0.27f), [Panel.Team] = new(0.01f, 0.3f), [Panel.Radar] = new(0.99f, 0.62f), [Panel.Guide] = new(0.01f, 0.46f),
        [Panel.Meter] = new(0.99f, 0.44f), [Panel.Effects] = new(0.01f, 0.7f), [Panel.Health] = new(0.5f, 0.66f), [Panel.Cross] = new(0.5f, 0.5f), [Panel.Moves] = new(0.99f, 0.8f),
        [Panel.Boss] = new(0.5f, 0.86f), [Panel.You] = new(0.01f, 0.88f), [Panel.Buildup] = new(0.5f, 0.74f), [Panel.Active] = new(0.01f, 0.14f), [Panel.Compass] = new(0.5f, 0.008f), [Panel.Map] = new(0.99f, 0.02f), [Panel.Clock] = new(0.28f, 0.01f)
    };

    private readonly Dictionary<Panel, double> _sizes = [];

    /// <summary>How large this panel is besides the size of all.</summary>
    public double SizeOf(Panel panel) => _sizes.GetValueOrDefault(panel, 1);

    public void SetSize(Panel panel, double size)
    {
        size = Math.Round(Math.Clamp(size, 0.6, 2.5), 2);
        if (Math.Abs(size - SizeOf(panel)) < 0.001) return;
        _sizes[panel] = size;
        Resized?.Invoke(panel);
        KeepAndMove();
    }

    public event Action<Panel>? Resized;

    private readonly Dictionary<Panel, Vector2> _moved = [];

    public Vector2 PlaceOf(Panel panel) => _moved.GetValueOrDefault(panel, Home[panel]);

    public void PutAt(Panel panel, Vector2 share)
    {
        _moved[panel] = Vector2.Clamp(share, Vector2.Zero, Vector2.One);
        Keep();
    }

    public void PutBack()
    {
        _moved.Clear();
        foreach (var panel in _sizes.Keys.ToList()) SetSize(panel, 1);
        KeepAndMove();
    }

    /// <summary>What is kept from one start of the tool to the next.</summary>
    private sealed record Kept(string[] On, double Scale, double Strength, bool Announces, int Guide, Dictionary<string, float[]> Places, bool HidesMoves = false, Dictionary<string, double>? Sizes = null, bool Falls = false, bool Ring = false);

    private bool _isReading;

    private void Keep()
    {
        if (_isReading) return;
        AppPaths.Save(File, JsonSerializer.Serialize(new Kept([.. Enum.GetValues<Panel>().Where(IsOn).Select(p => p.ToString())], Scale, Strength, AnnouncesBosses, GuideKind, _moved.ToDictionary(m => m.Key.ToString(), m => new[] { m.Value.X, m.Value.Y }), !IsOn(Panel.Moves), _sizes.ToDictionary(m => m.Key.ToString(), m => m.Value), TellsOfFalls, TellsOfRing)));
    }

    private void Read()
    {
        _isReading = true;
        try
        {
            if (AppPaths.Load(File) is not { } json || JsonSerializer.Deserialize<Kept>(json) is not { } kept) return;
            (Scale, Strength, AnnouncesBosses, GuideKind) = (kept.Scale, kept.Strength, kept.Announces, kept.Guide);
            foreach (var name in kept.On ?? [])
                if (Enum.TryParse<Panel>(name, out var panel)) _on[(int)panel] = true;
            _on[(int)Panel.Moves] = !kept.HidesMoves;
            (TellsOfFalls, TellsOfRing) = (kept.Falls, kept.Ring);
            foreach (var (name, size) in kept.Sizes ?? [])
                if (Enum.TryParse<Panel>(name, out var panel)) _sizes[panel] = Math.Clamp(size, 0.6, 2.5);
            foreach (var (name, at) in kept.Places ?? [])
                if (Enum.TryParse<Panel>(name, out var panel) && at.Length == 2) _moved[panel] = Vector2.Clamp(new Vector2(at[0], at[1]), Vector2.Zero, Vector2.One);
        }
        catch (JsonException)
        {
            // a damaged file: every panel is off and at home
        }
        finally
        {
            _isReading = false;
        }
    }

    #endregion

    private void Tick()
    {
        if (!_ready || ++_tick % DrawEveryTicks != 0) return;
        if (AnnouncesBosses) Announce();
        if (TellsOfFalls) TellFalls();
        if (TellsOfRing) TellRing();
        if (IsOn(Panel.Guide)) Visit();
        if (IsOn(Panel.Effects) && _tick % EffectsEveryTicks == 0) _effects = ReadEffects();
        var isAny = Enum.GetValues<Panel>().Any(IsWanted);
        if (isAny || _wasAny) Moved?.Invoke(); // once more after the last one has gone
        _wasAny = isAny;
    }

    private bool _wasAny;

    private void Announce()
    {
        foreach (var foe in _p.Foes.All)
            if (foe is { IsBoss: true, IsAwake: true, IsOwn: false, Distance: < AnnounceReach } && _announced.Add(foe.Handle))
                _p.Tell($"{NameOf(foe)}, {foe.Distance:0} m away, {foe.Hp:n0} health");
    }

    private readonly HashSet<nint> _down = [];

    private void TellFalls()
    {
        foreach (var (f, i) in _p.Foes.Players.Select((f, i) => (f, i)))
            if (f.Hp > 0) _down.Remove(f.Who);
            else if (_down.Add(f.Who)) _p.Tell($"Player {i + 2} is down, {f.Distance:0} m away");
    }

    private TimeSpan _toldRing;

    private void TellRing()
    {
        if (_p.Run is not { IsInRun: true, RingMovesIn: { TotalSeconds: > 0 and < SoonSeconds } soon, Stage: { } stage } || stage.Start == _toldRing) return;
        _toldRing = stage.Start;
        _p.Tell($"The ring moves in {soon.TotalSeconds:0} seconds");
    }

    public static string NameOf(EnemyWatch.Foe foe) => (Pack.Current.Data.EnemyNames.GetValueOrDefault(foe.Npc) ?? Pack.Current.Data.ModelNames.GetValueOrDefault(foe.Model) ?? $"c{foe.Model:D4}").Split(" (")[0];

    /// <summary>Degrees from where somebody looks to a point: 0 ahead, 90 to his right.</summary>
    public static double TurnTo(float look, Vector3 way) => Around(MathF.Atan2(way.X, way.Z) - look - MathF.PI);

    private static double Around(double turn) => Math.IEEERemainder(turn, Math.Tau) * 180 / Math.PI;

    #region What each one says

    /// <summary>What a panel shows now; null: nothing, it is not there.</summary>
    public PanelContent? ContentOf(Panel panel)
    {
        switch (panel)
        {
            case Panel.Cross:
                return new PanelContent([]);
            case Panel.Radar:
                return new PanelContent([]) { Blips = Blips() };
            case Panel.Compass when _ready:
                return new PanelContent([]) { Marks = Marks() };
            case Panel.Map when _ready && MapSpot() is { } spot:
                return new PanelContent([]) { Map = spot };
            case Panel.Compass or Panel.Map:
                return IsArranging ? PanelSamples.Of(panel) : null;
            default:
                var lines = Lines(panel);
                return lines.Count == 0 ? null : new PanelContent(lines);
        }
    }

    /// <summary>The lines of a panel made of lines; none: it is not shown.</summary>
    public IReadOnlyList<PanelLine> Lines(Panel panel)
    {
        if (IsArranging && !_ready) return PanelSamples.Of(panel).Lines;
        IReadOnlyList<PanelLine> lines = panel switch
        {
            Panel.Target => TargetLines(),
            Panel.Bosses => BossLines(),
            Panel.Team => TeamLines(),
            Panel.Guide => GuideLines(),
            Panel.Meter => MeterLines(),
            Panel.Effects => _effects,
            Panel.Health => HealthLines(),
            Panel.Moves => MoveLines(_p.Shape?.Invoke()),
            Panel.Boss => BossBar(),
            Panel.You => YouLines(),
            Panel.Buildup => Buildup(_p.Characters.GetAllResistances(_p.Player.GetPlayerIns())).ToList(),
            Panel.Active => ActiveLines(),
            Panel.Clock => ClockLines(),
            _ => []
        };
        return lines.Count == 0 && IsArranging ? PanelSamples.Of(panel).Lines : lines;
    }

    private static readonly string[] DamageKinds = ["Standard", "Slash", "Strike", "Pierce", "Magic", "Fire", "Lightning", "Holy"];

    private List<PanelLine> TargetLines()
    {
        var who = _p.Target.GetTargetChrIns();
        var foe = who == 0 ? null : _p.Foes.All.FirstOrDefault(f => f.Who == who);
        if (foe == null) return [];
        int hp = _p.Characters.GetCurrentHp(who), most = Math.Max(1, _p.Characters.GetMaxHp(who));
        var lines = new List<PanelLine>
        {
            new(NameOf(foe), $"{foe.Distance:0} m", Tone.Title),
            new($"{hp:n0} of {most:n0}", $"{(double)hp / most:P0}", Tone.Bad, (double)hp / most)
        };
        float poise = _p.Characters.GetCurrentPoise(who), mostPoise = _p.Characters.GetMaxPoise(who);
        if (mostPoise > 0 && poise >= 0) lines.Add(new PanelLine("Poise", $"{poise:0}", Tone.Warn, Math.Clamp(poise / mostPoise, 0, 1)));
        lines.AddRange(Weaknesses(_p.Characters.GetDefenses(who)));
        lines.AddRange(Buildup(_p.Characters.GetAllResistances(who)));
        return lines;
    }

    /// <param name="taken">Share of each kind of damage that goes through: 1.2 is a fifth more.</param>
    public static IEnumerable<PanelLine> Weaknesses(float[] taken)
    {
        if (taken.Length != DamageKinds.Length || taken.Any(t => t is not (> 0 and < 10))) yield break;
        var all = taken.Select((t, i) => (Kind: DamageKinds[i], More: (int)MathF.Round((t - 1) * 100))).ToList();
        var weak = all.Where(k => k.More > 0).OrderByDescending(k => k.More).Take(3).ToList();
        var hard = all.Where(k => k.More <= -10).OrderBy(k => k.More).Take(3).ToList();
        if (weak.Count > 0) yield return new PanelLine("Weak to " + string.Join(", ", weak.Select(k => $"{k.Kind} +{k.More} %")), "", Tone.Good);
        if (hard.Count > 0) yield return new PanelLine("Resists " + string.Join(", ", hard.Select(k => $"{k.Kind} {k.More} %")), "", Tone.Dim);
    }

    /// <summary>What is left of each resistance counts down; at nothing the ailment sets in.</summary>
    public static IEnumerable<PanelLine> Buildup(Models.ResistanceData r)
    {
        foreach (var (name, now, most) in new[]
                 {
                     ("Poison", r.PoisonCurrent, r.PoisonMax), ("Scarlet Rot", r.RotCurrent, r.RotMax), ("Bleeding", r.BleedCurrent, r.BleedMax), ("Frost", r.FrostCurrent, r.FrostMax), ("Sleep", r.SleepCurrent, r.SleepMax),
                     ("Madness", r.MadnessCurrent, r.MadnessMax), ("Death Blight", r.DeathBlightCurrent, r.DeathBlightMax)
                 })
            if (most > 0 && now < most && now >= 0) yield return new PanelLine(name, $"{1 - (double)now / most:P0}", Tone.Warn, 1 - (double)now / most);
    }

    private List<PanelLine> BossLines() => _p.Foes.All.Where(f => f is { IsBoss: true, IsAwake: true, Distance: < BossReach }).Take(MostBosses)
        .Select(f => new PanelLine(NameOf(f), $"{f.Share:P0}", Tone.Bad, f.Share)).ToList();

    /// <summary>The boss at hand, large: a line with his health, one with his poise.</summary>
    private List<PanelLine> BossBar()
    {
        if (_p.Foes.All.FirstOrDefault(f => f is { IsBoss: true, IsAwake: true, Distance: < BossReach }) is not { } boss) return [];
        var lines = new List<PanelLine> { new(NameOf(boss), $"{boss.Hp:n0} of {boss.MostHp:n0}   {boss.Share:P0}", Tone.Bad, boss.Share) };
        float poise = _p.Characters.GetCurrentPoise(boss.Who), most = _p.Characters.GetMaxPoise(boss.Who);
        if (most > 0 && poise >= 0) lines.Add(new PanelLine("Poise", $"{poise:0}", Tone.Warn, Math.Clamp(poise / most, 0, 1)));
        return lines;
    }

    private List<PanelLine> YouLines()
    {
        int hp = _p.Player.GetCurrentHp(), most = _p.Player.GetMaxHp(), fp = _p.Player.GetCurrentFp(), mostFp = _p.Player.GetMaxFp();
        if (most <= 0) return [];
        double share = Math.Clamp((double)hp / most, 0, 1);
        var lines = new List<PanelLine> { new("Health", $"{hp:n0} of {most:n0}", share < 0.3 ? Tone.Bad : Tone.Good, share) };
        if (mostFp > 0) lines.Add(new PanelLine("Focus", $"{fp:n0} of {mostFp:n0}", Tone.Cool, Math.Clamp((double)fp / mostFp, 0, 1)));
        // the skill's timer runs up to its end and is nothing when the skill is there; the ultimate art fills up
        float skill = _p.Player.GetCurrentSkillTimer(), mostSkill = _p.Player.GetMaxSkillTimer(), ultimate = _p.Player.GetCurrentUltimateTimer(), mostUltimate = _p.Player.GetMaxUltimateTimer();
        if (mostSkill > 0) lines.Add(skill > 0 && skill < mostSkill ? new PanelLine("Skill", $"{mostSkill - skill:0} s", Tone.Dim, skill / mostSkill) : new PanelLine("Skill", "ready", Tone.Good));
        if (mostUltimate > 0) lines.Add(ultimate < mostUltimate ? new PanelLine("Ultimate art", $"{ultimate / mostUltimate:P0}", Tone.Dim, Math.Clamp(ultimate / mostUltimate, 0, 1)) : new PanelLine("Ultimate art", "ready", Tone.Good));
        return lines;
    }

    private List<PanelLine> ActiveLines()
    {
        var on = _p.OnNow?.Invoke().ToList() ?? [];
        if (on.Count == 0) return [];
        var lines = new List<PanelLine> { new("On now", $"{on.Count}", Tone.Title) };
        lines.AddRange(on.Take(MostOnNow).Select(f => new PanelLine(f.Name, f.State)));
        if (on.Count > MostOnNow) lines.Add(new PanelLine($"and {on.Count - MostOnNow} more", "", Tone.Dim));
        return lines;
    }

    private List<PanelLine> ClockLines() => ClockLines(_p.Run.ClockText, _p.Run.Night, _p.Run.RingMovesIn);

    public static List<PanelLine> ClockLines(string clock, NightCircle? night, TimeSpan? movesIn)
    {
        if (clock == "") return [];
        var parts = clock.Split(", ", 2);
        var lines = new List<PanelLine> { new(parts.Length > 1 ? char.ToUpperInvariant(parts[1][0]) + parts[1][1..] : "The day goes on", parts[0], movesIn is { TotalSeconds: < SoonSeconds } ? Tone.Warn : Tone.Title) };
        if (night is { } n) lines.Add(new PanelLine($"Night {n.Night}: {n.Boss}", n.Place, Tone.Dim));
        return lines;
    }

    private static readonly string[] Directions = ["N", "NE", "E", "SE", "S", "SW", "W", "NW"];

    private List<Mark> Marks()
    {
        var (me, look) = (_p.Player.GetPlayerPos(), _p.Player.GetAngle());
        double Turn(Vector2 way) => TurnTo(look, new Vector3(way.X, 0, -way.Y)); // as on the map picture: south is down
        var marks = Directions.Select((name, i) => new Mark(Math.Round(Turn(new Vector2(MathF.Sin(i * MathF.PI / 4), -MathF.Cos(i * MathF.PI / 4))), 1), i % 2 == 0 ? Tone.Title : Tone.Dim, name)).ToList();
        marks.AddRange(_p.Foes.All.Where(f => f is { IsBoss: true, IsAwake: true, Distance: < BossReach }).Take(MostBosses).Select(f => new Mark(Math.Round(TurnTo(look, f.At - me), 1), Tone.Bad)));
        marks.AddRange(_p.Foes.Players.Select(f => new Mark(Math.Round(TurnTo(look, f.At - me), 1), f.Hp > 0 ? Tone.Good : Tone.Bad, $"{f.Distance:0}")));
        if (_p.Run.MyPlace is not { } at) return marks;
        marks.AddRange(Nearest(GuideKind).Take(MostPlaces).Select(p => new Mark(Math.Round(Turn(p.Place.At - at), 1), Tone.Plain, $"{p.Far:0}", Pack.Current.Menu(p.Place.Icon))));
        if (RingAhead(at) is { Outside: > 0 } ring) marks.Add(new Mark(Math.Round(Turn(ring.Center - at), 1), Tone.Warn, $"{ring.Outside:0}"));
        return marks;
    }

    /// <summary>The next ring on the map picture, and how far outside of it a point lies.</summary>
    private (Vector2 Center, float Radius, float Outside)? RingAhead(Vector2 from)
    {
        if (_p.Run is not { IsInRun: true, Stage: { Radius: > 0 } ring }) return null;
        var center = RunService.OnMap(ring.Block, ring.Center);
        return (center, ring.Radius, Vector2.Distance(center, from) - ring.Radius);
    }

    private Spot? MapSpot()
    {
        if (_p.Run.MyPlace is not { } me) return null;
        var pattern = Pack.Current.Data.Map.Patterns.GetValueOrDefault(_p.Run.Service.PatternId);
        var here = _p.Player.GetPlayerPos();
        Vector2 On(Vector3 at) => me + new Vector2(at.X - here.X, here.Z - at.Z);
        return new Spot(Pack.Current.Map(pattern?.Earth ?? 0), me, _p.Run.MyAngle,
            Nearest(GuideKind, true).TakeWhile(p => p.Far < MapReach).Select(p => (p.Place.At, Pack.Current.Menu(p.Place.Icon))).ToList(),
            [.. _p.Foes.All.Where(f => f is { IsBoss: true, IsAwake: true }).Select(f => (On(f.At), Tone.Bad)), .. _p.Foes.Players.Select(f => (On(f.At), Tone.Good))],
            RingAhead(me) is { } ring ? (ring.Center, ring.Radius) : null);
    }

    private List<PanelLine> TeamLines()
    {
        var (me, look) = (_p.Player.GetPlayerPos(), _p.Player.GetAngle());
        return _p.Foes.Players.Select((f, i) => new PanelLine($"Player {i + 2}", f.Hp <= 0 ? $"down, {f.Distance:0} m" : $"{f.Distance:0} m", f.Hp <= 0 ? Tone.Bad : f.Share < 0.35 ? Tone.Warn : Tone.Good, f.Share, TurnTo(look, f.At - me))).ToList();
    }

    public IReadOnlyList<Blip> Blips()
    {
        if (!_ready) return [];
        var (me, look) = (_p.Player.GetPlayerPos(), _p.Player.GetAngle());
        Blip At(Vector3 at, Tone tone, bool isBig)
        {
            var way = at - me;
            var turn = TurnTo(look, way) * Math.PI / 180;
            var far = MathF.Sqrt(way.X * way.X + way.Z * way.Z);
            return new Blip(far * (float)Math.Sin(turn), far * (float)Math.Cos(turn), tone, isBig);
        }

        return
        [
            .. _p.Foes.All.Where(f => f.IsAwake && f.Distance < RadarReach).Select(f => At(f.At, f.IsBoss ? Tone.Bad : Tone.Warn, f.IsBoss)),
            .. _p.Foes.Players.Where(f => f.Distance < RadarReach).Select(f => At(f.At, Tone.Good, true))
        ];
    }

    public static IReadOnlyList<string> GuideKinds { get; } = ["Everything", "Churches", "Bosses and evergaols", "Forts, camps and ruins", "Merchants and smiths", "Rises"];
    private static readonly string[][] KindsOf =
        [[], ["Church", "Great Church"], ["Field boss", "Strong field boss", "Evergaol"], ["Fort", "Camp", "Small Camp", "Ruins", "Castle"], ["Merchant", "Township", "Blacksmith Village"], ["Sorcerer's Rise", "Incantation Rise"]];

    private int _guideKind;
    public int GuideKind { get => _guideKind; set { if (SetProperty(ref _guideKind, Math.Clamp(value, 0, GuideKinds.Count - 1))) Keep(); } }

    /// <summary>The places of this run that fit what is looked for, the nearest first, with their distance in metres.</summary>
    public IEnumerable<(MapPlace Place, float Far)> Nearest(int kind, bool alsoVisited = false)
    {
        if (!_p.Run.HasMap || _p.Run.MyPlace is not { } me) return [];
        if (_pattern != _p.Run.Service.PatternId)
        {
            _pattern = _p.Run.Service.PatternId;
            _visited.Clear();
            _places = Pack.Current.Data.Map.Patterns.TryGetValue(_pattern, out var pattern) ? MapPlaces.Of(Pack.Current.Data, pattern) : [];
        }

        return _places.Where(p => (kind == 0 || KindsOf[kind].Contains(p.Kind)) && (alsoVisited || !_visited.Contains(p.Spot))).Select(p => (p, Vector2.Distance(p.At, me))).OrderBy(p => p.Item2);
    }

    private void Visit()
    {
        foreach (var (place, far) in Nearest(0).TakeWhile(p => p.Far < Visited).ToList()) _visited.Add(place.Spot);
    }

    private List<PanelLine> GuideLines()
    {
        if (_p.Run.MyPlace is not { } me) return [];
        var look = _p.Player.GetAngle();
        double Turn(Vector2 to) => TurnTo(look, new Vector3(to.X - me.X, 0, me.Y - to.Y)); // on the map picture south is down
        var lines = new List<PanelLine>();
        if (RingAhead(me) is var (center, _, outside))
            lines.Add(new PanelLine("Next ring", outside <= 0 ? "you are inside" : $"{outside:0} m to go", outside <= 0 ? Tone.Good : Tone.Warn, null, outside <= 0 ? null : Turn(center)));

        lines.AddRange(Nearest(GuideKind).Take(MostPlaces).Select(p => new PanelLine(p.Place.Title, $"{p.Far:0} m", Tone.Plain, null, Turn(p.Place.At), Pack.Current.Menu(p.Place.Icon))));
        return lines;
    }

    private List<PanelLine> MeterLines()
    {
        var m = _p.Meter;
        return
        [
            new PanelLine(m.IsFighting ? "This fight" : "Last fight", $"{m.Length:m\\:ss}", Tone.Title),
            new PanelLine("Damage", $"{m.Damage:n0}"),
            new PanelLine("Per second", $"{m.PerSecond:n0}"),
            new PanelLine("Enemies fallen", $"{m.Falls:n0}{(m.Bosses > 0 ? $", {m.Bosses} bosses" : "")}", Tone.Dim),
            new PanelLine("You have fallen", $"{m.OwnFalls}", Tone.Dim)
        ];
    }

    private List<PanelLine> ReadEffects() => _p.Effects.GetActiveSpEffectList(_p.Player.GetPlayerIns()).Where(e => e.TimeLeft is > 0 and < 3600).DistinctBy(e => e.Id)
        .Select(e => (Left: e.TimeLeft, Known: _p.EffectsPage.Known(e.Id))).Where(e => e.Known != null).DistinctBy(e => e.Known!.Value.Name).OrderBy(e => e.Left).Take(MostEffects)
        .Select(e => new PanelLine(e.Known!.Value.Name, $"{e.Left:0} s", e.Left < 5 ? Tone.Warn : Tone.Plain, null, null, Pack.Current.Status(e.Known.Value.Icon))).ToList();

    public static List<PanelLine> MoveLines(Shape? shape)
    {
        if (shape == null) return [];
        var share = shape.MostHp > 0 ? Math.Clamp((double)shape.Hp / shape.MostHp, 0, 1) : 0;
        var lines = new List<PanelLine> { new(shape.Name, $"{share:P0}", Tone.Title, share) };
        lines.AddRange(shape.Keys.Select(k => k.Key == "" ? new PanelLine($"{k.Action}: {k.Short}") : new PanelLine(k.Short, "", k.Moves == "nothing" ? Tone.Dim : Tone.Plain, Keys: k.Key, IsPad: shape.IsPad)));
        if (shape.Page != "") lines.Add(new PanelLine(shape.Page, "", Tone.Dim));
        return lines;
    }

    private List<PanelLine> HealthLines()
    {
        int hp = _p.Player.GetCurrentHp(), most = _p.Player.GetMaxHp();
        return hp > 0 && most > 0 && hp * 100 < most * LowHealthPercent ? [new PanelLine("Low health", $"{(double)hp / most:P0}", Tone.Bad, (double)hp / most)] : [];
    }

    #endregion
}
