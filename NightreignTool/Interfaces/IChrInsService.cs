// 

using System;
using System.Collections.Generic;
using System.Numerics;
using NightreignTool.Models;
using NightreignTool.ViewModels;

namespace NightreignTool.Interfaces;

public interface IChrInsService
{
    List<ChrInsEntry> GetNearbyChrInsEntries();
    int GetChrId(nint chrIns);
    uint GetNpcParamId(nint chrIns);
    long GetHandleByChrIns(nint chrIns);
    int GetChrInstanceId(nint chrIns);
    void SetSelected(nint chrIns, bool isSelected);
    Position GetChrInsMapCoords(nint chrIns, uint? referenceMap = null);

    /// <summary>A point of the loaded scene in the coordinates of a map; null when the game cannot tell now.</summary>
    Vector3? ToMapCoords(Vector3 scene, uint blockId);

    /// <summary>The way back: a point of a map in the loaded scene; null when that map is not loaded.</summary>
    Vector3? ToSceneCoords(Vector3 onMap, uint blockId);
    Vector3 GetLocalCoords(nint chrIns);
    void ToggleTargetAi(nint chrIns, bool isDisableTargetAiEnabled);
    bool IsAiDisabled(nint chrIns);
    void ToggleTargetView(nint chrIns, bool isTargetViewEnabled);
    bool IsTargetViewEnabled(nint chrIns);
    void ToggleNoAttack(nint chrIns, bool isEnabled);
    bool IsNoAttackEnabled(nint chrIns);
    void ToggleNoMove(nint chrIns, bool isEnabled);
    bool IsNoMoveEnabled(nint chrIns);
    void ToggleNoDamage(nint chrIns, bool isEnabled);
    bool IsNoDamageEnabled(nint chrIns);
    void SetHp(nint chrIns, int health);
    int GetCurrentHp(nint chrIns);
    int GetMaxHp(nint chrIns);
    float GetCurrentPoise(nint chrIns);
    float GetMaxPoise(nint chrIns);
    float GetPoiseTimer(nint chrIns);
    float GetSpeed(nint chrIns);
    void SetSpeed(nint chrIns, float speed);
    float[] GetDefenses(nint chrIns);
    bool[] GetImmunities(nint chrIns);
    int GetResistance(nint chrIns, int offset);
    ResistanceData GetAllResistances(nint chrIns);
    uint GetEntityId(nint chrIns);
    int GetNpcThinkParamId(nint chrIns);
    float GetDistBetweenChrs(nint chrIns1, nint chrIns2);
    int GetCurrentAnimation(nint chrIns);
    void SetLocalCoords(nint chrIns, Vector3 pos);
    bool IsNoDeathEnabled(nint chrIns);
    nint ChrInsByHandle(int handle);
    nint ChrInsByEntityId(uint entityId);
    void ToggleNoDeath(nint chrIns, bool isEnabled);
    uint GetBlockId(nint chrIns);
    void ToggleNoGravity(nint chrIns, bool isEnabled);
    bool IsNoGravity(nint chrIns);
    void SetDrawCritView(nint chrIns, bool enabled);
    void SetDrawBackstabView(nint chrIns, bool enabled);
    void SetDrawNavigationPath(nint chrIns, bool enabled);
    void SetDrawSkeleton(nint chrIns, bool enabled);
    bool IsDrawCritViewEnabled(nint chrIns);
    bool IsDrawBackstabViewEnabled(nint chrIns);
    bool IsDrawNavigationPathEnabled(nint chrIns);
    bool IsDrawSkeletonEnabled(nint chrIns);
    int GetChrType(nint chrIns);
    void SetChrType(nint chrIns, int value);
    int GetCharacterType(nint chrIns);
    void SetCharacterType(nint chrIns, int value);
    int GetTeamType(nint chrIns);

    /// <summary>False: the run has loaded him, but he does not appear yet (the boss of the coming night).</summary>
    bool HasAppeared(nint chrIns);
    void SetTeamType(nint chrIns, int value);
}