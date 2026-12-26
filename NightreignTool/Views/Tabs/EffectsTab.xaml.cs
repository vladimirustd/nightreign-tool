using System.Windows.Input;
using NightreignTool.ViewModels;

namespace NightreignTool.Views.Tabs;

public partial class EffectsTab
{
    private readonly EffectsViewModel _vm;

    public EffectsTab(Toolbox tool)
    {
        var vm = _vm = tool.Effects;
        InitializeComponent();
        DataContext = vm;
        TeamButton.Click += (_, _) => tool.Catalog.ById["f.team"].Trigger();
        IsVisibleChanged += (_, _) => vm.IsShown = IsVisible;
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is System.Windows.FrameworkElement { DataContext: EffectLine }) _vm.ApplyCommand.Execute(null);
    }
}
