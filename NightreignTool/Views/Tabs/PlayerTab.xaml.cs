using NightreignTool.Controls;

namespace NightreignTool.Views.Tabs;

public partial class PlayerTab
{
    public PlayerTab(Toolbox tool)
    {
        InitializeComponent();
        var vm = tool.Player;
        FunctionBox.Fill(this, tool.Catalog);
        DataContext = vm;
        HealthUpDown.Committed += v => vm.SetHp((int)v);
        FocusUpDown.Committed += v => vm.SetFp((int)v);
        foreach (var box in new[] { VigorUpDown, MindUpDown, EnduranceUpDown, StrengthUpDown, DexterityUpDown, IntelligenceUpDown, FaithUpDown, ArcaneUpDown })
            box.Committed += v => vm.SetStat((string)box.Tag, (int)v);
    }
}
