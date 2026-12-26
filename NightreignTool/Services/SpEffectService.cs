// 

using System;
using System.Collections.Generic;
using System.IO;
using NightreignTool.Enums;
using NightreignTool.Interfaces;
using NightreignTool.Memory;
using NightreignTool.Models;
using NightreignTool.Utilities;
using Iced.Intel;
using static NightreignTool.Memory.Offsets;
using static Iced.Intel.AssemblerRegisters;

namespace NightreignTool.Services;

public class SpEffectService(IMemoryService memoryService) : ISpEffectService
{
    private const int SpEffectEntrySize = 0x58;
    
    public void ApplySpEffect(nint chrIns, uint spEffectId)
    {
        if (chrIns != 0) memoryService.Game.Call(Functions.SetSpEffect, chrIns, spEffectId, 0);
    }

    public void RemoveSpEffect(nint chrIns, uint spEffectId)
    {
        if (chrIns != 0) memoryService.Game.Call(Functions.FindAndRemoveSpEffect, chrIns, spEffectId);
    }

    public bool HasSpEffect(nint chrIns, uint spEffectId) => EntryOf(memoryService, chrIns, spEffectId) != 0;

    /// <summary>An effect that the game's own table ends after a moment (animations renew it) stays on, in this game only. It is given and prolonged in one frame, on the game's
    /// thread, and only when it is not there yet: given again, the game frees its old entry, and what is written there then ends the game.</summary>
    public static bool Hold(IMemoryService memory, nint who, int effect)
    {
        if (who == 0) return false;
        if (EntryOf(memory, who, (uint)effect) is var there and not 0 && memory.Read<float>(there + (int)ChrIns.SpEffectEntry.TimeLeft) > HeldSeconds / 2) return true;
        var found = memory.Game.Room(8);
        return memory.Game.RunCode(Holds(Functions.SetSpEffect, who, effect, found)) && memory.Read<int>(found) == 1;
    }

    private const float HeldSeconds = 1_000_000;

    /// <summary>SetSpEffect(who, effect, 1), then its entry in his list gets another end. 1 in <paramref name="found"/>: done.</summary>
    public static byte[] Holds(nint give, nint who, int effect, nint found)
    {
        var c = new Assembler(64);
        Label next = c.CreateLabel(), isIt = c.CreateLabel(), end = c.CreateLabel();
        c.sub(rsp, 0x28);
        c.mov(rcx, (ulong)who);
        c.mov(edx, effect);
        c.mov(r8d, 1);
        c.mov(rax, (ulong)give);
        c.call(rax);
        c.mov(rax, (ulong)who);
        c.mov(rax, __qword_ptr[rax + ChrIns.SpecialEffect]);
        c.test(rax, rax);
        c.je(end);
        c.mov(rax, __qword_ptr[rax + (int)ChrIns.SpecialEffectOffsets.Head]);
        c.Label(ref next);
        c.test(rax, rax);
        c.je(end);
        c.cmp(__dword_ptr[rax + (int)ChrIns.SpEffectEntry.Id], effect);
        c.je(isIt);
        c.mov(rax, __qword_ptr[rax + (int)ChrIns.SpEffectEntry.Next]);
        c.jmp(next);
        c.Label(ref isIt);
        c.mov(__dword_ptr[rax + (int)ChrIns.SpEffectEntry.TimeLeft], BitConverter.SingleToInt32Bits(HeldSeconds));
        c.mov(rcx, (ulong)found);
        c.mov(__dword_ptr[rcx], 1);
        c.Label(ref end);
        c.add(rsp, 0x28);
        c.ret();
        using var stream = new MemoryStream();
        c.Assemble(new StreamCodeWriter(stream), 0);
        return stream.ToArray();
    }

    internal static nint EntryOf(IMemoryService memory, nint who, uint effect)
    {
        var current = memory.Read<nint>(memory.Read<nint>(who + ChrIns.SpecialEffect) + (int)ChrIns.SpecialEffectOffsets.Head);
        while (current != 0 && memory.Read<uint>(current + (int)ChrIns.SpEffectEntry.Id) != effect) current = memory.Read<nint>(current + (int)ChrIns.SpEffectEntry.Next);
        return current;
    }

    public List<SpEffectEntry> GetActiveSpEffectList(nint chrIns)
    {
        var spEffectList = new List<SpEffectEntry>();
        var specialEffect = memoryService.Read<nint>(chrIns + ChrIns.SpecialEffect);
        var current = memoryService.Read<nint>(specialEffect + (int) ChrIns.SpecialEffectOffsets.Head);
        
        while (current != 0)
        {
            var entry = new MemoryBlock(memoryService.ReadBytes(current, SpEffectEntrySize));
    
            int id = entry.Get<int>((int)ChrIns.SpEffectEntry.Id);
            float timeLeft = entry.Get<float>((int)ChrIns.SpEffectEntry.TimeLeft);
            float duration = entry.Get<float>((int)ChrIns.SpEffectEntry.Duration);
            nint paramData = entry.Get<nint>(0);
            nint next = entry.Get<nint>((int)ChrIns.SpEffectEntry.Next);
    
            ushort stateInfo = memoryService.Read<ushort>(paramData + (int)ChrIns.SpEffectParamData.StateInfo);
    
            spEffectList.Add(new SpEffectEntry(id, timeLeft, duration, stateInfo));
            current = next;
        }
        
        return spEffectList;
    }
}