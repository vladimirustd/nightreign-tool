using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using NightreignTool.Enums;
using NightreignTool.Features;
using NightreignTool.GameData;
using NightreignTool.Interfaces;
using NightreignTool.Models;
using NightreignTool.Services;

namespace NightreignTool.ViewModels;

/// <summary>What everything on this page works with.</summary>
public sealed record PlayParts(PlayerViewModel PlayerPage, CreaturesViewModel Creatures, IPlayerService Player, IChrInsService Characters, ISpEffectService Effects, ITargetService Target,
    IItemService ItemService, BattlefieldService Battlefield, EnemyWatch Foes, PartyService Party, RunViewModel Run, UnseenService? Unseen = null);

/// <summary>Things that only want to be fun: tricks with space and time, what happens when somebody falls, challenges. Whatever changes an enemy
/// does so in a way the other players see without this tool.</summary>
public sealed partial class PlayViewModel : BaseViewModel
{
    private const int SecondTicks = 16, QuarterTicks = 4;
    private readonly PlayParts _p;
    private readonly Random _dice;
    private bool _ready, _isWorking;
    private int _tick;

    public PlayViewModel(PlayParts parts, IStateService states, IGameTickService ticks, Random? dice = null)
    {
        (_p, _dice) = (parts, dice ?? new Random());
        states.Subscribe(State.FadedIn, () =>
        {
            _ready = true;
            ArriveUnseen();
            PayOwedSpeed();
        });
        states.Subscribe(State.Loaded, () => _ = Task.Run(parts.Battlefield.Prepare));
        states.Subscribe(State.NotLoaded, Forget);
        states.Subscribe(State.CheatsBlocked, StopWhatReachesOthers);
        parts.Foes.Fell += OnFell;
        parts.Foes.Askers.Add(() => IsWatching);
        ticks.Subscribe(Tick);
    }

    /// <summary>Something here has to know who is near and who falls.</summary>
    private bool IsWatching => IsNecromancer || IsHydra || IsLifeThief || IsInRhythm || IsContagious || IsDomino || IsLucky || IsSpree || IsSnowball || IsAgainstTheClock || IsRestless || IsThorny || HasAura || IsSlowField
                               || HasNemesis || IsBossRush || _wanted != null || _duel != null || _slow.Count > 0;

    private bool Allowed(bool on, string what) => !on || _p.Party.Allows(Reach.Run, what);
    private void Say(string text) => _p.Creatures.Tell(text);
    private nint Me => _p.Player.GetPlayerIns();
    private bool IsUp => _ready && Me != 0 && _p.Player.GetCurrentHp() > 0;

    /// <summary>Another map: whom something was to be done to is not there any more; what belongs to the player is put right.</summary>
    private void Forget()
    {
        _ready = false;
        lock (_frozen)
        {
            _frozen.Clear();
            _floating.Clear();
            _watching.Clear();
        }

        _trail.Clear();
        _due.Clear();
        _risen.Clear();
        _slow.Clear();
        (_wanted, _duel, _nemesisNow, _rushFoe, _lastHp) = (null, null, 0, 0, 0);
        LeaveUnseen();
        EndSpree();
    }

    private void StopWhatReachesOthers()
    {
        (IsNecromancer, IsHydra, IsContagious, IsDomino, IsLucky, HasDeadMansSwitch) = (false, false, false, false, false, false);
        (IsThorny, HasAura, IsSlowField, IsHunted, HasNemesis, IsBossRush, IsWheelOn, IsCountedOut) = (false, false, false, false, false, false, false, false);
    }

    /// <summary>Everything as it was, before the tool leaves the game.</summary>
    public void UndoAll()
    {
        StopWhatReachesOthers();
        (IsAgainstTheClock, IsRestless, IsPowerRoulette, IsGuarded, IsLifeThief, IsInRhythm, IsSpree) = (false, false, false, false, false, false, false);
        (IsGlassCannon, IsSuddenDeath, IsBerserker, DoOthersFight, IsSnowball, IsUnseen) = (false, false, false, false, false, false);
        TakePowers();
        foreach (var list in new[] { _frozen, _floating, _watching }) LetGo(list);
    }

    private void Tick()
    {
        if (!_ready || Me == 0) return;
        _tick++;
        Rise();
        DoDue();
        KeepUnseen();
        if (_tick % QuarterTicks == 0)
        {
            KeepTrail();
            LetGoInTime();
            WatchMyself();
            KeepSlow();
        }

        if (_tick % SecondTicks == 0) EverySecond();
    }

    /// <summary>Beside the window's thread, one after the other.</summary>
    private async Task Work(Func<string> work)
    {
        if (_isWorking || !_ready) return;
        _isWorking = true;
        try
        {
            var text = await Task.Run(work);
            if (text != "") Say(text);
        }
        finally
        {
            _isWorking = false;
        }
    }

    #region Tricks with space and time

    private const float Reach40 = 40, BlinkFar = 9, PushFar = 12, Heavy = 4;
    private const int FreezeSeconds = 6, FloatSeconds = 5, RewindSeconds = 5;

    /// <summary>The ones near the player whom a trick may move: bosses that end a day or a run have scripts that count on their place.</summary>
    private List<EnemyWatch.Foe> Near(float reach = Reach40, bool withBosses = true)
    {
        _p.Foes.Refresh(Me);
        return _p.Foes.All.Where(f => f.Distance <= reach && f.IsAwake && (withBosses || BossKinds.Of(f.Npc) == BossKind.None)).ToList();
    }

    private async Task OnNear(string name, Func<List<EnemyWatch.Foe>, string> trick, bool withBosses = false)
    {
        if (!IsUp || !_p.Party.Allows(Reach.Run, name)) return;
        var near = Near(Reach40, withBosses);
        if (near.Count == 0) Say("No enemy is near that this could be done to");
        else await Work(() => trick(near));
    }

    private static string Count(int n) => n == 1 ? "1 enemy" : $"{n} enemies";

    /// <summary>Everybody near ends up in a heap in front of the player.</summary>
    public void BlackHole() => _ = OnNear("Black Hole", near =>
    {
        var middle = _p.Battlefield.Walk(_p.Player.GetPlayerPos(), CreaturesViewModel.Ahead(_p.Player.GetAngle()) * 9, 1) ?? _p.Player.GetPlayerPos();
        var moved = _p.Battlefield.Move(near, (_, i) => _p.Battlefield.Ground(middle + Spread(i, near.Count, 1.6f)) ?? middle);
        return $"Black hole: {Count(moved)}";
    });

    /// <summary>Points around a middle, wider the more there are.</summary>
    public static Vector3 Spread(int i, int count, float gap)
    {
        var turn = i * 2.399963f; // the golden angle: nobody stands on another one
        return new Vector3(MathF.Sin(turn), 0, MathF.Cos(turn)) * gap * MathF.Sqrt(count <= 1 ? 0 : i + 0.5f);
    }

    public void Shockwave() => _ = OnNear("Shockwave", near => $"Shockwave: {Count(PushNow(near.Where(f => f.Distance < PushFar)))}");

    private int PushNow(IEnumerable<EnemyWatch.Foe> foes)
    {
        var me = _p.Player.GetPlayerPos();
        return _p.Battlefield.Move(foes, (f, _) => _p.Battlefield.Walk(f.At, Away(me, f.At) * PushFar, 0.7f));
    }

    private void Push(List<EnemyWatch.Foe> foes)
    {
        if (foes.Count > 0) _ = Task.Run(() => PushNow(foes.Where(f => BossKinds.Of(f.Npc) == BossKind.None)));
    }

    private static Vector3 Away(Vector3 from, Vector3 who) => (who - from) is var way && new Vector3(way.X, 0, way.Z) is var flat && flat.Length() > 0.1f ? Vector3.Normalize(flat) : Vector3.UnitX;

    /// <summary>Everybody near stands where another one stood.</summary>
    public void MusicalChairs() => _ = OnNear("Musical Chairs", near =>
    {
        if (near.Count < 2) return "It takes two for that";
        var places = near.Select(f => f.At).ToList();
        return $"Musical chairs: {Count(_p.Battlefield.Move(near, (_, i) => places[(i + 1) % places.Count]))}";
    });

    /// <summary>Those who are made to stand still, each lot until its time; all lists under the lock of the first.</summary>
    private readonly List<(DateTime Until, List<BattlefieldService.Was> All)> _frozen = [], _floating = [], _watching = [];

    private void Hold(List<(DateTime Until, List<BattlefieldService.Was> All)> list, int seconds, List<BattlefieldService.Was> all)
    {
        lock (_frozen) list.Add((DateTime.Now.AddSeconds(seconds), all));
    }

    public void StopTime() => _ = OnNear("Time Stop", near =>
    {
        var kept = _p.Battlefield.Freeze(near.Where(f => !IsHeld(f)));
        Hold(_frozen, FreezeSeconds, kept);
        return $"Time stands still for {Count(kept.Count)}: {FreezeSeconds} seconds";
    }, true);

    public void ZeroGravity() => _ = OnNear("Zero Gravity", near =>
    {
        var kept = _p.Battlefield.Freeze(near.Where(f => !IsHeld(f)), true);
        Hold(_floating, FloatSeconds, kept);
        return $"Zero gravity: {Count(kept.Count)}";
    });

    /// <summary>Everybody who is held or slowed just now: his lead has to stay here as long.</summary>
    public IReadOnlyCollection<nint> Held
    {
        get
        {
            lock (_frozen) return [.. _frozen.Concat(_floating).Concat(_watching).SelectMany(f => f.All).Select(w => w.Foe.Who), .. _slow.Keys];
        }
    }

    private bool IsHeld(EnemyWatch.Foe foe)
    {
        lock (_frozen) return _frozen.Concat(_floating).Concat(_watching).Any(f => f.All.Any(w => w.Foe.Who == foe.Who));
    }

    /// <summary>The floating ones go up a little with every tick.</summary>
    private void Rise()
    {
        List<BattlefieldService.Was> all;
        lock (_frozen) all = _floating.SelectMany(f => f.All).ToList();
        foreach (var w in all)
            if (_p.Battlefield.IsThere(w.Foe) && _p.Characters.GetLocalCoords(w.Foe.Who) is var at && at.Y - w.Foe.At.Y < Heavy) _p.Characters.SetLocalCoords(w.Foe.Who, at + Vector3.UnitY * 0.12f);
    }

    private void LetGoInTime()
    {
        foreach (var list in new[] { _frozen, _floating, _watching }) LetGo(list, true);
    }

    private void LetGo(List<(DateTime Until, List<BattlefieldService.Was> All)> list, bool onlyDue = false)
    {
        List<BattlefieldService.Was> all;
        lock (_frozen)
        {
            var now = DateTime.Now;
            all = list.Where(f => !onlyDue || now >= f.Until).SelectMany(f => f.All).ToList();
            if (all.Count == 0) return;
            list.RemoveAll(f => !onlyDue || now >= f.Until);
        }

        _p.Battlefield.Thaw(all);
    }

    private static readonly Dictionary<Ailment, string> AilmentNames = new() { [Ailment.Poison] = "Poison", [Ailment.Rot] = "Scarlet Rot", [Ailment.Bleeding] = "Bleeding", [Ailment.Frost] = "Frost", [Ailment.Sleep] = "Sleep" };
    private readonly IReadOnlyList<Ailment> _ailments = [.. BattlefieldService.Effects.Keys.Order()]; // those that this mod has an effect for

    public IReadOnlyList<string> Ailments => [.. _ailments.Select(a => AilmentNames[a])];
    private Ailment ChosenAilment => _ailments.Count == 0 ? Ailment.Poison : _ailments[Math.Min(AilmentPick, _ailments.Count - 1)];
    private int _ailment;
    public int AilmentPick { get => _ailment; set => SetProperty(ref _ailment, Math.Clamp(value, 0, Math.Max(0, _ailments.Count - 1))); }

    public void Plague() => _ = OnNear("Plague", near => $"{AilmentNames[ChosenAilment]}: {Count(_p.Battlefield.Give(near, ChosenAilment))}", true);

    /// <summary>The nearest way ahead, over the ground: no wall is passed and no edge.</summary>
    public void Blink()
    {
        if (!IsUp) return;
        var way = CreaturesViewModel.Ahead(_p.Player.GetAngle()) * BlinkFar;
        _ = Work(() =>
        {
            if (_p.Battlefield.Walk(_p.Player.GetPlayerPos(), way, 0.4f) is not { } to) return "Land first";
            _p.Player.SetPlayerPos(to + Vector3.UnitY * 0.1f);
            return "";
        });
    }

    private const float LeapHeight = 25;

    /// <summary>Straight up; there is no harm in a fall.</summary>
    public void Leap()
    {
        if (IsUp) _p.Player.SetPlayerPos(_p.Player.GetPlayerPos() + Vector3.UnitY * LeapHeight);
    }

    private sealed record Step(DateTime When, uint Tile, Vector3 At, float Angle, int Hp, int Fp);
    private readonly Queue<Step> _trail = new();

    private void KeepTrail()
    {
        if (!IsUp || _p.Player.OnTile(_p.Player.GetPlayerPos()) is not { } here) return;
        _trail.Enqueue(new Step(DateTime.Now, here.Tile, here.At, _p.Player.GetAngle(), _p.Player.GetCurrentHp(), _p.Player.GetCurrentFp()));
        while (_trail.Count > 0 && (DateTime.Now - _trail.Peek().When).TotalSeconds > RewindSeconds) _trail.Dequeue();
    }

    /// <summary>Back to where the player was five seconds ago, with the health and focus he had.</summary>
    public void Rewind()
    {
        if (!_ready || Me == 0 || _trail.Count == 0) return;
        var then = _trail.Peek();
        _trail.Clear();
        _p.Player.MoveToPositionNearby(new Position(then.Tile, then.At, then.Angle));
        if (_p.Player.GetCurrentHp() > 0) _p.Player.SetHp(Math.Max(then.Hp, _p.Player.GetCurrentHp()));
        _p.Player.SetFp(Math.Max(then.Fp, _p.Player.GetCurrentFp()));
        Say($"{(DateTime.Now - then.When).TotalSeconds:0} seconds back");
    }

    private EnemyWatch.Foe? Target()
    {
        _p.Foes.Refresh(Me);
        var target = _p.Target.GetTargetChrIns();
        var foe = target == 0 ? null : _p.Foes.All.FirstOrDefault(f => f.Who == target);
        if (foe == null) Say("Lock on to an enemy first (Target Options in the Target tab must be on)");
        return foe;
    }

    private EnemyWatch.Foe? Aim(string name) => IsUp && Target() is { } foe && _p.Party.Allows(Reach.Run, name) ? foe : null;

    public void TradePlaces()
    {
        if (Aim("Trade Places") is not { } foe) return;
        var (mine, its) = (_p.Player.GetPlayerPos(), _p.Characters.GetLocalCoords(foe.Who));
        _ = Work(() =>
        {
            if (_p.Battlefield.Move([foe], (_, _) => mine) == 0) return "It cannot be moved";
            _p.Player.SetPlayerPos(its + Vector3.UnitY * 0.2f);
            return "You have traded places";
        });
    }

    private const float BesideTarget = 2.5f, PullTo = 3.5f;

    /// <summary>Next to the one the player locks on to, on the side he comes from.</summary>
    public void ZipToTarget()
    {
        if (!IsUp || Target() is not { } foe) return;
        var me = _p.Player.GetPlayerPos();
        var width = _p.Creatures.KindOf(foe)?.Radius ?? 0.5f;
        _ = Work(() =>
        {
            var to = _p.Battlefield.Walk(foe.At, Away(foe.At, me) * (width + BesideTarget), 0.4f) ?? foe.At;
            _p.Player.SetPlayerPos(to + Vector3.UnitY * 0.2f);
            return "";
        });
    }

    /// <summary>The one the player locks on to comes to him.</summary>
    public void PullTarget()
    {
        if (Aim("Pull the Target") is not { } foe) return;
        var me = _p.Player.GetPlayerPos();
        var width = _p.Creatures.KindOf(foe)?.Radius ?? 0.5f;
        _ = Work(() => _p.Battlefield.Move([foe], (f, _) => _p.Battlefield.Walk(me, Away(me, f.At) * (width + PullTo), 0.5f)) == 0 ? "There is no room for it here" : "Come here!");
    }

    /// <summary>It gets the player's share of health, and he gets its share.</summary>
    public void TradeHealth()
    {
        if (Aim("Trade Health") is not { } foe || _p.Player.GetMaxHp() is not (> 0 and var most)) return;
        double mine = (double)_p.Player.GetCurrentHp() / most, its = (double)_p.Characters.GetCurrentHp(foe.Who) / Math.Max(1, foe.MostHp);
        _ = Work(() =>
        {
            _p.Battlefield.SetHealth(foe, (int)(foe.MostHp * mine));
            _p.Player.SetHp(Math.Max(1, (int)(most * its)));
            return $"You have {its:P0} of your health now, it has {mine:P0}";
        });
    }

    private const float LaunchHeight = 18;

    /// <summary>High into the air, and what goes up comes down.</summary>
    public void Launch()
    {
        if (Aim("Launch the Target") is not { } foe) return;
        if (BossKinds.Of(foe.Npc) != BossKind.None)
        {
            Say("It is too heavy for that");
            return;
        }

        _ = Work(() => _p.Battlefield.Move([foe], (f, _) => _p.Characters.GetLocalCoords(f.Who) + Vector3.UnitY * LaunchHeight) == 0 ? "It cannot be moved" : "Up it goes");
    }

    /// <summary>One like the target, on the player's side.</summary>
    public void CloneTarget()
    {
        if (Aim("Clone the Target") is not { } foe || _p.Creatures.IsBusy) return;
        if (_p.Creatures.KindOf(foe) is not { } who)
        {
            Say("The tool does not know this creature");
            return;
        }

        _ = Bring(new CreatureOrder(who, Side.Ally, 1, CreaturesViewModel.StrengthFor(foe.MostHp, who.Hp)), null, n => $"{n} is on your side");
    }

    private async Task<nint> Bring(CreatureOrder order, Vector3? at, Func<string, string> text)
    {
        var came = await _p.Creatures.Bring([order], at);
        if (came.Who.Count == 0) return 0;
        Say(text(order.Who.Name.Split(" (")[0]));
        return came.Who[0];
    }

    #endregion

    private void EverySecond()
    {
        if (_streak > 0 && DateTime.Now >= _streakEnds) EndSpree(); // nobody has fallen in time
        Challenge();
        Aura();
        Roulettes();
        Hunts();
        CountOut();
        LetGoTheRisen();
    }
}
