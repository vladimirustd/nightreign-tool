// 

using System;
using System.Globalization;
using NightreignTool.Enums;
using NightreignTool.Models;
using NightreignTool.Core;

namespace NightreignTool.ViewModels;

public class FieldValueViewModel(ParamFieldDef definition, ParamEditorViewModel parent) : BaseViewModel
{
    #region Properties

    public string DisplayName => definition.DisplayName;
    public string Description => string.IsNullOrWhiteSpace(definition.Description) ? null : definition.Description;
    public string InternalName => definition.InternalName;
    public string DataType => definition.DataType;
    public double? Minimum => definition.Minimum;
    public double? Maximum => definition.Maximum;
    /// <summary>A flag, shown as a box to tick; several bits together are a number.</summary>
    public bool IsBitfield => definition.BitWidth == 1;
    public int Offset => definition.Offset;
    public string VanillaValueText => FormatValue(_vanillaValue);
    public bool IsModified => !Equals(_value, _vanillaValue);

    public string FullName
    {
        get
        {
            return parent.ParamFieldDisplayMode switch
            {
                ParamFieldDisplayMode.OffsetNameInternal => $"0x{Offset:X}  {definition.DisplayName} ({definition.InternalName})",
                ParamFieldDisplayMode.NameInternal => $"{definition.DisplayName} ({definition.InternalName})",
                ParamFieldDisplayMode.NameOnly => definition.DisplayName,
                ParamFieldDisplayMode.OffsetInternal => $"0x{Offset:X}  ({definition.InternalName})",
                _ => $"0x{Offset:X}  {definition.DisplayName} ({definition.InternalName})"
            };
        }
    }
    
    private object _value;

    public object Value
    {
        get => _value;
        set
        {
            if (Fit(value) is { } fit && !Equals(fit, _value) && parent.WriteFieldValue(definition, fit))
            {
                _value = fit;
                OnPropertyChanged(nameof(IsModified));
            }

            OnPropertyChanged(); // also when nothing was written: what is shown is what the game has
            OnPropertyChanged(nameof(ValueText));
        }
    }
    
    private object _vanillaValue;

    public object VanillaValue => _vanillaValue;

    /// <summary>The nearest value the field can hold, in the type it is read in; null: the field holds no number.</summary>
    private object Fit(object value)
    {
        if (value == null) return null;
        if (definition.BitWidth == 1) return Convert.ToBoolean(value, CultureInfo.InvariantCulture);
        (double least, double most) = definition.BitWidth is { } width ? (0, (1L << width) - 1) : definition.DataType switch
        {
            "f32" => (float.MinValue, float.MaxValue),
            "s32" => (int.MinValue, int.MaxValue),
            "u32" => (uint.MinValue, uint.MaxValue),
            "s16" => (short.MinValue, short.MaxValue),
            "u16" => (ushort.MinValue, ushort.MaxValue),
            "s8" => (sbyte.MinValue, sbyte.MaxValue),
            "u8" or "dummy8" => (byte.MinValue, byte.MaxValue),
            _ => (double.NaN, double.NaN)
        };
        var number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
        if (double.IsNaN(least) || double.IsNaN(number)) return null;
        least = Math.Max(least, definition.Minimum ?? least);
        most = Math.Max(least, Math.Min(most, definition.Maximum ?? most));
        number = Math.Clamp(number, least, most);
        if (definition.BitWidth != null) return (int)number;
        return definition.DataType switch
        {
            "f32" => (float)number,
            "s32" => (int)number,
            "u32" => (uint)number,
            "s16" => (short)number,
            "u16" => (ushort)number,
            "s8" => (sbyte)number,
            _ => (byte)number
        };
    }

    public string ValueText
    {
        get => FormatValue(_value);
        set
        {
            if (value == ValueText) return; // Enter in an untouched field
            if (ParseValue(value) is { } parsed) Value = parsed;
            else OnPropertyChanged(); // no number: the old one again
        }
    }

    /// <summary>All digits a decimal has: what is shown is what lies there.</summary>
    private static string FormatValue(object val) => Convert.ToString(val, CultureInfo.InvariantCulture) ?? "";

    /// <summary>A comma counts as a point; null: no number of this field's kind.</summary>
    private object ParseValue(string text)
    {
        text = (text ?? "").Trim().Replace(',', '.');
        if (definition.DataType == "f32" && definition.BitWidth == null)
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;
        return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var whole) ? whole : null;
    }
    
    #endregion
    
    #region Public Methods

    public void RefreshValue()
    {
        
        _value = parent.ReadFieldValue(definition);
        _vanillaValue = parent.ReadVanillaFieldValue(definition);
        
        OnPropertyChanged(nameof(Value));
        OnPropertyChanged(nameof(ValueText));
        OnPropertyChanged(nameof(VanillaValue));
        OnPropertyChanged(nameof(VanillaValueText));
        OnPropertyChanged(nameof(IsModified));
    }
    
    
    #endregion
}
