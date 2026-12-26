using NightreignTool.Controls;

namespace NightreignTool.Views.Tabs;

public partial class AdvancedTab
{
    public AdvancedTab(Toolbox tool)
    {
        InitializeComponent();
        FunctionBox.Fill(this, tool.Catalog);
        DataContext = tool;
    }
}
