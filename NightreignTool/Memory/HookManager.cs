using System;
using System.Collections.Generic;
using System.Linq;
using NightreignTool.Enums;
using NightreignTool.Interfaces;

namespace NightreignTool.Memory;

/// <summary>Jumps from the game's code into the tool's cave, and the way back.</summary>
public class HookManager
{
    private readonly IMemoryService _memoryService;
    private readonly object _gate = new(); // around both lists: the player's creature and its strength are set beside the window's thread
    private readonly Dictionary<nint, (nint Origin, byte[] Original)> _hooks = new();

    public HookManager(IMemoryService memoryService, IStateService stateService)
    {
        _memoryService = memoryService;
        stateService.Subscribe(State.Detached, ClearHooks);
    }

    public bool IsHookInstalled(nint key)
    {
        lock (_gate) return _hooks.ContainsKey(key);
    }

    public string LastError { get; private set; } = "";

    /// <summary>Puts the jump only where the game still holds the code it is meant for; a jump that an earlier run of the tool
    /// left there counts as the original.</summary>
    public bool InstallHook(nint codeLoc, nint origin, byte[] originalBytes)
    {
        lock (_gate)
        {
            if (_hooks.ContainsKey(codeLoc)) return true;
            var now = _memoryService.ReadBytes(origin, originalBytes.Length);
            if (!now.AsSpan().SequenceEqual(originalBytes) && now[0] != 0xE9) return Refuse(origin);

            var jump = new byte[originalBytes.Length];
            Array.Fill(jump, (byte)0x90);
            jump[0] = 0xE9;
            BitConverter.TryWriteBytes(jump.AsSpan(1), (int)(codeLoc - (origin + 5)));
            _memoryService.Patch(origin, jump);
            _hooks[codeLoc] = (origin, originalBytes);
            return true;
        }
    }

    public void UninstallHook(nint key)
    {
        lock (_gate)
            if (_hooks.Remove(key, out var hook)) _memoryService.Patch(hook.Origin, hook.Original);
    }

    private readonly Dictionary<nint, byte[]> _code = new();

    /// <summary>Changes a few bytes of the game's code and back. <paramref name="original"/>: what must be there; anything else
    /// means another game version or another program, and nothing is written.</summary>
    public bool SetCode(nint at, byte[] changed, byte[] original, bool on)
    {
        if (at == 0 || at == _memoryService.BaseAddress) return Refuse(at);
        lock (_gate)
        {
            var now = _memoryService.ReadBytes(at, original.Length);
            var want = on ? changed : original;
            if (!now.AsSpan().SequenceEqual(want))
            {
                if (!now.AsSpan().SequenceEqual(on ? original : changed)) return Refuse(at);
                _memoryService.Patch(at, want);
            }

            if (on) _code[at] = original;
            else _code.Remove(at);
            return true;
        }
    }

    private bool Refuse(nint at)
    {
        LastError = $"the game's code at +{at - _memoryService.BaseAddress:X} is not what this function was made for";
        return false;
    }

    public void ClearHooks()
    {
        lock (_gate)
        {
            _hooks.Clear();
            _code.Clear();
        }
    }

    public void UninstallAllHooks()
    {
        lock (_gate)
        {
            foreach (var key in _hooks.Keys.ToList()) UninstallHook(key);
            foreach (var (at, original) in _code) _memoryService.Patch(at, original);
            _code.Clear();
        }
    }
}
