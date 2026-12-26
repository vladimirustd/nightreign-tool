using System;
using System.Collections.Generic;
using System.Numerics;
using NightreignTool.Interfaces;
using static NightreignTool.Memory.Offsets;

namespace NightreignTool.Services;

/// <summary>Finds places where a creature can stand, and those who fall through the map. Asks the game's own collision of the loaded
/// scene, so far places have no ground here even when another player stands on it.</summary>
public sealed class SolidGround(IMemoryService memory, IChrInsService characters)
{
    private const int FloorWorld = 0x98, FloorFilter = 0x04000016; // game 1.3.3

    /// <summary>Something solid on a way: where, and which way its surface looks.</summary>
    public readonly record struct Hit(Vector3 At, Vector3 Normal)
    {
        /// <summary>A slope one can walk up, not a wall.</summary>
        public bool IsFloor => Normal.Y > 0.5f;
    }

    /// <summary>The first solid thing from here along this way; null when there is none.</summary>
    public Hit? Look(Vector3 from, Vector3 way)
    {
        var world = memory.Read<nint>(memory.Read<nint>(CSHavokMan.Base) + FloorWorld);
        if (world == 0) return null;
        var game = memory.Game;
        var ray = game.Scratch<float>(from.X, from.Y, from.Z, 1, way.X, way.Y, way.Z, 0);
        var hit = game.Room(0x60);
        if (!game.Call(Functions.TestFloor, out var found, world, FloorFilter, ray, ray + 0x10, hit, hit + 0x10, hit + 0x20) || (found & 0xFF) == 0) return null;
        return new Hit(memory.Read<Vector3>(hit), memory.Read<Vector3>(hit + 0x10));
    }

    /// <summary>The ground at this place, looked for from above it downwards.</summary>
    public Vector3? Under(Vector3 at, float up = 4, float down = 14) => Look(at + Vector3.UnitY * up, -Vector3.UnitY * (up + down))?.At;

    /// <summary>As <see cref="Walk(Vector3,Vector3,float,Func{Vector3,Vector3,Hit?})"/> in the loaded scene.</summary>
    public Vector3? Walk(Vector3 start, Vector3 way, float radius) => Walk(start, way, radius, Look);

    private const float StepLength = 2, StepUp = 2.2f, StepDown = 6, Chest = 1.1f, WidestLook = 3, LeastStep = 0.3f;

    /// <summary>Goes over the ground from a place where somebody stands, as far as it can: before a wall and before an edge it stops. So
    /// nothing ends up in a rock, on the floor above, or in the air.</summary>
    /// <param name="radius">Half the width of who shall stand there.</param>
    /// <returns>The ground at the end; null when there is no ground at the start.</returns>
    public static Vector3? Walk(Vector3 start, Vector3 way, float radius, Func<Vector3, Vector3, Hit?> look)
    {
        Vector3? Floor(Vector3 at, float up, float down) => look(at + Vector3.UnitY * up, -Vector3.UnitY * (up + down))?.At;
        if (Floor(start, Chest, StepDown) is not { } here) return null;
        var length = MathF.Sqrt(way.X * way.X + way.Z * way.Z);
        if (length < LeastStep) return here;
        var ahead = new Vector3(way.X, 0, way.Z) / length;
        var width = MathF.Min(radius, WidestLook);
        for (var gone = 0f; length - gone > 0.01f;)
        {
            var step = MathF.Min(StepLength, length - gone);
            if (look(here + Vector3.UnitY * Chest, ahead * (step + width)) is { IsFloor: false } wall)
            {
                var room = Vector3.Dot(wall.At - here, ahead) - width;
                if (room > LeastStep && Floor(here + ahead * room, StepUp, StepDown) is { } last) here = last;
                break;
            }

            if (Floor(here + ahead * step, StepUp, StepDown) is not { } next) break;
            here = next;
            gone += step;
        }

        return here;
    }

    #region Falling

    private sealed class Track(long name, float y)
    {
        public long Name { get; } = name;
        public float Y { get; set; } = y;
        public float From { get; set; } = y; // the height where the fall began
        public int Falling { get; set; }
    }

    private const float FallsAfter = 2, Deep = 6, Bottomless = 100; // metres between two looks; metres
    private readonly Dictionary<nint, Track> _tracks = []; // also the lock around it: who goes is taken out by another thread

    /// <summary>Those who are falling out of the map: through a ground that lies between them and where they fell from, or into nothing.
    /// Call it about twice a second with everybody the tool looks after.</summary>
    public List<nint> Lost(IEnumerable<nint> all)
    {
        var falling = new List<(nint Who, Vector3 At, float From)>();
        lock (_tracks)
        {
            var seen = new HashSet<nint>();
            foreach (var who in all)
            {
                seen.Add(who);
                var at = characters.GetLocalCoords(who);
                var name = characters.GetHandleByChrIns(who);
                if (!_tracks.TryGetValue(who, out var t) || t.Name != name) _tracks[who] = t = new Track(name, at.Y);
                if (t.Y - at.Y > FallsAfter) t.Falling++;
                else (t.Falling, t.From) = (0, at.Y);
                t.Y = at.Y;
                if (t.Falling >= 2 && t.From - at.Y > Deep) falling.Add((who, at, t.From));
            }

            foreach (var gone in new List<nint>(_tracks.Keys))
                if (!seen.Contains(gone)) _tracks.Remove(gone);
        }

        // asks the game, a frame for each question: nobody shall wait for that at the lock
        falling.RemoveAll(f => !IsLost(f.At, f.From, Look));
        return falling.ConvertAll(f => f.Who);
    }

    /// <summary>Under the map lies an empty floor, so ground below alone says nothing: a ground above, where he came from, does.</summary>
    public static bool IsLost(Vector3 at, float from, Func<Vector3, Vector3, Hit?> look) =>
        look(new Vector3(at.X, from + 1, at.Z), -Vector3.UnitY * (from - at.Y)) != null || look(at + Vector3.UnitY, -Vector3.UnitY * Bottomless) == null;

    /// <summary>He stands somewhere else now.</summary>
    public void Forget(nint who)
    {
        lock (_tracks) _tracks.Remove(who);
    }

    #endregion
}
