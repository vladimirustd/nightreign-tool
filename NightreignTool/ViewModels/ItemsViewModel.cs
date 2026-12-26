using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using NightreignTool.Controls;
using NightreignTool.Core;
using NightreignTool.Enums;
using NightreignTool.GameData;
using NightreignTool.Interfaces;
using NightreignTool.Services;
using NightreignTool.Utilities;

namespace NightreignTool.ViewModels;

public enum ItemKind { Weapon, Talisman, Goods, Keep }

/// <summary>A line of the item list.</summary>
public sealed class ItemLine
{
    public required ItemKind Kind { get; init; }
    public required int Id { get; init; }
    public required string Name { get; init; }
    public required string Group { get; init; }
    public string Sub { get; init; } = "";
    public string Text { get; init; } = "";
    public int Rarity { get; init; }
    public int IconId { get; init; }
    public int Most { get; init; } = 1;
    public bool IsNew { get; init; }
    public string Cut { get; init; } = ""; // why no run ever gives it
    public bool IsCut => Cut != "";
    public WeaponInfo? Weapon { get; init; }
    public ImageSource? Icon => Pack.Current.Item(IconId);
    public string Key => $"{Kind}:{Id}";
    private string? _plain;
    /// <summary>What the search reads: name, kind and the affinities it can have.</summary>
    public string Plain => _plain ??= NameSearch.Plain($"{Name} {Sub} {string.Join(' ', Weapon?.Variants.Select(v => v.Affinity) ?? [])}");
    public string RarityName => Rarity switch { 0 => "Common", 1 => "Uncommon", 2 => "Rare", 3 => "Legendary", _ => "" };
}

/// <summary>An item as it shall be given; what sets are made of.</summary>
public sealed class ItemOrder
{
    public ItemKind Kind { get; set; }
    public int Id { get; set; }
    public int Count { get; set; } = 1;
    public int Preset { get; set; }
    public int Level { get; set; }
    public int Art { get; set; } = WeaponOrder.Roll;
    public int[] Effects { get; set; } = [WeaponOrder.Roll, WeaponOrder.Roll, WeaponOrder.Roll];
    public int[] Spells { get; set; } = [WeaponOrder.Roll, WeaponOrder.Roll];
    public bool Cursed { get; set; }
    public string Name { get; set; } = "";
    public int IconId { get; set; }

    [System.Text.Json.Serialization.JsonIgnore] public ImageSource? Icon => Pack.Current.Item(IconId);
    [System.Text.Json.Serialization.JsonIgnore] public string Label => Count > 1 ? $"{Name} x{Count}" : Name;
}

public sealed class ItemSet
{
    public string Name { get; set; } = "";
    public bool AtStart { get; set; }
    public ObservableCollection<ItemOrder> Items { get; set; } = [];
}

/// <summary>The item page: finding an item, making it as wanted, giving it; and sets of items.</summary>
public sealed class ItemsViewModel : BaseViewModel
{
    private const string AllGroups = "Everything", Starred = "Starred", NeverFound = "Never found in a run", Weapons = "Weapons", Talismans = "Talismans", SetsFile = "sets.json", StarsFile = "starred.json";
    private const int HighestLevel = 3;
    private static readonly string[] Kept = ["Garb", "Key Items", "Vessels"]; // stay with the save, take no slot
    private static readonly string[] Left = ["Gestures"]; // unlocked in the Event tab, not given

    private readonly IItemService _items;
    private readonly List<ItemLine> _all = [];
    private readonly HashSet<string> _stars = [];
    private bool _ready;

    public ItemsViewModel(IItemService items, IStateService states, RunViewModel run)
    {
        _items = items;
        Held = new HeldViewModel(items, states);
        Load();
        View = new ListCollectionView(_all) { Filter = Fits };
        states.Subscribe(State.FadedIn, () => SetReady(true));
        states.Subscribe(State.NotLoaded, () => SetReady(false));
        run.ExpeditionStarted += () => _ = GiveStartSets();

        GiveCommand = new DelegateCommand(() => _ = Give(GiveMode.Give), () => CanGive);
        ReplaceCommand = new DelegateCommand(() => _ = Give(GiveMode.Replace), () => CanGive);
        DropCommand = new DelegateCommand(() => _ = Give(GiveMode.Drop), () => CanGive);
        AddToSetCommand = new DelegateCommand(AddToSet, () => Selected != null);
        NewSetCommand = new DelegateCommand(NewSet);
        DeleteSetCommand = new DelegateCommand(DeleteSet, () => Set != null);
        GiveSetCommand = new DelegateCommand(() => _ = GiveOrders(Set?.Items.ToList() ?? []), () => _ready && !_busy && Set is { Items.Count: > 0 });
        RemoveFromSetCommand = new DelegateCommand(o =>
        {
            if (o is not ItemOrder order || Set == null) return;
            Set.Items.Remove(order);
            KeepSets();
        });
        StarCommand = new DelegateCommand(Star, () => Selected != null);
        Group = Weapons;
        Selected = View.Cast<ItemLine>().FirstOrDefault();
        Set = Sets.FirstOrDefault();
    }

    /// <summary>The weapons the player carries already.</summary>
    public HeldViewModel Held { get; }

    public DelegateCommand GiveCommand { get; }
    public DelegateCommand ReplaceCommand { get; }
    public DelegateCommand DropCommand { get; }
    public DelegateCommand AddToSetCommand { get; }
    public ICommand NewSetCommand { get; }
    public DelegateCommand DeleteSetCommand { get; }
    public DelegateCommand GiveSetCommand { get; }
    public ICommand RemoveFromSetCommand { get; }
    public DelegateCommand StarCommand { get; }

    #region The list

    public ListCollectionView View { get; }

    /// <summary>A group with how many lie in it.</summary>
    public sealed record GroupLine(string Name, int Count);

    public IReadOnlyList<GroupLine> Groups { get; private set; } = [];
    public IReadOnlyList<string> Types { get; private set; } = [];
    public IReadOnlyList<string> Rarities { get; } = ["Any rarity", "Common", "Uncommon", "Rare", "Legendary"];

    private void Load()
    {
        var d = Pack.Current.Data;
        _all.AddRange(d.Weapons.Select(w => new ItemLine
        {
            Kind = ItemKind.Weapon, Id = w.Id, Name = w.Name, Group = Weapons, Sub = w.TypeName, Text = w.Text, Rarity = w.Rarity, IconId = w.Icon, IsNew = w.New, Cut = w.Cut, Weapon = w
        }));
        _all.AddRange(d.Talismans.Select(t => new ItemLine { Kind = ItemKind.Talisman, Id = t.Id, Name = t.Name, Group = Talismans, Sub = t.Info, Text = t.Text, Rarity = t.Rarity, IconId = t.Icon, IsNew = t.New, Cut = t.Cut }));
        _all.AddRange(d.Goods.Where(g => !Left.Contains(g.Group)).Select(g => new ItemLine
        {
            Kind = Kept.Contains(g.Group) ? ItemKind.Keep : ItemKind.Goods, Id = g.Id, Name = g.Name, Group = g.Group, Sub = g.Info, Text = g.Text, Rarity = g.Rarity, IconId = g.Icon, IsNew = g.New, Cut = g.Cut,
            Most = Kept.Contains(g.Group) ? 1 : 99
        }));

        Types = ["Any type", .. d.Weapons.Select(w => w.TypeName).Distinct().Order()];
        const string rolled = "The game rolls one, for an affinity that is found in a run; any other comes without";
        Arts = [new PickLine(WeaponOrder.Roll, "As found", "As the game gives it"), .. d.Arts.Select(a => new PickLine(a.Id, a.Name, ArtLine(a), () => Pack.Current.Item(a.Icon)))];
        Effects =
        [
            new PickLine(WeaponOrder.Roll, "As found", rolled), new PickLine(WeaponOrder.None, "None", ""),
            .. d.Effects.Where(e => e.Weapon).OrderBy(e => e.Curse).ThenBy(e => e.Name).Select(e => new PickLine(e.Id, e.Name, e.Curse ? "Curse. " + e.Text : e.Text, () => Pack.Current.Status(e.Icon), e.Row))
        ];
        Sorceries = Spells(s => !s.Incantation);
        Incantations = Spells(s => s.Incantation);
        EverySpell = Spells(_ => true);
        ReadStars();
        ReadSets();
        Count();

        IReadOnlyList<PickLine> Spells(Func<SpellInfo, bool> which) =>
        [
            new PickLine(WeaponOrder.Roll, "As found", rolled), new PickLine(WeaponOrder.None, "None", ""),
            .. d.Spells.Where(which).OrderBy(s => s.Name).Select(s => new PickLine(s.Id, s.Name, $"{s.Fp} FP", () => Pack.Current.Item(s.Icon)))
        ];
        static string ArtLine(ArtInfo a) => string.Join(" · ", new[] { a.Fp > 0 ? $"{a.Fp} FP" : "", a.New ? "New in this mod" : "", a.Carrier == "" ? "" : $"as on {a.Carrier}" }.Where(s => s != ""));
    }

    private void Count()
    {
        var order = new[] { Weapons, Talismans };
        var groups = _all.GroupBy(i => i.Group).Select(g => new GroupLine(g.Key, g.Count())).OrderBy(g => Array.IndexOf(order, g.Name) is var at && at < 0 ? 9 : at).ThenBy(g => g.Name);
        Groups = [new GroupLine(AllGroups, _all.Count), new GroupLine(Starred, _stars.Count), new GroupLine(NeverFound, _all.Count(i => i.IsCut)), .. groups];
        OnPropertyChanged(nameof(Groups));
        OnPropertyChanged(nameof(Group));
    }

    private string _group = "";
    public string Group { get => _group; set { if (value != null && SetProperty(ref _group, value)) { OnPropertyChanged(nameof(HasTypes)); Refresh(); } } }
    public bool HasTypes => Group is Weapons or AllGroups or Starred or NeverFound;

    private string _find = "";
    public string Find { get => _find; set { if (SetProperty(ref _find, value)) Refresh(); } }

    private int _type;
    public int Type { get => _type; set { if (SetProperty(ref _type, value)) Refresh(); } }

    private int _rarity;
    public int Rarity { get => _rarity; set { if (SetProperty(ref _rarity, value)) Refresh(); } }

    private bool _onlyNew;
    /// <summary>The mod brings some of its own.</summary>
    public bool HasNew { get; } = GameData.Pack.Current.Data is var d0 && (d0.Weapons.Any(w => w.New) || d0.Goods.Any(g => g.New) || d0.Talismans.Any(t => t.New));
    public bool OnlyNew { get => _onlyNew; set { if (SetProperty(ref _onlyNew, value)) Refresh(); } }

    private string[] _words = [];

    private void Refresh()
    {
        _words = NameSearch.Words(Find);
        View.Refresh();
        OnPropertyChanged(nameof(FoundText));
    }

    public string FoundText => View.Count == 0 ? "Nothing fits" : $"{View.Count} items";

    private bool Fits(object o)
    {
        var i = (ItemLine)o;
        if (Group == Starred ? !_stars.Contains(i.Key) : Group == NeverFound ? !i.IsCut : Group != AllGroups && i.Group != Group) return false;
        if (OnlyNew && !i.IsNew) return false;
        if (Rarity > 0 && i.Rarity != Rarity - 1) return false;
        if (Type > 0 && HasTypes && i.Sub != Types[Type]) return false;
        return _words.All(w => i.Plain.Contains(w, StringComparison.Ordinal) || i.Id.ToString() == w);
    }

    #endregion

    #region The chosen item

    public IReadOnlyList<PickLine> Arts { get; private set; } = [];
    public IReadOnlyList<PickLine> Effects { get; private set; } = [];
    private IReadOnlyList<PickLine> Sorceries { get; set; } = [];
    private IReadOnlyList<PickLine> Incantations { get; set; } = [];
    private IReadOnlyList<PickLine> EverySpell { get; set; } = [];

    /// <summary>What the chosen weapon can cast; a few cast both.</summary>
    public IReadOnlyList<PickLine> SpellList => Selected?.Weapon switch { { Incantations: true, Sorceries: true } => EverySpell, { Incantations: true } => Incantations, _ => Sorceries };

    private ItemLine? _selected;

    public ItemLine? Selected
    {
        get => _selected;
        set
        {
            if (value == null || !SetProperty(ref _selected, value)) return;
            var w = value.Weapon;
            Variants = w?.Variants ?? [];
            _variant = Variants.FirstOrDefault();
            Levels = w == null ? [] : Enumerable.Range(0, Math.Max(1, HighestLevel - Math.Min(HighestLevel, w.Rarity) + 1)).Select(l => l == 0 ? "Base" : $"+{l}").ToList();
            _level = Math.Clamp(_level, 0, Math.Max(0, Levels.Count - 1));
            _count = 1;
            foreach (var p in new[] { nameof(IsWeapon), nameof(HasAffinities), nameof(Variants), nameof(Variant), nameof(Levels), nameof(Level), nameof(HasLevels), nameof(HasSpells), nameof(SpellList), nameof(HasCount), nameof(CountWanted), nameof(HasSlots), nameof(Slots), nameof(Slot), nameof(AttackText), nameof(ScalingText), nameof(IsStarred), nameof(TitleText) })
                OnPropertyChanged(p);
            if (SpellList.All(s => s.Id != Spell1)) Spell1 = WeaponOrder.Roll; // a spell of the other school
            if (SpellList.All(s => s.Id != Spell2)) Spell2 = WeaponOrder.Roll;
            Refresh(GiveCommand, ReplaceCommand, DropCommand, AddToSetCommand, StarCommand);
        }
    }

    public string TitleText => Variant is { } v && v.Name != "" ? v.Name : Selected?.Name ?? "";
    public bool IsWeapon => Selected?.Kind == ItemKind.Weapon;
    public bool HasAffinities => Variants.Count > 1;
    public bool HasSpells => Selected?.Weapon is { } w && (w.Sorceries || w.Incantations);
    public bool HasCount => Selected?.Kind == ItemKind.Goods;
    public bool HasLevels => Levels.Count > 1;
    public bool HasSlots => Selected?.Kind is ItemKind.Weapon or ItemKind.Talisman;
    public bool CanDrop => Selected?.Kind != ItemKind.Keep;

    public IReadOnlyList<WeaponVariant> Variants { get; private set; } = [];
    private WeaponVariant? _variant;
    public WeaponVariant? Variant { get => _variant; set { if (value != null && SetProperty(ref _variant, value)) { OnPropertyChanged(nameof(AttackText)); OnPropertyChanged(nameof(TitleText)); } } }

    public IReadOnlyList<string> Levels { get; private set; } = [];
    private int _level;
    public int Level { get => _level; set => SetProperty(ref _level, Math.Max(0, value)); }

    private int _count = 1;
    public int CountWanted { get => _count; set => SetProperty(ref _count, Math.Clamp(value, 1, 99)); }

    private int _slot;
    public int Slot { get => Math.Min(_slot, Slots.Count - 1); set => SetProperty(ref _slot, Math.Max(0, value)); }
    public IReadOnlyList<string> Slots => Selected?.Kind == ItemKind.Talisman ? ["Slot 1", "Slot 2"] : ["Bottom left", "Bottom middle", "Bottom right", "Top left", "Top middle", "Top right"];

    private int _art = WeaponOrder.Roll, _effect1 = WeaponOrder.Roll, _effect2 = WeaponOrder.Roll, _effect3 = WeaponOrder.Roll, _spell1 = WeaponOrder.Roll, _spell2 = WeaponOrder.Roll;
    public int Art { get => _art; set => SetProperty(ref _art, value); }
    public int Effect1 { get => _effect1; set => SetProperty(ref _effect1, value); }
    public int Effect2 { get => _effect2; set => SetProperty(ref _effect2, value); }
    public int Effect3 { get => _effect3; set => SetProperty(ref _effect3, value); }
    public int Spell1 { get => _spell1; set => SetProperty(ref _spell1, value); }
    public int Spell2 { get => _spell2; set => SetProperty(ref _spell2, value); }

    private bool _cursed;
    public bool Cursed { get => _cursed; set => SetProperty(ref _cursed, value); }

    private static readonly string[] Damage = ["Physical", "Magic", "Fire", "Lightning", "Holy"], Attributes = ["Str", "Dex", "Int", "Fai", "Arc"];
    public string AttackText => Variant == null ? "" : string.Join("   ", Variant.Attack.Select((a, i) => (a, i)).Where(x => x.a > 0 && x.i < Damage.Length).Select(x => $"{Damage[x.i]} {x.a}"));
    public string ScalingText => Selected?.Weapon == null ? "" : string.Join("   ", Selected.Weapon.Scaling.Select((s, i) => (s, i)).Where(x => x.s > 0 && x.i < Attributes.Length).Select(x => $"{Attributes[x.i]} {x.s}"));

    #endregion

    #region Giving

    private bool _busy;
    private bool CanGive => _ready && !_busy && Selected != null;

    private string _note = "";
    /// <summary>What the last order did.</summary>
    public string Note { get => _note; private set => SetProperty(ref _note, value); }

    private void SetReady(bool ready)
    {
        _ready = ready;
        Refresh(GiveCommand, ReplaceCommand, DropCommand, GiveSetCommand);
        OnPropertyChanged(nameof(ReadyText));
    }

    public string ReadyText => _ready ? "" : "Items can be given while a character is in a map.";

    private static void Refresh(params DelegateCommand[] commands)
    {
        foreach (var c in commands) c?.RaiseCanExecuteChanged();
    }

    private ItemOrder Order() => new()
    {
        Kind = Selected!.Kind, Id = IsWeapon ? Variant?.Id ?? Selected.Id : Selected.Id, Preset = Variant?.Preset ?? 0, Name = TitleText, IconId = Selected.IconId, Count = HasCount ? CountWanted : 1,
        Level = Level, Art = Art, Effects = [Effect1, Effect2, Effect3], Spells = HasSpells ? [Spell1, Spell2] : [WeaponOrder.Roll, WeaponOrder.Roll], Cursed = Cursed
    };

    private async Task Give(GiveMode mode)
    {
        if (!CanGive) return;
        var order = Order();
        var slot = Slot;
        await Work(() => Note = "", () => GiveOne(order, mode, slot) ? $"{order.Label} {(mode == GiveMode.Drop ? "lies at your feet" : "given")}" : $"{order.Name}: {_items.LastError}");
    }

    private bool GiveOne(ItemOrder o, GiveMode mode, int slot) => o.Kind switch
    {
        ItemKind.Weapon => _items.GiveWeapon(new WeaponOrder(o.Id) { Preset = o.Preset, Level = o.Level, Art = o.Art, Effects = o.Effects, Spells = o.Spells, Cursed = o.Cursed }, mode, slot),
        ItemKind.Talisman => _items.GiveTalisman(o.Id, mode, slot),
        ItemKind.Goods => _items.GiveGoods(o.Id, o.Count, mode),
        _ => _items.GiveKeep(o.Id)
    };

    private async Task Work(Action before, Func<string> work)
    {
        _busy = true;
        Refresh(GiveCommand, ReplaceCommand, DropCommand, GiveSetCommand);
        before();
        try
        {
            Note = await Task.Run(work);
        }
        finally
        {
            _busy = false;
            Refresh(GiveCommand, ReplaceCommand, DropCommand, GiveSetCommand);
        }
    }

    #endregion

    #region Starred items and sets

    public bool IsStarred => Selected != null && _stars.Contains(Selected.Key);

    private void Star()
    {
        if (!_stars.Remove(Selected!.Key)) _stars.Add(Selected.Key);
        AppPaths.SaveForMod(StarsFile, JsonSerializer.Serialize(_stars));
        OnPropertyChanged(nameof(IsStarred));
        Count();
        if (Group == Starred) Refresh();
    }

    private void ReadStars() => _stars.UnionWith(Read<List<string>>(StarsFile) ?? []);
    private void ReadSets() => Sets = new ObservableCollection<ItemSet>(Read<List<ItemSet>>(SetsFile) ?? []);
    private void KeepSets()
    {
        AppPaths.SaveForMod(SetsFile, JsonSerializer.Serialize(Sets, new JsonSerializerOptions { WriteIndented = true }));
        Refresh(GiveSetCommand, DeleteSetCommand);
    }

    private static T? Read<T>(string file) where T : class
    {
        try
        {
            return AppPaths.LoadForMod(file) is { } json ? JsonSerializer.Deserialize<T>(json) : null;
        }
        catch (JsonException)
        {
            return null; // a damaged file: as if there were none
        }
    }

    public ObservableCollection<ItemSet> Sets { get; private set; } = [];
    private ItemSet? _set;
    public ItemSet? Set { get => _set; set { if (SetProperty(ref _set, value)) { OnPropertyChanged(nameof(SetAtStart)); OnPropertyChanged(nameof(HasSet)); Refresh(GiveSetCommand, DeleteSetCommand); } } }
    public bool HasSet => Set != null;
    public bool SetAtStart { get => Set?.AtStart == true; set { if (Set == null) return; Set.AtStart = value; KeepSets(); OnPropertyChanged(); } }

    private void AddToSet()
    {
        if (Set == null) NewSet();
        if (Set == null || Selected == null) return;
        Set.Items.Add(Order());
        KeepSets();
        Note = $"{TitleText} is in “{Set.Name}”";
    }

    private void NewSet()
    {
        var name = MsgBox.ShowInput("Name of the set", $"Set {Sets.Count + 1}", "New set").Trim();
        if (name == "") return;
        var set = Sets.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (set == null) Sets.Add(set = new ItemSet { Name = name });
        Set = set;
        KeepSets();
    }

    private void DeleteSet()
    {
        if (Set == null || !MsgBox.ShowYesNo($"Delete the set “{Set.Name}”?", "Sets")) return;
        Sets.Remove(Set);
        Set = Sets.FirstOrDefault();
        KeepSets();
    }

    /// <summary>Gives everything of a set: weapons and talismans into the free slots, what has no room lands on the ground.</summary>
    public async Task GiveOrders(IReadOnlyList<ItemOrder> orders, bool replace = false)
    {
        if (!_ready || _busy || orders.Count == 0) return;
        await Work(() => Note = "", () =>
        {
            const int weaponSlots = 6, talismanSlots = 2;
            int given = 0, weapon = 0, talisman = 0;
            foreach (var o in orders)
            {
                var slot = o.Kind == ItemKind.Weapon ? weapon++ : o.Kind == ItemKind.Talisman ? talisman++ : 0;
                var most = o.Kind == ItemKind.Weapon ? weaponSlots : talismanSlots;
                var mode = replace && HasSlot(o) && slot < most ? GiveMode.Replace : GiveMode.Give;
                if (GiveOne(o, mode, Math.Min(slot, most - 1))) given++; // one too many looks for a free slot, then lies on the ground
            }

            return given == orders.Count ? $"{given} items given" : $"{given} of {orders.Count} items given: {_items.LastError}";
        });

        static bool HasSlot(ItemOrder o) => o.Kind is ItemKind.Weapon or ItemKind.Talisman;
    }

    /// <summary>Six weapons and two talismans by the dice, as a run could give them, in place of what the player carries; the game puts that at
    /// his feet.</summary>
    public void GiveRandomLoadout()
    {
        var d = Pack.Current.Data;
        ItemOrder Weapon(WeaponInfo w)
        {
            var found = w.Variants.Where(v => v.Preset > 0).ToList();
            var v = found[Random.Shared.Next(found.Count)];
            return new ItemOrder { Kind = ItemKind.Weapon, Id = v.Id, Preset = v.Preset, Name = v.Name == "" ? w.Name : v.Name, IconId = w.Icon, Level = HighestLevel - Math.Min(HighestLevel, w.Rarity) };
        }

        var weapons = d.Weapons.Where(w => w.Cut == "" && w.Rarity >= 1 && w.Variants.Any(v => v.Preset > 0)).OrderBy(_ => Random.Shared.Next()).Take(6).Select(Weapon);
        var talismans = d.Talismans.Where(t => t.Cut == "").OrderBy(_ => Random.Shared.Next()).Take(2).Select(t => new ItemOrder { Kind = ItemKind.Talisman, Id = t.Id, Name = t.Name, IconId = t.Icon });
        _ = GiveOrders([.. weapons, .. talismans], true);
    }

    private async Task GiveStartSets()
    {
        SetReady(true); // the map has just faded in
        var orders = Sets.Where(s => s.AtStart).SelectMany(s => s.Items).ToList();
        await GiveOrders(orders, true);
    }

    #endregion
}
