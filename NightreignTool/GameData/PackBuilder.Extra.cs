using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using static System.Buffers.Binary.BinaryPrimitives;

namespace NightreignTool.GameData;

/// <summary>The parts of the pack beyond what a run hands out: relics to make, creatures to put into the world, and what the mod
/// carries but never gives.</summary>
public sealed partial class PackBuilder
{
    public const string NoName = "Unfinished: it has no name in the game yet", Labeled = "Unfinished: its authors marked it as unused", NoSource = "No drop, chest or shop gives it";

    /// <summary>The authors' note where a model is still missing: held in the hand it makes the game wait for ever.</summary>
    private const string NoModel = "Model Reminder";

    [GeneratedRegex(@"\bunused\b|\bremoved\b|\bplaceholder\b", RegexOptions.IgnoreCase)] private static partial Regex UnusedWord();
    [GeneratedRegex(@"^(\s*\[(?<tag>[^\]]*)\])+\s*")] private static partial Regex Tags();

    /// <summary>The authors' own name of a row without its marks; "" when there is none, or when a mark says it is something else.</summary>
    private string Label(string table, int id, params string[] notThese)
    {
        if (!_labels.TryGetValue(table, out var rows)) return "";
        var row = rows.GetValueOrDefault(id, "");
        var plain = UnusedWord().Replace(row, "").Replace("()", "").Trim();
        var tags = Tags().Match(plain);
        if (tags.Success && notThese.Any(n => tags.Value.Contains(n, StringComparison.OrdinalIgnoreCase))) return "";
        return tags.Success ? plain[tags.Length..].Trim() : plain;
    }

    /// <summary>What a run hands out; the other goods belong to the Roundtable and the save.</summary>
    private static readonly string[] InRuns = ["Flask Tears", "Pots & Jars", "Throwables", "Perfumes", "Greases", "Consumables", "Summons & Calls"];

    #region Relics

    private void Relics(ModData data)
    {
        var a = Table("EquipParamAntique");
        string[] fields = ["attachEffectTableId_1", "attachEffectTableId_2", "attachEffectTableId_3", "attachEffectTableId_curse1", "attachEffectTableId_curse2", "attachEffectTableId_curse3"];
        foreach (var id in a.Ids)
        {
            var name = Text("AntiqueName", id);
            var pools = fields.Select(f => a.Int(id, f)).ToArray();
            if (name == "") continue;
            Item(a.Int(id, "iconId"));
            data.Relics.Add(new RelicInfo { Id = id, Name = name, Icon = a.Int(id, "iconId"), Color = a.Int(id, "relicColor"), Deep = a.Int(id, "isDeepRelic") == 1, Pools = pools });
        }

        var wanted = data.Relics.SelectMany(r => r.Pools).Where(p => p > 0).ToHashSet();
        var table = Table("AttachEffectTableParam");
        foreach (var pool in table.Table.All.Where(r => wanted.Contains(r.Id)).GroupBy(r => r.Id))
            data.RelicPools[pool.Key] = pool.SelectMany(r => new[] { table.IntAt(r.At, "attachEffectId"), Weight(r.At) }).ToArray();

        var v = Table("AntiqueStandParam");
        foreach (var id in v.Ids)
        {
            var name = Text("GoodsName", v.Int(id, "goodsId"));
            if (name == "") name = $"Vessel {id}";
            data.Vessels.Add(new VesselInfo
            {
                Id = id, Name = name, Hero = v.Int(id, "heroType"),
                Slots = new[] { "relicSlot1", "relicSlot2", "relicSlot3", "deepRelicSlot1", "deepRelicSlot2", "deepRelicSlot3" }.Select(f => v.Int(id, f)).ToArray()
            });
        }

        // the DLC's weight counts where it is set; -1 means the plain one
        int Weight(int at) => table.IntAt(at, "chanceWeight_dlc") is var w and >= 0 ? w : table.IntAt(at, "chanceWeight");
    }

    #endregion

    #region Creatures

    public const string People = "Nightfarers and people", Bosses = "Bosses", Enemies = "Enemies", NeverPlaced = "Never placed on a map";
    private const int BossTeam = 7, FirstCreature = 2000, Immortal = 1_000_000, LeastBoss = 300; // the game's own models below it are objects and markers; those a mod brings are its own people

    [GeneratedRegex(@"\bboss\b|\(NB\d\)|sovereign|nightlord", RegexOptions.IgnoreCase)] private static partial Regex BossWord();
    [GeneratedRegex(@"\s+team \d+", RegexOptions.IgnoreCase)] private static partial Regex OtherTeam();

    /// <summary>Every kind of creature: as the maps place them, and then the ones that have stats and a model but stand on no map.</summary>
    private void Creatures(ModData data)
    {
        var npc = Table("NpcParam");
        var think = Table("NpcThinkParam");
        var placed = new Dictionary<int, Dictionary<(int Model, int Think, int Chara), int>>();
        var bars = new Dictionary<int, List<string>>();
        var arenas = new Dictionary<int, string>(); // whose arena somebody stands in
        var stands = new Dictionary<int, List<Msb.Placed>>(); // map number -> who stands there
        foreach (var map in _files.Layouts())
        {
            var layout = $"map/mapstudio/{map}.msb.dcx";
            var there = Try(layout, () => _files.Read(layout) is { } file ? Msb.Enemies(file).Where(e => npc.Has(e.Npc)).ToList() : null) ?? [];
            if (map.EndsWith("_00_00", StringComparison.Ordinal)) stands[int.Parse(map[1..3]) * 100 + int.Parse(map[4..6])] = there;
            data.Entities.UnionWith(there.SelectMany(e => e.Ids).Where(Entity.All.Contains));
            foreach (var e in there)
            {
                if (!placed.TryGetValue(e.Npc, out var ways)) placed[e.Npc] = ways = [];
                ways[(e.Model, e.Think, e.Chara)] = ways.GetValueOrDefault((e.Model, e.Think, e.Chara)) + 1;
                if (Arena().Match(data.Map.PlaceNames.GetValueOrDefault(int.Parse(map[1..3]) * 100 + int.Parse(map[4..6]), "")) is { Success: true } arena) arenas.TryAdd(e.Npc, arena.Groups[1].Value);
            }

            Try($"event/{map}.emevd.dcx", () => { Bars(map, there, bars); return true; });
        }

        var titles = bars.ToDictionary(b => b.Key, b => b.Value.GroupBy(t => t).OrderByDescending(t => t.Count()).Select(t => t.Key).ToList());
        // some have no other name: the Gaping Dragon, the Nameless King. Who fights beside such a boss under his name is told apart by the model
        foreach (var (id, own) in titles.OrderByDescending(t => npc.Int(t.Key, "hp")).ToList())
            data.EnemyNames.TryAdd(id, data.EnemyNames.Any(e => e.Value == own[0] && e.Key / 10000 != id / 10000) ? $"{own[0]} (c{id / 10000:D4})" : own[0]);
        NameModels(data);
        PartsOfBosses(data, stands, titles);

        var bodies = placed.Values.SelectMany(w => w.Keys).Select(w => w.Model).Concat(npc.Ids.Where(IsCreature).Select(i => i / 10000)).Where(m => m > 0).Distinct().Where(m => _files.Has(ModelFile(m)))
            .AsParallel().WithDegreeOfParallelism(Math.Max(1, Environment.ProcessorCount / 2)).WithCancellation(cancel).Select(m => (Model: m, Body: Try(ModelFile(m), () => BodyOf(m)))).Where(b => b.Body != null).ToDictionary(b => b.Model, b => b.Body!);
        foreach (var (id, ways) in placed)
        {
            // the way with a mind that exists comes first: some copies only stand there for a scene
            var best = ways.OrderByDescending(w => think.Has(w.Key.Think) && w.Key.Think > 1).ThenByDescending(w => w.Value).First().Key;
            if (best.Model == 0 && best.Chara <= 0) continue;
            Add(id, best.Model, think.Has(best.Think) && best.Think > 1 ? best.Think : Mind(id), best.Chara, best.Model == 0 ? People : npc.Int(id, "teamType") == BossTeam || titles.ContainsKey(id) && npc.Int(id, "hp") >= LeastBoss || BossWord().IsMatch(data.EnemyNames.GetValueOrDefault(id, "")) ? Bosses : Enemies);
        }

        // unfinished or left over: one of each name and model
        var seen = data.Creatures.Select(c => (c.Model, c.Name)).ToHashSet();
        var models = data.Creatures.Select(c => c.Model).ToHashSet();
        foreach (var id in npc.Ids.Where(i => IsCreature(i) && !placed.ContainsKey(i)))
        {
            var model = id / 10000;
            var name = data.EnemyNames.GetValueOrDefault(id, "");
            if (OtherTeam().IsMatch(name) || !seen.Add((model, name)) || models.Contains(model) && !UnusedWord().IsMatch(name)) continue;
            Add(id, model, Mind(id), -1, NeverPlaced);
        }

        data.Creatures = [.. data.Creatures.OrderBy(c => c.Name).ThenBy(c => c.Npc)];
        // the second names: never one by which somebody else goes, for in an evergaol one number stands for whoever is the prisoner there
        foreach (var c in data.Creatures)
            c.Title = string.Join(" / ", titles.GetValueOrDefault(c.Npc, []).Where(t => !c.Name.Contains(t, StringComparison.OrdinalIgnoreCase) && !data.Creatures.Any(o => o.Npc != c.Npc && o.Name.StartsWith(t, StringComparison.OrdinalIgnoreCase))).Take(2));
        var fragile = data.Creatures.Select(c => c.Model).Where(m => m > 0).Distinct().AsParallel().WithDegreeOfParallelism(Math.Max(1, Environment.ProcessorCount / 2)).WithCancellation(cancel).Where(m => Try($"chr/c{m:D4}.behbnd.dcx", () => IsFragile(m))).ToHashSet();
        foreach (var c in data.Creatures)
            if (bodies.GetValueOrDefault(c.Model) is { } body) (c.Fragile, c.Parts, c.HasBrokenBones) = (fragile.Contains(c.Model), Shown(c.Npc) & body.Parts, body.IsBroken);

        uint Shown(int id) => Enumerable.Range(0, 32).Aggregate(0u, (mask, bit) => mask | (uint)npc.Int(id, $"modelDispMask{bit}") << bit);

        // people need a mind to be somebody; a body without one can still be brought to stand there, and be played
        void Add(int id, int model, int mind, int chara, string group)
        {
            if (model > 0 && (!bodies.ContainsKey(model) || mind <= 1 && !Moves(model))) return;
            var name = data.EnemyNames.GetValueOrDefault(id) ?? (model > 0 ? data.ModelNames.GetValueOrDefault(model) ?? (Known.TryGetValue(model, out var known) ? known : mind > 1 ? NumberName(model, _files.IsMod(ModelFile(model))) ?? $"{arenas.GetValueOrDefault(id, "Unnamed")} (c{model:D4})" : null) : null);
            if (name != null && !data.EnemyNames.ContainsKey(id) && data.ModelNames.Count(m => m.Value == name) > 1) name += $" (c{model:D4})"; // two models by one name
            if (name == null || mind <= 1 && model == 0 || model is > 0 and < FirstCreature && !_files.IsMod(ModelFile(model)) || name.Contains("dummy", StringComparison.OrdinalIgnoreCase) || npc.Int(id, "hp") is <= 0 or >= Immortal) return;
            name = Tags().Replace(name, "");
            data.Creatures.Add(new CreatureInfo { Npc = id, Model = model, Think = mind, Chara = model == 0 ? chara : -1, Name = name, Group = mind <= 1 ? NeverPlaced : group, Hp = npc.Int(id, "hp"), Radius = MathF.Round(npc.Float(id, "hitRadius"), 2), Height = MathF.Round(npc.Float(id, "hitHeight"), 2), New = IsNew("NpcParam", id) });
        }

        // the mind that belongs to stats without one: the same number, else the nearest one of the same model at or below it
        int Mind(int id)
        {
            if (think.Has(id)) return id;
            var same = think.Ids.Where(t => t / 10000 == id / 10000).ToList();
            return same.Where(t => t <= id).DefaultIfEmpty(same.FirstOrDefault(1)).Max();
        }

        static bool IsCreature(int id) => id is >= 10000000 and < 100000000;
    }

    private const int Evergaol = 42004, FirstLordArea = 16, LastLordArea = 19;

    /// <summary>
    /// Many a mod comes without its authors' notes, and then nothing says which of its creatures is a night boss. The maps do: a run's pattern names those of its nights, and each kind of place has its mark. So
    /// whoever has a health bar at the bottom of the screen there plays that part, and an arena that nobody has named is called after him.
    /// </summary>
    private void PartsOfBosses(ModData data, Dictionary<int, List<Msb.Placed>> stands, Dictionary<int, List<string>> titles)
    {
        var npc = Table("NpcParam");
        var nights = data.Map.Patterns.Values.SelectMany(p => p.Bosses).Where(b => b > 0).ToHashSet();
        var maps = data.Rows.GetValueOrDefault("SmallBaseMapVariationParam") ?? [];
        var rows = data.Rows.GetValueOrDefault("NpcParam") ?? [];
        foreach (var (map, there) in stands)
        {
            var kind = nights.Contains(map) ? BossKind.Night : map / 100 is >= FirstLordArea and <= LastLordArea ? BossKind.Nightlord
                : data.Map.PlaceIcons.GetValueOrDefault(map) switch { Evergaol => BossKind.Evergaol, FieldBoss or StrongFieldBoss => BossKind.Field, > 0 => BossKind.Place, _ => BossKind.None };
            if (kind == BossKind.None) continue;
            var bosses = there.Select(e => e.Npc).Distinct().Where(titles.ContainsKey).OrderByDescending(i => npc.Int(i, "hp")).ToList();
            foreach (var id in bosses.Where(i => !rows.ContainsKey(i))) data.BossesByPlace.TryAdd(id, kind);
            if (kind != BossKind.Night || maps.ContainsKey(map) || data.Map.PlaceNames.ContainsKey(map)) continue;
            var names = bosses.Select(i => titles[i][0]).Distinct().Take(2).ToList();
            if (names.Count == 0 && there.Select(e => e.Npc).Where(data.EnemyNames.ContainsKey).OrderByDescending(i => npc.Int(i, "hp")).FirstOrDefault() is var strongest and not 0) names.Add(data.EnemyNames[strongest]);
            if (names.Count > 0) data.Map.PlaceNames[map] = $"Night Boss - {string.Join(" / ", names)}";
        }
    }

    /// <summary>The community's names of the models, by game.</summary>
    private static readonly Lazy<Dictionary<string, Dictionary<int, string>>> ModelNumbers = new(() => System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<int, string>>>(ParamDefs.Unzip("modelnames.json.gz"))!);

    /// <summary>What a model is called by its number. The game's own numbers are certain. A mod that brings somebody from an older game mostly keeps his number there, but two games may have used one number:
    /// so such a name stands with a question mark, and the other one beside it.</summary>
    /// <param name="isOfMod">The mod brings this model itself.</param>
    internal static string? NumberName(int model, bool isOfMod)
    {
        if (!isOfMod) return ModelNumbers.Value["Nightreign"].GetValueOrDefault(model) ?? ModelNumbers.Value["Elden Ring"].GetValueOrDefault(model);
        var names = ModelNumbers.Value.Values.Select(g => g.GetValueOrDefault(model)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToList();
        return names.Count == 0 ? null : $"{string.Join(" or ", names)}? (c{model:D4})";
    }

    /// <summary>What nobody has named anywhere, and everybody knows.</summary>
    private static readonly Dictionary<int, string> Known = new() { [8000] = "Torrent" };

    [GeneratedRegex(@"^Night Boss - (.+)$")] private static partial Regex Arena();

    /// <param name="Parts">What of it the game shows or hides, a bit for each.</param>
    /// <param name="IsBroken">Its bones are (<see cref="CreatureInfo.HasBrokenBones"/>).</param>
    private sealed record Body(uint Parts, bool IsBroken);

    /// <summary>null: there is nothing to see of it. Some are only a place from which others act: the common heart of Harmonia, the ball of lightning.</summary>
    private Body? BodyOf(int model)
    {
        const int meshes = 0x20;
        if (Chr(model, "chrbnd") is not { } file) return null;
        var files = Bnd4.Read(file);
        if (files.FirstOrDefault(f => f.Key.EndsWith(".flver", StringComparison.OrdinalIgnoreCase)).Value is not { Length: > 0x80 } shape || ReadInt32LittleEndian(shape.AsSpan(meshes)) <= 0) return null;
        return new Body(PartsOf(shape), files.Where(f => f.Key.EndsWith(".hkx", StringComparison.OrdinalIgnoreCase)).Any(f => Try($"{ModelFile(model)}, {f.Key}", () => new HavokFile(f.Value).HasBrokenCapsule())));
    }

    [GeneratedRegex(@"^#(\d+)#")] private static partial Regex PartNumber();

    /// <summary>The parts of a body that the game shows or hides, a bit for each: their number stands before the name of a material ("#03#Helmet"). What has no number is always seen.</summary>
    private static uint PartsOf(byte[] shape)
    {
        const int dummies = 0x14, materials = 0x18, wide = 0x49, header = 0x80, dummySize = 0x40, materialSize = 0x20;
        var parts = 0u;
        for (var i = 0; i < ReadInt32LittleEndian(shape.AsSpan(materials)); i++)
        {
            var at = ReadInt32LittleEndian(shape.AsSpan(header + ReadInt32LittleEndian(shape.AsSpan(dummies)) * dummySize + i * materialSize));
            var bytes = shape.AsSpan(at, Math.Min(16, shape.Length - at));
            if (PartNumber().Match((shape[wide] != 0 ? System.Text.Encoding.Unicode : System.Text.Encoding.ASCII).GetString(bytes)) is { Success: true } part && int.Parse(part.Groups[1].Value) is var number and < 32) parts |= 1u << number;
        }

        return parts;
    }

    /// <summary>It has animations, its own or those of the model it is made from: a body without a mind and without them would stand there with its arms spread.</summary>
    private bool Moves(int model) => new[] { model, model / 10 * 10 }.Any(m => _files.Has($"chr/c{m:D4}_div00.anibnd.dcx") || Chr(m, "anibnd") is { } file && Bnd4.Read(file).Keys.Any(f => f.StartsWith('a') && f.EndsWith(".hkx", StringComparison.OrdinalIgnoreCase)));

    private static string ModelFile(int model) => $"chr/c{model:D4}.chrbnd.dcx";

    private const int FirstBarName = 900_000_000; // NpcName: below it are the names of people

    /// <summary>What the game writes over a boss's health bar stands in the event script of his map, in one call with his number there. Where several share that number, nobody can say whose name it is.</summary>
    private void Bars(string map, List<Msb.Placed> there, Dictionary<int, List<string>> bars)
    {
        if (there.Count == 0 || _files.Read($"event/{map}.emevd.dcx") is not { } script) return;
        var known = there.SelectMany(e => e.Ids.Distinct().Select(i => (Id: i, e.Npc))).Where(e => e.Id > 0).Distinct().GroupBy(e => e.Id).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First().Npc);
        foreach (var call in EventScript.Calls(script))
        {
            var name = call.Where(v => v >= FirstBarName).Select(v => Text("NpcName", v)).FirstOrDefault(t => t != "");
            if (name == null) continue;
            foreach (var who in call.Where(known.ContainsKey).Select(v => known[v]).Distinct())
            {
                if (!bars.TryGetValue(who, out var names)) bars[who] = names = [];
                names.Add(name);
            }
        }
    }

    private const int FirstTwisted = 0x84, LastTwisted = 0x86; // hkbTwistModifier: the two bones between which it twists

    /// <summary>One of its animations twists a bone that its skeleton does not have. The game does not look, and may go down on it.</summary>
    private bool IsFragile(int model)
    {
        if (Chr(model, "behbnd") is not { } behaviour) return false;
        var twisted = -1;
        foreach (var (name, file) in Bnd4.Read(behaviour))
        {
            if (!name.EndsWith(".hkx", StringComparison.OrdinalIgnoreCase)) continue;
            var h = new HavokFile(file);
            foreach (var at in h.Of("hkbTwistModifier")) twisted = Math.Max(twisted, Math.Max(h.Short(at + FirstTwisted), h.Short(at + LastTwisted)));
        }

        if (twisted < 0 || Chr(model, "anibnd") is not { } animations) return false;
        var bones = Bnd4.Read(animations).Where(f => f.Key.EndsWith("skeleton.hkx", StringComparison.OrdinalIgnoreCase)).Select(f => new HavokFile(f.Value).Bones()).DefaultIfEmpty(0).Max();
        return bones > 0 && twisted >= bones;
    }

    private byte[]? Chr(int model, string kind) => _files.Read($"chr/c{model:D4}.{kind}.dcx");

    #endregion

    #region Who stands at a boss's place

    private const int BossBar = 90015000; // the shared event that shows a boss's health bar: slot, event, flag, who, his name, how near
    private const int FieldBoss = 42015, StrongFieldBoss = 42027; // their marks on the map

    [GeneratedRegex(@"\s*\((Field|Basement|Castle)[^)]*\)|\s*\(Tier \d\)|\s+Field Boss\b|\s+No Fly$", RegexOptions.IgnoreCase)] private static partial Regex Part();

    /// <summary>
    /// The layout file of such a place holds several bosses, and the run's variation says which of them is there. The game's own names of the places know only
    /// one of them each. A boss is called what the game writes over his health bar, else by the authors' name of his row without the part he plays.
    /// </summary>
    private void PlaceBosses(ModData data)
    {
        var npc = Table("NpcParam");
        var used = data.Map.Patterns.Values.SelectMany(p => p.Places).Select(p => (Map: p[1], Variation: p[2])).ToHashSet();
        foreach (var map in used.Select(u => u.Map).Distinct().Where(m => data.Map.PlaceIcons.GetValueOrDefault(m) is var icon && (icon is FieldBoss or StrongFieldBoss || icon > 0 && !data.Map.PlaceNames.ContainsKey(m))).Order())
        {
            var file = $"m{map / 100:D2}_{map % 100:D2}_00_00";
            if (_files.Read($"map/mapstudio/{file}.msb.dcx") is not { } layout || Try(file, () => Msb.Enemies(layout).ToList()) is not { } everybody) continue;
            var bars = new Dictionary<int, string>();
            foreach (var call in Try($"event/{file}.emevd.dcx", () => _files.Read($"event/{file}.emevd.dcx") is { } script ? EventScript.Calls(script).Where(c => c.Length > 4 && c[1] == BossBar).ToList() : []) ?? []) bars.TryAdd(call[3], Text("NpcName", call[4]));
            foreach (var there in everybody.Where(e => used.Contains((map, e.Variation)) && npc.Has(e.Npc)).GroupBy(e => e.Variation))
            {
                var strongest = there.OrderByDescending(e => npc.Int(e.Npc, "hp")).ToList();
                var isBossPlace = data.Map.PlaceIcons.GetValueOrDefault(map) is FieldBoss or StrongFieldBoss;
                if (!isBossPlace && strongest.All(e => Bar(e) == "")) continue; // a camp or a church where only common folk is
                var bosses = strongest.Where(e => Bar(e) != "").DefaultIfEmpty(strongest[0]).ToList();
                var name = string.Join(", ", bosses.Select(e => Bar(e) is var bar and not "" ? bar : Part().Replace(data.EnemyNames.GetValueOrDefault(e.Npc, ""), "").Trim()).Where(n => n != "").Distinct());
                if (name == "") continue;
                if (!data.Map.PlaceBosses.TryGetValue(map, out var ways)) data.Map.PlaceBosses[map] = ways = [];
                ways[there.Key] = new PlaceBoss { Name = name, Npcs = bosses.Select(e => e.Npc).Distinct().ToArray() };
            }

            string Bar(Msb.Placed e) => e.Ids.Select(i => bars.GetValueOrDefault(i, "")).FirstOrDefault(n => n != "", "");
        }
    }

    #endregion

    #region Layout files

    /// <summary>A map's layout file: only who stands in it.</summary>
    private static class Msb
    {
        private const int Enemy = 2, Groups = 8;

        /// <param name="Ids">His own number and those of the groups he belongs to: what the event scripts call him by.</param>
        /// <param name="Variation">The only variation of the place in which he is there; -1: in all.</param>
        public readonly record struct Placed(int Model, int Npc, int Think, int Chara, int[] Ids, int Variation);

        public static IEnumerable<Placed> Enemies(byte[] b)
        {
            long I64(long at) => ReadInt64LittleEndian(b.AsSpan((int)at));
            int I32(long at) => ReadInt32LittleEndian(b.AsSpan((int)at));
            var sections = new Dictionary<string, long[]>();
            for (long at = 0x10; at > 0 && at < b.Length;)
            {
                var offsets = Enumerable.Range(0, I32(at + 4)).Select(i => I64(at + 16 + 8 * i)).ToArray();
                sections[Bnd4.Text(b, (int)I64(at + 8), true)] = offsets[..^1];
                at = offsets[^1];
            }

            var models = sections["MODEL_PARAM_ST"].Select(m => Bnd4.Text(b, (int)(m + I64(m)), true)).ToArray();
            foreach (var p in sections["PARTS_PARAM_ST"])
            {
                int type = I32(p + 0xC), model = I32(p + 0x14);
                long who = I64(p + 0x50 + 8 * 2), data = I64(p + 0x50 + 8 * 3);
                if (type != Enemy || data == 0 || model < 0 || model >= models.Length || !int.TryParse(models[model].AsSpan(1), out var number)) continue;
                yield return new Placed(number, I32(p + data + 12), I32(p + data + 8), I32(p + data + 24),
                    who == 0 ? [] : [I32(p + who), .. Enumerable.Range(0, Groups).Select(i => I32(p + who + 0x1C + 4 * i)).Where(i => i > 0)], who == 0 ? -1 : I32(p + who + 0x44));
            }
        }
    }

    #endregion

    #region What no run gives

    // ItemTableParam and the lots count 1 goods, 2 weapon, 4 talisman, 5 relic, 6 weapon with rolls; shops 0 weapon, 2 talisman, 3 goods, 4 relic, 6 weapon with rolls
    private void Unfinished(ModData data)
    {
        HashSet<int> goods = [], weapons = [], talismans = [], relics = [], rolled = [];
        HashSet<int>? Kind(int k) => k switch { 1 => goods, 2 => weapons, 4 => talismans, 5 => relics, 6 => rolled, _ => null };
        HashSet<int>? Sold(int k) => k switch { 0 => weapons, 2 => talismans, 3 => goods, 4 => relics, 6 => rolled, _ => null };
        var tables = Table("ItemTableParam");
        foreach (var (_, at) in tables.Table.All) Kind(tables.IntAt(at, "itemCategory"))?.Add(tables.IntAt(at, "itemId"));
        foreach (var lot in new[] { Table("ItemLotParam_map"), Table("ItemLotParam_enemy") })
            foreach (var (_, at) in lot.Table.All)
                for (var i = 1; i <= 8; i++) Kind(lot.IntAt(at, $"lotItemCategory0{i}"))?.Add(lot.IntAt(at, $"lotItemId0{i}"));
        var shops = Table("ShopLineupParam");
        foreach (var (_, at) in shops.Table.All) Sold(shops.IntAt(at, "equipType"))?.Add(shops.IntAt(at, "equipId"));
        var custom = Table("EquipParamCustomWeapon");
        weapons.UnionWith(rolled.Where(custom.Has).Select(id => custom.Int(id, "targetWeaponId")));
        var chara = Table("CharaInitParam");
        foreach (var id in chara.Ids.Where(i => i is >= FirstPreset and < FirstPreset + 100 * MostHeroes)) // what the Nightfarers start with
            foreach (var f in new[] { "equip_Wep_Right_1", "equip_Wep_Right_2", "equip_Wep_Right_3", "equip_Wep_Left_1", "equip_Wep_Left_2", "equip_Wep_Left_3" }) weapons.Add(chara.Int(id, f));
        var bases = weapons.Select(w => w / 10000 * 10000).ToHashSet();

        string Why(string table, int id, string already, bool given) =>
            UnusedWord().IsMatch(_labels.GetValueOrDefault(table)?.GetValueOrDefault(id, "") ?? "") ? Labeled : already != "" ? already : given ? "" : NoSource;
        foreach (var w in data.Weapons) w.Cut = Why("EquipParamWeapon", w.Id, w.Cut, bases.Contains(w.Id));
        foreach (var g in data.Goods) g.Cut = Why("EquipParamGoods", g.Id, g.Cut, goods.Contains(g.Id) || !InRuns.Contains(g.Group));
        foreach (var t in data.Talismans) t.Cut = Why("EquipParamAccessory", t.Id, t.Cut, talismans.Contains(t.Id));
        foreach (var r in data.Relics) r.Cut = Why("EquipParamAntique", r.Id, r.Cut, relics.Contains(r.Id));
    }

    #endregion
}
