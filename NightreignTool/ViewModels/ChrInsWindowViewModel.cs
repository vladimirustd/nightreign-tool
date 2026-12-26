// 

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Windows.Data;
using NightreignTool.Core;
using NightreignTool.Enums;
using NightreignTool.GameData;
using NightreignTool.Interfaces;
using NightreignTool.Utilities;

namespace NightreignTool.ViewModels;

internal class ChrInsWindowViewModel : BaseViewModel
{
    private readonly IStateService _stateService;
    private readonly IGameTickService _gameTickService;
    private readonly IPlayerService _playerService;
    private readonly IChrInsService _chrInsService;
    private readonly IAiWindowService _aiWindowService;
    private readonly IMultiplayerGuardService _runGuard;

    private readonly Dictionary<int, string> _chrNames;
    private readonly Dictionary<uint, string> _npcParamNames;

    private readonly Dictionary<long, ChrInsEntry> _entriesByHandle = new();

    public static readonly int[] DummyChrIds = [100, 1000];

    public ChrInsWindowViewModel(IStateService stateService, IGameTickService gameTickService,
        IPlayerService playerService, IChrInsService chrInsService, IAiWindowService aiWindowService, IMultiplayerGuardService runGuard)
    {
        _runGuard = runGuard;
        _stateService = stateService;
        _gameTickService = gameTickService;
        _playerService = playerService;
        _chrInsService = chrInsService;
        _aiWindowService = aiWindowService;

        _chrNames = DataLoader.GetSimpleDict("ChrNames", int.Parse, s => s);
        foreach (var (model, name) in Pack.Current.Data.ModelNames) _chrNames[model] = name;
        _npcParamNames = Pack.Current.Data.EnemyNames.Where(n => n.Value != "").ToDictionary(n => (uint)n.Key, n => n.Value);

        _chrInsView = (ListCollectionView)CollectionViewSource.GetDefaultView(ChrInsEntries);
        _chrInsView.Filter = ChrInsFilter;
        ClearSelectionCommand = new DelegateCommand(ClearSelection);
        stateService.Subscribe(State.NotLoaded, _changed.Clear);
    }

    /// <summary>Takes the lead of an enemy that another player's game moves; else that game would take the change back.</summary>
    public Action<nint>? Lead { get; set; }

    // what is switched on for whom; also after the window is closed, until the map is left
    private readonly Dictionary<(long Handle, string What), nint> _changed = new();

    /// <summary>Whoever has something switched on here and is still there.</summary>
    public IReadOnlyCollection<nint> Changed
    {
        get
        {
            if (_changed.Count == 0) return [];
            var near = _chrInsService.GetNearbyChrInsEntries().Select(e => e.ChrIns).ToHashSet();
            return _changed.Where(c => near.Contains(c.Value) && _chrInsService.GetHandleByChrIns(c.Value) == c.Key.Handle).Select(c => c.Value).ToHashSet();
        }
    }

    #region Commands

    public DelegateCommand ClearSelectionCommand { get; }

    #endregion

    #region Properties

    private ObservableCollection<ChrInsEntry> _chrInsEntries = new();

    public ObservableCollection<ChrInsEntry> ChrInsEntries

    {
        get => _chrInsEntries;
        set => SetProperty(ref _chrInsEntries, value);
    }

    private ChrInsEntry _selectedChrInsEntry;

    public ChrInsEntry SelectedChrInsEntry
    {
        get => _selectedChrInsEntry;
        set
        {
            if (_selectedChrInsEntry == value) return;

            var previous = _selectedChrInsEntry;
            SetProperty(ref _selectedChrInsEntry, value);

            if (previous != null)
                _chrInsService.SetSelected(previous.ChrIns, false);

            if (value != null)
                _chrInsService.SetSelected(value.ChrIns, true);
        }
    }

    private readonly ListCollectionView _chrInsView;
    public ICollectionView ChrInsView => _chrInsView;

    private string _chrInsSearchText;

    public string ChrInsSearchText
    {
        get => _chrInsSearchText;
        set
        {
            if (SetProperty(ref _chrInsSearchText, value))
                _chrInsView.Refresh();
        }
    }

    #endregion

    #region Private Methods

    private void OnGameLoaded()
    {
        _gameTickService.Subscribe(ChrInsEntriesTick);
    }

    private void OnGameNotLoaded()
    {
        _gameTickService.Unsubscribe(ChrInsEntriesTick);
        _aiWindowService.CloseAllAiWindows();
        // the map is gone, and everybody with it: nothing is written to them any more
        foreach (var entry in _entriesByHandle.Values.ToList()) Drop(entry);
    }

    /// <summary>Off the list; who is not there any more is not told that he is not selected.</summary>
    private void Drop(ChrInsEntry entry)
    {
        _entriesByHandle.Remove(entry.Handle);
        if (_selectedChrInsEntry == entry)
        {
            _selectedChrInsEntry = null;
            OnPropertyChanged(nameof(SelectedChrInsEntry));
        }

        ChrInsEntries.Remove(entry);
    }

    private void ChrInsEntriesTick()
    {
        var playerIns = _playerService.GetPlayerIns();
        if (playerIns == 0) return;

        var entries = _chrInsService.GetNearbyChrInsEntries();
        var seenHandles = new HashSet<long>();

        var playerPosition = _chrInsService.GetLocalCoords(playerIns);


        foreach (var entry in entries)
        {
            long handle = _chrInsService.GetHandleByChrIns(entry.ChrIns);


            seenHandles.Add(handle);
            if (_entriesByHandle.TryGetValue(handle, out var existingEntry))
            {
                existingEntry.Move(entry.ChrIns);
                if (existingEntry.NpcThinkParamId == 0)
                    existingEntry.NpcThinkParamId = _chrInsService.GetNpcThinkParamId(entry.ChrIns);
                if (existingEntry.EntityId == 0)
                    existingEntry.EntityId = _chrInsService.GetEntityId(entry.ChrIns);

                if (existingEntry.IsExpanded)
                {


                    existingEntry.Distance = Vector3.Distance(
                        playerPosition,
                        _chrInsService.GetLocalCoords(existingEntry.ChrIns));

                    existingEntry.CurrentHp = _chrInsService.GetCurrentHp(existingEntry.ChrIns);
                    existingEntry.MaxHp = _chrInsService.GetMaxHp(existingEntry.ChrIns);
                }

                continue;
            }

            entry.ChrId = _chrInsService.GetChrId(entry.ChrIns);
            if (DummyChrIds.Contains(entry.ChrId)) continue;

            var instanceId = _chrInsService.GetChrInstanceId(entry.ChrIns);
            entry.InternalName = $@"c{entry.ChrId}_{instanceId}";
            entry.OnOptionChanged = HandleEntryOptionChanged;
            entry.OnCommandExecuted = HandleEntryCommand;
            entry.OnExpanded = HandleEntryExpanded;
            entry.NpcThinkParamId = _chrInsService.GetNpcThinkParamId(entry.ChrIns);
            entry.NpcParamId = _chrInsService.GetNpcParamId(entry.ChrIns);
            entry.Name = _npcParamNames.TryGetValue(entry.NpcParamId, out var npcName)
                ? npcName
                : _chrNames.TryGetValue(entry.ChrId, out var chrName)
                    ? chrName
                    : "Unknown";
            entry.EntityId = _chrInsService.GetEntityId(entry.ChrIns);
            entry.Handle = handle;
            entry.CurrentHp = _chrInsService.GetCurrentHp(entry.ChrIns);
            entry.MaxHp = _chrInsService.GetMaxHp(entry.ChrIns);

            _entriesByHandle[handle] = entry;
            ChrInsEntries.Add(entry);
        }


        var toRemove = _entriesByHandle.Keys.Where(h => !seenHandles.Contains(h)).ToList();
        foreach (var handle in toRemove)
        {
            Drop(_entriesByHandle[handle]);
        }
    }

    /// <summary>What changes an enemy itself, not only what is shown of it: the others in the run feel it too.</summary>
    private static readonly string[] Real = [nameof(ChrInsEntry.IsAiDisabled), nameof(ChrInsEntry.IsNoAttackEnabled), nameof(ChrInsEntry.IsNoMoveEnabled), nameof(ChrInsEntry.IsNoDamageEnabled)];

    /// <summary>Asks once per run when others are there, then takes the lead of the enemy.</summary>
    private bool MayChange(ChrInsEntry entry)
    {
        if (!_runGuard.TryToEnableCheats()) return false;
        Lead?.Invoke(entry.ChrIns);
        return true;
    }

    private bool HandleEntryOptionChanged(ChrInsEntry entry, string propertyName, bool value)
    {
        if (Real.Contains(propertyName))
        {
            if (!MayChange(entry)) return false;
            if (value) _changed[(entry.Handle, propertyName)] = entry.ChrIns;
            else _changed.Remove((entry.Handle, propertyName));
        }

        switch (propertyName)
        {
            case nameof(ChrInsEntry.IsAiDisabled):
                _chrInsService.ToggleTargetAi(entry.ChrIns, value);
                break;
            case nameof(ChrInsEntry.IsTargetViewEnabled):
                _chrInsService.ToggleTargetView(entry.ChrIns, value);
                break;
            case nameof(ChrInsEntry.IsNoAttackEnabled):
                _chrInsService.ToggleNoAttack(entry.ChrIns, value);
                break;
            case nameof(ChrInsEntry.IsNoMoveEnabled):
                _chrInsService.ToggleNoMove(entry.ChrIns, value);
                break;
            case nameof(ChrInsEntry.IsNoDamageEnabled):
                _chrInsService.ToggleNoDamage(entry.ChrIns, value);
                break;
            case nameof(ChrInsEntry.IsDrawCritEnabled):
                _chrInsService.SetDrawCritView(entry.ChrIns, value);
                break;
            case nameof(ChrInsEntry.IsDrawBackstabEnabled):
                _chrInsService.SetDrawBackstabView(entry.ChrIns, value);
                break;
        }

        return true;
    }

    private void HandleEntryCommand(ChrInsEntry entry, string commandName)
    {
        switch (commandName)
        {
            case nameof(ChrInsEntry.WarpCommand):
                var targetPosition = _chrInsService.GetChrInsMapCoords(entry.ChrIns);
                _playerService.MoveToPositionNearby(targetPosition);
                break;
            case nameof(ChrInsEntry.OpenAiWindowCommand):
                _aiWindowService.OpenAiWindow(entry);
                break;
            case nameof(ChrInsEntry.KillChrCommand):
                if (MayChange(entry)) _chrInsService.SetHp(entry.ChrIns, 0);
                break;
            case nameof(ChrInsEntry.SetHpCommand):
                HandleSetHp(entry);
                break;
        }
    }

    private void HandleEntryExpanded(ChrInsEntry entry) => entry.Read(e =>
    {
        e.IsAiDisabled = _chrInsService.IsAiDisabled(e.ChrIns);
        e.IsTargetViewEnabled = _chrInsService.IsTargetViewEnabled(e.ChrIns);
        e.IsNoAttackEnabled = _chrInsService.IsNoAttackEnabled(e.ChrIns);
        e.IsNoMoveEnabled = _chrInsService.IsNoMoveEnabled(e.ChrIns);
        e.IsNoDamageEnabled = _chrInsService.IsNoDamageEnabled(e.ChrIns);
        e.IsDrawCritEnabled = _chrInsService.IsDrawCritViewEnabled(e.ChrIns);
        e.IsDrawBackstabEnabled = _chrInsService.IsDrawBackstabViewEnabled(e.ChrIns);
    });

    private void HandleSetHp(ChrInsEntry entry)
    {
        var input = MsgBox.ShowInput(
            "Enter HP (number or percentage, e.g. 5000 or 50%)",
            "",
            "Set Hp");

        if (string.IsNullOrEmpty(input))
            return;
        input = input.Trim();

        int targetHp;

        if (input.EndsWith("%"))
        {
            if (double.TryParse(input.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var percent))
            {
                targetHp = (int)(percent / 100.0 * entry.MaxHp);
            }
            else
            {
                MsgBox.Show("Invalid percentage format", "Error");
                return;
            }
        }
        else if (int.TryParse(input, NumberStyles.Integer, CultureInfo.InvariantCulture, out var absolute))
        {
            targetHp = absolute;
        }
        else
        {
            MsgBox.Show("Enter a number or percentage (e.g., 5000 or 50%)", "Error");
            return;
        }

        if (!_entriesByHandle.ContainsKey(entry.Handle)) return; // gone while the question was open
        if (MayChange(entry)) _chrInsService.SetHp(entry.ChrIns, Math.Min(targetHp, entry.MaxHp));
    }


    private bool ChrInsFilter(object obj)
    {
        if (obj is not ChrInsEntry e) return false;
        if (string.IsNullOrWhiteSpace(ChrInsSearchText)) return true;

        var s = ChrInsSearchText.ToLowerInvariant();
        return (e.Name?.ToLowerInvariant().Contains(s) ?? false)
               || (e.InternalName?.ToLowerInvariant().Contains(s) ?? false)
               || e.ChrId.ToString().Contains(s);
    }

    private void ClearSelection()
    {
        SelectedChrInsEntry = null;
    }

    #endregion

    #region Public Methods

    public void NotifyWindowOpen()
    {
        _stateService.Subscribe(State.Loaded, OnGameLoaded);
        _stateService.Subscribe(State.NotLoaded, OnGameNotLoaded);
        _gameTickService.Subscribe(ChrInsEntriesTick);
    }

    public void NotifyWindowClosed()
    {
        _stateService.Unsubscribe(State.Loaded, OnGameLoaded);
        _stateService.Unsubscribe(State.NotLoaded, OnGameNotLoaded);
        _gameTickService.Unsubscribe(ChrInsEntriesTick);

        _aiWindowService.CloseAllAiWindows();

        SelectedChrInsEntry = null;
        _entriesByHandle.Clear();
        ChrInsEntries.Clear();
    }

    #endregion
}