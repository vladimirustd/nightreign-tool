using System.Windows;
using System.Windows.Controls;
using NightreignTool.Controls;

namespace NightreignTool.Views.Tabs;

/// <summary>A page that only holds functions: each group in a box, the boxes in as many columns as fit.</summary>
public sealed class BoxesTab : UserControl
{
    /// <param name="text">What the page is about; "" says nothing.</param>
    /// <param name="own">What stands above the boxes besides.</param>
    public BoxesTab(Toolbox tool, string tab, string text = "", UIElement? own = null)
    {
        var boxes = new Columns();
        foreach (var group in tool.Catalog.GroupsOf(tab)) boxes.Children.Add(new FunctionBox { Tab = tab, Group = group });
        var page = new StackPanel { Margin = new Thickness(12, 10, 4, 4) };
        if (text != "") page.Children.Add(new TextBlock { Text = text, Style = (Style)FindResource("Dim"), Margin = new Thickness(0, 0, 8, 6) });
        page.Children.Add(new SeenLegend { Margin = new Thickness(0, 0, 8, 8) });
        if (own != null) page.Children.Add(own);
        page.Children.Add(boxes);
        FunctionBox.Fill(page, tool.Catalog);
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = page };
    }
}
