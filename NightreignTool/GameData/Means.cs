using System;
using System.Collections.Generic;
using System.Linq;

namespace NightreignTool.GameData;

/// <summary>
/// The rows of the game's tables by which the tool's functions work, as this mod has them; 0: it has none that does it. A mod may lack a row of the plain game, or keep another thing under its number, so each
/// is known by what it does (<see cref="PackBuilder"/> looks for it).
/// </summary>
public sealed class Means
{
    /// <summary>SpEffectParam for each strength from 1 on: more health and harder blows, and nothing else.</summary>
    public int[] Strengths { get; set; } = [];

    /// <summary>How many times the health each of them makes.</summary>
    public double[] StrengthHealth { get; set; } = [];

    // whose side somebody is on, in every player's game and without a picture
    public int AsEnemy { get; set; }
    public int AgainstEverybody { get; set; }

    /// <summary>For enemies that were there already: the second takes the first off again, for it stands in the same slot.</summary>
    public int Frenzy { get; set; }
    public int NoFrenzy { get; set; }

    /// <summary>The Bewitching Branch: a friend of all players for three minutes.</summary>
    public int Charm { get; set; }

    /// <summary>Takes a raised creature's look of a spirit off in every player's game. The plain game has nothing of the kind.</summary>
    public int NoSpiritLook { get; set; }

    // for the player's own body, asked for by the creatures' common script
    public int NoTurning { get; set; }
    public int NoStance { get; set; }
    public int FreeStance { get; set; }

    /// <summary>In the order of <see cref="Services.Ailment"/>: what fills an enemy's bar, and how often it is given.</summary>
    public int[] Ailments { get; set; } = [];
    public int[] AilmentTimes { get; set; } = [];

    /// <summary>What the ring does to whoever stands outside it.</summary>
    public int[] RingDamage { get; set; } = [];
}

public sealed partial class PackBuilder
{
    private const string Fx = "SpEffectParam";

    private Means FindMeans()
    {
        var fx = Table(Fx);
        var means = new Means
        {
            AsEnemy = One(19388, i => Side(i, 6) && IsForever(i)), AgainstEverybody = One(3136, i => Side(i, 29) && IsForever(i)),
            Charm = One(503350, i => fx.Int(i, "stateInfo") == 132 && fx.Get(i, "effectEndurance") >= 60),
            NoSpiritLook = NoLook(), NoTurning = There(5841), NoStance = There(5815), FreeStance = There(5821),
            RingDamage = [.. new[] { 99810, 99811, 99812, 99813, 99814, 99815, 99871, 99872, 99876, 99877 }.Where(i => fx.Has(i) && (fx.Get(i, "changeHpRate") > 0 || fx.Get(i, "changeHpPoint") > 0))]
        };
        // the pair shares a slot of its own
        means.Frenzy = One(14305, i => Side(i, 29) && fx.Int(i, "spCategory") > 0 && Calm(i) != 0, false);
        means.NoFrenzy = means.Frenzy == 0 ? 0 : Calm(means.Frenzy);
        (means.Strengths, means.StrengthHealth) = Ladder();
        // the known rows were tried in the game; of others only those that everybody may give and get
        (int Effect, int Times)[] ailments = [Fills("poizonAttackPower", 2, 20500330, 1), Fills("diseaseAttackPower", 5, 500670, 2), Fills("bloodAttackPower", 6, 10660, 1), Fills("freezeAttackPower", 260, 500360, 1), Fills("sleepAttackPower", 436, 25019, 3)];
        (means.Ailments, means.AilmentTimes) = ([.. ailments.Select(a => a.Effect)], [.. ailments.Select(a => a.Times)]);
        return means;

        int There(int id) => fx.Has(id) ? id : 0;
        bool Side(int id, int team) => fx.Int(id, "changeTeamType") == team;
        bool IsForever(int id) => fx.Get(id, "effectEndurance") < 0;

        // the known row when it still does what it is wanted for, else the first other one that does it and hurts nobody
        int One(int known, Func<int, bool> does, bool harmless = true) =>
            fx.Has(known) && does(known) ? known : fx.Ids.FirstOrDefault(i => does(i) && (!harmless || fx.Get(i, "changeHpRate") == 0 && fx.Get(i, "changeHpPoint") == 0 && fx.Get(i, "maxHpRate") == 1 && fx.Int(i, "vfxId") <= 0));

        int Calm(int of)
        {
            int slot = fx.Int(of, "spCategory"), rank = fx.Int(of, "categoryPriority");
            bool Ends(int i) => fx.Int(i, "spCategory") == slot && fx.Int(i, "categoryPriority") == rank && fx.Get(i, "effectEndurance") is >= 0 and <= 0.5 && !(fx.Int(i, "changeTeamType") > 0) && fx.Get(i, "changeHpRate") == 0 && fx.Get(i, "changeHpPoint") == 0;
            return fx.Has(10701) && Ends(10701) ? 10701 : fx.Ids.FirstOrDefault(Ends);
        }

        int NoLook()
        {
            var looks = Table("SpEffectVfxParam");
            bool Is(int i) => fx.Int(i, "vfxId") is var v and > 0 && looks.Has(v) && looks.Int(v, "phantomParamOverwriteType") == 2 && looks.Int(v, "phantomParamOverwriteId") == -1;
            return fx.Has(20011867) && Is(20011867) ? 20011867 : fx.Ids.FirstOrDefault(i => Is(i) && IsForever(i) && fx.Int(i, "stateInfo") == 0 && fx.Get(i, "maxHpRate") == 1);
        }

        // enough at once to fill most bars; an effect that kills by its sheer amount is none of these
        (int, int) Fills(string field, int state, int known, int times)
        {
            const int enough = 500, most = 1500;
            bool Does(int i) => fx.Int(i, field) is >= 150 and <= most && fx.Int(i, "stateInfo") == state;
            if (fx.Has(known) && Does(known)) return (known, times);
            bool ByAll(int i) => fx.Int(i, "effectTargetOpposeTarget") == 1 && fx.Int(i, "effectTargetEnemy") == 1 && fx.Int(i, "effectTargetSelfTarget") == 1 && fx.Get(i, "changeHpPoint") >= 0; // the tool's call knows no giver but the enemy himself
            var id = fx.Ids.Where(i => Does(i) && ByAll(i)).OrderByDescending(i => Math.Min(enough, fx.Int(i, field))).FirstOrDefault();
            return id == 0 ? (0, 0) : (id, Math.Clamp((int)Math.Ceiling((double)enough / fx.Int(id, field)), 1, 4));
        }
    }

    /// <summary>Twenty steps of the same kind, each as strong as the one before or stronger. Mods with Elden Ring's areas have those of its areas; the plain game has a row of its own.</summary>
    private (int[], double[]) Ladder()
    {
        var fx = Table(Fx);
        foreach (var steps in new[] { Enumerable.Range(0, 20).Select(i => 7000 + 10 * i), Enumerable.Range(19351, 20) })
        {
            var ids = steps.ToArray();
            if (!ids.All(i => fx.Has(i) && IsPure(i))) continue;
            double[] health = [.. ids.Select(i => fx.Get(i, "maxHpRate"))], blows = [.. ids.Select(i => fx.Get(i, "physicsAttackPowerRate"))];
            if (Rises(health) && Rises(blows) && health[^1] >= 2) return (ids, [.. health.Select(h => Math.Round(h, 3))]);
        }

        return ([], []);

        bool IsPure(int i) => fx.Get(i, "effectEndurance") < 0 && fx.Get(i, "changeHpRate") == 0 && fx.Get(i, "changeHpPoint") == 0 && fx.Int(i, "stateInfo") == 0 && fx.Int(i, "vfxId") <= 0 && fx.Int(i, "changeTeamType") is <= 0 or 255
                              && fx.Int(i, "effectTargetEnemy") == 1;
        static bool Rises(double[] all) => all[0] >= 1 && all.Zip(all.Skip(1)).All(p => p.Second >= p.First - 0.001);
    }
}
