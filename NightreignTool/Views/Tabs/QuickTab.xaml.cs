using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NightreignTool.Features;
using NightreignTool.Utilities;

namespace NightreignTool.Views.Tabs;

/// <summary>What the user keeps at hand: favorites, what is on, profiles.</summary>
public partial class QuickTab
{
    private readonly Toolbox _tool;

    public sealed record ProfileLine(string Name, bool IsStart);

    public QuickTab(Toolbox tool)
    {
        _tool = tool;
        InitializeComponent();
        NightreignTool.Controls.FunctionBox.Fill(this, tool.Catalog);
        tool.FavoritesChanged += ShowFavorites;
        tool.Catalog.RecentChanged += ShowRecent;
        tool.Catalog.StateChanged += ShowActive;
        tool.Profiles.Changed += ShowProfiles;
        ShowFavorites();
        ShowActive();
        ShowRecent();
        ShowProfiles();
    }

    private void ShowFavorites()
    {
        var all = _tool.Favorites.ToList();
        Favorites.ItemsSource = all;
        NoFavorites.Visibility = all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowRecent()
    {
        var all = _tool.Catalog.Recent.ToList();
        Recent.ItemsSource = all;
        NoRecent.Visibility = all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowActive()
    {
        var on = _tool.Catalog.Active.Where(t => t.Tab != "Settings").ToList();
        if (Active.ItemsSource is System.Collections.Generic.List<Feature> shown && shown.SequenceEqual(on)) return;
        Active.ItemsSource = on;
        NothingOn.Visibility = on.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        OffButton.IsEnabled = on.Count > 0;
    }

    private void OnAllOff(object sender, RoutedEventArgs e) => _tool.Catalog.TurnAllOff();

    private void ShowProfiles() =>
        List.ItemsSource = _tool.Profiles.Names.Select(n => new ProfileLine(n, n == SettingsManager.Default.StartProfile)).ToList();

    private void Say(string text) => (Window.GetWindow(this) as MainWindow)?.Say(text);

    private void OnNameKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OnSave(sender, e);
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        if (name == "")
        {
            Say("Give the profile a name first.");
            NameBox.Focus();
            return;
        }

        if (_tool.Profiles.Has(name) && !MsgBox.ShowYesNo($"“{name}” exists. Replace it with what is on now?", "Profiles")) return;
        var count = _tool.Profiles.Save(name);
        NameBox.Clear();
        Say(count == 0 ? $"“{name}” saved: it switches everything off" : $"“{name}” saved with {count} settings");
    }

    private void OnApply(object sender, RoutedEventArgs e)
    {
        var name = (string)((FrameworkElement)sender).Tag;
        if (_tool.Profiles.Apply(name)) Say($"“{name}” is on");
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        var name = (string)((FrameworkElement)sender).Tag;
        if (!MsgBox.ShowYesNo($"Delete the profile “{name}”?", "Profiles")) return;
        if (SettingsManager.Default.StartProfile == name) SetStart("");
        _tool.Profiles.Delete(name);
    }

    private void OnStart(object sender, RoutedEventArgs e)
    {
        var name = (string)((FrameworkElement)sender).Tag;
        SetStart(SettingsManager.Default.StartProfile == name ? "" : name);
        ShowProfiles();
    }

    private static void SetStart(string name)
    {
        SettingsManager.Default.StartProfile = name;
        SettingsManager.Default.Save();
    }
}
