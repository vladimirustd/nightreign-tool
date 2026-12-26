using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using NightreignTool.Enums;
using NightreignTool.Interfaces;
using NightreignTool.Memory;
using NightreignTool.Models;
using NightreignTool.Services;
using NightreignTool.Utilities;

namespace NightreignTool.ViewModels;

/// <summary>Small things that save time in a run.</summary>
public sealed class HelpViewModel : BaseViewModel
{
    private const int QuietFps = 30, WindowEveryTicks = 8;

    private readonly IPlayerService _player;
    private readonly IUtilityService _utility;
    private readonly IMemoryService _memory;
    private readonly RunViewModel _run;
    private readonly OverlayViewModel _overlay;
    private readonly Action<string> _tell;
    private Position? _fell;
    private Position? _stood;
    private bool _ready;
    private int _tick, _lastHp, _fpsBefore;

    public HelpViewModel(IPlayerService player, IUtilityService utility, IMemoryService memory, RunViewModel run, OverlayViewModel overlay, Action<string> tell, IStateService states, IGameTickService ticks)
    {
        (_player, _utility, _memory, _run, _overlay, _tell) = (player, utility, memory, run, overlay, tell);
        states.Subscribe(State.FadedIn, () => _ready = true);
        states.Subscribe(State.NotLoaded, () => (_ready, _lastHp) = (false, 0));
        run.ExpeditionStarted += () =>
        {
            _fell = null;
            _gone.Clear(); // the same places come again in other expeditions
        };
        ticks.Subscribe(Tick);
    }

    /// <summary>The player has just fallen.</summary>
    public event Action? PlayerFell;

    private void Tick()
    {
        if (!_ready || _player.GetPlayerIns() == 0) return;
        var hp = _player.GetCurrentHp();
        if (hp > 0 && _tick % WindowEveryTicks == 0 && _run.IsInRun) _stood = _player.GetPosition();
        if (hp <= 0 && _lastHp > 0)
        {
            if (_run.IsInRun) _fell = _stood ?? _player.GetPosition();
            PlayerFell?.Invoke();
        }

        _lastHp = hp;
        if (_tick++ % WindowEveryTicks == 0) SavePower();
    }

    #region At once

    /// <summary>Health, focus, flasks and the skill.</summary>
    public void Refill()
    {
        if (!_ready || _player.GetCurrentHp() <= 0) return;
        _player.SetFullHp();
        _player.SetFullFp();
        if (_player.GetCurrentSkillTimer() > 0) _player.SetCurrentSkillTimer(_player.GetMaxSkillTimer());
        RefillFlasks();
    }

    public void RefillFlasks()
    {
        if (_ready) _ = Task.Run(() => _tell(_memory.Game.Call(Offsets.Functions.RefillFlasks) ? "Refilled" : _memory.Game.LastError));
    }

    /// <summary>Where the runes lie.</summary>
    public void BackToFall()
    {
        if (!_run.IsInRun) _tell("This works in an expedition");
        else if (_fell is not { } at) _tell("You have not fallen in this expedition");
        else _tell(_run.Service.Go(at.BlockId, at.Coords + new Vector3(0, 1.5f, 0)) ? "Back to where you fell" : "Moving works once the flight is over");
    }

    private int _nearKind = 1;
    public int NearKind { get => _nearKind; set => SetProperty(ref _nearKind, Math.Clamp(value, 0, OverlayViewModel.GuideKinds.Count - 1)); }

    private readonly HashSet<int> _gone = [];

    /// <summary>To the nearest place of the kind; once more: to the next one, where the player has not been put yet.</summary>
    public void GoToNearest()
    {
        if (!_run.IsInRun)
        {
            _tell("This works in an expedition");
            return;
        }

        var all = _overlay.Nearest(NearKind, true).Select(p => p.Place).ToList();
        if (all.All(p => _gone.Contains(p.Spot))) _gone.Clear();
        if (all.FirstOrDefault(p => !_gone.Contains(p.Spot)) is not { } place)
        {
            _tell("This run has no such place");
            return;
        }

        if (!_run.Service.Go(place.Where))
        {
            _tell("Moving works once the flight is over");
            return;
        }

        _gone.Add(place.Spot);
        _tell(place.Title);
    }

    #endregion

    #region The camera

    /// <summary>Where the camera is, for this screen only.</summary>
    public CameraService? Camera { get; init; }

    public static IReadOnlyList<string> Views { get; } = ["As the game has it", "First person", "Over the shoulder", "Far away", "From above", "Fisheye", "Telescope"];
    private static readonly CameraService.Wish[] Wishes =
        [new(), new(0.02, 0.2, 1.25), new(0.55, 0.15, 1), new(2.2, 0.6, 1), new(3.2, 2, 1, true), new(0.8, 0, 2.2), new(1.4, 0, 0.45)];

    private int _view;
    public int View { get => _view; set { if (SetProperty(ref _view, Math.Clamp(value, 0, Views.Count - 1))) SetCamera(); } }

    private double _distance = 1;
    public double CameraDistance { get => _distance; set { if (SetProperty(ref _distance, Math.Clamp(value, 0.2, 6))) SetCamera(); } }

    private double _angle = 1;
    public double FieldOfView { get => _angle; set { if (SetProperty(ref _angle, Math.Clamp(value, 0.4, 2.2))) SetCamera(); } }

    private void SetCamera()
    {
        var view = Wishes[View];
        Camera?.Set(view with { Distance = view.Distance * CameraDistance, Angle = view.Angle * FieldOfView });
    }

    #endregion

    #region The game's window

    private bool _hidesElsewhere = true;
    /// <summary>What lies over the game goes while another program is in front.</summary>
    public bool HidesElsewhere { get => _hidesElsewhere; set => SetProperty(ref _hidesElsewhere, value); }

    /// <summary>The game or this tool is in front.</summary>
    public bool IsGameInFront => Foreground.Process is var front && (front == Environment.ProcessId || front == _memory.TargetProcess?.Id);

    private bool _isSavingPower;
    public bool IsSavingPower
    {
        get => _isSavingPower;
        set
        {
            if (SetProperty(ref _isSavingPower, value) && !value) EndSaving();
        }
    }

    private void SavePower()
    {
        if (!IsSavingPower) return;
        if (IsGameInFront) EndSaving();
        else if (_fpsBefore == 0 && _utility.GetFps() is var fps and > QuietFps)
        {
            _fpsBefore = fps;
            _utility.SetFps(QuietFps);
        }
    }

    private void EndSaving()
    {
        if (_fpsBefore == 0) return;
        _utility.SetFps(_fpsBefore);
        _fpsBefore = 0;
    }

    /// <summary>Before the tool leaves the game.</summary>
    public void UndoAll() => IsSavingPower = false;

    #endregion
}
