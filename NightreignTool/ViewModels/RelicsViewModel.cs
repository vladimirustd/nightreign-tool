using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Data;
using System.Windows.Media;
using NightreignTool.Controls;
using NightreignTool.Core;
using NightreignTool.Enums;
using NightreignTool.GameData;
using NightreignTool.Interfaces;
using NightreignTool.Services;
using NightreignTool.Utilities;

namespace NightreignTool.ViewModels;

/// <summary>A relic of the player as the page shows it.</summary>
public sealed class RelicLine(OwnedRelic relic)
{
    private static readonly string[] Colors = ["Red", "Blue", "Yellow", "Green", "White"];
    private readonly RelicInfo? _info = RelicsViewModel.Kinds.GetValueOrDefault(relic.Id);

    public OwnedRelic Relic { get; } = relic;
    public string Name => _info?.Name ?? $"Relic {Relic.Id}";
    public int Color => _info?.Color ?? -1;
    public bool Deep => _info?.Deep == true;
    public string Sub => $"{ColorName(Color)}{(Deep ? ", deep" : "")}";
    public string EffectsText { get; } = string.Join("\n", relic.Effects.Where(e => e > 0).Select(RelicsViewModel.EffectName).Concat(relic.Curses.Where(c => c > 0).Select(c => "Curse: " + RelicsViewModel.EffectName(c))));
    public ImageSource? Icon => _info == null ? null : Pack.Current.Item(_info.Icon);

    private string? _plain;
    /// <summary>What the search reads.</summary>
    public string Plain => _plain ??= NameSearch.Plain($"{Name} {EffectsText}");

    public static string ColorName(int color) => color >= 0 && color < Colors.Length ? Colors[color] : "";
}

/// <summary>One of the six slots.</summary>
public sealed class RelicSlot : BaseViewModel
{
    public required int Number { get; init; }
    private RelicLine? _line;
    public RelicLine? Line { get => _line; set { if (SetProperty(ref _line, value)) OnPropertyChanged(nameof(Text)); } }
    private string _color = "";
    public string Color { get => _color; set { if (SetProperty(ref _color, value)) OnPropertyChanged(nameof(Text)); } }
    public string Title => Number < 3 ? $"Slot {Number + 1}" : $"Deep {Number - 2}";
    public string Text => $"{Title}{(Color == "" ? "" : $" ({Color.ToLowerInvariant()})")}: {(Line == null ? "empty" : $"{Line.Name}\n{Line.EffectsText}")}";
    private bool _isChosen;
    public bool IsChosen { get => _isChosen; set => SetProperty(ref _isChosen, value); }
}

public sealed class PresetLine(RelicPreset preset)
{
    public RelicPreset Preset { get; } = preset;
    public string Name => Preset.Name == "" ? $"Preset {Preset.Place + 1}" : Preset.Name;
    public string Sub => $"{RelicsViewModel.HeroName(Preset.Hero)}, {RelicsViewModel.VesselName(Preset.Vessel)}";
}

/// <summary>Relics, vessels and presets while the game runs: chosen as in the Relic Rites, also in the middle of an expedition.</summary>
public sealed class RelicsViewModel : BaseViewModel
{
    private const int AsRolled = -2, None = -1;
    internal static readonly Dictionary<int, RelicInfo> Kinds = [];
    private static readonly Dictionary<int, EffectInfo> EffectsById = [];

    private readonly RelicService _relics;
    private readonly Random _dice;
    private List<RelicLine> _owned = [];
    private bool _ready, _busy;
    private int _hero;

    public RelicsViewModel(RelicService relics, IStateService states, Random? dice = null)
    {
        (_relics, _dice) = (relics, dice ?? new Random());
        var d = Pack.Current.Data;
        foreach (var r in d.Relics) Kinds.TryAdd(r.Id, r);
        foreach (var e in d.Effects) EffectsById.TryAdd(e.Id, e);
        Slots = Enumerable.Range(0, RelicService.SlotCount).Select(i => new RelicSlot { Number = i }).ToList();
        View = new ListCollectionView(_owned);
        MakeLists(d);

        RefreshCommand = new DelegateCommand(() => _ = Work(() => ""), () => CanAct);
        ApplyPresetCommand = new DelegateCommand(() => Apply(Preset?.Preset), () => CanAct && Preset != null);
        ChooseVesselCommand = new DelegateCommand(ChooseVessel, () => CanAct && Vessel > 0);
        UseCommand = new DelegateCommand(() => Use(Selected), () => CanAct && Selected != null);
        EmptyCommand = new DelegateCommand(() => Use(null), () => CanAct);
        SlotCommand = new DelegateCommand(o => { if (o is RelicSlot s) Slot = s.Number; });
        MakeCommand = new DelegateCommand(() => Make(false), () => CanAct && MakeKind > 0);
        MakeAndUseCommand = new DelegateCommand(() => Make(true), () => CanAct && MakeKind > 0);
        BackCommand = new DelegateCommand(Back, () => CanAct);
        RandomCommand = new DelegateCommand(Shuffle, () => CanAct);
        Slot = 0;

        states.Subscribe(State.FadedIn, () =>
        {
            SetReady(true);
            _ = Work(() => "");
        });
        states.Subscribe(State.NotLoaded, () => SetReady(false));
    }

    public DelegateCommand RefreshCommand { get; }
    public DelegateCommand ApplyPresetCommand { get; }
    public DelegateCommand ChooseVesselCommand { get; }
    public DelegateCommand UseCommand { get; }
    public DelegateCommand EmptyCommand { get; }
    public DelegateCommand SlotCommand { get; }
    public DelegateCommand MakeCommand { get; }
    public DelegateCommand MakeAndUseCommand { get; }
    public DelegateCommand BackCommand { get; }
    public DelegateCommand RandomCommand { get; }

    /// <summary>A hotkey changed something; the text says what.</summary>
    public event Action<string>? Happened;

    #region Names

    public static string EffectName(int id) => EffectsById.TryGetValue(id, out var e) ? e.Name : $"Effect {id}";
    public static string HeroName(int id) => Pack.Current.Data.Heroes.FirstOrDefault(h => h.Id == id)?.Name ?? $"Hero {id}";
    public static string VesselName(int id) => Pack.Current.Data.Vessels.FirstOrDefault(v => v.Id == id)?.Name ?? $"vessel {id}";

    #endregion

    #region State

    private bool CanAct => _ready && !_busy;
    public string ReadyText => _ready ? "" : "Relics can be changed while a character is in a map: at the Roundtable and during an expedition.";

    private string _note = "";
    public string Note { get => _note; private set => SetProperty(ref _note, value); }

    private void SetReady(bool ready)
    {
        _ready = ready;
        Update();
        OnPropertyChanged(nameof(ReadyText));
    }

    private void Update()
    {
        foreach (var c in new[] { RefreshCommand, ApplyPresetCommand, ChooseVesselCommand, UseCommand, EmptyCommand, MakeCommand, MakeAndUseCommand, BackCommand, RandomCommand }) c?.RaiseCanExecuteChanged();
    }

    /// <summary>Does something in the game, then reads everything again. The text is what came of it.</summary>
    private async Task Work(Func<string> work, bool tell = false)
    {
        if (!CanAct) return;
        _busy = true;
        Update();
        try
        {
            var (text, owned, inUse, presets, hero, vessel) = await Task.Run(() =>
            {
                var said = work();
                var h = _relics.CurrentHero;
                return (said, _relics.Owned(), _relics.InUse(), _relics.AllPresets(), h, _relics.VesselOf(h));
            });
            Show(owned, inUse, presets, hero, vessel);
            Note = text;
            if (tell && text != "") Happened?.Invoke(text);
        }
        finally
        {
            _busy = false;
            Update();
        }
    }

    private void Show(List<OwnedRelic> owned, int[] inUse, List<RelicPreset> presets, int hero, int vessel)
    {
        var chosen = Selected?.Relic.Handle;
        _owned = owned.Select(r => new RelicLine(r)).OrderBy(l => l.Deep).ThenBy(l => l.Name).ThenBy(l => l.Relic.Index).ToList();
        View = new ListCollectionView(_owned) { Filter = Fits };
        OnPropertyChanged(nameof(View));
        OnPropertyChanged(nameof(FoundText));
        Selected = _owned.FirstOrDefault(l => l.Relic.Handle == chosen);

        var colors = Pack.Current.Data.Vessels.FirstOrDefault(v => v.Id == vessel)?.Slots ?? [];
        for (var i = 0; i < Slots.Count; i++)
        {
            Slots[i].Line = inUse[i] < 0 ? null : _owned.FirstOrDefault(l => l.Relic.Index == inUse[i]);
            Slots[i].Color = i < colors.Length ? RelicLine.ColorName(colors[i]) : "";
        }

        var kept = Preset?.Preset.Place;
        _hero = hero;
        _allPresets = presets.OrderBy(p => p.Recency).Select(p => new PresetLine(p)).ToList();
        SortPresets();
        Preset = Presets.FirstOrDefault(p => p.Preset.Place == kept) ?? Presets.FirstOrDefault();

        VesselLines = Pack.Current.Data.Vessels.Where(v => v.Hero == hero || v.Hero == EveryHero).Select(v => new PickLine(v.Id, v.Name, string.Join(", ", v.Slots.Select(RelicLine.ColorName)))).ToList();
        OnPropertyChanged(nameof(VesselLines));
        Vessel = vessel;
        OnPropertyChanged(nameof(HeroText));
    }

    private const int EveryHero = 11;
    public string HeroText => _hero == 0 ? "" : $"{HeroName(_hero)}, {VesselName(Vessel)}";

    #endregion

    #region Slots and presets

    public IReadOnlyList<RelicSlot> Slots { get; }

    private int _slot = -1;
    /// <summary>The slot the next relic goes into.</summary>
    public int Slot
    {
        get => _slot;
        set
        {
            if (!SetProperty(ref _slot, value)) return;
            foreach (var s in Slots) s.IsChosen = s.Number == value;
        }
    }

    private List<PresetLine> _allPresets = [];
    public IReadOnlyList<PresetLine> Presets { get; private set; } = [];

    private bool _everyHero;
    public bool ShowsEveryHero { get => _everyHero; set { if (SetProperty(ref _everyHero, value)) SortPresets(); } }

    private void SortPresets()
    {
        Presets = _allPresets.Where(p => ShowsEveryHero || p.Preset.Hero == _hero).ToList();
        OnPropertyChanged(nameof(Presets));
    }

    private PresetLine? _preset;
    public PresetLine? Preset { get => _preset; set { if (SetProperty(ref _preset, value)) Update(); } }

    public IReadOnlyList<PickLine> VesselLines { get; private set; } = [];
    private int _vessel;
    public int Vessel { get => _vessel; set { if (SetProperty(ref _vessel, value)) Update(); } }

    private bool _stays;
    /// <summary>A relic put into a slot also goes into the vessel in the save, as in the Relic Rites.</summary>
    public bool Stays { get => _stays; set => SetProperty(ref _stays, value); }

    /// <summary>A preset of the hero, as the menu applies it; one of another hero lends its relics for now.</summary>
    private void Apply(RelicPreset? preset)
    {
        if (preset == null) return;
        _ = Work(() => ApplyNow(preset));
    }

    private string ApplyNow(RelicPreset preset)
    {
        var name = new PresetLine(preset).Name;
        var own = _relics.Owned();
        if (preset.Hero == _relics.CurrentHero)
        {
            _stepped = preset.Place; // the next step goes on from here
            var problem = SaveBackup.Once();
            return problem != "" ? $"{name}: {problem}" : _relics.Choose(preset.Vessel, preset.Relics) ? $"Preset “{name}”" : $"{name}: {_relics.LastError}";
        }

        var places = preset.Relics.Select(h => own.FirstOrDefault(r => r.Handle == h)?.Index ?? -1).ToArray();
        return _relics.Use(places) ? $"“{name}” of {HeroName(preset.Hero)}, for now" : $"{name}: {_relics.LastError}";
    }

    /// <summary>The next or the previous preset of the hero, for a hotkey.</summary>
    public void Step(int by)
    {
        var place = Preset?.Preset.Place ?? -1;
        _ = Work(() =>
        {
            var all = _relics.AllPresets().Where(p => p.Hero == _relics.CurrentHero).OrderBy(p => p.Place).ToList();
            if (all.Count == 0) return "This hero has no presets";
            var now = _stepped >= 0 ? _stepped : place;
            var at = all.FindIndex(p => p.Place == now);
            var next = all[((at < 0 ? by > 0 ? 0 : all.Count - 1 : at + by) + all.Count) % all.Count];
            _stepped = next.Place;
            return ApplyNow(next);
        }, true);
    }

    private int _stepped = -1; // the preset that was put on last, by a step or on the page

    private void ChooseVessel()
    {
        var vessel = Vessel;
        _ = Work(() => SaveBackup.Once() is var problem && problem != "" ? problem : _relics.Choose(vessel, null) ? $"{VesselName(vessel)}, with the relics that lie in it" : _relics.LastError);
    }

    private void Use(RelicLine? line)
    {
        var (slot, stays) = (Slot, Stays);
        _ = Work(() =>
        {
            if (stays && SaveBackup.Once() is var problem && problem != "") return problem;
            if (!_relics.Use(slot, line?.Relic.Index ?? -1) || stays && !KeepInVessel(slot)) return _relics.LastError;
            return line == null ? $"{Slots[slot].Title} is empty" : $"{line.Name} is in {Slots[slot].Title.ToLowerInvariant()}{(stays ? "" : ", for now")}";
        });
    }

    /// <summary>Writes the relic of one slot into the hero's vessel. The others there stay as the save has them; what is in use only for now
    /// stays in use.</summary>
    private bool KeepInVessel(int slot)
    {
        var now = _relics.InUse();
        if (!_relics.FromVessel()) return false;
        var own = _relics.Owned();
        var kept = InVessel(_relics.InUse().Select(HandleOf).ToArray(), slot, HandleOf(now[slot]));
        return _relics.Choose(_relics.VesselOf(_relics.CurrentHero), kept) && (_relics.InUse().SequenceEqual(now) || _relics.Use(now));

        uint HandleOf(int index) => own.FirstOrDefault(r => r.Index == index)?.Handle ?? 0;
    }

    /// <summary>The vessel's relics with another one in this slot (0: empty). One relic has one slot: when it lies in another one, they change places.</summary>
    public static uint[] InVessel(uint[] relics, int slot, uint relic)
    {
        var all = (uint[])relics.Clone();
        if (relic != 0 && Array.IndexOf(all, relic) is var other and >= 0) all[other] = all[slot];
        all[slot] = relic;
        return all;
    }

    public void Back() => _ = Work(() => _relics.FromVessel() ? "The vessel's own relics again" : _relics.LastError, true);

    /// <summary>Three normal and three deep relics, whatever their colors.</summary>
    public void Shuffle() => _ = Work(() =>
    {
        var own = _relics.Owned().OrderBy(_ => _dice.Next()).ToLookup(r => Kinds.TryGetValue(r.Id, out var k) && k.Deep);
        int[] Three(bool deep) => [.. own[deep].Take(3).Select(r => r.Index).Concat([-1, -1, -1]).Take(3)];
        return _relics.Use([.. Three(false), .. Three(true)]) ? "Six relics by the dice, for now" : _relics.LastError;
    }, true);

    #endregion

    #region The player's relics

    public ListCollectionView View { get; private set; }
    public string FoundText => _owned.Count == 0 ? "" : View.Count == 0 ? "Nothing fits" : $"{View.Count} relics";

    private string _find = "";
    public string Find { get => _find; set { if (SetProperty(ref _find, value)) Refresh(); } }

    public IReadOnlyList<string> ColorNames { get; } = ["Any color", "Red", "Blue", "Yellow", "Green", "White"];
    private int _color;
    public int Color { get => _color; set { if (SetProperty(ref _color, Math.Max(0, value))) Refresh(); } }

    public IReadOnlyList<string> DepthNames { get; } = ["Normal and deep", "Normal", "Deep"];
    private int _depth;
    public int Depth { get => _depth; set { if (SetProperty(ref _depth, Math.Max(0, value))) Refresh(); } }

    private string[] _words = [];

    private void Refresh()
    {
        _words = NameSearch.Words(Find);
        View.Refresh();
        OnPropertyChanged(nameof(FoundText));
    }

    private bool Fits(object o)
    {
        var l = (RelicLine)o;
        return (Color == 0 || l.Color == Color - 1) && (Depth == 0 || l.Deep == (Depth == 2))
               && _words.All(w => l.Plain.Contains(w, StringComparison.Ordinal) || l.Relic.Id.ToString() == w);
    }

    private RelicLine? _selected;
    public RelicLine? Selected { get => _selected; set { if (SetProperty(ref _selected, value)) Update(); } }

    #endregion

    #region Making one

    public IReadOnlyList<PickLine> KindLines { get; private set; } = [];
    public IReadOnlyList<PickLine> EffectLines { get; private set; } = [];
    public IReadOnlyList<PickLine> CurseLines { get; private set; } = [];

    private void MakeLists(ModData d)
    {
        KindLines = d.Relics.OrderBy(r => r.Cut == "").ThenBy(r => r.Name).ThenBy(r => r.Id)
            .Select(r => new PickLine(r.Id, r.Name, string.Join(" · ", new[] { RelicLine.ColorName(r.Color) + (r.Deep ? ", deep" : ""), $"ID {r.Id}", r.Cut }.Where(s => s != "")), () => Pack.Current.Item(r.Icon), r.Cut == "" ? "" : "unfinished unobtainable"))
            .ToList();
        PickLine[] first = [new(AsRolled, "As the game rolls it", "From the relic's own list"), new(None, "None", "")];
        EffectLines = [.. first, .. Lines(d.Effects.Where(e => e.Relic && !e.Curse))];
        CurseLines = [.. first, .. Lines(d.Effects.Where(e => e.Curse))];
        _makeKind = KindLines.FirstOrDefault()?.Id ?? 0;

        static IEnumerable<PickLine> Lines(IEnumerable<EffectInfo> effects) => effects.OrderBy(e => e.Name).ThenBy(e => e.Id).Select(e => new PickLine(e.Id, e.Name, e.Text, () => Pack.Current.Status(e.Icon), e.Row));
    }

    private int _makeKind;
    public int MakeKind { get => _makeKind; set { if (SetProperty(ref _makeKind, value)) Update(); } }
    private readonly int[] _make = [AsRolled, AsRolled, AsRolled, AsRolled, AsRolled, AsRolled];
    public int Effect1 { get => _make[0]; set => SetProperty(ref _make[0], value); }
    public int Effect2 { get => _make[1]; set => SetProperty(ref _make[1], value); }
    public int Effect3 { get => _make[2]; set => SetProperty(ref _make[2], value); }
    public int Curse1 { get => _make[3]; set => SetProperty(ref _make[3], value); }
    public int Curse2 { get => _make[4]; set => SetProperty(ref _make[4], value); }
    public int Curse3 { get => _make[5]; set => SetProperty(ref _make[5], value); }

    private void Make(bool use)
    {
        if (!Kinds.TryGetValue(MakeKind, out var kind)) return;
        var (effects, curses) = Roll(kind, _make, _dice);
        var (slot, stays) = (Slot, Stays);
        _ = Work(() =>
        {
            if (SaveBackup.Once() is var problem && problem != "") return problem;
            var index = _relics.Make(kind.Id, effects, curses);
            if (index < 0) return $"{kind.Name}: {_relics.LastError}";
            if (!use) return $"{kind.Name} is in your relic box";
            return _relics.Use(slot, index) && (!stays || KeepInVessel(slot)) ? $"{kind.Name} is made and in {Slots[slot].Title.ToLowerInvariant()}" : _relics.LastError;
        });
    }

    /// <summary>The chosen effects, the open ones drawn from the relic's own weighted lists: no two of one kind, in the game's order.</summary>
    public static (int[] Effects, int[] Curses) Roll(RelicInfo kind, IReadOnlyList<int> wanted, Random dice)
    {
        var pools = Pack.Current.Data.RelicPools;
        var taken = wanted.Where(w => w > 0).Select(KindOf).ToHashSet();
        var got = new int[6];
        for (var i = 0; i < got.Length; i++)
        {
            got[i] = wanted[i] == AsRolled ? None : wanted[i];
            if (wanted[i] != AsRolled || i >= kind.Pools.Length || !pools.TryGetValue(kind.Pools[i], out var pool)) continue;
            var open = Enumerable.Range(0, pool.Length / 2).Select(k => (Id: pool[2 * k], Weight: pool[2 * k + 1])).Where(e => e.Id > 0 && e.Weight > 0 && !taken.Contains(KindOf(e.Id))).ToList();
            if (open.Count == 0) continue;
            var at = dice.Next(open.Sum(e => e.Weight));
            got[i] = open.First(e => (at -= e.Weight) < 0).Id;
            taken.Add(KindOf(got[i]));
        }

        // a curse stays beside its effect while the effects are put in order
        var order = Enumerable.Range(0, 3).OrderBy(i => got[i] <= 0).ThenBy(i => EffectsById.TryGetValue(got[i], out var e) ? e.Order : 0).ToArray();
        return (order.Select(i => got[i]).ToArray(), order.Select(i => got[i + 3]).ToArray());

        static int KindOf(int effect) => EffectsById.TryGetValue(effect, out var e) && e.Kind > 0 ? e.Kind : effect;
    }

    #endregion
}
