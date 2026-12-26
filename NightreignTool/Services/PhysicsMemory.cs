using System;
using System.Collections.Generic;
using System.Linq;
using NightreignTool.Interfaces;

namespace NightreignTool.Services;

/// <summary>
/// The memory the game keeps for physics, animations and cloth: 820 MB, and it never grows. When it cannot give what is asked for, the
/// game writes to nowhere and ends (733 MB were in use, against 222 to 442 MB otherwise). So nobody new comes when little is left. What
/// filled it then is not known: creatures take little of it (measured: a boss 1 to 3 MB, a Nightfarer 3 to 4 MB).
/// </summary>
/// <param name="now">The time in milliseconds; null: the computer's.</param>
public sealed class PhysicsMemory(IMemoryService memory, Func<long>? now = null)
{
    // game 1.3.3: the heap's place, and what its own questions for size (0xF5A350) and free room (0xF5A360) read
    public const int Heap = 0x3C2DA70, Inside = 0x8, Total = 0x28, Free = 0x30;
    private const long Mb = 1 << 20, LeastTotal = 64 * Mb, MostTotal = 16384 * Mb;

    /// <summary>What stays free for the game itself. A choice: the crash came with 87 MB free.</summary>
    public const long Kept = 150 * Mb;

    /// <summary>What is set aside for one that has just come: it takes its memory only while it loads. More than any that was measured.</summary>
    public const long ForOne = 5 * Mb;

    /// <summary>How long one counts as loading; after that the heap's own number holds it.</summary>
    public const int LoadingMs = 6000;

    private readonly List<long> _came = [];

    private long Now => now?.Invoke() ?? Environment.TickCount64;

    /// <summary>Bytes in all and free; null: not known, as in another version of the game.</summary>
    public (long Total, long Free)? Look()
    {
        var heap = memory.Read<nint>(memory.BaseAddress + Heap);
        var inside = heap == 0 ? 0 : memory.Read<nint>(heap + Inside);
        if (inside == 0) return null;
        var (total, free) = (memory.Read<long>(inside + Total), memory.Read<long>(inside + Free));
        return total is >= LeastTotal and <= MostTotal && free >= 0 && free <= total ? (total, free) : null;
    }

    /// <summary>How many more may come now; what is not known holds nobody back.</summary>
    public int Room
    {
        get
        {
            if (Look() is not { } m) return int.MaxValue;
            int loading;
            lock (_came)
            {
                _came.RemoveAll(t => Now - t >= LoadingMs);
                loading = _came.Count;
            }

            return RoomFor(m.Free, loading);
        }
    }

    /// <param name="loading">Those who have come but do not show in <paramref name="free"/> yet.</param>
    public static int RoomFor(long free, int loading) => (int)Math.Max(0, (free - Kept) / ForOne - loading);

    /// <summary>One has come and loads from now on.</summary>
    public void Came()
    {
        lock (_came) _came.Add(Now);
    }

    /// <summary>Whether somebody is still loading, so that there may be more room in a moment.</summary>
    public bool IsLoading
    {
        get
        {
            lock (_came) return _came.Any(t => Now - t < LoadingMs);
        }
    }
}
