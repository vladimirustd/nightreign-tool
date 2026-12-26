using NightreignTool.Controls;

namespace NightreignTool.Views.Tabs;

public partial class UtilityTab
{
    public UtilityTab(Toolbox tool)
    {
        InitializeComponent();
        FunctionBox.Fill(this, tool.Catalog);
        DataContext = tool.Utility;
        WeatherLine.DataContext = tool.Event;
    }
}
