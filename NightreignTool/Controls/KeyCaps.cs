using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using NightreignTool.Utilities;

namespace NightreignTool.Controls;

/// <summary>
/// Keys as they look on a keyboard: each in a cap of its own, with a plus between those that are pressed together ("Ctrl + LMB"), and a stroke between those of which either does it ("Q / E").
/// What is on the mouse is a small mouse with that button or the wheel marked, and its tooltip says it in words. The four round buttons of an Xbox controller have their colours.
/// The pages show it as an element, the panels over the game draw it with <see cref="Draw"/>.
/// </summary>
public sealed class KeyCaps : FrameworkElement
{
    private const double Beside = 6, Below = 2, Round = 3.5, Between = 4;

    private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static Brush Side => Look.Brush("BorderStrong");
    private static Brush Top => Look.Brush("Raised");
    private static Brush Letters => Look.Brush("Text");
    private static Brush Joint => Look.Brush("Faint");

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(KeyCaps),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((KeyCaps)d).ToolTip = InWords((string)e.NewValue) is var words && words != (string)e.NewValue ? words : null));
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(nameof(Size), typeof(double), typeof(KeyCaps),
        new FrameworkPropertyMetadata(11.5, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty IsLitProperty = DependencyProperty.Register(nameof(IsLit), typeof(bool), typeof(KeyCaps), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsPadProperty = DependencyProperty.Register(nameof(IsPad), typeof(bool), typeof(KeyCaps), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The names of the keys as <see cref="Services.GameKeys"/> gives them.</summary>
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    /// <summary>Of the letters.</summary>
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    /// <summary>The chosen one: with a bright edge.</summary>
    public bool IsLit { get => (bool)GetValue(IsLitProperty); set => SetValue(IsLitProperty, value); }

    /// <summary>They are a controller's buttons: "A" is a round green one, not the key A.</summary>
    public bool IsPad { get => (bool)GetValue(IsPadProperty); set => SetValue(IsPadProperty, value); }

    private static Brush Solid(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static readonly Brush Green = Solid(0x6C, 0xC2, 0x5C), Red = Solid(0xE0, 0x62, 0x58), Blue = Solid(0x5B, 0x9C, 0xE6), Yellow = Solid(0xE6, 0xBE, 0x4A);
    private static Brush ColourOf(string key) => key switch { "A" => Green, "B" => Red, "X" => Blue, "Y" => Yellow, _ => Letters };

    /// <summary>How high a cap is whose letters have this size.</summary>
    public static double HeightOf(double size) => Math.Ceiling(size * 1.33) + 5;

    /// <summary>The caps and what stands between them.</summary>
    private static (string Text, bool IsKey)[] PartsOf(string keys) =>
        [.. System.Text.RegularExpressions.Regex.Split(keys, @"( \+ | / )").Where(p => p.Trim() != "").Select(p => (p.Trim(), !(p is " + " or " / ")))];

    private static FormattedText Letter(string text, double size, Brush brush, double dpi) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, brush, dpi);

    #region The mouse

    private static Brush Marked => Look.Brush("AccentText");

    /// <summary>Of a mouse's height.</summary>
    private const double MouseWide = 0.68, ButtonsHigh = 0.43;
    private const double ForArrow = 10, ForSide = 3;

    private static bool IsMouse(string key) => key is "LMB" or "RMB" or "MMB" || IsWheel(key) || IsNumbered(key);
    private static bool IsWheel(string key) => key is "Wheel up" or "Wheel down";
    private static bool IsNumbered(string key) => key.StartsWith("Mouse ", StringComparison.Ordinal);

    private static double WidthOfMouse(string key, double height) => Math.Round(height * MouseWide) + (IsWheel(key) ? ForArrow : IsNumbered(key) ? ForSide : 0);

    /// <summary>For the tooltip and for whoever has the page read to him: what the pictures show, in words.</summary>
    public static string InWords(string keys) => string.Concat(System.Text.RegularExpressions.Regex.Split(keys ?? "", @"( \+ | / )").Select(k => k switch
    {
        "LMB" => "left mouse button", "RMB" => "right mouse button", "MMB" => "middle mouse button", "Wheel up" => "mouse wheel up", "Wheel down" => "mouse wheel down", "Mouse 4" => "mouse button 4 (side, back)",
        "Mouse 5" => "mouse button 5 (side, forward)", _ => IsNumbered(k) ? $"mouse button {k[6..]}" : k
    }));

    private static void DrawMouse(DrawingContext d, string key, Point at, double height, double dpi, bool isLit)
    {
        var line = Look.Pen(isLit ? "AccentText" : "Text");
        var body = new Rect(at.X + 0.5 + (IsNumbered(key) ? ForSide : 0), at.Y + 0.5, Math.Round(height * MouseWide) - 1, height - 1);
        var (middle, below) = (body.X + body.Width / 2, Math.Round(body.Y + body.Height * ButtonsHigh) + 0.5);
        var shape = new RectangleGeometry(body, body.Width / 2, body.Width / 2);
        shape.Freeze();
        d.DrawGeometry(Top, null, shape);
        if (key is "LMB" or "RMB")
        {
            d.PushClip(shape);
            d.DrawRectangle(Marked, null, new Rect(key == "LMB" ? body.X : middle, body.Y, body.Width / 2, below - body.Y));
            d.Pop();
            d.DrawLine(line, new Point(middle, body.Y), new Point(middle, below));
        }

        d.DrawLine(line, new Point(body.X, below), new Point(body.Right, below));
        d.DrawGeometry(null, line, shape);
        if (key == "MMB" || IsWheel(key)) d.DrawRoundedRectangle(Marked, null, new Rect(middle - 1.75, body.Y + (below - body.Y) * 0.22, 3.5, (below - body.Y) * 0.66), 1.75, 1.75);
        if (IsWheel(key))
        {
            var (tip, foot, x) = key == "Wheel up" ? (-3.5, 2.5, body.Right + 6) : (3.5, -2.5, body.Right + 6);
            var y = body.Y + body.Height / 2;
            var arrow = new PathGeometry([new PathFigure(new Point(x, y + tip), [new PolyLineSegment([new Point(x + 4, y + foot), new Point(x - 4, y + foot)], false)], true)]);
            arrow.Freeze();
            d.DrawGeometry(Marked, null, arrow);
        }

        if (!IsNumbered(key)) return;
        var number = Letter(key[6..], height * 0.44, Letters, dpi);
        d.DrawText(number, new Point(middle - number.Width / 2, (below + body.Bottom - number.Height) / 2 - 0.5));
        if (key is "Mouse 4" or "Mouse 5") d.DrawRoundedRectangle(Marked, null, new Rect(at.X, body.Y + body.Height * (key == "Mouse 5" ? 0.26 : 0.52), ForSide, body.Height * 0.24), 1, 1); // the two under the thumb
    }

    #endregion

    private static double WidthOf((string Text, bool IsKey) part, double size, double dpi) =>
        part.IsKey && IsMouse(part.Text) ? WidthOfMouse(part.Text, HeightOf(size)) : part.IsKey ? Math.Max(HeightOf(size) + 1, Math.Ceiling(Letter(part.Text, size, Letters, dpi).Width) + 2 * Beside) : Math.Ceiling(Letter(part.Text, size, Joint, dpi).Width);

    public static double WidthOf(string keys, double size, double dpi) => PartsOf(keys) is { Length: > 0 } parts ? parts.Sum(p => WidthOf(p, size, dpi)) + (parts.Length - 1) * Between : 0;

    /// <summary>Draws the caps with their upper left corner at a point; gives their width.</summary>
    public static double Draw(DrawingContext d, string keys, Point at, double size, double dpi, bool isLit = false, bool isPad = false)
    {
        var (x, height) = (at.X, HeightOf(size));
        foreach (var part in PartsOf(keys))
        {
            var width = WidthOf(part, size, dpi);
            if (part.IsKey && IsMouse(part.Text))
            {
                DrawMouse(d, part.Text, new Point(x, at.Y), height, dpi, isLit);
                x += width + Between;
                continue;
            }

            var letters = Letter(part.Text, size, part.IsKey ? isPad ? ColourOf(part.Text) : Letters : Joint, dpi);
            if (part.IsKey)
            {
                var round = isPad && part.Text.Length == 1 ? height / 2 : Round;
                d.DrawRoundedRectangle(isLit ? Look.Brush("SelectedEdge") : Side, null, new Rect(x, at.Y, width, height), round, round);
                d.DrawRoundedRectangle(isLit ? Look.Brush("RowSelected") : Top, Look.Pen(isLit ? "AccentText" : "SelectedEdge"), new Rect(x + 0.5, at.Y + 0.5, width - 1, height - 1 - Below), round, round);
            }

            d.DrawText(letters, new Point(x + (width - letters.Width) / 2, at.Y + (height - (part.IsKey ? Below : 0) - letters.Height) / 2));
            x += width + Between;
        }

        return Math.Max(0, x - Between - at.X);
    }

    private double Dpi => VisualTreeHelper.GetDpi(this).PixelsPerDip;

    protected override Size MeasureOverride(Size room) => string.IsNullOrEmpty(Text) ? new Size(0, 0) : new Size(WidthOf(Text, Size, Dpi), HeightOf(Size));

    protected override void OnRender(DrawingContext d)
    {
        if (!string.IsNullOrEmpty(Text)) Draw(d, Text, new Point(0, 0), Size, Dpi, IsLit, IsPad);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>A screen reader reads the names.</summary>
    private sealed class Peer(KeyCaps owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetNameCore() => InWords(owner.Text);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
    }
}
