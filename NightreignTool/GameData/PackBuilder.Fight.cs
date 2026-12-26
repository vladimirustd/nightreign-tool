using System;
using System.Collections.Generic;
using System.Linq;

namespace NightreignTool.GameData;

/// <summary>What the tables say about how creatures fight, as far as it is needed to understand their own files (<see cref="Creatures.CreatureBook"/>).</summary>
public sealed class FightData
{
    /// <summary>SpEffectParam id -> the set of moves it brings: a second phase, another weapon.</summary>
    public Dictionary<int, int> Shifts { get; set; } = new();

    /// <summary>Effects that take all of one's own health.</summary>
    public HashSet<int> Ends { get; set; } = [];

    /// <summary>Effects that do something; all others are only marks for the creature's mind.</summary>
    public HashSet<int> Doing { get; set; } = [];

    /// <summary>A creature's variation -> the judge of a blow -> its raw damage, all five kinds together.</summary>
    public Dictionary<int, Dictionary<int, int>> Damage { get; set; } = new();
}

public sealed partial class PackBuilder
{
    private static readonly string[] Idle =
        ["effectEndurance", "motionInterval", "spCategory", "categoryPriority", "saveCategory", "stateInfo", "effectTarget", "pad", "dummy", "reserve", "disableParam", "iconId", "playerHandValue"];

    private void Fights(ModData data)
    {
        var fx = Table(Fx);
        var npc = Table("NpcParam");
        var think = Table("NpcThinkParam");
        var fight = data.Fight;
        const int set = 1_000_000;
        foreach (var id in fx.Ids)
        {
            if (fx.Int(id, "animIdOffset") is > 0 and < 10 * set and var shift && shift % set == 0) fight.Shifts[id] = shift / set;
            if (fx.Get(id, "changeHpRate") >= 100) fight.Ends.Add(id);
        }

        // what most rows have in a field is its way of doing nothing
        var fields = ParamDefs.Of(fx.Table.Type).Where(f => !Idle.Any(i => f.Name.StartsWith(i, StringComparison.Ordinal)) && f.Offset + f.Size <= fx.Table.RowSize).ToArray();
        var first = fx.Ids.Take(4000).ToList();
        var usual = fields.Select(f => first.GroupBy(i => Value(f, i)).MaxBy(g => g.Count())!.Key).ToArray();
        foreach (var id in fx.Ids)
            for (var f = 0; f < fields.Length; f++)
                if (Value(fields[f], id) != usual[f])
                {
                    fight.Doing.Add(id);
                    break;
                }

        var own = npc.Table.RowSize > 0 ? ParamDefs.Of(npc.Table.Type).Where(f => f.Name.StartsWith("spEffectI", StringComparison.Ordinal)).Select(f => f.Name).ToArray() : [];
        foreach (var c in data.Creatures)
        {
            c.Variation = npc.Int(c.Npc, "behaviorVariationId");
            c.Sets = own.Select(f => npc.Int(c.Npc, f)).Where(fight.Shifts.ContainsKey).Select(e => fight.Shifts[e]).Distinct().Order().DefaultIfEmpty(0).ToArray();
            c.Goal = think.Has(c.Think) ? think.Int(c.Think, "battleGoalID") : 0;
        }

        Damages(data);

        long Value(ParamField f, int id)
        {
            var row = fx.Table.Row(id);
            if (f.Bits > 0 || f.Count == 1) return BitConverter.DoubleToInt64Bits(f.Get(row));
            long hash = 17;
            foreach (var b in row.Slice(f.Offset, f.Size)) hash = hash * 31 + b;
            return hash;
        }
    }

    private const int DeepestShot = 5; // a shot may turn into another one when it strikes

    private void Damages(ModData data)
    {
        var behaviour = Table("BehaviorParam");
        var attacks = Table("AtkParam_Npc");
        var shots = Table("Bullet");
        string[] kinds = ["atkPhys", "atkMag", "atkFire", "atkThun", "atkDark"];
        var wanted = data.Creatures.Select(c => c.Variation).ToHashSet();
        foreach (var id in behaviour.Ids)
        {
            var variation = behaviour.Int(id, "variationId");
            if (!wanted.Contains(variation)) continue;
            int judge = behaviour.Int(id, "behaviorJudgeId"), kind = behaviour.Int(id, "refType"), to = behaviour.Int(id, "refId");
            var hits = (kind switch { 0 => [to], 1 => Of(to, 0), _ => Enumerable.Empty<int>() }).Where(attacks.Has).ToList();
            if (hits.Count == 0) continue;
            if (!data.Fight.Damage.TryGetValue(variation, out var judges)) data.Fight.Damage[variation] = judges = [];
            judges[judge] = Math.Max(judges.GetValueOrDefault(judge), hits.Max(a => kinds.Sum(k => attacks.Int(a, k))));
        }

        IEnumerable<int> Of(int shot, int deep)
        {
            if (deep > DeepestShot || !shots.Has(shot)) yield break;
            if (shots.Int(shot, "atkId_Bullet") is > 0 and var attack) yield return attack;
            if (shots.Int(shot, "HitBulletID") is > 0 and var next)
                foreach (var more in Of(next, deep + 1)) yield return more;
        }
    }
}
