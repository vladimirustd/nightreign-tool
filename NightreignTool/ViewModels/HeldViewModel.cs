using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using NightreignTool.Controls;
using NightreignTool.Core;
using NightreignTool.Enums;
using NightreignTool.GameData;
using NightreignTool.Interfaces;
using NightreignTool.Services;

namespace NightreignTool.ViewModels;

/// <summary>One of the six weapon slots as the editor shows it.</summary>
public sealed record HeldLine(int Slot, string Place, HeldWeapon? Weapon, WeaponInfo? Info)
{
    public string Name => Weapon == null ? "Empty" : Info?.Variants.FirstOrDefault(v => v.Id == Weapon.Id)?.Name is { Length: > 0 } own ? own : Info?.Name ?? $"Weapon {Weapon.Id}";
    public ImageSource? Icon => Info == null ? null : Pack.Current.Item(Info.Icon);
    public int Rarity => Info?.Rarity ?? 0;
    public bool IsThere => Weapon != null;
}

/// <summary>The item editor: a weapon the player already carries gets other effects, another skill or other spells, and stays where it is.</summary>
public sealed class HeldViewModel : BaseViewModel
{
    private static readonly string[] Places = ["Bottom left", "Bottom middle", "Bottom right", "Top left", "Top middle", "Top right"];
    private static readonly int[] Shown = [3, 4, 5, 0, 1, 2]; // as in the game: the upper row first

    private readonly IItemService _items;
    private readonly Dictionary<uint, HeldWeapon> _before = []; // by handle, as each was before the first change
    private readonly Dictionary<int, WeaponInfo> _info = Pack.Current.Data.Weapons.SelectMany(w => w.Variants.Select(v => (v.Id, w)).Append((w.Id, w))).DistinctBy(x => x.Id).ToDictionary(x => x.Id, x => x.w);
    private bool _ready, _busy;

    public HeldViewModel(IItemService items, IStateService states)
    {
        _items = items;
        ChangeCommand = new DelegateCommand(() => _ = Change(Wanted()), () => _ready && !_busy && Chosen != null);
        BackCommand = new DelegateCommand(() => _ = Change(_before[Chosen!.Handle]), () => _ready && !_busy && Chosen is { } c && _before.ContainsKey(c.Handle));
        DropCommand = new DelegateCommand(() => _ = DropCopy(), () => _ready && !_busy && Chosen != null);
        MakeLines();
        Slots = Shown.Select(s => new HeldLine(s, Places[s], null, null)).ToList();
        states.Subscribe(State.FadedIn, () => SetReady(true));
        states.Subscribe(State.NotLoaded, () => SetReady(false));
    }

    public DelegateCommand ChangeCommand { get; }
    public DelegateCommand BackCommand { get; }
    public DelegateCommand DropCommand { get; }

    #region The slots

    public IReadOnlyList<HeldLine> Slots { get; private set; }

    private int _index;
    /// <summary>The place in <see cref="Slots"/>.</summary>
    public int Index
    {
        get => _index;
        set
        {
            if (value < 0 || !SetProperty(ref _index, value)) return;
            Note = "";
            Take();
        }
    }

    private HeldLine Line => Slots[Index];
    private HeldWeapon? Chosen => Line.Weapon;

    /// <summary>Looks what the player carries. What is set up in the boxes stays, unless another weapon lies in the slot now.</summary>
    public void Look()
    {
        if (_busy) return;
        var now = Shown.Select(s => _ready ? _items.Held(s) : null).Select((w, i) => new HeldLine(Shown[i], Places[Shown[i]], w, w == null ? null : _info.GetValueOrDefault(w.Id))).ToList();
        if (now.Zip(Slots).All(x => x.First.Weapon?.IsSame(x.Second.Weapon) ?? x.Second.Weapon == null)) return;
        var (before, index) = (Chosen, _index);
        Slots = now;
        OnPropertyChanged(nameof(Slots));
        _index = index; // the list of the page forgets its choice with its lines
        OnPropertyChanged(nameof(Index));
        if (Chosen?.Handle != before?.Handle) Take();
        Refresh();
    }

    /// <summary>The boxes show what the chosen weapon has now.</summary>
    private void Take()
    {
        var w = Chosen;
        MakeLines();
        (Art, Effect1, Effect2, Effect3) = (w?.Art ?? WeaponOrder.None, w?.Effects[0] ?? WeaponOrder.None, w?.Effects[1] ?? WeaponOrder.None, w?.Effects[2] ?? WeaponOrder.None);
        (Spell1, Spell2) = (w?.Spells[0] ?? WeaponOrder.None, w?.Spells[1] ?? WeaponOrder.None);
        foreach (var p in new[] { nameof(TitleText), nameof(SubText), nameof(HasWeapon), nameof(HasSpells), nameof(HintText) }) OnPropertyChanged(p);
        Refresh();
    }

    private void SetReady(bool ready)
    {
        _ready = ready;
        if (!ready) _before.Clear();
        Look();
        OnPropertyChanged(nameof(HintText));
        Refresh();
    }

    public string TitleText => Chosen == null ? "" : Line.Name;
    public string SubText => Chosen == null ? "" : $"{Line.Info?.TypeName}{(Chosen.Level > 0 ? $", +{Chosen.Level}" : "")} · {Line.Place}";
    public bool HasWeapon => Chosen != null;
    public bool HasSpells => Line.Info is { } i && (i.Sorceries || i.Incantations);
    public string HintText => !_ready ? "Your weapons are shown while a character is in a map." : Chosen == null ? "Nothing is in this slot." : "";

    #endregion

    #region What it shall be

    private bool _areAllEffects;
    /// <summary>Relics' effects too; the game itself never puts them on a weapon.</summary>
    public bool AreAllEffects { get => _areAllEffects; set { if (SetProperty(ref _areAllEffects, value)) MakeLines(); } }

    public IReadOnlyList<PickLine> Arts { get; private set; } = [];
    public IReadOnlyList<PickLine> Effects { get; private set; } = [];
    public IReadOnlyList<PickLine> Spells { get; private set; } = [];

    private void MakeLines()
    {
        var d = Pack.Current.Data;
        var w = Slots == null ? null : Chosen;
        Arts = [new PickLine(WeaponOrder.None, "The weapon's own", ""), .. d.Arts.Select(a => new PickLine(a.Id, a.Name, a.Fp > 0 ? $"{a.Fp} FP" : "", () => Pack.Current.Item(a.Icon))), .. Unknown("Skill", [w?.Art ?? -1], d.Arts.Select(a => a.Id))];
        var fit = d.Effects.Where(e => e.Weapon || AreAllEffects || w?.Effects.Contains(e.Id) == true).ToList();
        Effects =
        [
            new PickLine(WeaponOrder.None, "None", ""),
            .. fit.OrderBy(e => !e.Weapon).ThenBy(e => e.Curse).ThenBy(e => e.Name).Select(e => new PickLine(e.Id, e.Name, (e.Weapon ? "" : "Of relics. ") + (e.Curse ? "Curse. " : "") + e.Text, () => Pack.Current.Status(e.Icon), e.Row)),
            .. Unknown("Effect", w?.Effects ?? [], fit.Select(e => e.Id))
        ];
        var info = Slots == null ? null : Line.Info;
        var spells = d.Spells.Where(s => info is { Sorceries: true, Incantations: true } || (info?.Incantations == true) == s.Incantation).ToList();
        Spells = [new PickLine(WeaponOrder.None, "None", ""), .. spells.OrderBy(s => s.Name).Select(s => new PickLine(s.Id, s.Name, $"{s.Fp} FP", () => Pack.Current.Item(s.Icon))), .. Unknown("Spell", w?.Spells ?? [], spells.Select(s => s.Id))];
        foreach (var p in new[] { nameof(Arts), nameof(Effects), nameof(Spells) }) OnPropertyChanged(p);

        // what the data does not know is kept, not lost
        static IEnumerable<PickLine> Unknown(string what, IEnumerable<int> has, IEnumerable<int> known) => has.Where(i => i > 0).Except(known).Select(i => new PickLine(i, $"{what} {i}", "Not in the tool's data"));
    }

    private int _art = WeaponOrder.None, _effect1 = WeaponOrder.None, _effect2 = WeaponOrder.None, _effect3 = WeaponOrder.None, _spell1 = WeaponOrder.None, _spell2 = WeaponOrder.None;
    public int Art { get => _art; set => SetProperty(ref _art, value); }
    public int Effect1 { get => _effect1; set => SetProperty(ref _effect1, value); }
    public int Effect2 { get => _effect2; set => SetProperty(ref _effect2, value); }
    public int Effect3 { get => _effect3; set => SetProperty(ref _effect3, value); }
    public int Spell1 { get => _spell1; set => SetProperty(ref _spell1, value); }
    public int Spell2 { get => _spell2; set => SetProperty(ref _spell2, value); }

    private HeldWeapon Wanted() => Chosen! with { Art = Art, Effects = [Effect1, Effect2, Effect3], Spells = HasSpells ? [Spell1, Spell2] : Chosen!.Spells };

    #endregion

    #region Changing

    private string _note = "";
    public string Note { get => _note; private set => SetProperty(ref _note, value); }

    private async Task Change(HeldWeapon to)
    {
        var (was, slot, name) = (Chosen!, Line.Slot, Line.Name);
        if (!await Work(() => _items.Change(slot, to), $"{name} is changed")) return;
        if (_before.TryGetValue(was.Handle, out var first) && to.IsSame(first)) _before.Remove(was.Handle);
        else _before.TryAdd(was.Handle, was);
        Look();
        Take();
    }

    /// <summary>A teammate's bag lies in his own game: what he can get is a weapon on the ground.</summary>
    private Task DropCopy()
    {
        var w = Wanted();
        return Work(() => _items.GiveWeapon(new WeaponOrder(w.Id) { Level = w.Level, Art = w.Art, Effects = w.Effects, Spells = w.Spells }, GiveMode.Drop), $"A copy of {Line.Name} lies at your feet, as it is set up here");
    }

    private async Task<bool> Work(Func<bool> work, string done)
    {
        _busy = true;
        Refresh();
        try
        {
            var ok = await Task.Run(work);
            Note = ok ? done : $"Nothing was changed: {_items.LastError}";
            return ok;
        }
        finally
        {
            _busy = false;
            Refresh();
        }
    }

    private void Refresh()
    {
        foreach (var c in new[] { ChangeCommand, BackCommand, DropCommand }) c?.RaiseCanExecuteChanged();
    }

    #endregion
}
