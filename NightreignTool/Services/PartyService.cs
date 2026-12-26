using System;
using System.Collections.Generic;
using NightreignTool.Enums;
using NightreignTool.Features;
using NightreignTool.Interfaces;
using NightreignTool.Utilities;
using static NightreignTool.Memory.Offsets;

namespace NightreignTool.Services;

/// <summary>Who else is in the run, and whether a function that reaches them may run.</summary>
public sealed class PartyService(IMemoryService memory, IStateService states)
{
    /// <summary>How many other players have a character in this world. The lists of the game's session are its own; a co-op mod may keep others, but whoever plays along stands there.</summary>
    public Func<int>? CountHere { get; set; }

    // the game's session lists: a vector of members, 0xF0 bytes each
    private const int GameMembers = 0x78, TeamMembers = 0x30, MemberSize = 0xF0, IsMe = 0xE1, MostMembers = 16;

    private int _agreedWith; // the user said yes with this many others in the run

    /// <summary>How many other people are in the session (0: alone or offline).</summary>
    public int Others { get; private set; }

    /// <summary>Nobody else is there, or the user already said yes for this run.</summary>
    public bool Agreed => Others == 0 || Others <= _agreedWith;

    public event Action? Changed;

    /// <summary>Asks the user; replaced in tests.</summary>
    public Func<string, bool> Ask { get; set; } = text => MsgBox.ShowYesNo(text, "Other players are in this run");

    public void Refresh()
    {
        var others = memory.IsAttached ? Math.Max(Math.Max(Count(Matchmaking.GameSessionManager, GameMembers), Count(Matchmaking.TeamSessionManager, TeamMembers)), states.IsLoaded() ? CountHere?.Invoke() ?? 0 : 0) : 0;
        if (others == Others) return;
        var agreed = Agreed;
        Others = others;
        if (others == 0) _agreedWith = 0;
        Changed?.Invoke();
        if (Agreed != agreed) states.Publish(Agreed ? State.CheatsAllowed : State.CheatsBlocked);
    }

    /// <summary>True when a function with this reach may go on. Asks at most once per run.</summary>
    public bool Allows(Reach reach, string what = "")
    {
        if (reach == Reach.You) return true;
        Refresh();
        if (Agreed) return true;
        var who = Others == 1 ? "One other player is" : $"{Others} other players are";
        var name = what == "" ? "This" : $"“{what}”";
        if (!Ask($"{who} in this run. {name} changes the run for them too.\n\nGo on? You are not asked again in this run.")) return false;
        _agreedWith = Others;
        states.Publish(State.CheatsAllowed);
        return true;
    }

    private int Count(nint manager, int list)
    {
        if (manager == 0) return 0;
        var at = memory.Read<nint>(manager);
        if (at == 0) return 0;
        var first = memory.Read<nint>(at + list);
        var size = (long)(memory.Read<nint>(at + list + 8) - first);
        if (first == 0 || size <= 0 || size % MemberSize != 0 || size > MostMembers * MemberSize) return 0;
        var others = 0;
        for (var i = 0; i < size / MemberSize; i++)
            if (memory.Read<byte>(first + i * MemberSize + IsMe) == 0) others++;
        return others;
    }
}

/// <summary>What the base tool's view models ask before they change something.</summary>
public sealed class PartyGuard(PartyService party, Reach reach) : IMultiplayerGuardService
{
    public bool CanEnableCheats => reach == Reach.You || party.Agreed;
    public bool TryToEnableCheats() => party.Allows(reach);
    public void RefreshSession() => party.Refresh();
}
