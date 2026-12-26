using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;

namespace NightreignTool.GameData;

/// <summary>A game file that is not laid out as expected (another game version, a damaged or foreign file).</summary>
public sealed class FormatException(string message) : Exception(message);

/// <summary>DCX, the compressed wrapper of most game files: Kraken (through the game's own Oodle DLL), Zstandard or zlib.</summary>
public static unsafe class Dcx
{
    private static delegate* unmanaged<byte*, long, byte*, long, int, int, int, void*, long, void*, void*, void*, long, int, long> _oodle;

    public static bool UseOodle(string gameFolder)
    {
        if (_oodle != null) return true;
        if (!NativeLibrary.TryLoad(Path.Combine(gameFolder, "oo2core_9_win64.dll"), out var dll)) return false;
        if (!NativeLibrary.TryGetExport(dll, "OodleLZ_Decompress", out var unpack)) return false;
        _oodle = (delegate* unmanaged<byte*, long, byte*, long, int, int, int, void*, long, void*, void*, void*, long, int, long>)unpack;
        return true;
    }

    public static byte[] Unpack(byte[] data)
    {
        var d = data.AsSpan();
        if (!d.StartsWith("DCX\0"u8)) return data;
        if (!d[0x18..].StartsWith("DCS\0"u8) || !d[0x24..].StartsWith("DCP\0"u8) || !d[0x44..].StartsWith("DCA\0"u8))
            throw new FormatException("unknown DCX layout");
        int size = ReadInt32BigEndian(d[0x1C..]), packed = ReadInt32BigEndian(d[0x20..]), start = 0x44 + ReadInt32BigEndian(d[0x48..]);
        var raw = d.Slice(start, packed);
        var plain = new byte[size];
        switch (Encoding.ASCII.GetString(d.Slice(0x28, 4)))
        {
            case "DFLT":
                using (var z = new ZLibStream(new MemoryStream(raw.ToArray()), CompressionMode.Decompress)) z.ReadExactly(plain);
                break;
            case "ZSTD":
                using (var z = new ZstdSharp.Decompressor())
                    if (z.Unwrap(raw, plain) != size) throw new FormatException("Zstandard data of another size");
                break;
            case "KRAK":
                if (_oodle == null) throw new FormatException("this file needs oo2core_9_win64.dll from the game folder");
                fixed (byte* from = raw, to = plain)
                    if (_oodle(from, packed, to, size, 1, 0, 0, null, 0, null, null, null, 0, 3) != size) throw new FormatException("Oodle could not read the file");
                break;
            case var other:
                throw new FormatException($"unknown DCX compression {other}");
        }

        return plain;
    }
}

/// <summary>BND4, a container of files.</summary>
public static class Bnd4
{
    public static Dictionary<string, byte[]> Read(byte[] data)
    {
        var d = data.AsSpan();
        if (!d.StartsWith("BND4"u8)) throw new FormatException("not a BND4 container");
        int count = ReadInt32LittleEndian(d[0xC..]), entrySize = (int)ReadInt64LittleEndian(d[0x20..]);
        var wide = d[0x30] != 0;
        int bits = d[0x31];
        if (d[0xA] != 0 && !((bits & 1) != 0 && (bits & 0x80) == 0)) // stored mirrored
            bits = Enumerable.Range(0, 8).Sum(i => (bits >> i & 1) << 7 - i);
        var files = new Dictionary<string, byte[]>(count, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < count; i++)
        {
            var e = d.Slice(0x40 + entrySize * i, entrySize);
            var size = (int)ReadInt64LittleEndian(e[8..]);
            var o = 0x10;
            if ((bits & 0x20) != 0) o += 8;
            var at = (bits & 0x10) != 0 ? (int)ReadInt64LittleEndian(e[o..]) : ReadInt32LittleEndian(e[o..]);
            o += (bits & 0x10) != 0 ? 8 : 4;
            if ((bits & 0x02) != 0) o += 4;
            var name = (bits & 0x0C) != 0 ? Text(d, ReadInt32LittleEndian(e[o..]), wide) : i.ToString();
            files[name.Replace('/', '\\')[(name.Replace('/', '\\').LastIndexOf('\\') + 1)..]] = d.Slice(at, size).ToArray();
        }

        return files;
    }

    internal static string Text(ReadOnlySpan<byte> d, int at, bool wide)
    {
        var e = at;
        if (!wide)
        {
            while (d[e] != 0) e++;
            return Encoding.Latin1.GetString(d[at..e]);
        }

        while ((d[e] | d[e + 1]) != 0) e += 2;
        return Encoding.Unicode.GetString(d[at..e]);
    }
}

/// <summary>PARAM, one of the game's data tables: rows of one size, each with an id.</summary>
public sealed class ParamTable
{
    public string Type { get; private init; } = "";
    public int RowSize { get; private init; }
    private byte[] _data = [];
    private readonly Dictionary<int, int> _rows = new();

    /// <summary>The ids in file order; a table that repeats an id keeps the first row of it here.</summary>
    public List<int> Ids { get; } = [];

    /// <summary>Every row in file order, repeated ids included (the weighted lists repeat them on purpose).</summary>
    public List<(int Id, int At)> All { get; } = [];

    public static ParamTable Read(byte[] data)
    {
        var d = data.AsSpan();
        int count = ReadUInt16LittleEndian(d[0xA..]), type = (int)ReadInt64LittleEndian(d[0x10..]), start = (int)ReadInt64LittleEndian(d[0x30..]);
        long Offset(int i) => ReadInt64LittleEndian(data.AsSpan(0x40 + 0x18 * i + 8));
        var size = count > 1 ? (int)(Offset(1) - Offset(0)) : count == 1 ? type - start : 0;
        var t = new ParamTable { Type = Bnd4.Text(d, type, false), RowSize = size, _data = data };
        for (var i = 0; i < count; i++)
        {
            int id = ReadInt32LittleEndian(d[(0x40 + 0x18 * i)..]), at = (int)Offset(i);
            t.All.Add((id, at));
            if (t._rows.TryAdd(id, at)) t.Ids.Add(id);
        }

        return t;
    }

    public bool Has(int id) => _rows.ContainsKey(id);
    public ReadOnlySpan<byte> Row(int id) => _rows.TryGetValue(id, out var at) ? _data.AsSpan(at, RowSize) : default;
    public ReadOnlySpan<byte> At(int at) => _data.AsSpan(at, RowSize);
}

/// <summary>FMG, a list of texts by id.</summary>
public static class Fmg
{
    public static void ReadInto(byte[] data, Dictionary<int, string> texts)
    {
        var d = data.AsSpan();
        if (d[1] != 0 || d[2] != 2) throw new FormatException("unknown FMG layout");
        int groups = ReadInt32LittleEndian(d[0xC..]), offsets = (int)ReadInt64LittleEndian(d[0x18..]);
        for (var g = 0; g < groups; g++)
        {
            var o = 0x28 + 16 * g;
            int index = ReadInt32LittleEndian(d[o..]), first = ReadInt32LittleEndian(d[(o + 4)..]), last = ReadInt32LittleEndian(d[(o + 8)..]);
            for (var k = 0; k <= last - first; k++)
            {
                var at = (int)ReadInt64LittleEndian(d[(offsets + 8 * (index + k))..]);
                if (at == 0) continue;
                var text = Bnd4.Text(d, at, true);
                if (text.Length > 0) texts[first + k] = text;
            }
        }
    }
}

/// <summary>EMEVD, the events of a map.</summary>
public static class EventScript
{
    private const int CallBank = 2000, CallOwn = 0, CallShared = 6, InstructionSize = 0x20;

    /// <summary>Every call of an event, one of the map's own or a shared one: slot, event, then the numbers it hands over.</summary>
    public static IEnumerable<int[]> Calls(byte[] data)
    {
        long I64(long at) => ReadInt64LittleEndian(data.AsSpan((int)at));
        int I32(long at) => ReadInt32LittleEndian(data.AsSpan((int)at));
        if (data.Length < 0x90 || !data.AsSpan(0, 4).SequenceEqual("EVD\0"u8) || data[5] != 0xFF) throw new FormatException("unknown EMEVD layout");
        long count = I64(0x20), first = I64(0x28), values = I64(0x78);
        for (var at = first; at < first + count * InstructionSize; at += InstructionSize)
        {
            if (I32(at) != CallBank || I32(at + 4) is not (CallOwn or CallShared)) continue;
            long size = I64(at + 8), from = values + I32(at + 16);
            if (size >= 8) yield return Enumerable.Range(0, (int)size / 4).Select(i => I32(from + 4 * i)).ToArray();
        }
    }
}

/// <summary>TPF, a list of textures (DDS files).</summary>
public static class Tpf
{
    public static Dictionary<string, byte[]> Read(byte[] data)
    {
        var d = data.AsSpan();
        if (!d.StartsWith("TPF\0"u8)) throw new FormatException("not a texture list");
        int count = ReadInt32LittleEndian(d[8..]), o = 0x10;
        var wide = d[0xE] == 1;
        var textures = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < count; i++)
        {
            int at = ReadInt32LittleEndian(d[o..]), size = ReadInt32LittleEndian(d[(o + 4)..]), name = ReadInt32LittleEndian(d[(o + 12)..]);
            var more = ReadInt32LittleEndian(d[(o + 16)..]);
            o += 0x14;
            if (more == 1) o += 8 + ReadInt32LittleEndian(d[(o + 4)..]);
            textures[Bnd4.Text(d, name, wide)] = Dcx.Unpack(d.Slice(at, size).ToArray());
        }

        return textures;
    }
}

/// <summary>regulation.bin: an IV and AES around a compressed container of all tables.</summary>
public static class Regulation
{
    private static readonly byte[] Key = Convert.FromHexString("9a8ee90c4c01a43168a17d9d75e4a7d02107ebcf43d5acb0554f941601b57918");

    public static Dictionary<string, byte[]> Read(byte[] file)
    {
        using var aes = Aes.Create();
        aes.Key = Key;
        var plain = aes.DecryptCbc(file.AsSpan(16), file.AsSpan(0, 16), PaddingMode.None);
        if (!plain.AsSpan().StartsWith("DCX\0"u8)) throw new FormatException("this regulation.bin is not packed for Nightreign");
        return Bnd4.Read(Dcx.Unpack(plain));
    }
}
