using System;
using System.Windows;
using System.Windows.Media;
using NightreignTool.ViewModels;

namespace NightreignTool;

/// <summary>A page of the window: its place in the side bar and how it is made.</summary>
/// <param name="Group">The heading it stands under.</param>
/// <param name="Below">What is on it, in a few words: under its name in the search and in the tip.</param>
/// <param name="Icon">A line drawing on 16 by 16.</param>
public sealed class PageEntry(string group, string name, string below, string icon, Func<FrameworkElement> make) : BaseViewModel
{
    private FrameworkElement? _made;

    public string Group => group;
    public string Name => name;
    public string Below => below;
    public Geometry Picture { get; } = Geometry.Parse(icon);
    public string Tip => Shortcut == "" ? below : $"{below} ({Shortcut})";
    public string Shortcut { get; init; } = "";

    /// <summary>The page itself, made when it is first opened.</summary>
    public FrameworkElement Page => _made ??= make();

    private int _countOn;
    /// <summary>How many of its functions are on.</summary>
    public int CountOn { get => _countOn; set { if (SetProperty(ref _countOn, value)) OnPropertyChanged(nameof(HasOn)); } }
    public bool HasOn => _countOn > 0;
}
