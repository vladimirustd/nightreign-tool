using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NightreignTool.ViewModels;

namespace NightreignTool.Views.Tabs;

public partial class CreaturesTab
{
    private readonly CreaturesViewModel _vm;

    public CreaturesTab(Toolbox tool)
    {
        _vm = tool.Creatures;
        InitializeComponent();
        DataContext = _vm;
        KeysButton.CommandParameter = tool.Catalog.ById["b.become"]; // on whose page they are
        // the big buttons are these functions already
        string[] shown = ["c.spawn", "c.target", "c.near", "c.clear"];
        foreach (var group in tool.Catalog.All.Where(f => f.Tab == "Creatures" && !shown.Contains(f.Id)).GroupBy(f => f.Group))
            Boxes.Children.Add(new Controls.FunctionBox { Title = group.Key, Lines = Features.Catalog.LinesOf(group).ToList(), Margin = new Thickness(0, 0, -8, 0) });
        Controls.FunctionBox.Fill(this, tool.Catalog);
        Loaded += (_, _) => { if (_vm.Selected != null) List.ScrollIntoView(_vm.Selected); };
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Lists.IsLine(e.OriginalSource, List)) _vm.SpawnCommand.Execute(null);
    }

    private void OnListKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        _vm.SpawnCommand.Execute(null);
        e.Handled = true;
    }
}
