using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Numerics;
using NightreignTool.GameData;
using NightreignTool.Interfaces;
using NightreignTool.Models;
using static NightreignTool.Memory.Offsets;

namespace NightreignTool.Services;

/// <summary>One closing of the ring: from when to when, and where it ends.</summary>
public sealed record RingStage(uint Block, Vector3 Center, float Radius, TimeSpan Start, TimeSpan End);

/// <summary>The expedition itself: its map pattern, its clock and ring, and moving across the map.</summary>
public sealed class RunService(IMemoryService memory, IPlayerService player)
{
    // the game's ring manager (game 1.3.3); found through its own event condition "play area current time"
    private const int Manager = 0x3C13158, Clock = 0x110, Factor = 0x118, BaseFactor = 0x11C, Active = 0x159, Stages = 0x190, StageSize = 0x20,
        Center = 0x250, Radius = 0x260;

    // the run's map pattern in the game manager (+0xB50 is the pattern's set, not its shifting earth)
    private const int Pattern = 0xB4C;

    private nint Ring => memory.Read<nint>(memory.BaseAddress + Manager);
    private nint Man => memory.Read<nint>(GameMan.Base);

    /// <summary>A ring is on the map: the expedition's days, not the Roundtable and not the Nightlord's arena.</summary>
    public bool IsRunning => memory.Read<byte>(Ring + Active) == 1;
    public int PatternId => memory.Read<int>(Man + Pattern);

    /// <summary>The player stands on an expedition's map, the opening flight included; the ring comes on only later.</summary>
    public bool IsOnMap => player.MapTile != null;

    /// <summary>The shifting earth of the map the game has loaded; null outside it.</summary>
    public int? EarthId => player.MapTile is { } tile ? EarthOf(tile) : null;

    /// <summary>A loaded tile names its map's shifting earth itself: 3C2C2440 is tile 44, 36 of the Great Hollow (4).</summary>
    public static int EarthOf(uint tile) => (int)(tile >> 4 & 0xF);

    /// <summary>The expedition's own time of day.</summary>
    public TimeSpan Time
    {
        get
        {
            var q = memory.Read<ulong>(Ring + Clock);
            return new TimeSpan((int)(q >> 34 & 31), (int)(q >> 39 & 63), (int)(q >> 45 & 63));
        }
    }

    /// <summary>1: normal, 0: the ring stands still, 10: ten times as fast.</summary>
    public float Speed
    {
        get => memory.Read<float>(Ring + BaseFactor) is var normal and > 0 ? memory.Read<float>(Ring + Factor) / normal : 1;
        set
        {
            if (Ring is var ring and not 0) memory.Write(ring + Factor, memory.Read<float>(ring + BaseFactor) * value);
        }
    }

    /// <summary>The ring's middle now, on the map picture; the game keeps it as a point of the loaded scene.</summary>
    public Vector2? RingCenter => OnMap(memory.Read<Vector3>(Ring + Center));
    public float RingRadius => memory.Read<float>(Ring + Radius);

    /// <summary>The day's closings; the game's first entry is only the open ring before them (it starts and ends at once).</summary>
    public IReadOnlyList<RingStage> RingStages()
    {
        var all = new List<RingStage>();
        var bytes = memory.ReadBytes(Ring + Stages, StageSize * 3);
        for (var i = 0; i < 3; i++)
        {
            var b = bytes.AsSpan(i * StageSize);
            var block = BinaryPrimitives.ReadUInt32BigEndian(b); // area, gx, gz, 0
            if (block >> 24 != 60) break;
            if (b[20] == b[22] && b[21] == b[23]) continue;
            all.Add(new RingStage(block, new Vector3(BitConverter.ToSingle(b[4..]), BitConverter.ToSingle(b[8..]), BitConverter.ToSingle(b[12..])),
                BitConverter.ToSingle(b[16..]), new TimeSpan(b[20], b[21], 0), new TimeSpan(b[22] == 0 ? 24 : b[22], b[23], 0)));
        }

        return all;
    }

    #region Moving

    /// <summary>The flight that opens an expedition (animations 69305 to 69400): the game holds the player, a move would drop him under the map.</summary>
    public bool IsFlying => player.GetCurrentAnimation() is >= 69300 and < 69500;

    /// <summary>Position on the assembled map picture: one unit a metre, the origin top left.</summary>
    public static Vector2 OnMap(int gx, int gz, float x, float z) => new((gx - 41) * 256 + 128 + x, 1536 - ((gz - 35) * 256 + 128 + z));

    public static Vector2 OnMap(uint block, Vector3 p) => OnMap((int)(block >> 16 & 0xFF), (int)(block >> 8 & 0xFF), p.X, p.Z);

    /// <summary>A point of the loaded scene on the map picture; null outside the expedition map.</summary>
    public Vector2? OnMap(Vector3 scene) => player.OnTile(scene) is { } p ? OnMap(p.Tile, p.At) : null;

    /// <summary>Moves the player to a place of the expedition map. A place lies in the block 60_gx_gz, the position is relative to it.</summary>
    public bool Go(SpotInfo spot) => Go((uint)(60 << 24 | spot.Gx << 16 | spot.Gz << 8), new Vector3(spot.X, spot.Y + 1.5f, spot.Z));

    private const float Above = 60; // the places' own heights lie up to 35 m under the real ground, and below that is the empty floor under the map
    public bool Go(uint block, Vector3 position, float down = 100) => !IsFlying && player.Landing.Begin(new Position(block, position, 0), Above, Above + down);

    /// <summary>To a point of the map picture: from high above onto the ground.</summary>
    public bool Go(Vector2 map, float height)
    {
        var (block, at) = OffMap(map, height);
        return Go(block, at, 700);
    }

    /// <summary>To a point somebody stands on: the ground is looked for only close to his height, for there may be floors above and below.</summary>
    public bool GoTo(Vector2 map, float height)
    {
        var (block, at) = OffMap(map, height + 1);
        return !IsFlying && player.Landing.Begin(new Position(block, at, 0), 2, 12);
    }

    /// <summary>The tile a point of the map picture lies on, and the point in that tile; the reverse of <see cref="OnMap(uint,Vector3)"/>.</summary>
    public static (uint Block, Vector3 At) OffMap(Vector2 map, float height)
    {
        int column = Math.Clamp((int)(map.X / 256), 0, 5), row = Math.Clamp(5 - (int)(map.Y / 256), 0, 5);
        return ((uint)(60 << 24 | column + 41 << 16 | row + 35 << 8), new Vector3(map.X - column * 256 - 128, height, 1536 - map.Y - row * 256 - 128));
    }

    #endregion
}
