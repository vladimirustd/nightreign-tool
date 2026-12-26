using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NightreignTool.Controls;
using NightreignTool.GameData;
using NightreignTool.Services;
using NightreignTool.ViewModels;

namespace NightreignTool.Views.Tabs;

/// <summary>The map of the run (or of any other the mod has): places with their bosses, the nights, the ring, everybody near.</summary>
public partial class MapTab
{
    private const string EveryKind = "All places";

    /// <summary>A line of the place list.</summary>
    public sealed record Line(MapPlace? Place, NightCircle? Night, string Title, string Below, ImageSource? Picture);

    private readonly Toolbox _tool;
    private readonly RunViewModel _run;
    private readonly ModData _data = Pack.Current.Data;
    private IReadOnlyList<MapPlace> _places = [];
    private int _shown = -1;
    private Func<bool> _isLive;
    private bool _filling;

    public MapTab(Toolbox tool)
    {
        _tool = tool;
        _run = tool.Run;
        _isLive = () => Live.IsChecked == true && _run.HasMap;
        InitializeComponent();
        foreach (var group in tool.Catalog.GroupsOf("Map"))
        {
            RingFunctions.Children.Add(new TextBlock { Text = group, Style = (Style)FindResource("BoxTitle"), Margin = new Thickness(0, RingFunctions.Children.Count == 0 ? 0 : 10, 0, 4) });
            RingFunctions.Children.Add(new ItemsControl { ItemsSource = tool.Catalog.LinesOf("Map", group).ToList(), Focusable = false });
        }

        _filling = true;
        Lords.ItemsSource = _data.Nightlords.Where(n => _data.Map.Patterns.Values.Any(p => p.Boss == n.Id)).Select(n => new Choice(n.Id, $"{n.Name} ({n.Boss}){(n.Everdark ? ", Everdark" : "")}")).ToList();
        Lords.DisplayMemberPath = Earths.DisplayMemberPath = nameof(Choice.Name);
        Lords.SelectedIndex = 0;
        _filling = false;
        FillEarths();
        Map.Picked += Choose;
        Map.IsChanged = what => KeyOf(what) is { } key && (_tool.Creatures.SwapOf(key) != null || _tool.Creatures.StandInNow(key) != null);
        SwapWith.Lines = StandIns;
        SwapWith.SelectedId = AnyBoss;
        tool.Creatures.SwapsChanged += () => { if (IsVisible) Update(); };
        Map.Wanted += (at, place) => Go(place, at);
        IsVisibleChanged += (_, _) =>
        {
            _run.WantsOthers = IsVisible;
            if (IsVisible) Update();
        };
        _run.Moved += () => { if (IsVisible) Update(); };
        Update();
    }

    private sealed record Choice(int Id, string Name);

    #region Which map

    private void OnLive(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) Update();
    }

    private void OnChosen(object sender, SelectionChangedEventArgs e)
    {
        if (_filling) return;
        if (sender == Lords) FillEarths();
        else FillPatterns();
    }

    private void FillEarths()
    {
        if (Lords.SelectedItem is not Choice lord) return;
        _filling = true;
        var before = (Earths.SelectedItem as Choice)?.Id;
        var earths = _data.Map.Patterns.Values.Where(p => p.Boss == lord.Id).Select(p => p.Earth).Distinct().Order().Select(e => new Choice(e, MapPlaces.Earths.GetValueOrDefault(e, $"Earth {e}"))).ToList();
        Earths.ItemsSource = earths;
        Earths.SelectedItem = earths.FirstOrDefault(e => e.Id == before) ?? earths.FirstOrDefault();
        _filling = false;
        FillPatterns();
    }

    private void FillPatterns()
    {
        if (Lords.SelectedItem is not Choice lord || Earths.SelectedItem is not Choice earth) return;
        Patterns.ItemsSource = _data.Map.Patterns.Where(p => p.Value.Boss == lord.Id && p.Value.Earth == earth.Id).Select(p => p.Key).Order().ToList();
        Patterns.SelectedIndex = 0;
    }

    private void OnPattern(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling && Patterns.SelectedItem is int pattern && !(Live.IsChecked == true && _run.HasMap)) ShowPattern(pattern);
    }

    /// <summary>The run's own map: the three boxes name it too.</summary>
    public void ShowRun(int id)
    {
        if (Patterns.SelectedItem is not int chosen || chosen != id)
            if (_data.Map.Patterns.TryGetValue(id, out var p))
            {
                Lords.SelectedItem = Lords.Items.OfType<Choice>().FirstOrDefault(c => c.Id == p.Boss);
                Earths.SelectedItem = Earths.Items.OfType<Choice>().FirstOrDefault(c => c.Id == p.Earth);
                Patterns.SelectedItem = id;
            }

        ShowPattern(id);
    }

    private void ShowPattern(int id)
    {
        if (_shown == id || !_data.Map.Patterns.TryGetValue(id, out var p)) return;
        _shown = id;
        _places = MapPlaces.Of(_data, p);
        Map.Map = Pack.Current.Map(p.Earth);
        Map.Nights = MapPlaces.Nights(_data, p);
        NightsText.Text = string.Join("\n", Map.Nights.Select(n => $"Night {n.Night}: {n.Boss}")) + $"\nNight 3: {MapPlaces.Nightlord(_data, p)}";
        var kinds = _places.Select(x => x.Kind).Distinct().OrderBy(MapPlaces.Rank).ToList();
        var before = Kinds.SelectedItem as string;
        Kinds.ItemsSource = new[] { EveryKind }.Concat(kinds).ToList();
        Kinds.SelectedItem = before != null && kinds.Contains(before) ? before : EveryKind;
        FillList();
    }

    #endregion

    #region Places

    private void OnKind(object sender, SelectionChangedEventArgs e) => FillList();

    private void FillList()
    {
        var kind = Kinds.SelectedItem as string ?? EveryKind;
        var shown = kind == EveryKind ? _places : _places.Where(p => p.Kind == kind).ToList();
        Map.Places = shown;
        List.ItemsSource = Map.Nights.Where(_ => kind == EveryKind).Select(n => new Line(null, n, $"Night {n.Night}: {n.Boss}", n.Place, Pack.Current.Menu(42015)))
            .Concat(shown.Select(p => new Line(p, null, p.Name == "" ? p.Kind : p.Name, p.Name == "" ? "" : p.Kind, Pack.Current.Menu(p.Icon)))).ToList();
        Map.Redraw();
    }

    /// <summary>Something on the map was clicked: the lists show it too.</summary>
    private void Choose(object? what)
    {
        _choosing = true;
        List.SelectedItem = List.Items.OfType<Line>().FirstOrDefault(l => what != null && (Equals(l.Place, what) || Equals(l.Night, what)));
        if (List.SelectedItem != null) List.ScrollIntoView(List.SelectedItem);
        People.SelectedItem = what is RunViewModel.Someone s ? _people.FirstOrDefault(p => p.Handle == s.Handle) : null;
        if (People.SelectedItem != null) People.ScrollIntoView(People.SelectedItem);
        _choosing = false;
        ShowChosen();
    }

    private void OnPicked(object sender, SelectionChangedEventArgs e)
    {
        var line = List.SelectedItem as Line;
        GoButton.IsEnabled = line != null && _run.IsInRun;
        if (_choosing) return;
        Map.Select(line?.Place ?? (object?)line?.Night, List.IsKeyboardFocusWithin || line?.Night != null);
        ShowChosen();
    }

    private void OnDouble(object sender, MouseButtonEventArgs e)
    {
        if (Lists.IsLine(e.OriginalSource, List)) OnGo(sender, e);
    }

    private void OnGo(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not Line line) return;
        if (line.Place != null) Go(line.Place, line.Place.At);
        else if (line.Night != null) Say(_run.IsInRun && _run.Service.Go(line.Night.At, 400), $"night {line.Night.Night}'s circle");
    }

    private void Go(MapPlace? place, System.Numerics.Vector2 at)
    {
        if (place != null) Say(_run.IsInRun && _run.Service.Go(place.Where), place.Title);
        else Say(_run.IsInRun && _run.Service.Go(at, 400), "that point");
    }

    private void Say(bool done, string where) =>
        (Window.GetWindow(this) as MainWindow)?.Say(done ? $"Moving to {where}" : _run.IsInRun ? "Moving works once the flight is over." : "Moving works in an expedition, while the map is loaded.");

    #endregion

    #region Replacing one of them

    private const int AnyBoss = -1;

    private static readonly OfPack<IReadOnlyList<PickLine>> AllStandIns = new(d =>
    [
        new PickLine(AnyBoss, "Any boss, by the dice", "About as strong as the old one, never one who can end a game", null, "random"),
        .. d.Lines.All.OrderBy(c => c.Group == PackBuilder.Bosses ? 0 : c.Group == PackBuilder.People ? 1 : 2).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Select(CreaturesViewModel.PickLineOf)
    ]);

    private static IReadOnlyList<PickLine> StandIns => AllStandIns.Value;

    /// <summary>A line of the list of enemies; it keeps its place while its text changes.</summary>
    public sealed class Person(RunViewModel.Someone someone) : INotifyPropertyChanged
    {
        public long Handle => Someone.Handle;
        public RunViewModel.Someone Someone { get; private set; } = someone;
        public string Name { get; init; } = someone.Name;
        public string Below { get; private set; } = "";
        public event PropertyChangedEventHandler? PropertyChanged;

        public void Now(RunViewModel.Someone someone, string below)
        {
            Someone = someone;
            if (Below == below) return;
            Below = below;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Below)));
        }
    }

    private List<Person> _people = [];
    private bool _choosing;

    /// <summary>Whom an order for this thing on the map is for; null: nobody there can be replaced.</summary>
    private SwapKey? KeyOf(object? what) => what switch
    {
        MapPlace p => CreaturesViewModel.KindAt(p.Kind) == BossKind.None ? null : new BossOfPlace(p.Spot),
        NightCircle n => new BossOfNight(n.Night),
        RunViewModel.Someone { IsPlayer: false, IsOwn: true } s => _tool.Creatures.OldBehind(s.Who) is { } old ? new OneEnemy(old.Handle) : null,
        RunViewModel.Someone { IsPlayer: false } s => new OneEnemy(s.Handle),
        _ => null
    };

    private void ShowPeople()
    {
        var now = Map.Near.Where(n => !n.IsPlayer).ToList();
        if (!now.Select(n => n.Handle).ToHashSet().SetEquals(_people.Select(p => p.Handle)))
        {
            var chosen = (People.SelectedItem as Person)?.Handle;
            _people = now.OrderByDescending(n => n.IsBoss).ThenBy(n => n.Away).Select(n => new Person(n)).ToList();
            _choosing = true;
            People.ItemsSource = _people;
            People.SelectedItem = _people.FirstOrDefault(p => p.Handle == chosen);
            _choosing = false;
        }

        var by = now.GroupBy(n => n.Handle).ToDictionary(g => g.Key, g => g.First());
        foreach (var p in _people)
            if (by.TryGetValue(p.Handle, out var n))
                p.Now(n, $"{(n.IsBoss ? "Boss, " : "")}{n.Health:P0} HP, {n.Away:0} m{(n.IsOwn ? _tool.Creatures.OldBehind(n.Who) is { } old ? $", instead of {old.Name}" : ", yours" : _tool.Creatures.SwapOf(new OneEnemy(n.Handle)) is { } swap ? $", becomes {swap.With.Name}" : "")}");
        PeopleTab.Header = _people.Count == 0 ? "Enemies" : $"Enemies ({_people.Count})";
        PeopleNote.Text = _people.Count == 0 ? "In a run: everybody whom the game has loaded around you." : "Choose one here or on the map to replace him.";
        // the chosen one has moved: the map follows him; when he is gone, nobody is chosen
        if (Map.Selected is RunViewModel.Someone s) Map.Select(by.GetValueOrDefault(s.Handle), false);
    }

    private void OnPerson(object sender, SelectionChangedEventArgs e)
    {
        if (_choosing || People.SelectedItem is not Person p) return;
        _choosing = true;
        List.SelectedItem = null;
        _choosing = false;
        Map.Select(p.Someone, true);
        ShowChosen();
    }

    /// <summary>The box for the chosen one: who he is, and what becomes of him.</summary>
    private void ShowChosen()
    {
        var what = Map.Selected;
        var key = _isLive() ? KeyOf(what) : null;
        SwapBox.Visibility = key == null ? Visibility.Collapsed : Visibility.Visible;
        if (key == null) return;
        var (swap, standing) = (_tool.Creatures.SwapOf(key), _tool.Creatures.StandInNow(key));
        SwapTitle.Text = what switch { MapPlace p => p.Title, NightCircle n => $"Night {n.Night}: {n.Boss}", _ => ((RunViewModel.Someone)what!).Name };
        SwapState.Text = standing != null ? $"{standing} stands {(what is RunViewModel.Someone { IsOwn: true } own && _tool.Creatures.OldBehind(own.Who) is { } old ? $"in for {old.Name}" : "there instead")}."
            : swap != null ? $"Becomes {swap.With.Name} {(what is RunViewModel.Someone ? "when you are near" : key is BossOfPlace && what is MapPlace { Kind: "Evergaol" } ? "when the seal is open and you are near" : "when the boss appears and you are near")}."
            : what is RunViewModel.Someone s ? $"{s.Health:P0} of {s.MostHealth} HP, {s.Away:0} m away" : "Its boss can be replaced before he is there.";
        SwapButton.Content = standing != null || swap != null ? "Change" : "Replace";
        BackButton.IsEnabled = standing != null || swap != null;
    }

    private void OnSwap(object sender, RoutedEventArgs e)
    {
        if (KeyOf(Map.Selected) is not { } key) return;
        var vm = _tool.Creatures;
        var (kind, npc, health) = Map.Selected switch
        {
            MapPlace p => (CreaturesViewModel.KindAt(p.Kind), 0, 0),
            NightCircle => (BossKind.Night, 0, 0),
            RunViewModel.Someone s => (BossKinds.Of(s.Npc), s.Npc, s.MostHealth),
            _ => (BossKind.None, 0, 0)
        };
        var with = SwapWith.SelectedId == AnyBoss ? vm.AnyStandIn(kind, health, npc) : _data.Creatures.FirstOrDefault(c => c.Npc == SwapWith.SelectedId);
        if (with == null) return;
        var order = Map.Selected switch
        {
            MapPlace p => new CreaturesViewModel.Swap(key, $"the boss of {p.Title}", with, p.At, kind),
            NightCircle n => new CreaturesViewModel.Swap(key, $"the boss of night {n.Night}", with, n.At, kind),
            RunViewModel.Someone { IsOwn: true } s when vm.OldBehind(s.Who) is { } old => new CreaturesViewModel.Swap(key, old.Name, with, Who: old.Who),
            RunViewModel.Someone s => new CreaturesViewModel.Swap(key, s.Name.Split(" (")[0], with, Who: s.Who),
            _ => null
        };
        if (order != null) Tell(vm.Replace(order));
        Update();
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (KeyOf(Map.Selected) is { } key) Tell(_tool.Creatures.TakeBack(key));
        Update();
    }

    private void Tell(string text) => (Window.GetWindow(this) as MainWindow)?.Say(text);

    #endregion

    #region Live

    private void Update()
    {
        var live = _isLive();
        Lords.IsEnabled = Earths.IsEnabled = Patterns.IsEnabled = !live;
        if (live) ShowRun(_run.Service.PatternId);
        else if (Patterns.SelectedItem is int chosen) ShowPattern(chosen);

        Map.Player = live && _run.MyPlace is { } me ? (me, _run.MyAngle) : null;
        Map.Near = live ? _run.Near : [];
        ShowPeople();
        (Map.RingNow, Map.RingNext) = (null, null);
        ClockText.Text = live
            ? _data.Map.Patterns.ContainsKey(_run.Service.PatternId) ? "The ring is not on yet" : $"This run's map, {_run.Service.PatternId}, is not in the tool's data"
            : Live.IsChecked == true ? "You are not on an expedition's map: this is the map chosen above" : "";
        if (live && _run.IsInRun)
        {
            ClockText.Text = _run.ClockText;
            if (_run.Stage is { } stage) Map.RingNext = (RunService.OnMap(stage.Block, stage.Center), stage.Radius);
            if (_run.Service.RingRadius is > 1 and < 3000 && _run.Service.RingCenter is { } middle) Map.RingNow = (middle, _run.Service.RingRadius);
        }

        if (Follow.IsChecked == true && Map.Player is { } p) Map.LookAt(p.At);
        GoButton.IsEnabled = List.SelectedItem != null && _run.IsInRun;
        ShowChosen();
        Map.Redraw();
    }

    #endregion
}
