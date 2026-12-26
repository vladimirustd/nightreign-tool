using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NightreignTool.Features;
using NightreignTool.Utilities;

namespace NightreignTool.Views.Tabs;

public partial class SettingsTab
{
    private readonly Toolbox _tool;
    private readonly string _help;

    public SettingsTab(Toolbox tool)
    {
        _tool = tool;
        InitializeComponent();
        DataContext = tool.Settings;
        _help = KeyNote.Text;
    }

    private void OnKeyFocus(object sender, KeyboardFocusChangedEventArgs e) => KeyNote.Text = $"Press the keys for “{((Feature)((TextBox)sender).Tag).Name}”.";
    private void OnKeyLeave(object sender, KeyboardFocusChangedEventArgs e) => KeyNote.Text = _help;

    private void OnKey(object sender, KeyEventArgs e)
    {
        var box = (TextBox)sender;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.ImeProcessed) return;
        e.Handled = true;
        if (key == Key.Escape)
        {
            Keyboard.ClearFocus();
            return;
        }

        var feature = (Feature)box.Tag;
        var combo = key is Key.Delete or Key.Back && Keyboard.Modifiers == ModifierKeys.None ? default : new KeyCombo(key, Keyboard.Modifiers);
        var note = _tool.Settings.SetHotkey(feature, combo);
        box.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
        Keyboard.ClearFocus();
        if (note != "") KeyNote.Text = note;
    }
}
