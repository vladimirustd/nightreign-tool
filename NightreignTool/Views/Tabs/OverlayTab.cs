using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using NightreignTool.Controls;
using NightreignTool.Features;
using NightreignTool.ViewModels;
using NightreignTool.Views.Windows;
using Panel = NightreignTool.ViewModels.Panel;

namespace NightreignTool.Views.Tabs;

/// <summary>The panels over the game: each with a picture of itself, its switch and its size; sets of them; how they look.</summary>
public sealed class OverlayTab : UserControl
{
    private const double PictureHigh = 118;
    private static readonly Dictionary<Panel, string> Switches = new()
    {
        [Panel.Boss] = "o.boss", [Panel.Target] = "o.target", [Panel.Bosses] = "o.bosses", [Panel.Meter] = "o.meter", [Panel.You] = "o.you", [Panel.Buildup] = "o.buildup", [Panel.Effects] = "o.effects", [Panel.Health] = "o.health",
        [Panel.Team] = "o.team", [Panel.Active] = "o.active", [Panel.Moves] = "o.moves", [Panel.Compass] = "o.compass", [Panel.Map] = "o.map", [Panel.Clock] = "r.overlay", [Panel.Radar] = "o.radar", [Panel.Guide] = "o.guide", [Panel.Cross] = "o.cross"
    };

    private readonly Toolbox _tool;

    public OverlayTab(Toolbox tool)
    {
        _tool = tool;
        var page = new StackPanel { Margin = new Thickness(12, 10, 4, 4) };
        page.Children.Add(new TextBlock { Text = "Small panels over the game. They only read, stay where you put them, and come back as you left them when the tool starts again.", Style = (Style)FindResource("Dim"), Margin = new Thickness(0, 0, 8, 8) });
        var top = new Columns { Least = 330, Most = 2 };
        foreach (var group in new[] { "Sets", "Tells you", "How it looks" }) top.Children.Add(new FunctionBox { Tab = "Overlay", Group = group });
        page.Children.Add(top);
        foreach (var group in tool.Catalog.GroupsOf("Overlay").Except(["Sets", "Tells you", "How it looks"]))
        {
            page.Children.Add(new TextBlock { Text = group, Style = (Style)FindResource("BoxTitle"), Margin = new Thickness(2, 6, 0, 6) });
            var cards = new Columns { Least = 236, Most = 5 };
            foreach (var panel in Switches.Where(s => tool.Catalog.ById[s.Value].Group == group)) cards.Children.Add(Card(panel.Key, tool.Catalog.ById[panel.Value]));
            page.Children.Add(cards);
            var others = Catalog.LinesOf(tool.Catalog.All.Where(f => f.Tab == "Overlay" && f.Group == group && !Switches.ContainsValue(f.Id))).ToList();
            if (others.Count > 0) page.Children.Add(new Border { Style = (Style)FindResource("Box"), Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 4, 12, 4), Child = new ItemsControl { ItemsSource = others, Focusable = false } });
        }

        FunctionBox.Fill(page, tool.Catalog);
        Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = page };
    }

    private Border Card(Panel panel, Feature on)
    {
        var picture = new PanelView(panel) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        picture.Take(PanelSamples.Of(panel), (1, 0.8, false));
        var meadow = new LinearGradientBrush(Color.FromRgb(0x6E, 0x7C, 0x66), Color.FromRgb(0x2C, 0x33, 0x3F), 90);
        meadow.Freeze();
        var shown = new Border
        {
            Background = meadow, CornerRadius = new CornerRadius(4, 4, 0, 0), Height = PictureHigh, Padding = new Thickness(8), Cursor = System.Windows.Input.Cursors.Hand,
            Child = new Viewbox { Child = picture, StretchDirection = StretchDirection.DownOnly, Stretch = Stretch.Uniform }
        };
        shown.MouseLeftButtonUp += (_, _) => on.Trigger();

        var size = new NumberBox { Minimum = 0.6, Maximum = 2.5, Increment = 0.1, FormatString = "0.##", Width = 58, Value = _tool.Overlay.SizeOf(panel), VerticalAlignment = VerticalAlignment.Center, ToolTip = "Its size; 1 is normal" };
        System.Windows.Automation.AutomationProperties.SetName(size, $"Size of {on.Name}");
        size.Committed += v => _tool.Overlay.SetSize(panel, v);
        _tool.Overlay.Resized += p => { if (p == panel) size.Value = _tool.Overlay.SizeOf(panel); };
        var below = new DockPanel { Margin = new Thickness(12, 0, 8, 4), LastChildFill = false };
        below.Children.Add(new TextBlock { Text = "Size", Foreground = (Brush)FindResource("DimBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 0, 0) });
        DockPanel.SetDock(size, Dock.Right);
        below.Children.Add(size);

        var card = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Background = (Brush)FindResource("PanelBrush"), Margin = new Thickness(0, 0, 8, 8), ToolTip = on.Hint };
        card.SetBinding(Border.BorderBrushProperty, new Binding(nameof(Toggle.On)) { Source = on, Converter = new EdgeOf((Brush)FindResource("SelectedEdgeBrush"), (Brush)FindResource("BorderBrush")) });
        card.Child = new StackPanel { Children = { shown, new ItemsControl { ItemsSource = new[] { on }, Focusable = false, Margin = new Thickness(8, 3, 8, 0) }, below } };
        return card;
    }

    private sealed class EdgeOf(Brush on, Brush off) : IValueConverter
    {
        public object Convert(object value, System.Type type, object parameter, System.Globalization.CultureInfo culture) => value is true ? on : off;
        public object ConvertBack(object value, System.Type type, object parameter, System.Globalization.CultureInfo culture) => throw new System.NotSupportedException();
    }
}
