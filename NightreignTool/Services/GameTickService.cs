// 

using System;
using System.Collections.Generic;
using System.Windows.Threading;
using NightreignTool.Enums;
using NightreignTool.Interfaces;

namespace NightreignTool.Services;

public class GameTickService : IGameTickService
{
    private readonly DispatcherTimer _timer;
    private readonly List<Action> _subscribers = new();
    
    public GameTickService(IStateService stateService)
    {
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(64) };
        _timer.Tick += OnTick;
        stateService.Subscribe(State.Loaded, () => _timer.Start());
        stateService.Subscribe(State.NotLoaded, () => _timer.Stop());
    }

    
    public void Subscribe(Action callback)
    {
        if (!_subscribers.Contains(callback))
            _subscribers.Add(callback);
    }
    public void Unsubscribe(Action callback) => _subscribers.Remove(callback);
    

    private void OnTick(object sender, EventArgs e)
    {
        foreach (var subscriber in _subscribers.ToArray()) // one of them may end another, such as the target its second AI window
            if (_subscribers.Contains(subscriber)) subscriber();
    }
}