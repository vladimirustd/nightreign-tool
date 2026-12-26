using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using NightreignTool.Features;

namespace NightreignTool.Controls;

/// <summary>A titled box with a group of the catalog's functions, one line each. What it holds itself (its content) stands before them.</summary>
public sealed class FunctionBox : ContentControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(FunctionBox), new PropertyMetadata(""));
    public static readonly DependencyProperty LinesProperty = DependencyProperty.Register(nameof(Lines), typeof(IEnumerable), typeof(FunctionBox));
    public static readonly DependencyProperty AfterProperty = DependencyProperty.Register(nameof(After), typeof(object), typeof(FunctionBox));

    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public IEnumerable? Lines { get => (IEnumerable?)GetValue(LinesProperty); set => SetValue(LinesProperty, value); }

    /// <summary>What stands below the lines.</summary>
    public object? After
    {
        get => GetValue(AfterProperty);
        set
        {
            SetValue(AfterProperty, value);
            if (value != null) AddLogicalChild(value);
        }
    }

    /// <summary>Which group of the catalog.</summary>
    public string Tab { get; set; } = "";
    public string Group { get; set; } = "";

    /// <summary>Its other groups that shall stand here too, with the first one's title.</summary>
    public string Also { get; set; } = "";

    protected override IEnumerator LogicalChildren
    {
        get
        {
            var all = new List<object>();
            for (var own = base.LogicalChildren; own?.MoveNext() == true;) all.Add(own.Current);
            if (After != null) all.Add(After);
            return all.GetEnumerator();
        }
    }

    /// <summary>Puts the functions into the boxes and <see cref="FunctionChip"/>s of a page. What has a chip of its own is not repeated as a line.</summary>
    public static void Fill(DependencyObject page, Catalog catalog)
    {
        var all = Within(page).ToList();
        var placed = new HashSet<Feature>();
        foreach (var chip in all.OfType<FunctionChip>())
        {
            if (!catalog.ById.TryGetValue(chip.Id, out var f)) // the mod has nothing for it
            {
                chip.Visibility = Visibility.Collapsed;
                continue;
            }

            chip.Take(f);
            placed.Add(f);
        }

        foreach (var box in all.OfType<FunctionBox>().Where(b => b.Tab != ""))
        {
            if (box.Title == "") box.Title = box.Group;
            var groups = box.Also.Split('|', StringSplitOptions.RemoveEmptyEntries).Prepend(box.Group).ToList();
            if (groups.FirstOrDefault(g => !catalog.GroupsOf(box.Tab).Contains(g) && !catalog.Missing.Any(m => m.Tab == box.Tab && m.Group == g)) is { } unknown) throw new ArgumentException($"The page {box.Tab} has no group {unknown}");
            var lines = groups.SelectMany(g => Catalog.LinesOf(catalog.All.Where(f => f.Tab == box.Tab && f.Group == g && !placed.Contains(f)))).ToList();
            box.Lines = lines;
            if (lines.Count == 0 && box.Content == null && box.After == null) box.Visibility = Visibility.Collapsed;
        }

        // a page's own button for a function that this mod has nothing for
        foreach (var part in all.OfType<UIElement>().Where(p => p is not FunctionChip && Shows.GetId(p) is { Length: > 0 } id && !catalog.ById.ContainsKey(id))) part.Visibility = Visibility.Collapsed;

        if (all.OfType<SeenLegend>().FirstOrDefault() is { } legend) legend.Say(On(page, catalog).Select(f => f.Tag));
    }

    /// <summary>All functions that a page shows, wherever they stand on it.</summary>
    public static HashSet<Feature> On(DependencyObject page, Catalog catalog)
    {
        var there = new HashSet<Feature>();
        foreach (var part in Within(page).Prepend(page))
        {
            if (Shows.GetId(part) is { Length: > 0 } id && catalog.ById.TryGetValue(id, out var shown)) there.Add(shown);
            var lines = part switch { FunctionBox { Lines: { } own } => own.Cast<object?>(), ItemsControl { ItemsSource: { } source } => source.Cast<object?>(), FunctionChip { Content: { } own } => [own], _ => [] };
            foreach (var line in lines)
                foreach (var f in line switch { Bundle b => b.Chips, Feature one => one.Chips.Prepend(one), _ => [] }) there.Add(f);
        }

        return there;
    }

    public static IEnumerable<DependencyObject> Within(DependencyObject from)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var below in Within(child)) yield return below;
        }
    }
}

/// <summary>One function as a small button somewhere on a page.</summary>
public sealed class FunctionChip : ContentControl
{
    public string Id { get; set; } = "";

    /// <summary>Other words than the catalog's.</summary>
    public string Label { get; set; } = "";

    public FunctionChip()
    {
        Focusable = false;
        VerticalAlignment = VerticalAlignment.Center;
    }

    internal void Take(Feature f)
    {
        Shows.SetId(this, f.Id);
        if (Label != "") f.Short = Label;
        ContentTemplateSelector = (DataTemplateSelector)FindResource("ChipTemplates");
        Content = f;
    }
}

/// <summary>A small button for what happens once, one that stays pressed for a switch.</summary>
public sealed class ChipTemplates : DataTemplateSelector
{
    public DataTemplate? Act { get; set; }
    public DataTemplate? Switch { get; set; }
    public override DataTemplate? SelectTemplate(object item, DependencyObject container) => item is Toggle ? Switch : Act;
}

/// <summary>On a page's own button: which function of the catalog it is, so that a right click and the checks know it.</summary>
public static class Shows
{
    public static readonly DependencyProperty IdProperty = DependencyProperty.RegisterAttached("Id", typeof(string), typeof(Shows), new PropertyMetadata(""));
    public static string GetId(DependencyObject on) => (string)on.GetValue(IdProperty);
    public static void SetId(DependencyObject on, string id) => on.SetValue(IdProperty, id);
}

/// <summary>Boxes in columns: as many as fit, each box into the column that is the shortest so far.</summary>
public sealed class Columns : Panel
{
    /// <summary>A column is never narrower, unless there is only one.</summary>
    public double Least { get; set; } = 340;
    public int Most { get; set; } = 3;

    private int[] _in = [];

    private int CountFor(double width) => double.IsInfinity(width) ? 1 : Math.Clamp((int)(width / Least), 1, Most);

    protected override Size MeasureOverride(Size room)
    {
        var count = CountFor(room.Width);
        var width = double.IsInfinity(room.Width) ? Least : room.Width / count;
        var high = new double[count];
        _in = new int[InternalChildren.Count];
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            child.Measure(new Size(width, double.PositiveInfinity));
            var to = 0;
            for (var c = 1; c < count; c++) if (high[c] < high[to] - 1) to = c;
            _in[i] = to;
            high[to] += child.DesiredSize.Height;
        }

        return new Size(double.IsInfinity(room.Width) ? width : room.Width, high.Max());
    }

    protected override Size ArrangeOverride(Size room)
    {
        var count = CountFor(room.Width);
        var width = room.Width / count;
        var high = new double[count];
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            var c = Math.Min(_in[i], count - 1);
            child.Arrange(new Rect(c * width, high[c], width, child.DesiredSize.Height));
            high[c] += child.DesiredSize.Height;
        }

        return room;
    }
}

/// <summary>A name and the small mark behind it: the name gives way when there is no room, the mark never.</summary>
public sealed class NameRow : Panel
{
    protected override Size MeasureOverride(Size room)
    {
        var mark = InternalChildren[1];
        mark.Measure(room);
        InternalChildren[0].Measure(new Size(Math.Max(0, room.Width - mark.DesiredSize.Width), room.Height));
        return new Size(InternalChildren[0].DesiredSize.Width + mark.DesiredSize.Width, Math.Max(InternalChildren[0].DesiredSize.Height, mark.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size room)
    {
        double name = Math.Min(InternalChildren[0].DesiredSize.Width, room.Width - InternalChildren[1].DesiredSize.Width);
        InternalChildren[0].Arrange(new Rect(0, 0, Math.Max(0, name), room.Height));
        InternalChildren[1].Arrange(new Rect(Math.Max(0, name), 0, InternalChildren[1].DesiredSize.Width, room.Height));
        return room;
    }
}
