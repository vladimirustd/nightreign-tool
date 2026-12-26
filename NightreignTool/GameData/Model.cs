using System.Collections.Generic;
using System.Linq;

namespace NightreignTool.GameData;

// What the tool knows about the mod that runs, made from its own files and the game's by PackBuilder and kept in a pack (data.json + pictures).

public sealed class ModData
{
    public string Label { get; set; } = "";
    public string Built { get; set; } = "";
    public bool IsPlain { get; set; } // the game without any mod: nothing in it is "new"
    public Means Means { get; set; } = new();
    public FightData Fight { get; set; } = new();
    public List<EarthInfo> Earths { get; set; } = [];
    public Dictionary<string, int> RowCounts { get; set; } = new(); // of the tables whose rows the lists show: the running game has to have as many
    public List<string> Unread { get; set; } = []; // files that could not be read, and were left out
    public HashSet<int> Entities { get; set; } = []; // of the numbers in Entity, those that stand on a map
    public List<WeaponInfo> Weapons { get; set; } = [];
    public List<GoodInfo> Goods { get; set; } = [];
    public List<TalismanInfo> Talismans { get; set; } = [];
    public List<ArtInfo> Arts { get; set; } = [];
    public List<SpellInfo> Spells { get; set; } = [];
    public List<EffectInfo> Effects { get; set; } = [];
    public List<PowerInfo> Powers { get; set; } = [];
    public List<RelicInfo> Relics { get; set; } = [];
    public Dictionary<int, int[]> RelicPools { get; set; } = new(); // AttachEffectTableParam: effect, weight, effect, weight ...
    public List<VesselInfo> Vessels { get; set; } = [];
    public List<CreatureInfo> Creatures { get; set; } = [];

    private CreatureLines? _lines;
    /// <summary>The same for a list: nobody twice.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public CreatureLines Lines => _lines ??= new CreatureLines(Creatures);

    public List<StatusInfo> Status { get; set; } = [];
    public List<NightlordInfo> Nightlords { get; set; } = [];
    public List<HeroInfo> Heroes { get; set; } = [];
    public MapData Map { get; set; } = new();
    public Dictionary<int, int> Immunities { get; set; } = new(); // SpEffectParam id -> the ailments that cannot touch whoever has it, a bit for each KeptAway
    public Dictionary<int, string> EnemyNames { get; set; } = new(); // NpcParam id -> name
    public Dictionary<int, string> ModelNames { get; set; } = new(); // character model -> name
    public Dictionary<int, BossKind> BossesByPlace { get; set; } = new(); // NpcParam id -> the part it plays, by where it stands; only of those whose authors gave them no name
    public Dictionary<int, string> Music { get; set; } = new(); // boss music id -> name
    public Dictionary<int, int> ShopCosts { get; set; } = new(); // ShopLineupParam id -> kind of cost: 0 runes, 4 murk, 5 sigils
    public Dictionary<string, Dictionary<int, string>> Rows { get; set; } = new(); // table -> row id -> name
}

/// <summary>The numbers by which the event scripts call somebody whom a function of the tool is made for.</summary>
public static class Entity
{
    public const int Lion = 52110800, Gladius = 19000800, EverdarkGladius = 19010800;
    public static readonly int[] All = [Lion, Gladius, EverdarkGladius];
}

/// <summary>One weapon; <see cref="Variants"/> are its affinities, the first one is the plain weapon.</summary>
public sealed class WeaponInfo
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Icon { get; set; }
    public int Rarity { get; set; }
    public int Type { get; set; }
    public string TypeName { get; set; } = "";
    public bool Sorceries { get; set; }
    public bool Incantations { get; set; }
    public bool New { get; set; } // the mod's own
    public int Art { get; set; }
    public int[] Attack { get; set; } = []; // physical, magic, fire, lightning, holy
    public int[] Scaling { get; set; } = []; // strength, dexterity, intelligence, faith, arcane
    public string Text { get; set; } = "";
    public string Cut { get; set; } = ""; // why no run ever gives it
    public List<WeaponVariant> Variants { get; set; } = [];
}

public sealed class WeaponVariant
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Affinity { get; set; } = "";
    public int Preset { get; set; } // the EquipParamCustomWeapon row a normal drop uses, 0: none
    public int[] Attack { get; set; } = [];
}

public sealed class GoodInfo
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Icon { get; set; }
    public string Group { get; set; } = "";
    public int Rarity { get; set; }
    public int Max { get; set; }
    public bool New { get; set; }
    public string Cut { get; set; } = "";
    public string Info { get; set; } = "";
    public string Text { get; set; } = "";
}

public sealed class TalismanInfo
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Icon { get; set; }
    public int Rarity { get; set; }
    public bool New { get; set; }
    public string Cut { get; set; } = "";
    public string Info { get; set; } = "";
    public string Text { get; set; } = "";
}

public sealed class ArtInfo
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Icon { get; set; }
    public string Carrier { get; set; } = ""; // the weapon whose picture stands in for a missing one
    public int Fp { get; set; }
    public bool New { get; set; }
    public string Text { get; set; } = "";
}

public sealed class SpellInfo
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Icon { get; set; }
    public bool Incantation { get; set; }
    public int Fp { get; set; }
    public bool New { get; set; }
    public string Text { get; set; } = "";
}

/// <summary>An effect that a weapon or a relic carries (AttachEffectParam).</summary>
public sealed class EffectInfo
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Row { get; set; } = ""; // the modders' own name, which tells levels apart
    public int Icon { get; set; }
    public bool Weapon { get; set; }
    public bool Relic { get; set; }
    public bool Curse { get; set; }
    public int Order { get; set; } // where the game puts it among a relic's effects
    public int Kind { get; set; } // two of one kind never share a relic
    public bool New { get; set; }
    public int[] Status { get; set; } = []; // the SpEffects it keeps on its owner
    public string Text { get; set; } = "";
}

/// <summary>A power a run gives for good, as Dormant Powers do (PermanentBuffParam).</summary>
public sealed class PowerInfo
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Icon { get; set; }
    public int Status { get; set; }
    public bool New { get; set; }
    public string Text { get; set; } = "";
}

public sealed class RelicInfo
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Icon { get; set; }
    public int Color { get; set; }
    public bool Deep { get; set; }
    public string Cut { get; set; } = "";
    public int[] Pools { get; set; } = []; // three of effects, three of curses; -1 none
}

/// <summary>A vessel (AntiqueStandParam) with the colors of its six slots: 0 red, 1 blue, 2 yellow, 3 green, 4 any.</summary>
public sealed class VesselInfo
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Hero { get; set; } // 11: every hero's
    public int[] Slots { get; set; } = [];
}

/// <summary>Somebody who can be put into the world: a model with its stats and its mind, as the maps combine them.</summary>
public sealed class CreatureInfo
{
    public int Npc { get; set; } // NpcParam
    public int Model { get; set; }
    public int Think { get; set; } // NpcThinkParam
    public int Chara { get; set; } = -1; // CharaInitParam, for people
    public int Goal { get; set; } // NpcThinkParam.battleGoalID: the script of its mind in a fight
    public int Variation { get; set; } // NpcParam.behaviorVariationId: which row of BehaviorParam a blow has
    public int[] Sets { get; set; } = []; // the sets of moves it comes with
    public float Radius { get; set; } = 0.5f; // metres, half its width
    public float Height { get; set; } = 1.8f; // metres
    public string Name { get; set; } = "";
    public string Title { get; set; } = ""; // what the game writes over its health bar, where that is another name: the Abysswalker is Knight Artorias
    public string Group { get; set; } = "";
    public int Hp { get; set; }
    public bool New { get; set; }
    public uint Parts { get; set; } // modelDispMask0 to 31: which parts of the model are shown, only those that the model has

    /// <summary>"look 2 of 3" when its name and model stand on the list with several looks; <see cref="CreatureLines"/> writes it.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Look { get; set; } = "";

    private string? _plain;
    /// <summary>All its names as the search reads them.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Plain => _plain ??= NameSearch.Plain($"{Name} {Title}");

    /// <summary>For a list: whose name it goes by in the game, else what kind of creature it is.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Kind => string.Join(" · ", new[] { Group, Title, Look }.Where(t => t != ""));

    /// <summary>The same for the page's list, where the other name stands beside it.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string GroupAndLook => Look == "" ? Group : $"{Group} · {Look}";

    /// <summary>It has no mind of its own: it only stands there, unless the player is it.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsMindless => Think <= 1;

    /// <summary>Its animations twist a bone that its skeleton does not have; the game may go down on it.</summary>
    public bool Fragile { get; set; }

    /// <summary>Its bones are broken in the mod's own file: their collision hulls have a corner, a side and an edge too few, and the game takes a corner for a pointer when such a bone strikes the ground.
    /// Nothing guards against it, also when the mod itself places this enemy.</summary>
    public bool HasBrokenBones { get; set; }
}

/// <summary>The ailments that somebody can be immune to, in the order of <see cref="ModData.Immunities"/>.</summary>
public enum KeptAway
{
    Sleep, Poison, Rot, Frost, Bleed, Madness, DeathBlight
}

/// <summary>A SpEffect with a name.</summary>
public sealed class StatusInfo
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Icon { get; set; }
}

public sealed class NightlordInfo
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Boss { get; set; } = "";
    public int Icon { get; set; }
    public bool Everdark { get; set; }
}

/// <summary>A shifting earth that the mod has; 0, the earth as it is, is none of them.</summary>
public sealed class EarthInfo
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Flag { get; set; } // the event flag that lets it come
    public bool CanBeCalled { get; set; } // the Roundtable's script knows how to bring it
}

public sealed class HeroInfo
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Skill { get; set; }
    public int Art { get; set; }
    public int Passive { get; set; }
    public int Hud { get; set; }
    public int Flag { get; set; } // the event flag of having him
    public List<GarbInfo> Garbs { get; set; } = [];
}

public sealed class GarbInfo
{
    public int Preset { get; set; } // CharaInitParam
    public string Name { get; set; } = "";
    public int Icon { get; set; }
}

public sealed class MapData
{
    public Dictionary<int, SpotInfo> Spots { get; set; } = new();
    public Dictionary<int, PatternInfo> Patterns { get; set; } = new();
    public Dictionary<int, SpotInfo> Circles { get; set; } = new(); // PlayAreaCreateParam: where a night boss waits
    public Dictionary<int, string> PlaceNames { get; set; } = new(); // map number (3000 = m30_00) -> its variations, separated by ";"
    public Dictionary<int, int> PlaceIcons { get; set; } = new(); // map number -> menu icon
    public Dictionary<int, Dictionary<int, PlaceBoss>> PlaceBosses { get; set; } = new(); // map number -> variation -> its boss
}

/// <summary>Who stands at a boss's place in one variation of it.</summary>
public sealed class PlaceBoss
{
    public string Name { get; set; } = ""; // what the game writes over his health bar
    public int[] Npcs { get; set; } = []; // NpcParam, the strongest first
}

/// <summary>A place on the expedition map: block 60_<see cref="Gx"/>_<see cref="Gz"/> and the position inside it.</summary>
public sealed class SpotInfo
{
    public int Gx { get; set; }
    public int Gz { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
}

public sealed class PatternInfo
{
    public int Set { get; set; }
    public int Boss { get; set; }
    public int Earth { get; set; } // shifting earth: 0 none, else EarthInfo.Id
    public int[] Circles { get; set; } = []; // night 1, night 2
    public int[] Bosses { get; set; } = []; // their maps
    public int[][] Places { get; set; } = []; // [spot, map, variation]
}
