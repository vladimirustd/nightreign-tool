using System;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace NightreignTool.Views.Windows;

/// <summary>A window that lies over the game and takes neither the focus nor clicks.</summary>
public abstract partial class OverGameWindow : Window
{
    protected OverGameWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        IsHitTestVisible = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        SourceInitialized += (_, _) =>
        {
            const int noTaskSwitch = 0x80, noFocus = 0x08000000;
            var handle = new WindowInteropHelper(this).Handle;
            SetWindowLongPtrW(handle, ExtendedStyle, GetWindowLongPtrW(handle, ExtendedStyle) | ThroughClicks | noTaskSwitch | noFocus);
        };
    }

    private const int ExtendedStyle = -20, ThroughClicks = 0x20;
    private bool _takesClicks;

    /// <summary>It can be taken with the mouse; else clicks go through it to the game.</summary>
    protected bool TakesClicks
    {
        get => _takesClicks;
        set
        {
            if (_takesClicks == value) return;
            _takesClicks = IsHitTestVisible = value;
            var handle = new WindowInteropHelper(this).Handle;
            var now = GetWindowLongPtrW(handle, ExtendedStyle);
            SetWindowLongPtrW(handle, ExtendedStyle, value ? now & ~ThroughClicks : now | ThroughClicks);
        }
    }

    /// <summary>The game's window in WPF's units; without a game the desktop.</summary>
    private Rect Area(Process? game)
    {
        var scale = VisualTreeHelper.GetDpi(this);
        return game is { HasExited: false } && GetWindowRect(game.MainWindowHandle, out var r) && r.Right > r.Left
            ? new Rect(r.Left / scale.DpiScaleX, r.Top / scale.DpiScaleY, (r.Right - r.Left) / scale.DpiScaleX, (r.Bottom - r.Top) / scale.DpiScaleY)
            : SystemParameters.WorkArea;
    }

    /// <summary>0, 0 is the upper left corner of the game's window, 1, 1 the lower right one; the whole window stays inside.</summary>
    protected void PlaceAt(Process? game, Vector2 share)
    {
        UpdateLayout();
        var area = Area(game);
        double left = area.Left + share.X * Math.Max(0, area.Width - ActualWidth), top = area.Top + share.Y * Math.Max(0, area.Height - ActualHeight);
        if (Math.Abs(Left - left) > 0.5 || double.IsNaN(Left)) Left = left;
        if (Math.Abs(Top - top) > 0.5 || double.IsNaN(Top)) Top = top;
    }

    /// <summary>Where it lies now, in the same measure.</summary>
    protected Vector2 ShareOf(Process? game)
    {
        var area = Area(game);
        return new Vector2((float)((Left - area.Left) / Math.Max(1, area.Width - ActualWidth)), (float)((Top - area.Top) / Math.Max(1, area.Height - ActualHeight)));
    }

    /// <summary>In the middle of the game's window, this share of its height below its top.</summary>
    protected void PlaceOver(Process? game, double share)
    {
        UpdateLayout();
        var scale = VisualTreeHelper.GetDpi(this);
        if (game is { HasExited: false } && GetWindowRect(game.MainWindowHandle, out var r) && r.Right > r.Left)
        {
            Left = (r.Left + (r.Right - r.Left) / 2.0) / scale.DpiScaleX - ActualWidth / 2;
            Top = (r.Top + (r.Bottom - r.Top) * share) / scale.DpiScaleY;
        }
        else
        {
            Left = SystemParameters.WorkArea.Left + (SystemParameters.WorkArea.Width - ActualWidth) / 2;
            Top = SystemParameters.WorkArea.Top + SystemParameters.WorkArea.Height * share;
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Edges { public int Left, Top, Right, Bottom; }

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetWindowRect(nint window, out Edges rect);
    [LibraryImport("user32.dll")] private static partial nint GetWindowLongPtrW(nint window, int index);
    [LibraryImport("user32.dll")] private static partial nint SetWindowLongPtrW(nint window, int index, nint value);
}
