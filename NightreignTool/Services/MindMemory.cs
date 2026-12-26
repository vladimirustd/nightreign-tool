using System;
using System.Collections.Generic;
using NightreignTool.Interfaces;

namespace NightreignTool.Services;

/// <summary>
/// The memory the game keeps for the scripts of the creatures' minds: 20 MB, shared by the map's own creatures and those the tool brings, and freed by a loading screen only. When it is full, the game ends
/// while it tidies those scripts up. That was the limit of some 140 kinds in one map: in all five dumps of that crash 0.8 to 1.0 MB were free, in pieces of 24 KB at most; in four dumps
/// of other crashes 3.6 to 9 MB. So the memory itself says when no new kind may come, whoever has filled it.
/// </summary>
/// <param name="now">The time in milliseconds; null: the computer's.</param>
public sealed class MindMemory(IMemoryService memory, Func<long>? now = null)
{
    // game 1.3.3: the heap's place (its user: CSAILuaAllocator, 0x327180), and what stands in it
    public const int Heap = 0x3C2DA68, Inside = 0x8, First = 0x10, Last = 0x38, Free = 0x40;
    private const long Mb = 1 << 20, LeastTotal = 4 * Mb, MostTotal = 1024 * Mb;

    /// <summary>What stays free for the map's own creatures that are still to come: twice what was free at the crashes. More would keep creatures away for nothing: in an ordinary run online, without the
    /// tool, 3.4 to 5.7 MB were free over twenty minutes.</summary>
    public const long Kept = 2 * Mb;

    /// <summary>What is set aside for a kind that has just come: it takes its memory only while it loads.</summary>
    public const long ForOne = Mb / 4;

    private const int LoadingMs = 6000;
    private readonly List<long> _came = [];

    private long Now => now?.Invoke() ?? Environment.TickCount64;

    /// <summary>Bytes in all and free; null: not known, as in another version of the game.</summary>
    public (long Total, long Free)? Look()
    {
        var heap = memory.Read<nint>(memory.BaseAddress + Heap);
        var inside = heap == 0 ? 0 : memory.Read<nint>(heap + Inside);
        if (inside == 0) return null;
        var (total, free) = (memory.Read<long>(inside + Last) - memory.Read<long>(inside + First), memory.Read<long>(inside + Free));
        return total is >= LeastTotal and <= MostTotal && free >= 0 && free <= total ? (total, free) : null;
    }

    /// <summary>Another kind may come; what is not known holds nobody back.</summary>
    public bool HasRoom
    {
        get
        {
            if (Look() is not { } m) return true;
            lock (_came)
            {
                _came.RemoveAll(t => Now - t >= LoadingMs);
                return m.Free - _came.Count * ForOne >= Kept;
            }
        }
    }

    /// <summary>A new kind has come and loads from now on.</summary>
    public void Came()
    {
        lock (_came) _came.Add(Now);
    }
}
