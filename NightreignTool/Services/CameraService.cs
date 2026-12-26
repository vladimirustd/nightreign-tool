using System;
using System.Collections.Generic;
using System.Linq;
using NightreignTool.Enums;

namespace NightreignTool.Services;

/// <summary>How far, how high and how wide the camera looks. The game reads these numbers from one table every frame, for this screen only;
/// so everything that wants to change them goes through here, and each change starts from the game's own numbers.</summary>
public sealed class CameraService(TableService tables)
{
    private const string Type = "LOCK_CAM_PARAM_ST", Distance = "camDistTarget", Height = "chrOrgOffset_Y", Angle = "camFovY", Chase = "chrTransChaseRateForNormal", LockRange = "chrLockRangeMaxRadius";
    public const double NormalDistance = 3.8, NormalAngle = 48, WidestAngle = 110, NarrowestAngle = 15;
    private const double Farthest = 30, Highest = 14, SteepestLook = -80, FarthestAsCreature = 95, Lowest = -2, MostRange = 3;

    /// <summary>
    /// While the player is a creature, the game takes the row of the place where he is, adds the first of these to it (locked on to somebody: the second) and takes row 0 away: its own way for the
    /// Executor's beast. So with a creature's numbers in these two rows it is seen as it has to be, and every place keeps what is special about it.
    /// </summary>
    public static IReadOnlyList<int> BeastRows { get; } = [1500, 1501];

    /// <summary>The user's own wishes; <see cref="Sees"/> comes on top while he is a creature.</summary>
    public sealed record Wish(double Distance = 1, double Height = 0, double Angle = 1, bool FromAbove = false)
    {
        public bool IsNormal => Math.Abs(Distance - 1) < 1e-3 && Math.Abs(Height) < 1e-3 && Math.Abs(Angle - 1) < 1e-3 && !FromAbove;
    }

    private Wish _wish = new();
    private CameraView? _body;
    private List<TableService.Change> _done = [];
    private List<TableService.Change>? _held; // the beast's rows, field by field; null: not there yet
    private double[] _put = [];

    /// <summary>What has gone wrong last ("": nothing).</summary>
    public string LastError { get; private set; } = "";

    public void Set(Wish wish)
    {
        if (wish == _wish) return;
        _wish = wish;
        Apply();
    }

    /// <summary>The camera for the creature that the player is, as often as it changes; null: for the hero himself.</summary>
    public void Sees(CameraView? body)
    {
        if (body == _body) return;
        _body = body;
        if (body == null || _held == null) Apply();
        else Put();
    }

    /// <summary>A map is loaded. The table outlasts that, with what was changed in it; every change starts from the game's own numbers again.</summary>
    public void Renew() => Apply();

    /// <summary>The game is gone, and its table with it.</summary>
    public void Forget() => (_done, _held) = ([], null);

    /// <summary>As the game has it.</summary>
    public void Undo()
    {
        tables.Undo(_done);
        Forget();
    }

    private void Apply()
    {
        Undo();
        LastError = "";
        if (_body is { } body)
        {
            Edit(LockRange, v => v <= 0 ? v : v * Math.Clamp(body.Distance * _wish.Distance / NormalDistance, 1, MostRange)); // a giant also locks on from farther away
            var held = BeastRows.Select(row => tables.Hold(Param.LockCamParam, Type, row, Distance, Height, Angle, Chase)).ToList();
            if (held.Contains(null)) LastError = "the game's tables are not loaded yet";
            else
            {
                _held = held.SelectMany(h => h!).ToList();
                _done.AddRange(_held);
                _put = [];
                Put();
            }
        }

        if (_wish.IsNormal) return;
        Func<int, bool>? others = _body == null ? null : row => !BeastRows.Contains(row);
        Edit(Distance, v => Math.Clamp(v * _wish.Distance, 0.05, Math.Max(v, Farthest)), others);
        Edit(Height, v => Math.Clamp(v + _wish.Height, Lowest, Highest), others);
        Edit(Angle, v => v <= 0 ? v : Math.Clamp(v * _wish.Angle, NarrowestAngle, WidestAngle), others);
        if (_wish.FromAbove) Edit("rotRangeMinX", v => Math.Min(v, SteepestLook));
    }

    private void Edit(string field, Func<double, double> value, Func<int, bool>? rows = null)
    {
        if (tables.Edit(Param.LockCamParam, Type, field, rows, value) is { } done) _done.AddRange(done);
        else LastError = "the game's tables are not loaded yet";
    }

    /// <summary>Several times a second: only what differs from the last time is written.</summary>
    private void Put()
    {
        if (_body is not { } body || _held is not { } held) return;
        var now = Numbers(body, _wish);
        for (var i = 0; i < held.Count; i++)
            if (_put.Length == 0 || Math.Abs(now[i % now.Length] - _put[i % now.Length]) > 1e-3) tables.Put(held[i], now[i % now.Length]);
        _put = now;
    }

    /// <summary>Distance, height, angle and chase: a creature's picture with the user's wish on top. The nearer he wants to be, the more the camera goes up to its head: from the middle of a dragon there is
    /// nothing to see.</summary>
    public static double[] Numbers(CameraView body, Wish wish)
    {
        var toHead = Math.Clamp(1 - 2 * wish.Distance, 0, 1);
        return
        [
            Math.Clamp(body.Distance * wish.Distance, 0.05, FarthestAsCreature),
            Math.Clamp(body.Height + (body.Head - body.Height) * toHead + wish.Height * Math.Max(1, body.Distance / NormalDistance), Lowest, Framing.Highest),
            Math.Clamp(body.Angle * wish.Angle, NarrowestAngle, WidestAngle),
            body.Chase
        ];
    }
}
