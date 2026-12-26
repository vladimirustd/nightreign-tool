using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using NightreignTool.Controls;
using NightreignTool.GameData;
using NightreignTool.ViewModels;

namespace NightreignTool.Views.Tabs;

/// <summary>The player as a creature: which one, for whom it fights, and which key makes which of its moves.</summary>
public partial class BodyTab
{
    private readonly CreaturesViewModel _vm;

    public BodyTab(Toolbox tool)
    {
        _vm = tool.Creatures;
        InitializeComponent();
        Who.Lines = Everybody.Value;
        DataContext = _vm;
        Controls.FunctionBox.Fill(this, tool.Catalog);
        BecomeButton.Click += (_, _) => tool.Catalog.ById["b.become"].Trigger();
        BackButton.Click += (_, _) => tool.Catalog.ById["b.back"].Trigger();
        PageBefore.Click += (_, _) => _vm.ShowPage(-1);
        PageNext.Click += (_, _) => _vm.ShowPage(1);
        KeepButton.Click += (_, _) => _vm.KeepPage();
        ForgetButton.Click += (_, _) => _vm.ForgetKeys();
        _vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(_vm.Listed)) Count(); };
        Count();
    }

    /// <summary>What the page is called in the window and in the catalog.</summary>
    public const string Name_ = "Be a creature";

    private static readonly OfPack<IReadOnlyList<PickLine>> Everybody = new(d => d.Lines.All.Where(CreaturesViewModel.CanBe).OrderBy(c => c.Group == PackBuilder.Bosses ? 0 : 1).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
        .Select(CreaturesViewModel.PickLineOf).ToList());

    private void Count()
    {
        MoveCount.Text = _vm.MoveCounts.Own == 0 ? "" : $"{_vm.MoveCounts.Own}";
        if (MoveList.SelectedItem == null && _vm.Listed.Count > 0) MoveList.SelectedIndex = 0;
    }

    /// <summary>Enter takes what was typed.</summary>
    private void OnTyped(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        BindingOperations.GetBindingExpression((TextBox)sender, TextBox.TextProperty)?.UpdateSource();
        e.Handled = true;
    }

    private void OnSwap(object sender, SelectionChangedEventArgs e)
    {
        if (SwapWith.SelectedItem is not CreaturesViewModel.KeyLine other) return;
        SwapWith.SelectedItem = null;
        if (_vm.ChosenKey is { } key) _vm.SwapKeys(key.Button, other.Button);
    }

    private void OnMoveTwice(object sender, MouseButtonEventArgs e)
    {
        if (Lists.IsLine(e.OriginalSource, MoveList) && Above<Button>(e.OriginalSource) == null) Take();
    }

    /// <summary>The chosen line goes on the chosen key; the one that folds opens or closes.</summary>
    private void Take()
    {
        if (MoveList.SelectedItem is not CreaturesViewModel.MoveLine line) return;
        if (line.IsFold) line.IsOpen ^= true;
        else line.Add.Execute(null);
    }

    private void OnMoveKey(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right && MoveList.SelectedItem is CreaturesViewModel.MoveLine { CanOpen: true } line) line.IsOpen = e.Key == Key.Right;
        else if (e.Key == Key.Enter) Take();
        else return;
        e.Handled = true;
    }

    #region Moves by the mouse

    /// <summary>What the mouse carries: a move or a combo, and the key it comes from; -1: from the list.</summary>
    private sealed record Load(IReadOnlyList<int> Moves, int Button, int Place);

    private Load? _load;
    private Point _from;

    private static T? Above<T>(object from) where T : class
    {
        for (var at = from as DependencyObject; at != null; at = at is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
            if (at is T it) return it;
        return null;
    }

    private static (CreaturesViewModel.KeyLine? Key, CreaturesViewModel.Chip? Chip) At(object source)
    {
        CreaturesViewModel.Chip? chip = null;
        for (var at = source as DependencyObject; at != null; at = at is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
        {
            if (at is Border { Tag: "Chip", DataContext: CreaturesViewModel.Chip c }) chip = c;
            if (at is ListBoxItem { DataContext: CreaturesViewModel.KeyLine key }) return (key, chip);
        }

        return (null, chip);
    }

    private void OnChipTaken(object sender, MouseButtonEventArgs e)
    {
        _load = Above<Button>(e.OriginalSource) == null && At(e.OriginalSource) is ({ } key, { } chip) ? new Load([chip.Move], key.Button, chip.Place) : null;
        _from = e.GetPosition(this);
    }

    private void OnMoveTaken(object sender, MouseButtonEventArgs e)
    {
        _load = Above<Button>(e.OriginalSource) == null && Above<ListBoxItem>(e.OriginalSource) is { DataContext: CreaturesViewModel.MoveLine { IsFold: false } line } ? new Load(line.Moves, -1, 0) : null;
        _from = e.GetPosition(this);
    }

    private void OnChipCarried(object sender, MouseEventArgs e) => Carry(KeyList, e);
    private void OnMoveCarried(object sender, MouseEventArgs e) => Carry(MoveList, e);

    private void Carry(ListBox from, MouseEventArgs e)
    {
        if (_load is not { } load || e.LeftButton != MouseButtonState.Pressed) return;
        var way = e.GetPosition(this) - _from;
        if (Math.Abs(way.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(way.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _load = null;
        DragDrop.DoDragDrop(from, new DataObject(typeof(Load), load), DragDropEffects.Move);
        Mark(null);
    }

    private ListBoxItem? _marked;

    /// <summary>The key under the mouse gets a lighter ground, so that one sees where the move will lie.</summary>
    private void Mark(CreaturesViewModel.KeyLine? key)
    {
        var item = key == null ? null : KeyList.ItemContainerGenerator.ContainerFromItem(key) as ListBoxItem;
        if (item == _marked) return;
        _marked?.ClearValue(BackgroundProperty);
        _marked = item;
        if (item != null) item.Background = (System.Windows.Media.Brush)FindResource("RaisedHoverBrush");
    }

    private void OnOverKey(object sender, DragEventArgs e)
    {
        var (key, _) = At(e.OriginalSource);
        e.Effects = key != null && e.Data.GetDataPresent(typeof(Load)) ? DragDropEffects.Move : DragDropEffects.None;
        Mark(e.Effects == DragDropEffects.None ? null : key);
        e.Handled = true;
    }

    private void OnLeftKey(object sender, DragEventArgs e) => Mark(null);

    private void OnDropped(object sender, DragEventArgs e)
    {
        Mark(null);
        if (e.Data.GetData(typeof(Load)) is not Load load || At(e.OriginalSource) is not ({ } key, var chip)) return;
        var place = chip?.Place ?? int.MaxValue;
        if (load.Button < 0) _vm.PutMoves(key.Button, load.Moves, place);
        else _vm.CarryMove(load.Button, load.Place, key.Button, place);
        _vm.ChosenKey = key;
        e.Handled = true;
    }

    #endregion
}
