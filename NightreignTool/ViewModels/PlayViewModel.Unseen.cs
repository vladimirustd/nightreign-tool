using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NightreignTool.Features;

namespace NightreignTool.ViewModels;

/// <summary>There, and yet not there: a player whom the others' games do not show, for whom no enemy is stronger, and what he can do to his teammates.</summary>
public sealed partial class PlayViewModel
{
    /// <summary>After a loading screen the truth is told first: the others' games wait for everybody's arrival.</summary>
    private const double ArrivalSeconds = 5;

    private DateTime _tellsFrom;
    private IReadOnlyList<nint>? _mates; // null: to be asked for at once
    private bool _isUnseen;

    /// <summary>The others' games show him nowhere, nothing hurts him and no enemy notices him. It stays on when somebody joins: it changes nothing but what is told about him.</summary>
    public bool IsUnseen
    {
        get => _isUnseen;
        set
        {
            if (!SetProperty(ref _isUnseen, value)) return;
            _p.PlayerPage.IsUntouchable = value;
            _mates = null;
            if (!value) _p.Unseen?.Stop();
        }
    }

    /// <summary>With every tick: his place in the others' games goes along with a teammate.</summary>
    private void KeepUnseen()
    {
        if (!IsUnseen || _p.Unseen is not { } unseen || DateTime.Now < _tellsFrom) return;
        if (_mates == null || _tick % SecondTicks == 0) _mates = _p.Creatures.Teammates();
        if (unseen.Look(Me, _mates, DateTime.Now)) return;
        IsUnseen = false;
        Say($"You cannot be made invisible: {unseen.LastError}");
    }

    private void ArriveUnseen() => _tellsFrom = DateTime.Now.AddSeconds(ArrivalSeconds);

    private void LeaveUnseen()
    {
        _mates = null;
        _p.Unseen?.Stop();
        lock (_weaker) _weaker.Clear();
    }

    private const float BehindFar = 2;

    /// <summary>The one the player locks on to, else the nearest, stands right behind the nearest teammate and looks at his back.</summary>
    public void SendBehind()
    {
        if (!IsUp || !_p.Party.Allows(Reach.Run, "Behind a Teammate")) return;
        if (_p.Creatures.Teammates().FirstOrDefault() is not (var mate and not 0))
        {
            Say("No teammate is in the run");
            return;
        }

        _p.Foes.Refresh(Me);
        var target = _p.Target.GetTargetChrIns();
        var foe = target == 0 ? null : _p.Foes.All.FirstOrDefault(f => f.Who == target);
        foe ??= Near(Reach40, false).MinBy(f => f.Distance);
        if (foe == null)
        {
            Say("No enemy is near that this could be done to");
            return;
        }

        var away = (_p.Creatures.KindOf(foe)?.Radius ?? 0.5f) + BehindFar;
        _ = Work(() =>
        {
            var angle = _p.Battlefield.AngleOf(mate);
            var to = _p.Battlefield.Ground(_p.Characters.GetLocalCoords(mate) - CreaturesViewModel.Ahead(angle) * away);
            return _p.Battlefield.Move([foe], (_, _) => to, angle) == 0 ? "There is no room for it behind your teammate" : "It stands behind your teammate";
        });
    }

    private readonly Dictionary<nint, long> _weaker = []; // who has been made for one player fewer, with his handle; also the lock around it
    private Task _scaling = Task.CompletedTask;
    private bool _isCountedOut;

    /// <summary>The enemies near any player are as strong as if this one were not in the run.</summary>
    public bool IsCountedOut
    {
        get => _isCountedOut;
        set
        {
            if (!Allowed(value, "Count Me Out") || !SetProperty(ref _isCountedOut, value)) return;
            if (value)
            {
                if (_p.Party.Others >= Services.BattlefieldService.MostPlayers) Say($"Count Me Out only works for up to {Services.BattlefieldService.MostPlayers} players: with more of them your co-op mod sets the strength of the enemies");
                return;
            }

            List<nint> back;
            lock (_weaker)
            {
                back = [.. _weaker.Where(w => _p.Characters.GetHandleByChrIns(w.Key) == w.Value).Select(w => w.Key)];
                _weaker.Clear();
            }

            if (_ready && back.Count > 0 && _p.Party.Others > 0) _scaling = _scaling.ContinueWith(_ => _p.Battlefield.MakeFor(back, _p.Party.Others, _p.Party.Others + 1));
        }
    }

    /// <summary>Once a second: those who have come near since then.</summary>
    private void CountOut()
    {
        if (!IsCountedOut || !IsUp || _p.Party.Others == 0 || !_scaling.IsCompleted) return;
        var near = _p.Creatures.EnemiesNearAnybody();
        var others = _p.Party.Others;
        _scaling = Task.Run(() =>
        {
            var made = _p.Battlefield.MakeFor(near, others + 1, others);
            lock (_weaker)
                foreach (var who in made) _weaker[who] = _p.Characters.GetHandleByChrIns(who);
        });
    }
}
