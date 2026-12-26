using System.Windows.Input;

namespace NightreignTool.Core;

/// <summary>Commands that any part of the window can send; the main window answers them. The parameter is the function meant.</summary>
public static class AppCommands
{
    public static readonly RoutedUICommand ToggleFavorite = new("Keep on the Quick page", nameof(ToggleFavorite), typeof(AppCommands));
    public static readonly RoutedUICommand RunFeature = new("Run", nameof(RunFeature), typeof(AppCommands));
    public static readonly RoutedUICommand ShowTab = new("Go to its tab", nameof(ShowTab), typeof(AppCommands));
}
