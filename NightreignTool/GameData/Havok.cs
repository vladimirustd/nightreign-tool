using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;

namespace NightreignTool.GameData;

/// <summary>Havok's tag files, in which the game keeps skeletons and behaviour: which objects a file holds and where their data lies. Objects
/// lie there as they do in the running game.</summary>
internal sealed class HavokFile
{
    private readonly byte[] _file;
    private readonly int _data;
    private readonly Lazy<List<string>> _types;
    private readonly List<(int Type, int At, int Count)> _items = [];

    public HavokFile(byte[] file)
    {
        _file = file;
        if (file.Length < 8 || !file.AsSpan(4).StartsWith("TAG0"u8)) throw new FormatException("not a Havok tag file");
        var parts = new Dictionary<string, (int At, int End)>();
        Parts(0, file.Length, parts);
        _data = parts["DATA"].At;
        _types = new Lazy<List<string>>(() =>
        {
            List<string> types = [""];
            if (!parts.TryGetValue("TSTR", out var words)) return types; // they lie in a file of their own
            var names = Encoding.Latin1.GetString(file, words.At, words.End - words.At).Split('\0');
            var at = parts["TNA1"].At;
            for (var left = Number(ref at) - 1; left > 0; left--)
            {
                types.Add(names[Number(ref at)]);
                for (var templates = Number(ref at) * 2; templates > 0; templates--) Number(ref at);
            }

            return types;
        });

        for (var (at, end) = parts["ITEM"]; at + 12 <= end; at += 12) _items.Add((ReadInt32LittleEndian(file.AsSpan(at)) & 0xFFFFFF, ReadInt32LittleEndian(file.AsSpan(at + 4)), ReadInt32LittleEndian(file.AsSpan(at + 8))));
    }

    private void Parts(int at, int end, Dictionary<string, (int, int)> parts)
    {
        while (at + 8 <= end)
        {
            var head = ReadUInt32BigEndian(_file.AsSpan(at));
            var size = Math.Max(8, (int)(head & 0x3FFFFFFF));
            parts.TryAdd(Encoding.Latin1.GetString(_file, at + 4, 4), (at + 8, Math.Min(end, at + size)));
            if ((head & 0x40000000) == 0) Parts(at + 8, Math.Min(end, at + size), parts);
            at += size;
        }
    }

    /// <summary>Small numbers take one byte, larger ones say in their first bits how many.</summary>
    private int Number(ref int at)
    {
        int first = _file[at], more = first < 0x80 ? 0 : first < 0xC0 ? 1 : first < 0xE0 ? 2 : first < 0xE8 ? 3 : throw new FormatException("a number too large for a type");
        var value = more switch { 0 => first, 1 => first & 0x3F, 2 => first & 0x1F, _ => first & 0x07 };
        for (var i = 1; i <= more; i++) value = value << 8 | _file[at + i];
        at += more + 1;
        return value;
    }

    /// <summary>Where the objects of one class lie.</summary>
    public IEnumerable<int> Of(string type) => _items.Where(i => i.Type < _types.Value.Count && _types.Value[i.Type] == type).Select(i => i.At);

    // how a capsule's hull begins, and how much a sound one has: corners, planes, faces, corners of the faces
    private static readonly byte[] Capsule = [0xC3, 0x01, 0x03, 0x00, 0x02, 0, 0, 0];
    private static readonly int[] Sound = [8, 6, 6, 24];

    /// <summary>One of its capsules lacks a corner: the game reads on behind the last one when it strikes something.</summary>
    public bool HasBrokenCapsule()
    {
        for (int at = 0, i; at < _file.Length && (i = _file.AsSpan(at).IndexOf(Capsule)) >= 0; at += i + 1)
        {
            var shape = at + i - 0x18;
            if (shape < 0 || at + i + 0x40 >= _file.Length) continue;
            int[] lists = [ReadUInt16LittleEndian(_file.AsSpan(shape + 0x3A)), .. new[] { 0x40, 0x44, 0x48 }.Select(o => ReadInt32LittleEndian(_file.AsSpan(shape + o)))];
            if (lists.All(l => l > 0 && l < _items.Count) && !lists.Select(l => _items[l].Count).SequenceEqual(Sound)) return true;
        }

        return false;
    }

    #region Its objects

    public IReadOnlyList<(int Type, int At, int Count)> Items => _items;
    public bool Fits(int at, int size) => at >= 0 && _data + at + size <= _file.Length;
    public short Short(int at) => ReadInt16LittleEndian(_file.AsSpan(_data + at));
    public int Int(int at) => ReadInt32LittleEndian(_file.AsSpan(_data + at));
    public long Long(int at) => ReadInt64LittleEndian(_file.AsSpan(_data + at));
    public float Single(int at) => ReadSingleLittleEndian(_file.AsSpan(_data + at));
    public System.Numerics.Vector3 Vector(int at) => new(Single(at), Single(at + 4), Single(at + 8));
    public byte[] Bytes(int at, int count) => _file.AsSpan(_data + at, count).ToArray();

    /// <summary>The text that a pointer at this place names.</summary>
    public string Name(int at) => List(at) is { Count: > 0 } text ? Bnd4.Text(_file, _data + text.At, false) : "";

    /// <summary>The list or object that a pointer at this place names; none: its count is 0.</summary>
    public (int Type, int At, int Count) List(int at) => ReadInt64LittleEndian(_file.AsSpan(_data + at)) is var i and > 0 && i < _items.Count ? _items[(int)i] : default;

    /// <summary>The bones of the largest skeleton; 0: there is none. Some files do not name their types, so it is known by its shape: three
    /// lists of one length, the first of them each bone's parent.</summary>
    public int Bones() => LargestSkeleton()?.Count ?? 0;

    /// <summary>Where its parents, names and resting pose lie; null: there is none.</summary>
    public (int Parents, int Names, int Pose, int Count)? LargestSkeleton()
    {
        (int Parents, int Names, int Pose, int Count)? most = null;
        foreach (var (_, at, count) in _items)
        {
            if (count != 1 || _data + at + 0x50 > _file.Length) continue;
            var (parents, bones, pose) = (List(at + 0x20), List(at + 0x30), List(at + 0x40));
            if (parents.Count < 2 || bones.Count != parents.Count || pose.Count != parents.Count || parents.At == bones.At || bones.At == pose.At) continue;
            if (Short(parents.At) == -1 && Enumerable.Range(1, parents.Count - 1).All(i => Short(parents.At + 2 * i) is var p && p >= -1 && p < i) && parents.Count > (most?.Count ?? 0)) most = (parents.At, bones.At, pose.At, parents.Count);
        }

        return most;
    }

    #endregion
}
