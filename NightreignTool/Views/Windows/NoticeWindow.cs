using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace NightreignTool.Views.Windows;

/// <summary>A line over the game that says what a hotkey did, and goes again.</summary>
public sealed class NoticeWindow : OverGameWindow
{
    private readonly TextBlock _text = new() { Foreground = Brushes.White, FontSize = 16, FontWeight = FontWeights.SemiBold };
    private readonly DispatcherTimer _gone = new() { Interval = TimeSpan.FromSeconds(1.6) };

    public NoticeWindow()
    {
        Content = new Border { Background = Utilities.Look.Ground(0.88), BorderBrush = (Brush)Application.Current.FindResource("AccentBrush"), BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(16, 9, 18, 10), Child = _text };
        _gone.Tick += (_, _) =>
        {
            _gone.Stop();
            Hide();
        };
    }

    public void Say(string text, Process? game)
    {
        _text.Text = text;
        Show();
        PlaceOver(game, 0.1);
        _gone.Stop();
        _gone.Start();
    }
}
