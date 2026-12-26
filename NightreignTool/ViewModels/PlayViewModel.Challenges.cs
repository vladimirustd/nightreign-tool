using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using NightreignTool.GameData;
using NightreignTool.Services;

namespace NightreignTool.ViewModels;

/// <summary>Rules one sets oneself, and what goes on around the player by itself.</summary>
public sealed partial class PlayViewModel
{
    private const float FightReach = 60, StillReach = 0.8f, ThornReach = 8, AuraReach = 7, SlowReach = 14, SlowSpeed = 0.5f;
    private const double ClockLoss = 0.015, ClockGain = 0.2, StillLoss = 0.06;
    private const int StillSeconds = 3, AuraEvery = 5, ThornFactor = 3;

    #region Damage

    private bool _isGlassCannon, _isSuddenDeath, _isBerserker, _doOthersFight;
    public bool IsGlassCannon { get => _isGlassCannon; set { if (SetProperty(ref _isGlassCannon, value)) SetDamage(); } }
    public bool IsSuddenDeath { get => _isSuddenDeath; set { if (SetProperty(ref _isSuddenDeath, value)) SetDamage(); } }
    public bool IsBerserker { get => _isBerserker; set { if (SetProperty(ref _isBerserker, value)) SetDamage(); } }
    public bool DoOthersFight { get => _doOthersFight; set { if (SetProperty(ref _doOthersFight, value)) SetDamage(); } }

    /// <summary>Twice the damage at half the health, three times with hardly any left.</summary>
    public static float BerserkFactor(int hp, int most) => most <= 0 ? 1 : 1 + 2 * (1 - Math.Clamp((float)hp / most, 0, 1));

    /// <summary>What all functions of this page together make of the damage the player deals and takes.</summary>
    public (float Dealt, float Taken) DamageNow(int hp, int most)
    {
        var (dealt, taken) = (1f, 1f);
        if (IsGlassCannon) (dealt, taken) = (dealt * 3, taken * 3);
        if (IsSuddenDeath) (dealt, taken) = (dealt * 50, taken * 50);
        if (IsBerserker) dealt *= BerserkFactor(hp, most);
        if (IsSnowball) dealt *= 1 + (float)SnowShare * Math.Min(_snow, MostSnow);
        return DoOthersFight ? (0, taken) : (dealt, taken);
    }

    private void SetDamage()
    {
        var (dealt, taken) = Me == 0 ? DamageNow(1, 1) : DamageNow(_p.Player.GetCurrentHp(), _p.Player.GetMaxHp());
        _p.PlayerPage.ScaleDamage(dealt, taken);
    }

    #endregion

    #region Rules for oneself

    private bool _isAgainstTheClock, _isRestless;
    public bool IsAgainstTheClock { get => _isAgainstTheClock; set => SetProperty(ref _isAgainstTheClock, value); }
    public bool IsRestless { get => _isRestless; set { if (SetProperty(ref _isRestless, value)) _still = 0; } }

    private Vector3 _stood;
    private int _still;

    /// <summary>Only while somebody is there to fight: a shop or the map is no challenge.</summary>
    private void Challenge()
    {
        if (!IsUp || !IsAgainstTheClock && !IsRestless || !_p.Foes.All.Any(f => f.IsAwake && f.Distance < FightReach)) return;
        if (IsAgainstTheClock) Drain(ClockLoss);
        if (!IsRestless) return;
        var at = _p.Player.GetPlayerPos();
        _still = Vector3.Distance(at, _stood) < StillReach ? _still + 1 : 0;
        _stood = at;
        if (_still < StillSeconds) return;
        if (_still == StillSeconds) Say("Do not stand still");
        Drain(StillLoss);
    }

    private bool _isPowerRoulette;
    public bool IsPowerRoulette
    {
        get => _isPowerRoulette;
        set
        {
            if (!SetProperty(ref _isPowerRoulette, value)) return;
            _nextPower = default;
            if (!value) TakePowers();
        }
    }

    private int _powerEvery = 30;
    public int PowerEvery { get => _powerEvery; set => SetProperty(ref _powerEvery, Math.Clamp(value, 10, 600)); }

    private DateTime _nextPower;
    private readonly List<PowerInfo> _powers = [];

    /// <summary>The powers a run gives; the table's other rows are keys and favors with a meaning of their own.</summary>
    private static readonly OfPack<List<PowerInfo>> Boons = new(d => d.Powers.Where(p => p.Status > 0 && !p.Name.StartsWith('[')).DistinctBy(p => p.Status).ToList());

    private void Roulettes()
    {
        if (IsPowerRoulette && IsUp && DateTime.Now >= _nextPower)
        {
            _nextPower = DateTime.Now.AddSeconds(PowerEvery);
            TakePowers();
            GivePowers(1);
        }

        if (IsWheelOn && IsUp && DateTime.Now >= _nextTurn && !_p.Creatures.IsBusy)
        {
            _nextTurn = DateTime.Now.AddSeconds(WheelEvery);
            Roll();
        }
    }

    private void GivePowers(int count)
    {
        var free = Boons.Value.Where(b => _powers.All(p => p.Status != b.Status) && !_p.Effects.HasSpEffect(Me, (uint)b.Status)).ToList();
        for (var i = 0; i < count && free.Count > 0; i++)
        {
            var power = free[_dice.Next(free.Count)];
            free.Remove(power);
            _powers.Add(power);
            _p.Effects.ApplySpEffect(Me, (uint)power.Status);
        }

        if (_powers.Count > 0) Say(string.Join(", ", _powers.TakeLast(count).Select(p => p.Name)));
    }

    private void TakePowers()
    {
        if (Me != 0)
            foreach (var power in _powers) _p.Effects.RemoveSpEffect(Me, (uint)power.Status);
        _powers.Clear();
    }

    /// <summary>Three at once; once more: three others.</summary>
    public void RandomPowers()
    {
        if (!IsUp) return;
        TakePowers();
        GivePowers(3);
    }

    #endregion

    #region Around the player

    private bool _isThorny, _hasAura, _isSlowField;
    public bool IsThorny { get => _isThorny; set { if (Allowed(value, "Thorns")) SetProperty(ref _isThorny, value); } }
    public bool HasAura { get => _hasAura; set { if (Allowed(value, "Aura")) SetProperty(ref _hasAura, value); } }

    public bool IsSlowField
    {
        get => _isSlowField;
        set
        {
            if (Allowed(value, "Slow Field") && SetProperty(ref _isSlowField, value) && !value) LetGoTheSlow();
        }
    }

    /// <summary>What the player has just lost, those beside him lose three times.</summary>
    private void Prick(int lost)
    {
        var beside = _p.Foes.All.Where(f => f.IsAwake && f.Distance < ThornReach).ToList();
        if (beside.Count > 0) _ = Task.Run(() => _p.Battlefield.Hurt(beside, _ => lost * ThornFactor));
    }

    private void Aura()
    {
        if (!HasAura || !IsUp || _tick % (AuraEvery * SecondTicks) != 0) return;
        var (near, ailment) = (_p.Foes.All.Where(f => f.IsAwake && f.Distance < AuraReach).ToList(), ChosenAilment);
        if (near.Count > 0) _ = Task.Run(() => _p.Battlefield.Give(near, ailment));
    }

    private readonly Dictionary<nint, (EnemyWatch.Foe Foe, float Speed)> _slow = [];
    private volatile bool _isSlowing;

    /// <summary>Half the speed for whoever comes close; whoever leaves gets his own back.</summary>
    private void KeepSlow()
    {
        if (!IsSlowField || _isSlowing) return;
        var near = _p.Foes.All.Where(f => f.IsAwake && f.Distance < SlowReach && !IsHeld(f)).ToList();
        var come = near.Where(f => !_slow.TryGetValue(f.Who, out var known) || known.Foe.Handle != f.Handle).ToList();
        var gone = _slow.Values.Where(s => !IsHeld(s.Foe) && near.All(f => f.Who != s.Foe.Who || f.Handle != s.Foe.Handle)).ToList();
        if (come.Count + gone.Count == 0) return;
        foreach (var s in gone) _slow.Remove(s.Foe.Who);
        foreach (var f in come) _slow[f.Who] = (f, _p.Characters.GetSpeed(f.Who) is > 0 and var speed ? speed : 1);
        _isSlowing = true;
        _ = Task.Run(() =>
        {
            try
            {
                foreach (var s in gone) _p.Battlefield.SetSpeed(s.Foe, s.Speed);
                foreach (var f in come) _p.Battlefield.SetSpeed(f, SlowSpeed);
            }
            finally
            {
                _isSlowing = false;
            }
        });
    }

    private void LetGoTheSlow()
    {
        var all = _slow.Values.ToList();
        _slow.Clear();
        foreach (var s in all)
            if (!GiveBackLater(s.Foe, s.Speed)) _p.Battlefield.SetSpeed(s.Foe, s.Speed);
    }

    /// <summary>Whoever is made to stand still gets this speed when he is let go, not the slow one he had. False: he is not held.</summary>
    private bool GiveBackLater(EnemyWatch.Foe foe, float speed)
    {
        var isHeld = false;
        lock (_frozen)
            foreach (var (_, all) in _frozen.Concat(_floating).Concat(_watching))
                for (var i = 0; i < all.Count; i++)
                    if (all[i].Foe.Who == foe.Who && all[i].Foe.Handle == foe.Handle) (all[i], isHeld) = (all[i] with { Speed = speed }, true);
        return isHeld;
    }

    #endregion
}
