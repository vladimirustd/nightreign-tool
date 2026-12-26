using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace NightreignTool.GameData;

/// <summary>One field of a table row: where it lies and what it holds.</summary>
public sealed record ParamField(string Name, string Kind, int Offset, int Bit, int Bits, int Count)
{
    public int Size => Count * Kind switch { "s8" or "u8" or "dummy8" or "fixstr" => 1, "s16" or "u16" or "fixstrW" => 2, "f64" => 8, _ => 4 };
    public bool IsFloat => Kind is "f32" or "angle32";
    public bool IsPadding => Kind == "dummy8" || Name.Contains("pad", StringComparison.OrdinalIgnoreCase) || Name.StartsWith("disableParamReserve");

    /// <summary>The value as a number; an array or a text gives its first element.</summary>
    public double Get(ReadOnlySpan<byte> row)
    {
        var d = row[Offset..];
        if (Bits > 0)
        {
            uint unit = Size switch { 1 => d[0], 2 => MemoryMarshal.Read<ushort>(d), _ => MemoryMarshal.Read<uint>(d) };
            return unit >> Bit & (1u << Bits) - 1;
        }

        return Kind switch
        {
            "s8" => (sbyte)d[0], "u8" or "dummy8" or "fixstr" => d[0], "s16" => MemoryMarshal.Read<short>(d), "u16" or "fixstrW" => MemoryMarshal.Read<ushort>(d),
            "u32" => MemoryMarshal.Read<uint>(d), "f32" or "angle32" => MemoryMarshal.Read<float>(d), "f64" => MemoryMarshal.Read<double>(d),
            _ => MemoryMarshal.Read<int>(d)
        };
    }

    /// <summary>The bytes of this field with another value; for a flag, the whole unit it shares with its neighbours.</summary>
    public byte[] Put(ReadOnlySpan<byte> row, double value)
    {
        var bytes = row.Slice(Offset, Bits > 0 ? Size : Size / Count).ToArray();
        if (Bits > 0)
        {
            uint unit = bytes.Length switch { 1 => bytes[0], 2 => MemoryMarshal.Read<ushort>(bytes), _ => MemoryMarshal.Read<uint>(bytes) };
            var mask = (1u << Bits) - 1 << Bit;
            unit = unit & ~mask | (uint)value << Bit & mask;
            for (var i = 0; i < bytes.Length; i++) bytes[i] = (byte)(unit >> 8 * i);
            return bytes;
        }

        switch (Kind)
        {
            case "s8": bytes[0] = (byte)(sbyte)value; break;
            case "u8" or "dummy8" or "fixstr": bytes[0] = (byte)value; break;
            case "s16": MemoryMarshal.Write(bytes, (short)value); break;
            case "u16" or "fixstrW": MemoryMarshal.Write(bytes, (ushort)value); break;
            case "u32": MemoryMarshal.Write(bytes, (uint)value); break;
            case "f32" or "angle32": MemoryMarshal.Write(bytes, (float)value); break;
            case "f64": MemoryMarshal.Write(bytes, value); break;
            default: MemoryMarshal.Write(bytes, (int)value); break;
        }

        return bytes;
    }
}

/// <summary>What the fields of every table are called (the community's definitions for game 1.3.3).</summary>
public static class ParamDefs
{
    private static readonly Lazy<Dictionary<string, ParamField[]>> All = new(Load);
    private static readonly Dictionary<string, Dictionary<string, ParamField>> ByName = new();

    public static ParamField[] Of(string type) => All.Value.TryGetValue(type, out var f) ? f : [];

    public static ParamField Field(string type, string name)
    {
        lock (ByName)
        {
            if (!ByName.TryGetValue(type, out var fields))
            {
                fields = new Dictionary<string, ParamField>();
                foreach (var f in Of(type)) fields.TryAdd(f.Name, f);
                ByName[type] = fields;
            }

            return fields.TryGetValue(name, out var field) ? field : throw new FormatException($"{type} has no field {name}");
        }
    }

    private static Dictionary<string, ParamField[]> Load()
    {
        using var json = JsonDocument.Parse(Unzip("paramdefs.json.gz"));
        var all = new Dictionary<string, ParamField[]>();
        foreach (var type in json.RootElement.GetProperty("types").EnumerateObject())
        {
            var fields = new List<ParamField>();
            foreach (var f in type.Value.EnumerateArray())
                fields.Add(new ParamField(f[0].GetString()!, f[1].GetString()!, f[2].GetInt32(), f[3].GetInt32(), f[4].GetInt32(),
                    f.GetArrayLength() > 5 ? f[5].GetInt32() : 1));
            all[type.Name] = fields.ToArray();
        }

        return all;
    }

    internal static byte[] Unzip(string asset)
    {
        using var file = typeof(ParamDefs).Assembly.GetManifestResourceStream(asset) ?? throw new FileNotFoundException(asset);
        using var zip = new GZipStream(file, CompressionMode.Decompress);
        using var plain = new MemoryStream();
        zip.CopyTo(plain);
        return plain.ToArray();
    }
}

/// <summary>Reads the rows of one table by field name.</summary>
public sealed class ParamReader(ParamTable table)
{
    public ParamTable Table => table;
    public IEnumerable<int> Ids => table.Ids;
    public bool Has(int id) => table.Has(id);
    public double Get(int id, string field) => ParamDefs.Field(table.Type, field).Get(table.Row(id));
    public int Int(int id, string field) => (int)Get(id, field);
    public float Float(int id, string field) => (float)Get(id, field);
    public int IntAt(int at, string field) => (int)ParamDefs.Field(table.Type, field).Get(table.At(at));
}
