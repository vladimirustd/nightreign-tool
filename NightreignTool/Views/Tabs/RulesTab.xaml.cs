using NightreignTool.Controls;

namespace NightreignTool.Views.Tabs;

public partial class RulesTab
{
    public RulesTab(Toolbox tool)
    {
        InitializeComponent();
        foreach (var group in tool.Catalog.GroupsOf("Rules")) Boxes.Children.Add(new FunctionBox { Tab = "Rules", Group = group });
        FunctionBox.Fill(this, tool.Catalog);
        DataContext = tool.Rules;
    }
}
