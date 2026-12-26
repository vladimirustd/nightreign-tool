using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NightreignTool.GameData.Creatures;

namespace NightreignTool.GameData;

/// <summary>What each creature can do, for who wants to be it: its moves, the strings its mind makes of them, how hard they hit and how much room they take, all of it from its own files.</summary>
public sealed partial class PackBuilder
{
    public const string MovesEntry = "moves.txt", BlowsEntry = "blows.txt", RoomEntry = "room.bin", MarksEntry = "marks.txt";

    private sealed record Fighters(Dictionary<int, ModelMoves> Models, List<CreatureInfo> Who);

    private Fighters ReadMoves(ModData data)
    {
        var who = data.Creatures.Where(c => c.Model > 0 && c.Chara <= 0).ToList();
        var reader = new MoveReader(_files, data.Fight);
        var models = who.GroupBy(c => c.Model).ToList();
        var read = new ConcurrentDictionary<int, ModelMoves>();
        var done = 0;
        Parallel.ForEach(models, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 3), CancellationToken = cancel }, model =>
        {
            var parts = Enumerable.Range(0, 32).Where(b => model.Any(c => (c.Parts >> b & 1) != 0)).ToHashSet();
            read[model.Key] = Try($"chr/c{model.Key:D4}.anibnd.dcx", () => reader.Read(model.Key, model.SelectMany(c => c.Sets).ToHashSet(), parts)) ?? new ModelMoves();
            if (Interlocked.Increment(ref done) % 20 == 0) Step(0.55 + 0.35 * done / models.Count, $"Watching how the creatures move ({done} of {models.Count})");
        });
        return new Fighters(read.ToDictionary(), who);
    }

    /// <summary>The strings of each mind, by its number.</summary>
    private Dictionary<int, List<int[]>> ReadMinds(Fighters f)
    {
        var minds = new Dictionary<int, List<int[]>>();
        foreach (var goal in f.Who.Where(c => c.Goal > 0).GroupBy(c => c.Goal))
        {
            var name = $"{goal.Key:D6}_battle";
            var script = Try($"script/{name}.luabnd.dcx", () => _files.Read($"script/{name}.luabnd.dcx") is { } file && Bnd4.Read(file).TryGetValue(name + ".lua", out var lua) ? MindScript.Read(lua) : null);
            if (script == null) continue; // its moves are dealt as they are numbered
            var (kinds, marks) = (new Dictionary<int, char>(), new Dictionary<int, List<int>>());
            foreach (var model in goal.Select(c => c.Model).Distinct().Order())
            {
                foreach (var (move, kind) in f.Models[model].Kinds) kinds[move] = kind;
                foreach (var (move, own) in f.Models[model].Marks)
                {
                    if (!marks.TryGetValue(move, out var all)) marks[move] = all = [];
                    all.AddRange(own.Where(m => !all.Contains(m)));
                }
            }

            minds[goal.Key] = script.Strings(kinds, marks);
        }

        return minds;
    }

    private void Moves(ModData data, ZipArchive zip)
    {
        var f = ReadMoves(data);
        var minds = ReadMinds(f);
        var text = new StringBuilder();
        foreach (var (model, moves) in f.Models.OrderBy(m => m.Key)) text.Append($"M {model} ").AppendJoin(' ', moves.Kinds.OrderBy(k => k.Key).Select(k => $"{k.Key}{k.Value}")).Append('\n');
        foreach (var (goal, strings) in minds.OrderBy(m => m.Key)) text.Append($"G {goal} ").AppendJoin(' ', strings.Select(s => string.Join('>', s))).Append('\n');
        foreach (var c in f.Who.DistinctBy(c => c.Think).Where(c => c.Goal > 0)) text.Append($"T {c.Think} {c.Goal}\n");
        Write(MovesEntry, Encoding.UTF8.GetBytes(text.ToString()));

        text.Clear();
        var number = 0;
        foreach (var same in f.Who.GroupBy(c => (c.Variation, c.Model, Sets: string.Join(',', c.Sets))))
        {
            var hard = MoveReader.DamageOf(f.Models[same.Key.Model], same.First(), data.Fight);
            var used = same.SelectMany(c => minds.GetValueOrDefault(c.Goal) ?? []).SelectMany(s => s).ToHashSet();
            var own = hard.Where(h => used.Contains(h.Key)).Select(h => h.Value).ToList();
            if (own.Count == 0) own = [.. hard.Values];
            own.Sort();
            var typical = own.Count == 0 ? 0 : (int)Math.Round((own[(own.Count - 1) / 2] + own[own.Count / 2]) / 2.0);
            text.Append($"V {number} {typical} ").AppendJoin(' ', hard.OrderBy(h => h.Key).Select(h => $"{h.Key}:{h.Value}")).Append('\n').Append($"N {number++} ").AppendJoin(' ', same.Select(c => c.Npc)).Append('\n');
        }

        Write(BlowsEntry, Encoding.UTF8.GetBytes(text.ToString()));
        Write(MarksEntry, Encoding.UTF8.GetBytes(string.Join('\n', f.Models.OrderBy(m => m.Key).Select(m => $"{m.Key} {m.Value.Signature}"))));
        Write(RoomEntry, BodyFrames.Write(f.Models.Where(m => m.Value.Room != null).ToDictionary(m => m.Key, m => m.Value.Room!)));

        void Write(string name, byte[] bytes)
        {
            using var entry = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
            entry.Write(bytes);
        }
    }
}
