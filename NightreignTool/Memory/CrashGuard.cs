using System.IO;
using NightreignTool.Interfaces;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace NightreignTool.Memory;

/// <summary>
/// Some bosses that mods bring into the game have animations that
/// twist a bone which their skeleton does not have. When such a twist begins, the game follows that bone's parents without asking whether
/// it is there: what it reads behind the table may lead round in circles for ever, and the game goes down. The guard asks first
/// and leaves such a twist out. Nothing else changes, and every frame after that the game skips it by itself.
/// </summary>
public sealed class CrashGuard(IMemoryService memory, HookManager hooks)
{
    // hkbTwistModifier, when it is switched on (0x161DA90, game 1.3.3); rbx: the modifier, rsi: the skeleton, edi: the bone
    private const int Site = 0x161DB0C, Leave = 0x161DB66, Bones = 0x84, Parents = 0x20, Count = 0x28;
    private static readonly byte[] Original = [0x48, 0x8B, 0x46, 0x20, 0x0F, 0xBF, 0x3C, 0x78]; // mov rax,[rsi+20]; movsx edi,word ptr [rax+rdi*2]

    private nint Code => CodeCaveOffsets.Base == 0 ? 0 : CodeCaveOffsets.Base + CodeCaveOffsets.CrashGuardCode;

    private volatile bool _isOn; // asked beside the window's thread too, where the list of hooks must not be read

    public bool IsOn => _isOn;

    /// <returns>False: the game's code is not what the guard was made for.</returns>
    public bool Set(bool on)
    {
        if (Code == 0) return false;
        if (on == _isOn) return true;
        if (!on)
        {
            hooks.UninstallHook(Code);
            _isOn = false;
            return true;
        }

        var module = memory.BaseAddress;
        memory.WriteBytes(Code, Guard(Code, module + Site + Original.Length, module + Leave));
        return _isOn = hooks.InstallHook(Code, module + Site, Original);
    }

    /// <summary>The game is gone, and the guard with it.</summary>
    public void Forget() => _isOn = false;

    /// <param name="goOn">Behind the two instructions the jump has taken the place of.</param>
    /// <param name="leave">Where the function goes when a bone has no parent.</param>
    public static byte[] Guard(nint at, nint goOn, nint leave)
    {
        var c = new Assembler(64);
        var isNotThere = c.CreateLabel();
        c.cmp(edi, __dword_ptr[rsi + Count]);
        c.jae(isNotThere); // without a sign, so a negative one is not there either
        c.mov(rax, __qword_ptr[rsi + Parents]);
        c.movsx(edi, __word_ptr[rax + rdi * 2]);
        c.jmp((ulong)goOn);
        c.Label(ref isNotThere);
        c.mov(__dword_ptr[rbx + Bones], -1); // both ends of the twist: from now on there is nothing to twist
        c.jmp((ulong)leave);
        using var stream = new MemoryStream();
        c.Assemble(new StreamCodeWriter(stream), (ulong)at);
        return stream.ToArray();
    }
}
