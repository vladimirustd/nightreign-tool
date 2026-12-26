using System;
using System.Collections.Generic;
using System.Linq;
using NightreignTool.Enums;
using NightreignTool.Features;
using NightreignTool.Interfaces;
using NightreignTool.Services;

namespace NightreignTool.ViewModels;

/// <summary>One rule of the game: while it is on, a number in the game's tables is multiplied.</summary>
public sealed class Rule(string id, string group, string name, string hint, double factor, double most, params Rule.Part[] parts) : BaseViewModel
{
    /// <summary>A field of a table, in which rows, and which of its values count.</summary>
    public sealed record Part(Param Table, string Type, string Field, Func<int, bool>? Rows = null, Func<double, bool>? When = null, Func<Func<string, double>, bool>? Where = null);

    public string Id { get; } = id;
    public string Group { get; } = group;
    public string Name { get; } = name;
    public string Hint { get; } = hint;
    public double Most { get; } = most;
    public Part[] Parts { get; } = parts;
    public Reach Reach { get; init; } = Reach.You;
    public string Words { get; init; } = "";

    internal Func<Rule, bool>? Asked;
    internal Action<Rule>? Changed;

    private bool _isOn;
    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (value && Asked != null && !Asked(this)) return;
            if (SetProperty(ref _isOn, value)) Changed?.Invoke(this);
        }
    }

    private double _factor = factor;
    public double Factor
    {
        get => _factor;
        set
        {
            if (SetProperty(ref _factor, Math.Clamp(value, 0, Most)) && IsOn) Changed?.Invoke(this);
        }
    }
}

/// <summary>The game's numbers, changed in memory while a rule is on.</summary>
public sealed class RulesViewModel : BaseViewModel
{
    private readonly TableService _tables;
    private readonly Dictionary<Rule, List<TableService.Change>> _done = new();
    private bool _ready;

    public IReadOnlyList<Rule> All { get; } =
    [
        new("runes", "Runes and shops", "Runes From Enemies", "What every enemy leaves", 2, 100, new Rule.Part(Param.NpcParam, "NPC_PARAM_ST", "getSoul")) { Words = "money souls" },
        new("merchant", "Runes and shops", "Merchant Prices", "Everything that costs runes; 0 makes it free", 0.5, 10, Price(0)) { Words = "shop cost buy" },
        new("murkshop", "Runes and shops", "Jar Bazaar Prices", "Everything that costs murk", 0.5, 10, Price(4)) { Words = "shop cost buy murk roundtable" },
        new("sigilshop", "Runes and shops", "Collector's Prices", "Everything that costs sovereign sigils", 0.5, 10, Price(5)) { Words = "shop cost buy sigil signboard roundtable" },
        new("smithing", "Runes and shops", "Smithing Stones Needed", "0: weapons are upgraded without stones", 0, 10,
            [.. Enumerable.Range(1, 6).Select(i => new Rule.Part(Param.EquipMtrlSetParam, "EQUIP_MTRL_SET_PARAM_ST", $"itemNum0{i}", When: v => v > 0))]) { Words = "upgrade weapon material" },

        new("drops", "Runes and shops", "Empty Drops", "How often a defeated enemy leaves nothing; 0: always something", 0, 10,
            [.. Enumerable.Range(1, 8).Select(i => new Rule.Part(Param.ItemLotParam_enemy, "ITEMLOT_PARAM_ST", $"lotItemBasePoint0{i}", When: v => v > 0, Where: r => r($"lotItemId0{i}") == 0 && Enumerable.Range(1, 8).Any(k => r($"lotItemId0{k}") > 0)))]) { Reach = Reach.Run, Words = "loot chance luck discovery" },

        new("rain", "Night and healing", "Ring Damage", "What the night's rain takes; 0: the ring does not hurt", 0, 10,
            Effect("changeHpRate", OfRing), Effect("changeHpPoint", OfRing)) { Words = "circle rain night" },
        new("flask", "Night and healing", "Flask Healing", "HP and FP that a flask gives back", 2, 20,
            Effect("changeHpEstusFlaskPoint"), Effect("changeHpEstusFlaskRate"), Effect("changeMpEstusFlaskPoint"), Effect("changeMpEstusFlaskRate")) { Words = "estus crimson tears heal" },
        new("revive", "Night and healing", "Hits Needed to Revive", "How much a fallen player must be hit until he stands up", 0.25, 5,
            Common("RequiredReviveProgress_Level1"), Common("RequiredReviveProgress_Level2"), Common("RequiredReviveProgress_Level3")) { Words = "near death ally rescue", Reach = Reach.Run },
        new("neardeath", "Night and healing", "Time to Be Revived", "How long the run goes on in a boss fight when everybody is down", 3, 20, Common("BossArenaNearDeathDuration")) { Words = "near death ally rescue", Reach = Reach.Run },

        new("spellfp", "Fighting", "Spell FP Cost", "Sorceries and incantations", 0.5, 10, new Rule.Part(Param.Magic, "MAGIC_PARAM_ST", "mp", When: v => v > 0), new Rule.Part(Param.Magic, "MAGIC_PARAM_ST", "mp_charge", When: v => v > 0)) { Words = "magic focus mana" },
        new("artfp", "Fighting", "Ash of War FP Cost", "", 0.5, 10,
            [.. new[] { "L1", "L2", "R1", "R2" }.Select(b => new Rule.Part(Param.SwordArtsParam, "SWORD_ARTS_PARAM_ST", $"useMagicPoint_{b}", When: v => v > 0))]) { Words = "skill weapon focus" },
        new("stamina", "Fighting", "Stamina of Attacks", "What a swing costs", 0.5, 10, new Rule.Part(Param.EquipParamWeapon, "EQUIP_PARAM_WEAPON_ST", "staminaConsumptionRate")) { Words = "endurance" },

        new("enemyhp", "Enemies", "Enemy HP", "For enemies that the game loads from now on", 0.5, 50, new Rule.Part(Param.NpcParam, "NPC_PARAM_ST", "hp", When: v => v > 1)) { Reach = Reach.Run, Words = "health boss difficulty" },
        new("enemypoise", "Enemies", "Enemy Poise", "For enemies that the game loads from now on", 0.5, 50, new Rule.Part(Param.NpcParam, "NPC_PARAM_ST", "superArmorDurability", When: v => v > 0)) { Reach = Reach.Run, Words = "stagger stance difficulty" },
        new("sight", "Enemies", "Enemy Sight", "How far enemies see you", 0.5, 5, new Rule.Part(Param.NpcThinkParam, "NPC_THINK_PARAM_ST", "eye_dist"), new Rule.Part(Param.NpcThinkParam, "NPC_THINK_PARAM_ST", "searchEye_dist")) { Reach = Reach.Run, Words = "stealth aggro" }
    ];

    private static Rule.Part Effect(string field, Func<int, bool>? rows = null) => new(Param.SpEffectParam, "SP_EFFECT_PARAM_ST", field, rows);
    private static bool OfRing(int row) => GameData.Pack.Current.Data.Means.RingDamage.Contains(row); // day 1, day 2, and what follows after 110 and 130 s
    private static Rule.Part Common(string field) => new(Param.GameSystemCommonParam, "GAME_SYSTEM_COMMON_PARAM_ST", field);

    /// <summary>The prices in one currency: the shop table's rows with that kind of cost.</summary>
    private static Rule.Part Price(int cost) => new(Param.ShopLineupParam, "SHOP_LINEUP_PARAM", "value", id => Costs.Value.GetValueOrDefault(id) == cost, v => v > 0);
    private static readonly GameData.OfPack<Dictionary<int, int>> Costs = new(d => d.ShopCosts);

    public RulesViewModel(TableService tables, IStateService states, PartyService party)
    {
        _tables = tables;
        foreach (var r in All)
        {
            r.Asked = rule => party.Allows(rule.Reach, rule.Name);
            r.Changed = Apply;
        }

        states.Subscribe(State.Loaded, () =>
        {
            _ready = true;
            foreach (var r in All.Where(r => r.IsOn && !_done.ContainsKey(r))) Apply(r);
        });
        states.Subscribe(State.Detached, () =>
        {
            _ready = false;
            _done.Clear(); // the game is gone, and its tables with it
        });
        states.Subscribe(State.CheatsBlocked, () =>
        {
            foreach (var r in All.Where(r => r.Reach != Reach.You)) r.IsOn = false;
        });
    }

    private string _note = "";
    public string Note { get => _note; private set => SetProperty(ref _note, value); }

    private void Apply(Rule rule)
    {
        if (!_ready)
        {
            Note = rule.IsOn ? $"{rule.Name} starts as soon as a character is loaded." : "";
            return;
        }

        if (_done.Remove(rule, out var before)) _tables.Undo(before);
        if (!rule.IsOn)
        {
            Note = $"{rule.Name}: as it was";
            return;
        }

        var changes = new List<TableService.Change>();
        foreach (var part in rule.Parts)
            if (_tables.Edit(part.Table, part.Type, part.Field, part.Rows, v => part.When == null || part.When(v) ? v * rule.Factor : v, part.Where) is { } done) changes.AddRange(done);
        _done[rule] = changes;
        Note = $"{rule.Name} x{rule.Factor:0.##}: {changes.Count} numbers changed";
    }

    /// <summary>All tables as they were; before the tool leaves the game.</summary>
    public void UndoAll()
    {
        foreach (var changes in _done.Values) _tables.Undo(changes);
        _done.Clear();
    }
}
