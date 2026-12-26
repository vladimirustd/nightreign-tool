using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;

namespace NightreignTool.Controls;

/// <summary>A number with two small arrow buttons. Typing counts on Enter or when the box is left; the mouse wheel and the arrow
/// keys step while it has the focus (Shift: ten steps).</summary>
[TemplatePart(Name = "PART_TextBox", Type = typeof(TextBox))]
[TemplatePart(Name = "PART_Up", Type = typeof(ButtonBase))]
[TemplatePart(Name = "PART_Down", Type = typeof(ButtonBase))]
public class NumberBox : Control
{
    static NumberBox() => DefaultStyleKeyProperty.OverrideMetadata(typeof(NumberBox), new FrameworkPropertyMetadata(typeof(NumberBox)));

    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double?), typeof(NumberBox),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((NumberBox)d).Show(), null, false,
            UpdateSourceTrigger.PropertyChanged));
    public static readonly DependencyProperty MinimumProperty = Register(nameof(Minimum), double.MinValue);
    public static readonly DependencyProperty MaximumProperty = Register(nameof(Maximum), double.MaxValue);
    public static readonly DependencyProperty IncrementProperty = Register(nameof(Increment), 1.0);
    public static readonly DependencyProperty FormatStringProperty = DependencyProperty.Register(nameof(FormatString), typeof(string), typeof(NumberBox), new PropertyMetadata("0", (d, _) => ((NumberBox)d).Show()));

    private static DependencyProperty Register(string name, double value) =>
        DependencyProperty.Register(name, typeof(double), typeof(NumberBox), new PropertyMetadata(value));

    public double? Value { get => (double?)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Minimum { get => (double)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public double Increment { get => (double)GetValue(IncrementProperty); set => SetValue(IncrementProperty, value); }
    public string FormatString { get => (string)GetValue(FormatStringProperty); set => SetValue(FormatStringProperty, value); }

    /// <summary>True from the first key until the number is taken; live values do not overwrite what is being typed.</summary>
    public bool IsEditing { get; private set; }
    /// <summary>The user set a number (typed, stepped or with the wheel); values that only arrive from the game do not count.</summary>
    public event Action<double>? Committed;

    private TextBox? _text;
    private bool _isShowing; // the text comes from the value, not from the keyboard

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _text = GetTemplateChild("PART_TextBox") as TextBox;
        if (_text != null)
        {
            _text.GotKeyboardFocus += (_, _) => _text.SelectAll();
            _text.TextChanged += (_, _) => { if (_text.IsKeyboardFocused && !_isShowing) IsEditing = true; };
            _text.LostKeyboardFocus += (_, _) => Take();
            _text.PreviewKeyDown += OnKey;
        }

        if (GetTemplateChild("PART_Up") is ButtonBase up) up.Click += (_, _) => StepBy(1);
        if (GetTemplateChild("PART_Down") is ButtonBase down) down.Click += (_, _) => StepBy(-1);
        Show();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                Take();
                _text!.SelectAll();
                e.Handled = true;
                break;
            case Key.Escape:
                IsEditing = false;
                Show();
                e.Handled = true;
                break;
            case Key.Up or Key.Down:
                Take();
                StepBy(e.Key == Key.Up ? 1 : -1);
                e.Handled = true;
                break;
        }
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        if (_text is not { IsKeyboardFocused: true }) return; // else the page scrolls
        Take();
        StepBy(Math.Sign(e.Delta));
        e.Handled = true;
    }

    private void StepBy(int steps)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) steps *= 10;
        Commit(Math.Round((Value ?? 0) + steps * Increment, 6));
    }

    private void Take()
    {
        if (_text == null || !IsEditing) return;
        IsEditing = false;
        if (double.TryParse(_text.Text.Replace(',', '.').Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) Commit(v);
        Show();
    }

    private void Commit(double value)
    {
        Value = Math.Clamp(value, Minimum, Maximum);
        Committed?.Invoke(Value ?? 0);
    }

    private void Show()
    {
        if (_text == null || IsEditing) return;
        var text = Value?.ToString(FormatString, CultureInfo.InvariantCulture) ?? "";
        if (_text.Text == text) return;
        _isShowing = true;
        _text.Text = text;
        _isShowing = false;
        if (_text.IsKeyboardFocused) _text.SelectAll(); // the first key still replaces the number
    }
}
