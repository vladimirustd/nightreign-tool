using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using NightreignTool.Interfaces;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace NightreignTool.Memory;

/// <summary>
/// Runs engine functions on the game's own thread, once per frame, instead of on injected threads.
///
/// The in-game step (0xC3A900) calls 0x5182F0 every frame. Only the target of that call is changed: it goes to a stub that
/// works through a queue of calls and then jumps on to 0x5182F0. A call that faults is caught by the stub's own exception
/// handler, also inside a snippet (<see cref="RunCode"/>): it is reported as failed and the game goes on. Every call finds the stack
/// below it empty, as on a new thread. The stub stays harmless when the tool is gone (an empty queue).
/// </summary>
public sealed class GameThread(IMemoryService memory)
{
    private const int CallSite = 0xC3A9B4, CallTarget = 0x5182F0; // call rel32 inside the in-game step, game 1.3.3

    // layout inside the tool's block of memory in the game
    public const int Size = 0x18000;
    private const int CodeAt = 0x0, UnwindAt = 0x600, TableAt = 0x680, HeadAt = 0x700, RecordsAt = 0x800, ShellAt = 0x4000, ScratchAt = 0x8000;
    private const int SnippetUnwindAt = UnwindAt + 0x40, EmptyStack = 0x1000; // more than the longest snippet and what it calls first
    private const int Records = 64, RecordSize = 0x80, ShellSize = 0x4000, ScratchSize = Size - ScratchAt;
    private const uint Magic = 0x54424444; // "DDBT"

    // header fields
    private const int Head = 0x04, Tail = 0x08, Beat = 0x0C, SavedRsp = 0x10, FaultAddress = 0x18, FaultCode = 0x20;

    // record fields
    private const int State = 0x0, Fn = 0x8, Args = 0x10, Result = 0x50, ResultX = 0x58;
    private const int Pending = 1, Done = 3, Faulted = 4;

    private readonly object _lock = new();
    private nint _base;
    private uint _head;
    private int _scratch, _shell;

    public bool IsInstalled => _base != 0;
    public string LastError { get; private set; } = "";

    /// <summary>Counts up once per frame while a map is running.</summary>
    public uint Frame => _base == 0 ? 0 : memory.Read<uint>(_base + HeadAt + Beat);

    public bool Install(nint block)
    {
        var module = memory.BaseAddress;
        var site = module + CallSite;
        var bytes = memory.ReadBytes(site, 5);
        if (bytes[0] != 0xE8) return Fail("the in-game step does not hold the expected call");

        // the original call, or a stub that an earlier run of this tool left behind (it is simply passed over)
        var target = site + 5 + BitConverter.ToInt32(bytes, 1);
        if (target != module + CallTarget && memory.Read<uint>(target + HeadAt) != Magic)
            return Fail("another program already changed the in-game step");

        var code = Stub(block, module + CallTarget, out var end, out var handler);
        if (code.Length > UnwindAt) return Fail("the stub is too long");
        memory.WriteBytes(block, new byte[ShellAt]);
        memory.WriteBytes(block + CodeAt, code);
        memory.WriteBytes(block + UnwindAt, UnwindInfo(handler));
        // Windows asks a function's handler before it looks at how the function is left, so for the snippets, each with a stack of
        // its own, "no prologue, this handler" is enough
        memory.WriteBytes(block + SnippetUnwindAt, [1 | 1 << 3, 0, 0, 0, .. BitConverter.GetBytes((uint)handler)]);
        uint[] table = [0, (uint)end, UnwindAt, ShellAt, ShellAt + ShellSize, SnippetUnwindAt]; // RUNTIME_FUNCTION: begin, end, unwind info
        memory.WriteBytes(block + TableAt, MemoryMarshal.AsBytes<uint>(table).ToArray());
        memory.Write(block + HeadAt, Magic);

        var jump = new byte[4];
        BitConverter.TryWriteBytes(jump, (int)(block - (site + 5)));
        memory.Patch(site + 1, jump);
        _base = block;
        _head = 0;

        // from now on Windows finds the stub's handler when a called function faults; the first call registers it
        var add = NativeLibrary.GetExport(NativeLibrary.Load("ntdll.dll"), "RtlAddFunctionTable");
        Post(add, [block + TableAt, 2, block]);
        return true;
    }

    public void Uninstall()
    {
        if (_base == 0 || !memory.IsAttached) { _base = 0; return; }
        var site = memory.BaseAddress + CallSite;
        var jump = new byte[4];
        BitConverter.TryWriteBytes(jump, (int)(memory.BaseAddress + CallTarget - (site + 5)));
        memory.Patch(site + 1, jump);
        _base = 0; // the block stays: a frame may still be inside it
    }

    public void Forget() => _base = 0;

    #region Calls

    public readonly struct Arg(long bits)
    {
        public long Bits { get; } = bits;
        public static implicit operator Arg(nint v) => new(v);
        public static implicit operator Arg(int v) => new(v);
        public static implicit operator Arg(uint v) => new(v);
        public static implicit operator Arg(long v) => new(v);
        public static implicit operator Arg(bool v) => new(v ? 1 : 0);
        public static implicit operator Arg(float v) => new(BitConverter.SingleToInt32Bits(v));
    }

    /// <summary>Calls an engine function by its offset in the game's module.</summary>
    public bool CallRva(int rva, out long result, params Arg[] args) => Call(memory.BaseAddress + rva, out result, args);

    public bool CallRva(int rva, params Arg[] args) => Call(memory.BaseAddress + rva, out _, args);

    public bool Call(nint function, params Arg[] args) => Call(function, out _, args);

    public bool Call(nint function, out long result, params Arg[] args)
    {
        lock (_lock)
        {
            result = 0;
            if (_base == 0) return Fail("not attached");
            if (function == 0) return Fail("this game version lacks the function");
            if (IsFull) return Fail("the game is not in a map, or it is loading");
            var bits = new long[args.Length];
            for (var i = 0; i < args.Length; i++) bits[i] = args[i].Bits;
            return Wait(Post(function, bits), out result);
        }
    }

    /// <summary>Runs position-independent code (the base tool's snippets) on the game thread.</summary>
    public bool RunCode(byte[] code, int timeout = 700)
    {
        lock (_lock)
        {
            if (_base == 0) return Fail("not attached");
            if (code.Length > ShellSize) return Fail("the code is too long");
            if (IsFull) return Fail("the game is not in a map, or it is loading");
            if (_shell + code.Length > ShellSize) _shell = 0;
            var at = _base + ShellAt + _shell;
            _shell = (_shell + code.Length + 15) & ~15;
            memory.WriteBytes(at, code);
            return Wait(Post(at, []), out _, timeout);
        }
    }

    /// <summary>Room inside the game for the data of the next calls. Overwritten after some 60 KB, so only for calls at once.</summary>
    public nint Scratch(byte[] data)
    {
        lock (_lock)
        {
            var need = (data.Length + 31) & ~15;
            if (_scratch + need > ScratchSize) _scratch = 0;
            var at = _base + ScratchAt + _scratch;
            _scratch += need;
            memory.WriteBytes(at, data);
            return at;
        }
    }

    /// <summary>Empty room for what a call gives back. Not called Scratch: a lone number there is the data itself.</summary>
    public nint Room(int size) => Scratch(new byte[size]);
    public nint Scratch(string text) => Scratch(Encoding.Unicode.GetBytes(text + "\0"));

    public nint Scratch<T>(params ReadOnlySpan<T> values) where T : unmanaged => Scratch(MemoryMarshal.AsBytes(values).ToArray());

    /// <summary>Calls that were given up still lie in the queue until the game comes by. One more than fit would overwrite the oldest,
    /// and the game would run it twice.</summary>
    private bool IsFull => _head - memory.Read<uint>(_base + HeadAt + Tail) >= Records;

    private nint Post(nint function, ReadOnlySpan<long> args)
    {
        var record = _base + RecordsAt + (nint)(_head % Records) * RecordSize;
        Span<byte> r = stackalloc byte[0x60];
        r.Clear();
        MemoryMarshal.Write(r, Pending);
        MemoryMarshal.Write(r[Fn..], (long)function);
        for (var i = 0; i < Math.Min(args.Length, 8); i++) MemoryMarshal.Write(r[(Args + 8 * i)..], args[i]);
        memory.WriteBytes(record, r.ToArray());
        memory.Write(_base + HeadAt + Head, ++_head);
        return record;
    }

    private bool Wait(nint record, out long result, int timeout = 700)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            var state = memory.Read<int>(record + State);
            if (state == Done)
            {
                result = memory.Read<long>(record + Result);
                LastFloat = memory.Read<float>(record + ResultX);
                LastError = "";
                return true;
            }

            if (state == Faulted)
            {
                result = 0;
                var at = memory.Read<nint>(_base + HeadAt + FaultAddress) - memory.BaseAddress;
                return Fail($"the game refused the call (exception {memory.Read<uint>(_base + HeadAt + FaultCode):X8} at +{at:X})");
            }

            if (watch.ElapsedMilliseconds > timeout || !memory.IsAttached)
            {
                // never run it later, when nobody expects it any more: point it at the stub's plain ret
                if (state == Pending) memory.Write(record + Fn, _base + _ret);
                result = 0;
                return Fail("the game is not in a map, or it is loading");
            }

            if (watch.ElapsedMilliseconds < 3) Thread.SpinWait(200);
            else Thread.Sleep(1);
        }
    }

    /// <summary>What the last finished call left in xmm0.</summary>
    public float LastFloat { get; private set; }

    private bool Fail(string why)
    {
        LastError = why;
        return false;
    }

    #endregion

    #region Machine code

    private int _ret;

    private byte[] Stub(nint at, nint original, out ulong end, out ulong handler)
    {
        var c = new Assembler(64);
        Label loop = c.CreateLabel(), done = c.CreateLabel(), next = c.CreateLabel(), recovered = c.CreateLabel(),
            onFault = c.CreateLabel(), search = c.CreateLabel(), last = c.CreateLabel(), ret = c.CreateLabel();
        var head = (ulong)(at + HeadAt);

        // prologue; UnwindInfo() describes exactly these instructions
        c.push(rcx);
        c.push(rdx);
        c.push(rbx);
        c.push(rbp);
        c.push(rsi);
        c.push(rdi);
        c.push(r12);
        c.push(r13);
        c.push(r14);
        c.push(r15);
        c.sub(rsp, 0x78);

        c.mov(rbx, head);
        c.inc(__dword_ptr[rbx + Beat]);
        c.mov(esi, __dword_ptr[rbx + Tail]);

        c.Label(ref loop);
        c.cmp(esi, __dword_ptr[rbx + Head]);
        c.je(done);
        // The base tool's snippets ran on threads of their own and count on zeros where they leave an argument out.
        c.lea(rdi, __qword_ptr[rsp - EmptyStack]);
        c.xor(eax, eax);
        c.mov(ecx, EmptyStack / 8);
        c.rep.stosq();
        Record(c);
        c.mov(__qword_ptr[rbx + SavedRsp], rsp);
        c.mov(__dword_ptr[rdi + State], 2);
        for (var i = 4; i < 8; i++)
        {
            c.mov(rax, __qword_ptr[rdi + Args + 8 * i]);
            c.mov(__qword_ptr[rsp + 8 * i], rax);
        }

        c.mov(rcx, __qword_ptr[rdi + Args]);
        c.mov(rdx, __qword_ptr[rdi + Args + 8]);
        c.mov(r8, __qword_ptr[rdi + Args + 16]);
        c.mov(r9, __qword_ptr[rdi + Args + 24]);
        c.movq(xmm0, rcx); // the same bits for functions that take floats
        c.movq(xmm1, rdx);
        c.movq(xmm2, r8);
        c.movq(xmm3, r9);
        c.call(__qword_ptr[rdi + Fn]);
        c.mov(rbx, head);
        c.mov(esi, __dword_ptr[rbx + Tail]);
        Record(c);
        c.mov(__qword_ptr[rdi + Result], rax);
        c.movq(__qword_ptr[rdi + ResultX], xmm0);
        c.mov(__dword_ptr[rdi + State], Done);
        c.jmp(next);

        c.Label(ref recovered); // the exception handler continues here, with the stack as it was before the call
        c.mov(rbx, head);
        c.mov(esi, __dword_ptr[rbx + Tail]);
        Record(c);
        c.mov(__dword_ptr[rdi + State], Faulted);

        c.Label(ref next);
        c.inc(esi);
        c.mov(__dword_ptr[rbx + Tail], esi);
        c.jmp(loop);

        c.Label(ref done);
        c.add(rsp, 0x78);
        c.pop(r15);
        c.pop(r14);
        c.pop(r13);
        c.pop(r12);
        c.pop(rdi);
        c.pop(rsi);
        c.pop(rbp);
        c.pop(rbx);
        c.pop(rdx);
        c.pop(rcx);
        c.jmp((ulong)original);
        c.Label(ref last);
        c.nop();

        // EXCEPTION_DISPOSITION handler(record, frame, context, dispatcher)
        c.Label(ref onFault);
        c.test(__dword_ptr[rcx + 4], 0x66); // while unwinding: nothing to do
        c.jne(search);
        c.mov(rax, head);
        c.mov(r10d, __dword_ptr[rcx]);
        c.mov(__dword_ptr[rax + FaultCode], r10d);
        c.mov(r10, __qword_ptr[rcx + 0x10]);
        c.mov(__qword_ptr[rax + FaultAddress], r10);
        c.mov(r10, __qword_ptr[rax + SavedRsp]);
        c.mov(__qword_ptr[r8 + 0x98], r10); // CONTEXT.Rsp
        c.lea(r10, __qword_ptr[recovered]);
        c.mov(__qword_ptr[r8 + 0xF8], r10); // CONTEXT.Rip
        c.xor(eax, eax); // ExceptionContinueExecution
        c.ret();
        c.Label(ref search);
        c.mov(eax, 1); // ExceptionContinueSearch
        c.Label(ref ret);
        c.ret();

        using var stream = new MemoryStream();
        var result = c.Assemble(new StreamCodeWriter(stream), (ulong)at, BlockEncoderOptions.ReturnNewInstructionOffsets);
        end = result.GetLabelRIP(last) - (ulong)at;
        handler = result.GetLabelRIP(onFault) - (ulong)at;
        _ret = (int)(result.GetLabelRIP(ret) - (ulong)at);
        return stream.ToArray();

        static void Record(Assembler c) // rdi = the record of number esi
        {
            c.mov(ecx, esi);
            c.and(ecx, Records - 1);
            c.shl(ecx, 7);
            c.lea(rdi, __qword_ptr[rbx + rcx + (RecordsAt - HeadAt)]);
        }
    }

    /// <summary>UNWIND_INFO of the stub: its pushes, its stack room and its exception handler.</summary>
    private static byte[] UnwindInfo(ulong handler)
    {
        const byte allocSmall = 2, pushNonVolatile = 0;
        // (offset after the instruction, operation, info), last instruction first
        (byte at, byte op, byte info)[] codes =
        [
            (18, allocSmall, (0x78 - 8) / 8), (14, pushNonVolatile, 15), (12, pushNonVolatile, 14), (10, pushNonVolatile, 13), (8, pushNonVolatile, 12),
            (6, pushNonVolatile, 7), (5, pushNonVolatile, 6), (4, pushNonVolatile, 5), (3, pushNonVolatile, 3), (2, allocSmall, 0), (1, allocSmall, 0)
        ];
        var b = new List<byte> { 1 | 1 << 3, 18, (byte)codes.Length, 0 }; // version 1, UNW_FLAG_EHANDLER
        foreach (var (at, op, info) in codes)
        {
            b.Add(at);
            b.Add((byte)(op | info << 4));
        }

        if (codes.Length % 2 == 1) b.AddRange([0, 0]);
        b.AddRange(BitConverter.GetBytes((uint)handler));
        return b.ToArray();
    }

    #endregion
}
