using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NightreignTool.GameData;

namespace NightreignTool.Controls;

/// <summary>One thing to choose: a picture, a name, a line below it. The picture is read when it is first shown.</summary>
public sealed class PickLine(int id, string name, string sub, Func<ImageSource?>? picture = null, string words = "", int[]? others = null)
{
    public int Id { get; } = id;
    public string Name { get; } = name;
    public string Sub { get; } = sub;
    public ImageSource? Icon => picture?.Invoke();

    /// <summary>What the search reads.</summary>
    public string Plain { get; } = NameSearch.Plain($"{name} {words} {sub} {id} {string.Join(' ', others ?? [])}");

    /// <summary>This number means the line: its own, or that of somebody it stands for.</summary>
    public bool Means(int which) => which == Id || others?.Contains(which) == true;
}

/// <summary>A drop-down for long lists: pictures, search by name or ID, arrow keys and Enter.</summary>
public partial class Picker
{
    public static readonly DependencyProperty LinesProperty = DependencyProperty.Register(nameof(Lines), typeof(IReadOnlyList<PickLine>), typeof(Picker), new PropertyMetadata(null, (d, _) => ((Picker)d).ShowChosen()));
    public static readonly DependencyProperty SelectedIdProperty = DependencyProperty.Register(nameof(SelectedId), typeof(int), typeof(Picker),
        new FrameworkPropertyMetadata(int.MinValue, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((Picker)d).ShowChosen()));
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(Picker), new PropertyMetadata("Choose"));

    public IReadOnlyList<PickLine>? Lines { get => (IReadOnlyList<PickLine>?)GetValue(LinesProperty); set => SetValue(LinesProperty, value); }
    public int SelectedId { get => (int)GetValue(SelectedIdProperty); set => SetValue(SelectedIdProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }

    public Picker() => InitializeComponent();

    private void ShowChosen()
    {
        var chosen = Lines?.FirstOrDefault(l => l.Means(SelectedId));
        ChosenName.Text = chosen?.Name ?? Title;
        ChosenIcon.Source = chosen?.Icon;
        ChosenIcon.Visibility = ChosenIcon.Source == null ? Visibility.Collapsed : Visibility.Visible;
        ToolTip = chosen == null || chosen.Sub == "" ? null : chosen.Sub;
    }

    private void OnOpen(object sender, RoutedEventArgs e) => Panel.IsOpen = true;

    private void OnOpened(object? sender, EventArgs e)
    {
        Find.Clear();
        Fill();
        Find.Focus();
    }

    private void OnFind(object sender, TextChangedEventArgs e) => Fill();

    private void Fill()
    {
        var words = NameSearch.Words(Find.Text);
        var found = (Lines ?? []).Where(l => NameSearch.Fits(l.Plain, words)).OrderBy(l => NameSearch.Rank(l.Plain, words)).ToList();
        var meant = found.Count == 0 && Lines != null ? NameSearch.Meant(Find.Text, Lines.Select(l => l.Plain).ToList()) : null;
        if (meant != null) found = Lines!.Where(l => NameSearch.Fits(l.Plain, meant.Split(' '))).ToList();
        List.ItemsSource = found;
        List.SelectedItem = found.FirstOrDefault(l => l.Means(SelectedId)) ?? found.FirstOrDefault();
        if (List.SelectedItem != null) List.ScrollIntoView(List.SelectedItem);
        Count.Text = found.Count == 0 ? "Nothing fits" : meant != null ? $"Nothing fits exactly; these fit “{meant}”" : $"{found.Count} to choose from";
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down or Key.Up when List.Items.Count > 0:
                List.SelectedIndex = Math.Clamp(List.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, List.Items.Count - 1);
                List.ScrollIntoView(List.SelectedItem);
                break;
            case Key.Enter:
                Take();
                break;
            case Key.Escape:
                Panel.IsOpen = false;
                Open.Focus();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void OnClick(object sender, MouseButtonEventArgs e)
    {
        for (var at = e.OriginalSource as DependencyObject; at != null; at = VisualTreeHelper.GetParent(at))
            if (at is ListBoxItem)
            {
                Take();
                return;
            }
    }

    private void Take()
    {
        if (List.SelectedItem is PickLine line) SelectedId = line.Id;
        Panel.IsOpen = false;
        Open.Focus();
    }
}
