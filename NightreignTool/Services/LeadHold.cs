using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NightreignTool.Interfaces;
using Iced.Intel;
using static NightreignTool.Memory.Offsets;
using static Iced.Intel.AssemblerRegisters;

namespace NightreignTool.Services;

/// <summary>
/// The enemies of the run whom this game leads for as long as a function wants them. With others in the run one of the players decides every three seconds whose game leads an enemy: the highest bid gets him, and each
/// game bids every five seconds. The mark in this game's own list, all that the tool had before, lasts until that player's next word. What counts with him is the game's own authority: a number at the character
/// that is added to this game's bids; the game's scripts use it for the same purpose. It is given while he is wanted, the bids go out at once, and afterwards what was there comes back.
/// He is looked up by his name on the game's own thread, in the same frame in which his number is written: nothing goes into the memory of one who has gone.
/// </summary>
public sealed class LeadHold(IMemoryService memory)
{
    // game 1.3.3
    public const int LeadHere = 0x4EAFE0, ByName = 0x519140, NetSync = 0x17530, NetHandle = 0x78, Authority = 0x210;

    /// <summary>In the object that shares characters between the games: bids are due. The game's own timer sets it every five seconds, and the game clears it when they are on their way.</summary>
    public const int BidsAreDue = 0xD30;

    /// <summary>More than the 8192 of the game's scripts with the highest ordinary bid on top (3839), so this game also gets one whom a script has given to another player. A bid has 16 bits.</summary>
    public const int Held = 12288;

    // one enemy on the list for the game's thread: his name twice (each question uses up the one it gets), where he was, what stood there, and whether he is there still
    public const int EntrySize = 0x20;
    private const int Name = 0x00, NameAgain = 0x08, Who = 0x10, Was = 0x18, IsThere = 0x1C;
    private const int AtOnce = 24; // in one frame

    private readonly object _calls = new(); // one after the other: each notes what the one before has left there
    private readonly Dictionary<nint, (long Name, int Was)> _held = []; // also the lock around it and the two below
    private int _map;
    private bool _isOver;

    /// <summary>Somebody has to be let go one day.</summary>
    public bool IsHolding
    {
        get { lock (_held) return _held.Count > 0; }
    }

    /// <summary>From now on they are led here. Waits for the game's next frame.</summary>
    /// <returns>False: the game did not answer.</returns>
    public bool Hold(IReadOnlyCollection<nint> whom)
    {
        var world = memory.Read<nint>(WorldChrMan.Base);
        var net = world == 0 ? 0 : memory.Read<nint>(world + NetSync);
        if (net == 0) return true; // nobody to share with
        lock (_calls)
        {
            int map;
            lock (_held)
            {
                if (_isOver) return true;
                map = _map;
            }

            var named = whom.Where(w => w != 0).Distinct().Select(w => (Who: w, Name: memory.Read<long>(w + NetHandle))).Where(w => w.Name is not (0 or -1));
            foreach (var some in named.Chunk(AtOnce))
            {
                var game = memory.Game;
                var list = game.Scratch(ListOf(some.Select(s => (s.Who, s.Name, 0))));
                if (!game.RunCode(Holds(memory.BaseAddress + LeadHere, memory.BaseAddress + ByName, net, world, list, some.Length))) return false;
                var answers = memory.ReadBytes(list, some.Length * EntrySize);
                lock (_held)
                {
                    if (map != _map) return true;
                    for (var i = 0; i < some.Length; i++) Note(some[i].Who, some[i].Name, BitConverter.ToInt32(answers, i * EntrySize + IsThere) != 0, BitConverter.ToInt32(answers, i * EntrySize + Was));
                }
            }
        }

        return true;
    }

    /// <summary>What has to come back to him one day: what the game had there the last time. The tool's own number says nothing about that: when nobody knows of it, an earlier start of the tool has left it.</summary>
    private void Note(nint who, long name, bool isThere, int was)
    {
        if (!isThere) _held.Remove(who);
        else if (was != Held) _held[who] = (name, was);
        else if (!_held.TryGetValue(who, out var known) || known.Name != name) _held[who] = (name, 0);
    }

    /// <summary>Whoever is not wanted any more gets back what was there before; when a script of the game has written something else meanwhile, that stays.</summary>
    /// <param name="isWanted">null: nobody is.</param>
    public void LetGo(Func<nint, bool>? isWanted = null)
    {
        lock (_calls)
        {
            List<(nint Who, long Name, int Was)> free;
            lock (_held) free = [.. _held.Where(h => isWanted?.Invoke(h.Key) != true).Select(h => (h.Key, h.Value.Name, h.Value.Was))];
            var world = memory.Read<nint>(WorldChrMan.Base);
            foreach (var some in free.Chunk(AtOnce))
            {
                var game = memory.Game;
                if (world == 0 || !game.RunCode(GivesBack(memory.BaseAddress + ByName, world, game.Scratch(ListOf(some)), some.Length))) return; // the next look tries it again
                lock (_held)
                    foreach (var (who, name, _) in some)
                        if (_held.TryGetValue(who, out var known) && known.Name == name) _held.Remove(who);
            }
        }
    }

    /// <summary>The tool leaves the game: everybody is let go, and nobody is held again.</summary>
    public void End()
    {
        lock (_held) _isOver = true;
        LetGo();
    }

    /// <summary>Another map: nobody of them is there any more, and a new one starts with nothing.</summary>
    public void Forget()
    {
        lock (_held)
        {
            _map++;
            _held.Clear();
        }
    }

    private static byte[] ListOf(IEnumerable<(nint Who, long Name, int Was)> whom)
    {
        var all = whom.ToList();
        var list = new byte[all.Count * EntrySize];
        for (var i = 0; i < all.Count; i++)
        {
            var at = i * EntrySize;
            BitConverter.GetBytes(all[i].Name).CopyTo(list, at + Name);
            BitConverter.GetBytes(all[i].Name).CopyTo(list, at + NameAgain);
            BitConverter.GetBytes((long)all[i].Who).CopyTo(list, at + Who);
            BitConverter.GetBytes(all[i].Was).CopyTo(list, at + Was);
        }

        return list;
    }

    #region Machine code

    /// <summary>Marks each as led here, notes the number he has, and gives him the tool's; with a new one among them the bids are due.</summary>
    /// <param name="list">In the game, <see cref="EntrySize"/> bytes for each.</param>
    public static byte[] Holds(nint leadHere, nint byName, nint net, nint world, nint list, int count) => Each(list, count, (c, next) =>
    {
        c.mov(rcx, (ulong)net);
        c.lea(rdx, __[rbx + NameAgain]);
        c.mov(r8d, 1);
        c.mov(rax, (ulong)leadHere);
        c.call(rax);
        Find(c, byName, world, next);
        c.mov(ecx, __dword_ptr[rax + Authority]);
        c.mov(__dword_ptr[rbx + Was], ecx);
        c.mov(__dword_ptr[rbx + IsThere], 1);
        c.cmp(ecx, Held);
        c.je(next);
        c.mov(__dword_ptr[rax + Authority], Held);
        c.mov(rcx, (ulong)net);
        c.mov(__byte_ptr[rcx + BidsAreDue], 1);
    });

    /// <summary>Gives each what is on the list for him, if he is there still and has the tool's number.</summary>
    public static byte[] GivesBack(nint byName, nint world, nint list, int count) => Each(list, count, (c, next) =>
    {
        Find(c, byName, world, next);
        c.cmp(__dword_ptr[rax + Authority], Held);
        c.jne(next);
        c.mov(ecx, __dword_ptr[rbx + Was]);
        c.mov(__dword_ptr[rax + Authority], ecx);
    });

    /// <summary>rax: the one of this line, when he is still the same and stands where he stood; else the next line.</summary>
    private static void Find(Assembler c, nint byName, nint world, Label next)
    {
        c.mov(rcx, (ulong)world);
        c.lea(rdx, __[rbx + Name]);
        c.mov(rax, (ulong)byName);
        c.call(rax);
        c.test(rax, rax);
        c.je(next);
        c.cmp(rax, __qword_ptr[rbx + Who]);
        c.jne(next);
    }

    /// <summary>The same for each line of the list (rbx).</summary>
    private static byte[] Each(nint list, int count, Action<Assembler, Label> work)
    {
        var c = new Assembler(64);
        Label again = c.CreateLabel(), next = c.CreateLabel();
        c.push(rbx);
        c.push(rsi);
        c.sub(rsp, 0x28);
        c.mov(rbx, (ulong)list);
        c.mov(esi, count);
        c.Label(ref again);
        work(c, next);
        c.Label(ref next);
        c.add(rbx, EntrySize);
        c.dec(esi);
        c.jne(again);
        c.add(rsp, 0x28);
        c.pop(rsi);
        c.pop(rbx);
        c.ret();
        using var stream = new MemoryStream();
        c.Assemble(new StreamCodeWriter(stream), 0);
        return stream.ToArray();
    }

    #endregion
}
