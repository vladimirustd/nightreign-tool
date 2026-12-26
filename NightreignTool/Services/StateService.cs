using System;
using System.Collections.Generic;
using NightreignTool.Enums;
using NightreignTool.Interfaces;
using NightreignTool.Memory;
using static NightreignTool.Memory.Offsets;

namespace NightreignTool.Services;

public class StateService(IMemoryService memoryService) : IStateService
{
    private readonly Dictionary<State, List<Action>> _eventHandlers = new();

    public bool IsLoaded()
    {
        var worldChrman = memoryService.Read<nint>(WorldChrMan.Base);
        return memoryService.Read<nint>(worldChrman + WorldChrMan.PlayerIns) != 0;
    }

    public void Publish(State eventType)
    {
        if (_eventHandlers.ContainsKey(eventType))
        {
            foreach (var handler in _eventHandlers[eventType])
                handler.Invoke();
        }
    }

    public void Subscribe(State eventType, Action handler)
    {
        if (!_eventHandlers.ContainsKey(eventType))
            _eventHandlers[eventType] = new List<Action>();

        _eventHandlers[eventType].Add(handler);
    }

    public void Unsubscribe(State eventType, Action handler)
    {
        if (_eventHandlers.ContainsKey(eventType))
            _eventHandlers[eventType].Remove(handler);
    }
}