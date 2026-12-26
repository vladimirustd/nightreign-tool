using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

namespace NightreignTool.GameData;

/// <summary>
/// Makes the tool's data pack from the files of the mod that runs (tables, texts, icon sheets, maps, creatures) and, for what it leaves alone, the game's. Everything the tool shows of a mod comes from here,
/// so nothing of a mod has to be known beforehand, and nothing of the game or of a mod is part of this program.
/// </summary>
/// <param name="packages">The mod's folders; where two have the same file the later one counts. None: the plain game.</param>
public sealed partial class PackBuilder(IReadOnlyList<string> packages, string gameFolder, Action<double, string>? progress = null, CancellationToken cancel = default)
{
    public const int Version = 102; // raise it when the pack's contents change
    private const string Tables = "regulation.bin";

    private readonly GameFiles _files = new(packages, gameFolder, cancel);
    private readonly List<string> _unread = [];

    private readonly Dictionary<string, ParamReader> _tables = new();
    private readonly Dictionary<string, Dictionary<int, string>> _texts = new();
    private Dictionary<string, byte[]> _bank = [];
    private Dictionary<string, HashSet<int>> _vanilla = [];
    private readonly SortedSet<string> _pictures = [];
    private Dictionary<string, Dictionary<int, string>> _labels = [];

    /// <summary>The number under which the game's archives keep a file.</summary>
    public static ulong PathHash(string path) => path.ToLowerInvariant().Aggregate(0UL, (hash, c) => unchecked(hash * 0x85 + c));

    public static string Hash(string file) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))).ToLowerInvariant();

    /// <param name="fingerprint">Of the files it is made from; it stands in the pack, so that a change of the mod is noticed.</param>
    public ModData Build(string packFile, string label, string fingerprint = "")
    {
        Dcx.UseOodle(gameFolder);
        Step(0, "Reading the tables");
        var own = Path.Combine(gameFolder, Tables);
        var regulation = _files.Packages.Select(p => Path.Combine(p, Tables)).FirstOrDefault(File.Exists) ?? own;
        _bank = Regulation.Read(File.ReadAllBytes(regulation));
        _vanilla = VanillaIds(own);
        Step(0.08, "Reading the texts");
        foreach (var file in new[] { "item_dlc01.msgbnd.dcx", "menu_dlc01.msgbnd.dcx" })
            foreach (var (name, data) in Bnd4.Read(_files.Read($"msg/engus/{file}") ?? throw new FileNotFoundException($"msg/engus/{file} is neither in the mod nor in the game")).OrderBy(e => e.Key.Contains("_dlc01")))
            {
                var key = name.Replace(".fmg", "", StringComparison.OrdinalIgnoreCase).Replace("_dlc01", "").Replace("_win64", "");
                if (!_texts.TryGetValue(key, out var texts)) _texts[key] = texts = new Dictionary<int, string>();
                Fmg.ReadInto(data, texts);
            }

        Step(0.12, "Sorting weapons, items and effects");
        var data1 = new ModData { Label = label, Built = DateTime.Now.ToString("yyyy-MM-dd HH:mm"), IsPlain = packages.Count == 0, Means = FindMeans() };
        foreach (var table in Counted) data1.RowCounts[table] = Table(table).Table.All.Count;
        data1.Rows = _labels = RowNames();
        Weapons(data1);
        Items(data1);
        Effects(data1);
        Expeditions(data1);
        Characters(data1);
        Relics(data1);
        Creatures(data1);
        Fights(data1);
        PlaceBosses(data1);
        Unfinished(data1);
        var shops = Table("ShopLineupParam");
        foreach (var id in shops.Ids) data1.ShopCosts.TryAdd(id, shops.Int(id, "costType"));
        data1.Unread = _unread;

        var temp = packFile + ".new";
        Directory.CreateDirectory(Path.GetDirectoryName(packFile)!);
        using (var zip = new ZipArchive(File.Create(temp), ZipArchiveMode.Create))
        {
            new PictureBuilder(_files, zip, (p, t) => Step(0.2 + 0.35 * p, t), cancel).Write(_pictures);
            Moves(data1, zip);
            using (var json = zip.CreateEntry("data.json", CompressionLevel.Optimal).Open()) JsonSerializer.Serialize(json, data1);
            using (var v = new StreamWriter(zip.CreateEntry(MarkEntry).Open())) v.Write(Mark(fingerprint));
        }

        File.Move(temp, packFile, true);
        Step(1, "Done");
        return data1;
    }

    #region Helpers

    /// <summary>In the running game they have to have as many rows as here, else the pack is of another mod.</summary>
    private static readonly string[] Counted = ["EquipParamWeapon", "EquipParamGoods", "EquipParamAccessory", "NpcParam", "SpEffectParam", "Magic"];

    public const string MarkEntry = "version";

    /// <summary>What a pack has to be marked with to be the right one.</summary>
    public static string Mark(string fingerprint) => $"{Version} {fingerprint}".Trim();

    /// <summary>A mod may hold a file that is damaged or made another way: what stands in it is missing then, and everything else is there.</summary>
    private T? Try<T>(string file, Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception e) when (e is FormatException or ArgumentException or IndexOutOfRangeException or InvalidDataException or KeyNotFoundException or OverflowException)
        {
            lock (_unread) _unread.Add($"{file}: {e.Message}");
            return default;
        }
    }

    private void Step(double share, string text)
    {
        cancel.ThrowIfCancellationRequested();
        progress?.Invoke(share, text);
    }

    private ParamReader Table(string name) =>
        _tables.TryGetValue(name, out var t) ? t : _tables[name] = new ParamReader(ParamTable.Read(_bank[name + ".param"]));

    private static Dictionary<string, HashSet<int>> VanillaIds(string file)
    {
        var bank = Regulation.Read(File.ReadAllBytes(file));
        return new[] { "NpcParam", "EquipParamWeapon", "EquipParamGoods", "EquipParamAccessory", "SwordArtsParam", "Magic", "AttachEffectParam", "PermanentBuffParam" }
            .ToDictionary(n => n, n => ParamTable.Read(bank[n + ".param"]).Ids.ToHashSet());
    }

    private bool IsNew(string table, int id) => !_vanilla[table].Contains(id);

    private string Text(string list, int id) => _texts.TryGetValue(list, out var t) && t.TryGetValue(id, out var s) ? Clean(s) : "";

    /// <summary>A game text as plain text: no markup, one blank line at most.</summary>
    public static string Clean(string s)
    {
        s = Markup().Replace(s, "").Replace("\r", "").TrimStart('|').Trim();
        return Blank().Replace(s, "\n\n");
    }

    [GeneratedRegex(@"<[^>]*>|\?[A-Za-z]+@\d+\?")] private static partial Regex Markup();
    [GeneratedRegex(@"\n[ \t]*(\n[ \t]*)+")] private static partial Regex Blank();

    private void Item(int id) => Picture("MENU_ItemIcon_", id);
    private void Status(int id) // most lie among the status icons, the powers of a run among the items
    {
        Picture("MENU_StatusIcon_", id);
        Picture("MENU_ItemIcon_", id);
    }

    private void Menu(int id) => Picture("MENU_MenuIcon_", id);

    private void Picture(string kind, int id)
    {
        if (id > 0) _pictures.Add($"{kind}{id:00000}");
    }

    /// <summary>What the community and the mod's authors call the rows of every table; the authors' names win.</summary>
    private Dictionary<string, Dictionary<int, string>> RowNames()
    {
        var all = new Dictionary<string, Dictionary<int, string>>();
        using var known = JsonDocument.Parse(ParamDefs.Unzip("rownames.json.gz"));
        foreach (var (file, bytes) in _bank)
        {
            var table = file.Replace(".param", "", StringComparison.OrdinalIgnoreCase);
            var names = new Dictionary<int, string>();
            var d = bytes.AsSpan();
            int count = BitConverter.ToUInt16(d[0xA..]);
            var wide = (d[0x2E] & 1) != 0;
            var has = known.RootElement.TryGetProperty(table, out var community);
            for (var i = 0; i < count; i++)
            {
                var o = 0x40 + 0x18 * i;
                int id = BitConverter.ToInt32(d[o..]), at = (int)BitConverter.ToInt64(d[(o + 16)..]);
                var name = at > 0 && at < bytes.Length ? Bnd4.Text(d, at, wide).Trim() : "";
                if (name == "" && has && community.TryGetProperty(id.ToString(), out var c)) name = c.GetString() ?? "";
                if (name != "") names.TryAdd(id, name);
            }

            if (names.Count > 0) all[table] = names;
        }

        return all;
    }

    #endregion

    #region Weapons and items

    private static readonly Dictionary<int, string> WeaponTypes = new()
    {
        [1] = "Dagger", [3] = "Straight Sword", [5] = "Greatsword", [7] = "Colossal Sword", [9] = "Curved Sword", [11] = "Curved Greatsword", [13] = "Katana",
        [14] = "Twinblade", [15] = "Thrusting Sword", [16] = "Heavy Thrusting Sword", [17] = "Axe", [19] = "Greataxe", [21] = "Hammer", [23] = "Great Hammer",
        [24] = "Flail", [25] = "Spear", [28] = "Great Spear", [29] = "Halberd", [31] = "Reaper", [35] = "Fist", [37] = "Claw", [39] = "Whip",
        [41] = "Colossal Weapon", [50] = "Light Bow", [51] = "Bow", [53] = "Greatbow", [55] = "Crossbow", [56] = "Ballista", [57] = "Glintstone Staff",
        [61] = "Sacred Seal", [65] = "Small Shield", [67] = "Medium Shield", [69] = "Greatshield", [87] = "Torch", [90] = "Hand-to-Hand", [91] = "Perfume Bottle",
        [92] = "Thrusting Shield", [93] = "Throwing Blade", [94] = "Backhand Blade", [95] = "Light Greatsword", [96] = "Great Katana", [97] = "Beast Claw"
    };

    private const int LastOfTheGame = 87; // the mods number the kinds of Elden Ring's expansion as they like: there the names of the weapons tell

    private static readonly (string Kind, string[] Has)[] ByMember =
    [
        ("Hand-to-Hand", ["Dryleaf Arts", "Footwork"]), ("Perfume Bottle", ["Perfume Bottle"]), ("Thrusting Shield", ["Dueling Shield", "Thrusting Shield"]), ("Throwing Blade", ["Smithscript Dagger"]),
        ("Backhand Blade", ["Backhand Blade", "Cirque"]), ("Light Greatsword", ["Milady", "Leda's Sword", "Rellana's Twin"]), ("Great Katana", ["Great Katana", "Star-Lined Sword"]), ("Beast Claw", ["Beast Claw", "Red Bear's Claw"])
    ];

    /// <summary>What each kind of weapon is called in this mod.</summary>
    private Dictionary<int, string> KindsOfWeapons()
    {
        var w = Table("EquipParamWeapon");
        var kinds = WeaponTypes.Where(k => k.Key <= LastOfTheGame).ToDictionary();
        foreach (var kind in w.Ids.Where(i => i % 10000 == 0).GroupBy(i => w.Int(i, "wepType")).Where(k => k.Key > LastOfTheGame))
        {
            var names = kind.Select(i => Text("WeaponName", i)).Where(n => n != "").ToList();
            if (names.Count == 0) continue;
            var best = ByMember.MaxBy(m => names.Count(n => m.Has.Any(h => n.Contains(h, StringComparison.OrdinalIgnoreCase))));
            kinds[kind.Key] = names.Any(n => best.Has.Any(h => n.Contains(h, StringComparison.OrdinalIgnoreCase))) ? best.Kind : WeaponTypes.GetValueOrDefault(kind.Key, "Other");
        }

        return kinds;
    }

    private static readonly Dictionary<int, string> Affinities = new()
    {
        [0] = "Standard", [5] = "Fire", [6] = "Lightning", [7] = "Holy", [8] = "Magic", [9] = "Frost", [10] = "Poison", [11] = "Blood", [12] = "Occult"
    };

    private const int FirstOfMods = 60000000; // from here on the game's own rows have no names; mods put weapons of theirs there

    private void Weapons(ModData data)
    {
        var w = Table("EquipParamWeapon");
        var custom = Table("EquipParamCustomWeapon");
        var kinds = KindsOfWeapons();
        foreach (var id in w.Ids)
        {
            var type = w.Int(id, "wepType");
            var icon = w.Int(id, "iconId");
            var name = Text("WeaponName", id);
            var cut = name == "" ? NoName : "";
            if (name == "") name = Label("EquipParamWeapon", id, "Item"); // unfinished ones have only the authors' own name
            if (id % 10000 != 0 || name is "" or NoModel || icon <= 0 || !kinds.TryGetValue(type, out var typeName) || id >= FirstOfMods && cut != "") continue;
            Item(icon);
            var weapon = new WeaponInfo
            {
                Id = id, Name = name, Icon = icon, Cut = cut, Rarity = w.Int(id, "rarity"), Type = type, TypeName = typeName,
                Sorceries = w.Int(id, "enableSorcery") == 1 || w.Int(id, "enableMagic") == 1, Incantations = w.Int(id, "enableMiracle") == 1,
                New = IsNew("EquipParamWeapon", id), Art = w.Int(id, "swordArtsParamId"), Attack = Attack(id), Text = Text("WeaponCaption", id),
                Scaling = [w.Int(id, "correctStrength"), w.Int(id, "correctAgility"), w.Int(id, "correctMagic"), w.Int(id, "correctFaith"), w.Int(id, "correctLuck")]
            };
            for (var a = 0; a <= 12; a++)
            {
                var v = id + a * 100;
                if (!w.Has(v) || !Affinities.TryGetValue(a, out var affinity)) continue;
                var full = Text("WeaponName", v);
                weapon.Variants.Add(new WeaponVariant
                {
                    Id = v, Name = full == "" ? name : full, Affinity = affinity, Attack = Attack(v),
                    Preset = custom.Has(v) && custom.Int(v, "targetWeaponId") == v ? v : 0
                });
            }

            data.Weapons.Add(weapon);
        }

        int[] Attack(int id) =>
        [
            w.Int(id, "attackBasePhysics"), w.Int(id, "attackBaseMagic"), w.Int(id, "attackBaseFire"), w.Int(id, "attackBaseThunder"), w.Int(id, "attackBaseDark")
        ];
    }

    private static string GoodsGroup(int id, int type, int sort) => type switch
    {
        24 => "Gestures",
        25 => "Vessels",
        >= 16 and <= 23 or 26 or 27 => "Garb",
        14 => "Upgrade Materials",
        11 => "Roundtable & Key Items",
        1 or 2 => "Key Items",
        _ => sort switch
        {
            10 => "Flasks", 25 => "Flask Tears", 30 => "Pots & Jars", 50 => "Throwables", 60 => "Perfumes", 65 => "Summons & Calls", 70 or 71 => "Greases",
            20 => "Consumables", _ => "Other"
        }
    };

    private void Items(ModData data)
    {
        var g = Table("EquipParamGoods");
        foreach (var id in g.Ids)
        {
            var name = Text("GoodsName", id);
            var cut = name == "" ? NoName : "";
            if (name == "" && (name = Label("EquipParamGoods", id, "Key Item", "Relic", "Shrouded", "Mountaintop", "Crater", "Rotted")) == "") continue;
            int type = g.Int(id, "goodsType"), icon = g.Int(id, "iconId");
            var group = GoodsGroup(id, type, g.Int(id, "sortGroupId"));
            if (cut != "" && !InRuns.Contains(group)) continue; // carriers of effects and empty entries, nothing to hold
            if (group == "Garb" && id >= FirstGarb && id < FirstGarb + 100 * MostHeroes && id % 100 != 0)
                name = $"{HeroName((id - FirstGarb) / 100 + 1)}: {name}";
            Item(icon);
            data.Goods.Add(new GoodInfo
            {
                Id = id, Name = name, Icon = icon, Cut = cut, Group = group, Rarity = g.Int(id, "rarity"), Max = Math.Max(1, g.Int(id, "maxNum")), New = IsNew("EquipParamGoods", id),
                Info = Text("GoodsInfo", id), Text = Text("GoodsCaption", id)
            });
        }

        var t = Table("EquipParamAccessory");
        foreach (var id in t.Ids)
        {
            var name = Text("AccessoryName", id);
            if (name == "") continue;
            Item(t.Int(id, "iconId"));
            data.Talismans.Add(new TalismanInfo
            {
                Id = id, Name = name, Icon = t.Int(id, "iconId"), Rarity = t.Int(id, "rarity"), New = IsNew("EquipParamAccessory", id),
                Info = Text("AccessoryInfo", id), Text = Text("AccessoryCaption", id)
            });
        }

        var s = Table("SwordArtsParam");
        foreach (var id in s.Ids)
        {
            var text = s.Int(id, "textId");
            var name = Text("ArtsName", text);
            if (name == "") name = Label("SwordArtsParam", id);
            if (name == "" || id == 1) continue;
            Item(s.Int(id, "iconId"));
            data.Arts.Add(new ArtInfo
            {
                Id = id, Name = name, Icon = s.Int(id, "iconId"), New = IsNew("SwordArtsParam", id), Text = Text("ArtsCaption", text),
                Fp = Math.Max(0, Math.Max(s.Int(id, "useMagicPoint_L2"), Math.Max(s.Int(id, "useMagicPoint_L1"), s.Int(id, "useMagicPoint_R1"))))
            });
        }

        // where many arts share one picture, the weapon that carries the art tells more
        var shared = data.Arts.GroupBy(a => a.Icon).Where(g => g.Count() > 20).Select(g => g.Key).ToHashSet();
        foreach (var art in data.Arts.Where(a => shared.Contains(a.Icon)))
            if (data.Weapons.FirstOrDefault(w => w.Art == art.Id) is { } carrier) (art.Icon, art.Carrier) = (carrier.Icon, carrier.Name);

        var m = Table("Magic");
        foreach (var id in m.Ids)
        {
            var name = Text("MagicName", id);
            if (name == "") continue;
            Item(m.Int(id, "iconId"));
            data.Spells.Add(new SpellInfo
            {
                Id = id, Name = name, Icon = m.Int(id, "iconId"), Incantation = m.Int(id, "ezStateBehaviorType") == 1, Fp = m.Int(id, "mp"),
                New = IsNew("Magic", id), Text = Text("MagicCaption", id)
            });
        }
    }

    #endregion

    #region Effects

    private void Effects(ModData data)
    {
        var e = Table("AttachEffectParam");
        var pools = Table("AttachEffectTableParam");
        var byPool = new Dictionary<int, List<int>>();
        foreach (var (pool, at) in pools.Table.All)
        {
            if (!byPool.TryGetValue(pool, out var list)) byPool[pool] = list = [];
            list.Add(pools.IntAt(at, "attachEffectId"));
        }

        HashSet<int> Of(string table, params string[] fields)
        {
            var t = Table(table);
            var ids = new HashSet<int>();
            foreach (var id in t.Ids)
                foreach (var f in fields)
                    if (byPool.TryGetValue(t.Int(id, f), out var effects)) ids.UnionWith(effects);
            return ids;
        }

        var weapon = Of("EquipParamCustomWeapon", "attachEffectTableId_1", "attachEffectTableId_2", "attachEffectTableId_3", "attachEffectTableId_4",
            "attachEffectTableId_5", "attachEffectTableId_6");
        var relic = Of("EquipParamAntique", "attachEffectTableId_1", "attachEffectTableId_2", "attachEffectTableId_3", "attachEffectTableId_curse1",
            "attachEffectTableId_curse2", "attachEffectTableId_curse3");
        var rows = data.Rows.GetValueOrDefault("AttachEffectParam") ?? [];
        foreach (var id in e.Ids)
        {
            var name = Text("AttachEffectName", e.Int(id, "attachTextId"));
            var row = rows.GetValueOrDefault(id, "");
            if (name == "" && row == "") continue;
            var icon = e.Int(id, "statusIconId");
            Status(icon);
            data.Effects.Add(new EffectInfo
            {
                Id = id, Name = name == "" ? row : name, Row = row, Icon = icon, Weapon = weapon.Contains(id), Relic = relic.Contains(id),
                Curse = e.Int(id, "isDebuff") == 1, Order = e.Int(id, "overrideEffectId"), Kind = e.Int(id, "compatibilityId"), New = IsNew("AttachEffectParam", id), Text = Text("AttachEffectInfo", e.Int(id, "attachTextId")),
                Status = new[] { "passiveSpEffectId_1", "passiveSpEffectId_2", "passiveSpEffectId_3", "permanentSpEffectId" }.Select(f => e.Int(id, f)).Where(v => v > 0)
                    .Distinct().ToArray()
            });
        }

        var p = Table("PermanentBuffParam");
        var powerRows = data.Rows.GetValueOrDefault("PermanentBuffParam") ?? [];
        foreach (var id in p.Ids)
        {
            var name = Text("PermanentBuffName", id);
            if (name == "") name = powerRows.GetValueOrDefault(id, "");
            if (name == "") continue;
            var icon = p.Int(id, "iconId");
            Status(icon);
            data.Powers.Add(new PowerInfo
            {
                Id = id, Name = name, Icon = icon, Status = p.Int(id, "spEffectId"), New = IsNew("PermanentBuffParam", id), Text = Text("PermanentBuffInfo", id)
            });
        }

        var sp = Table("SpEffectParam");
        var names = data.Rows.GetValueOrDefault("SpEffectParam") ?? [];
        var carried = new Dictionary<int, string>(); // what puts an unnamed effect on somebody
        foreach (var x in data.Effects) foreach (var s in x.Status) carried.TryAdd(s, x.Name);
        foreach (var x in data.Powers) carried.TryAdd(x.Status, x.Name);
        string[] shields = ["disableSleep", "disablePoison", "disableDisease", "disableFreeze", "disableBlood", "disableMadness", "disableCurse"]; // in the order of KeptAway
        foreach (var id in sp.Ids)
        {
            if (shields.Select((f, i) => sp.Int(id, f) << i).Sum() is var kept and not 0) data.Immunities[id] = kept;
            var icon = sp.Int(id, "iconId");
            var name = names.GetValueOrDefault(id, "");
            if (name == "") name = carried.GetValueOrDefault(id, "");
            if (name == "" && icon <= 0) continue;
            Status(icon);
            data.Status.Add(new StatusInfo { Id = id, Name = name, Icon = icon });
        }
    }

    #endregion

    #region Expeditions and characters

    // a hero's garbs, as items and as presets, stand a hundred apart
    private const int FirstGarb = 40000, FirstPreset = 50000, MostHeroes = 20;

    private string HeroName(int id) => Table("HeroParam") is var h && h.Has(id) && Text("CL_MenuText", h.Int(id, "characterNameId")) is var name and not "" ? name : $"Hero {id}";

    private const int FirstEarth = 6070, FirstCall = 10001900; // event flags: an earth, and the wish for it at the Roundtable

    private void Expeditions(ModData data)
    {
        var n = Table("NightBossMenuParam");
        foreach (var id in n.Ids)
        {
            var boss = Text("CL_MenuText", n.Int(id, "bossNameId"));
            if (boss == "") continue;
            Menu(n.Int(id, "bossIconId"));
            data.Nightlords.Add(new NightlordInfo
            {
                Id = id, Boss = boss, Name = Text("CL_MenuText", n.Int(id, "expeditionNameId")), Icon = n.Int(id, "bossIconId"), Everdark = id is >= 10 and < 20 && n.Has(id - 10) && n.Int(id, "bossNameId") == n.Int(id - 10, "bossNameId")
            });
        }

        var earths = Table("RareMapInfoMenuParam");
        const string roundtable = "event/m10_00_00_00.emevd.dcx";
        var known = Try(roundtable, () => _files.Read(roundtable) is { } script ? MemoryMarshal.Cast<byte, int>(script.AsSpan(0, script.Length & ~3)).ToArray().ToHashSet() : null) ?? [];
        foreach (var id in earths.Ids.Where(i => i is > 10 and < 110))
        {
            var flag = earths.Int(id, "mapFlag");
            data.Earths.Add(new EarthInfo { Id = id - 10, Name = Text("CL_MenuText", earths.Int(id, "nameId")).Split('\n')[0].Trim() is var name and not "" ? name : $"Shifting earth {id - 10}", Flag = flag, CanBeCalled = known.Contains(FirstCall + flag - FirstEarth) });
        }

        var map = data.Map;
        var spots = Table("SmallBaseAndSpotAttachPoint");
        foreach (var id in spots.Ids)
            map.Spots[id] = new SpotInfo
            {
                Gx = spots.Int(id, "gridXNo"), Gz = spots.Int(id, "gridZNo"), X = spots.Float(id, "posX"), Y = spots.Float(id, "posY"), Z = spots.Float(id, "posZ")
            };
        var circles = Table("PlayAreaCreateParam");
        foreach (var id in circles.Ids)
            map.Circles[id] = new SpotInfo { Gx = circles.Int(id, "gridXNo"), Gz = circles.Int(id, "gridZNo"), X = circles.Float(id, "posX"), Z = circles.Float(id, "posZ") };

        var flags = Table("LotResultMapPatternFlag");
        foreach (var id in flags.Ids)
        {
            var p = flags.Int(id, "patternId");
            if (map.Patterns.ContainsKey(p)) continue;
            map.Patterns[p] = new PatternInfo { Set = flags.Int(id, "patternSetId"), Boss = flags.Int(id, "targetBoss"), Earth = flags.Int(id, "rareMap") };
        }

        var places = Table("LotResultSmallBaseAndSpot");
        foreach (var g in places.Ids.GroupBy(i => places.Int(i, "patternId")))
            if (map.Patterns.TryGetValue(g.Key, out var pattern))
                pattern.Places = g.Select(i => new[] { places.Int(i, "attachId"), places.Int(i, "smallBaseMapId"), places.Int(i, "variationId") }).ToArray();
        var areas = Table("LotResultPlayAreaParam");
        foreach (var id in areas.Ids)
            if (map.Patterns.TryGetValue(areas.Int(id, "patternId"), out var pattern))
            {
                pattern.Circles = [areas.Int(id, "playArea1"), areas.Int(id, "playArea2")];
                pattern.Bosses = [areas.Int(id, "bossId1"), areas.Int(id, "bossId2"), areas.Int(id, "extraBossId1"), areas.Int(id, "extraBossId2")];
            }

        var icons = Table("WorldMapPointIconParam");
        var kinds = Table("SmallBaseAndSpotDefine");
        foreach (var id in kinds.Ids)
        {
            var point = kinds.Int(id, "worldMapPointIconId1");
            if (point <= 0 || !icons.Has(point)) continue;
            var icon = icons.Int(point, "iconId");
            for (var i = 1; i <= 18; i++)
            {
                var number = kinds.Int(id, $"mapId{i}");
                if (number > 0 && map.PlaceIcons.TryAdd(number, icon)) Menu(icon);
            }
        }

        foreach (var line in System.Text.Encoding.UTF8.GetString(Asset("mapnames.txt")).Split('\n'))
        {
            var m = MapName().Match(line);
            if (m.Success) map.PlaceNames.TryAdd(int.Parse(m.Groups[1].Value) * 100 + int.Parse(m.Groups[2].Value), m.Groups[3].Value.Trim());
        }
    }

    [GeneratedRegex(@"^m(\d\d)_(\d\d)_\S*\s+(.+)$")] private static partial Regex MapName();

    internal static byte[] Asset(string name)
    {
        using var file = typeof(PackBuilder).Assembly.GetManifestResourceStream(name) ?? throw new FileNotFoundException(name);
        using var all = new MemoryStream();
        file.CopyTo(all);
        return all.ToArray();
    }

    private void Characters(ModData data)
    {
        var h = Table("HeroParam");
        var goods = Table("EquipParamGoods");
        var presets = Table("CharaInitParam");
        foreach (var id in h.Ids.Where(i => i is > 0 and <= MostHeroes))
        {
            var hero = new HeroInfo
            {
                Id = id, Name = HeroName(id), Skill = h.Int(id, "characterSkillIconId"), Art = h.Int(id, "ultimateArtIconId"), Passive = h.Int(id, "passiveAbilityIconId"),
                Hud = h.Int(id, "smallHudIconId"), Flag = h.Int(id, "characterUnlockFlag")
            };
            foreach (var icon in new[] { hero.Skill, hero.Art, hero.Passive, hero.Hud }) Menu(icon);
            for (var k = 0; k < 100; k += 10)
            {
                int preset = FirstPreset + (id - 1) * 100 + k, good = FirstGarb + (id - 1) * 100 + k;
                if (!presets.Has(preset) || k > 0 && !goods.Has(good)) continue; // a mod's own hero need not have an item for what he wears
                var garb = Text("GoodsName", good);
                hero.Garbs.Add(new GarbInfo { Preset = preset, Name = k == 0 || garb == "" ? "Default" : garb, Icon = goods.Has(good) ? goods.Int(good, "iconId") : 0 });
            }

            data.Heroes.Add(hero);
        }

        // enemies: the authors' row name, else the name on the boss bar
        var n = Table("NpcParam");
        var rows = data.Rows.GetValueOrDefault("NpcParam") ?? [];
        foreach (var id in n.Ids)
        {
            var bar = Text("NpcName", n.Int(id, "nameId"));
            var name = rows.GetValueOrDefault(id, "");
            if (bar != "" && !name.Contains(bar, StringComparison.OrdinalIgnoreCase)) name = name == "" ? bar : $"{bar} ({name})";
            if (name != "") data.EnemyNames[id] = name;
        }

        NameModels(data);
        var music = data.Rows.GetValueOrDefault("WwiseValueToStrParam_BgmBossChrIdConv") ?? [];
        foreach (var id in Table("WwiseValueToStrParam_BgmBossChrIdConv").Ids) data.Music[id] = music.GetValueOrDefault(id, "");
    }

    /// <summary>A model is called what the names of its rows share ("Godrick Soldier (Sword)", "Godrick Soldier (Bow)": "Godrick Soldier").</summary>
    private static void NameModels(ModData data)
    {
        foreach (var g in data.EnemyNames.Where(e => e.Key >= 10000).GroupBy(e => e.Key / 10000))
        {
            var plain = g.Select(e => Aside().Replace(e.Value, "").Trim()).Where(s => s.Length > 2).ToList();
            if (plain.Count > 0) data.ModelNames[g.Key] = plain.GroupBy(s => s).OrderByDescending(s => s.Count()).ThenBy(s => s.Key.Length).First().Key;
        }
    }

    [GeneratedRegex(@"\s*(\s-\s|-\s|[\(\[–:]|\sGH\s).*$")] private static partial Regex Aside(); // "GH" is the authors' mark for the Great Hollow; a hyphen inside a word belongs to the name

    #endregion
}
