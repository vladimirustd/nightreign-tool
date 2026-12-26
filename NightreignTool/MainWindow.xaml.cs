using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NightreignTool.Core;
using NightreignTool.Enums;
using NightreignTool.Features;
using NightreignTool.Utilities;
using NightreignTool.Views.Tabs;
using NightreignTool.Views.Windows;

namespace NightreignTool;

public partial class MainWindow
{
    private const int SearchLines = 60, SearchPages = 3;

    private readonly Toolbox _tool;
    private readonly List<PageEntry> _pages;
    private NoticeWindow? _notice;
    private readonly OverlayHost _overlays;
    private PageEntry? _shown;
    private Feature? _wantsKey;

    public MainWindow(Toolbox tool)
    {
        _tool = tool;
        InitializeComponent();
        SearchList.ItemTemplateSelector = new SearchTemplates((DataTemplate)FindResource("SearchLine"), (DataTemplate)FindResource("PageLine"));
        _pages =
        [
            Page("Play", "Quick", "Your favorites, what is on now, profiles", "M9.5,1 L3,9 H7.6 L6.5,15 L13,7 H8.4 Z", () => new QuickTab(tool)),
            Page("Play", "Map", "The run's map, going somewhere, the ring", "M1,3.2 L6,1.2 L10,3.2 L15,1.2 V12.8 L10,14.8 L6,12.8 L1,14.8 Z M6,1.2 V12.8 M10,3.2 V14.8", () => new MapTab(tool)),
            Page("Play", "Fun", "Tricks, challenges, gifts and dice", "M2,2 H14 V14 H2 Z M5,5 H5.1 M11,5 H11.1 M8,8 H8.1 M5,11 H5.1 M11,11 H11.1", () => new BoxesTab(tool, "Fun")),
            Page("Play", "Overlay", "Panels over the game", "M8,1.2 L15,4.8 L8,8.4 L1,4.8 Z M1,8 L8,11.6 L15,8 M1,11.2 L8,14.8 L15,11.2", () => new OverlayTab(tool)),
            Page("You", "Player", "Health, survival, damage, level, hero", "M8,1.2 A3.2,3.2 0 1 1 7.99,1.2 M1.8,14.8 C1.8,10.6 4.6,9.4 8,9.4 C11.4,9.4 14.2,10.6 14.2,14.8", () => new PlayerTab(tool)),
            Page("You", "Items", "Weapons, talismans, consumables, sets", "M14.5,1.5 V4.5 L7.2,11.2 L4.8,8.8 L11.5,1.5 Z M3,7.6 L8.4,13 M5,11 L1.5,14.5", () => new ItemsTab(tool.Items)),
            Page("You", "Relics", "Presets, vessels, relics of your own", "M4,2 H12 L15,6 L8,14.8 L1,6 Z M1,6 H15 M5.5,6 L8,14.8 L10.5,6", () => new RelicsTab(tool.Relics)),
            Page("You", "Effects", "Powers, weapon and relic effects", "M8,1 L9.8,6.2 L15,8 L9.8,9.8 L8,15 L6.2,9.8 L1,8 L6.2,6.2 Z", () => new EffectsTab(tool)),
            Page("You", BodyTab.Name_, "Play as an enemy or a boss, its moves on your keys", "M2.4,1.2 C1.8,4 3.4,5.4 4.6,5.2 C6.4,4 9.6,4 11.4,5.2 C12.6,5.4 14.2,4 13.6,1.2 C15.6,4.6 14.6,7 13,8 C13,11.6 10.6,14.8 8,14.8 C5.4,14.8 3,11.6 3,8 C1.4,7 0.4,4.6 2.4,1.2 Z M6,9 H6.1 M10,9 H10.1", () => new BodyTab(tool)),
            Page("World", "Creatures", "Bring anybody, companions, waves", "M8,7.6 C10.6,7.6 13,10.6 12,12.8 C11.2,14.6 9.6,13.4 8,13.4 C6.4,13.4 4.8,14.6 4,12.8 C3,10.6 5.4,7.6 8,7.6 Z M2.4,5.4 A1.3,1.3 0 1 1 2.39,5.4 M5.8,1.8 A1.3,1.3 0 1 1 5.79,1.8 M10.2,1.8 A1.3,1.3 0 1 1 10.19,1.8 M13.6,5.4 A1.3,1.3 0 1 1 13.59,5.4", () => new CreaturesTab(tool)),
            Page("World", "Bosses", "Who stands in for the bosses, their phases", "M2,13.4 H14 L15,4.2 L11,7.8 L8,2 L5,7.8 L1,4.2 Z", () => new BoxesTab(tool, "Bosses", "Other bosses in the places of the run's own. When the new one falls, the run goes on as if the old one had fallen.")),
            Page("World", "Enemies", "What all enemies do, whose side they are on", "M8,1.2 C4.2,1.2 1.8,3.8 1.8,7 C1.8,9 2.8,10.4 4.6,11.2 V14.6 H11.4 V11.2 C13.2,10.4 14.2,9 14.2,7 C14.2,3.8 11.8,1.2 8,1.2 Z M5.6,6 A1.2,1.2 0 1 1 5.59,6 M10.4,6 A1.2,1.2 0 1 1 10.39,6 M7,14.6 V12.6 M9,14.6 V12.6", () => new BoxesTab(tool, "Enemies")),
            Page("World", "Target", "The one you lock on to", "M8,3 A5,5 0 1 1 7.99,3 M8,0.8 V5 M8,11 V15.2 M0.8,8 H5 M11,8 H15.2", () => new TargetTab(tool)),
            Page("World", "Rules", "Prices, runes, healing, costs", "M3,1.2 V14.8 M8,1.2 V14.8 M13,1.2 V14.8 M1,10 H5 M6,5 H10 M11,11 H15", () => new RulesTab(tool)),
            Page("Tools", "Camera", "Views, free camera, pictures", "M1,4.2 H4.8 L6.4,2 H9.6 L11.2,4.2 H15 V13.4 H1 Z M8,5.8 A2.8,2.8 0 1 1 7.99,5.8", () => new BoxesTab(tool, "Camera", "All of it is only on your screen.")),
            Page("Tools", "Utility", "Speed, menus, weather, unlocks", "M14,3.6 L11.6,6 L10,4.4 L12.4,2 C9.8,0.8 7,2.6 8,6 L1.6,12.4 L3.6,14.4 L10,8 C13.4,9 15.2,6.2 14,3.6 Z", () => new UtilityTab(tool)),
            Page("Tools", "Advanced", "Tables, IDs, event flags, lists", "M5,3 L1,8 L5,13 M11,3 L15,8 L11,13 M9.4,2 L6.6,14", () => new AdvancedTab(tool)),
            Page("Tools", "Settings", "The mod, hotkeys, options", "M8,5.4 A2.6,2.6 0 1 1 7.99,5.4 M8,1 V3.2 M8,12.8 V15 M1,8 H3.2 M12.8,8 H15 M3,3 L4.6,4.6 M11.4,11.4 L13,13 M13,3 L11.4,4.6 M4.6,11.4 L3,13", () => new SettingsTab(tool))
        ];
        _pages.RemoveAll(p => !IsThere(p.Name));
        FillSideBar();
        Show(SettingsManager.Default.LastTab is var last && _pages.Any(p => p.Name == last) ? last : "Quick");
        Place();

        Topmost = SettingsManager.Default.AlwaysOnTop;
        tool.Watch.Changed += ShowState;
        tool.Party.Changed += ShowState;
        tool.Catalog.StateChanged += ShowActive;
        tool.Catalog.Undone += f => Say($"{f.Name}: {(f.StateText == "" ? "undone" : $"{f.StateText} again")}");
        tool.Hotkeys.Ran += OnHotkeyRan;
        _overlays = new OverlayHost(tool);
        tool.Creatures.Happened += Announce;
        tool.Relics.Happened += Announce;
        tool.Mods.Told += ShowMod;
        tool.Mods.PropertyChanged += (_, _) => ShowMod();
        tool.Mods.Changed += OnOtherMod;
        ShowMod();
        ShowState();
        ShowActive();
    }

    #region Pages

    private const int WithNumber = 9;
    private int _made;

    private PageEntry Page(string group, string name, string below, string icon, Func<FrameworkElement> make) =>
        new(group, name, below, icon, make) { Shortcut = ++_made <= WithNumber ? $"Ctrl+{_made}" : "" };

    private void FillSideBar()
    {
        foreach (var group in _pages.GroupBy(p => p.Group))
        {
            SideBar.Children.Add(new TextBlock { Text = group.Key, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("FaintBrush"), Margin = new Thickness(16, 5, 0, 2) });
            foreach (var page in group)
            {
                var button = new RadioButton { Style = (Style)FindResource("PageButton"), DataContext = page };
                button.Checked += (_, _) => Show(page.Name);
                SideBar.Children.Add(button);
            }
        }
    }

    /// <summary>A page that this mod has nothing for is not in the side bar.</summary>
    private bool IsThere(string page)
    {
        var d = GameData.Pack.Current.Data;
        return page switch
        {
            "Items" => d.Weapons.Count > 0,
            "Relics" => d.Relics.Count > 0,
            "Effects" => d.Effects.Count > 0 || d.Powers.Count > 0,
            "Map" => d.Map.Patterns.Count > 0,
            "Creatures" or BodyTab.Name_ => d.Creatures.Count > 0,
            _ => page is "Quick" or "Settings" or "Target" or "Player" || _tool.Catalog.All.Any(f => f.Tab == page)
        };
    }

    public IReadOnlyList<string> Pages => [.. _pages.Select(p => p.Name)];

    /// <summary>The page that is open.</summary>
    public FrameworkElement? Open => _shown?.Page;

    public void Show(string name)
    {
        if (_pages.FirstOrDefault(p => p.Name == name) is not { } page || page == _shown) return;
        _shown = page;
        PageHost.Content = page.Page;
        foreach (var button in SideBar.Children.OfType<RadioButton>()) button.IsChecked = button.DataContext == page;
        SettingsManager.Default.LastTab = page.Name;
        if (page.Name is "Enemies" or "Bosses") _tool.States.Publish(State.EnemiesTabActivated);
    }

    private void Step(int by) => Show(_pages[(_pages.IndexOf(_shown!) + by + _pages.Count) % _pages.Count].Name);

    private void OnShowTab(object sender, ExecutedRoutedEventArgs e)
    {
        if (e.Parameter is Feature f) Show(f.Tab);
    }

    private void OnToggleFavorite(object sender, ExecutedRoutedEventArgs e)
    {
        if (e.Parameter is Feature f) _tool.SetFavorite(f, !f.IsFavorite);
    }

    #endregion

    #region Keys of the window

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled) return;
        if (_wantsKey != null)
        {
            TakeKey(e);
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var writes = Keyboard.FocusedElement as TextBox;
        switch (Keyboard.Modifiers)
        {
            case ModifierKeys.Control when key is >= Key.D1 and <= Key.D9:
                Show(_pages[key - Key.D1].Name);
                break;
            case ModifierKeys.Control when key is Key.PageDown or Key.PageUp:
                Step(key == Key.PageDown ? 1 : -1);
                break;
            case ModifierKeys.Control when key == Key.Z && writes is not { CanUndo: true }:
                _tool.Catalog.Undo();
                break;
            case ModifierKeys.None when key == Key.Escape && writes is { Text: not "" } && writes != SearchBox && writes.Style == (Style)FindResource("SearchBox"):
                writes.Clear();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    /// <summary>Asks for the key of a function.</summary>
    public void AskForKey(Feature f)
    {
        _wantsKey = f;
        KeySheetTitle.Text = $"Press the keys for “{f.Name}”";
        KeySheetNow.Text = f.Hotkey == "" ? "It has no key yet." : $"Now: {f.Hotkey}";
        KeySheet.Visibility = Visibility.Visible;
        KeySheet.Focus();
    }

    private void CloseKeySheet()
    {
        _wantsKey = null;
        KeySheet.Visibility = Visibility.Collapsed;
    }

    private void OnKeySheetClick(object sender, MouseButtonEventArgs e) => CloseKeySheet();

    private void TakeKey(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        e.Handled = true;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.ImeProcessed) return;
        var f = _wantsKey!;
        CloseKeySheet();
        if (key == Key.Escape) return;
        GiveKey(f, key is Key.Delete or Key.Back && Keyboard.Modifiers == ModifierKeys.None ? default : new KeyCombo(key, Keyboard.Modifiers));
    }

    private void GiveKey(Feature f, KeyCombo combo)
    {
        var note = _tool.Settings.SetHotkey(f, combo);
        Say(note != "" ? note : f.Hotkey == "" ? $"{f.Name} has no key now" : $"{f.Hotkey} runs {f.Name}");
    }

    #endregion

    #region Right click on a function

    /// <summary>The function under a point of the window; null: there is none.</summary>
    public Feature? FunctionAt(DependencyObject? at)
    {
        for (; at != null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
        {
            if (Controls.Shows.GetId(at) is { Length: > 0 } id) return _tool.Catalog.ById[id];
            if (at is FrameworkElement { DataContext: Feature f }) return _tool.Catalog.ById.GetValueOrDefault(f.Id) ?? OwnerOf(f);
        }

        return null;
    }

    /// <summary>The switch that a number beside it belongs to.</summary>
    private Feature? OwnerOf(Feature number) => _tool.Catalog.All.OfType<Toggle>().FirstOrDefault(t => t.Values.Contains(number));

    protected override void OnContextMenuOpening(ContextMenuEventArgs e)
    {
        base.OnContextMenuOpening(e);
        if (e.OriginalSource is TextBox || FunctionAt(e.OriginalSource as DependencyObject) is not { } f) return;
        e.Handled = true;
        SearchPopup.IsOpen = false;
        new ContextMenu { ItemsSource = MenuOf(f), PlacementTarget = this, IsOpen = true };
    }

    /// <summary>What can be done with a function besides running it.</summary>
    public IReadOnlyList<MenuItem> MenuOf(Feature f)
    {
        var items = new List<MenuItem>();
        void Add(string text, Action run)
        {
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => run();
            items.Add(item);
        }

        Add(f.Hotkey == "" ? "Set a hotkey…" : $"Change the hotkey ({f.Hotkey})…", () => AskForKey(f));
        if (f.Hotkey != "") Add("Remove the hotkey", () => GiveKey(f, default));
        Add(f.IsFavorite ? "Take off the Quick page" : "Keep on the Quick page", () => _tool.SetFavorite(f, !f.IsFavorite));
        if (f.IsFavorite && _shown?.Name == "Quick")
        {
            Add("Move up", () => _tool.MoveFavorite(f, -1));
            Add("Move down", () => _tool.MoveFavorite(f, 1));
        }

        if (f is Number { Default: var normal } n && !double.IsNaN(normal) && Math.Abs(n.Value - normal) > 1e-3) Add($"Back to normal ({normal:0.##}{n.Unit})", n.Trigger);
        if (_shown?.Name != f.Tab) Add($"Show the page {f.Tab}", () => Show(f.Tab));
        return items;
    }

    #endregion

    #region Search

    private void OnFind(object sender, ExecutedRoutedEventArgs e)
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    private void OnSearchFocus(object sender, KeyboardFocusChangedEventArgs e) => ShowFound();
    private void OnSearchChanged(object sender, TextChangedEventArgs e) => ShowFound();

    /// <summary>What was typed: pages first, then functions; nothing typed yet: what was used last.</summary>
    private void ShowFound()
    {
        var text = SearchBox.Text.Trim();
        var lines = new List<object>();
        var (title, hint) = ("", "Enter runs or switches it, Tab goes to its page, a right click has more");
        if (text == "")
        {
            lines.AddRange(_tool.Catalog.Recent);
            title = "Used last";
        }
        else
        {
            lines.AddRange(_pages.Where(p => p.Name.Contains(text, StringComparison.OrdinalIgnoreCase)).OrderBy(p => p.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase)).Take(SearchPages));
            lines.AddRange(_tool.Catalog.Search(text, SearchLines));
            if (lines.Count == 0 && _tool.Catalog.Meant(text) is { } meant)
            {
                title = $"Nothing fits “{text}”. Did you mean “{meant}”?";
                lines.AddRange(_tool.Catalog.Search(meant, SearchLines));
            }

            if (lines.Count == 0) hint = "Nothing fits. Try another word, for example “runes”, “ring” or “speed”.";
        }

        SearchTitle.Text = title;
        SearchTitle.Visibility = title == "" ? Visibility.Collapsed : Visibility.Visible;
        SearchHint.Text = hint;
        SearchList.ItemsSource = lines;
        SearchList.SelectedIndex = lines.Count > 0 ? 0 : -1;
        SearchPopup.IsOpen = text != "" || lines.Count > 0 && SearchBox.IsKeyboardFocused;
    }

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down or Key.Up when SearchList.Items.Count > 0:
                SearchList.SelectedIndex = Math.Clamp(SearchList.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, SearchList.Items.Count - 1);
                SearchList.ScrollIntoView(SearchList.SelectedItem);
                break;
            case Key.Enter when SearchPopup.IsOpen && SearchList.SelectedItem != null:
                Take(SearchList.SelectedItem, false);
                break;
            case Key.Tab when SearchPopup.IsOpen && SearchList.SelectedItem != null:
                Take(SearchList.SelectedItem, true);
                break;
            case Key.Escape:
                SearchPopup.IsOpen = false;
                SearchBox.Clear();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    /// <param name="goes">To the page of a function instead of running it.</param>
    private void Take(object line, bool goes)
    {
        if (line is PageEntry page || goes)
        {
            SearchPopup.IsOpen = false;
            Show(line is PageEntry p ? p.Name : ((Feature)line).Tab);
        }
        else if (line is Feature f) Run(f);
    }

    private void OnSearchClick(object sender, MouseButtonEventArgs e)
    {
        for (var at = e.OriginalSource as DependencyObject; at != null; at = VisualTreeHelper.GetParent(at))
        {
            if (at is Button) return; // the star
            if (at is not ListBoxItem { DataContext: { } line }) continue;
            Take(line, false);
            return;
        }
    }

    private void Run(Feature f)
    {
        f.Trigger();
        Say(f.StateText == "" ? f.Name : $"{f.Name}: {f.StateText}");
    }

    private sealed class SearchTemplates(DataTemplate function, DataTemplate page) : DataTemplateSelector
    {
        public override DataTemplate SelectTemplate(object item, DependencyObject container) => item is PageEntry ? page : function;
    }

    #endregion

    #region What is going on

    public void Say(string text) => NoteText.Text = text;

    private void ShowState()
    {
        var watch = _tool.Watch;
        StatusText.Text = watch.IsAttached && _tool.Mods.Running is { } mod ? $"{mod.Name} · {watch.Text}" : watch.Text;
        StatusText.Foreground = StatusDot.Fill = (Brush)FindResource(watch.IsReady ? "AttachedBrush" : watch.IsAttached ? "WarnBrush" : "NotAttachedBrush");
        LaunchButton.IsEnabled = !watch.IsAttached;
        var others = _tool.Party.Others;
        PartyText.Text = others switch { 0 => "", 1 => "1 other player", _ => $"{others} other players" };
    }

    private void ShowActive()
    {
        var on = _tool.Catalog.Active.Count(t => t.Tab != "Settings");
        OnText.Text = on == 0 ? "" : on == 1 ? "1 function is on" : $"{on} functions are on";
        OffButton.Visibility = on > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var page in _pages) page.CountOn = _tool.Catalog.Active.Count(f => f.Tab == page.Name && f.Tab != "Settings");
        UndoButton.Visibility = _tool.Catalog.NextUndo != null ? Visibility.Visible : Visibility.Collapsed;
        UndoButton.ToolTip = _tool.Catalog.NextUndo is { } last ? $"Puts “{last.Name}” back as it was (Ctrl+Z)" : null;
    }

    private void OnUndo(object sender, RoutedEventArgs e) => _tool.Catalog.Undo();

    private void OnAllOff(object sender, RoutedEventArgs e)
    {
        var count = _tool.Catalog.TurnAllOff();
        Say($"{count} switched off");
    }

    private void OnHotkeyRan(Feature f)
    {
        var text = f.StateText == "" ? f.Name : $"{f.Name}: {f.StateText}";
        Announce(text);
    }

    /// <summary>In the window's last line, and over the game when the user wants that.</summary>
    private void Announce(string text)
    {
        if (!Dispatcher.CheckAccess()) // what asks the game does so beside the window's thread
        {
            Dispatcher.BeginInvoke(() => Announce(text));
            return;
        }

        Say(text);
        if (!SettingsManager.Default.ShowNotices) return;
        (_notice ??= new NoticeWindow()).Say(text, _tool.Memory.TargetProcess);
    }

    private void OnLaunch(object sender, RoutedEventArgs e)
    {
        var problem = _tool.Mods.Launch();
        Say(problem == "" ? $"Starting {System.IO.Path.GetFileNameWithoutExtension(_tool.Mods.Launcher)}" : problem);
    }

    #endregion

    #region The mod

    /// <summary>Starts the program anew for another mod (<see cref="App"/>); null: nobody does (tests).</summary>
    public Action? StartsAgain { get; init; }

    /// <summary>Another mod's pack is ready. While nothing is on the window changes over by itself; else the user says when, for everything goes off for a moment.</summary>
    private void OnOtherMod()
    {
        if (StartsAgain == null) return;
        if (_tool.Catalog.Active.Any(f => f.Tab != "Settings")) ShowMod();
        else StartsAgain();
    }

    private void ShowMod()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(ShowMod);
            return;
        }

        var mods = _tool.Mods;
        var (text, button) = mods switch
        {
            { IsBuilding: true } => (mods.Note, ""),
            { Next: { } next } => ($"{next.Name} is ready. Its items, creatures and maps show after a short restart of this tool; what is on goes off for some seconds and on again.", "Show them"),
            { Running: { IsGuess: true, IsPlain: true, Online: not Mods.OnlinePart.OwnSession } } => ("The tool could not find the folder of the mod that runs, so its items and creatures are not shown.", "Choose its folder"),
            { Note: not "" } => (mods.Note, "Settings"),
            { IsNew: true } => ("Start the game with your mod: the tool finds out by itself which one it is, and shows its items, creatures, bosses and maps.", ""),
            _ => ("", "")
        };
        ModBar.Visibility = text == "" ? Visibility.Collapsed : Visibility.Visible;
        ModBarText.Text = text;
        ModBarButton.Content = button;
        ModBarButton.Visibility = button == "" ? Visibility.Collapsed : Visibility.Visible;
        ModBarProgress.Visibility = mods.IsBuilding ? Visibility.Visible : Visibility.Collapsed;
        ModBarProgress.Value = mods.Progress;
        LaunchButton.Visibility = mods.Launcher != "" ? Visibility.Visible : Visibility.Collapsed;
        LaunchButton.ToolTip = mods.Launcher != "" ? $"Starts {System.IO.Path.GetFileNameWithoutExtension(mods.Launcher)}, as a double click on it does" : null;
        ShowState();
    }

    private void OnModBar(object sender, RoutedEventArgs e)
    {
        if (_tool.Mods is { Next: not null, IsBuilding: false }) StartsAgain?.Invoke();
        else Show("Settings");
    }

    #endregion

    #region Place on the screen

    private void Place()
    {
        var kept = SettingsManager.Default;
        if (kept.WindowWidth >= MinWidth && kept.WindowHeight >= MinHeight) (Width, Height) = (kept.WindowWidth, kept.WindowHeight);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        if ((kept.WindowLeft != 0 || kept.WindowTop != 0) && IsOnScreen(kept.WindowLeft, kept.WindowTop)) (Left, Top) = (kept.WindowLeft, kept.WindowTop);
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
    }

    private static bool IsOnScreen(double left, double top)
    {
        const double seen = 100;
        return left + seen > SystemParameters.VirtualScreenLeft && left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - seen
               && top >= SystemParameters.VirtualScreenTop && top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - seen;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        var place = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        var kept = SettingsManager.Default;
        (kept.WindowLeft, kept.WindowTop, kept.WindowWidth, kept.WindowHeight) = (place.Left, place.Top, place.Width, place.Height);
        kept.Save();
        _notice?.Close();
        base.OnClosing(e);
    }

    #endregion
}
