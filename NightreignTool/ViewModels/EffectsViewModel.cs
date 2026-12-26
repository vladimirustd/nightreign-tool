using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using NightreignTool.Core;
using NightreignTool.Enums;
using NightreignTool.GameData;
using NightreignTool.Interfaces;
using NightreignTool.Utilities;

namespace NightreignTool.ViewModels;

/// <summary>Something that can be put on the player: one or more SpEffects under one name.</summary>
public sealed class EffectLine : BaseViewModel
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public required string Group { get; init; }
    public string Text { get; init; } = "";
    public string Row { get; init; } = "";
    public int IconId { get; init; }
    public bool IsNew { get; init; }
    public required int[] Status { get; init; }
    public ImageSource? Icon => Pack.Current.Status(IconId);
    public string Ids => string.Join(", ", Status);

    private string? _plain;
    /// <summary>What the search reads.</summary>
    public string Plain => _plain ??= NameSearch.Plain($"{Name} {Row} {Text}");

    private bool _isOn;
    public bool IsOn { get => _isOn; set => SetProperty(ref _isOn, value); }

    private bool _isKept;
    public bool IsKept { get => _isKept; set => SetProperty(ref _isKept, value); }
}

/// <summary>An effect the player carries now.</summary>
public sealed record ActiveEffect(int Id, string Name, ImageSource? Icon, string Left);

/// <summary>Powers, weapon and relic effects and every SpEffect of the game, put on the player and taken off again.</summary>
public sealed class EffectsViewModel : BaseViewModel
{
    private const string Powers = "Powers", Weapon = "Weapon effects", Relic = "Relic effects", Curses = "Curses", All = "All special effects", Kept = "Kept on", KeptFile = "kept_effects.json";
    private const int LookEveryTicks = 10;

    private readonly ISpEffectService _effects;
    private readonly IPlayerService _player;
    private readonly List<EffectLine> _all = [];
    private readonly Dictionary<int, (string Name, int Icon)> _names = new();
    private readonly HashSet<string> _kept = [];
    private bool _ready;
    private int _tick;

    public EffectsViewModel(ISpEffectService effects, IPlayerService player, IStateService states, IGameTickService ticks)
    {
        (_effects, _player) = (effects, player);
        Load();
        View = new ListCollectionView(_all) { Filter = Fits };
        states.Subscribe(State.FadedIn, () => SetReady(true));
        states.Subscribe(State.NotLoaded, () => SetReady(false));
        ticks.Subscribe(Tick);
        ApplyCommand = new DelegateCommand(() => Put(true), () => _ready && Selected != null);
        RemoveCommand = new DelegateCommand(() => Put(false), () => _ready && Selected != null);
        KeepCommand = new DelegateCommand(Keep, () => Selected != null);
        RemoveActiveCommand = new DelegateCommand(o =>
        {
            if (!_ready || o is not ActiveEffect a) return;
            _effects.RemoveSpEffect(_player.GetPlayerIns(), (uint)a.Id);
            Look();
        });
        Group = Powers;
    }

    public DelegateCommand ApplyCommand { get; }
    public DelegateCommand RemoveCommand { get; }
    public DelegateCommand KeepCommand { get; }
    public ICommand RemoveActiveCommand { get; }

    #region The list

    public ListCollectionView View { get; }
    public IReadOnlyList<ItemsViewModel.GroupLine> Groups { get; private set; } = [];

    private void Load()
    {
        var d = Pack.Current.Data;
        _all.AddRange(d.Powers.Where(p => p.Status > 0).Select(p => new EffectLine { Key = $"p{p.Id}", Name = p.Name, Group = Powers, Text = p.Text, IconId = p.Icon, IsNew = p.New, Status = [p.Status] }));
        foreach (var e in d.Effects.Where(e => e.Status.Length > 0 && (e.Weapon || e.Relic || e.Curse)))
            _all.Add(new EffectLine { Key = $"e{e.Id}", Name = e.Name, Group = e.Curse ? Curses : e.Weapon ? Weapon : Relic, Text = e.Text, Row = e.Row, IconId = e.Icon, IsNew = e.New, Status = e.Status });
        _all.AddRange(d.Status.Select(s => new EffectLine { Key = $"s{s.Id}", Name = s.Name, Group = All, IconId = s.Icon, Status = [s.Id] }));

        foreach (var line in _all)
            foreach (var id in line.Status)
                if (!_names.TryGetValue(id, out var known) || known.Icon <= 0 && line.IconId > 0) _names[id] = (line.Group == All || known.Name is null or "" ? line.Name : known.Name, line.IconId);
        try
        {
            if (AppPaths.LoadForMod(KeptFile) is { } json) _kept.UnionWith(JsonSerializer.Deserialize<List<string>>(json) ?? []);
        }
        catch (JsonException)
        {
            // a damaged file: nothing is kept on
        }

        foreach (var line in _all) line.IsKept = _kept.Contains(line.Key);
        Count();
    }

    private void Count()
    {
        Groups = [new(Kept, _kept.Count), .. new[] { Powers, Weapon, Relic, Curses, All }.Select(g => new ItemsViewModel.GroupLine(g, _all.Count(l => l.Group == g)))];
        OnPropertyChanged(nameof(Groups));
        OnPropertyChanged(nameof(Group));
    }

    private string _group = "";
    public string Group
    {
        get => _group;
        set
        {
            if (value == null || !SetProperty(ref _group, value)) return;
            Refresh();
            Selected = View.Cast<EffectLine>().FirstOrDefault();
        }
    }

    private string _find = "";
    public string Find { get => _find; set { if (SetProperty(ref _find, value)) Refresh(); } }

    private string[] _words = [];

    private void Refresh()
    {
        _words = NameSearch.Words(Find);
        View.Refresh();
        OnPropertyChanged(nameof(FoundText));
    }

    public string FoundText => View.Count == 0 ? Group == Kept && Find == "" ? "Nothing is kept on yet" : "Nothing fits" : $"{View.Count} effects";

    private bool Fits(object o)
    {
        var l = (EffectLine)o;
        if (Group == Kept ? !l.IsKept : l.Group != Group) return false;
        return _words.All(w => l.Plain.Contains(w, StringComparison.Ordinal) || l.Status.Any(s => s.ToString() == w));
    }

    private EffectLine? _selected;
    public EffectLine? Selected
    {
        get => _selected;
        set
        {
            if (!SetProperty(ref _selected, value)) return;
            foreach (var c in new[] { ApplyCommand, RemoveCommand, KeepCommand }) c?.RaiseCanExecuteChanged();
        }
    }

    #endregion

    #region On the player

    public ObservableCollection<ActiveEffect> Active { get; } = [];

    private bool _onlyNamed = true;
    public bool OnlyNamed { get => _onlyNamed; set { if (SetProperty(ref _onlyNamed, value)) Look(); } }

    private string _note = "";
    public string Note { get => _note; private set => SetProperty(ref _note, value); }

    /// <summary>The page is open: only then is the list of active effects read.</summary>
    public bool IsShown { get; set; }

    private void SetReady(bool ready)
    {
        _ready = ready;
        if (!ready) Active.Clear();
        ApplyCommand.RaiseCanExecuteChanged();
        RemoveCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(ReadyText));
    }

    public string ReadyText => _ready ? "" : "Effects work while a character is in a map.";

    /// <summary>Its name and picture; null: it has no name.</summary>
    public (string Name, int Icon)? Known(int effect) => _names.TryGetValue(effect, out var known) && known.Name is not (null or "") ? known : null;

    private void Put(bool on)
    {
        if (!_ready || Selected is not { } line) return;
        var me = _player.GetPlayerIns();
        foreach (var id in line.Status)
            if (on) _effects.ApplySpEffect(me, (uint)id);
            else _effects.RemoveSpEffect(me, (uint)id);
        Note = $"{line.Name}: {(on ? "applied" : "removed")}";
        Look();
    }

    /// <summary>The creatures on the player's side.</summary>
    public Func<IReadOnlyList<nint>> Team { get; set; } = () => [];

    /// <summary>On the player and the creatures on his side.</summary>
    public void PutOnTeam()
    {
        if (!_ready || Selected is not { } line) return;
        var team = Team();
        foreach (var who in team)
            foreach (var id in line.Status) _effects.ApplySpEffect(who, (uint)id);
        Put(true);
        Note = $"{line.Name}: applied to you{(team.Count == 0 ? "" : $", {team.Count} of your allies")}";
    }

    private void Keep()
    {
        if (Selected is not { } line) return;
        line.IsKept = !line.IsKept;
        if (line.IsKept) _kept.Add(line.Key);
        else _kept.Remove(line.Key);
        AppPaths.SaveForMod(KeptFile, JsonSerializer.Serialize(_kept));
        Count();
        if (Group == Kept) Refresh();
        if (line.IsKept) Put(true);
    }

    /// <summary>Takes everything that is kept on off the player, and nothing puts it back.</summary>
    /// <param name="forGood">Also not at the next start of the tool.</param>
    /// <returns>How many there were.</returns>
    public int KeepNothing(bool forGood)
    {
        var kept = _all.Where(l => l.IsKept).ToList();
        if (kept.Count == 0) return 0;
        if (_ready && _player.GetPlayerIns() is var me and not 0)
            foreach (var id in kept.SelectMany(l => l.Status).Where(id => _effects.HasSpEffect(me, (uint)id))) _effects.RemoveSpEffect(me, (uint)id);
        foreach (var line in kept) line.IsKept = false;
        _kept.Clear();
        if (forGood) AppPaths.SaveForMod(KeptFile, JsonSerializer.Serialize(_kept));
        Count();
        if (Group == Kept) Refresh();
        return kept.Count;
    }

    private void Tick()
    {
        if (!_ready || ++_tick % LookEveryTicks != 0) return;
        if (_player.GetPlayerIns() is var me && (me == 0 || _player.GetCurrentHp() <= 0)) return;
        foreach (var line in _all.Where(l => l.IsKept))
            foreach (var id in line.Status)
                if (!_effects.HasSpEffect(me, (uint)id)) _effects.ApplySpEffect(me, (uint)id);
        if (IsShown) Look();
    }

    private void Look()
    {
        if (!_ready) return;
        var now = _effects.GetActiveSpEffectList(_player.GetPlayerIns())
            .Select(e => (e, known: _names.GetValueOrDefault(e.Id)))
            .Where(x => !OnlyNamed || x.known.Name is not (null or ""))
            .Select(x => new ActiveEffect(x.e.Id, x.known.Name ?? $"SpEffect {x.e.Id}", Pack.Current.Status(x.known.Icon), x.e.TimeLeft is > 0 and < 3600 ? $"{x.e.TimeLeft:0} s" : ""))
            .OrderBy(a => a.Name).ThenBy(a => a.Id).ToList();

        // only what differs is touched, so the list neither jumps nor loses the focus
        for (var i = 0; i < now.Count; i++)
            if (i >= Active.Count) Active.Add(now[i]);
            else if (Active[i] != now[i]) Active[i] = now[i];
        while (Active.Count > now.Count) Active.RemoveAt(Active.Count - 1);
        var ids = now.Select(a => a.Id).ToHashSet();
        if (Selected != null) Selected.IsOn = Selected.Status.All(ids.Contains);
    }

    #endregion
}
