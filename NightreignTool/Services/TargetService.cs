using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using NightreignTool.Enums;
using NightreignTool.Interfaces;
using NightreignTool.Memory;
using NightreignTool.Models;
using NightreignTool.Utilities;
using static NightreignTool.Memory.Offsets;

namespace NightreignTool.Services
{
    public class TargetService(
        IMemoryService memoryService,
        HookManager hookManager,
        IPlayerService playerService,
        IChrInsService chrInsService)
        : ITargetService
    {
        public void ToggleTargetHook(bool isEnabled)
        {
            var code = CodeCaveOffsets.Base + CodeCaveOffsets.SaveTargetPtrCode;
            if (isEnabled)
            {
                var hook = Hooks.LockedTargetPtr;
                var savedPtr = CodeCaveOffsets.Base + CodeCaveOffsets.TargetPtr;
                var bytes = AsmLoader.GetAsmBytes(AsmScript.LockedTarget);
                AsmHelper.WriteRelativeOffsets(bytes, [
                    (code + 0x7, savedPtr, 7, 0x7 + 3),
                    (code + 0xE, hook + 0x7, 5, 0xE + 1)
                ]);
                memoryService.WriteBytes(code, bytes);
                hookManager.InstallHook(code, hook,
                    [0x48, 0x8B, 0x8F, 0x90, 0x00, 0x00, 0x00]);
            }
            else
            {
                hookManager.UninstallHook(code);
            }
        }

        public nint GetTargetChrIns() =>
            memoryService.Read<nint>(CodeCaveOffsets.Base + CodeCaveOffsets.TargetPtr);

        /// <summary>Takes the lead of an enemy whom another player's game moves; else he would take the change back.</summary>
        public Action<nint>? Lead { get; set; }

        private nint Led()
        {
            var target = GetTargetChrIns();
            if (target != 0) Lead?.Invoke(target);
            return target;
        }

        // what was changed on everybody the player has locked on to, and the way back; the handle tells one from the next one at its place
        private readonly Dictionary<(nint Who, string What), (long Handle, Action Back)> _changed = new();

        /// <summary>The target, about to be changed: what it was like is remembered the first time.</summary>
        private nint Changed<T>(string what, Func<nint, T> read, Action<nint, T> write)
        {
            var who = Led();
            if (who == 0) return 0;
            var handle = chrInsService.GetHandleByChrIns(who);
            if (_changed.TryGetValue((who, what), out var known) && known.Handle == handle) return who;
            var was = read(who);
            _changed[(who, what)] = (handle, () => write(who, was));
            return who;
        }

        /// <summary>The target is somebody whom this tool has changed.</summary>
        public bool IsChanged()
        {
            var who = GetTargetChrIns();
            return who != 0 && _changed.Any(c => c.Key.Who == who && c.Value.Handle == chrInsService.GetHandleByChrIns(who));
        }

        /// <summary>Everybody who was a target is again as it was.</summary>
        public void ReleaseAll()
        {
            if (_changed.Count == 0) return;
            var near = chrInsService.GetNearbyChrInsEntries().Select(e => e.ChrIns).ToHashSet();
            foreach (var ((who, _), (handle, back)) in _changed.ToList())
            {
                if (!near.Contains(who) || chrInsService.GetHandleByChrIns(who) != handle) continue;
                Lead?.Invoke(who);
                back();
            }

            _changed.Clear();
        }

        /// <summary>Another map: nobody of them is there any more.</summary>
        public void Forget() => _changed.Clear();

        private nint ActOf(nint who) => memoryService.FollowPointers(who, [..ChrIns.AiThink], true, false) + ChrIns.AiThinkOffsets.ForceAct;
        private byte ReadAct(nint who) => memoryService.Read<byte>(ActOf(who));
        private void WriteAct(nint who, byte act) => memoryService.Write(ActOf(who), act);

        /// <summary>Others are in the run.</summary>
        public Func<bool> IsShared { get; set; } = () => false;

        private const int LookAgain = 400, LooksAgain = 10; // milliseconds, times: until the one who decides has given him to this game

        public void SetHp(int health)
        {
            var who = Led();
            var before = chrInsService.GetCurrentHp(who);
            chrInsService.SetHp(who, health);
            if (who == 0 || !IsShared() || health >= before) return;
            var handle = chrInsService.GetHandleByChrIns(who);
            _ = Task.Run(async () =>
            {
                // the player who led him may have sent his old health just then
                for (var i = 0; i < LooksAgain; i++)
                {
                    await Task.Delay(LookAgain);
                    if (chrInsService.GetHandleByChrIns(who) != handle || chrInsService.GetCurrentHp(who) is var now && (now <= health || now > before)) continue; // more than before: he has healed himself
                    Lead?.Invoke(who);
                    chrInsService.SetHp(who, health);
                }
            });
        }

        public int GetCurrentHp() => chrInsService.GetCurrentHp(GetTargetChrIns());
        public int GetMaxHp() => chrInsService.GetMaxHp(GetTargetChrIns());
        public float GetCurrentPoise() => chrInsService.GetCurrentPoise(GetTargetChrIns());
        public float GetMaxPoise() => chrInsService.GetMaxPoise(GetTargetChrIns());
        public float GetPoiseTimer() => chrInsService.GetPoiseTimer(GetTargetChrIns());
        public Vector3 GetLocalCoords() => chrInsService.GetLocalCoords(GetTargetChrIns());
        public float GetSpeed() => chrInsService.GetSpeed(GetTargetChrIns());
        public void SetSpeed(float speed) => chrInsService.SetSpeed(Changed("speed", chrInsService.GetSpeed, chrInsService.SetSpeed), speed);

        public void ToggleTargetAi(bool isDisableTargetAiEnabled) =>
            chrInsService.ToggleTargetAi(Changed("ai", chrInsService.IsAiDisabled, chrInsService.ToggleTargetAi), isDisableTargetAiEnabled);

        public bool IsAiDisabled() => chrInsService.IsAiDisabled(GetTargetChrIns());

        public void ToggleNoAttack(bool isNoAttackEnabled) =>
            chrInsService.ToggleNoAttack(Changed("attack", chrInsService.IsNoAttackEnabled, chrInsService.ToggleNoAttack), isNoAttackEnabled);

        public bool IsNoAttackEnabled() => chrInsService.IsNoAttackEnabled(GetTargetChrIns());

        public void ToggleNoMove(bool isNoMoveEnabled) =>
            chrInsService.ToggleNoMove(Changed("move", chrInsService.IsNoMoveEnabled, chrInsService.ToggleNoMove), isNoMoveEnabled);

        public bool IsNoMoveEnabled() => chrInsService.IsNoMoveEnabled(GetTargetChrIns());

        public void ForceAct(int act)
        {
            Changed("act", ReadAct, WriteAct);
            memoryService.Write(GetAiThinkPtr() + ChrIns.AiThinkOffsets.ForceAct, (byte)act);
        }

        public int GetLastAct() =>
            memoryService.Read<byte>(GetAiThinkPtr() + ChrIns.AiThinkOffsets.LastAct);

        public int GetForceAct() =>
            memoryService.Read<byte>(GetAiThinkPtr() + ChrIns.AiThinkOffsets.ForceAct);

        public void ToggleRepeatAct(bool isRepeatActEnabled)
        {
            Changed("act", ReadAct, WriteAct);
            var ptr = GetAiThinkPtr() + ChrIns.AiThinkOffsets.ForceAct;
            memoryService.Write(ptr, isRepeatActEnabled ? memoryService.Read<byte>(ptr + 1) : (byte)0);
        }

        public bool IsTargetRepeating() =>
            memoryService.Read<byte>(GetAiThinkPtr() + ChrIns.AiThinkOffsets.ForceAct) != 0;

        public int GetCurrentAnimation() => chrInsService.GetCurrentAnimation(GetTargetChrIns());

        public void ToggleTargetingView(bool isTargetingViewEnabled) =>
            chrInsService.ToggleTargetView(GetTargetChrIns(), isTargetingViewEnabled);

        public bool IsTargetViewEnabled() => chrInsService.IsTargetViewEnabled(GetTargetChrIns());

        public void ToggleTargetNoDamage(bool isNoDamageEnabled) =>
            chrInsService.ToggleNoDamage(Changed("damage", chrInsService.IsNoDamageEnabled, chrInsService.ToggleNoDamage), isNoDamageEnabled);

        public bool IsNoDamageEnabled() => chrInsService.IsNoDamageEnabled(GetTargetChrIns());

        public void ToggleNoStagger(bool isEnabled)
        {
            var code = CodeCaveOffsets.Base + CodeCaveOffsets.TargetNoStagger;
            if (isEnabled)
            {
                var hookLoc = Hooks.TargetNoStagger;
                var lockedTarget = CodeCaveOffsets.Base + CodeCaveOffsets.TargetPtr;
                var bytes = AsmLoader.GetAsmBytes(AsmScript.TargetNoStagger);
                AsmHelper.WriteRelativeOffsets(bytes, [
                    (code + 0x5, lockedTarget, 7, 0x5 + 3),
                    (code + 0x17, hookLoc + 8, 5, 0x17 + 1)
                ]);
                memoryService.WriteBytes(code, bytes);
                hookManager.InstallHook(code, hookLoc,
                    [0x48, 0x8B, 0x41, 0x08, 0x83, 0x48, 0x30, 0x08]);
            }
            else
            {
                hookManager.UninstallHook(code);
            }
        }

        public void ToggleDisableAllExceptTarget(bool isEnabled)
        {
            var code = CodeCaveOffsets.Base + CodeCaveOffsets.DisableAllExceptTarget;
            if (isEnabled)
            {
                var lockedTargetPtr = CodeCaveOffsets.Base + CodeCaveOffsets.TargetPtr;
                var hookLoc = Hooks.ShouldUpdateAi;
                var bytes = AsmLoader.GetAsmBytes(AsmScript.DisableAllExceptTarget);

                AsmHelper.WriteRelativeOffsets(bytes, [
                    (code + 0x5, lockedTargetPtr, 7, 0x5 + 3),
                    (code + 0x14, hookLoc + 0x5, 5, 0x14 + 1)
                ]);

                memoryService.WriteBytes(code, bytes);
                hookManager.InstallHook(code, hookLoc, [0x48, 0x89, 0x5C, 0x24, 0x08]);
            }
            else
            {
                hookManager.UninstallHook(code);
            }
        }

        public int GetNpcThinkParamId() => chrInsService.GetNpcThinkParamId(GetTargetChrIns());
        public int GetNpcChrId() => chrInsService.GetChrId(GetTargetChrIns());
        public uint GetNpcParamId() => chrInsService.GetNpcParamId(GetTargetChrIns());

        public void ToggleLockHp(bool isLockHpEnabled)
        {
            var code = CodeCaveOffsets.Base + CodeCaveOffsets.EntityLockHp;
            if (isLockHpEnabled)
            {
                var hook = Hooks.EntityLockHp;
                var codeBytes = AsmLoader.GetAsmBytes(AsmScript.EntityLockHp);
                var target = CodeCaveOffsets.Base + CodeCaveOffsets.TargetPtr;
                AsmHelper.WriteRelativeOffsets(codeBytes, [
                    (code + 5, target, 7, 5 + 3),
                    (code + 0x24, hook + 6, 5, 0x24 + 1)
                ]);
                memoryService.WriteBytes(code, codeBytes);
                hookManager.InstallHook(code, hook, new byte[]
                    { 0x89, 0x81, 0x40, 0x01, 0x00, 0x00 });
            }
            else
            {
                hookManager.UninstallHook(code);
            }
        }

        public ResistanceData GetAllResistances() => chrInsService.GetAllResistances(GetTargetChrIns());

        public bool[] GetImmunities() => chrInsService.GetImmunities(GetTargetChrIns());
        public float[] GetDefenses() => chrInsService.GetDefenses(GetTargetChrIns());
        public float GetDist() => chrInsService.GetDistBetweenChrs(playerService.GetPlayerIns(), GetTargetChrIns());
        public uint GetEntityId() => chrInsService.GetEntityId(GetTargetChrIns());


        public nint GetAiThinkPtr() =>
            memoryService.FollowPointers(CodeCaveOffsets.Base + CodeCaveOffsets.TargetPtr,
                [..ChrIns.AiThink], true);

        public void SetDrawCritView(bool enabled) => chrInsService.SetDrawCritView(GetTargetChrIns(), enabled);

        public void SetDrawBackstabView(bool enabled) => chrInsService.SetDrawBackstabView(GetTargetChrIns(), enabled);
        
        public void SetDrawNavigationPath(bool enabled) => chrInsService.SetDrawNavigationPath(GetTargetChrIns(), enabled);
        public void SetDrawSkeleton(bool enabled) => chrInsService.SetDrawSkeleton(GetTargetChrIns(), enabled);

        public bool IsDrawCritViewEnabled() => chrInsService.IsDrawCritViewEnabled(GetTargetChrIns());
        public bool IsDrawBackstabViewEnabled() => chrInsService.IsDrawBackstabViewEnabled(GetTargetChrIns());
        public bool IsDrawNavigationPathEnabled() => chrInsService.IsDrawNavigationPathEnabled(GetTargetChrIns());
        public bool IsDrawSkeletonEnabled() => chrInsService.IsDrawSkeletonEnabled(GetTargetChrIns());
    }
}