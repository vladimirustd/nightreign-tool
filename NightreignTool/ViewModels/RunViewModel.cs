using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using NightreignTool.Enums;
using NightreignTool.Features;
using NightreignTool.GameData;
using NightreignTool.GameIds;
using NightreignTool.Interfaces;
using NightreignTool.Services;
using static NightreignTool.Memory.Offsets;

namespace NightreignTool.ViewModels;

/// <summary>The expedition: ring, clock, flasks, who is near, and what the tool does by itself during a run.</summary>
public sealed class RunViewModel : BaseViewModel
{
    private const uint RoundtableArea = 10;
    private const int MaxFlasks = 14, MapEveryTicks = 4;

    private readonly RunService _run;
    private readonly IPlayerService _player;
    private readonly IChrInsService _characters;
    private readonly IEzStateService _talk;
    private readonly IMemoryService _memory;
    private readonly PartyService _party;

    private bool _ready, _expeditionAhead;
    private int _tick;

    public RunViewModel(RunService run, IPlayerService player, IChrInsService characters, IEzStateService talk, IMemoryService memory, IStateService states, IGameTickService ticks, PartyService party)
    {
        (_run, _player, _characters, _talk, _memory, _party) = (run, player, characters, talk, memory, party);
        states.Subscribe(State.FadedIn, OnFadedIn);
        states.Subscribe(State.NotLoaded, () => _ready = false);
        states.Subscribe(State.CheatsBlocked, () =>
        {
            IsRingFrozen = false;
            RingSpeed = 1;
        });
        ticks.Subscribe(Tick);
    }

    /// <summary>The character has just come into a new expedition.</summary>
    public event Action? ExpeditionStarted;

    /// <summary>Some four times a second while a character is in a map.</summary>
    public event Action? Moved;

    public RunService Service => _run;

    #region Switches

    private bool _isRingFrozen;

    public bool IsRingFrozen
    {
        get => _isRingFrozen;
        set
        {
            if (value && !_party.Allows(Reach.Run, "Freeze the Ring")) return;
            if (SetProperty(ref _isRingFrozen, value)) ApplyRingSpeed();
        }
    }

    private float _ringSpeed = 1;

    public float RingSpeed
    {
        get => _ringSpeed;
        set
        {
            if (Math.Abs(value - 1) > 1e-3 && !_party.Allows(Reach.Run, "Ring Speed")) return;
            if (SetProperty(ref _ringSpeed, value)) ApplyRingSpeed();
        }
    }

    private float WantedSpeed => _isRingFrozen ? 0 : _ringSpeed;

    private bool _isAutoHealEnabled;
    public bool IsAutoHealEnabled { get => _isAutoHealEnabled; set => SetProperty(ref _isAutoHealEnabled, value); }

    private int _autoHealBelow = 35;
    public int AutoHealBelow { get => _autoHealBelow; set => SetProperty(ref _autoHealBelow, value); }

    private bool _isStartLevelEnabled;
    public bool IsStartLevelEnabled { get => _isStartLevelEnabled; set => SetProperty(ref _isStartLevelEnabled, value); }

    private int _startLevel = 15;
    public int StartLevel { get => _startLevel; set => SetProperty(ref _startLevel, Math.Clamp(value, 1, 15)); }

    private bool _isStartRunesEnabled;
    public bool IsStartRunesEnabled { get => _isStartRunesEnabled; set => SetProperty(ref _isStartRunesEnabled, value); }

    private int _startRunes = 50000;
    public int StartRunes { get => _startRunes; set => SetProperty(ref _startRunes, value); }

    private bool _isStartFlasksEnabled;
    public bool IsStartFlasksEnabled { get => _isStartFlasksEnabled; set => SetProperty(ref _isStartFlasksEnabled, value); }

    private int _startFlasks = MaxFlasks;
    public int StartFlasks { get => _startFlasks; set => SetProperty(ref _startFlasks, Math.Clamp(value, 0, MaxFlasks)); }

    private bool _isNoBuildupEnabled;
    public bool IsNoBuildupEnabled { get => _isNoBuildupEnabled; set => SetProperty(ref _isNoBuildupEnabled, value); }

    #endregion

    #region Actions

    private const float HighAbove = 400; // the ring's numbers have no height: its middle may lie 90 m up, and a search for ground from close above zero found none

    public void GoToRing()
    {
        if (!_ready || !_run.IsRunning) return;
        var stage = _run.RingStages().LastOrDefault(s => s.Radius > 0);
        if (stage != null) _run.Go(RunService.OnMap(stage.Block, stage.Center), HighAbove);
    }

    public void ChangeFlasks(int by) => SetFlasks(now => now + by);

    private void SetFlasks(Func<int, int> change)
    {
        if (!_ready) return;
        var now = _talk.EnvQuery(EzState.EnvQueries.GetEstusAllocation, 0);
        if (!now.IsInt) return;
        var wanted = Math.Clamp(change(now.IntValue), 0, MaxFlasks);
        if (wanted != now.IntValue) _talk.ExecuteTalkCommand(EzState.TalkCommands.EstusAllocationUpdate(wanted));
    }

    /// <summary>To the closest of the other players; far away ones over the map, near ones directly.</summary>
    public bool GoToPlayer()
    {
        if (!_ready) return false;
        var me = _player.GetPlayerIns();
        var other = _characters.GetNearbyChrInsEntries().Where(e => e.ChrIns != me && IsPlayer(e.ChrIns)).Select(e => (nint?)e.ChrIns).MinBy(c => _characters.GetDistBetweenChrs(me, c!.Value));
        if (other is not { } friend) return false;
        _player.SetPlayerPos(_characters.GetLocalCoords(friend) + new Vector3(0, 0.5f, 0));
        return true;
    }

    /// <summary>Takes the lead of enemies whom another player's game moves, so that a change to them lasts.</summary>
    public Action<IReadOnlyCollection<nint>>? Lead { get; set; }

    /// <summary>Others are in the run.</summary>
    public Func<bool> IsShared { get; set; } = () => false;

    // the player who decides whose game leads an enemy does so every three seconds: until then the one who led him may bring him back
    private const int KillRounds = 11, BetweenRounds = 400;

    /// <summary>Whom the tool itself has brought: a Nightfarer among them is no other player.</summary>
    public Func<nint, bool> IsOwn { get; set; } = _ => false;

    private bool IsPlayer(nint character) => _characters.GetChrId(character) == 0 && _characters.GetTeamType(character) is 1 or 2 && !IsOwn(character);

    private const float BigFoeReach = 100;

    /// <summary>The game keeps the enemies of half the map loaded, and they all fall. The bosses in the open would too, on the whole map at once: of them only those at hand.</summary>
    public void KillNearby()
    {
        if (!_ready) return;
        var me = _player.GetPlayerIns();
        var from = _player.GetPlayerPos();
        bool IsAtHand(nint c) => _characters.GetTeamType(c) != EnemyWatch.BigFoeTeam || Vector3.Distance(from, _characters.GetLocalCoords(c)) < BigFoeReach;
        var all = _characters.GetNearbyChrInsEntries().Select(e => e.ChrIns).Where(c => c != me && EnemyWatch.IsEnemyTeam(_characters.GetTeamType(c)) && _characters.HasAppeared(c) && _characters.GetCurrentHp(c) > 0 && IsAtHand(c))
            .Select(c => (Who: c, Name: _characters.GetHandleByChrIns(c))).ToList();
        _ = Task.Run(() =>
        {
            // with others in the run: whoever led one of them may have sent his old health just then
            for (var round = 0; round < (IsShared() ? KillRounds : 1); round++)
            {
                if (round > 0) Thread.Sleep(BetweenRounds);
                bool IsUp((nint Who, long Name) c) => _characters.GetHandleByChrIns(c.Who) == c.Name && _characters.GetCurrentHp(c.Who) > 0; // the map has not changed meanwhile, and he has not fallen
                var up = all.Where(IsUp).ToList();
                if (up.Count == 0) continue;
                Lead?.Invoke([.. up.Select(c => c.Who)]); // all of them in a few frames: half the map one by one took many seconds
                foreach (var c in up.Where(IsUp)) _characters.SetHp(c.Who, 0);
            }
        });
    }

    #endregion

    #region Where everybody is

    /// <param name="Who">The character; <paramref name="Handle"/> tells him from the next one in the same place of the memory.</param>
    /// <param name="IsOwn">The tool has brought it.</param>
    /// <param name="Away">Metres from the player.</param>
    public sealed record Someone(Vector2 At, bool IsPlayer, bool IsBoss, string Name, float Health, nint Who = 0, long Handle = 0, int Npc = 0, int MostHealth = 0, bool IsOwn = false, float Away = 0);

    /// <summary>He hangs out of sight while another one stands in his place.</summary>
    public Func<nint, bool> Waits { get; set; } = _ => false;

    /// <summary>A point of the loaded scene on the map picture; null outside the expedition map.</summary>
    public Vector2? PlaceOf(Vector3 at) => _player.GetPlayerPos() is var from && _run.OnMap(from) is { } me ? me + new Vector2(at.X - from.X, from.Z - at.Z) : null;

    public bool IsReady => _ready;
    public bool IsInRun => _ready && _run.IsRunning;

    /// <summary>The run's map is loaded, also before its ring comes on.</summary>
    public bool HasMap => _ready && _run.IsOnMap;

    /// <summary>The player on the map picture; null outside the expedition map.</summary>
    public Vector2? MyPlace { get; private set; }
    public float MyAngle { get; private set; }

    /// <summary>The others near the player: people, bosses, enemies.</summary>
    public IReadOnlyList<Someone> Near { get; private set; } = [];

    /// <summary>The map tab is open: only then are the others looked up.</summary>
    public bool WantsOthers { get; set; }

    private void Look()
    {
        var from = _player.GetPlayerPos();
        if (_run.OnMap(from) is not { } me)
        {
            MyPlace = null;
            Near = [];
            return;
        }

        MyPlace = me;
        MyAngle = _player.GetAngle() + MathF.PI; // the arrow points north when it is not turned
        if (!WantsOthers) return;

        var myChr = _player.GetPlayerIns();
        var near = new List<Someone>();
        foreach (var e in _characters.GetNearbyChrInsEntries())
        {
            if (e.ChrIns == myChr || Waits(e.ChrIns)) continue;
            int hp = _characters.GetCurrentHp(e.ChrIns), most = _characters.GetMaxHp(e.ChrIns), team = _characters.GetTeamType(e.ChrIns), model = _characters.GetChrId(e.ChrIns);
            var isOwn = IsOwn(e.ChrIns);
            var isPlayer = model == 0 && team is 1 or 2 && !isOwn;
            if (!isPlayer && (hp <= 0 || !EnemyWatch.IsEnemyTeam(team) || !_characters.HasAppeared(e.ChrIns))) continue;
            var away = _characters.GetLocalCoords(e.ChrIns) - from; // both in the same scene, so their distance is one on the map too
            var npc = (int)_characters.GetNpcParamId(e.ChrIns);
            var data = Pack.Current.Data;
            var name = isPlayer ? "Another player" : data.EnemyNames.GetValueOrDefault(npc) ?? data.ModelNames.GetValueOrDefault(model) ?? $"c{model:D4}";
            near.Add(new Someone(me + new Vector2(away.X, -away.Z), isPlayer, team == EnemyWatch.BossTeam || BossKinds.Of(npc) != BossKind.None, name, most > 0 ? (float)hp / most : 0, e.ChrIns, _characters.GetHandleByChrIns(e.ChrIns), npc, most, isOwn, away.Length()));
        }

        Near = near;
    }

    #endregion

    #region Clock

    private const double GameSecondsPerSecond = 72.9; // seen in the running game

    /// <summary>What the ring does next, in words; "" outside an expedition.</summary>
    public string ClockText { get; private set; } = "";

    /// <summary>The ring's next closing (or the last one).</summary>
    public RingStage? Stage { get; private set; }

    /// <summary>Until the ring begins to close; null: it is closing, or its clock stands.</summary>
    public TimeSpan? RingMovesIn { get; private set; }

    /// <summary>The night that comes next, with its boss.</summary>
    public NightCircle? Night { get; private set; }

    private void ReadClock()
    {
        if (!IsInRun)
        {
            (ClockText, Stage, Night, RingMovesIn) = ("", null, null, null);
            return;
        }

        var stages = _run.RingStages();
        var now = _run.Time;
        Stage = stages.FirstOrDefault(s => now < s.End) ?? stages.LastOrDefault();
        var speed = _run.Speed;
        string In(TimeSpan left) => TimeSpan.FromSeconds(left.TotalSeconds / (GameSecondsPerSecond * speed)).ToString(@"m\:ss");
        ClockText = Stage switch
        {
            null => $"{now:hh\\:mm}",
            _ when speed <= 0 => $"{now:hh\\:mm}, the ring stands still",
            { } s when now < s.Start => $"{now:hh\\:mm}, the ring moves in {In(s.Start - now)}",
            { } s when now < s.End => $"{now:hh\\:mm}, the ring is closed in {In(s.End - now)}",
            _ => $"{now:hh\\:mm}, the ring is closed"
        };
        RingMovesIn = Stage is { } next && now < next.Start && speed > 0 ? TimeSpan.FromSeconds((next.Start - now).TotalSeconds / (GameSecondsPerSecond * speed)) : null;
        var data = Pack.Current.Data;
        if (!data.Map.Patterns.TryGetValue(_run.PatternId, out var pattern)) return;
        // the coming night is the circle the day's last closing ends on
        var nights = MapPlaces.Nights(data, pattern);
        Night = stages.LastOrDefault() is { } last ? nights.MinBy(n => Vector2.Distance(n.At, RunService.OnMap(last.Block, last.Center))) : nights.FirstOrDefault();
    }

    #endregion

    #region By itself

    private void ApplyRingSpeed()
    {
        if (_ready && _run.IsRunning) _run.Speed = WantedSpeed;
    }

    private void OnFadedIn()
    {
        _ready = true;
        ApplyRingSpeed();
    }

    /// <summary>Asked again and again: the ring comes on only some seconds after the screen has faded in.</summary>
    private void WatchForStart()
    {
        if (_player.GetBlockId() >> 24 == RoundtableArea)
        {
            _expeditionAhead = true;
            return;
        }

        if (!_expeditionAhead || !_run.IsRunning) return;
        _expeditionAhead = false;
        if (_isStartLevelEnabled && _player.GetLevel() < _startLevel) _player.SetLevel(_startLevel);
        if (_isStartRunesEnabled) _player.GiveRunes(_startRunes);
        if (_isStartFlasksEnabled) SetFlasks(_ => _startFlasks);
        ExpeditionStarted?.Invoke();
    }

    private void Tick()
    {
        if (!_ready || _player.GetPlayerIns() is var me && me == 0) return;
        _player.Landing.Tick();
        if (_isAutoHealEnabled && _player.GetMaxHp() is var most and > 0 && _player.GetCurrentHp() is var hp and > 0 && hp * 100 < most * _autoHealBelow) _player.SetFullHp();
        if (_isNoBuildupEnabled) ClearBuildup(me);
        if (++_tick % MapEveryTicks != 0) return;
        WatchForStart();
        // the game sets the clock's speed again at the start of each day
        if (Math.Abs(WantedSpeed - 1) > 1e-3 && _run.IsRunning && Math.Abs(_run.Speed - WantedSpeed) > 0.01) ApplyRingSpeed();
        Look();
        ReadClock();
        Moved?.Invoke();
    }

    /// <summary>What is left of each resistance counts down from its maximum; putting it back undoes the build-up.</summary>
    private void ClearBuildup(nint me)
    {
        const int kinds = 7;
        var module = _memory.FollowPointers(me, ChrIns.ChrResistModule, true, false);
        if (module == 0) return;
        var now = _memory.ReadArray<int>(module + (int)ChrIns.ChrResistOffsets.PoisonCurrent, kinds * 2);
        for (var i = 0; i < kinds; i++)
            if (now[i] < now[i + kinds] && now[i + kinds] > 0) _memory.Write(module + (int)ChrIns.ChrResistOffsets.PoisonCurrent + 4 * i, now[i + kinds]);
    }

    #endregion
}
