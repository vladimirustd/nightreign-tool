using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NightreignTool.Interfaces;
using static NightreignTool.Memory.Offsets;

namespace NightreignTool.Services;

/// <summary>
/// What the others see of this player through the game's own messages. The game tells the others about him when they meet, and later only
/// about what its own menus change. This watches what the tool changes — weapons, talismans, garb and relics — and sends the game's native
/// sync messages so teammates see them without needing this tool.
/// </summary>
public sealed class SharedPlayer(IMemoryService memory, CreatureService creatures, Func<int> otherPlayers)
{
    // game 1.3.3
    private const int SendWorn = 0xDE20E0, SendHero = 0xDE1AD0, WriteRelics = 0x20BDF0, TellEverybody = 0xDF24D0, RelicsMessage = 0x62;
    private const int Preset = 0xE8, WornOver = 0x868, Worn = 0x30C, WornSize = 0x68, RelicPlaces = 0x248, RelicHandles = 0x2F4, SixNumbers = 24;
    private const int Phase = 0x10, LastLobbyPhase = 5;
    public const int RelicSize = 0x48, Relics = 6;

    private const int LookEveryTicks = 8; // some half a second
    private const double Fresh = 8, AfterHero = 1.5;

    private readonly Dictionary<Kind, (ulong Told, ulong Seen)> _state = [];
    private int _tick, _others;
    private bool _ready;
    private DateTime _since, _tellWornAt;

    private enum Kind { Hero, Worn, Relics }

    /// <summary>A character came into a map, or left it.</summary>
    public void SetReady(bool ready)
    {
        _ready = ready;
        _state.Clear();
        (_since, _tellWornAt) = (DateTime.Now, default);
    }

    /// <summary>What is on a weapon has changed, though it is the same weapon: the others learn it with the next look.</summary>
    public void TellWorn() => _tellWornAt = DateTime.Now;

    /// <summary>Every tick.</summary>
    public void Tick()
    {
        if (!_ready || !creatures.IsShared) return;
        if (++_tick % LookEveryTicks != 0) return;
        var now = DateTime.Now;
        if (otherPlayers() != _others) // somebody came: he learns it all once more
        {
            _others = otherPlayers();
            _state.Clear();
            _since = now;
        }

        if ((now - _since).TotalSeconds < Fresh) return; // the others are still loading
        var data = Me;
        if (data == 0) return;
        if (Changed(Kind.Hero, (uint)PresetOf(data))) TellHero();
        if (Changed(Kind.Worn, Sum(memory.ReadBytes(data + Worn, WornSize))) || _tellWornAt != default && now >= _tellWornAt)
        {
            _tellWornAt = default;
            _ = Task.Run(() => memory.Game.CallRva(SendWorn, memory.Game.Room(16)));
        }

        if (Changed(Kind.Relics, Sum([.. memory.ReadBytes(data + RelicPlaces, SixNumbers), .. memory.ReadBytes(data + RelicHandles, SixNumbers)]))) _ = Task.Run(() => TellRelics(data));
    }

    /// <summary>True once when it has become something else and stayed so for one look.</summary>
    private bool Changed(Kind kind, ulong now)
    {
        if (!_state.TryGetValue(kind, out var s)) s = (kind == Kind.Hero ? now : 0, 0);
        var isNew = now != s.Told && now == s.Seen;
        _state[kind] = (isNew ? now : s.Told, now);
        return isNew;
    }

    private static ulong Sum(byte[] bytes)
    {
        var sum = 14695981039346656037UL;
        foreach (var b in bytes) sum = (sum ^ b) * 1099511628211;
        return sum == 0 ? 1 : sum;
    }

    private void TellHero()
    {
        var phase = memory.Read<int>(memory.Read<nint>(Matchmaking.GameSessionManager) + Phase);
        if (phase is >= 1 and <= LastLobbyPhase) _ = Task.Run(() => memory.Game.CallRva(SendHero, memory.Game.Room(16), memory.Game.Scratch(0L)));
        _tellWornAt = DateTime.Now.AddSeconds(AfterHero);
        _state.Remove(Kind.Relics);
    }

    private void TellRelics(nint data)
    {
        var game = memory.Game;
        var room = game.Scratch(NoRelics());
        var net = memory.Read<nint>(Matchmaking.GameSessionManager);
        if (net == 0 || !game.CallRva(WriteRelics, data, room)) return;
        game.CallRva(TellEverybody, net, RelicsMessage, room, RelicSize * Relics);
    }

    /// <summary>Six empty places, as the game sets them up before it fills them.</summary>
    public static byte[] NoRelics()
    {
        var b = new byte[RelicSize * Relics];
        for (var i = 0; i < Relics; i++)
        {
            var at = i * RelicSize;
            b.AsSpan(at, 0x1C).Fill(0xFF);
            b[at + 0x1F] = 0xFF;
            b.AsSpan(at + 0x28, 0x18).Fill(0xFF);
        }

        return b;
    }

    /// <summary>The garb worn over the hero's own counts first, as in the game's own message.</summary>
    private int PresetOf(nint data) => memory.Read<int>(data + WornOver) is var over and > -1 ? over : memory.Read<int>(data + Preset);

    private nint Me => memory.FollowPointers(GameDataMan.Base, [GameDataMan.PlayerGameData], true);
}
