// 

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using NightreignTool.Enums;
using NightreignTool.GameData;
using NightreignTool.Interfaces;
using NightreignTool.Memory;
using NightreignTool.Models;
using NightreignTool.Utilities;
using NightreignTool.ViewModels;
using static NightreignTool.Memory.Offsets;

namespace NightreignTool.Services;

public class ChrInsService(IMemoryService memoryService) : IChrInsService
{
    public const int ChrInsEntrySize = 0x8;
    public const int ResistBlockSize = 0x48;

    #region Public Methods

    public List<ChrInsEntry> GetNearbyChrInsEntries()
    {
        var worldChrMan = memoryService.Read<nint>(WorldChrMan.Base);
        nint begin = memoryService.Read<nint>(worldChrMan + WorldChrMan.ChrInsByUpdatePrioBegin);
        nint end = memoryService.Read<nint>(worldChrMan + WorldChrMan.ChrInsByUpdatePrioEnd);

        var count = (end - begin) / ChrInsEntrySize;

        byte[] buffer = memoryService.ReadBytes(begin, (int)(count * ChrInsEntrySize));
        var entries = new List<ChrInsEntry>();
        for (int i = 0; i < count; i++)
        {
            var entry = new ChrInsEntry(MemoryMarshal.Read<nint>(buffer.AsSpan(i * ChrInsEntrySize)));

            var blockId = memoryService.Read<uint>(entry.ChrIns + ChrIns.BlockId);
            if (blockId == 0xFFFFFFFF)
                continue;

            entries.Add(entry);
        }

        return entries;
    }

    public int GetChrId(nint chrIns) =>
        memoryService.Read<int>(chrIns + ChrIns.ChrId);

    public uint GetNpcParamId(nint chrIns) =>
        memoryService.Read<uint>(chrIns + ChrIns.NpcParamId);

    public long GetHandleByChrIns(nint chrIns) =>
        memoryService.Read<long>(chrIns + ChrIns.Handle);

    public int GetChrInstanceId(nint chrIns)
    {
        var instanceIdPtr =
            memoryService.FollowPointers(GetChrDataPtr(chrIns), ChrIns.InstanceId, false, false);
        return memoryService.Read<int>(instanceIdPtr);
    }

    public void SetSelected(nint chrIns, bool isSelected) =>
        memoryService.SetBitValue(GetChrInsFlagsPtr(chrIns), (int)ChrIns.ChrInsFlags.SelectedEntity,
            isSelected);

    public Position GetChrInsMapCoords(nint chrIns, uint? referenceMap = null)
    {
        var blockId = referenceMap ??
                      memoryService.Read<uint>(chrIns + ChrIns.BlockId);

        var localPos = GetLocalCoords(chrIns);
        var mapCoords = ToMapCoords(localPos, blockId) ?? default;

        return new Position(blockId, mapCoords, 0);
    }

    public Vector3 GetLocalCoords(nint chrIns) =>
        memoryService.Read<Vector3>(GetChrPhysicsPtr(chrIns) + (int)ChrIns.ChrPhysicsOffsets.Coords);

    public void ToggleTargetAi(nint chrIns, bool isDisableTargetAiEnabled) =>
        memoryService.SetBitValue(GetChrCtrlFlagsPtr(chrIns) + ChrIns.DisableAi.Offset,
            ChrIns.DisableAi.Bit,
            isDisableTargetAiEnabled);

    public bool IsAiDisabled(nint chrIns) =>
        memoryService.IsBitSet(GetChrCtrlFlagsPtr(chrIns) + ChrIns.DisableAi.Offset,
            ChrIns.DisableAi.Bit);

    public void ToggleTargetView(nint chrIns, bool isTargetViewEnabled)
    {
        var targetingSystem =
            memoryService.Read<nint>(GetAiThinkPtr(chrIns) + ChrIns.AiThinkOffsets.TargetingSystem);
        var flags = targetingSystem + (int)ChrIns.TargetingSystemOffsets.DebugDrawFlags;
        memoryService.SetBitValue(flags + ChrIns.BlueTargetView.Offset, ChrIns.BlueTargetView.Bit,
            isTargetViewEnabled);
    }

    public bool IsTargetViewEnabled(nint chrIns)
    {
        var targetingSystem =
            memoryService.Read<nint>(GetAiThinkPtr(chrIns) + ChrIns.AiThinkOffsets.TargetingSystem);
        var flags = targetingSystem + (int)ChrIns.TargetingSystemOffsets.DebugDrawFlags;
        return memoryService.IsBitSet(flags + ChrIns.BlueTargetView.Offset,
            ChrIns.BlueTargetView.Bit);
    }

    public void ToggleNoAttack(nint chrIns, bool isEnabled) =>
        memoryService.SetBitValue(GetChrInsFlagsPtr(chrIns), (int)ChrIns.ChrInsFlags.NoAttack, isEnabled);

    public bool IsNoAttackEnabled(nint chrIns) =>
        memoryService.IsBitSet(GetChrInsFlagsPtr(chrIns), (int)ChrIns.ChrInsFlags.NoAttack);

    public void ToggleNoMove(nint chrIns, bool isEnabled) =>
        memoryService.SetBitValue(GetChrInsFlagsPtr(chrIns), (int)ChrIns.ChrInsFlags.NoMove, isEnabled);

    public bool IsNoMoveEnabled(nint chrIns) =>
        memoryService.IsBitSet(GetChrInsFlagsPtr(chrIns), (int)ChrIns.ChrInsFlags.NoMove);

    public void ToggleNoDamage(nint chrIns, bool isEnabled) =>
        memoryService.SetBitValue(GetChrDataFlags(chrIns), (int)ChrIns.ChrDataBitFlags.NoDamage, isEnabled);

    public bool IsNoDamageEnabled(nint chrIns) =>
        memoryService.IsBitSet(GetChrDataFlags(chrIns), (int)ChrIns.ChrDataBitFlags.NoDamage);

    public void SetHp(nint chrIns, int health) =>
        memoryService.Write(GetChrDataPtr(chrIns) + (int)ChrIns.ChrDataOffsets.Health, health);

    public int GetCurrentHp(nint chrIns) =>
        memoryService.Read<int>(GetChrDataPtr(chrIns) + (int)ChrIns.ChrDataOffsets.Health);

    public int GetMaxHp(nint chrIns) =>
        memoryService.Read<int>(GetChrDataPtr(chrIns) + (int)ChrIns.ChrDataOffsets.MaxHealth);

    public float GetCurrentPoise(nint chrIns) =>
        memoryService.Read<float>(GetChrSuperArmorPtr(chrIns) + (int)ChrIns.ChrSuperArmorOffsets.CurrentPoise);

    public float GetMaxPoise(nint chrIns) =>
        memoryService.Read<float>(GetChrSuperArmorPtr(chrIns) + (int)ChrIns.ChrSuperArmorOffsets.MaxPoise);

    public float GetPoiseTimer(nint chrIns) =>
        memoryService.Read<float>(GetChrSuperArmorPtr(chrIns) + (int)ChrIns.ChrSuperArmorOffsets.PoiseTimer);

    public float GetSpeed(nint chrIns) =>
        memoryService.Read<float>(GetChrBehaviorPtr(chrIns) + (int)ChrIns.ChrBehaviorOffsets.AnimSpeed);

    public void SetSpeed(nint chrIns, float speed) =>
        memoryService.Write(GetChrBehaviorPtr(chrIns) + (int)ChrIns.ChrBehaviorOffsets.AnimSpeed, speed);

    /// <summary>The share of each kind of damage that goes through; nothing but zeros when he has no row.</summary>
    public float[] GetDefenses(nint chrIns) => MemoryMarshal.Cast<byte, float>(NpcRowOf(chrIns).AsSpan(ChrIns.NpcRow.DamageRates, ChrIns.NpcRow.Kinds * sizeof(float))).ToArray();

    /// <summary>One for each <see cref="KeptAway"/>: it cannot touch him, because one of the effects that he has from the start says so.</summary>
    public bool[] GetImmunities(nint chrIns)
    {
        var row = NpcRowOf(chrIns);
        var kept = ChrIns.NpcRow.Effects.Aggregate(0, (all, at) => all | Pack.Current.Data.Immunities.GetValueOrDefault(BitConverter.ToInt32(row, at)));
        return Enum.GetValues<KeptAway>().Select(a => (kept >> (int)a & 1) != 0).ToArray();
    }

    private byte[] NpcRowOf(nint chrIns)
    {
        var isPerson = chrIns != 0 && GetChrId(chrIns) == 0 && memoryService.Read<nint>(chrIns) != memoryService.BaseAddress + ChrIns.EnemyClass; // the class decides, not the body
        var holder = chrIns == 0 ? 0 : memoryService.Read<nint>(chrIns + (isPerson ? ChrIns.PersonRow : ChrIns.CreatureRow));
        var row = holder == 0 ? 0 : memoryService.Read<nint>(holder);
        return row == 0 ? new byte[ChrIns.NpcRow.Size] : memoryService.ReadBytes(row, ChrIns.NpcRow.Size);
    }

    public int GetResistance(nint chrIns, int offset) => memoryService.Read<int>(GetChrResistPtr(chrIns) + offset);

    public ResistanceData GetAllResistances(nint chrIns)
    {
        var ptr = GetChrResistPtr(chrIns);
        var block = new MemoryBlock(memoryService.ReadBytes(ptr, ResistBlockSize));
        return new ResistanceData(
            block.Get<int>((int)ChrIns.ChrResistOffsets.PoisonCurrent),
            block.Get<int>((int)ChrIns.ChrResistOffsets.PoisonMax),
            block.Get<int>((int)ChrIns.ChrResistOffsets.RotCurrent),
            block.Get<int>((int)ChrIns.ChrResistOffsets.RotMax),
            block.Get<int>((int)ChrIns.ChrResistOffsets.BleedCurrent),
            block.Get<int>((int)ChrIns.ChrResistOffsets.BleedMax),
            block.Get<int>((int)ChrIns.ChrResistOffsets.FrostCurrent),
            block.Get<int>((int)ChrIns.ChrResistOffsets.FrostMax),
            block.Get<int>((int)ChrIns.ChrResistOffsets.SleepCurrent),
            block.Get<int>((int)ChrIns.ChrResistOffsets.SleepMax),
            block.Get<int>((int)ChrIns.ChrResistOffsets.MadnessCurrent),
            block.Get<int>((int)ChrIns.ChrResistOffsets.MadnessMax),
            block.Get<int>((int)ChrIns.ChrResistOffsets.DeathBlightCurrent),
            block.Get<int>((int)ChrIns.ChrResistOffsets.DeathBlightMax)
        );
    }

    public uint GetEntityId(nint chrIns) => memoryService.Read<uint>(chrIns + ChrIns.EntityId);

    public int GetNpcThinkParamId(nint chrIns) =>
        memoryService.Read<int>(GetAiThinkPtr(chrIns) + ChrIns.AiThinkOffsets.NpcThinkParamId);

    public float GetDistBetweenChrs(nint chrIns1, nint chrIns2)
    {
        PosWithHurtbox pos1 = GetPosWithHurtbox(chrIns1);
        PosWithHurtbox pos2 = GetPosWithHurtbox(chrIns2);
        float distance = Vector3.Distance(pos1.position, pos2.position);
        return distance - pos1.capsuleRadius - pos2.capsuleRadius;
    }

    public int GetCurrentAnimation(nint chrIns) =>
        memoryService.Read<int>(
            GetChrActionRequestPtr(chrIns) + (int)ChrIns.ChrActionRequestOffsets.AnimationId);

    public void SetLocalCoords(nint chrIns, Vector3 pos) =>
        memoryService.Write(GetChrPhysicsPtr(chrIns) + (int)ChrIns.ChrPhysicsOffsets.Coords, pos);

    public bool IsNoDeathEnabled(nint chrIns) =>
        memoryService.IsBitSet(GetChrDataFlags(chrIns), (int)ChrIns.ChrDataBitFlags.NoDeath);

    public nint ChrInsByHandle(int handle)
    {
        int poolIndex = (handle >> 20) & 0xFF;
        int slotIndex = handle & 0xFFFFF;

        var worldChrMan = memoryService.Read<nint>(WorldChrMan.Base);
        var chrSet = memoryService.Read<nint>(worldChrMan + WorldChrMan.ChrSetPool + poolIndex * 8);
        var entriesBase = memoryService.Read<nint>(chrSet + (int)WorldChrMan.ChrSetOffsets.ChrSetEntries);
        var chrIns = memoryService.Read<nint>(entriesBase + slotIndex * 16);

#if DEBUG
        Console.WriteLine($@"ChrIns looked up by handle: 0x{(long)chrIns:X}");
#endif

        return chrIns;
    }

    public nint ChrInsByEntityId(uint entityId) =>
        memoryService.Game.Call(Functions.GetChrInsByEntityId, out var chr, memoryService.Read<nint>(WorldChrMan.Base),
            memoryService.Game.Scratch(entityId))
            ? (nint)chr
            : 0;

    public void ToggleNoDeath(nint chrIns, bool isEnabled) =>
        memoryService.SetBitValue(GetChrDataFlags(chrIns), (int)ChrIns.ChrDataBitFlags.NoDeath, isEnabled);


    public uint GetBlockId(nint chrIns) =>
        memoryService.Read<uint>(chrIns + ChrIns.BlockId);

    public bool IsNoGravity(nint chrIns) => memoryService.Read<byte>(GetChrPhysicsPtr(chrIns) + (int)ChrIns.ChrPhysicsOffsets.NoGravity) != 0;

    public void ToggleNoGravity(nint chrIns, bool isEnabled) =>
        memoryService.Write(GetChrPhysicsPtr(chrIns) + (int)ChrIns.ChrPhysicsOffsets.NoGravity, isEnabled);

    public void SetDrawCritView(nint chrIns, bool enabled) =>
        memoryService.Write(GetChrThrowNodePtr(chrIns) + ChrIns.ChrThrowOffsets.Crit,
            enabled ? (byte)1 : (byte)0);

    public void SetDrawNavigationPath(nint chrIns, bool enabled) =>
        memoryService.Write(GetNavigationStatePtr(chrIns) + ChrIns.NavigationOffsets.DrawPath,
            enabled ? (byte)1 : (byte)0);

    public void SetDrawBackstabView(nint chrIns, bool enabled) =>
        memoryService.Write(GetChrThrowNodePtr(chrIns) + ChrIns.ChrThrowOffsets.Backstab,
            enabled ? (byte)1 : (byte)0);

    public void SetDrawSkeleton(nint chrIns, bool enabled) =>
        memoryService.Write(GetChrBehaviorPtr(chrIns) + (int)ChrIns.ChrBehaviorOffsets.Skeleton,
            enabled ? (byte)1 : (byte)0);

    public bool IsDrawCritViewEnabled(nint chrIns) =>
        memoryService.Read<byte>(GetChrThrowNodePtr(chrIns) + ChrIns.ChrThrowOffsets.Crit) == 1;

    public bool IsDrawBackstabViewEnabled(nint chrIns) =>
        memoryService.Read<byte>(GetChrThrowNodePtr(chrIns) + ChrIns.ChrThrowOffsets.Backstab) == 1;

    public bool IsDrawNavigationPathEnabled(nint chrIns) =>
        memoryService.Read<byte>(GetNavigationStatePtr(chrIns) + ChrIns.NavigationOffsets.DrawPath) == 1;

    public bool IsDrawSkeletonEnabled(nint chrIns) =>
        memoryService.Read<byte>(GetChrBehaviorPtr(chrIns) + (int)ChrIns.ChrBehaviorOffsets.Skeleton) == 1;

    public int GetChrType(nint chrIns)
    {
        var chrManipulator = memoryService.Read<nint>(chrIns + ChrIns.ChrManipulator);
        return memoryService.Read<int>(chrManipulator + ChrIns.ChrManipulatorOffsets.ChrType);
    }

    public void SetChrType(nint chrIns, int value)
    {
        var chrManipulator = memoryService.Read<nint>(chrIns + ChrIns.ChrManipulator);
        memoryService.Write(chrManipulator + ChrIns.ChrManipulatorOffsets.ChrType, value);
    }

    public int GetCharacterType(nint chrIns) =>
        memoryService.Read<int>(chrIns + ChrIns.CharacterType);

    public void SetCharacterType(nint chrIns, int value) =>
        memoryService.Write(chrIns + ChrIns.CharacterType, value);

    public int GetTeamType(nint chrIns) =>
        memoryService.Read<byte>(chrIns + ChrIns.TeamType);

    public bool HasAppeared(nint chrIns) =>
        (memoryService.Read<byte>(chrIns + EnemyWatch.Awake) & EnemyWatch.IsAwakeBit) != 0;

    public void SetTeamType(nint chrIns, int value) =>
        memoryService.Write(chrIns + ChrIns.TeamType, (byte)value);

    #endregion

    #region Private Methods

    private nint GetChrInsFlagsPtr(nint chrIns) =>
        memoryService.FollowPointers(chrIns, [ChrIns.Flags], false, false);

    private nint GetChrPhysicsPtr(nint chrIns) =>
        memoryService.FollowPointers(chrIns, ChrIns.ChrPhysicsModule, true, false);

    private nint GetChrCtrlFlagsPtr(nint chrIns) =>
        memoryService.FollowPointers(chrIns, [ChrIns.ChrCtrl, ..ChrIns.ChrCtrlFlags], false, false);

    private nint GetChrDataPtr(nint chrIns) =>
        memoryService.FollowPointers(chrIns, ChrIns.ChrDataModule, true, false);

    private nint GetAiThinkPtr(nint chrIns) =>
        memoryService.FollowPointers(chrIns, ChrIns.AiThink, true, false);

    private nint GetChrSuperArmorPtr(nint chrIns) =>
        memoryService.FollowPointers(chrIns, ChrIns.ChrSuperArmorModule, true, false);

    private nint GetChrBehaviorPtr(nint chrIns) =>
        memoryService.FollowPointers(chrIns, ChrIns.ChrBehaviorModule, true, false);

    private nint GetChrResistPtr(nint chrIns) =>
        memoryService.FollowPointers(chrIns, ChrIns.ChrResistModule, true, false);

    private nint GetChrTimeActPtr(nint chrIns) =>
        memoryService.FollowPointers(chrIns, ChrIns.ChrTimeActModule, true,
            false); // leave this, maybe will be useful in the future

    private nint GetChrActionRequestPtr(nint chrIns) =>
        memoryService.FollowPointers(chrIns, ChrIns.ChrActionRequestModule, true, false);

    private nint GetChrDataFlags(nint chrIns) =>
        memoryService.FollowPointers(chrIns, [..ChrIns.ChrDataModule, ChrIns.ChrDataFlags], false,
            false);

    private nint GetChrThrowNodePtr(nint chrIns)
    {
        var throwModule = memoryService.FollowPointers(chrIns, ChrIns.ChrThrowModule, true, false);
        return memoryService.Read<nint>(throwModule + ChrIns.ChrThrowOffsets.CsThrowNode);
    }

    private nint GetNavigationStatePtr(nint chrIns) =>
        memoryService.FollowPointers(chrIns,
            [..ChrIns.AiThink, ChrIns.AiThinkOffsets.Navigation, ChrIns.NavigationOffsets.State], true, false);


    private PosWithHurtbox GetPosWithHurtbox(nint chrIns)
    {
        var physPtr = GetChrPhysicsPtr(chrIns);
        var position = memoryService.Read<Vector3>(physPtr + (int)ChrIns.ChrPhysicsOffsets.Coords);
        var capsuleRadius =
            memoryService.Read<float>(physPtr + (int)ChrIns.ChrPhysicsOffsets.HurtCapsuleRadius);
        return new PosWithHurtbox(position, capsuleRadius);
    }

    public Vector3? ToMapCoords(Vector3 localPos, uint blockId)
    {
        return Convert(Functions.LocalToMapCoords, localPos, blockId);
    }

    public Vector3? ToSceneCoords(Vector3 onMap, uint blockId) => Convert(Functions.MapToSceneCoords, onMap, blockId);

    private Vector3? Convert(nint function, Vector3 point, uint blockId)
    {
        var game = memoryService.Game;
        var output = game.Room(16);
        return game.Call(function, out var done, output, game.Scratch(point.X, point.Y, point.Z, 1f), game.Scratch(blockId)) && (done & 0xFF) != 0
            ? memoryService.Read<Vector3>(output)
            : null;
    }

    #endregion
}