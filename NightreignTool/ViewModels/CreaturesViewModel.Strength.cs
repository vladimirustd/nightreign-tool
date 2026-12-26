using System;
using System.Collections.Generic;
using NightreignTool.Services;

namespace NightreignTool.ViewModels;

/// <summary>How strong the creature is that the player plays: by itself, or exactly as his hero with his level, weapon and relics; every part more or less than that.</summary>
public sealed partial class CreaturesViewModel
{
    private const double LeastTimes = 0.1, MostTimes = 10, ScaleEverySeconds = 1;
    private const int LeftAfterFall = 10; // per cent of his health

    /// <summary>Gives a creature the hero's numbers; null: this tool cannot (tests).</summary>
    public StrengthService? Strengths { get; init; }

    private DateTime _scaleAgain;
    private bool _isScaling;
    private int _wroteHero = -1; // the health that the tool has given the hero the last time

    public IReadOnlyList<string> BodyStrengthNames { get; } = ["Its own strength", "Your hero's strength"];

    private int _bodyStrength;
    /// <summary>0: its own; 1: the hero's.</summary>
    public int BodyStrengthIndex
    {
        get => _bodyStrength;
        set
        {
            if (!SetProperty(ref _bodyStrength, Math.Clamp(value, 0, 1))) return;
            OnPropertyChanged(nameof(IsOwnStrength));
            ScaleSoon();
        }
    }

    public bool IsHeroStrength => BodyStrengthIndex == 1;
    public bool IsOwnStrength => !IsHeroStrength;

    private double _healthTimes = 1, _damageTimes = 1, _takenTimes = 1, _poiseTimes = 1, _resistTimes = 1;
    public double BodyHealthTimes { get => _healthTimes; set => SetTimes(ref _healthTimes, value, nameof(BodyHealthTimes)); }
    public double BodyDamageTimes { get => _damageTimes; set => SetTimes(ref _damageTimes, value, nameof(BodyDamageTimes)); }
    /// <summary>The damage it takes.</summary>
    public double BodyTakenTimes { get => _takenTimes; set => SetTimes(ref _takenTimes, value, nameof(BodyTakenTimes)); }
    public double BodyPoiseTimes { get => _poiseTimes; set => SetTimes(ref _poiseTimes, value, nameof(BodyPoiseTimes)); }
    /// <summary>How much poison, bleeding and the like it bears.</summary>
    public double BodyResistTimes { get => _resistTimes; set => SetTimes(ref _resistTimes, value, nameof(BodyResistTimes)); }

    private void SetTimes(ref double field, double value, string name)
    {
        if (SetProperty(ref field, Math.Clamp(value, LeastTimes, MostTimes), name)) ScaleSoon();
    }

    private bool _isOneHealth = true;
    /// <summary>With the hero's strength: what the creature loses the hero loses, and what heals him heals it.</summary>
    public bool IsOneHealth { get => _isOneHealth; set { if (SetProperty(ref _isOneHealth, value)) _wroteHero = -1; } }

    /// <summary>The numbers it has from the hero, to read.</summary>
    public string StrengthText { get; private set; } = "";

    private BodyScale Scale => new(IsHeroStrength, (float)BodyHealthTimes, (float)BodyDamageTimes, (float)BodyTakenTimes, (float)BodyPoiseTimes, (float)BodyResistTimes);

    private void ScaleSoon()
    {
        _scaleAgain = default;
        if (!_isDriving) TellStrength("");
    }

    private void TellStrength(string text)
    {
        if (text == StrengthText) return;
        StrengthText = text;
        OnPropertyChanged(nameof(StrengthText));
    }

    /// <summary>Nothing of the last creature.</summary>
    private void ForgetStrength(bool isGameThere = true)
    {
        (_scaleAgain, _wroteHero) = (default, -1);
        if (isGameThere) Strengths?.End();
        TellStrength("");
    }

    /// <summary>At every tick while the pad drives it. The hero's numbers change with his weapon, relics, level and whatever works on him: they are asked again every second.</summary>
    private void WatchStrength()
    {
        if (Strengths is not { } strengths || Bodies is not { } bodies) return;
        if (!_isScaling && DateTime.Now >= _scaleAgain)
        {
            _scaleAgain = DateTime.Now.AddSeconds(ScaleEverySeconds);
            var (body, row, who, scale) = (_self, bodies.OwnRow, _selfOrder!.Who, Scale);
            var error = "";
            _ = Aside(() => error = strengths.Apply(body, row, who, scale) ? "" : strengths.LastError, on =>
            {
                _isScaling = on;
                if (on || body != _self) return;
                TellStrength(error != "" ? $"Its strength could not be set: {error}" : scale.IsHeros && strengths.Hero is { } h
                    ? $"Your hero has {h.MaxHp} HP and {h.Attack} attack power{(GameData.BlowTable.Current.Of(who.Npc).Typical == 0 ? "; it has no blow that could be made as strong" : "")}"
                    : "");
            });
        }

        ShareHealth();
    }

    private void ShareHealth()
    {
        if (!IsHeroStrength || !IsOneHealth || Strengths?.Hero == null) return;
        var (body, most, hero, mostHero) = (_characters.GetCurrentHp(_self), _characters.GetMaxHp(_self), _player.GetCurrentHp(), _player.GetMaxHp());
        if (body <= 0 || hero <= 0) return;
        if (_wroteHero < 0) // it begins with the health that the hero has
        {
            _characters.SetHp(_self, Math.Max(1, (int)((long)most * hero / Math.Max(1, mostHero))));
            _wroteHero = hero;
            return;
        }

        var (its, his) = StrengthService.Shared(body, most, hero, mostHero, _wroteHero);
        if (its != body) _characters.SetHp(_self, its);
        if (his != hero) _player.SetHp(his);
        _wroteHero = his;
    }

    /// <summary>It has fallen: a hero with one health with it is left with little.</summary>
    private void PayForFall()
    {
        if (IsHeroStrength && IsOneHealth && _wroteHero >= 0 && _player.GetCurrentHp() > 0) _player.SetHp(Math.Max(1, _player.GetMaxHp() * LeftAfterFall / 100));
    }
}
