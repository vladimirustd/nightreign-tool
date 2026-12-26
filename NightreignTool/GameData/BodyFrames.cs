using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace NightreignTool.GameData;

/// <summary>The room a body takes up at one moment, in metres, seen from the point where its creature stands: how high it reaches, how low, how far to the side; and how fast that point moves,
/// in metres a second.</summary>
public readonly record struct Extent(float Top, float Low, float Reach, float Speed = 0)
{
    public static Extent operator *(Extent e, float size) => new(e.Top * size, e.Low * size, e.Reach * size, e.Speed);
}

/// <summary>
/// How much room each creature takes up in each of its animations, for the camera. The game's camera follows the point where a creature stands: in a leap that point stays on the ground, and the size a creature
/// has for the game's physics says little about what one sees of it. The pack has it from the models and animations themselves (<see cref="Creatures.MoveReader"/>).
/// </summary>
public sealed class BodyFrames
{
    /// <summary>Seconds from one picture to the next.</summary>
    public const float Step = 0.1f;

    private const int SetShift = 1_000_000; // an animation's number holds that of its set of moves
    private const float Unit = 0.05f, HomeUnit = 0.01f;
    private static readonly byte[] Mark = "NRR1"u8.ToArray();

    /// <summary>One set of moves: what the body takes up while it stands and walks, and in each animation that needs more than that (empty: it does not).</summary>
    public sealed record Set(Extent Home, IReadOnlyDictionary<int, Extent[]> Moves);

    /// <summary>One creature's model.</summary>
    public sealed class Body(IReadOnlyDictionary<int, Set> sets)
    {
        public IReadOnlyDictionary<int, Set> Sets => sets;

        /// <summary>While it stands and walks; a set that is not known looks like the first one.</summary>
        public Extent HomeOf(int set) => (sets.TryGetValue(set, out var own) ? own : sets.TryGetValue(0, out var first) ? first : sets.Values.First()).Home;

        /// <summary>Its files have this animation, by its whole number.</summary>
        public bool Has(int animation) => sets.TryGetValue(animation / SetShift, out var set) && set.Moves.ContainsKey(animation % SetShift);

        /// <summary>A picture for every tenth of a second of a move; empty: it stays within what it takes up while it stands, or the move is not known.</summary>
        /// <param name="animation">With the number of its set. What a set does not have it takes from the first one.</param>
        public Extent[] Move(int animation)
        {
            if (animation < 0) return [];
            foreach (var set in new[] { animation / SetShift, 0 })
                if (sets.TryGetValue(set, out var own) && own.Moves.TryGetValue(animation % SetShift, out var pictures)) return pictures;
            return [];
        }
    }

    private readonly byte[] _file;
    private readonly Dictionary<int, int> _places = [];
    private readonly Dictionary<int, Body> _bodies = [];

    private static readonly OfPack<BodyFrames> Opened = new(_ => Read(Pack.Current.Bytes(PackBuilder.RoomEntry)));
    public static BodyFrames Current => Opened.Value;

    /// <param name="file">null: nobody has been measured.</param>
    public static BodyFrames Read(byte[]? file) => new(file ?? [.. Mark, 0, 0]);

    private BodyFrames(byte[] file)
    {
        _file = file;
        if (!file.AsSpan(0, Mark.Length).SequenceEqual(Mark)) throw new InvalidDataException("the room of the creatures is of another kind");
        var at = Mark.Length;
        for (int left = U16(ref at); left > 0; left--)
        {
            int model = U16(ref at);
            _places[model] = at;
            ReadBody(ref at, false);
        }

        if (at != file.Length) throw new InvalidDataException("the room of the creatures ends elsewhere than it says");
    }

    public IEnumerable<int> Models => _places.Keys;

    /// <summary>null: nobody has measured this model.</summary>
    public Body? Of(int model)
    {
        if (!_places.TryGetValue(model, out var at)) return null;
        lock (_bodies)
        {
            if (!_bodies.TryGetValue(model, out var body)) _bodies[model] = body = ReadBody(ref at, true)!;
            return body;
        }
    }

    /// <param name="keeps">false: only goes past it.</param>
    private Body? ReadBody(ref int at, bool keeps)
    {
        var sets = new Dictionary<int, Set>();
        for (int left = _file[at++]; left > 0; left--)
        {
            int set = _file[at++];
            var home = new Extent(I16(ref at) * HomeUnit, I16(ref at) * HomeUnit, I16(ref at) * HomeUnit);
            var moves = new Dictionary<int, Extent[]>();
            for (int more = U16(ref at); more > 0; more--)
            {
                var number = BinaryPrimitives.ReadInt32LittleEndian(_file.AsSpan(at));
                int count = _file[at + 4];
                at += 5;
                if (keeps) moves[number] = count == 0 ? [] : Pictures(at, count);
                at += 7 * count;
            }

            if (keeps) sets[set] = new Set(home, moves);
        }

        return keeps ? new Body(sets) : null;
    }

    /// <summary>Three rows of numbers, each as the steps from one to the next, and the speeds.</summary>
    private Extent[] Pictures(int at, int count)
    {
        var rows = new float[3][];
        for (var r = 0; r < 3; r++)
        {
            rows[r] = new float[count];
            for (int i = 0, now = 0; i < count; i++) rows[r][i] = (now += I16(ref at)) * Unit;
        }

        return Enumerable.Range(0, count).Select(i => new Extent(rows[0][i], rows[1][i], rows[2][i], _file[at + i])).ToArray();
    }

    /// <summary>models (u16); each: model (u16), sets (u8); each: set (u8), home (3 x i16 in cm: top, bottom, reach while it stands and walks), animations (u16); each: its number without the set (i32), how many
    /// pictures (u8), and for each row of top, bottom and reach the steps (i16, 5 cm), then the speeds (u8, metres a second).</summary>
    public static byte[] Write(IReadOnlyDictionary<int, Body> bodies)
    {
        using var all = new MemoryStream();
        using var to = new BinaryWriter(all);
        to.Write(Mark);
        to.Write((ushort)bodies.Count);
        foreach (var (model, body) in bodies.OrderBy(b => b.Key))
        {
            to.Write((ushort)model);
            to.Write((byte)body.Sets.Count);
            foreach (var (set, own) in body.Sets.OrderBy(s => s.Key))
            {
                to.Write((byte)set);
                foreach (var x in new[] { own.Home.Top, own.Home.Low, own.Home.Reach }) to.Write(Whole(x, HomeUnit));
                to.Write((ushort)own.Moves.Count);
                foreach (var (number, pictures) in own.Moves.OrderBy(m => m.Key))
                {
                    var count = Math.Min(pictures.Length, byte.MaxValue);
                    to.Write(number);
                    to.Write((byte)count);
                    foreach (var row in new Func<Extent, float>[] { p => p.Top, p => p.Low, p => p.Reach })
                        for (int i = 0, now = 0; i < count; i++)
                        {
                            int next = Whole(row(pictures[i]), Unit);
                            to.Write((short)(next - now));
                            now = next;
                        }

                    for (var i = 0; i < count; i++) to.Write((byte)Math.Clamp(pictures[i].Speed, 0, byte.MaxValue));
                }
            }
        }

        to.Flush();
        return all.ToArray();

        static short Whole(float x, float unit) => (short)Math.Clamp(MathF.Round(x / unit), -16000, 16000);
    }

    private int U16(ref int at) => BinaryPrimitives.ReadUInt16LittleEndian(_file.AsSpan((at += 2) - 2));
    private int I16(ref int at) => BinaryPrimitives.ReadInt16LittleEndian(_file.AsSpan((at += 2) - 2));
}
