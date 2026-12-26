using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using NightreignTool.Enums;
using NightreignTool.Interfaces;
using static NightreignTool.Memory.Offsets;

namespace NightreignTool.Services;

/// <summary>What can be given to an enemy at once.</summary>
public enum Ailment { Poison, Rot, Bleeding, Frost, Sleep }

/// <summary>Changes the enemies around the player: their place, whether they move, what they suffer from. This game takes the lead of each
/// one first, so the others see the same. Several calls into the game each: never on the window's thread.</summary>
public sealed class BattlefieldService(IMemoryService memory, IChrInsService characters, CreatureService creatures, TableService tables)
{
    // Effects that fill a bar of the enemy's own: one that is immune stays so. The game tells them to the others by itself.
    private static readonly GameData.OfPack<Dictionary<Ailment, (int Effect, int Times)>> Known = new(d =>
        Enum.GetValues<Ailment>().Where(a => (int)a < d.Means.Ailments.Length && d.Means.Ailments[(int)a] > 0).ToDictionary(a => a, a => (d.Means.Ailments[(int)a], d.Means.AilmentTimes[(int)a])));

    /// <summary>What this mod has an effect for.</summary>
    public static IReadOnlyDictionary<Ailment, (int Effect, int Times)> Effects => Known.Value;

    /// <summary>In the table nobody may give this one to himself, and the tool's call knows no other giver.</summary>
    private static int NotForOneself => Effects.TryGetValue(Ailment.Sleep, out var sleep) ? sleep.Effect : -1;

    /// <summary>The tables are loaded: what they forbid without need is allowed in this game's memory.</summary>
    public void Prepare()
    {
        if (NotForOneself > 0) tables.SetFlag(Param.SpEffectParam, "SP_EFFECT_PARAM_ST", "effectTargetSelfTarget", NotForOneself);
    }

    /// <summary>All of them in one frame: one after the other each took a frame of his own.</summary>
    private void Lead(IEnumerable<EnemyWatch.Foe> foes) => creatures.Lead([.. foes.Select(f => f.Who)]);

    /// <summary>It is still the same one and lives.</summary>
    public bool IsThere(EnemyWatch.Foe foe) => characters.GetHandleByChrIns(foe.Who) == foe.Handle && characters.GetCurrentHp(foe.Who) > 0;

    /// <summary>Puts each to its new place, looking the way it looked unless an angle is given; null: it stays. How many have moved.</summary>
    public int Move(IEnumerable<EnemyWatch.Foe> foes, Func<EnemyWatch.Foe, int, Vector3?> where, float? angle = null)
    {
        var moved = 0;
        var ways = foes.Select((f, i) => (Foe: f, To: IsThere(f) && !creatures.IsMounted(f.Who) ? where(f, i) : null)).Where(w => w.To != null).ToList();
        Lead(ways.Select(w => w.Foe));
        foreach (var (foe, to) in ways.Where(w => IsThere(w.Foe)))
        {
            creatures.Place(foe.Who, to!.Value, angle);
            moved++;
        }

        return moved;
    }

    /// <summary>Which way somebody looks.</summary>
    public float AngleOf(nint who) => creatures.AngleOf(who);

    /// <summary>The ground under a point near it; null: there is none, and nobody shall be put there.</summary>
    public Vector3? Ground(Vector3 at) => creatures.Ground.Under(at, 6, 20);

    /// <summary>As far along a way over the ground as somebody of this width can go: walls and edges stop him.</summary>
    public Vector3? Walk(Vector3 from, Vector3 way, float radius) => creatures.Ground.Walk(from, way, radius);

    /// <summary>What somebody was like before he was made to stand still.</summary>
    public sealed record Was(EnemyWatch.Foe Foe, bool HadNoAi, bool HadNoMove, bool HadNoGravity, float Speed);

    /// <summary>Everything about them stands still, also the move they are in the middle of.</summary>
    public List<Was> Freeze(IEnumerable<EnemyWatch.Foe> foes, bool floats = false)
    {
        var kept = new List<Was>();
        var all = foes.Where(IsThere).ToList();
        Lead(all);
        foreach (var foe in all.Where(IsThere))
        {
            kept.Add(new Was(foe, characters.IsAiDisabled(foe.Who), characters.IsNoMoveEnabled(foe.Who), characters.IsNoGravity(foe.Who), characters.GetSpeed(foe.Who)));
            characters.ToggleTargetAi(foe.Who, true);
            characters.ToggleNoMove(foe.Who, true);
            if (floats) characters.ToggleNoGravity(foe.Who, true);
            else characters.SetSpeed(foe.Who, 0);
        }

        return kept;
    }

    public void Thaw(IEnumerable<Was> all)
    {
        foreach (var was in all.Where(w => characters.GetHandleByChrIns(w.Foe.Who) == w.Foe.Handle))
        {
            characters.ToggleTargetAi(was.Foe.Who, was.HadNoAi);
            characters.ToggleNoMove(was.Foe.Who, was.HadNoMove);
            characters.ToggleNoGravity(was.Foe.Who, was.HadNoGravity);
            characters.SetSpeed(was.Foe.Who, was.Speed > 0 ? was.Speed : 1);
        }
    }

    /// <summary>Takes health from each; who has none left falls as if it had been beaten. How many have been hit.</summary>
    public int Hurt(IEnumerable<EnemyWatch.Foe> foes, Func<EnemyWatch.Foe, int> by)
    {
        var hit = 0;
        var blows = foes.Where(IsThere).Select(f => (Foe: f, Less: by(f))).Where(b => b.Less > 0).ToList();
        Lead(blows.Select(b => b.Foe));
        foreach (var (foe, less) in blows.Where(b => IsThere(b.Foe)))
        {
            characters.SetHp(foe.Who, Math.Max(0, characters.GetCurrentHp(foe.Who) - less));
            hit++;
        }

        return hit;
    }

    /// <summary>Its new health; whoever has fallen stays down.</summary>
    public void SetHealth(EnemyWatch.Foe foe, int health)
    {
        if (!IsThere(foe)) return;
        creatures.Lead(foe.Who);
        characters.SetHp(foe.Who, Math.Clamp(health, 1, characters.GetMaxHp(foe.Who)));
    }

    /// <summary>How fast it moves (1: normal).</summary>
    public void SetSpeed(EnemyWatch.Foe foe, float speed)
    {
        if (!IsThere(foe)) return;
        creatures.Lead(foe.Who);
        characters.SetSpeed(foe.Who, speed);
    }

    // how the game makes an enemy stronger for more players: his row in NpcParam names one of this table, and that one an effect for two and one for three. All these effects are of one kind, so the next takes the place of
    // the last, and a game takes them from every member of the run.
    private const int Row = 0x5B8, ScaleRow = 0x1D8, ChangesNothing = 7800;

    /// <summary>For so many the game itself makes its enemies stronger; what a mod does for more of them is its own affair.</summary>
    public const int MostPlayers = 3;
    // The game counts the most health anew some frames later, for some it takes longer. When it grows, the game raises the health with it; when it gets less, only what lies above it is gone.
    private const int LookEvery = 50, Looks = 60; // milliseconds

    /// <summary>For one, two and three players: the effect, and how many times the most health it makes.</summary>
    private sealed record Scale(int[] Effects, double[] Health);
    private readonly Dictionary<int, Scale?> _scales = [];

    /// <summary>null: this enemy is as strong for everybody.</summary>
    private Scale? ScaleOf(nint who)
    {
        if (memory.Read<nint>(who + Row) is not (var holder and not 0) || memory.Read<nint>(holder) is not (var row and not 0)) return null;
        var id = memory.Read<int>(row + ScaleRow);
        lock (_scales)
        {
            if (_scales.TryGetValue(id, out var known)) return known;
            var both = tables.Read(Param.MultiPlayCorrectionParam, "MULTI_PLAY_CORRECTION_PARAM_ST", id, "client1SpEffectId", "client2SpEffectId");
            if (both == null) return null; // the table is not there yet
            if (both is not [> 0 and var two, > 0 and var three]) return _scales[id] = null;
            int[] effects = [ChangesNothing, (int)two, (int)three];
            return _scales[id] = new Scale(effects, [.. effects.Select(e => tables.Read(Param.SpEffectParam, "SP_EFFECT_PARAM_ST", e, "maxHpRate") is [var rate] ? rate : 1)]);
        }
    }

    /// <summary>Those whom the game has made for so many players are made for another number of them; each keeps the share of health that it has. Who has changed.</summary>
    public List<nint> MakeFor(IEnumerable<nint> whom, int from, int to)
    {
        var made = new List<nint>();
        if (from is < 1 or > MostPlayers || to is < 1 or > MostPlayers || from == to) return made;
        var all = whom.Select(w => (Who: w, Scale: ScaleOf(w))).Where(w => w.Scale is { Effects: var e } && e[from - 1] != e[to - 1] && SpEffectService.EntryOf(memory, w.Who, (uint)e[from - 1]) != 0).ToList();
        if (all.Count == 0) return made;
        creatures.Lead([.. all.Select(w => w.Who)]);
        var before = new Dictionary<nint, (int Hp, int Most)>(); // those whose most health is about to get less
        foreach (var (who, scale) in all.Where(w => characters.GetCurrentHp(w.Who) > 0))
        {
            var was = (characters.GetCurrentHp(who), characters.GetMaxHp(who));
            if (!memory.Game.Call(Functions.SetSpEffect, who, scale!.Effects[to - 1], 0)) continue;
            made.Add(who);
            if (was.Item2 > 0 && scale.Health[from - 1] > scale.Health[to - 1]) before[who] = was;
        }

        for (var look = 0; look < Looks && before.Count > 0; look++)
        {
            Thread.Sleep(LookEvery);
            foreach (var (who, (hp, most)) in before.ToList())
            {
                var (left, now) = (characters.GetCurrentHp(who), characters.GetMaxHp(who));
                if (now == most) continue;
                before.Remove(who);
                if (left > 0 && now > 0 && now < most) characters.SetHp(who, (int)Math.Clamp((long)hp * now / most, 1, left)); // a hit in between counts
            }
        }

        return made;
    }

    public int Give(IEnumerable<EnemyWatch.Foe> foes, Ailment what)
    {
        if (!Effects.TryGetValue(what, out var known)) return 0;
        var (effect, times) = known;
        var hit = 0;
        var all = foes.Where(IsThere).ToList();
        Lead(all);
        foreach (var foe in all.Where(IsThere))
        {
            for (var i = 0; i < times; i++) memory.Game.Call(Functions.SetSpEffect, foe.Who, effect, 0);
            hit++;
        }

        return hit;
    }
}
