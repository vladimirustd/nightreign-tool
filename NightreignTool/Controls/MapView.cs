using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using NightreignTool.GameData;
using NightreignTool.Services;
using NightreignTool.ViewModels;

namespace NightreignTool.Controls;

/// <summary>The expedition map with its places, both night circles, the ring and everybody near. Wheel: closer and further away;
/// drag: move; click: choose a place, a night's circle or an enemy; double click: go there.</summary>
public sealed class MapView : FrameworkElement
{
    private const double Size = 1536, Closest = 12, IconSize = 26, Hit = 15, HitSomeone = 9;
    private const double FinalRadius = 40; // PlayAreaCreateCommonParam.secondCircleRadius: the closed ring around a night boss

    private static readonly Pen Ring = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0x5A, 0xB0, 0xF5)), 2.5)), Next = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF)), 1.6) { DashStyle = new DashStyle([4, 3], 0) }),
        Night = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0xE0, 0x7B, 0x3A)), 2)), Chosen = Frozen(new Pen(Brushes.White, 2)), Changed = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0xC9, 0x7B, 0xF2)), 2.4)), Edge = Frozen(new Pen(Brushes.Black, 1.2));
    private static readonly Brush Enemy = Frozen(new SolidColorBrush(Color.FromRgb(0xF0, 0x60, 0x5C))), Horde = Frozen(new SolidColorBrush(Color.FromRgb(0x7A, 0x34, 0x32))), Friend = Frozen(new SolidColorBrush(Color.FromRgb(0x5C, 0xC4, 0x6A))), Me = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xD0, 0x4A))),
        Plate = Frozen(new SolidColorBrush(Color.FromArgb(0xC8, 0x12, 0x12, 0x12)));

    private static T Frozen<T>(T x) where T : Freezable
    {
        x.Freeze();
        return x;
    }

    private double _zoom = 1; // 1: the whole map fits
    private Point _middle = new(Size / 2, Size / 2); // the map point in the middle of the view
    private Point? _grab;
    private Point _grabMiddle;
    private bool _moved;

    public MapView()
    {
        ClipToBounds = true;
        Focusable = true;
        ToolTip = new System.Windows.Controls.ToolTip { Visibility = Visibility.Collapsed };
    }

    #region What it shows

    public ImageSource? Map { get; set; }
    public IReadOnlyList<MapPlace> Places { get; set; } = [];
    public IReadOnlyList<NightCircle> Nights { get; set; } = [];
    public IReadOnlyList<RunViewModel.Someone> Near { get; set; } = [];
    public (System.Numerics.Vector2 At, float Angle)? Player { get; set; }
    public (System.Numerics.Vector2 At, double Radius)? RingNow { get; set; }
    public (System.Numerics.Vector2 At, double Radius)? RingNext { get; set; }
    /// <summary>The <see cref="MapPlace"/>, <see cref="NightCircle"/> or <see cref="RunViewModel.Someone"/> that was chosen; null: nothing.</summary>
    public object? Selected { get; private set; }

    /// <summary>Whether another one stands, or shall stand, in the place of this enemy, place's boss or night's boss.</summary>
    public Func<object, bool> IsChanged { get; set; } = _ => false;

    /// <summary>Something was clicked (null: beside everything).</summary>
    public event Action<object?>? Picked;

    /// <summary>A double click: go there. The point is given in map units.</summary>
    public event Action<System.Numerics.Vector2, MapPlace?>? Wanted;

    public void Redraw() => InvalidateVisual();

    public void Select(object? what, bool show)
    {
        Selected = what;
        if (AtOf(what) is { } at && show && _zoom > 1.01) _middle = Keep(new Point(at.X, at.Y));
        InvalidateVisual();
    }

    private static System.Numerics.Vector2? AtOf(object? what) => what switch { MapPlace p => p.At, NightCircle n => n.At, RunViewModel.Someone s => s.At, _ => null };

    /// <summary>The same one, though he has moved or lost health since.</summary>
    private static bool IsSame(object? a, object? b) => a is RunViewModel.Someone x && b is RunViewModel.Someone y ? x.Handle == y.Handle : Equals(a, b);

    public void LookAt(System.Numerics.Vector2 at)
    {
        _middle = Keep(new Point(at.X, at.Y));
        InvalidateVisual();
    }

    #endregion

    #region Map and screen

    private double Fit => Math.Max(0.05, Math.Min(ActualWidth, ActualHeight) / Size);
    private double Scale => Fit * _zoom;
    private Point ToScreen(double x, double y) => new((x - _middle.X) * Scale + ActualWidth / 2, (y - _middle.Y) * Scale + ActualHeight / 2);
    private Point ToMap(Point p) => new((p.X - ActualWidth / 2) / Scale + _middle.X, (p.Y - ActualHeight / 2) / Scale + _middle.Y);

    /// <summary>Holds the middle where the map still fills the view.</summary>
    private Point Keep(Point p)
    {
        double w = Math.Min(Size / 2, ActualWidth / 2 / Scale), h = Math.Min(Size / 2, ActualHeight / 2 / Scale);
        return new Point(Math.Clamp(p.X, w, Size - w), Math.Clamp(p.Y, h, Size - h));
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        _middle = Keep(_middle);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        var at = e.GetPosition(this);
        var before = ToMap(at);
        _zoom = Math.Clamp(_zoom * Math.Pow(1.2, Math.Sign(e.Delta)), 1, Closest);
        var after = ToMap(at);
        _middle = Keep(new Point(_middle.X + before.X - after.X, _middle.Y + before.Y - after.Y));
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        var at = e.GetPosition(this);
        if (e.ClickCount == 2)
        {
            var map = ToMap(at);
            if (map.X is >= 0 and < Size && map.Y is >= 0 and < Size) Wanted?.Invoke(new System.Numerics.Vector2((float)map.X, (float)map.Y), Under(at));
            return;
        }

        (_grab, _grabMiddle, _moved) = (at, _middle, false);
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var at = e.GetPosition(this);
        if (_grab is { } from)
        {
            if (!_moved && (at - from).Length < 4) return;
            _moved = true;
            _middle = Keep(new Point(_grabMiddle.X - (at.X - from.X) / Scale, _grabMiddle.Y - (at.Y - from.Y) / Scale));
            InvalidateVisual();
            return;
        }

        var text = Anything(at) switch { MapPlace p => p.Title, NightCircle n => NightText(n), RunViewModel.Someone { IsPlayer: false } s => $"{s.Name}, {s.Health:P0} HP", RunViewModel.Someone s => s.Name, _ => null };
        var tip = (System.Windows.Controls.ToolTip)ToolTip;
        tip.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
        Cursor = text == null ? null : Cursors.Hand;
        if (text != null) tip.Content = text;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        ReleaseMouseCapture();
        if (_grab != null && !_moved)
        {
            Selected = Anything(e.GetPosition(this)) is var what and not RunViewModel.Someone { IsPlayer: true } ? what : null;
            Picked?.Invoke(Selected);
            InvalidateVisual();
        }

        _grab = null;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) => _grab = null;

    private double Distance(Point screen, System.Numerics.Vector2 map) => (ToScreen(map.X, map.Y) - screen).Length;

    /// <summary>What lies under a point of the screen: the closest one; an enemy before the place he stands at.</summary>
    public object? Anything(Point screen)
    {
        var place = Under(screen);
        var night = Nights.Where(n => Distance(screen, n.At) < Hit).MinBy(n => Distance(screen, n.At));
        var someone = Near.Where(n => Distance(screen, n.At) < HitSomeone).OrderBy(n => Distance(screen, n.At) - (n.IsBoss ? 4 : 0)).FirstOrDefault(); // a boss before those around him
        double far(System.Numerics.Vector2? at) => at is { } a ? Distance(screen, a) : double.MaxValue;
        if (someone != null && far(someone.At) <= Math.Min(far(place?.At), far(night?.At)) + 4) return someone;
        return far(night?.At) < far(place?.At) ? night : place;
    }

    private MapPlace? Under(Point screen) => Places.Where(p => Distance(screen, p.At) < Hit).MinBy(p => Distance(screen, p.At));

    #endregion

    #region Drawing

    private static string NightText(NightCircle n) => $"Night {n.Night}: {(n.Boss == "" ? "?" : n.Boss)}";

    protected override void OnRender(DrawingContext d)
    {
        d.DrawRectangle(Utilities.Look.Brush("Shell"), null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (ActualWidth < 10 || ActualHeight < 10) return;
        var corner = ToScreen(0, 0);
        if (Map != null)
        {
            const double edge = 14; // the outermost tiles end in a white strip
            d.PushClip(new RectangleGeometry(new Rect(corner.X + edge * Scale, corner.Y, (Size - 2 * edge) * Scale, Size * Scale)));
            d.DrawImage(Map, new Rect(corner.X, corner.Y, Size * Scale, Size * Scale));
            d.Pop();
        }

        foreach (var n in Nights)
        {
            var at = ToScreen(n.At.X, n.At.Y);
            d.DrawEllipse(null, Night, at, Math.Max(15, FinalRadius * Scale), Math.Max(15, FinalRadius * Scale));
            d.DrawEllipse(Night.Brush, Edge, at, 9, 9);
            Text(d, n.Night.ToString(), at, 12, Brushes.Black, true);
            Mark(d, n, at, 13);
        }

        if (RingNext is { } next) d.DrawEllipse(null, Next, ToScreen(next.At.X, next.At.Y), next.Radius * Scale, next.Radius * Scale);
        if (RingNow is { } ring) d.DrawEllipse(null, Ring, ToScreen(ring.At.X, ring.At.Y), ring.Radius * Scale, ring.Radius * Scale);

        foreach (var p in Places)
        {
            var at = ToScreen(p.At.X, p.At.Y);
            if (at.X < -30 || at.Y < -30 || at.X > ActualWidth + 30 || at.Y > ActualHeight + 30) continue;
            if (p.Icon > 0 && Pack.Current.Menu(p.Icon) is { } icon) d.DrawImage(icon, new Rect(at.X - IconSize / 2, at.Y - IconSize / 2, IconSize, IconSize));
            else d.DrawEllipse(p.Kind == "Night Horde" ? Horde : Brushes.Silver, Edge, at, 3.5, 3.5);
            Mark(d, p, at, 15);
        }

        foreach (var n in Near)
        {
            var at = ToScreen(n.At.X, n.At.Y);
            d.DrawEllipse(n.IsPlayer ? Friend : Enemy, Edge, at, n.IsPlayer || n.IsBoss ? 6 : 3, n.IsPlayer || n.IsBoss ? 6 : 3);
            if (!n.IsPlayer) Mark(d, n, at, n.IsBoss ? 9 : 6);
        }

        if (Player is { } me) Arrow(d, ToScreen(me.At.X, me.At.Y), me.Angle);

        if (AtOf(Selected) is { } chosen)
        {
            var at = ToScreen(chosen.X, chosen.Y);
            Label(d, Selected switch { MapPlace p => p.Title, NightCircle n => NightText(n), var s => ((RunViewModel.Someone)s!).Name }, new Point(at.X, at.Y + 24));
        }
    }

    /// <summary>A ring around whom an order changes, and a white one around the chosen one.</summary>
    private void Mark(DrawingContext d, object what, Point at, double radius)
    {
        if (IsChanged(what)) d.DrawEllipse(null, Changed, at, radius, radius);
        if (IsSame(what, Selected)) d.DrawEllipse(null, Chosen, at, radius + 2.5, radius + 2.5);
    }

    private static void Arrow(DrawingContext d, Point at, double angle)
    {
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.BeginFigure(new Point(0, -11), true, true);
            g.PolyLineTo([new Point(7.5, 8), new Point(0, 4), new Point(-7.5, 8)], true, true);
        }

        d.PushTransform(new TranslateTransform(at.X, at.Y));
        d.PushTransform(new RotateTransform(angle * 180 / Math.PI));
        d.DrawGeometry(Me, Edge, shape);
        d.Pop();
        d.Pop();
    }

    private void Label(DrawingContext d, string text, Point at)
    {
        var t = Form(text, 12, Brushes.White, false);
        t.MaxTextWidth = 260;
        t.TextAlignment = TextAlignment.Center;
        var x = Math.Clamp(at.X, t.MaxTextWidth / 2 + 6, Math.Max(t.MaxTextWidth / 2 + 6, ActualWidth - t.MaxTextWidth / 2 - 6));
        var y = Math.Min(at.Y, ActualHeight - t.Height - 8);
        d.DrawRoundedRectangle(Plate, null, new Rect(x - t.Width / 2 - 7, y - 3, t.Width + 14, t.Height + 6), 3, 3);
        d.DrawText(t, new Point(x - t.MaxTextWidth / 2, y));
    }

    private void Text(DrawingContext d, string text, Point middle, double size, Brush brush, bool bold)
    {
        var t = Form(text, size, brush, bold);
        d.DrawText(t, new Point(middle.X - t.Width / 2, middle.Y - t.Height / 2));
    }

    private FormattedText Form(string text, double size, Brush brush, bool bold) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.SemiBold, FontStretches.Normal), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    #endregion
}
