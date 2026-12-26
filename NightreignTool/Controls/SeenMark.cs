using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NightreignTool.Utilities;

namespace NightreignTool.Controls;

/// <summary>What teammates see of a function, as a small picture (<see cref="Features.Feature.Tag"/>). Each kind has a shape of its own, not only a colour.</summary>
public sealed class SeenMark : FrameworkElement
{
    private const double Wide = 15, High = 12;

    /// <summary>Tag, colour, words of the legend; in the legend's order.</summary>
    public static readonly (string Tag, string Color, string Words)[] Kinds =
    [
        ("whole run", "Attached", "your teammates see it"), ("partly shared", "Warn", "they see a part of it"), ("your game only", "Note", "only in your game"), ("whole run?", "Dim", "not known who sees it"), ("solo", "NotAttached", "for playing alone")
    ];

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(string), typeof(SeenMark), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }

    protected override Size MeasureOverride(Size room) => Kind == "" ? new Size() : new Size(Wide, High);

    protected override void OnRender(DrawingContext d)
    {
        if (Kinds.FirstOrDefault(k => k.Tag == Kind) is not { Tag: not null } kind) return;
        d.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // the tip shows between its lines too
        var fill = Look.Brush(kind.Color);
        var line = Look.Pen(kind.Color, 1.2);
        switch (kind.Tag)
        {
            case "whole run": // two people
                Person(d, 5, fill, null);
                Person(d, 10.5, fill, null);
                break;
            case "partly shared": // two, one of them only an outline
                Person(d, 4.5, fill, null);
                Person(d, 11, null, line);
                break;
            case "your game only": // a screen
                d.DrawRoundedRectangle(null, line, new Rect(1.6, 1.6, 11.8, 7), 1, 1);
                d.DrawLine(line, new Point(5, 11), new Point(10, 11));
                break;
            case "solo": // one person
                Person(d, 7.5, null, line);
                break;
            default:
                Person(d, 5, null, line);
                Person(d, 10.5, null, line);
                break;
        }
    }

    private static void Person(DrawingContext d, double x, Brush? fill, Pen? line)
    {
        d.DrawEllipse(fill, line, new Point(x, 3.3), 1.9, 1.9);
        var body = new StreamGeometry();
        using (var g = body.Open())
        {
            g.BeginFigure(new Point(x - 3, 11), true, true);
            g.ArcTo(new Point(x + 3, 11), new Size(3, 4.4), 0, false, SweepDirection.Clockwise, true, false);
        }

        body.Freeze();
        d.DrawGeometry(fill, line, body);
    }
}

/// <summary>What the marks of a page mean, in one line (<see cref="FunctionBox.Fill"/> says which ones it has).</summary>
public sealed class SeenLegend : WrapPanel
{
    public void Say(IEnumerable<string> tags)
    {
        var there = tags.ToHashSet();
        Children.Clear();
        foreach (var kind in SeenMark.Kinds.Where(k => there.Contains(k.Tag)))
            Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 0),
                Children = { new SeenMark { Kind = kind.Tag, VerticalAlignment = VerticalAlignment.Center }, new TextBlock { Text = kind.Words, FontSize = 11, Foreground = Look.Brush("Dim"), Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center } }
            });
        Visibility = Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }
}
