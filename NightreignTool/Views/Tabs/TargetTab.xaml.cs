using NightreignTool.Controls;

namespace NightreignTool.Views.Tabs;

public partial class TargetTab
{
    public TargetTab(Toolbox tool)
    {
        InitializeComponent();
        FunctionBox.Fill(this, tool.Catalog);
        DataContext = tool.Target;
    }
}
