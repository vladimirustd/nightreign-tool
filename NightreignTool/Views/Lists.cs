using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace NightreignTool.Views;

/// <summary>What the mouse has hit in a list.</summary>
public static class Lists
{
    /// <summary>One of the lines, not the scroll bar or the empty room below them.</summary>
    public static bool IsLine(object? hit, ListBox list)
    {
        for (var at = hit as DependencyObject; at != null && at != list; at = Above(at))
            if (at is ListBoxItem) return true;
        return false;
    }

    // a text made of several pieces is hit at one of them, and a piece is no visual
    private static DependencyObject? Above(DependencyObject at) => at is Visual or Visual3D ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
}
