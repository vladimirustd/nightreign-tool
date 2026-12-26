// 

using System.Numerics;
using NightreignTool.Enums;
using NightreignTool.Models;
using NightreignTool.Services;

namespace NightreignTool.Interfaces;

public interface IPlayerService
{
    MapLocation GetMapLocation();

    /// <summary>A point of the loaded scene on the expedition map: the player's tile and the place in it. Null when there is no such map.</summary>
    (uint Tile, Vector3 At)? OnTile(Vector3 scene);

    /// <summary>The expedition map's tile the player stands on, or the one around the small map he is in. Null outside an expedition's map.</summary>
    uint? MapTile { get; }

    /// <summary>Where the player looks, in radians: 0 south, a quarter turn west.</summary>
    float GetAngle();
    Vector3 GetPlayerPos();
    void SetPlayerPos(Vector3 pos);
    void SavePos(int index);
    bool RestorePos(int index, out bool requiresLoading);
    bool MoveToPositionNearby(Position position, bool snapToGround = false, float probeUp = 5, float probeDown = 200);

    /// <summary>The game has not carried out the last move yet.</summary>
    bool IsMovePending();

    /// <summary>The height of the ground the last move with snapToGround found; null when there was none, and nobody was moved.</summary>
    float? GroundFound();

    /// <summary>A move that holds the player in the air until the ground there is loaded.</summary>
    Landing Landing { get; }

    Position GetPosition();
    bool IsNoGravity();
    void MoveToPosition(Position targetPosition);
    nint GetPlayerIns();
    uint GetBlockId();
    void SetHp(int hp);
    int GetCurrentHp();
    int GetMaxHp();
    void SetFullHp();
    void SetFullFp();
    void SetRfbs();
    void SetFp(int fp);
    int GetCurrentFp();
    int GetMaxFp();
    void SetSp(int sp);
    int GetCurrentSp();
    float GetSpeed();
    void SetSpeed(float speed);
    void ToggleInfinitePoise(bool isInfinitePoiseEnabled);
    void ToggleDebugFlag(int offset, bool isEnabled, bool needsReminder = false);
    void ToggleNoDeath(bool isNoDeathEnabled);
    void ToggleNoDamage(bool isNoDamageEnabled);
    void ToggleNoHit(bool isNoHitEnabled);
    void ToggleLockHp(bool isEnabled);
    void ToggleNoRuneLoss(bool isNoRuneLossEnabled);
    void GiveRunes(nint runes);
    void GiveMurks(nint murks);
    void GiveSovereignSigils(nint sigils);
    int GetLevel();
    Stats GetStats();
    void SetStat(int offset, int newValue);
    long GetHandle();
    void ToggleNoGravity(bool isEnabled);
    int GetCurrentAnimation();
    void ToggleNoRoll(bool isEnabled);
    void SetLevel(int level);
    float GetCurrentSkillTimer();
    void SetCurrentSkillTimer(float skillTimer);
    float GetMaxSkillTimer();
    float GetCurrentUltimateTimer();
    void SetCurrentUltimateTimer(float ultTimer);
    float GetMaxUltimateTimer();
    void NoSkillCooldown(bool isNoSkillCooldownEnabled);
    void NoUltimateCooldown(bool isNoUltimateCooldownEnabled);
    Heroes.HeroId GetHeroId();
    void ChangeHero(Heroes.HeroId hero, Heroes.Outfit outfit);
    void ChangeCharaInit(uint charaInitParamId);
    Ingredient[] GetMixcraftIngredients();
    void SetMixcraftIngredient(int slot, Ingredient ingredient);
    void SetMixcraftCocktail(Cocktail cocktail);
    void UninstallPlayerUpdateHooks();
}