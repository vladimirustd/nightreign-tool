using NightreignTool.Enums;
using NightreignTool.Interfaces;
using NightreignTool.Memory;
using NightreignTool.Utilities;
using static NightreignTool.Memory.Offsets;

namespace NightreignTool.Services;

/// <summary>Scales what the player's own hits do to enemies, and what he and those on his side take. A hit of anybody else on an enemy stays as
/// it is: at the place of the damage the game holds the attacker in r15 when he is a player, and whoever he is at [rbp+0x50]; at the place
/// of the poise the attacking player in r14.</summary>
public class DamageService(IMemoryService memoryService, HookManager hookManager) : IDamageService
{
    private nint _body;

    public void SetBody(nint who)
    {
        _body = who;
        if (CodeCaveOffsets.Base != 0) memoryService.Write(CodeCaveOffsets.Base + CodeCaveOffsets.DamageBody, who);
    }

    public void SetOutgoingMultiplier(float value) =>
        memoryService.Write(CodeCaveOffsets.Base + CodeCaveOffsets.DamageOutFactor, value);

    public void SetIncomingMultiplier(float value) =>
        memoryService.Write(CodeCaveOffsets.Base + CodeCaveOffsets.DamageInFactor, value);

    public void ToggleDamageMultiplier(bool isEnabled, float outgoing, float incoming)
    {
        var code = CodeCaveOffsets.Base + CodeCaveOffsets.DamageMultCode;
        if (isEnabled)
        {
            var hookLoc = Hooks.DamageApply;
            if (hookLoc == memoryService.BaseAddress) return;


            var outFactor = CodeCaveOffsets.Base + CodeCaveOffsets.DamageOutFactor;
            var inFactor = CodeCaveOffsets.Base + CodeCaveOffsets.DamageInFactor;
            var body = CodeCaveOffsets.Base + CodeCaveOffsets.DamageBody;

            memoryService.Write(outFactor, outgoing);
            memoryService.Write(inFactor, incoming);
            memoryService.Write(body, _body);

            var bytes = AsmLoader.GetAsmBytes(AsmScript.DamageMultiplier);
            AsmHelper.WriteAbsoluteAddresses(bytes, [(WorldChrMan.Base, 0x20 + 2)]);
            AsmHelper.WriteImmediateDwords(bytes, [(WorldChrMan.PlayerIns, 0x32 + 3)]);
            AsmHelper.WriteRelativeOffsets(bytes, [
                (code + 0x7A, body, 7, 0x7A + 3),
                (code + 0x8C, outFactor, 8, 0x8C + 4),
                (code + 0x96, inFactor, 8, 0x96 + 4),
                (code + 0xCF, hookLoc + 0x7, 5, 0xCF + 1)
            ]);
            memoryService.WriteBytes(code, bytes);
            hookManager.InstallHook(code, hookLoc, OriginalBytesByPatch.DamageApply.GetOriginal());
        }
        else
        {
            hookManager.UninstallHook(code);
        }
    }


    public void SetPoiseOutgoingMultiplier(float value) =>
        memoryService.Write(CodeCaveOffsets.Base + CodeCaveOffsets.PoiseOutFactor, value);

    public void SetPoiseIncomingMultiplier(float value) =>
        memoryService.Write(CodeCaveOffsets.Base + CodeCaveOffsets.PoiseInFactor, value);

    public void TogglePoiseDamageMultiplier(bool isEnabled, float outgoing, float incoming)
    {
        var code = CodeCaveOffsets.Base + CodeCaveOffsets.PoiseMultCode;
        if (isEnabled)
        {
            var hookLoc = Hooks.PoiseDamageApply;
            if (hookLoc == memoryService.BaseAddress) return;

            var outFactor = CodeCaveOffsets.Base + CodeCaveOffsets.PoiseOutFactor;
            var inFactor = CodeCaveOffsets.Base + CodeCaveOffsets.PoiseInFactor;
            memoryService.Write(outFactor, outgoing);
            memoryService.Write(inFactor, incoming);

            var bytes = AsmLoader.GetAsmBytes(AsmScript.PoiseMultiplier);
            AsmHelper.WriteAbsoluteAddresses(bytes, [(WorldChrMan.Base, 0x07 + 2)]);
            AsmHelper.WriteImmediateDwords(bytes, [(WorldChrMan.PlayerIns, 0x19 + 3)]);
            AsmHelper.WriteRelativeOffsets(bytes, [
                (code + 0x69, outFactor, 8, 0x69 + 4),
                (code + 0x73, inFactor, 8, 0x73 + 4),
                (code + 0x7D, hookLoc + 0x5, 5, 0x7D + 1)
            ]);
            memoryService.WriteBytes(code, bytes);
            hookManager.InstallHook(code, hookLoc, OriginalBytesByPatch.PoiseDamageApply.GetOriginal());
        }
        else
        {
            hookManager.UninstallHook(code);
        }
    }
}