using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NightreignTool.Features;
using NightreignTool.GameData;
using NightreignTool.Services;

namespace NightreignTool.ViewModels;

/// <summary>Whole ideas with creatures: helpers, invaders, a companion, waves, surprises and rewards.</summary>
public sealed partial class CreaturesViewModel
{
    private const int Rare = 2, Legendary = 3;

    private DateTime _nextSurprise, _warUntil;

    /// <summary>The run has ended or the tool goes: nothing of these goes on, and what was only for a while is taken back.</summary>
    private void ForgetIdeas()
    {
        foreach (var (_, back) in _later.ToList()) back();
        _later.Clear();
        _bounties.Clear();
        _fighters.Clear();
        (_wave, _companion, _hasCompanionLived, _warUntil) = (0, 0, false, default);
    }

    private void TickIdeas()
    {
        foreach (var due in _later.Where(l => DateTime.Now >= l.Until).ToList())
        {
            _later.Remove(due);
            due.Back();
        }

        WatchBounties();
        WatchCompanion();
        WatchWaves();
        TickBodyIdeas();
        if (!AreSurprisesOn || DateTime.Now < _nextSurprise) return;
        _nextSurprise = DateTime.Now.AddSeconds(SurpriseEvery);
        Surprise();
    }

    private readonly List<(DateTime Until, Action Back)> _later = [];

    private void ForAWhile(int seconds, Action back) => _later.Add((DateTime.Now.AddSeconds(seconds), back));

    #region Helpers and invaders

    /// <summary>Three of the other Nightfarers come and fight beside the player.</summary>
    public void CallNightfarers()
    {
        if (!_ready || _busy || !_party.Allows(Reach.Run, "Call the Nightfarers")) return;
        _ = CallHeroes(3, Side.Ally, n => $"{n} came");
    }

    /// <summary>One of the other Nightfarers comes and fights against the player.</summary>
    public void Invade()
    {
        if (!_ready || _busy || !_party.Allows(Reach.Run, "Invasion")) return;
        _ = CallHeroes(1, Side.Enemy, n => $"{n} invades");
    }

    private async Task CallHeroes(int count, Side side, Func<string, string> text)
    {
        var orders = Fighters().OrderBy(_ => _dice.Next()).Take(count).Select(f => new CreatureOrder(f, side, 1, Strength)).ToList();
        var came = await Come(orders, Around);
        if (came.Who.Count > 0) Say(text(string.Join(", ", orders.Take(came.Who.Count).Select(o => ShortName(o.Who)))));
    }

    private static string ShortName(CreatureInfo who) => who.Name.Split(" (")[0];

    private IEnumerable<CreatureInfo> Fighters() => _all.Where(c => c.Group == PackBuilder.People && c.Name.Contains("Undertaker Remembrance"));

    public void TurnTarget()
    {
        if (!_ready || !_party.Allows(Reach.Run, "Target Changes Sides")) return;
        var target = _target.GetTargetChrIns();
        if (target == 0 || target == _player.GetPlayerIns())
        {
            Note = "Lock on to somebody first (Target Options in the Target tab must be on)";
            return;
        }

        var ally = _characters.GetTeamType(target) != (int)Side.Ally;
        if (_creatures.All().Contains(target)) _ = TurnOwn(target, ally ? Side.Ally : Side.Enemy);
        else
        {
            var name = _characters.GetHandleByChrIns(target);
            var was = _turned.TryGetValue(target, out var t) && t.Handle == name ? t.Team : TeamOf(target);
            _sides.Remove(target); // the end of a war must not turn it back
            if (ally) _turned[target] = (name, was);
            else _turned.Remove(target);
            SetTeam(target, ally ? (int)Side.Ally : was == (int)Side.Ally ? (int)Side.Enemy : was);
            Note = TurnedText(ally);
        }
    }

    private static string TurnedText(bool ally) => ally ? "It is on your side now" : "It is against you again";

    private async Task TurnOwn(nint who, Side side)
    {
        if (_busy) return;
        nint next = 0;
        _replacements.Hold(who); // for a moment nobody stands there: that is no victory over it
        await Work(() => (next = _creatures.Turn(who, side)) == 0 ? "It could not change sides: " + _creatures.LastError : TurnedText(side == Side.Ally));
        _replacements.Renew(who, next);
        if (_companion == who) _companion = next;
    }

    #endregion

    #region Rewards

    /// <summary>What lies there when somebody the tool has brought is beaten.</summary>
    /// <param name="Until">Then he leaves and takes it with him; null: he stays.</param>
    private sealed record Bounty(int Rarity, DateTime? Until = null)
    {
        public bool HasLived { get; set; }
    }

    private readonly Dictionary<nint, Bounty> _bounties = [];

    private bool _doBossesPay;
    /// <summary>Most bosses leave nothing by themselves: in a run the game's events hand out their reward.</summary>
    public bool DoBossesPay { get => _doBossesPay; set => SetProperty(ref _doBossesPay, value); }

    public static int RarityFor(int health) => health >= 2500 ? Legendary : Rare;

    private void WatchBounties()
    {
        if (_bounties.Count == 0) return;
        var there = _creatures.All().ToHashSet();
        foreach (var (who, bounty) in _bounties.ToList())
        {
            var fate = ReplacementService.FateOf(there.Contains(who), there.Contains(who) ? _characters.GetCurrentHp(who) : 0, bounty.HasLived);
            bounty.HasLived |= fate == ReplacementService.Fate.Fights;
            if (fate == ReplacementService.Fate.Fell && !_replacements.Has(who)) _ = Reward(bounty.Rarity); // in a replaced one's place the run itself pays
            if (fate is ReplacementService.Fate.Fell or ReplacementService.Fate.Gone) _bounties.Remove(who);
            else if (DateTime.Now >= bounty.Until)
            {
                _bounties.Remove(who);
                _creatures.Remove(who);
                Say("It got away");
            }
        }
    }

    /// <summary>Weapons a run gives too, at the player's feet, for everybody to take.</summary>
    private async Task Reward(int rarity, int count = 1)
    {
        var good = Weapons(rarity);
        var gifts = Enumerable.Range(0, count).Select(_ => good[_dice.Next(good.Count)]).ToList();
        while (_busy) await Task.Delay(100);
        await Work(() => gifts.All(g => _items.GiveWeapon(new WeaponOrder(g.Id) { Preset = g.Variants[0].Preset }, GiveMode.Drop)) ? $"{string.Join(", ", gifts.Select(g => g.Name))} lie{(count == 1 ? "s" : "")} there" : _items.LastError);
        Happened?.Invoke(Note);
    }

    private static List<WeaponInfo> Weapons(int rarity) => Pack.Current.Data.Weapons.Where(w => w.Cut == "" && w.Rarity >= rarity && w.Variants.Count > 0 && w.Variants[0].Preset > 0).ToList();

    /// <summary>Weapons rain down where the player stands; everybody can take them.</summary>
    public void DropGifts()
    {
        if (_ready && _party.Allows(Reach.Run, "Gift Shower")) _ = Reward(Rare, 3);
    }

    #endregion

    #region A companion

    private const int CompanionBack = 15;
    private CreatureOrder? _companionOrder;
    private nint _companion;
    private bool _hasCompanionLived;
    private DateTime _companionComes;

    private bool _hasCompanion;
    /// <summary>The creature that was chosen when this went on stays with the player: it keeps up, and comes again when it has fallen and after
    /// every loading screen.</summary>
    public bool HasCompanion
    {
        get => _hasCompanion;
        set
        {
            if (!Allowed(value, "Companion")) return;
            if (value && (_companionOrder = Pick() is { } who ? new CreatureOrder(who, Side.Ally, (float)Size, Strength) : null) == null) return;
            if (!SetProperty(ref _hasCompanion, value)) return;
            _companionComes = default;
            if (value) return;
            if (_ready && _companion != 0) _creatures.Remove(_companion);
            (_companion, _hasCompanionLived) = (0, false);
        }
    }

    private void WatchCompanion()
    {
        if (!HasCompanion || _busy || _companionOrder is not { } order) return;
        if (_companion != 0)
        {
            var isThere = _creatures.All().Contains(_companion);
            var fate = ReplacementService.FateOf(isThere, isThere ? _characters.GetCurrentHp(_companion) : 0, _hasCompanionLived);
            _hasCompanionLived |= fate == ReplacementService.Fate.Fights;
            if (fate is ReplacementService.Fate.Comes or ReplacementService.Fate.Fights) return;
            (_companion, _hasCompanionLived, _companionComes) = (0, false, DateTime.Now.AddSeconds(CompanionBack));
            return;
        }

        if (DateTime.Now < _companionComes || _player.GetCurrentHp() <= 0) return;
        _companionComes = DateTime.Now.AddSeconds(CompanionBack);
        _ = CompanionComes(order);
    }

    private async Task CompanionComes(CreatureOrder order)
    {
        var came = await Come([order], Around);
        if (came.Who.Count == 0) return;
        if (!HasCompanion)
        {
            foreach (var who in came.Who) _creatures.Remove(who);
            return;
        }

        _companion = came.Who[0];
        Say($"{ShortName(order.Who)} is at your side");
    }

    #endregion

    #region Waves

    private const int BossWave = 5, MostInWave = 10;
    private readonly Dictionary<nint, bool> _fighters = []; // this wave's, and whether they have been seen alive
    private int _wave;
    private DateTime _nextWave;

    private bool _areWavesOn;
    public bool AreWavesOn
    {
        get => _areWavesOn;
        set
        {
            if (!Allowed(value, "Waves") || !SetProperty(ref _areWavesOn, value)) return;
            _fighters.Clear();
            (_wave, _nextWave) = (0, DateTime.Now.AddSeconds(3));
        }
    }

    private int _wavePause = 15;
    /// <summary>Seconds between a wave's end and the next one.</summary>
    public int WavePause { get => _wavePause; set => SetProperty(ref _wavePause, Math.Clamp(value, 5, 120)); }

    /// <summary>What a wave is made of: every second one is one creature larger, and all grow stronger; every fifth is a single boss.</summary>
    /// <param name="strength">Of the first wave.</param>
    /// <param name="most">How many there is room for.</param>
    public static (int Count, int Strength, bool IsBoss) WaveOf(int number, int strength, int most)
    {
        var isBoss = number % BossWave == 0;
        return (isBoss ? 1 : Math.Clamp(2 + number / 2, 1, Math.Max(1, most)), Math.Min(CreatureService.Strongest, strength + (isBoss ? number : number - 1) / 2), isBoss);
    }

    private void WatchWaves()
    {
        if (!AreWavesOn || _busy) return;
        if (_fighters.Count > 0)
        {
            var there = _creatures.All().ToHashSet();
            foreach (var (who, hasLived) in _fighters.ToList())
            {
                var fate = ReplacementService.FateOf(there.Contains(who), there.Contains(who) ? _characters.GetCurrentHp(who) : 0, hasLived);
                if (fate is ReplacementService.Fate.Fell or ReplacementService.Fate.Gone) _fighters.Remove(who);
                else _fighters[who] = hasLived || fate == ReplacementService.Fate.Fights;
            }

            if (_fighters.Count > 0) return;
            _nextWave = DateTime.Now.AddSeconds(WavePause);
            Say($"Wave {_wave} is beaten, the next one comes in {WavePause} s");
            return;
        }

        if (DateTime.Now < _nextWave || _player.GetCurrentHp() <= 0) return;
        _nextWave = DateTime.Now.AddSeconds(WavePause); // tried again then when nobody can come now
        _ = NextWave();
    }

    private async Task NextWave()
    {
        var (count, strength, isBoss) = WaveOf(_wave + 1, Strength, Math.Min(MostInWave, _creatures.Room));
        var orders = Enumerable.Range(0, count).Select(_ => isBoss ? BossFor(_wave + 1) : Pick()).OfType<CreatureInfo>().Select(who => new CreatureOrder(who, Side.Enemy, isBoss ? 1 : (float)Size, strength)).ToList();
        if (orders.Count == 0) return;
        var came = await Come(orders, Around);
        if (came.Who.Count == 0) return;
        if (!AreWavesOn)
        {
            foreach (var who in came.Who) _creatures.Remove(who);
            return;
        }

        _wave++;
        foreach (var who in came.Who) _fighters[who] = _characters.GetCurrentHp(who) > 0;
        if (isBoss) _bounties[came.Who[0]] = new Bounty(Legendary);
        var names = orders.Take(came.Who.Count).Select(o => ShortName(o.Who)).GroupBy(n => n).Select(g => g.Count() == 1 ? g.Key : $"{g.Count()} x {g.Key}");
        Say($"Wave {_wave}: {string.Join(", ", names)}");
    }

    /// <summary>The later the wave, the bigger the boss.</summary>
    private CreatureInfo? BossFor(int wave)
    {
        var fit = _creatures.Bearable(_all.Where(c => c.Group == PackBuilder.Bosses && c.Hp >= 800 && c.Hp <= 1200 + 300 * wave && !_creatures.IsRisky(c)).ToList());
        return fit.Count == 0 ? null : fit[_dice.Next(fit.Count)];
    }

    #endregion

    #region Surprises

    private bool _areSurprisesOn;
    public bool AreSurprisesOn { get => _areSurprisesOn; set { if (!Allowed(value, "Surprises") || !SetProperty(ref _areSurprisesOn, value)) return; _nextSurprise = DateTime.Now.AddSeconds(SurpriseEvery); } }

    private int _surpriseEvery = 60;
    public int SurpriseEvery { get => _surpriseEvery; set { if (SetProperty(ref _surpriseEvery, Math.Clamp(value, 10, 600))) _nextSurprise = DateTime.Now.AddSeconds(_surpriseEvery); } }

    private const int Kinds = 12, Scarab = 11, SizeSeconds = 30, ScarabSeconds = 60;
    internal const int ScarabModel = 4191;

    /// <summary>One thing out of twelve, by the dice.</summary>
    public void Surprise() => _ = Surprise(_dice.Next(Kinds));

    /// <summary>What is announced has happened: when nobody can come, nothing is said.</summary>
    public async Task Surprise(int kind)
    {
        if (!_ready || _busy) return;
        var safe = _all.Where(c => !_creatures.IsRisky(c)).ToList();
        var common = safe.Where(c => c.Group == PackBuilder.Enemies && c.Hp is > 60 and < 900).ToList();
        var large = safe.Where(c => c.Group is PackBuilder.Enemies or PackBuilder.Bosses && c.Hp is >= 900 and < 3000).ToList();
        CreatureInfo? Draw(List<CreatureInfo> from) => _creatures.Bearable(from) is { Count: > 0 } some ? some[_dice.Next(some.Count)] : null;

        async Task<Arrival> Try(int count, CreatureInfo? who, float size, Func<string, string> text)
        {
            if (who == null) return Arrival.None;
            var came = await Come(Enumerable.Repeat(new CreatureOrder(who, Side.Enemy, size, Strength), count).ToList(), Around);
            if (came.Who.Count > 0) Say(text(who.Name));
            return came;
        }

        switch (kind)
        {
            case 0:
                await Try(3, Draw(common), 1, n => $"Ambush: {n}");
                break;
            case 1:
                await Try(1, Draw(common), 2.5f, n => $"A giant: {n}");
                break;
            case 2:
                await Try(1, Draw(large), 1, n => $"{n} invades");
                break;
            case 3:
                await CallHeroes(1, Side.Ally, n => $"{n} helps you");
                break;
            case 4:
                _warUntil = DateTime.Now.AddSeconds(CivilWarSeconds);
                SetSides();
                Say($"Civil war for {CivilWarSeconds} seconds");
                break;
            case 5:
                await Reward(Rare);
                break;
            case 6:
                await CallHeroes(1, Side.Enemy, n => $"{n} invades");
                break;
            case 7 when Math.Abs(MySize - 1) < 1e-3: // not while the player has chosen a size himself
                var tiny = _dice.Next(2) == 0;
                MySize = tiny ? 0.4 : 2.2;
                ForAWhile(SizeSeconds, () => MySize = 1);
                Say($"You are {(tiny ? "tiny" : "a giant")} for {SizeSeconds} seconds");
                break;
            case 8 when Math.Abs(EnemySize - 1) < 1e-3:
                var small = _dice.Next(2) == 0;
                EnemySize = small ? 0.4 : 2;
                ForAWhile(SizeSeconds, () => EnemySize = 1);
                Say($"All enemies are {(small ? "tiny" : "giants")} for {SizeSeconds} seconds");
                break;
            case 9:
                var runes = _dice.Next(2, 11) * 1000;
                _player.GiveRunes(runes);
                Say($"{runes} runes for you");
                break;
            case 10:
                if (_player.GetCurrentHp() > 0)
                {
                    _player.SetFullHp();
                    _player.SetFullFp();
                }

                var healed = HealAllies();
                Say(healed == 0 ? "You are healed" : healed == 1 ? "You and 1 ally are healed" : $"You and {healed} allies are healed");
                break;
            case Scarab when safe.FirstOrDefault(c => c.Model == ScarabModel) is { } scarab:
                var hunted = await Try(1, scarab, 1, _ => $"A scarab carries a treasure: you have {ScarabSeconds} seconds");
                if (hunted.Who.Count > 0) _bounties[hunted.Who[0]] = new Bounty(Legendary, DateTime.Now.AddSeconds(ScarabSeconds));
                break;
            default:
                await Try(2, Draw(common), 0.5f, n => $"Two dwarfs: {n}");
                break;
        }
    }

    #endregion
}
