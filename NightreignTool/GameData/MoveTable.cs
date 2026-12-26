using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace NightreignTool.GameData;

/// <summary>
/// What the creatures a player can be have for attacks. The pack has it from the mod's own files (<see cref="PackBuilder"/>): from a creature's animations what each number does, from the script of its mind
/// which it opens with and what it lets follow. A creature that is not in it still has the numbers the game itself says it has.
/// </summary>
public sealed class MoveTable
{
    public const char Blow = 'b', Shot = 's', Grab = 'g', Effect = 'e', Phase = 'p';

    /// <summary>It costs the creature all of its own health: a corpse that explodes. Never within a string, and last of all.</summary>
    public const char End = 'x';

    /// <summary>Numbers from here on are events: entrances and scenes among them, so only those count that the creature's mind asks for.</summary>
    private const int FirstEvent = 20000;

    /// <summary>What its mind never uses comes last, so many to a string.</summary>
    private const int LeftTogether = 3;

    private readonly Dictionary<int, Dictionary<int, char>> _moves = [];
    private readonly Dictionary<int, int[][]> _strings = [];
    private readonly Dictionary<int, int> _minds = [];

    private static readonly OfPack<MoveTable> Opened = new(_ => Read(System.Text.Encoding.UTF8.GetString(Pack.Current.Bytes(PackBuilder.MovesEntry) ?? [])));
    public static MoveTable Current => Opened.Value;

    /// <summary>One line for a thing: M model, number and kind for each; G mind, strings; T thinking row, its mind.</summary>
    public static MoveTable Read(string text)
    {
        var table = new MoveTable();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts[0] == "M") table._moves[int.Parse(parts[1])] = parts.Skip(2).ToDictionary(p => int.Parse(p[..^1]), p => p[^1]);
            else if (parts[0] == "G") table._strings[int.Parse(parts[1])] = parts.Skip(2).Select(p => p.Split('>').Select(int.Parse).ToArray()).ToArray();
            else if (parts[0] == "T") table._minds[int.Parse(parts[1])] = int.Parse(parts[2]);
        }

        return table;
    }

    public IEnumerable<int> Models => _moves.Keys;

    /// <summary>Everything a model can do and what it is; null: the table does not know the model.</summary>
    public IReadOnlyDictionary<int, char>? Of(int model) => _moves.GetValueOrDefault(model);

    /// <summary>Blows that a creature strikes out of a stance (<see cref="Services.SharedCreatures"/> makes them free).</summary>
    public bool HasStanceBlows(int model) => Of(model)?.Keys.Any(n => n is >= 3200 and <= 3204) == true;

    internal int[][] RawStrings(int think) => _minds.TryGetValue(think, out var mind) && _strings.TryGetValue(mind, out var own) ? own : [];

    /// <summary>The strings that a creature's own mind uses, its favourites first. Empty: nobody knows any.</summary>
    public List<int[]> OwnOf(CreatureInfo who)
    {
        if (Of(who.Model) is not { } all) return [];
        // models with the same mind need not have the same moves
        return (_minds.TryGetValue(who.Think, out var mind) && _strings.TryGetValue(mind, out var own) ? own : [])
            .Select(s => s.Where(n => all.TryGetValue(n, out var kind) && kind != End).ToArray()).Where(s => s.Length > 0).ToList();
    }

    /// <summary>The strings of attacks for a creature, its mind's favourites first. Empty: it has none.</summary>
    public List<int[]> For(CreatureInfo who)
    {
        if (Of(who.Model) is not { } all) return [];
        var strings = OwnOf(who);
        var there = strings.SelectMany(s => s).ToHashSet();
        var left = all.Where(m => m.Key < FirstEvent && !there.Contains(m.Key)).OrderBy(m => m.Key).ToList();
        foreach (var kind in new[] { Blow, Shot, Effect }) strings.AddRange(left.Where(m => m.Value == kind).Select(m => m.Key).Chunk(LeftTogether));
        strings.AddRange(left.Where(m => m.Value is Grab or Phase).Select(m => new[] { m.Key }));
        strings.AddRange(left.Where(m => m.Value == End).Select(m => new[] { m.Key }));
        return strings;
    }

    /// <summary>For the player to read, when nobody knows more of a move than its number and kind.</summary>
    public static string NameOf(int number, char kind) => kind is Shot or Grab or Effect or Phase or End ? $"Move {number} ({KindOf(kind)})" : $"Move {number}";

    public static string KindOf(char kind) => kind switch { Shot => "shot", Grab => "grab", Effect => "on itself", Phase => "next phase", End => "its end", _ => "blow" };

    private const float LeapFrom = 1, FlightFrom = 6, WayFrom = 3; // metres

    /// <summary>How a move goes, in a few words: whether it leaves the ground, how far it gets, how long it takes. "": it stays on the spot, and nobody has measured its time.</summary>
    /// <param name="pictures">What the body takes up, every tenth of a second (<see cref="BodyFrames"/>).</param>
    public static string HowItGoes(IReadOnlyList<Extent> pictures)
    {
        if (pictures.Count == 0) return "";
        var (high, far) = (pictures.Max(p => p.Low), pictures.Sum(p => p.Speed) * BodyFrames.Step);
        List<string> words = [];
        if (high >= LeapFrom) words.Add(high >= FlightFrom ? $"flies {high:0} m high" : "leap");
        if (far >= WayFrom) words.Add($"{far:0} m far");
        words.Add($"{pictures.Count * BodyFrames.Step:0.0} s");
        return string.Join(", ", words);
    }
}
