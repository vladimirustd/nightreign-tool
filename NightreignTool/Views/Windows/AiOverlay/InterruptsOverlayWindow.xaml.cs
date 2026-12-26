// 

using System;
using System.Windows;
using NightreignTool.ViewModels;

namespace NightreignTool.Views.Windows.AiOverlay;

public partial class InterruptsOverlayWindow : AiOverlayWindowBase
{
    protected override string SettingsPrefix => "AiOverlayInterrupts";
    
    public InterruptsOverlayWindow(AiWindowViewModel viewModel, Action onClosed = null)
        : base(onClosed)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
    
    private void CycleOpacity_Click(object sender, RoutedEventArgs e) => CycleOpacity();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}