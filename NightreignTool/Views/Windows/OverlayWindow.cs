using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using NightreignTool.Controls;
using NightreignTool.Utilities;
using NightreignTool.ViewModels;

namespace NightreignTool.Views.Windows;

/// <summary>Shows the panels that are on, each in a small window of its own: a large one over the whole game would cost far more.</summary>
public sealed class OverlayHost
{
    private readonly Toolbox _tool;
    private readonly Dictionary<Panel, OverlayWindow> _windows = [];

    public OverlayHost(Toolbox tool)
    {
        _tool = tool;
        tool.Overlay.Moved += Bring;
    }

    private void Bring()
    {
        var overlay = _tool.Overlay;
        var isSeen = !_tool.Help.HidesElsewhere || overlay.IsArranging || _tool.Help.IsGameInFront;
        foreach (var panel in Enum.GetValues<Panel>())
        {
            var window = _windows.GetValueOrDefault(panel);
            if (isSeen && overlay.IsWanted(panel)) (window ?? (_windows[panel] = new OverlayWindow(panel, overlay))).Bring(_tool.Memory.TargetProcess);
            else if (window is { IsVisible: true }) window.Hide();
        }
    }
}

/// <summary>One panel over the game.</summary>
public sealed class OverlayWindow : OverGameWindow
{
    private readonly Panel _panel;
    private readonly OverlayViewModel _overlay;
    private readonly PanelView _view;
    private Process? _game;
    private bool _isDragged;

    public OverlayWindow(Panel panel, OverlayViewModel overlay)
    {
        (_panel, _overlay) = (panel, overlay);
        Content = _view = new PanelView(panel);
        MouseLeftButtonDown += OnTaken;
        MouseWheel += (_, e) =>
        {
            if (_overlay.IsArranging) _overlay.SetSize(_panel, _overlay.SizeOf(_panel) + 0.1 * Math.Sign(e.Delta));
        };
    }

    public void Bring(Process? game)
    {
        if (_isDragged) return;
        _game = game;
        var isEmpty = _view.Update(_overlay);
        if (isEmpty)
        {
            if (IsVisible) Hide();
            return;
        }

        if (!IsVisible) Show();
        TakesClicks = _overlay.IsArranging;
        PlaceAt(game, _overlay.PlaceOf(_panel));
    }

    private void OnTaken(object sender, MouseButtonEventArgs e)
    {
        if (!_overlay.IsArranging) return;
        _isDragged = true;
        try
        {
            DragMove();
            _overlay.PutAt(_panel, ShareOf(_game));
        }
        finally
        {
            _isDragged = false;
        }
    }
}

/// <summary>Draws a panel by itself, only when something in it has changed. One ground, one edge, one way to draw a bar for all of them.</summary>
public sealed class PanelView(Panel panel) : FrameworkElement
{
    private const double Edge = 11, LineHeight = 18.5, TitleHeight = 23, BarHeight = 5, BarRoom = 9, IconSize = 17, RadarSize = 168, CrossSize = 9, Round = 6;
    private const double KeySize = 11, KeyHeight = 23, BossWide = 560, BossBar = 12, CompassWide = 520, CompassHigh = 44, CompassSpan = 95, MapSize = 210, MapReach = 210;

    private static readonly Typeface Face = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface Bold = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Dictionary<Tone, Brush> Colors = new()
    {
        [Tone.Plain] = Solid(0xE8, 0xEF, 0xFA), [Tone.Title] = Solid(0xFF, 0xFF, 0xFF), [Tone.Dim] = Solid(0xA9, 0xB9, 0xD6), [Tone.Good] = Solid(0x86, 0xD6, 0x9B), [Tone.Warn] = Solid(0xF2, 0xC5, 0x5C), [Tone.Bad] = Solid(0xF0, 0x7A, 0x6A),
        [Tone.Cool] = Solid(0x7F, 0xB4, 0xFF)
    };

    private static readonly Brush Track = Solid(0, 0, 0, 0x78), Dark = Solid(0, 0, 0, 0xB0), Shine = Solid(0xFF, 0xFF, 0xFF, 0x30);
    private static readonly Pen Ring = Frozen(new Pen(Solid(0xFF, 0xFF, 0xFF, 0x40), 1)), Taken = Frozen(new Pen(Solid(0x4C, 0xA0, 0xE8), 1.5)), Around = Frozen(new Pen(Dark, 1.5)), Rim = Frozen(new Pen(Solid(0x8A, 0xB8, 0xFF, 0x3C), 1)),
        BarRim = Frozen(new Pen(Solid(0xFF, 0xFF, 0xFF, 0x26), 1)), NextRing = Frozen(new Pen(Colors[Tone.Warn], 1.6) { DashStyle = Frozen(new DashStyle([4, 3], 0)) });

    private PanelContent _content = new([]);
    private (double Scale, double Strength, bool IsArranging) _look = (1, 0.75, false);

    private static Brush Solid(byte r, byte g, byte b, byte a = 0xFF) => Frozen(new SolidColorBrush(Color.FromArgb(a, r, g, b)));
    private static T Frozen<T>(T it) where T : Freezable
    {
        it.Freeze();
        return it;
    }

    private double Wide => panel switch { Panel.Target => 320, Panel.Guide => 280, Panel.Effects or Panel.Bosses or Panel.You => 240, Panel.Health => 200, Panel.Moves => 370, Panel.Clock => 350, Panel.Boss => BossWide, _ => 215 };
    private static double HeightOf(PanelLine line) => (line.Tone == Tone.Title ? TitleHeight : line.Keys != "" ? KeyHeight : LineHeight) + (line.Share == null ? 0 : BarRoom);

    /// <summary>Takes what is to be shown now; true: there is nothing.</summary>
    public bool Update(OverlayViewModel overlay)
    {
        if (overlay.ContentOf(panel) is not { } content) return true;
        var look = (overlay.Scale * overlay.SizeOf(panel), overlay.Strength, overlay.IsArranging);
        if (look != _look || !content.Equals(_content)) Take(content, look);
        return false;
    }

    public void Take(PanelContent content, (double Scale, double Strength, bool IsArranging) look)
    {
        (_look, _content) = (look, content);
        LayoutTransform = Math.Abs(look.Scale - 1) < 0.01 ? Transform.Identity : new ScaleTransform(look.Scale, look.Scale);
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size room) => panel switch
    {
        Panel.Radar => new Size(RadarSize, RadarSize),
        Panel.Cross => new Size(CrossSize, CrossSize),
        Panel.Compass => new Size(CompassWide, CompassHigh),
        Panel.Map => new Size(MapSize, MapSize),
        Panel.Boss => new Size(BossWide, _content.Lines.Count > 1 ? 58 : 48),
        _ => new Size(Wide, _content.Lines.Sum(HeightOf) + 2 * Edge - 6)
    };

    protected override void OnRender(DrawingContext d)
    {
        switch (panel)
        {
            case Panel.Radar:
                DrawRadar(d);
                break;
            case Panel.Cross:
                d.DrawEllipse(Colors[Tone.Title], Around, new Point(CrossSize / 2, CrossSize / 2), 2.2, 2.2);
                break;
            case Panel.Compass:
                DrawCompass(d);
                break;
            case Panel.Map:
                DrawMap(d);
                break;
            case Panel.Boss:
                DrawBoss(d);
                break;
            default:
                DrawLines(d);
                break;
        }
    }

    private Brush Ground => Utilities.Look.Ground(_look.Strength);
    private Pen? Border => _look.IsArranging ? Taken : _look.Strength > 0.05 ? Rim : null;

    private void DrawGround(DrawingContext d) => d.DrawRoundedRectangle(Ground, Border, new Rect(0.5, 0.5, RenderSize.Width - 1, RenderSize.Height - 1), Round, Round);

    /// <summary>A bar with a dark bed and a light upper edge: it can be read on snow and at night.</summary>
    private static void DrawBar(DrawingContext d, Rect bar, double share, Brush brush)
    {
        var round = bar.Height / 2;
        d.DrawRoundedRectangle(Track, BarRim, bar, round, round);
        if (share <= 0) return;
        var full = bar with { Width = Math.Max(bar.Height, bar.Width * Math.Min(1, share)) };
        d.DrawRoundedRectangle(brush, null, full, round, round);
        if (bar.Height > 6) d.DrawRoundedRectangle(Shine, null, new Rect(full.X + 2, full.Y + 1.5, Math.Max(1, full.Width - 4), full.Height / 3), round / 2, round / 2);
    }

    private void DrawLines(DrawingContext d)
    {
        DrawGround(d);
        var y = Edge - 3;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var forKeys = _content.Lines.Where(l => l.Keys != "").Select(l => KeyCaps.WidthOf(l.Keys, KeySize, dpi)).DefaultIfEmpty(0).Max();
        foreach (var line in _content.Lines)
        {
            double left = Edge, right = Wide - Edge;
            var isTitle = line.Tone == Tone.Title;
            if (line.Keys != "")
            {
                KeyCaps.Draw(d, line.Keys, new Point(left, y + (KeyHeight - KeyCaps.HeightOf(KeySize)) / 2 - 1), KeySize, dpi, false, line.IsPad);
                left += forKeys + 9;
                d.DrawText(Text(line.Text, 12.5, line.Tone, false, right - left), new Point(left, y + 2));
                y += KeyHeight;
                continue;
            }

            if (line.Turn is { } turn)
            {
                DrawArrow(d, new Point(left + 6, y + LineHeight / 2), turn, Colors[line.Tone]);
                left += 18;
            }

            if (line.Icon != null)
            {
                d.DrawImage(line.Icon, new Rect(left, y + (LineHeight - IconSize) / 2, IconSize, IconSize));
                left += IconSize + 5;
            }

            if (line.Side != "")
            {
                var side = Text(line.Side, isTitle ? 13 : 12.5, isTitle ? Tone.Dim : line.Tone, false, right - left);
                d.DrawText(side, new Point(right - side.Width, y + 1));
                right -= side.Width + 8;
            }

            if (right > left) d.DrawText(Text(line.Text, isTitle ? 14.5 : 12.5, line.Share != null && line.Tone is Tone.Bad or Tone.Good or Tone.Cool ? Tone.Plain : line.Tone, isTitle, right - left), new Point(left, y));
            if (line.Share is { } share) DrawBar(d, new Rect(Edge, y + (isTitle ? TitleHeight - 2 : LineHeight) + 0.5, Wide - 2 * Edge, BarHeight), share, Colors[isTitle ? Tone.Cool : line.Tone]);
            y += HeightOf(line);
        }
    }

    /// <summary>As the game shows a boss at the bottom of the screen, with the numbers it does not show.</summary>
    private void DrawBoss(DrawingContext d)
    {
        if (_content.Lines.Count == 0) return;
        DrawGround(d);
        var boss = _content.Lines[0];
        var side = Text(boss.Side, 12.5, Tone.Dim, false, BossWide / 2);
        d.DrawText(side, new Point(BossWide - Edge - side.Width, 8.5));
        d.DrawText(Text(boss.Text, 15.5, Tone.Title, true, BossWide - 3 * Edge - side.Width), new Point(Edge, 5));
        DrawBar(d, new Rect(Edge, 28.5, BossWide - 2 * Edge, BossBar), boss.Share ?? 0, Colors[Tone.Bad]);
        if (_content.Lines.Count > 1) DrawBar(d, new Rect(Edge, 45.5, BossWide - 2 * Edge, BarHeight), _content.Lines[1].Share ?? 0, Colors[Tone.Warn]);
    }

    private void DrawCompass(DrawingContext d)
    {
        DrawGround(d);
        const double middle = CompassWide / 2, perDegree = (CompassWide / 2 - 14) / CompassSpan;
        for (var tick = 0; tick < 360; tick += 15)
            if (_content.Marks.FirstOrDefault(m => m.Name == "N") is { } north && Math.IEEERemainder(north.Turn + tick, 360) is var at && Math.Abs(at) < CompassSpan && tick % 45 != 0)
                d.DrawLine(Ring, new Point(middle + at * perDegree, 10), new Point(middle + at * perDegree, 15));
        foreach (var mark in _content.Marks.Where(m => Math.Abs(m.Turn) < CompassSpan))
        {
            var x = middle + mark.Turn * perDegree;
            var isDirection = mark.Tone is Tone.Title or Tone.Dim;
            if (isDirection)
            {
                var name = Text(mark.Name, mark.Tone == Tone.Title ? 14 : 11, mark.Tone, mark.Tone == Tone.Title, 40);
                d.DrawText(name, new Point(x - name.Width / 2, mark.Tone == Tone.Title ? 3 : 6));
                continue;
            }

            if (mark.Icon != null) d.DrawImage(mark.Icon, new Rect(x - 8, 19, 16, 16));
            else d.DrawGeometry(Colors[mark.Tone], Around, Shape(new Point(x, 25), (0, -5), (5, 0), (0, 5), (-5, 0)));
            if (mark.Name == "") continue;
            var far = Text(mark.Name, 10, mark.Tone == Tone.Plain ? Tone.Dim : mark.Tone, false, 60);
            d.DrawText(far, new Point(x - far.Width / 2, 30.5));
        }

        d.DrawGeometry(Colors[Tone.Title], null, Shape(new Point(middle, 2), (-5, -1), (5, -1), (0, 5)));
    }

    private void DrawMap(DrawingContext d)
    {
        if (_content.Map is not { } spot) return;
        const double half = MapSize / 2, scale = half / MapReach;
        var frame = new Rect(1, 1, MapSize - 2, MapSize - 2);
        d.DrawRoundedRectangle(Ground, null, frame, Round, Round);
        d.PushClip(Frozen(new RectangleGeometry(frame, Round, Round)));
        Point On(System.Numerics.Vector2 at) => new(half + (at.X - spot.Me.X) * scale, half + (at.Y - spot.Me.Y) * scale);
        if (spot.Picture != null)
        {
            const double all = 1536; // units of the whole map
            var corner = On(default);
            d.PushOpacity(Math.Clamp(0.35 + _look.Strength * 0.65, 0, 1));
            d.DrawImage(spot.Picture, new Rect(corner.X, corner.Y, all * scale, all * scale));
            d.Pop();
        }

        if (spot.Ring is var (center, radius)) d.DrawEllipse(null, NextRing, On(center), radius * scale, radius * scale);
        foreach (var (at, icon) in spot.Places)
            if (icon != null) d.DrawImage(icon, new Rect(On(at).X - 9, On(at).Y - 9, 18, 18));
        foreach (var (at, tone) in spot.Others) d.DrawEllipse(Colors[tone], Around, On(at), 4.2, 4.2);
        d.PushTransform(new ScaleTransform(1.35, 1.35, half, half));
        DrawArrow(d, new Point(half, half), spot.Angle * 180 / Math.PI, Colors[Tone.Title], Around);
        d.Pop();
        d.Pop();
        d.DrawRoundedRectangle(null, _look.IsArranging ? Taken : Rim, frame, Round, Round);
    }

    private FormattedText Text(string text, double size, Tone tone, bool isBold, double room) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, isBold ? Bold : Face, size, Colors[tone], VisualTreeHelper.GetDpi(this).PixelsPerDip) { MaxTextWidth = Math.Max(1, room), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };

    /// <summary>A narrow arrow head that points up when it is not turned.</summary>
    private static void DrawArrow(DrawingContext d, Point middle, double turn, Brush brush, Pen? edge = null)
    {
        d.PushTransform(new RotateTransform(turn, middle.X, middle.Y));
        d.DrawGeometry(brush, edge, Shape(middle, (0, -6), (4.5, 5), (0, 2.5), (-4.5, 5)));
        d.Pop();
    }

    private static Geometry Shape(Point middle, params (double X, double Y)[] corners)
    {
        var points = corners.Select(c => new Point(middle.X + c.X, middle.Y + c.Y)).ToList();
        return Frozen(new PathGeometry([new PathFigure(points[0], [new PolyLineSegment(points.Skip(1), true)], true)]));
    }

    private void DrawRadar(DrawingContext d)
    {
        const double half = RadarSize / 2, reach = half - 7;
        var middle = new Point(half, half);
        d.DrawEllipse(Ground, _look.IsArranging ? Taken : Rim, middle, half - 1, half - 1);
        d.DrawEllipse(null, Ring, middle, reach / 2, reach / 2);
        d.DrawLine(Ring, new Point(half, 8), new Point(half, half - 10));
        foreach (var blip in _content.Blips)
        {
            var at = new Point(half + blip.Right / OverlayViewModel.RadarReach * reach, half - blip.Ahead / OverlayViewModel.RadarReach * reach);
            var size = blip.IsBig ? 4.5 : 2.6;
            d.DrawEllipse(Colors[blip.Tone], Around, at, size, size);
        }

        DrawArrow(d, middle, 0, Colors[Tone.Title]);
    }
}
