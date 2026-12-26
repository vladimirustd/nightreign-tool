// 

using System;
using System.Windows;
using NightreignTool.ViewModels;

namespace NightreignTool.Views.Windows.AiOverlay;

public partial class LuaNumbersOverlayWindow : AiOverlayWindowBase
{
    protected override string SettingsPrefix => "AiOverlayLuaNumbers";

    public LuaNumbersOverlayWindow(AiWindowViewModel viewModel, Action onClosed = null)
        : base(onClosed)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
    
    private void CycleOpacity_Click(object sender, RoutedEventArgs e) => CycleOpacity();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}