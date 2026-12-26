using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace NightreignTool.Utilities;

/// <summary>The window's colours (App.xaml) for whatever is drawn by hand: key caps, the panels and lines over the game. So there is one place where a colour is chosen.</summary>
public static class Look
{
    private static readonly Dictionary<string, Brush> Brushes = [];
    private static readonly Dictionary<(string, double), Pen> Pens = [];

    /// <param name="name">As in App.xaml, without "Brush".</param>
    public static Color Color(string name) => ((SolidColorBrush)Application.Current.FindResource(name + "Brush")).Color;

    public static Brush Brush(string name)
    {
        if (Brushes.TryGetValue(name, out var brush)) return brush;
        brush = new SolidColorBrush(Color(name));
        brush.Freeze();
        return Brushes[name] = brush;
    }

    public static Pen Pen(string name, double thickness = 1)
    {
        if (Pens.TryGetValue((name, thickness), out var pen)) return pen;
        pen = new Pen(Brush(name), thickness);
        pen.Freeze();
        return Pens[(name, thickness)] = pen;
    }

    /// <summary>The ground of what lies over the game.</summary>
    /// <param name="strength">0: nothing is to be seen of it, 1: nothing of the game behind it.</param>
    public static Brush Ground(double strength)
    {
        var c = Color("Shell");
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromArgb((byte)(strength * 255), c.R, c.G, c.B));
        brush.Freeze();
        return brush;
    }
}
