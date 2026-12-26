// 

using System;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using NightreignTool.Core;

namespace NightreignTool.ViewModels;

public class ChrInsEntry(nint chrIns) : BaseViewModel
{
    public nint ChrIns { get; set; } = chrIns;
    public int ChrId { get; set; }
    public uint NpcParamId { get; set; }
    public int NpcThinkParamId { get; set; }
    public long Handle { get; set; }
    public uint EntityId { get; set; }
    public string Name { get; set; }
    public string InternalName { get; set; }
    /// <summary>A switch is about to change; false: it may not, and stays.</summary>
    public Func<ChrInsEntry, string, bool, bool> OnOptionChanged { get; set; }
    public Action<ChrInsEntry, string> OnCommandExecuted { get; set; }
    public Action<ChrInsEntry> OnExpanded { get; set; }

    public string ChrInsHeader =>
        $@"{Name}    {InternalName}";

    public string ChrInsIds =>
        $"ChrId: {ChrId}\nNpcParamId: {NpcParamId}\nNpcThinkParamId: {NpcThinkParamId}\nEntityId: {EntityId}\nChrIns: {(long)ChrIns:X}";


    public string AiWindowDisplay =>
        $@"{Name}   ChrId: {ChrId} NpcParamId: {NpcParamId} NpcThinkParamId: {NpcThinkParamId}";

    /// <summary>The game has it at another place now.</summary>
    public void Move(nint to)
    {
        if (ChrIns == to) return;
        ChrIns = to;
        OnPropertyChanged(nameof(ChrInsIds));
    }

    private bool _isReading;

    /// <summary>Shows what the enemy is like; nothing is written into the game.</summary>
    public void Read(Action<ChrInsEntry> read)
    {
        _isReading = true;
        read(this);
        _isReading = false;
    }

    private void Switch(ref bool field, bool value, [CallerMemberName] string name = null)
    {
        if (field == value) return;
        if (_isReading || OnOptionChanged == null || OnOptionChanged(this, name, value)) SetProperty(ref field, value, name);
        else System.Windows.Application.Current.Dispatcher.BeginInvoke(() => OnPropertyChanged(name)); // the box shows the old state again
    }

    private bool _isExpanded;

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (SetProperty(ref _isExpanded, value) && value)
            {
                OnExpanded?.Invoke(this);
            }
        }
    }


    private bool _isAiDisabled;

    public bool IsAiDisabled
    {
        get => _isAiDisabled;
        set => Switch(ref _isAiDisabled, value);
    }

    private bool _isTargetViewEnabled;

    public bool IsTargetViewEnabled
    {
        get => _isTargetViewEnabled;
        set => Switch(ref _isTargetViewEnabled, value);
    }

    private bool _isNoAttackEnabled;

    public bool IsNoAttackEnabled
    {
        get => _isNoAttackEnabled;
        set => Switch(ref _isNoAttackEnabled, value);
    }

    private bool _isNoMoveEnabled;

    public bool IsNoMoveEnabled
    {
        get => _isNoMoveEnabled;
        set => Switch(ref _isNoMoveEnabled, value);
    }

    private bool _isNoDamageEnabled;

    public bool IsNoDamageEnabled
    {
        get => _isNoDamageEnabled;
        set => Switch(ref _isNoDamageEnabled, value);
    }

    private bool _isDrawCritEnabled;

    public bool IsDrawCritEnabled
    {
        get => _isDrawCritEnabled;
        set => Switch(ref _isDrawCritEnabled, value);
    }

    private bool _isDrawBackstabEnabled;

    public bool IsDrawBackstabEnabled
    {
        get => _isDrawBackstabEnabled;
        set => Switch(ref _isDrawBackstabEnabled, value);
    }

    private float _distance;

    public float Distance
    {
        get => _distance;
        set => SetProperty(ref _distance, value);
    }

    private int _currentHp;

    public int CurrentHp
    {
        get => _currentHp;
        set => SetProperty(ref _currentHp, value);
    }

    private int _maxHp;

    public int MaxHp
    {
        get => _maxHp;
        set => SetProperty(ref _maxHp, value);
    }

    private ICommand _warpCommand;

    public ICommand WarpCommand => _warpCommand ??= new DelegateCommand(() =>
    {
        OnCommandExecuted?.Invoke(this, nameof(WarpCommand));
    });

    private ICommand _openGoalWindowCommand;

    public ICommand OpenAiWindowCommand => _openGoalWindowCommand ??= new DelegateCommand(() =>
    {
        OnCommandExecuted?.Invoke(this, nameof(OpenAiWindowCommand));
    });

    private ICommand _killChrCommand;

    public ICommand KillChrCommand => _killChrCommand ??= new DelegateCommand(() =>
    {
        OnCommandExecuted?.Invoke(this, nameof(KillChrCommand));
    });

    private ICommand _setHpCommand;

    public ICommand SetHpCommand => _setHpCommand ??= new DelegateCommand(() =>
    {
        OnCommandExecuted?.Invoke(this, nameof(SetHpCommand));
    });
}