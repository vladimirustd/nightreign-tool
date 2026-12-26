using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using NightreignTool.Core;

namespace NightreignTool.Features;

/// <summary>Whom a function touches when other players are around.</summary>
public enum Reach
{
    /// <summary>Only the own character or the own screen.</summary>
    You,

    /// <summary>The run itself: enemies, the ring, the world. Other players see it, or it only works for the host.</summary>
    Run,

    /// <summary>Made for playing alone: with others it does nothing or drops the connection.</summary>
    Solo
}

/// <summary>What the other players see of a function, without having this tool.</summary>
public enum Shown
{
    /// <summary>Nobody has found out yet.</summary>
    NotKnown,

    /// <summary>The game itself tells the others: a creature's place, health, moves and side, effects, dropped items, what one wears.</summary>
    ToAll,

    /// <summary>They see a part of it.</summary>
    InPart,

    /// <summary>It changes only this game: sizes, tables, the ring's clock, the weather.</summary>
    OnlyHere
}

/// <summary>
/// One thing the tool can do. Every function is described once, here; the tabs, the search, the quick page, hotkeys, profiles
/// and "turn everything off" all work on this list.
/// </summary>
public abstract class Feature : INotifyPropertyChanged
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Hint { get; init; } = "";
    public Reach Reach { get; init; } = Reach.You;
    public string Tab { get; set; } = "";
    public string Group { get; set; } = "";
    public string Words { get; init; } = ""; // more words the search finds it by

    /// <summary>Functions that stand as small buttons on the line of this one: steps of a number, what goes with a switch.</summary>
    public IReadOnlyList<Feature> Chips { get; internal set; } = [];

    /// <summary>On whose line it stands: another function, or a <see cref="Bundle"/>; null: it has a line of its own.</summary>
    public object? Line { get; internal set; }

    /// <summary>Its few words on a small button.</summary>
    public string Short { get => _short ?? Name; internal set => _short = value; }
    private string? _short;

    public string Place => Tab == "" ? Group : $"{Tab} › {Group}";
    public string ReachText => Reach == Reach.Solo ? "For playing alone" : Shown switch
    {
        Shown.ToAll => "Your teammates see it too, without this tool",
        Shown.InPart => "Your teammates see a part of it",
        Shown.OnlyHere => "Only in your game: your teammates do not see it",
        _ => Reach == Reach.Run ? "Touches the run; what your teammates see of it is not known" : "Only you"
    } + (ShownNote == "" ? "" : $". {ShownNote}");

    /// <summary>What the others see; <see cref="ShownNote"/> says more where that is not enough.</summary>
    public Shown Shown { get; internal set; }
    public string ShownNote { get; internal set; } = "";

    /// <summary>The few words beside the name; "" for what is nobody else's business.</summary>
    public string Tag => Reach == Reach.Solo ? "solo" : Shown switch { Shown.ToAll => "whole run", Shown.InPart => "partly shared", Shown.OnlyHere => "your game only", _ => Reach == Reach.Run ? "whole run?" : "" };

    /// <summary>Asks first where a function reaches other players (functions of the base's view models ask on their own).</summary>
    public Func<Reach, string, bool>? Gate { get; init; }

    private bool _isFavorite;
    public bool IsFavorite { get => _isFavorite; set => Set(ref _isFavorite, value); }

    private string _hotkey = "";
    public string Hotkey { get => _hotkey; set { if (Set(ref _hotkey, value)) Raise(nameof(Tip)); } }

    public string Tip => string.Join("\n", new[] { Hint, Tag == "" ? "" : ReachText + ".", Hotkey == "" ? "" : $"Hotkey: {Hotkey}" }.Where(s => s != ""));

    /// <summary>What a hotkey or Enter in the search does.</summary>
    public abstract void Trigger();

    public abstract string StateText { get; }

    protected void Through(Action change)
    {
        if (Gate == null || Gate(Reach, Name)) change();
    }

    /// <summary>The user changes something here: how to put it back as it was.</summary>
    internal Action<Feature, Action>? Keeps { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected internal void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }
}

/// <summary>Several small buttons on one line that belong together, such as "save" and "restore" of a position.</summary>
public sealed record Bundle(string Name, IReadOnlyList<Feature> Chips, string Tip = "");

/// <summary>Something that is on or off.</summary>
public class Toggle : Feature
{
    private readonly Func<bool> _get;
    private readonly Action<bool> _set;

    /// <summary>Values that belong to this switch and stand beside it.</summary>
    public Number[] Values { get; init; } = [];

    /// <summary>It only says how other functions work and does nothing by itself: it is not "on now", and stays when everything goes off.</summary>
    public bool IsOption { get; init; }

    public Toggle(Func<bool> get, Action<bool> set)
    {
        _get = get;
        _set = set;
    }

    /// <summary>A switch that is a property of one of the view models.</summary>
    public static (Func<bool>, Action<bool>) Of(INotifyPropertyChanged owner, string property)
    {
        var p = owner.GetType().GetProperty(property) ?? throw new ArgumentException($"{owner.GetType().Name}.{property}");
        return (() => (bool)p.GetValue(owner)!, v => p.SetValue(owner, v));
    }

    public bool On
    {
        get => _get();
        set
        {
            if (value == _get()) return;
            if (value) Through(() => Apply(true));
            else Apply(false);
            Raise();
            if (_get() == value) Keeps?.Invoke(this, () => On = !value);
        }
    }

    private void Apply(bool on)
    {
        _set(on);
        Raise(nameof(On));
        Raise(nameof(StateText));
        Changed?.Invoke(this);
    }

    public event Action<Toggle>? Changed;
    internal void Refresh()
    {
        Raise(nameof(On));
        Raise(nameof(StateText));
    }

    public override void Trigger() => On = !On;
    public override string StateText => On ? "On" : "Off";
}

/// <summary>Something that happens once.</summary>
public class Act(Action run) : Feature
{
    private ICommand? _command;
    public ICommand Command => _command ??= new DelegateCommand(Trigger);

    public override void Trigger()
    {
        Through(() =>
        {
            run();
            Done?.Invoke(this);
        });
    }

    public event Action<Act>? Done;
    public override string StateText => "";
}

/// <summary>A number that takes effect as it is changed.</summary>
public class Number : Feature
{
    private readonly Func<double> _get;
    private readonly Action<double> _set;

    public double Min { get; init; }
    public double Max { get; init; } = double.MaxValue;
    public double Step { get; init; } = 1;
    public int Decimals { get; init; }
    public double Default { get; init; } = double.NaN;
    public string Unit { get; init; } = "";

    /// <summary>Room for its longest number.</summary>
    public double BoxWidth => Max < 1000 ? 52 : Max < 100_000 ? 60 : 96;

    public Number(Func<double> get, Action<double> set)
    {
        _get = get;
        _set = set;
    }

    public static (Func<double>, Action<double>) Of(INotifyPropertyChanged owner, string property)
    {
        var p = owner.GetType().GetProperty(property) ?? throw new ArgumentException($"{owner.GetType().Name}.{property}");
        return (() => Convert.ToDouble(p.GetValue(owner), CultureInfo.InvariantCulture),
            v => p.SetValue(owner, Convert.ChangeType(v, p.PropertyType, CultureInfo.InvariantCulture)));
    }

    public double Value
    {
        get => _get();
        set
        {
            value = Math.Round(Math.Clamp(value, Min, Max), 4);
            var before = _get();
            if (Math.Abs(value - before) < 1e-6) return;
            Through(() => _set(value));
            Refresh();
            if (Math.Abs(_get() - before) > 1e-6) Keeps?.Invoke(this, () => Value = before);
        }
    }

    internal void Refresh()
    {
        Raise(nameof(Value));
        Raise(nameof(StateText));
    }

    public override void Trigger()
    {
        if (!double.IsNaN(Default)) Value = Default;
    }

    public override string StateText => Value.ToString(Decimals == 0 ? "0" : "0." + new string('#', Decimals), CultureInfo.InvariantCulture) + Unit;
}

/// <summary>One of several.</summary>
public class Choice : Feature
{
    private readonly Func<int> _get;
    private readonly Action<int> _set;

    public IReadOnlyList<string> Options { get; init; } = [];

    /// <summary>The first option means that this function does nothing; with any other one it is on.</summary>
    public bool IsSwitch { get; init; }

    public Choice(Func<int> get, Action<int> set)
    {
        _get = get;
        _set = set;
    }

    public int Index
    {
        get => _get();
        set
        {
            var before = _get();
            if (value < 0 || value == before) return;
            Through(() => _set(value));
            Raise();
            Raise(nameof(StateText));
            if (_get() != before) Keeps?.Invoke(this, () => Index = before);
        }
    }

    internal void Refresh()
    {
        Raise(nameof(Index));
        Raise(nameof(StateText));
    }

    public override void Trigger() => Index = (Index + 1) % Math.Max(1, Options.Count);
    public override string StateText => Index >= 0 && Index < Options.Count ? Options[Index] : "";
}
