using System.Windows.Controls;
using System.Windows.Input;
using NightreignTool.ViewModels;

namespace NightreignTool.Views.Tabs;

public partial class RelicsTab
{
    private readonly RelicsViewModel _vm;

    public RelicsTab(RelicsViewModel vm)
    {
        _vm = vm;
        InitializeComponent();
        DataContext = vm;
        PreviousPreset.Click += (_, _) => vm.Step(-1);
        NextPreset.Click += (_, _) => vm.Step(1);
        Loaded += (_, _) => vm.RefreshCommand.Execute(null); // the game's own menu may have changed something
    }

    private void OnPresetDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Lists.IsLine(e.OriginalSource, (ListBox)sender)) _vm.ApplyPresetCommand.Execute(null);
    }

    private void OnRelicDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Lists.IsLine(e.OriginalSource, (ListBox)sender)) _vm.UseCommand.Execute(null);
    }
}
