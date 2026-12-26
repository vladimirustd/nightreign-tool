using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using NightreignTool.Interfaces;
using NightreignTool.Memory;
using Iced.Intel;
using static NightreignTool.Memory.Offsets;
using static Iced.Intel.AssemblerRegisters;

namespace NightreignTool.Services;

/// <summary>
/// The hero is there, and the other players' games show him somewhere else. His own game tells them some fifteen times a second where he is (message 1); at that place they draw him, the name over his head and his
/// mark on map and compass. Only the point that goes into this message is another one: high above a teammate. This game, the enemies it leads, his hits and what he drops go by the true place.
/// What this cannot hide is his line in their team list: it stands there as long as he is in the run.
/// </summary>
public sealed class UnseenService(IMemoryService memory, HookManager hooks)
{
    // game 1.3.3, in the function that fills the message (0x3BCF20; r12: the pad that does it): the call that turns his point in the scene into one on his map, and the step that tells on which moving floor he
    // stands. The others' games go by the floor rather than by the place.
    public const int PlaceSite = 0x3BD0B9, ToMap = 0x631740, FloorSite = 0x3BD22D, WithoutFloor = 0x3BD26D;
    public static readonly byte[] PlaceOriginal = [0xE8, 0x82, 0x46, 0x27, 0x00], FloorOriginal = [0x83, 0xB9, 0x8C, 0x03, 0x00, 0x00, 0x00];
    private const int Character = 0xA8, OnFloor = 0x38C, MapPoint = -0x69; // of the pad; of the character; the point on the map in that function's own room (rbp)

    // another player's hero: the pad in his control reads what his game tells; in the message it read last are the map and the point on it
    public const int Pad = 0x18, NetPad = 0x2C0A380, Heard = 0xC0, HeardMap = 0x04, HeardPlace = 0x08;

    /// <summary>Metres above the place that is told. Nobody sees a hero there; his name is on the screen of whoever looks straight up. More than 13 m at once is a jump in their games, not a flight.</summary>
    public const float Height = 800;

    // what the two steps work with
    public const int DataSize = 0x40;
    public const int Left = 0x00, IsGiven = 0x04, Me = 0x08, Place = 0x10, Map = 0x1C, Above = 0x20, Told = 0x24;

    /// <summary>So many messages after the last look the truth is told again, some six seconds: a tool that was ended by force leaves nobody hidden.</summary>
    public const int Lasts = 90;

    /// <summary>How long he is said to be above each of them, and after how long again: they move on.</summary>
    public static readonly TimeSpan Each = TimeSpan.FromSeconds(1.2), Again = TimeSpan.FromSeconds(30);

    private readonly HashSet<nint> _had = [];
    private nint _turn;
    private DateTime _until, _again;

    private static nint Cave(int at) => CodeCaveOffsets.Base == 0 ? 0 : CodeCaveOffsets.Base + at;
    private static nint Data => Cave(CodeCaveOffsets.UnseenData);

    public string LastError { get; private set; } = "";

    /// <summary>He is told to be somewhere else now.</summary>
    public bool IsOn => Data != 0 && hooks.IsHookInstalled(Cave(CodeCaveOffsets.UnseenCode)) && memory.Read<int>(Data + Left) > 0;

    /// <summary>To how many messages the tool has given another place; 0 as long as nobody else is there to hear it.</summary>
    public int Count => Data == 0 ? 0 : memory.Read<int>(Data + Told);

    /// <summary>Again and again while he is to be unseen, with every tick.</summary>
    /// <param name="mates">The other players' heroes, the nearest first.</param>
    /// <returns>False: the game is not the one this was made for; nothing is changed.</returns>
    public bool Look(nint me, IEnumerable<nint> mates, DateTime now)
    {
        if (Data == 0 || me == 0) return true;
        if (!Install()) return false;
        var heard = mates.Select(m => (Who: m, At: HeardFrom(m))).Where(m => m.At != null).ToList();
        var above = Next([.. heard.Select(h => h.Who)], now);
        if (heard.FirstOrDefault(h => h.Who == above).At is var (map, at))
        {
            var place = new byte[0x10];
            BitConverter.GetBytes(at.X).CopyTo(place, 0);
            BitConverter.GetBytes(at.Y + Height).CopyTo(place, 4);
            BitConverter.GetBytes(at.Z).CopyTo(place, 8);
            BitConverter.GetBytes(map).CopyTo(place, Map - Place);
            memory.WriteBytes(Data + Place, place);
            memory.Write(Data + IsGiven, 1);
        }
        else memory.Write(Data + IsGiven, 0); // nobody to stand above: above himself

        memory.Write(Data + Me, (long)me);
        memory.Write(Data + Above, Height);
        memory.Write(Data + Left, Lasts);
        return true;
    }

    /// <summary>The next message tells the truth again.</summary>
    public void Stop()
    {
        if (Data != 0 && hooks.IsHookInstalled(Cave(CodeCaveOffsets.UnseenCode)))
        {
            memory.Write(Data + Me, 0L); // first: the game may be counting the other one down just now
            memory.Write(Data + Left, 0);
        }

        Forget();
    }

    /// <summary>Another map or another game: everybody gets his turn anew.</summary>
    public void Forget()
    {
        _had.Clear();
        (_turn, _until, _again) = (0, default, default);
    }

    /// <summary>Where a teammate's own game said last that he is. That map is loaded there for certain: a game that has not loaded the map it is told leaves him standing where it saw him last. null: he is no other
    /// player's hero, or nothing was heard of him yet.</summary>
    public (uint Map, Vector3 At)? HeardFrom(nint mate)
    {
        if (mate == 0 || memory.Read<nint>(mate + ChrIns.ChrCtrl) is not (var control and not 0) || memory.Read<nint>(control + Pad) is not (var pad and not 0)) return null;
        if (memory.Read<nint>(pad) != memory.BaseAddress + NetPad || memory.Read<nint>(pad + Heard) is not (var message and not 0)) return null;
        var (map, at) = (memory.Read<uint>(message + HeardMap), memory.Read<Vector3>(message + HeardPlace));
        return map is 0 or uint.MaxValue || !IsPlace(at) ? null : (map, at);
    }

    private static bool IsPlace(Vector3 at) => MathF.Abs(at.X) < 100_000 && MathF.Abs(at.Y) < 20_000 && MathF.Abs(at.Z) < 100_000; // also no: what is not a number

    /// <summary>Above whom he is said to be now: first above each of them for a moment, on the map where that one is himself, so that every game takes him off the ground once; then above the nearest.</summary>
    private nint Next(List<nint> mates, DateTime now)
    {
        if (mates.Count == 0) return 0;
        if (now >= _again)
        {
            _had.Clear();
            _again = now + Again;
        }

        if (now < _until && mates.Contains(_turn)) return _turn;
        _turn = mates.FirstOrDefault(m => !_had.Contains(m));
        if (_turn == 0) return mates[0];
        _had.Add(_turn);
        _until = now + Each;
        return _turn;
    }

    #region Machine code

    private bool Install()
    {
        var module = memory.BaseAddress;
        nint place = Cave(CodeCaveOffsets.UnseenCode), floor = Cave(CodeCaveOffsets.UnseenFloorCode);
        if (!hooks.IsHookInstalled(place))
        {
            memory.WriteBytes(Data, new byte[DataSize]);
            memory.WriteBytes(place, TellsPlace(place, Data, module + ToMap, module + PlaceSite + PlaceOriginal.Length));
            if (!hooks.InstallHook(place, module + PlaceSite, PlaceOriginal)) return Fail();
        }

        if (hooks.IsHookInstalled(floor)) return true;
        memory.WriteBytes(floor, TellsNoFloor(floor, Data, module + FloorSite + FloorOriginal.Length, module + WithoutFloor));
        return hooks.InstallHook(floor, module + FloorSite, FloorOriginal) || Fail();
    }

    private bool Fail()
    {
        LastError = hooks.LastError;
        return false;
    }

    /// <summary>Instead of the game's call (rcx: where the point on the map goes, rdx: the point in the scene, r8: which map): for the hero, as long as it is wanted, the given map and point, or his own with some height more.
    /// Everybody else's place, and his when nothing is wanted, is told as ever. al: there is a place to tell.</summary>
    public static byte[] TellsPlace(nint at, nint data, nint toMap, nint goOn) => Made(at, c =>
    {
        Label asks = c.CreateLabel(), end = c.CreateLabel();
        IsHim(asks);
        c.cmp(__dword_ptr[rax + IsGiven], 0);
        c.je(asks);
        c.mov(r9, __qword_ptr[rax + Place]);
        c.mov(__qword_ptr[rcx], r9);
        c.mov(r9d, __dword_ptr[rax + Place + 8]);
        c.mov(__dword_ptr[rcx + 8], r9d);
        c.mov(r9d, __dword_ptr[rax + Map]);
        c.mov(__dword_ptr[r8], r9d);
        Counts();
        c.jmp(end);
        c.Label(ref asks);
        c.mov(rax, (ulong)toMap);
        c.call(rax);
        c.test(al, al);
        c.je(end);
        var told = c.CreateLabel();
        IsHim(told);
        c.movss(xmm0, __dword_ptr[rbp + MapPoint + 4]);
        c.addss(xmm0, __dword_ptr[rax + Above]);
        c.movss(__dword_ptr[rbp + MapPoint + 4], xmm0);
        Counts();
        c.Label(ref told);
        c.mov(al, 1);
        c.Label(ref end);
        c.jmp((ulong)goOn);

        void IsHim(Label otherwise) // rax: the data
        {
            c.mov(rax, (ulong)data);
            c.cmp(__dword_ptr[rax + Left], 0);
            c.jle(otherwise);
            c.mov(r9, __qword_ptr[r12 + Character]);
            c.cmp(r9, __qword_ptr[rax + Me]);
            c.jne(otherwise);
        }

        void Counts()
        {
            c.dec(__dword_ptr[rax + Left]);
            c.inc(__dword_ptr[rax + Told]);
            c.mov(al, 1);
        }
    });

    /// <summary>Before the game asks whether a character (rcx) stands on a moving floor: of the unseen hero that is not told.</summary>
    public static byte[] TellsNoFloor(nint at, nint data, nint goOn, nint without) => Made(at, c =>
    {
        var own = c.CreateLabel();
        c.mov(rax, (ulong)data);
        c.cmp(__dword_ptr[rax + Left], 0);
        c.jle(own);
        c.cmp(rcx, __qword_ptr[rax + Me]);
        c.jne(own);
        c.jmp((ulong)without);
        c.Label(ref own);
        c.cmp(__dword_ptr[rcx + OnFloor], 0);
        c.jmp((ulong)goOn);
    });

    private static byte[] Made(nint at, Action<Assembler> write)
    {
        var c = new Assembler(64);
        write(c);
        using var stream = new MemoryStream();
        c.Assemble(new StreamCodeWriter(stream), (ulong)at);
        return stream.ToArray();
    }

    #endregion
}
