using System;
using System.Collections.Generic;
using System.Linq;

namespace NightreignTool.Services;

/// <summary>Counts what the enemies near the player lose, whoever hurts them, and who has fallen. A fight ends when nobody has been hurt for a while.</summary>
public sealed class FightMeter
{
    private const double Quiet = 8, Shortest = 1;
    private const float FallReach = 60;
    private readonly Func<DateTime> _now;
    private DateTime _start, _last;

    public FightMeter(EnemyWatch foes, Func<DateTime>? now = null)
    {
        _now = now ?? (() => DateTime.Now);
        foes.Hurt += (foe, by) => Hurt(by);
        foes.Fell += Fell;
    }

    /// <summary>In the last or the current fight.</summary>
    public long Damage { get; private set; }

    /// <summary>The most that was lost at one look, a quarter of a second.</summary>
    public int Best { get; private set; }

    /// <summary>Since the start of the expedition.</summary>
    public int Falls { get; private set; }
    public int Bosses { get; private set; }
    public int OwnFalls { get; private set; }

    public bool IsFighting => Damage > 0 && (_now() - _last).TotalSeconds < Quiet;
    public TimeSpan Length => Damage == 0 ? TimeSpan.Zero : _last - _start;
    public double PerSecond => Damage / Math.Max(Shortest, Length.TotalSeconds);

    private void Hurt(int by)
    {
        var now = _now();
        if (!IsFighting) (Damage, Best, _start) = (0, 0, now);
        Damage += by;
        Best = Math.Max(Best, by);
        _last = now;
    }

    private void Fell(EnemyWatch.Foe foe)
    {
        if (foe.Distance > FallReach) return;
        Falls++;
        if (foe.IsBoss) Bosses++;
    }

    public void PlayerFell() => OwnFalls++;

    /// <summary>A new expedition.</summary>
    public void Restart() => (Damage, Best, Falls, Bosses, OwnFalls) = (0, 0, 0, 0, 0);
}
