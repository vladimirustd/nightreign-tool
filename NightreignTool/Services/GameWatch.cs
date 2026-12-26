using System;
using System.Windows.Threading;
using NightreignTool.Enums;
using NightreignTool.Interfaces;
using NightreignTool.Memory;
using NightreignTool.Utilities;
using static NightreignTool.Memory.Offsets;

namespace NightreignTool.Services;

/// <summary>Watches the game: attached, a character in a map, the screen faded in. Tells everybody through the state service.</summary>
public sealed class GameWatch
{
    private const int NewGameTime = 5000, SettleSeconds = 2, PartyEveryTicks = 20;

    private readonly IMemoryService _memory;
    private readonly IStateService _states;
    private readonly IDlcService _dlc;
    private readonly PartyService _party;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(50) };

    private DateTime? _attached;
    private bool _prepared, _unsupported, _loaded, _fadedIn, _everLoaded;
    private int _tick, _attachment;

    public GameWatch(IMemoryService memory, IStateService states, IDlcService dlc, PartyService party)
    {
        (_memory, _states, _dlc, _party) = (memory, states, dlc, party);
        _timer.Tick += (_, _) => Tick();
    }

    public void Start() => _timer.Start();
    public void Stop() => _timer.Stop();

    public bool IsAttached => _memory.IsAttached;
    public bool IsReady => _loaded && _fadedIn;
    public string Text { get; private set; } = "Not attached";
    public event Action? Changed;

    private void Say(string text)
    {
        if (Text == text) return;
        Text = text;
        Changed?.Invoke();
    }

    private void Tick()
    {
        if (_attached != null && _memory.IsAttached && _memory.Attachment != _attachment) Lost(); // the old one ended and another one runs, between two looks
        if (!_memory.IsAttached)
        {
            if (_attached != null) Lost();
            Say(_memory.AttachProblem == "" ? "Not attached" : _memory.AttachProblem);
            return;
        }

        if (_attached == null) (_attached, _attachment) = (DateTime.Now, _memory.Attachment);
        if (_unsupported) return;
        if ((DateTime.Now - _attached.Value).TotalSeconds < SettleSeconds)
        {
            Say("Attaching");
            return;
        }

        if (!_prepared && !Prepare()) return;
        if (++_tick % PartyEveryTicks == 0) _party.Refresh();
        if (_states.IsLoaded())
        {
            if (!_loaded) Loaded();
            else if (!_fadedIn && FadedIn())
            {
                _fadedIn = true;
                _party.Refresh();
                _states.Publish(State.FadedIn);
            }

            Say(_fadedIn ? "Attached" : "Loading");
        }
        else
        {
            if (_loaded) Unloaded();
            Say("Attached, no character yet");
        }
    }

    private bool Prepare()
    {
        if (!PatchManager.Initialize(_memory) || Offsets.Version != GameVersion.Version1_3_3)
        {
            _unsupported = true;
            Say($"This game version is not known to the tool (it knows 1.3.3)");
            return false;
        }

        _memory.AllocCodeCave();
        if (!_memory.Game.IsInstalled)
        {
            _unsupported = true;
            Say("The game's code is not what the tool expects: " + _memory.Game.LastError);
            return false;
        }

        _prepared = true;
        _states.Publish(State.Attached);
        return true;
    }

    private void Loaded()
    {
        _loaded = true;
        _fadedIn = false;
        _dlc.CheckDlc();
        _states.Publish(State.Loaded);
        if (_memory.Read<uint>(_memory.Read<nint>(GameDataMan.Base) + GameDataMan.Igt) < NewGameTime) _states.Publish(State.OnNewGameStart);
        if (_everLoaded) return;
        _everLoaded = true;
        _states.Publish(State.FirstLoaded);
    }

    private void Unloaded()
    {
        _loaded = _fadedIn = false;
        _states.Publish(State.NotLoaded);
    }

    private void Lost()
    {
        if (_loaded) Unloaded();
        _attached = null;
        _prepared = _unsupported = _everLoaded = false;
        _party.Refresh();
        _states.Publish(State.Detached);
    }

    private bool FadedIn() => _memory.Read<byte>(_memory.Read<nint>(MenuMan.Base) + MenuMan.IsFading) == 0;
}
