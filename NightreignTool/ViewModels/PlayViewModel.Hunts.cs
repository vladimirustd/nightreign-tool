using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NightreignTool.Features;
using NightreignTool.GameData;
using NightreignTool.Services;

namespace NightreignTool.ViewModels;

/// <summary>Who comes for the player, what is to be won, and the dice.</summary>
public sealed partial class PlayViewModel
{
    private const int HuntSeconds = 150, NemesisEvery = 150, RushPause = 15, WantedSeconds = 60, DuelSeconds = 45, MostRank = 8;
    private const float WantedReach = 60;

    /// <summary>Somebody comes against the player by himself: only in an expedition, and one after the other.</summary>
    private bool CanSend => IsUp && _p.Run.IsInRun && !_p.Creatures.IsBusy && _p.Creatures.RoomLeft > 0;

    private void Hunts()
    {
        if (_wanted is { } wanted && DateTime.Now >= wanted.Until)
        {
            _wanted = null;
            Say("The wanted one has got away");
        }

        if (_duel is { } duel && (DateTime.Now >= duel.Until || _p.Characters.GetHandleByChrIns(duel.With.Who) != duel.With.Handle)) EndDuel("The duel is over"); // its fall is seen elsewhere
        WatchNemesis();
        if (!CanSend) return;
        if (IsHunted && DateTime.Now >= _nextHunt)
        {
            _nextHunt = DateTime.Now.AddSeconds(HuntEvery);
            _ = SendHunter();
        }
        else if (HasNemesis && _nemesisNow == 0 && DateTime.Now >= _nextNemesis)
        {
            _nextNemesis = DateTime.Now.AddSeconds(NemesisEvery);
            _ = SendNemesis();
        }
        else if (IsBossRush) WatchRush();
    }

    /// <summary>One has fallen, wherever it was.</summary>
    private void HuntsSee(EnemyWatch.Foe foe)
    {
        if (_wanted is { } wanted && wanted.Who.Who == foe.Who && wanted.Who.Handle == foe.Handle)
        {
            _wanted = null;
            Say("The wanted one has fallen");
            _p.Creatures.Pay(false);
        }

        if (_duel is { } duel && duel.With.Who == foe.Who) EndDuel("You have won the duel");
        if (foe.Who == _nemesisNow && _nemesisNow != 0) NemesisFalls();
        if (foe.Who == _rushFoe && _rushFoe != 0) RushGoesOn();
    }

    #region A hunter

    private bool _isHunted;
    public bool IsHunted { get => _isHunted; set { if (Allowed(value, "Hunted") && SetProperty(ref _isHunted, value)) _nextHunt = DateTime.Now.AddSeconds(5); } }

    private int _huntEvery = 180;
    public int HuntEvery { get => _huntEvery; set => SetProperty(ref _huntEvery, Math.Clamp(value, 30, 900)); }

    private DateTime _nextHunt;

    private static bool IsHunter(CreatureInfo c) => c.Group == PackBuilder.Bosses && c.Hp is >= 900 and <= 6000 && c.Radius <= 4;

    private async Task SendHunter()
    {
        if (_p.Creatures.Draw(IsHunter) is not { } who) return;
        var came = await Bring(new CreatureOrder(who, Side.Enemy, 1, _p.Creatures.Strength), null, n => $"{n} hunts you: a legendary weapon if you beat it within {HuntSeconds} seconds");
        if (came != 0) _p.Creatures.PutPriceOn(came, true, HuntSeconds);
    }

    #endregion

    #region A nemesis

    private bool _hasNemesis;
    /// <summary>One of the Nightfarers comes again and again, and grows with every fall, his own and the player's.</summary>
    public bool HasNemesis
    {
        get => _hasNemesis;
        set
        {
            if (!Allowed(value, "Nemesis") || !SetProperty(ref _hasNemesis, value)) return;
            (_nemesis, _rank, _nextNemesis) = (null, 0, DateTime.Now.AddSeconds(5));
            if (!value && _nemesisNow != 0) _p.Creatures.Take(_nemesisNow);
            _nemesisNow = 0;
        }
    }

    private CreatureInfo? _nemesis;
    private nint _nemesisNow;
    private int _rank;
    private DateTime _nextNemesis;

    private async Task SendNemesis()
    {
        _nemesis ??= _p.Creatures.DrawNightfarer();
        if (_nemesis is not { } who) return;
        var came = await Bring(new CreatureOrder(who, Side.Enemy, 1 + 0.06f * _rank, Math.Min(CreatureService.Strongest, _p.Creatures.Strength + 2 * _rank)), null,
            n => _rank == 0 ? $"{n} is your nemesis now" : $"{n} is back, stronger than before");
        if (!HasNemesis && came != 0) _p.Creatures.Take(came);
        else _nemesisNow = came;
    }

    private void WatchNemesis()
    {
        // when it is beaten, its fall is seen while it still lies there: whoever is simply gone has stayed behind
        if (_nemesisNow != 0 && !_p.Creatures.IsStillThere(_nemesisNow)) (_nemesisNow, _nextNemesis) = (0, DateTime.Now.AddSeconds(NemesisEvery));
    }

    private void NemesisFalls()
    {
        (_nemesisNow, _nextNemesis, _rank) = (0, DateTime.Now.AddSeconds(NemesisEvery), Math.Min(MostRank, _rank + 1));
        Say($"{Short(_nemesis!)} has fallen, and will come back stronger");
        _p.Creatures.Pay(_rank >= 3);
    }

    private void NemesisLaughs()
    {
        if (_nemesisNow == 0) return;
        var who = _nemesisNow;
        (_nemesisNow, _nextNemesis, _rank) = (0, DateTime.Now.AddSeconds(NemesisEvery), Math.Min(MostRank, _rank + 1));
        _p.Creatures.Take(who);
        Say($"{Short(_nemesis!)} laughs at you and leaves");
    }

    #endregion

    #region One boss after the other

    private bool _isBossRush;
    public bool IsBossRush
    {
        get => _isBossRush;
        set
        {
            if (!Allowed(value, "Boss Rush") || !SetProperty(ref _isBossRush, value)) return;
            if (!value && _rushFoe != 0) _p.Creatures.Take(_rushFoe);
            (_rushFoe, _rushBeaten, _rushStarted, _nextRush) = (0, 0, DateTime.Now, DateTime.Now.AddSeconds(5));
        }
    }

    private int _rushLength = 5;
    public int RushLength { get => _rushLength; set => SetProperty(ref _rushLength, Math.Clamp(value, 2, 20)); }

    private nint _rushFoe;
    private int _rushBeaten;
    private DateTime _rushStarted, _nextRush;

    /// <summary>What the boss of this number is like: each has more health than the last.</summary>
    public static bool FitsRush(CreatureInfo c, int number) => c.Group == PackBuilder.Bosses && c.Radius <= 5 && c.Hp >= 500 + 250 * Math.Min(number, 8) && c.Hp <= 2000 + 1000 * number;

    private void WatchRush()
    {
        if (_rushFoe != 0)
        {
            if (!_p.Creatures.IsStillThere(_rushFoe)) // gone, and nobody beat it: it fell through the ground, or was left far behind
            {
                _rushFoe = 0;
                Say("The boss got lost and does not count: another one comes in its place");
            }

            return;
        }

        if (DateTime.Now < _nextRush) return;
        _nextRush = DateTime.Now.AddSeconds(RushPause);
        _ = SendRushBoss();
    }

    private async Task SendRushBoss()
    {
        var number = _rushBeaten + 1;
        if (_p.Creatures.Draw(c => FitsRush(c, number)) is not { } who) return;
        var came = await Bring(new CreatureOrder(who, Side.Enemy, 1, Math.Min(CreatureService.Strongest, _p.Creatures.Strength + _rushBeaten)), null, n => $"Boss {number} of {RushLength}: {n}");
        if (!IsBossRush && came != 0) _p.Creatures.Take(came);
        else _rushFoe = came;
    }

    private void RushGoesOn()
    {
        (_rushFoe, _nextRush) = (0, DateTime.Now.AddSeconds(RushPause));
        _rushBeaten++;
        if (_rushBeaten < RushLength)
        {
            Say($"{_rushBeaten} of {RushLength} beaten, the next one comes in {RushPause} seconds");
            return;
        }

        var took = DateTime.Now - _rushStarted;
        IsBossRush = false;
        Say($"Boss rush won in {took:m\\:ss}");
        _p.Creatures.Pay(true, 2);
    }

    #endregion

    #region To be won

    private (EnemyWatch.Foe Who, DateTime Until)? _wanted;

    /// <summary>A price on the head of one of the enemies near.</summary>
    public void PutPrice()
    {
        if (!IsUp || !_p.Party.Allows(Reach.Run, "Wanted")) return;
        var some = Near(WantedReach, false).Where(f => !f.IsOwn).ToList();
        if (some.Count == 0)
        {
            Say("No enemy is near whom a price could be put on");
            return;
        }

        var who = some[_dice.Next(some.Count)];
        _wanted = (who, DateTime.Now.AddSeconds(WantedSeconds));
        Say($"Wanted: {NameOf(who)}, {who.Distance:0} m away. A rare weapon if it falls within {WantedSeconds} seconds");
    }

    private static string NameOf(EnemyWatch.Foe foe) => (Pack.Current.Data.EnemyNames.GetValueOrDefault(foe.Npc) ?? Pack.Current.Data.ModelNames.GetValueOrDefault(foe.Model) ?? "an enemy").Split(" (")[0];

    private (EnemyWatch.Foe With, DateTime Until)? _duel;

    /// <summary>The player and the one he locks on to; all others watch.</summary>
    public void Duel()
    {
        if (Aim("Duel") is not { } foe) return;
        LetGo(_watching); // those of the last duel: the new opponent may be one of them
        var others = Near(FightReach).Where(f => f.Who != foe.Who && !IsHeld(f)).ToList();
        _duel = (foe, DateTime.Now.AddSeconds(DuelSeconds));
        if (others.Count > 0) _ = Task.Run(() => Hold(_watching, DuelSeconds, _p.Battlefield.Freeze(others)));
        Say(others.Count == 0 ? "A duel: nobody else is near" : $"A duel: {others.Count} watch, {DuelSeconds} seconds at most");
    }

    private void EndDuel(string text)
    {
        _duel = null;
        LetGo(_watching);
        Say(text);
    }

    /// <summary>The plain wolf of this mod; null: it has none.</summary>
    internal static CreatureInfo? WolfOf(ModData data) => data.Creatures.Where(c => c is { Name: "Wolf", Fragile: false, HasBrokenBones: false, IsMindless: false }).MinBy(c => c.Npc);

    public void WolfPack()
    {
        if (!IsUp || _p.Creatures.IsBusy || !_p.Party.Allows(Reach.Run, "Wolf Pack")) return;
        if (WolfOf(Pack.Current.Data) is not { } kind || _p.Creatures.Draw(c => c.Npc == kind.Npc) is not { } wolf) return;
        var order = new CreatureOrder(wolf, Side.Ally, 1.2f, Math.Min(CreatureService.Strongest, _p.Creatures.Strength + 5));
        _ = Pack3();

        async Task Pack3()
        {
            var came = await _p.Creatures.Bring([order, order, order]);
            if (came.Who.Count > 0) Say(came.Who.Count == 1 ? "A wolf runs with you" : $"{came.Who.Count} wolves run with you");
        }
    }

    private static readonly string[] SupplyGroups = ["Pots & Jars", "Consumables", "Greases", "Throwables", "Perfumes"];
    private const int SupplyKinds = 4;

    /// <summary>Things to throw, to eat and to put on a blade, for everybody to take.</summary>
    public void SupplyDrop()
    {
        if (!IsUp || !_p.Party.Allows(Reach.Run, "Supply Drop")) return;
        var some = Pack.Current.Data.Goods.Where(g => g.Cut == "" && SupplyGroups.Contains(g.Group)).OrderBy(_ => _dice.Next()).Take(SupplyKinds).ToList();
        if (some.Count == 0) return;
        _ = Work(() => some.All(g => _p.ItemService.GiveGoods(g.Id, Math.Clamp(g.Max, 1, 3), GiveMode.Drop)) ? $"Supplies: {string.Join(", ", some.Select(g => g.Name))}" : "The game would not drop them");
    }

    /// <summary>One weapon or talisman of any kind.</summary>
    public void MysteryBox()
    {
        if (!IsUp || !_p.Party.Allows(Reach.Run, "Mystery Box")) return;
        var d = Pack.Current.Data;
        if (_dice.Next(4) == 0)
        {
            var talismans = d.Talismans.Where(t => t.Cut == "").ToList();
            if (talismans.Count == 0) return;
            var talisman = talismans[_dice.Next(talismans.Count)];
            _ = Work(() => _p.ItemService.GiveTalisman(talisman.Id, GiveMode.Drop) ? $"In the box: {talisman.Name}" : "The box is empty");
            return;
        }

        var weapons = d.Weapons.Where(w => w.Cut == "" && w.Variants.Count > 0 && w.Variants[0].Preset > 0).ToList();
        if (weapons.Count == 0) return;
        var weapon = weapons[_dice.Next(weapons.Count)];
        _ = Work(() => _p.ItemService.GiveWeapon(new WeaponOrder(weapon.Id) { Preset = weapon.Variants[0].Preset }, GiveMode.Drop) ? $"In the box: {weapon.Name}" : "The box is empty");
    }

    #endregion

    #region The dice

    private bool _isWheelOn;
    public bool IsWheelOn { get => _isWheelOn; set { if (Allowed(value, "Wheel of Fortune") && SetProperty(ref _isWheelOn, value)) _nextTurn = DateTime.Now.AddSeconds(WheelEvery); } }

    private int _wheelEvery = 60;
    public int WheelEvery { get => _wheelEvery; set { if (SetProperty(ref _wheelEvery, Math.Clamp(value, 15, 600))) _nextTurn = DateTime.Now.AddSeconds(_wheelEvery); } }

    private DateTime _nextTurn;

    /// <summary>One of many things, good or bad; what needs enemies only when some are there.</summary>
    public void Roll()
    {
        if (!IsUp || !_p.Party.Allows(Reach.Run, "Roll the Dice")) return;
        List<Action> can =
        [
            MysteryBox, SupplyDrop, WolfPack, _p.Creatures.ScarabHunt, _p.Creatures.Surprise,
            () => GivePowers(1),
            () =>
            {
                _p.Player.SetFullHp();
                _p.Player.SetFullFp();
                Say("You are healed");
            },
            () =>
            {
                Drain(0.5);
                Say("Half of your health is gone");
            }
        ];
        if (_p.Run.IsInRun) can.Add(() => _ = SendHunter());
        if (Near(Reach40, false).Count > 0)
            can.AddRange([BlackHole, Shockwave, MusicalChairs, StopTime, ZeroGravity, PutPrice, () =>
            {
                AilmentPick = _dice.Next(Ailments.Count);
                Plague();
            }]);
        can[_dice.Next(can.Count)]();
    }

    #endregion
}
