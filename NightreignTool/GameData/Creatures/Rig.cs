using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;

namespace NightreignTool.GameData.Creatures;

/// <summary>Where a bone stands beside its parent.</summary>
internal record struct Joint(Vector3 Place, Quaternion Turn, Vector3 Size)
{
    public readonly Matrix4x4 Matrix => Matrix4x4.CreateScale(Size) * Matrix4x4.CreateFromQuaternion(Turn) * Matrix4x4.CreateTranslation(Place);
}

/// <summary>A creature's bones as it rests.</summary>
internal sealed record Skeleton(string[] Names, int[] Parents, Joint[] Rest)
{
    /// <summary>The largest one in the file; null: there is none.</summary>
    public static Skeleton? Read(byte[] file)
    {
        var h = new HavokFile(file);
        if (h.LargestSkeleton() is not (var parents, var names, var pose, var count)) return null;
        return new Skeleton([.. Enumerable.Range(0, count).Select(i => h.Name(names + 16 * i))], [.. Enumerable.Range(0, count).Select(i => (int)h.Short(parents + 2 * i))], [.. Enumerable.Range(0, count).Select(i =>
        {
            var at = pose + 48 * i;
            return new Joint(h.Vector(at), new Quaternion(h.Vector(at + 16), h.Single(at + 28)), h.Vector(at + 32));
        })]);
    }
}

/// <summary>One of Havok's packed animations: which bones it moves, how long it is, and where it carries its owner. Only as much of it is read as measuring needs.</summary>
internal sealed class Clip
{
    private const int Packed = 3; // hkaAnimation's kind: splines

    private readonly byte[] _data;
    private readonly int[] _blocks;
    private readonly int _frames, _count, _most, _masks;
    private readonly float _step;
    private readonly (Vector3 Place, float Turn)[] _motion = [];

    public float Length { get; }

    /// <summary>For each track the bone it moves.</summary>
    public int[] Bones { get; }

    public Clip(byte[] file)
    {
        var h = new HavokFile(file);
        var (me, at) = (-1, 0);
        for (var i = 0; i < h.Items.Count && me < 0; i++)
            if (h.Items[i] is { Count: 1 } one && h.Fits(one.At, 0xB8) && h.Int(one.At + 0x18) == Packed && h.Single(one.At + 0x1C) is > 0 and < 600 && h.Int(one.At + 0x20) is > 0 and < 2000 && h.Int(one.At + 0x40) is > 0 and < 100000 && h.Int(one.At + 0x44) is > 0 and < 1000)
                (me, at) = (i, one.At);
        if (me < 0) throw new FormatException("no packed animation in it");
        Length = h.Single(at + 0x1C);
        var tracks = h.Int(at + 0x20);
        (_frames, _count, _most, _masks) = (h.Int(at + 0x40), h.Int(at + 0x44), h.Int(at + 0x48), h.Int(at + 0x4C));
        _step = h.Single(at + 0x58);
        var blocks = h.List(at + 0x60);
        _blocks = [.. Enumerable.Range(0, blocks.Count).Select(i => h.Int(blocks.At + 4 * i))];
        var data = h.List(at + 0xA0);
        _data = h.Bytes(data.At, data.Count);
        Bones = [.. Enumerable.Range(0, tracks)];
        foreach (var binding in h.Items.Where(i => i.Count == 1 && i.At != at && h.Fits(i.At, 0x40) && h.Long(i.At + 0x20) == me))
        {
            var map = h.List(binding.At + 0x28);
            if (map.Count == tracks) Bones = [.. Enumerable.Range(0, tracks).Select(i => (int)h.Short(map.At + 2 * i))];
            break;
        }

        if (h.List(at + 0x28) is { Count: > 0 } motion && h.Fits(motion.At, 0x58) && h.List(motion.At + 0x48) is { Count: > 1 } way)
            _motion = [.. Enumerable.Range(0, way.Count).Select(i => (h.Vector(way.At + 16 * i), h.Single(way.At + 16 * i + 12)))];
    }

    /// <summary>Where its owner has got to.</summary>
    public (Vector3 Place, float Turn) Way(float time)
    {
        if (_motion.Length == 0) return default;
        var x = Math.Clamp(time / Length, 0, 1) * (_motion.Length - 1);
        var i = Math.Min((int)x, _motion.Length - 2);
        return (Vector3.Lerp(_motion[i].Place, _motion[i + 1].Place, x - i), _motion[i].Turn + (_motion[i + 1].Turn - _motion[i].Turn) * (x - i));
    }

    /// <summary>Every track at these times: [time][track].</summary>
    public Joint[][] At(IReadOnlyList<float> times)
    {
        var all = times.Select(_ => Enumerable.Repeat(new Joint(Vector3.Zero, Quaternion.Identity, Vector3.One), Bones.Length).ToArray()).ToArray();
        var frames = times.Select(t => Math.Clamp(t / Math.Max(_step, 1e-6f), 0, _frames - 1)).ToArray();
        foreach (var block in Enumerable.Range(0, times.Count).GroupBy(i => Math.Min((int)(frames[i] / Math.Max(1, _most - 1)), _count - 1)))
            Block(block.Key, [.. block], [.. block.Select(i => frames[i] - block.Key * (_most - 1))], all);
        return all;
    }

    private void Block(int block, int[] who, float[] times, Joint[][] all)
    {
        var b = _data;
        int start = _blocks[block], at = start + _masks;
        for (var track = 0; track < Bones.Length; track++)
        {
            int how = b[start + 4 * track], place = b[start + 4 * track + 1], turn = b[start + 4 * track + 2], size = b[start + 4 * track + 3];
            var places = Three(how & 3, place, 0);
            var kind = how >> 2 & 15;
            var turns = Turns(kind, turn);
            var sizes = Three(how >> 6 & 3, size, 1);
            for (var i = 0; i < who.Length; i++) all[who[i]][track] = new Joint(places(i), turns(i), sizes(i));
        }

        return;

        int Up(int p, int a) => p + a - 1 & -a;

        // three numbers: each stands still, or goes along a spline between its least and its most
        Func<int, Vector3> Three(int packing, int mask, float still)
        {
            var values = new Vector3(still);
            if (mask == 0) return _ => values;
            float[] knots = [];
            var (points, degree) = (0, 0);
            if ((mask & 0x70) != 0)
            {
                (points, degree) = (ReadUInt16LittleEndian(b.AsSpan(at)) + 1, b[at + 2]);
                knots = Knots(at + 3, points + degree + 1);
                at = Up(at + 3 + knots.Length, 4);
            }

            var moving = new List<(int Axis, float Least, float Most)>();
            for (var a = 0; a < 3; a++)
                if ((mask & 0x10 << a) != 0)
                {
                    moving.Add((a, ReadSingleLittleEndian(b.AsSpan(at)), ReadSingleLittleEndian(b.AsSpan(at + 4))));
                    at += 8;
                }
                else if ((mask & 1 << a) != 0)
                {
                    values[a] = ReadSingleLittleEndian(b.AsSpan(at));
                    at += 4;
                }

            if ((mask & 0x70) == 0) return _ => values;
            int wide = packing != 0 ? 2 : 1, from = at;
            var control = new Vector4[points];
            for (var p = 0; p < points; p++)
                for (var j = 0; j < moving.Count; j++)
                {
                    var o = from + (p * moving.Count + j) * wide;
                    control[p][j] = moving[j].Least + (moving[j].Most - moving[j].Least) * (wide == 2 ? ReadUInt16LittleEndian(b.AsSpan(o)) / 65535f : b[o] / 255f);
                }

            at = Up(at + wide * points * moving.Count, 4);
            return i =>
            {
                var (now, all3) = (Spline(knots, degree, control, times[i]), values);
                for (var j = 0; j < moving.Count; j++) all3[moving[j].Axis] = now[j];
                return all3;
            };
        }

        Func<int, Quaternion> Turns(int kind, int mask)
        {
            if (mask == 0) return _ => Quaternion.Identity;
            var align = kind switch { 0 or 5 => 4, 2 or 4 => 2, _ => 1 };
            if ((mask & 0xF0) == 0)
            {
                at = Up(at, align);
                var one = Unit(Turn(kind));
                at = Up(at, 4);
                return _ => one;
            }

            int points = ReadUInt16LittleEndian(b.AsSpan(at)) + 1, degree = b[at + 2];
            var knots = Knots(at + 3, points + degree + 1);
            at = Up(at + 3 + knots.Length, align);
            var control = new Vector4[points];
            for (var p = 0; p < points; p++)
            {
                var q = Unit(Turn(kind));
                control[p] = new Vector4(q.X, q.Y, q.Z, q.W);
            }

            at = Up(at, 4);
            return i => Spline(knots, degree, control, times[i]) is var v ? Unit(new Quaternion(v.X, v.Y, v.Z, v.W)) : default;
        }

        float[] Knots(int from, int count) => [.. Enumerable.Range(0, count).Select(i => (float)b[from + i])];

        // a turn is packed into three of its four numbers; the largest is left out and follows from them
        Quaternion Turn(int kind)
        {
            Vector3 three;
            int left;
            bool isMinus;
            switch (kind)
            {
                case 5:
                    var q = new Quaternion(ReadSingleLittleEndian(b.AsSpan(at)), ReadSingleLittleEndian(b.AsSpan(at + 4)), ReadSingleLittleEndian(b.AsSpan(at + 8)), ReadSingleLittleEndian(b.AsSpan(at + 12)));
                    at += 16;
                    return q;
                case 1:
                    const float f40 = 1 / (2047 * 1.41421356f);
                    var v = ReadUInt32LittleEndian(b.AsSpan(at)) | (ulong)b[at + 4] << 32;
                    three = new Vector3((int)(v & 0xFFF) - 2047, (int)(v >> 12 & 0xFFF) - 2047, (int)(v >> 24 & 0xFFF) - 2047) * f40;
                    (left, isMinus) = ((int)(v >> 36 & 3), (v >> 38 & 1) != 0);
                    at += 5;
                    break;
                case 2:
                    const float f48 = 1 / (16383 * 1.41421356f);
                    int x = ReadUInt16LittleEndian(b.AsSpan(at)), y = ReadUInt16LittleEndian(b.AsSpan(at + 2)), z = ReadUInt16LittleEndian(b.AsSpan(at + 4));
                    three = new Vector3((x & 0x7FFF) - 16383, (y & 0x7FFF) - 16383, (z & 0x7FFF) - 16383) * f48;
                    (left, isMinus) = (y >> 14 & 2 | x >> 15 & 1, (z >> 15 & 1) != 0);
                    at += 6;
                    break;
                default:
                    throw new FormatException($"turns packed in way {kind}");
            }

            var rest = MathF.Sqrt(Math.Max(0, 1 - three.LengthSquared()));
            if (isMinus) rest = -rest;
            return left switch { 0 => new Quaternion(rest, three.X, three.Y, three.Z), 1 => new Quaternion(three.X, rest, three.Y, three.Z), 2 => new Quaternion(three.X, three.Y, rest, three.Z), _ => new Quaternion(three.X, three.Y, three.Z, rest) };
        }
    }

    private static Quaternion Unit(Quaternion q) => q.Length() is var l and > 1e-9f ? new Quaternion(q.X / l, q.Y / l, q.Z / l, q.W / l) : Quaternion.Identity;

    /// <summary>A B-spline at one time.</summary>
    private static Vector4 Spline(float[] knots, int degree, Vector4[] points, float time)
    {
        var n = points.Length - 1;
        if (n == 0 || degree == 0) return points[0];
        var x = Math.Clamp(time, knots[degree], knots[n + 1]);
        var span = degree;
        while (span < n && knots[span + 1] <= x) span++;
        Span<Vector4> d = stackalloc Vector4[degree + 1];
        for (var j = 0; j <= degree; j++) d[j] = points[span - degree + j];
        for (var r = 1; r <= degree; r++)
            for (var j = degree; j >= r; j--)
            {
                var i = j + span - degree;
                var w = knots[i + degree + 1 - r] - knots[i];
                d[j] = Vector4.Lerp(d[j - 1], d[j], w > 0 ? (x - knots[i]) / w : 0);
            }

        return d[degree];
    }
}

/// <summary>What one sees of a creature: the corners of its mesh and on which bone each hangs.</summary>
internal sealed class Mesh
{
    public string[] Names { get; }
    public int[] Parents { get; }
    public Matrix4x4[] Rest { get; }

    /// <summary>Where it is while the body rests, the node it hangs on most, and the part of the body it belongs to: the game shows part 4 ("#04#" in its material's name) only where
    /// NpcParam.modelDispMask4 says so; -1: always.</summary>
    public List<(Vector3 At, int Node, int Part)> Corners { get; } = [];

    public Mesh(byte[] b)
    {
        if (!b.AsSpan().StartsWith("FLVER\0"u8)) throw new FormatException("not a FLVER model");
        int data = I32(12), dummies = I32(20), materials = I32(24), bones = I32(28), meshes = I32(32), buffers = I32(36), faces = I32(0x50), layouts = I32(0x54);
        var o = 0x80 + 0x40 * dummies + 0x20 * materials;
        (Names, Parents, Rest) = (new string[bones], new int[bones], new Matrix4x4[bones]);
        var local = new Matrix4x4[bones];
        for (var i = 0; i < bones; i++)
        {
            var p = o + 0x80 * i;
            Names[i] = Bnd4.Text(b, I32(p + 12), true);
            Parents[i] = ReadInt16LittleEndian(b.AsSpan(p + 28));
            Vector3 place = V3(p), turn = V3(p + 16), size = V3(p + 32);
            // turned around x first, then z, then y
            local[i] = Matrix4x4.CreateScale(size) * Matrix4x4.CreateRotationX(turn.X) * Matrix4x4.CreateRotationZ(turn.Z) * Matrix4x4.CreateRotationY(turn.Y) * Matrix4x4.CreateTranslation(place);
        }

        var done = new bool[bones];
        for (var i = 0; i < bones; i++) Put(i, 0);
        o += 0x80 * bones;
        int meshesAt = o, buffersAt = o + 0x30 * meshes + 0x20 * faces, layoutsAt = buffersAt + 0x20 * buffers;
        var parts = Enumerable.Range(0, materials).Select(i => Bnd4.Text(b, I32(0x80 + 0x40 * dummies + 0x20 * i), true) is { Length: > 3 } t && t[0] == '#' && t[3] == '#' && int.TryParse(t.AsSpan(1, 2), out var part) ? part : -1).ToArray();
        for (var m = 0; m < meshes; m++) Read(meshesAt + 0x30 * m);
        return;

        void Put(int i, int deep)
        {
            if (done[i] || deep > bones) return;
            if (Parents[i] is var p && p >= 0 && p < bones)
            {
                Put(p, deep + 1);
                Rest[i] = local[i] * Rest[p];
            }
            else Rest[i] = local[i];
            done[i] = true;
        }

        void Read(int mesh)
        {
            int material = I32(mesh + 4), node = I32(mesh + 16), ownCount = I32(mesh + 20), ownAt = I32(mesh + 28), count = I32(mesh + 40), at = I32(mesh + 44);
            (int At, int Step, int Count)? corners = null;
            (int At, int Step, bool IsWide)? weights = null, nodes = null;
            (int At, int Step)? hangs = null;
            for (var i = 0; i < count; i++) // Nightreign keeps each kind of number in a list of its own
            {
                var buffer = buffersAt + 0x20 * I32(at + 4 * i);
                int layout = I32(buffer + 4), step = I32(buffer + 8), points = I32(buffer + 12), from = I32(buffer + 28) + data;
                int members = I32(layoutsAt + 0x10 * layout), membersAt = I32(layoutsAt + 0x10 * layout + 12);
                for (var j = 0; j < members; j++)
                {
                    int off = I32(membersAt + 0x14 * j + 4), kind = I32(membersAt + 0x14 * j + 8), what = I32(membersAt + 0x14 * j + 12);
                    var isWide = !(kind is 0x10 or 0x11 or 0x13 or 0x17 or 0x2F || step - off < 8); // four small numbers of one byte or of two
                    if (what == 0 && kind is 2 or 3 && corners == null) corners = (from + off, step, points);
                    else if (what == 1) weights = (from + off, step, isWide);
                    else if (what == 2) nodes = (from + off, step, isWide);
                    else if (what == 3 && hangs == null && step - off >= 4) hangs = (from + off, step); // what does not bend says there on which node it hangs
                }
            }

            if (corners is not { Count: >= 3 } c) return;
            int HangsOn(int i) => hangs is { } h ? b[h.At + i * h.Step + 3] : 0;
            var isHung = nodes == null && hangs != null && Enumerable.Range(0, c.Count).Max(HangsOn) is > 0 and var last && last < bones;
            for (var i = 0; i < c.Count; i++)
            {
                var on = node;
                if (nodes is { } n)
                {
                    var most = 0;
                    if (weights is { } w)
                        for (var k = 1; k < 4; k++)
                            if (Small(w.At + i * w.Step, k, w.IsWide, true) > Small(w.At + i * w.Step, most, w.IsWide, true)) most = k;
                    on = Small(n.At + i * n.Step, most, n.IsWide, false);
                    if (ownCount > 0) on = I32(ownAt + 4 * Math.Min(on, ownCount - 1)); // models made by others name their nodes in a list of the mesh
                }
                else if (isHung) on = HangsOn(i);

                Corners.Add((V3(c.At + i * c.Step), on >= 0 && on < bones ? on : node >= 0 && node < bones ? node : 0, material >= 0 && material < parts.Length ? parts[material] : -1));
            }
        }

        int Small(int at, int k, bool isWide, bool isSigned) => !isWide ? b[at + k] : isSigned ? ReadInt16LittleEndian(b.AsSpan(at + 2 * k)) : ReadUInt16LittleEndian(b.AsSpan(at + 2 * k));
        int I32(int at) => ReadInt32LittleEndian(b.AsSpan(at));
        Vector3 V3(int at) => new(ReadSingleLittleEndian(b.AsSpan(at)), ReadSingleLittleEndian(b.AsSpan(at + 4)), ReadSingleLittleEndian(b.AsSpan(at + 8)));
    }
}
