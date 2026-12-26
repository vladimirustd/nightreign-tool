using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NightreignTool.Features;
using NightreignTool.GameData;
using NightreignTool.Services;

namespace NightreignTool.ViewModels;

/// <summary>Other bosses in the places of the run's own: in the field, behind the seals of the evergaols, at the end of a day and at the end of the
/// expedition. The old one waits out of sight and falls with the new one, so the run goes on as if it had been beaten; every player sees
/// and fights the new one.</summary>
public sealed partial class CreaturesViewModel
{
    private const float BossNear = 80, WidestInside = 4, TallestInside = 9;
    private const int AsTheyAre = 0, AnyBoss = 1, ChosenOne = 2, OneOfTheStarred = 3, LeastBossHealth = 600, StrongestFew = 20;
    private const double LeastShare = 0.55;

    /// <summary>What each strength makes of a creature's health, from 1 on.</summary>
    private static double[] HealthAt => Pack.Current.Data.Means.StrengthHealth is { Length: > 0 } known ? known : [1];

    public static IReadOnlyList<string> BossChoices { get; } = ["As they are", "Any other boss", "The chosen creature", "One of your starred"];

    /// <summary>Who is near and who falls, for everything on this page; null: nobody looks (tests).</summary>
    public EnemyWatch? Foes
    {
        get;
        init
        {
            field = value;
            value?.Askers.Add(() => TakesShapes || HaveBossesTwins || _swaps.Count > 0 || _bossChoice.Any(c => c != AsTheyAre));
        }
    }

    private readonly int[] _bossChoice = new int[Enum.GetValues<BossKind>().Length];
    private readonly Dictionary<long, CreatureInfo> _standIns = []; // the old one's handle: he who left and comes back meets the same one again
    private readonly HashSet<int> _usedBosses = [];
    private DateTime _bossAgain;

    private int Choice(BossKind kind) => _bossChoice[(int)kind];

    private void SetChoice(BossKind kind, int choice, string property)
    {
        choice = Math.Clamp(choice, 0, BossChoices.Count - 1);
        if (Choice(kind) == choice || !Allowed(choice != AsTheyAre, "Boss Replacer")) return;
        _bossChoice[(int)kind] = choice;
        OnPropertyChanged(property);
    }

    public int FieldBosses { get => Choice(BossKind.Field); set => SetChoice(BossKind.Field, value, nameof(FieldBosses)); }
    public int GaolBosses { get => Choice(BossKind.Evergaol); set => SetChoice(BossKind.Evergaol, value, nameof(GaolBosses)); }
    public int NightBosses { get => Choice(BossKind.Night); set => SetChoice(BossKind.Night, value, nameof(NightBosses)); }
    public int LordBosses { get => Choice(BossKind.Nightlord); set => SetChoice(BossKind.Nightlord, value, nameof(LordBosses)); }
    public int PlaceBosses { get => Choice(BossKind.Place); set => SetChoice(BossKind.Place, value, nameof(PlaceBosses)); }

    private void NoBossChoices() => (FieldBosses, GaolBosses, NightBosses, LordBosses, PlaceBosses) = (0, 0, 0, 0, 0);

    /// <summary>All five kinds at once.</summary>
    public void EveryBoss()
    {
        if (!Allowed(true, "Boss Replacer")) return;
        var on = _bossChoice.All(c => c == AsTheyAre);
        (FieldBosses, GaolBosses, NightBosses, LordBosses, PlaceBosses) = on ? (AnyBoss, AnyBoss, AnyBoss, AnyBoss, AnyBoss) : (0, 0, 0, 0, 0);
        Say(on ? "Every boss makes room for another one" : "The bosses are as they were");
    }

    private bool _areBossesFair = true;
    /// <summary>The new one gets about the health of the old one.</summary>
    public bool AreBossesFair { get => _areBossesFair; set => SetProperty(ref _areBossesFair, value); }

    private bool _isNoBossTwice = true;
    public bool IsNoBossTwice { get => _isNoBossTwice; set => SetProperty(ref _isNoBossTwice, value); }

    /// <summary>The strength at which a creature with this health in its table comes closest to a wanted one.</summary>
    public static int StrengthFor(int wanted, int bare)
    {
        if (bare <= 0 || wanted <= bare) return 0;
        var best = Enumerable.Range(0, HealthAt.Length).MinBy(i => Math.Abs(HealthAt[i] * bare - wanted));
        return best == 0 ? 0 : best + 1;
    }

    /// <summary>Who may stand in for a boss: of some weight, not one that can end the game; indoors nobody who would not fit; and one that can
    /// be made about as strong. When nobody can, the strongest few.</summary>
    public static List<CreatureInfo> StandInsFor(BossKind kind, int health, IEnumerable<CreatureInfo> all, Func<CreatureInfo, bool> isLeftOut)
    {
        var fit = all.Where(c => c.Group == PackBuilder.Bosses && c.Hp >= LeastBossHealth && !isLeftOut(c) && (kind is not (BossKind.Evergaol or BossKind.Place) || c.Radius <= WidestInside && c.Height <= TallestInside)).ToList();
        var strong = fit.Where(c => c.Hp * HealthAt[^1] >= health * LeastShare).ToList();
        return strong.Count > 0 ? strong : fit.OrderByDescending(c => c.Hp).Take(StrongestFew).ToList();
    }

    private CreatureInfo? StandInFor(EnemyWatch.Foe old, BossKind kind)
    {
        if (_standIns.TryGetValue(old.Handle, out var known)) return known;
        List<CreatureInfo> from = Choice(kind) switch
        {
            ChosenOne => Selected is { } one ? [one] : [],
            OneOfTheStarred => _all.Where(c => _stars.Contains(c.Npc) && !_creatures.IsRisky(c)).ToList(),
            _ => StandInsFor(kind, old.MostHp, _all, c => _creatures.IsRisky(c) || c.Npc == old.Npc || c.Model == old.Model || IsNoBossTwice && _usedBosses.Contains(c.Model))
        };
        if (from.Count == 0 && Choice(kind) == AnyBoss && _usedBosses.Count > 0) // everybody has been there once: from the beginning
        {
            _usedBosses.Clear();
            return StandInFor(old, kind);
        }

        return from.Count == 0 ? null : from[_dice.Next(from.Count)];
    }

    private const int LeastNightHealth = 3000;

    /// <summary>The ring has closed on the night's circle.</summary>
    public Func<bool> IsNightFight { get; init; } = () => false;

    /// <summary>What part it plays in the run. Many a night boss has no name that says so (Smelter Demon, Ghostflame Dragon …): in the night's
    /// circle a strong one is the boss, unless he is a herald of it.</summary>
    private BossKind KindNow(EnemyWatch.Foe foe) => BossKinds.Of(foe.Npc) is var kind && kind == BossKind.None && foe.MostHp >= LeastNightHealth && !BossKinds.IsOnlyBeside(foe.Npc) && IsNightFight() ? BossKind.Night : kind;

    /// <summary>One at a look: each takes a moment of the game's time.</summary>
    private void WatchBosses()
    {
        if (Foes == null || _busy || DateTime.Now < _bossAgain || _bossChoice.All(c => c == AsTheyAre)) return;
        var old = Foes.All.FirstOrDefault(f => f is { IsAwake: true, IsOwn: false, Distance: < BossNear } && KindNow(f) is var kind and not BossKind.None && Choice(kind) != AsTheyAre && !_replacements.Has(f.Who)
                                                   && !_ofOthers.Contains(f.Who) // else two tools would replace each other's for ever
                                                   && !_leftAlone.Contains(f.Handle) && SwapFor(f) == null // the map's own orders go first
                                                   && !_creatures.IsMounted(f.Who));
        if (old == null) return;
        var part = KindNow(old);
        if (_creatures.Room <= 0 || StandInFor(old, part) is not { } next)
        {
            _bossAgain = DateTime.Now.AddSeconds(3);
            return;
        }

        var order = new CreatureOrder(next, Side.Enemy, 1, AreBossesFair ? StrengthFor(old.MostHp, next.Hp) : Strength);
        if (!_replacements.Replace(old.Who, order))
        {
            _bossAgain = DateTime.Now.AddSeconds(3);
            Note = $"{next.Name}: {_replacements.LastError}";
            return;
        }

        _standIns[old.Handle] = next;
        _usedBosses.Add(next.Model);
        var name = Pack.Current.Data.EnemyNames.GetValueOrDefault(old.Npc, "the old boss");
        Say($"{ShortName(next)} stands in for {name.Split(" (")[0]}");
    }

    private const float TwinNear = 45;
    private readonly HashSet<long> _twins = []; // the handles of those who have theirs

    private bool _haveBossesTwins;
    /// <summary>A boss that comes near brings a second one like itself. The run only knows the first one: that one opens the door and pays.</summary>
    public bool HaveBossesTwins { get => _haveBossesTwins; set { if (Allowed(value, "Double Bosses")) SetProperty(ref _haveBossesTwins, value); } }

    private void WatchTwins()
    {
        if (Foes == null || !HaveBossesTwins || _busy || _creatures.Room <= 0) return;
        var boss = Foes.All.FirstOrDefault(f => f is { IsAwake: true, IsOwn: false, Distance: < TwinNear } && KindNow(f) is var kind and not BossKind.None && Choice(kind) == AsTheyAre && !_ofOthers.Contains(f.Who) && !_twins.Contains(f.Handle));
        if (boss == null) return;
        _twins.Add(boss.Handle);
        if (KindOf(boss) is not { } who || _creatures.IsRisky(who)) return;
        _ = Twin();

        async Task Twin()
        {
            var came = await Come([new CreatureOrder(who, Side.Enemy, 1, StrengthFor(boss.MostHp, who.Hp))], NextTo, 0, boss.At);
            if (came.Who.Count > 0) Say($"{ShortName(who)} is not alone");
        }
    }

    private void ForgetBosses(bool isNewRun)
    {
        _twins.Clear();
        _standIns.Clear();
        ForgetSwaps();
        if (isNewRun) _usedBosses.Clear();
    }
}
