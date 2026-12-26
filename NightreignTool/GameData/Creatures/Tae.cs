using System;
using System.Collections.Generic;
using static System.Buffers.Binary.BinaryPrimitives;

namespace NightreignTool.GameData.Creatures;

/// <param name="First">The event's first number: for an effect its ID.</param>
/// <param name="Judge">Its third: for a blow, a shot or a grab the row of BehaviorParam, together with the creature's variation.</param>
public readonly record struct TaeEvent(int Type, float Start, float End, int First, int Judge);

/// <summary>One animation: its number, the file it plays, and what happens in it.</summary>
/// <param name="Source">The animation whose file and events it takes; -1: it has its own.</param>
public sealed record TaeAnimation(int Id, string Name, int Source, TaeEvent[] Events);

/// <summary>TAE, the list of a character's animations and of what happens when in each.</summary>
public static class Tae
{
    private const int Event = 24;

    public static List<TaeAnimation> Read(byte[] b)
    {
        if (!b.AsSpan().StartsWith("TAE "u8) || I32(8) is not (0x1000C or 0x1000D)) throw new FormatException("unknown TAE layout");
        var all = new List<TaeAnimation>();
        var table = (int)I64(0x58);
        for (int k = 0, count = I32(0x54); k < count; k++)
        {
            int id = (int)I64(table + 16 * k), at = (int)I64(table + 16 * k + 8), heads = (int)I64(at), file = (int)I64(at + 24);
            var info = (int)I64(file + 8);
            var (name, source) = ("", -1);
            if (I64(file) == 0) // an entry of its own; else it is only another name for one
            {
                if (I64(info) is var text and > 0) name = Bnd4.Text(b, (int)text, true);
                if (b[info + 9] != 0) source = I32(info + 12);
            }
            else source = I32(info + 8);

            var events = new TaeEvent[I32(at + 32)];
            for (var e = 0; e < events.Length; e++)
            {
                int start = (int)I64(heads + Event * e), end = (int)I64(heads + Event * e + 8), data = (int)I64(heads + Event * e + 16), values = (int)I64(data + 8);
                events[e] = new TaeEvent(I32(data), F32(start), F32(end), values > 0 && values + 4 <= b.Length ? I32(values) : 0, values > 0 && values + 12 <= b.Length ? I32(values + 8) : 0);
            }

            all.Add(new TaeAnimation(id, name, source, events));
        }

        return all;

        int I32(int o) => ReadInt32LittleEndian(b.AsSpan(o));
        long I64(int o) => ReadInt64LittleEndian(b.AsSpan(o));
        float F32(int o) => ReadSingleLittleEndian(b.AsSpan(o));
    }
}
