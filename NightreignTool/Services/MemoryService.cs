using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using NightreignTool.Interfaces;
using NightreignTool.Memory;

namespace NightreignTool.Services;

public sealed unsafe class MemoryService : IMemoryService, IDisposable
{
    private const string ProcessName = "nightreign";
    private const int AttachInterval = 1500, HookCaveSize = 0x8000;

    private Timer? _timer;
    private nint _handle;
    private readonly object _attachLock = new();

    public MemoryService() => Game = new GameThread(this);

    public bool IsAttached { get; private set; }
    public int Attachment { get; private set; }
    public Process? TargetProcess { get; private set; }
    public nint BaseAddress { get; private set; }
    public int ModuleMemorySize { get; private set; }
    public string AttachProblem { get; private set; } = "";
    public GameThread Game { get; }
    public int? OnlyProcess { get; set; }

    #region Reading and writing

    public bool TryReadBytes(nint addr, Span<byte> into)
    {
        if (_handle == 0 || addr is >= 0 and < 0x10000) return false;
        fixed (byte* p = into)
            return Kernel32.ReadProcessMemory(_handle, addr, p, into.Length, out var read) && read == into.Length;
    }

    public byte[] ReadBytes(nint addr, int size)
    {
        var bytes = new byte[Math.Max(0, size)];
        TryReadBytes(addr, bytes);
        return bytes;
    }

    public T Read<T>(nint addr) where T : unmanaged
    {
        T value = default;
        TryReadBytes(addr, new Span<byte>(&value, sizeof(T)));
        return value;
    }

    public T[] ReadArray<T>(nint addr, int count) where T : unmanaged
    {
        var values = new T[Math.Max(0, count)];
        TryReadBytes(addr, MemoryMarshal.AsBytes(values.AsSpan()));
        return values;
    }

    public string ReadString(nint addr, int maxLength = 32)
    {
        var bytes = ReadBytes(addr, maxLength * 2);
        var end = 0;
        while (end + 1 < bytes.Length && (bytes[end] | bytes[end + 1]) != 0) end += 2;
        return Encoding.Unicode.GetString(bytes, 0, end);
    }

    public nint FollowPointers(nint baseAddress, int[] offsets, bool readFinalPtr, bool derefBase = true)
    {
        var at = derefBase ? Read<nint>(baseAddress) : baseAddress;
        for (var i = 0; i < offsets.Length - 1; i++)
        {
            if (at == 0) return 0;
            at = Read<nint>(at + offsets[i]);
        }

        if (at == 0) return 0;
        at += offsets[^1];
        return readFinalPtr ? Read<nint>(at) : at;
    }

    public void WriteBytes(nint addr, byte[] val)
    {
        // an address that small, or inside the module's header, comes from a pointer that was not there
        if (_handle == 0 || addr is >= 0 and < 0x10000 || (addr >= BaseAddress && addr < BaseAddress + 0x1000)) return;
        fixed (byte* p = val) Kernel32.WriteProcessMemory(_handle, addr, p, val.Length, out _);
    }

    public void Write<T>(nint addr, T value) where T : unmanaged =>
        WriteBytes(addr, new Span<byte>(&value, sizeof(T)).ToArray());

    public void Write(nint addr, bool value) => Write(addr, value ? (byte)1 : (byte)0);

    public void WriteString(nint addr, string value, int maxLength = 32)
    {
        var bytes = new byte[maxLength];
        var text = Encoding.Unicode.GetBytes(value);
        Array.Copy(text, bytes, Math.Min(text.Length, maxLength - 2));
        WriteBytes(addr, bytes);
    }

    public void Patch(nint addr, byte[] code)
    {
        if (_handle == 0) return;
        Kernel32.NtSuspendProcess(_handle);
        try
        {
            WriteBytes(addr, code);
            Kernel32.FlushInstructionCache(_handle, addr, code.Length);
        }
        finally
        {
            Kernel32.NtResumeProcess(_handle);
        }
    }

    public void SetBitValue(nint addr, int flagMask, bool setValue)
    {
        var current = Read<byte>(addr);
        Write(addr, (byte)(setValue ? current | flagMask : current & ~flagMask));
    }

    public bool IsBitSet(nint addr, int flagMask) => (Read<byte>(addr) & flagMask) != 0;

    #endregion

    #region Memory of the tool inside the game

    /// <summary>One block near the module, so 32-bit jumps reach it: the hooks' cave, then the game thread's queue.</summary>
    public void AllocCodeCave()
    {
        for (var at = BaseAddress - 0x30000; at > BaseAddress - 0x70000000; at -= 0x10000)
        {
            var block = Kernel32.VirtualAllocEx(_handle, at, HookCaveSize + GameThread.Size);
            if (block == 0) continue;
            CodeCaveOffsets.Base = block;
            Game.Install(block + HookCaveSize);
            return;
        }
    }

    public nint AllocateMem(uint size) => Kernel32.VirtualAllocEx(_handle, 0, (nint)size);
    public void FreeMem(nint addr) => Kernel32.VirtualFreeEx(_handle, addr, 0, 0x8000);

    #endregion

    #region Attaching

    public void StartAutoAttach()
    {
        TryAttach();
        _timer = new Timer(_ => TryAttach(), null, AttachInterval, AttachInterval);
    }

    public void TryAttach()
    {
        lock (_attachLock)
        {
            if (_handle != 0)
            {
                if (TargetProcess is { HasExited: false }) return;
                Detach();
                return; // the next one with the next look: until then everybody has heard that this one is gone
            }

            Process? game = null;
            foreach (var p in Process.GetProcessesByName(ProcessName))
            {
                if (game == null && (OnlyProcess == null || OnlyProcess == p.Id)) game = p;
                else p.Dispose();
            }

            if (game == null)
            {
                AttachProblem = "";
                return;
            }

            try
            {
                if (AntiCheatRuns())
                {
                    AttachProblem = "Easy Anti-Cheat is running: this is not a modded game, the tool stays off";
                    return;
                }

                var module = game.MainModule;
                if (module == null) return;
                _handle = Kernel32.OpenProcess(Kernel32.GameAccess, false, game.Id);
                if (_handle == 0)
                {
                    AttachProblem = $"Windows refused access to the game (error {Marshal.GetLastPInvokeError()})";
                    return;
                }

                TargetProcess = game;
                BaseAddress = module.BaseAddress;
                ModuleMemorySize = module.ModuleMemorySize;
                AttachProblem = "";
                Attachment++;
                IsAttached = true;
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                AttachProblem = e.Message; // the game is just starting or ending
            }
        }
    }

    /// <summary>The tool is for modded games. With the anti-cheat running, the game is the official one: hands off.</summary>
    private static bool AntiCheatRuns() =>
        Process.GetProcessesByName("EasyAntiCheat_EOS").Length > 0 || Process.GetProcessesByName("start_protected_game").Length > 0;

    public void Detach()
    {
        lock (_attachLock)
        {
            IsAttached = false;
            Game.Forget();
            if (_handle != 0) Kernel32.CloseHandle(_handle);
            _handle = 0;
            TargetProcess?.Dispose();
            TargetProcess = null;
            CodeCaveOffsets.Base = 0;
        }
    }

    public void Dispose()
    {
        _timer?.Dispose();
        Detach();
    }

    #endregion
}
