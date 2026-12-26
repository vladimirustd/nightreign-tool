using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace NightreignTool.Services;

/// <summary>
/// With others in the run each enemy is moved by one player's game, mostly the host's; what this tool changes on it would be taken back
/// at once. While a function that changes enemies is on, this game leads them (<see cref="LeadHold"/>), and lets go whoever is not wanted any more.
/// </summary>
/// <param name="wanted">Whom a function wants to change now.</param>
public sealed class LeadKeeper(CreatureService creatures, Func<IReadOnlyCollection<nint>> wanted)
{
    private const double AgainSeconds = 5;
    private const int LookEveryTicks = 8;
    private HashSet<nint> _led = [];
    private DateTime _again;
    private int _tick;
    private Task _work = Task.CompletedTask;

    /// <summary>Every tick while a character is in a map. The player who decides has his word every three seconds: until his first one after the bids of this game, only its own mark holds an enemy, so each look renews it.</summary>
    public void Look()
    {
        if (++_tick % LookEveryTicks != 0 || !_work.IsCompleted) return;
        var now = creatures.IsShared ? wanted().Concat(creatures.LedLately()).ToHashSet() : [];
        if (now.Count == 0 && !creatures.IsHolding) return;
        var isTime = DateTime.Now >= _again;
        var again = isTime ? now : now.Where(c => !_led.Contains(c)).ToHashSet();
        _led = now;
        if (isTime) _again = DateTime.Now.AddSeconds(AgainSeconds);
        _work = Task.Run(() => creatures.KeepLead(now, again));
    }
}
