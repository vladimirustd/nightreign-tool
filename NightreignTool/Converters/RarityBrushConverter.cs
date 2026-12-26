using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace NightreignTool.Converters;

/// <summary>The game's rarity colours: grey, blue, purple, gold; red for what lies outside them.</summary>
public sealed class RarityBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        Application.Current.FindResource(value is int and >= 0 and <= 3 ? $"Rarity{value}Brush" : "BorderBrush")!;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
