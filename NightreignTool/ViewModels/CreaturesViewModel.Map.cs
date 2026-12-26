using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using NightreignTool.Features;
using NightreignTool.GameData;
using NightreignTool.Services;

namespace NightreignTool.ViewModels;

/// <summary>Whom an order from the map is for.</summary>
public abstract record SwapKey;

/// <summary>One enemy, whoever he is.</summary>
public sealed record OneEnemy(long Handle) : SwapKey;

/// <summary>The boss of one of the run's places, also before he is there.</summary>
public sealed record BossOfPlace(int Spot) : SwapKey;

/// <summary>The boss at the end of the first or the second day.</summary>
public sealed record BossOfNight(int Night) : SwapKey;

/// <summary>The enemy replacer of the Map page: only the one who was clicked makes room. Whoever is far away, or has not appeared yet, does so when the player is near him.</summary>
public sealed partial class CreaturesViewModel
{
    /// <param name="At">Where a place or a night's circle lies on the map picture.</param>
    /// <param name="Kind">What part the boss of a place plays; None for one enemy.</param>
    /// <param name="Who">The one enemy.</param>
    public sealed record Swap(SwapKey Key, string Title, CreatureInfo With, Vector2 At = default, BossKind Kind = BossKind.None, nint Who = 0);

    private const float PlaceReach = 60, NightReach = 75; // metres on the map between a place and its boss
    private const double SwapAgainSeconds = 3;

    private readonly Dictionary<SwapKey, Swap> _swaps = [];
    private readonly Dictionary<long, SwapKey> _swapped = []; // the old one's handle: by which order he went
    private readonly HashSet<long> _leftAlone = []; // who was put back by hand: the Boss Replacer does not take him again
    private DateTime _swapAgain;

    /// <summary>A point of the loaded scene on the map picture.</summary>
    public Func<Vector3, Vector2?> OnMap { get; init; } = _ => null;

    /// <summary>The orders that hold in this run.</summary>
    public IReadOnlyCollection<Swap> Swaps => _swaps.Values;

    public Swap? SwapOf(SwapKey key) => _swaps.GetValueOrDefault(key);

    /// <summary>The orders have changed, or one of them has been carried out.</summary>
    public event Action? SwapsChanged;

    /// <summary>What boss a place of the map can have; None: it has none to replace.</summary>
    public static BossKind KindAt(string place) => place switch
    {
        "Field boss" or "Strong field boss" => BossKind.Field,
        "Evergaol" => BossKind.Evergaol,
        "Camp" or "Small Camp" or "Fort" or "Ruins" or "Great Church" or "Castle" or "Blacksmith Village" => BossKind.Place,
        _ => BossKind.None
    };

    /// <summary>For the watch: the bar of an old one is that of the one who is fought in his place.</summary>
    public IEnumerable<(long Old, nint New)> StandIns() => _replacements.Pairs.Select(p => (p.Handle, p.New));

    /// <summary>The run's own enemy whom somebody of the tool's stands in for; null: he stands for nobody.</summary>
    public (nint Who, long Handle, string Name)? OldBehind(nint who) => _replacements.Pairs.FirstOrDefault(p => p.New == who) is { Old: not 0 } p
        ? (p.Old, p.Handle, Pack.Current.Data.EnemyNames.GetValueOrDefault((int)_characters.GetNpcParamId(p.Old), "the old one").Split(" (")[0]) : null;

    /// <summary>Who stands there instead of the one with this order now.</summary>
    public string? StandInNow(SwapKey key)
    {
        foreach (var (_, handle, now) in _replacements.Pairs)
            if ((_swapped.GetValueOrDefault(handle) ?? new OneEnemy(handle)) == key || key is OneEnemy one && one.Handle == handle)
                return _creatures.OrderOf(now) is { } order ? ShortName(order.Who) : "somebody else";
        return null;
    }

    /// <summary>One of the bosses by the dice, who can end no game and is not the old one himself.</summary>
    public CreatureInfo? AnyStandIn(BossKind kind, int health, int npc)
    {
        var some = StandInsFor(kind, health, _all, c => _creatures.IsRisky(c) || c.Npc == npc);
        return some.Count == 0 ? null : some[_dice.Next(some.Count)];
    }

    /// <summary>Takes an order from the map. Who already has a stand-in gets the new one at once.</summary>
    /// <returns>What to tell the player.</returns>
    public string Replace(Swap swap)
    {
        if (!_ready) return "This works while a character is in a map.";
        if (_creatures.IsShared && _creatures.IsRisky(swap.With)) return $"{ShortName(swap.With)} can end teammates' games: choose somebody else.";
        if (swap.Key is OneEnemy one)
        {
            if (_characters.GetHandleByChrIns(swap.Who) != one.Handle || _characters.GetCurrentHp(swap.Who) <= 0) return $"{swap.Title} is not there any more.";
            if (_creatures.IsMounted(swap.Who)) return "A rider and his horse belong together and stay.";
        }

        if (!_party.Allows(Reach.Run, "Replace on the Map")) return "Nothing was changed.";
        _swaps[swap.Key] = swap;
        if (swap.Key is OneEnemy wanted) _leftAlone.Remove(wanted.Handle);
        else _leftAlone.Clear(); // the boss of this place may be one of them
        _swapAgain = default;
        var standing = PairsOf(swap.Key);
        foreach (var (old, _, now) in standing)
            if (!_replacements.Replace(now, OrderFor(swap, _characters.GetMaxHp(old)))) return _replacements.LastError;
        SwapsChanged?.Invoke();
        return standing.Count > 0 ? $"{ShortName(swap.With)} stands in for {swap.Title} now" : $"{ShortName(swap.With)} will stand in for {swap.Title}";
    }

    /// <summary>The order is void, and whoever has gone by it comes back.</summary>
    public string TakeBack(SwapKey key)
    {
        var standing = PairsOf(key);
        var was = _swaps.Remove(key, out var swap);
        foreach (var (old, handle, _) in standing)
        {
            _leftAlone.Add(handle);
            _swapped.Remove(handle);
            _replacements.Undo(old);
        }

        SwapsChanged?.Invoke();
        return standing.Count > 0 ? $"{swap?.Title ?? "The old one"} is back" : was ? $"{swap!.Title} stays" : "Nobody was replaced there";
    }

    /// <summary>No order holds any more; who stands in for somebody already stays.</summary>
    /// <returns>How many there were.</returns>
    public int DropSwaps()
    {
        var count = _swaps.Count;
        _swaps.Clear();
        if (count > 0) SwapsChanged?.Invoke();
        return count;
    }

    private void ForgetSwaps()
    {
        _swapped.Clear();
        _leftAlone.Clear();
        DropSwaps();
    }

    private List<(nint Old, long Handle, nint New)> PairsOf(SwapKey key) =>
        _replacements.Pairs.Where(p => _swapped.GetValueOrDefault(p.Handle) == key || key is OneEnemy one && one.Handle == p.Handle).ToList();

    private CreatureOrder OrderFor(Swap swap, int health) => new(swap.With, Side.Enemy, 1, AreBossesFair ? StrengthFor(health, swap.With.Hp) : Strength);

    /// <summary>The order that goes for this enemy: his own before that of his place.</summary>
    private Swap? SwapFor(EnemyWatch.Foe foe)
    {
        if (_swaps.Count == 0) return null;
        if (_swaps.TryGetValue(new OneEnemy(foe.Handle), out var own)) return own;
        if (_leftAlone.Contains(foe.Handle) || KindNow(foe) is not (var kind and not BossKind.None) || _swaps.Values.All(s => s.Kind != kind) || OnMap(foe.At) is not { } at) return null;
        return _swaps.Values.Where(s => s.Kind == kind && Vector2.Distance(s.At, at) < (kind == BossKind.Night ? NightReach : PlaceReach)).MinBy(s => Vector2.Distance(s.At, at));
    }

    /// <summary>One at a look, as in the Boss Replacer.</summary>
    private void WatchSwaps()
    {
        if (Foes == null || _swaps.Count == 0) return;
        foreach (var gone in _swaps.Values.Where(s => s.Key is OneEnemy one && _characters.GetHandleByChrIns(s.Who) == one.Handle && _characters.GetCurrentHp(s.Who) <= 0).ToList()) _swaps.Remove(gone.Key);
        if (_busy || DateTime.Now < _swapAgain) return;
        var (foe, swap) = Foes.All.Where(f => f is { IsAwake: true, IsOwn: false, Distance: < BossNear } && !_replacements.Has(f.Who) && !_ofOthers.Contains(f.Who)).Select(f => (Foe: f, Swap: SwapFor(f))).FirstOrDefault(x => x.Swap != null && !_creatures.IsMounted(x.Foe.Who));
        if (swap == null) return;
        if (_creatures.Room <= 0 || !_replacements.Replace(foe.Who, OrderFor(swap, foe.MostHp)))
        {
            _swapAgain = DateTime.Now.AddSeconds(SwapAgainSeconds);
            Note = $"{swap.With.Name}: {(_creatures.Room <= 0 ? "there is no room for more creatures" : _replacements.LastError)}";
            return;
        }

        _swapped[foe.Handle] = swap.Key;
        Say($"{ShortName(swap.With)} stands in for {Pack.Current.Data.EnemyNames.GetValueOrDefault(foe.Npc, swap.Title).Split(" (")[0]}");
        SwapsChanged?.Invoke();
    }
}
