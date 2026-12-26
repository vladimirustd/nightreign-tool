using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using NightreignTool.Features;
using NightreignTool.GameData;
using NightreignTool.Services;

namespace NightreignTool.ViewModels;

/// <summary>What happens when one of the run's enemies falls near the player, or the player himself.</summary>
public sealed partial class PlayViewModel
{
    private const float FallReach = 45, ChainReach = 7;
    private const int RiseSeconds = 60, MostRisen = 3, HeadsPerFall = 2, StrongestRiser = 3000, LuckyOneOf = 12, GuardianAgain = 120, SwitchSeconds = 12, SpreeSeconds = 10, MostSnow = 50;
    private const double ThiefShare = 0.2, RhythmShare = 0.1, ChainShare = 0.25, ChainShareOfBosses = 0.04, GuardianBelow = 0.2, SnowShare = 0.02;

    #region Later

    private sealed record Due(DateTime When, Func<Task> Do);
    private readonly List<Due> _due = [];

    /// <summary>What needs calls into the game waits for its time, and until nobody else brings creatures.</summary>
    private void Later(double seconds, Func<Task> what) => _due.Add(new Due(DateTime.Now.AddSeconds(seconds), what));

    private void DoDue()
    {
        if (_due.Count == 0 || _p.Creatures.IsBusy || _due.FirstOrDefault(d => DateTime.Now >= d.When) is not { } next) return;
        _due.Remove(next);
        _ = next.Do();
    }

    #endregion

    #region Switches

    private bool _isNecromancer, _isHydra, _isLifeThief, _isInRhythm, _isContagious, _isDomino, _isLucky, _isSpree, _isSnowball, _isGuarded, _hasDeadMansSwitch;

    public bool IsNecromancer { get => _isNecromancer; set { if (Allowed(value, "Necromancer")) SetProperty(ref _isNecromancer, value); } }
    public bool IsHydra { get => _isHydra; set { if (Allowed(value, "Hydra")) SetProperty(ref _isHydra, value); } }
    public bool IsLifeThief { get => _isLifeThief; set => SetProperty(ref _isLifeThief, value); }
    public bool IsInRhythm { get => _isInRhythm; set => SetProperty(ref _isInRhythm, value); }
    public bool IsContagious { get => _isContagious; set { if (Allowed(value, "Contagion")) SetProperty(ref _isContagious, value); } }
    public bool IsDomino { get => _isDomino; set { if (Allowed(value, "Domino")) SetProperty(ref _isDomino, value); } }
    public bool IsLucky { get => _isLucky; set { if (Allowed(value, "Lucky Falls")) SetProperty(ref _isLucky, value); } }
    public bool IsGuarded { get => _isGuarded; set { if (SetProperty(ref _isGuarded, value)) _guardianAgain = default; } }
    public bool HasDeadMansSwitch { get => _hasDeadMansSwitch; set { if (Allowed(value, "Dead Man's Switch")) SetProperty(ref _hasDeadMansSwitch, value); } }

    public bool IsSpree
    {
        get => _isSpree;
        set
        {
            if (SetProperty(ref _isSpree, value) && !value) EndSpree();
        }
    }

    public bool IsSnowball
    {
        get => _isSnowball;
        set
        {
            if (!SetProperty(ref _isSnowball, value)) return;
            _snow = 0;
            SetDamage();
        }
    }

    #endregion

    /// <summary>One of the enemies has fallen; the tool's own count as well where it says so.</summary>
    private void OnFell(EnemyWatch.Foe foe)
    {
        if (!_ready || Me == 0) return;
        HuntsSee(foe);
        _p.Creatures.SomebodyFell(foe); // it has its own reach
        if (foe.Distance > FallReach) return;
        if (IsAgainstTheClock) Heal(ClockGain);
        if (IsLifeThief) Heal(ThiefShare);
        if (IsInRhythm) Charge();
        if (IsSpree) Streak();
        if (IsSnowball)
        {
            _snow++;
            SetDamage();
        }

        if (IsContagious || IsDomino) PassOn(foe);
        if (foe.IsOwn) return; // what the tool has brought does not rise, split or pay: else there would be no end
        if (IsLucky && _dice.Next(LuckyOneOf) == 0) _p.Creatures.Pay(BossKinds.Of(foe.Npc) != BossKind.None);
        if (IsNecromancer) Raise(foe);
        else if (IsHydra) Split(foe);
    }

    #region Whoever has fallen

    private readonly Dictionary<nint, DateTime> _risen = [];

    /// <summary>It stands up again on the player's side, for a while.</summary>
    private void Raise(EnemyWatch.Foe foe)
    {
        if (Who(foe) is not { } who || who.Hp > StrongestRiser) return;
        Later(2, async () =>
        {
            if (!IsNecromancer || _risen.Count >= MostRisen || _p.Creatures.RoomLeft == 0) return;
            var came = await _p.Creatures.Bring([new CreatureOrder(who, Side.Ally, 1, CreaturesViewModel.StrengthFor(foe.MostHp, who.Hp))], foe.At);
            foreach (var one in came.Who) _risen[one] = DateTime.Now.AddSeconds(RiseSeconds);
            if (came.Who.Count > 0) Say($"{Short(who)} rises for you");
        });
    }

    private void LetGoTheRisen()
    {
        foreach (var who in _risen.Where(r => DateTime.Now >= r.Value || !_p.Creatures.IsAlive(r.Key)).Select(r => r.Key).ToList())
        {
            _risen.Remove(who);
            _p.Creatures.Take(who);
        }
    }

    /// <summary>Two smaller ones come out of it; those do not split again.</summary>
    private void Split(EnemyWatch.Foe foe)
    {
        if (Who(foe) is not { } who || who.Hp > StrongestRiser) return;
        Later(1.5, async () =>
        {
            if (!IsHydra || _p.Creatures.RoomLeft < HeadsPerFall) return;
            var order = new CreatureOrder(who, Side.Enemy, 0.6f, CreaturesViewModel.StrengthFor(foe.MostHp / 2, who.Hp));
            var came = await _p.Creatures.Bring(Enumerable.Repeat(order, HeadsPerFall).ToList(), foe.At);
            if (came.Who.Count > 0) Say($"{Short(who)}: {came.Who.Count} grow out of it");
        });
    }

    /// <summary>The creature behind an enemy, if the tool may bring it. Bosses of the run have their own rewards and doors: never them.</summary>
    private CreatureInfo? Who(EnemyWatch.Foe foe) => BossKinds.Of(foe.Npc) == BossKind.None && _p.Creatures.KindOf(foe) is { } who && _p.Creatures.CanCome(who) ? who : null;

    private static string Short(CreatureInfo who) => who.Name.Split(" (")[0];

    /// <summary>Those who stand beside it catch its ailment, or are hurt by its fall; so one can bring down the next.</summary>
    private void PassOn(EnemyWatch.Foe foe)
    {
        var beside = _p.Foes.All.Where(f => f.Who != foe.Who && f.IsAwake && Vector3.Distance(f.At, foe.At) < ChainReach).ToList();
        if (beside.Count == 0) return;
        var (ailment, passes, chains) = (ChosenAilment, IsContagious, IsDomino);
        _ = Task.Run(() =>
        {
            if (passes) _p.Battlefield.Give(beside, ailment);
            if (chains) _p.Battlefield.Hurt(beside, f => (int)(f.MostHp * (BossKinds.Of(f.Npc) == BossKind.None ? ChainShare : ChainShareOfBosses)));
        });
    }

    #endregion

    #region The player who brought it down

    private void Heal(double share)
    {
        int hp = _p.Player.GetCurrentHp(), most = _p.Player.GetMaxHp();
        if (hp > 0 && hp < most) _p.Player.SetHp(Math.Min(most, hp + (int)(most * share)));
    }

    /// <summary>Takes health, but never the last point: a challenge does not end a run by itself.</summary>
    private void Drain(double share)
    {
        int hp = _p.Player.GetCurrentHp(), most = _p.Player.GetMaxHp();
        if (hp > 1) _p.Player.SetHp(Math.Max(1, hp - Math.Max(1, (int)(most * share))));
    }

    /// <summary>The skill is ready again, the ultimate art and the focus come nearer.</summary>
    private void Charge()
    {
        if (_p.Player.GetCurrentSkillTimer() > 0) _p.Player.SetCurrentSkillTimer(_p.Player.GetMaxSkillTimer());
        float now = _p.Player.GetCurrentUltimateTimer(), most = _p.Player.GetMaxUltimateTimer();
        if (most > 0 && now < most) _p.Player.SetCurrentUltimateTimer(Math.Min(most, now + most * (float)RhythmShare));
        int fp = _p.Player.GetCurrentFp(), mostFp = _p.Player.GetMaxFp();
        if (fp < mostFp) _p.Player.SetFp(Math.Min(mostFp, fp + (int)(mostFp * RhythmShare)));
    }

    private int _streak;
    private DateTime _streakEnds;
    private float _speedBefore = 1;
    private float? _speedOwed; // between two maps no speed can be set: he gets it back when he stands in the next one

    private static readonly string[] StreakNames = ["", "", "Double", "Triple", "Quadruple", "Killing spree", "Rampage", "Unstoppable"];

    /// <summary>The words for so many falls in a row.</summary>
    public static string StreakName(int count) => count < StreakNames.Length ? StreakNames[count] : $"Unstoppable x{count}";

    /// <summary>How fast the player is after so many falls in a row.</summary>
    public static float StreakSpeed(int count) => count < 2 ? 1 : Math.Min(1.6f, 1 + 0.1f * (count - 1));

    private void Streak()
    {
        if (DateTime.Now >= _streakEnds) EndSpree();
        _streak++;
        _streakEnds = DateTime.Now.AddSeconds(SpreeSeconds);
        if (_streak < 2) return;
        if (_streak == 2) _speedBefore = _p.PlayerPage.PlayerSpeed;
        _p.PlayerPage.PlayerSpeed = _speedBefore * StreakSpeed(_streak);
        Say(StreakName(_streak));
    }

    private void EndSpree()
    {
        if (_streak >= 2)
        {
            if (_ready) _p.PlayerPage.PlayerSpeed = _speedBefore;
            else _speedOwed = _speedBefore;
        }

        _streak = 0;
    }

    private void PayOwedSpeed()
    {
        if (_speedOwed is not { } speed) return;
        _speedOwed = null;
        _p.PlayerPage.PlayerSpeed = speed;
    }

    private int _snow;

    #endregion

    #region The player's own fall

    private int _lastHp;
    private DateTime _guardianAgain;

    private void WatchMyself()
    {
        int hp = _p.Player.GetCurrentHp(), most = _p.Player.GetMaxHp(), before = _lastHp;
        _lastHp = hp;
        if (hp <= 0)
        {
            if (before > 0) OnMyFall();
            return;
        }

        if (hp < before && IsThorny) Prick(before - hp);
        if (hp != before && IsBerserker) SetDamage();
        if (!IsGuarded || hp >= most * GuardianBelow || DateTime.Now < _guardianAgain) return;
        _guardianAgain = DateTime.Now.AddSeconds(GuardianAgain);
        _p.Player.SetFullHp();
        Push(Near(PushFar));
        Say($"Your guardian angel has helped you; it comes again in {GuardianAgain} seconds");
    }

    private void OnMyFall()
    {
        EndSpree();
        if (IsSnowball && _snow > 0)
        {
            Say($"Your snowball of {_snow} has melted");
            _snow = 0;
            SetDamage();
        }

        NemesisLaughs();
        if (!HasDeadMansSwitch) return;
        var near = Near().Where(f => !IsHeld(f)).ToList();
        if (near.Count == 0) return;
        _ = Task.Run(() =>
        {
            Hold(_frozen, SwitchSeconds, _p.Battlefield.Freeze(near));
            return Task.CompletedTask;
        });
        Say($"Time stands still around you for {SwitchSeconds} seconds: somebody can raise you");
    }

    #endregion
}
