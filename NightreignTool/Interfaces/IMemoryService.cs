using System;
using System.Diagnostics;
using NightreignTool.Memory;

namespace NightreignTool.Interfaces;

public interface IMemoryService
{
    bool IsAttached { get; }

    /// <summary>Grows with every game the tool attaches to: another number means another game.</summary>
    int Attachment => 0;

    Process? TargetProcess { get; }
    nint BaseAddress { get; }
    int ModuleMemorySize { get; }

    /// <summary>Why the tool is not attached although a game runs ("" when there is nothing to say).</summary>
    string AttachProblem { get; }

    /// <summary>The queue of calls that the game's own thread runs.</summary>
    GameThread Game { get; }

    string ReadString(nint addr, int maxLength = 32);
    byte[] ReadBytes(nint addr, int size);
    bool TryReadBytes(nint addr, Span<byte> into);
    T[] ReadArray<T>(nint addr, int count) where T : unmanaged;
    T Read<T>(nint addr) where T : unmanaged;
    nint FollowPointers(nint baseAddress, int[] offsets, bool readFinalPtr, bool derefBase = true);

    void Write<T>(nint addr, T value) where T : unmanaged;
    void Write(nint addr, bool value);
    void WriteString(nint addr, string value, int maxLength = 32);
    void WriteBytes(nint addr, byte[] val);

    /// <summary>Changes code: the game is stopped for that moment, so no thread ever sees half of it.</summary>
    void Patch(nint addr, byte[] code);

    void SetBitValue(nint addr, int flagMask, bool setValue);
    bool IsBitSet(nint addr, int flagMask);

    void AllocCodeCave();
    nint AllocateMem(uint size);
    void FreeMem(nint addr);

    /// <summary>Attach to this process only (tests, or the user picked one of several games); null: the first one.</summary>
    int? OnlyProcess { get; set; }

    void StartAutoAttach();
    void TryAttach();
    void Detach();
}
