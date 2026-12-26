using System;
using System.Diagnostics;
using NightreignTool.Interfaces;
using NightreignTool.Models;

namespace NightreignTool.Services;

/// <summary>
/// A move to a place whose ground may not be loaded yet. The player hangs in the air there until the game's own floor test finds
/// ground, twice at the same height, and is then put on it. Without this a far jump falls through the map.
/// </summary>
public sealed class Landing(IPlayerService player)
{
    private const double GiveUpAfter = 15, SameHeight = 0.5; // seconds, metres
    private const int TestEveryTicks = 6; // some 0.4 s

    private Position? _to, _from;
    private nint _who;
    private float _up, _down;
    private float? _found;
    private bool _gravityWasOff, _asked;
    private int _tick;
    private readonly Stopwatch _since = new();

    public bool IsUnderWay => _to != null;

    /// <param name="up">Metres above the place where the search for ground starts.</param>
    /// <param name="down">Metres below that start where it ends.</param>
    public bool Begin(Position to, float up, float down)
    {
        var who = player.GetPlayerIns();
        if (who == 0) return false;
        if (!IsUnderWay || _who != who) (_from, _gravityWasOff) = (player.GetPosition(), player.IsNoGravity());
        (_to, _who, _up, _down, _found, _asked, _tick) = (to, who, up, down, null, false, 0);
        _since.Restart();
        player.ToggleNoGravity(true);
        if (player.MoveToPositionNearby(to)) return true;
        End();
        return false;
    }

    /// <summary>Every tick while a character is in a map.</summary>
    public void Tick()
    {
        if (_to == null) return;
        if (player.GetPlayerIns() != _who)
        {
            _to = null; // another map: the character we held is gone
            return;
        }

        player.ToggleNoGravity(true); // the game sets it back when the character changes its state
        if (++_tick % TestEveryTicks != 0 || player.IsMovePending()) return;
        if (_asked)
        {
            var ground = player.GroundFound();
            if (ground is { } now && _found is { } before && Math.Abs(now - before) < SameHeight)
            {
                End();
                return;
            }

            _found = ground;
        }

        if (_since.Elapsed.TotalSeconds > GiveUpAfter)
        {
            var back = _from;
            End();
            if (back != null) player.MoveToPositionNearby(back);
            return;
        }

        _asked = player.MoveToPositionNearby(_to, true, _up, _down);
    }

    /// <summary>Lets go of the player, wherever he is.</summary>
    public void End()
    {
        if (_to == null) return;
        _to = null;
        if (player.GetPlayerIns() == _who) player.ToggleNoGravity(_gravityWasOff);
    }
}
