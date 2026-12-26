using System;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using NightreignTool.ViewModels;

namespace NightreignTool.Views.Tabs;

public partial class ItemsTab
{
    private readonly ItemsViewModel _vm;

    public ItemsTab(ItemsViewModel vm)
    {
        _vm = vm;
        InitializeComponent();
        DataContext = vm;
        Loaded += (_, _) => { if (vm.Selected != null) List.ScrollIntoView(vm.Selected); };
        var look = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; // what lies in the slots, while somebody looks at it
        look.Tick += (_, _) => { if (HeldTab.IsSelected) vm.Held.Look(); };
        IsVisibleChanged += (_, _) =>
        {
            look.IsEnabled = IsVisible;
            if (IsVisible) vm.Held.Look();
        };
    }

    /// <summary>A double click on a line, or Enter on it, gives the item.</summary>
    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Lists.IsLine(e.OriginalSource, List)) _vm.GiveCommand.Execute(null);
    }

    private void OnRandom(object sender, System.Windows.RoutedEventArgs e) => _vm.GiveRandomLoadout();

    private void OnListKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        _vm.GiveCommand.Execute(null);
        e.Handled = true;
    }
}
