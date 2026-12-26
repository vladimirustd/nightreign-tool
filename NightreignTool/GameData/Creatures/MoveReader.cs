using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace NightreignTool.GameData.Creatures;

/// <summary>What one model's own files say: which of its numbers do something, which marks lie in them for its mind, which judges their blows have, and how much room it takes up in each.</summary>
public sealed class ModelMoves
{
    /// <summary>Number, and what it is (<see cref="MoveTable"/>).</summary>
    public Dictionary<int, char> Kinds { get; init; } = [];

    /// <summary>Number -> the effects in it, in the order of time.</summary>
    public Dictionary<int, int[]> Marks { get; init; } = [];

    /// <summary>An animation's whole number -> the judges of its blows, shots and grabs.</summary>
    public Dictionary<int, int[]> Judges { get; init; } = [];

    /// <summary>null: nobody could measure it.</summary>
    public BodyFrames.Body? Room { get; set; }

    /// <summary>The same for the same animations with the same blows in them, whatever mod they come from.</summary>
    public string Signature { get; init; } = "";
}

/// <summary>Reads a model's files. Some seconds of work for a large one: never on the window's thread.</summary>
public sealed class MoveReader(GameFiles files, FightData fight)
{
    private const int Set = 1_000_000, Divisions = 10;
    private const int Dead = 12; // the state that an event of kind 0 sets: it ends the creature
    private const string Order = "pgbse"; // what one number is in several sets: the first of these

    /// <summary>Models without animations of their own whose base is not the next lower round number.</summary>
    private static readonly Dictionary<int, int> Parents = new() { [3020] = 3000, [4250] = 4240, [9509] = 9508, [1021] = 1020, [2041] = 2040 };

    // Seen in the game with the game's own numbers: these never begin, for their state has no clip in the creature's behaviour file or the game does not begin them ...
    private static readonly Dictionary<int, int[]> Silent = new()
    {
        [2031] = [3010], [2110] = [3040, 3041], [2120] = [20005], [4140] = [20005], [4300] = [3500], [4384] = [3013, 3015, 3031], [5130] = [3027, 3028, 20000, 20001, 20002, 20003, 20004, 20022], [5300] = [3022, 3039, 20022, 20027], [5450] = [3501, 3502],
        [6001] = [3501, 3502, 3503], [6010] = [3501, 3502], [6050] = [3501, 3502], [6060] = [3501, 3502], [7600] = [3000, 3001, 3024, 3027]
    };

    // ... and nobody gets out of these: the crabs' hold, the scarabs' and the crystal lizard's way of vanishing
    private static readonly Dictionary<int, int[]> Traps = new() { [2271] = [3011], [2278] = [20005], [2279] = [20006], [4190] = [3000, 3003], [4191] = [3000, 3003], [8360] = [3000, 3001] };

    /// <summary>A model's animations, and the files that play them.</summary>
    private sealed record Book(Dictionary<int, TaeAnimation> Animations, Dictionary<string, byte[]> Clips, byte[]? Skeleton);

    private Book Open(int model)
    {
        var animations = new Dictionary<int, TaeAnimation>();
        var clips = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        byte[]? skeleton = null;
        foreach (var part in Enumerable.Range(-1, Divisions + 1))
        {
            if (files.Read($"chr/c{model:D4}{(part < 0 ? "" : $"_div{part:D2}")}.anibnd.dcx") is not { } file) continue;
            foreach (var (name, data) in Bnd4.Read(file))
                if (name.EndsWith(".tae", StringComparison.OrdinalIgnoreCase))
                    foreach (var a in Tae.Read(data)) animations[a.Id] = a;
                else if (name.Equals("skeleton.hkx", StringComparison.OrdinalIgnoreCase)) skeleton = data;
                else if (name.StartsWith('a') && name.EndsWith(".hkx", StringComparison.OrdinalIgnoreCase)) clips[name[..^4].ToLowerInvariant()] = data;
        }

        return new Book(animations, clips, skeleton);
    }

    /// <summary>The model itself, then the one it is made from.</summary>
    private static IEnumerable<int> Line(int model) => new[] { model, model / 10 * 10, Parents.GetValueOrDefault(model, model) }.Distinct();

    /// <param name="sets">The sets of moves that creatures of this model come with.</param>
    /// <param name="parts">The parts of its body that are shown.</param>
    /// <param name="measures">false: without the room it takes up.</param>
    public ModelMoves Read(int model, IReadOnlySet<int> sets, IReadOnlySet<int> parts, bool measures = true)
    {
        var books = Line(model).Select(Open).ToList();
        var animations = books.Select(b => b.Animations).FirstOrDefault(a => a.Count > 0) ?? [];
        var there = books.SelectMany(b => b.Clips.Keys).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var moves = new ModelMoves { Kinds = KindsOf(model, animations, there, sets), Signature = SignatureOf(books) };
        foreach (var (id, a) in animations)
            foreach (var e in a.Events.Where(e => e.Type is 66 or 67).OrderBy(e => e.Start))
                if (!moves.Marks.TryGetValue(id % Set, out var marks)) moves.Marks[id % Set] = [e.First];
                else if (!marks.Contains(e.First)) moves.Marks[id % Set] = [.. marks, e.First];
        foreach (var id in animations.Keys)
            if (JudgesOf(animations, id, 0) is { Length: > 0 } judges) moves.Judges[id] = judges;
        if (measures && files.Read($"chr/c{model:D4}.chrbnd.dcx") is { } body && Bnd4.Read(body).FirstOrDefault(f => f.Key.EndsWith(".flver", StringComparison.OrdinalIgnoreCase)).Value is { } mesh)
            moves.Room = new RoomMeter(new Mesh(mesh), parts).Measure(books.Where(b => b.Skeleton != null && b.Clips.Count > 0).Select(b => (Skeleton.Read(b.Skeleton!), b.Clips, ClipsOf(b))).Where(b => b.Item1 != null)!);
        return moves;
    }

    private Dictionary<int, char> KindsOf(int model, Dictionary<int, TaeAnimation> all, HashSet<string> there, IReadOnlySet<int> sets)
    {
        var (kinds, last) = (new Dictionary<int, char>(), new HashSet<int>());
        foreach (var (id, a) in all)
        {
            int move = id % Set, file = Source(id, 0);
            if (Silent.GetValueOrDefault(model)?.Contains(move) == true || Traps.GetValueOrDefault(model)?.Contains(move) == true) continue;
            if (id >= 10 * Set || a.Events.Length == 0 || !IsMove(move)) continue;
            if (!there.Contains(ClipName(file)) && !there.Contains(a.Name.Split('.')[0])) continue; // a hole in the mod's data
            if (KindOf(a.Events) is not { } kind) continue;
            if (sets.Contains(id / Set) && a.Events.Any(e => e.Type is 66 or 67 && fight.Ends.Contains(e.First))) last.Add(move);
            if (!kinds.TryGetValue(move, out var was) || Order.IndexOf(kind) < Order.IndexOf(was)) kinds[move] = kind;
        }

        foreach (var move in last) kinds[move] = MoveTable.End;
        return kinds;

        int Source(int id, int deep) => all.TryGetValue(id, out var a) && a.Source >= 0 && a.Source != id && deep < 7 ? Source(a.Source, deep + 1) : id;
        static bool IsMove(int n) => n is >= 3000 and <= 3104 or 3110 or >= 3200 and <= 3204 or >= 3500 and <= 3504 or 1500 or 1600 or >= 20000 and <= 20059;
    }

    private static string SignatureOf(List<Book> books)
    {
        var text = new System.Text.StringBuilder();
        foreach (var book in books)
        {
            foreach (var a in book.Animations.Values.Where(a => a.Id % Set is >= 3000 and < 3600 or >= 20000 and < 20060).OrderBy(a => a.Id))
                text.Append($"{a.Id} {a.Source} ").AppendJoin(' ', a.Events.Where(e => e.Type is 1 or 2 or 5 or 304).Select(e => $"{e.Type}:{e.Start:0.00}:{e.Judge}")).Append('\n');
            foreach (var clip in book.Clips.OrderBy(c => c.Key, StringComparer.Ordinal)) text.Append($"{clip.Key} {clip.Value.Length}\n");
        }

        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text.ToString())))[..10].ToLowerInvariant();
    }

    private static string ClipName(int id) => $"a{id / Set:D3}_{id % Set:D6}";

    private char? KindOf(TaeEvent[] events)
    {
        if (events.Any(e => e.Type == 0 && e.First == Dead)) return null;
        var effects = events.Where(e => e.Type is 66 or 67).Select(e => e.First).ToList();
        bool Has(params int[] types) => events.Any(e => types.Contains(e.Type));
        if (effects.Any(fight.Shifts.ContainsKey)) return MoveTable.Phase;
        if (Has(304)) return MoveTable.Grab;
        if (Has(1)) return MoveTable.Blow;
        if (Has(2, 5)) return MoveTable.Shot;
        return effects.Any(fight.Doing.Contains) && Has(96, 112, 128, 129) ? MoveTable.Effect : null;
    }

    /// <summary>One without events of its own takes those of the one it is made from.</summary>
    private static int[] JudgesOf(Dictionary<int, TaeAnimation> all, int id, int deep)
    {
        if (!all.TryGetValue(id, out var a)) return [];
        var own = a.Events.Where(e => e.Type is 1 or 2 or 5 or 304).OrderBy(e => e.Start).Select(e => e.Judge).Distinct().ToArray();
        return own.Length > 0 || a.Source < 0 || a.Source == id || deep > 6 ? own : JudgesOf(all, a.Source, deep + 1);
    }

    /// <summary>For each number of a book the file that plays it.</summary>
    private static Dictionary<int, string> ClipsOf(Book book)
    {
        var all = new Dictionary<int, string>();
        foreach (var id in book.Animations.Keys)
        {
            var at = id;
            for (var deep = 0; deep < 8 && File(at) == null && book.Animations.TryGetValue(at, out var a) && a.Source >= 0 && book.Animations.ContainsKey(a.Source); deep++) at = a.Source;
            if (File(at) is { } file) all[id] = file;
        }

        return all;

        string? File(int id) => new[] { ClipName(id), book.Animations.TryGetValue(id, out var a) ? a.Name.Split('.')[0].ToLowerInvariant() : "" }.FirstOrDefault(n => n != "" && book.Clips.ContainsKey(n));
    }

    /// <summary>How hard each move hits, for a creature of this variation: the first of its sets of moves that has a blow for it counts.</summary>
    public static Dictionary<int, int> DamageOf(ModelMoves moves, CreatureInfo who, FightData fight)
    {
        var all = new Dictionary<int, int>();
        if (!fight.Damage.TryGetValue(who.Variation, out var damage)) return all;
        foreach (var move in moves.Kinds.Keys)
            foreach (var set in who.Sets.Concat(Enumerable.Range(0, 10)))
            {
                if (!moves.Judges.TryGetValue(set * Set + move, out var judges) || judges.Where(damage.ContainsKey).ToList() is not { Count: > 0 } hits) continue;
                if (hits.Max(j => damage[j]) is var hard and > 0) all[move] = hard;
                break;
            }

        return all;
    }
}

/// <summary>
/// Puts a creature's mesh through its animations and writes down every tenth of a second how high it reaches, how low, how far from the point where it stands, and how fast that point moves. Of the corners
/// the outermost few in a hundred do not count: a blade's tip or a trailing cloak need not be in the picture.
/// </summary>
internal sealed class RoomMeter
{
    private const int Points = 900, Set = 1_000_000, MostPictures = 250;
    private const float Slow = 6; // metres a second: no camera falls behind that

    private readonly Mesh _mesh;
    private readonly List<(Vector3 At, int Node)> _corners;

    public RoomMeter(Mesh mesh, IReadOnlySet<int> parts)
    {
        _mesh = mesh;
        var shown = mesh.Corners.Where(c => c.Part < 0 || parts.Contains(c.Part)).ToList();
        if (shown.Count <= 50) shown = mesh.Corners;
        var some = shown.ToArray();
        new Random(1).Shuffle(some); // the same ones every time
        _corners = [.. some.Take(Points).Select(c => (c.At, c.Node))];
    }

    private readonly record struct Picture(float Top, float Low, float Reach, float Speed);

    public BodyFrames.Body? Measure(IEnumerable<(Skeleton Bones, Dictionary<string, byte[]> Clips, Dictionary<int, string> Files)> books)
    {
        if (_corners.Count == 0) return null;
        var all = new Dictionary<int, Picture[]>();
        foreach (var (bones, clips, names) in books) // its own, then what it has from the model it is made from
        {
            var index = new Dictionary<string, int>();
            for (var i = 0; i < bones.Names.Length; i++) index.TryAdd(bones.Names[i], i);
            var on = _corners.Select(c => (Bone: BoneOf(c.Node, index), c.At, c.Node)).Where(c => c.Bone.Bone >= 0).Select(c => (c.Bone.Bone, Local: Matrix4x4.Invert(_mesh.Rest[c.Bone.Node], out var back) ? Vector3.Transform(c.At, back) : c.At)).ToArray();
            if (on.Length < 20) continue;
            var needed = new HashSet<int>();
            foreach (var bone in on.Select(o => o.Bone).Distinct())
                for (var i = bone; i >= 0 && needed.Add(i); i = bones.Parents[i]) { }
            int[] order = [.. needed.Order()]; // parents stand before their children
            var seen = new Dictionary<string, Picture[]?>();
            foreach (var (id, file) in names.Where(n => IsWanted(n.Key % Set) && n.Key < 100 * Set && !all.ContainsKey(n.Key)).OrderBy(n => n.Key))
            {
                if (!seen.TryGetValue(file, out var pictures)) seen[file] = pictures = Through(clips[file], bones, order, on);
                if (pictures != null) all[id] = pictures;
            }
        }

        if (all.Count == 0) // it rests
        {
            float[] high = [.. _corners.Select(c => c.At.Y)], far = [.. _corners.Select(c => MathF.Sqrt(c.At.X * c.At.X + c.At.Z * c.At.Z))];
            all[0] = [new Picture(Share(high, 97), Share(high, 3), Share(far, 94), 0)];
        }

        return new BodyFrames.Body(all.GroupBy(a => a.Key / Set).ToDictionary(s => s.Key, s => SetOf(s.ToDictionary(a => a.Key % Set, a => a.Value), all)));
    }

    /// <summary>A mesh may have nodes that the skeleton lacks: the next one above that it has.</summary>
    private (int Bone, int Node) BoneOf(int node, Dictionary<string, int> index)
    {
        for (var deep = 0; node >= 0 && node < _mesh.Names.Length && deep < 200; node = _mesh.Parents[node], deep++)
            if (index.TryGetValue(_mesh.Names[node], out var bone)) return (bone, node);
        return (-1, 0);
    }

    private static Picture[]? Through(byte[] file, Skeleton bones, int[] order, (int Bone, Vector3 Local)[] corners)
    {
        try
        {
            var clip = new Clip(file);
            var count = Math.Clamp((int)MathF.Ceiling(clip.Length / BodyFrames.Step) + 1, 2, MostPictures);
            var times = Enumerable.Range(0, count).Select(i => Math.Min(i * BodyFrames.Step, clip.Length)).ToArray();
            var tracks = clip.At(times);
            var track = new int[bones.Parents.Length];
            Array.Fill(track, -1);
            for (var t = 0; t < clip.Bones.Length; t++)
                if (clip.Bones[t] is var b and >= 0 && b < track.Length) track[b] = t;
            var pictures = new Picture[count];
            var world = new Matrix4x4[bones.Parents.Length];
            float[] high = new float[corners.Length], far = new float[corners.Length];
            for (var i = 0; i < count; i++)
            {
                foreach (var b in order)
                {
                    var own = (track[b] >= 0 ? tracks[i][track[b]] : bones.Rest[b]).Matrix;
                    world[b] = bones.Parents[b] < 0 ? own : own * world[bones.Parents[b]];
                }

                for (var c = 0; c < corners.Length; c++)
                {
                    var at = Vector3.Transform(corners[c].Local, world[corners[c].Bone]);
                    if (!float.IsFinite(at.X + at.Y + at.Z) || MathF.Abs(at.Y) > 300) return null; // it flies apart
                    (high[c], far[c]) = (at.Y, MathF.Sqrt(at.X * at.X + at.Z * at.Z));
                }

                var next = Math.Min(i, count - 2);
                pictures[i] = new Picture(Share(high, 97), Share(high, 3), Share(far, 94), Vector3.Distance(clip.Way(times[next + 1]).Place, clip.Way(times[next]).Place) / BodyFrames.Step);
            }

            return pictures;
        }
        catch (Exception e) when (e is FormatException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>What so many in a hundred stay below.</summary>
    private static float Share(IEnumerable<float> values, float percent)
    {
        var sorted = values.ToArray();
        Array.Sort(sorted);
        var at = percent / 100 * (sorted.Length - 1);
        var below = (int)at;
        return below + 1 < sorted.Length ? sorted[below] + (sorted[below + 1] - sorted[below]) * (at - below) : sorted[^1];
    }

    private static bool IsWanted(int n) => n is < 100 or >= 1500 and <= 1600 or >= 2000 and < 2500 or >= 3000 and <= 3700 or >= 6000 and < 6100 or >= 20000 and < 20060;
    private static bool IsHome(int n) => n is < 100 or >= 2000 and < 2050;

    private static BodyFrames.Set SetOf(Dictionary<int, Picture[]> mine, Dictionary<int, Picture[]> all)
    {
        var home = mine.Where(m => IsHome(m.Key)).Select(m => m.Value).ToList();
        if (home.Count == 0) home = [.. all.Where(m => IsHome(m.Key % Set)).Select(m => m.Value)];
        if (home.Count == 0) home = [.. mine.Values];
        var h = home.SelectMany(p => p).ToList();
        float top = Share(h.Select(p => p.Top), 90), low = Share(h.Select(p => p.Low), 10), reach = Share(h.Select(p => p.Reach), 80), room = 0.06f * (top - low);
        return new BodyFrames.Set(new Extent(top, low, reach), mine.ToDictionary(m => m.Key, m =>
            m.Value.Max(p => p.Top) <= top + room && m.Value.Min(p => p.Low) >= low - room && m.Value.Max(p => p.Reach) <= reach * 1.1f && m.Value.Max(p => p.Speed) <= Slow
                ? [] : m.Value.Select(p => new Extent(p.Top, p.Low, p.Reach, MathF.Round(p.Speed))).ToArray()));
    }
}
