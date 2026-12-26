using System;
using System.Numerics;
using NightreignTool.Enums;
using NightreignTool.Interfaces;
using NightreignTool.Memory;
using NightreignTool.Models;
using NightreignTool.Utilities;
using static NightreignTool.Memory.Offsets;

namespace NightreignTool.Services
{
    public class PlayerService(
        IMemoryService memoryService,
        HookManager hookManager,
        IChrInsService chrInsService,
        IActionRequestService actionRequestService) : IPlayerService
    {

        private const int StatsBlockSize = 0x20;

        private readonly Position[] _positions =
        [
            new(0, Vector3.Zero, 0f),
            new(0, Vector3.Zero, 0f)
        ];

        public MapLocation GetMapLocation()
        {
            var playerIns = GetPlayerIns();
            var physicsPtr = GetChrPhysicsPtr();

            var chunkAddr = playerIns + WorldChrMan.PlayerInsOffsets.ChunkCoords;
            var localAddr = physicsPtr + (int)ChrIns.ChrPhysicsOffsets.Coords;

            Vector3 chunk = default, local = default;
            for (int i = 0; i < 3; i++)
            {
                var before = memoryService.Read<Vector3>(chunkAddr);
                local = memoryService.Read<Vector3>(localAddr);
                chunk = memoryService.Read<Vector3>(chunkAddr);
                if (before == chunk) break;
            }

            var blockId = memoryService.Read<uint>(playerIns + WorldChrMan.PlayerInsOffsets.CurrentBlockId);
            return new MapLocation(blockId, local, chunk, chrInsService.ToMapCoords(local, blockId) ?? default, GetAngle());
        }

        private const uint ExpeditionArea = 60;
        private const int ShiftLasts = 2000;
        private (uint Tile, Vector3 Chunk, long At, Vector3 By) _shift;

        public uint? MapTile
        {
            get
            {
                var playerIns = GetPlayerIns();
                if (playerIns == 0) return null;
                var tile = GetBlockId();
                if (tile >> 24 != ExpeditionArea) tile = memoryService.Read<uint>(playerIns + WorldChrMan.PlayerInsOffsets.OuterTileId);
                return tile >> 24 == ExpeditionArea ? tile : null;
            }
        }

        // tiles are never turned, so one answer of the game holds for every point until the tile or the scene's origin changes
        public (uint Tile, Vector3 At)? OnTile(Vector3 scene)
        {
            var playerIns = GetPlayerIns();
            if (playerIns == 0) return null;
            if (MapTile is not { } tile) return null;
            var chunk = memoryService.Read<Vector3>(playerIns + WorldChrMan.PlayerInsOffsets.ChunkCoords);
            var now = Environment.TickCount64;
            if (_shift.Tile != tile || _shift.Chunk != chunk || now - _shift.At > ShiftLasts)
            {
                if (chrInsService.ToMapCoords(default, tile) is not { } by) return null;
                _shift = (tile, chunk, now, by);
            }

            return (tile, scene + _shift.By);
        }

        public float GetAngle()
        {
            var q = memoryService.Read<Vector4>(GetChrPhysicsPtr() + (int)ChrIns.ChrPhysicsOffsets.Orientation);
            return -(float)Math.Atan2(2f * (q.X * q.Z - q.W * q.Y), 1f - 2f * (q.Y * q.Y + q.Z * q.Z));
        }

        private Vector3 ReadWorldCoords(nint playerIns, nint physicsPtr)
        {
            var chunkAddr = playerIns + WorldChrMan.PlayerInsOffsets.ChunkCoords;
            var localAddr = physicsPtr + (int)ChrIns.ChrPhysicsOffsets.Coords;

            for (int i = 0; i < 3; i++)
            {
                var chunkBefore = memoryService.Read<Vector3>(chunkAddr);
                var local = memoryService.Read<Vector3>(localAddr);
                var chunkAfter = memoryService.Read<Vector3>(chunkAddr);

                if (chunkBefore == chunkAfter)
                    return local - chunkBefore;
            }

            return memoryService.Read<Vector3>(localAddr) - memoryService.Read<Vector3>(chunkAddr);
        }

        public Vector3 GetPlayerPos() => chrInsService.GetLocalCoords(GetPlayerIns());
        public void SetPlayerPos(Vector3 pos) => chrInsService.SetLocalCoords(GetPlayerIns(), pos);

        public void SavePos(int index)
        {
            var position = GetPosition();
            _positions[index] = position;
#if DEBUG
            Console.WriteLine(
                $"Save[{index}] Block: {position.BlockId:X8}, " +
                $"Coords: {position.Coords}, Angle: {position.Angle}");
#endif
        }


        private nint NearbyRestoreCode =>
            CodeCaveOffsets.Base + (int)CodeCaveOffsets.NearbyRestore.Code;

        private nint NearbyRestoreRequest =>
            CodeCaveOffsets.Base + (int)CodeCaveOffsets.NearbyRestore.Request;


        private bool EnsureNearbyRestoreHookInstalled()
        {
            var code = NearbyRestoreCode;
            var request = NearbyRestoreRequest;
            var origin = Hooks.ProcessNearbyRestore;

            if (hookManager.IsHookInstalled(code))
                return true;

            if (CodeCaveOffsets.Base == 0 || origin == 0)
                return false;

            var bytes = AsmLoader.GetAsmBytes(AsmScript.WarpPlayer);

            var originalBytes = OriginalBytesByPatch.ProcessNearbyRestore.GetOriginal();
            Array.Copy(originalBytes, 0, bytes, 0x22C, originalBytes.Length);

            AsmHelper.WriteAbsoluteAddresses(bytes, new[]
            {
                (request, 0x238),
                (FieldArea.Base, 0x240),
                (WorldChrMan.Base, 0x248),
                (Functions.MapToSceneCoords, 0x250),
                (Functions.WarpPlayer, 0x258),
                (CSHavokMan.Base, 0x260), // CSHavokMan global
                (Functions.TestFloor, 0x268) // TestFloor
            });

            AsmHelper.WriteRelativeOffset(
                bytes, code + 0x231, origin + 5, 5, 0x232);

            memoryService.WriteBytes(request, new byte[0x100]);
            memoryService.WriteBytes(code, bytes);

            hookManager.InstallHook(
                code,
                origin,
                originalBytes);


            return true;
        }

        public void UninstallPlayerUpdateHooks()
        {
            if (!memoryService.IsAttached || CodeCaveOffsets.Base == 0) return;

            hookManager.UninstallHook(NearbyRestoreCode);
        }

        // it's called "nearby" but it's basically a warp anywhere on the overworld/expedition map
        public Landing Landing => _landing ??= new Landing(this);
        private Landing? _landing;

        private const int RequestGround = 0x80; // where the floor test puts the point it hit
        public bool IsMovePending() => CodeCaveOffsets.Base != 0 && memoryService.Read<int>(NearbyRestoreRequest) != 0;
        public float? GroundFound() => memoryService.Read<Vector4>(NearbyRestoreRequest + RequestGround) is var hit && hit != default ? hit.Y : null;

        public bool MoveToPositionNearby(Position position, bool snapToGround = false, float probeUp = 5, float probeDown = 200)
        {
            if (!EnsureNearbyRestoreHookInstalled())
                return false;

            var request = NearbyRestoreRequest;

            var playerIns = GetPlayerIns();
            var fieldArea = memoryService.Read<nint>(FieldArea.Base);

            if (playerIns == 0 || fieldArea == 0)
                return false;

            memoryService.Write(request + 0x04, snapToGround ? (byte)1 : (byte)0);
            memoryService.Write(request + 0x0C, probeUp); // probe origin
            memoryService.Write(request + 0x10, position.BlockId);
            memoryService.Write(request + 0x14, position.Coords);
            memoryService.Write(request + 0x20, new Vector4(0f, position.Angle, 0f, 0f));
            memoryService.Write(request + 0x40, playerIns);
            memoryService.Write(request + 0x48, fieldArea);

            memoryService.Write(request + 0x50, probeDown); // downward probe
            memoryService.Write(request + RequestGround, Vector4.Zero);
            memoryService.Write(request + 0x54, 0.15f); // above ground hit
            memoryService.Write(request + 0x58, 0x04000016); // floor-query

            memoryService.Write(request, 1); // 1 = pending warp state
            return true;
        }

        private bool RequiresLoadingWarp(uint currentMap, uint destinationMap)
        {
            int currentArea = (int)(currentMap >> 24);
            int destinationArea = (int)(destinationMap >> 24);

            return currentMap != destinationMap &&
                   (currentArea < 20 || destinationArea < 20);
        }

        public bool RestorePos(int index, out bool requiresLoading)
        {
            var position = _positions[index];
            requiresLoading = RequiresLoadingWarp(GetBlockId(), position.BlockId);

            if (requiresLoading)
            {
                MoveToPosition(position);
                return true;
            }

            // far away the ground is not loaded yet
            return Vector3.Distance(GetPosition().WorldCoords, position.WorldCoords) > LoadedAround ? Landing.Begin(position, 2, 60) : MoveToPositionNearby(position);
        }

        private const float LoadedAround = 100;

        public void MoveToPosition(Position position)
        {
            var gameMan = memoryService.Read<nint>(GameMan.Base);

            memoryService.Write(gameMan + GameMan.WarpPositionBlockId, position.BlockId);
            memoryService.Write(gameMan + GameMan.WarpPosition, position.Coords);
            memoryService.Write(gameMan + GameMan.WarpRotation, new Vector4(0f, position.Angle, 0f, 0f));
            memoryService.Write(gameMan + GameMan.WarpSpawnId, 0);
            memoryService.Write(gameMan + GameMan.UseWarpPosition, (byte)1);
            memoryService.Write(gameMan + GameMan.WarpBlockId, position.BlockId);
            memoryService.Write(gameMan + GameMan.RequestWarp, (byte)1);
        }

        public nint GetPlayerIns() =>
            memoryService.Read<nint>(memoryService.Read<nint>(WorldChrMan.Base) +
                                     WorldChrMan.PlayerIns);

        public uint GetBlockId() =>
            memoryService.Read<uint>(GetPlayerIns() + WorldChrMan.PlayerInsOffsets.CurrentBlockId);

        public void SetHp(int hp) => chrInsService.SetHp(GetPlayerIns(), hp);
        public int GetCurrentHp() => chrInsService.GetCurrentHp(GetPlayerIns());
        public int GetMaxHp() => chrInsService.GetMaxHp(GetPlayerIns());

        public void SetFullHp() => SetHp(GetMaxHp());

        public void SetFullFp() => SetFp(GetMaxFp());


        public void SetRfbs()
        {
            var playerIns = GetPlayerIns();
            var full = chrInsService.GetMaxHp(playerIns);
            chrInsService.SetHp(playerIns, (full * 20) / 100 - 1);
        }

        public void SetFp(int fp) =>
            memoryService.Write(GetChrDataPtr() + (int)ChrIns.ChrDataOffsets.Fp, fp);

        public int GetCurrentFp() =>
            memoryService.Read<int>(GetChrDataPtr() + (int)ChrIns.ChrDataOffsets.Fp);

        public int GetMaxFp() =>
            memoryService.Read<int>(GetChrDataPtr() + (int)ChrIns.ChrDataOffsets.MaxFp);

        public void SetSp(int sp) =>
            memoryService.Write(GetChrDataPtr() + (int)ChrIns.ChrDataOffsets.Sp, sp);

        public int GetCurrentSp() =>
            memoryService.Read<int>(GetChrDataPtr() + (int)ChrIns.ChrDataOffsets.Sp);

        public float GetCurrentSkillTimer() =>
            memoryService.Read<float>(GetChrSkillModulePtr() + (int)ChrIns.ChrSkillOffsets.CurrentSkillTimer);

        public void SetCurrentSkillTimer(float skillTimer) =>
            memoryService.Write(GetChrSkillModulePtr() + (int)ChrIns.ChrSkillOffsets.CurrentSkillTimer,
                skillTimer);

        public float GetMaxSkillTimer() =>
            memoryService.Read<float>(GetChrSkillModulePtr() +
                                      (int)ChrIns.ChrSkillOffsets.MaxSkillCooldownMultiplier);

        public float GetCurrentUltimateTimer() =>
            memoryService.Read<float>(GetChrSkillModulePtr() +
                                      (int)ChrIns.ChrSkillOffsets.CurrentUltimateGauge);

        public void SetCurrentUltimateTimer(float ultTimer) =>
            memoryService.Write(GetChrSkillModulePtr() + (int)ChrIns.ChrSkillOffsets.CurrentUltimateGauge,
                ultTimer);

        public float GetMaxUltimateTimer() =>
            memoryService.Read<float>(GetChrSkillModulePtr() + (int)ChrIns.ChrSkillOffsets.MaxUltimateGauge);

        public float GetSpeed() => chrInsService.GetSpeed(GetPlayerIns());
        public void SetSpeed(float speed) => chrInsService.SetSpeed(GetPlayerIns(), speed);

        public void ToggleInfinitePoise(bool isInfinitePoiseEnabled)
        {
            var poiseCode = CodeCaveOffsets.Base + CodeCaveOffsets.InfinitePoise;
            var noGrabCode = CodeCaveOffsets.Base + CodeCaveOffsets.NoGrab;

            if (isInfinitePoiseEnabled)
            {
                HookPoiseDamage(poiseCode);
                HookGrab(noGrabCode);
            }
            else
            {
                hookManager.UninstallHook(poiseCode);
                hookManager.UninstallHook(noGrabCode);
            }
        }

        private void HookPoiseDamage(nint code)
        {
            var hook = Hooks.InfinitePoise;
            var bytes = AsmLoader.GetAsmBytes(AsmScript.InfinitePoise);

            var originalBytes = OriginalBytesByPatch.InfinitePoise.GetOriginal();
            Array.Copy(originalBytes, 0, bytes, 0, originalBytes.Length);

            AsmHelper.WriteImmediateDwords(bytes, new[]
            {
                (WorldChrMan.PlayerIns, 0x14 + 3)
            });

            AsmHelper.WriteRelativeOffsets(bytes, new[]
            {
                (code + 0x8, WorldChrMan.Base, 7, 0x8 + 3),
                (code + 0x20, hook + 0x7, 5, 0x20 + 1)
            });

            memoryService.WriteBytes(code, bytes);
            hookManager.InstallHook(code, hook, originalBytes);
        }

        private void HookGrab(nint noGrabCode)
        {
            var hook = Hooks.NoGrab;
            var skipGrabJmpLoc = hook + Offsets.Version switch
            {
                GameVersion.Version1_1_5 => 0x8C,
                _ => 0x8A
            };
            var codeBytes = AsmLoader.GetAsmBytes(Offsets.Version switch
            {
                GameVersion.Version1_1_5 => AsmScript.NoGrab1_1_5,
                _ => AsmScript.NoGrab
            });

            AsmHelper.WriteImmediateDwords(codeBytes, new[] { (WorldChrMan.PlayerIns, 0x8 + 3) });

            AsmHelper.WriteRelativeOffsets(codeBytes, new[]
            {
                (noGrabCode + 0x1, WorldChrMan.Base, 7, 0x1 + 3),
                (noGrabCode + 0x14, skipGrabJmpLoc, 6, 0x14 + 2),
                (noGrabCode + 0x24, hook + 0xA, 5, 0x24 + 1)
            });
            memoryService.WriteBytes(noGrabCode, codeBytes);
            hookManager.InstallHook(noGrabCode, hook, OriginalBytesByPatch.NoGrab.GetOriginal());
        }

        public void ToggleDebugFlag(int offset, bool isEnabled, bool needsReminder = false)
        {
            memoryService.Write(ChrDbgFlags.Base + offset, isEnabled);
        }

        public void ToggleNoDeath(bool isNoDeathEnabled) =>
            chrInsService.ToggleNoDeath(GetPlayerIns(), isNoDeathEnabled);

        public void ToggleNoDamage(bool isNoDamageEnabled) =>
            chrInsService.ToggleNoDamage(GetPlayerIns(), isNoDamageEnabled);

        public void ToggleNoHit(bool isNoHitEnabled) =>
            memoryService.SetBitValue(GetChrInsFlagsPtr(), (int)ChrIns.ChrInsFlags.NoHit, isNoHitEnabled);

        public void ToggleLockHp(bool isEnabled)
        {
            var playerLockHp = CodeCaveOffsets.Base + CodeCaveOffsets.PlayerLockHp;

            if (isEnabled)
                InstallPlayerLockHp(playerLockHp);
            else
                hookManager.UninstallHook(playerLockHp);
        }

        private void InstallPlayerLockHp(nint code)
        {
            var bytes = AsmLoader.GetAsmBytes(AsmScript.PlayerLockHp);
            AsmHelper.WriteRelativeOffsets(bytes, [
                (code + 0x6, WorldChrMan.Base, 7, 0x6 + 3),
                (code + 0x36, Hooks.PlayerLockHp + 5, 5, 0x36 + 1)
            ]);

            memoryService.WriteBytes(code, bytes);
            hookManager.InstallHook(code, Hooks.PlayerLockHp, [0x48, 0x89, 0x5C, 0x24, 0x08]);
        }


        public void ToggleNoRuneLoss(bool isEnabled) =>
            hookManager.SetCode(Patches.NoRuneLossOnDeath, [0x90, 0x90, 0x90, 0x90, 0x90], [0xE8, 0xA0, 0x58, 0x16, 0x00], isEnabled);


        public void NoSkillCooldown(bool isNoSkillCooldownEnabled) =>
            hookManager.SetCode(Patches.NoSkillCooldown, [0x90, 0x90, 0x90], [0xFE, 0x49, 0x20], isNoSkillCooldownEnabled);

        public void NoUltimateCooldown(bool isNoUltimateCooldownEnabled) =>
            hookManager.SetCode(Patches.NoUltimateCooldown, [0x90, 0x90, 0x90, 0x90], [0x0F, 0xB6, 0x41, 0x30], isNoUltimateCooldownEnabled);

        public void GiveRunes(nint runes) => GiveCurrency(Functions.GiveRunes, runes);

        public void GiveMurks(nint murks) => GiveCurrency(Functions.GiveMurks, murks);

        public void GiveSovereignSigils(nint sigils) => GiveCurrency(Functions.GiveSovereignSigils, sigils);

        private void GiveCurrency(nint function, nint amount) =>
            memoryService.Game.Call(function, GetGameDataPtr(), amount);

        public int GetLevel() =>
            memoryService.Read<int>(GetGameDataPtr() + (int)GameDataMan.PlayerGameDataOffsets.RuneLevel);

        public Heroes.HeroId GetHeroId() =>
            (Heroes.HeroId)memoryService.Read<byte>(
                GetGameDataPtr() + (int)GameDataMan.PlayerGameDataOffsets.HeroId);

        public void SetLevel(int level) =>
            memoryService.Game.Call(Functions.LevelUp, memoryService.Game.Scratch(level));


        public Stats GetStats()
        {
            const int statsStart = (int)GameDataMan.PlayerGameDataOffsets.Vigor;
            var ptr = GetGameDataPtr() + statsStart;
            var block = new MemoryBlock(memoryService.ReadBytes(ptr, StatsBlockSize));

            return new Stats
            {
                Vigor = block.Get<int>((int)GameDataMan.PlayerGameDataOffsets.Vigor - statsStart),
                Mind = block.Get<int>((int)GameDataMan.PlayerGameDataOffsets.Mind - statsStart),
                Endurance = block.Get<int>((int)GameDataMan.PlayerGameDataOffsets.Endurance - statsStart),
                Strength = block.Get<int>((int)GameDataMan.PlayerGameDataOffsets.Strength - statsStart),
                Dexterity = block.Get<int>((int)GameDataMan.PlayerGameDataOffsets.Dexterity - statsStart),
                Intelligence = block.Get<int>((int)GameDataMan.PlayerGameDataOffsets.Intelligence - statsStart),
                Faith = block.Get<int>((int)GameDataMan.PlayerGameDataOffsets.Faith - statsStart),
                Arcane = block.Get<int>((int)GameDataMan.PlayerGameDataOffsets.Arcane - statsStart),
            };
        }


        /// <summary>Only the attribute: here a hero's level gives the attributes, and points do not make a level.</summary>
        public void SetStat(int offset, int newValue) => memoryService.Write(GetGameDataPtr() + offset, newValue);

        public void ChangeCharaInit(uint charaInitParamId)
        {
            var game = memoryService.Game;
            var gameDataMan = memoryService.Read<nint>(GameDataMan.Base);
            var data = GetGameDataPtr();
            if (gameDataMan == 0 || data == 0) return;

            var levelPtr = data + (int)GameDataMan.PlayerGameDataOffsets.RuneLevel;
            var runesPtr = data + (int)GameDataMan.PlayerGameDataOffsets.Runes;
            var level = memoryService.Read<int>(levelPtr);
            var runes = memoryService.Read<int>(runesPtr);
            if (!game.Call(Functions.ChangeHero, gameDataMan, data, charaInitParamId)) return;
            game.Call(Functions.ChangePlayerStats, data, level);
            memoryService.Write(data + 0x10C, memoryService.Read<int>(levelPtr));
            game.Call(Functions.ReflectChangedPlayerstats, data);
            memoryService.Write(runesPtr, runes);
        }

        public void ChangeHero(Heroes.HeroId hero, Heroes.Outfit outfit)
        {
            int presetId = outfit == Heroes.Outfit.LastEquipped
                ? GetHeroPresetId(hero)
                : (int)Heroes.GetCharaInitParamId(hero) + (int)outfit;

            if (presetId < 0) return;

            ChangeCharaInit((uint)presetId);
        }

        private int GetHeroPresetId(Heroes.HeroId hero)
        {
            var gameDataMan = memoryService.Read<nint>(GameDataMan.Base);
            var selectionData = memoryService.Read<nint>(gameDataMan + 0x60); // Hero Preset
            var header = memoryService.Read<nint>(selectionData + 0x08);
            var node = memoryService.Read<nint>(header + 0x08);

            for (int i = 0; i < 64 && node != 0 && node != header; i++)
            {
                if (memoryService.Read<byte>(node + 0x19) != 0) break;

                byte key = memoryService.Read<byte>(node + 0x1C); // hero key
                if (key == (byte)hero)
                    return memoryService.Read<int>(node + 0x24); // saved preset
                node = memoryService.Read<nint>(
                    node + ((byte)hero < key ? 0x00 : 0x10));
            }

            return -1;
        }

        public Ingredient[] GetMixcraftIngredients()
        {
            var module = GetChrMixCraftMagicPtr();

            var bytes = memoryService.ReadBytes(module + (int)ChrIns.ChrMixcraftMagicOffsets.Ingredient1, 3);

            return
            [
                (Ingredient)bytes[0],
                (Ingredient)bytes[1],
                (Ingredient)bytes[2]
            ];
        }

        public void SetMixcraftIngredient(int slot, Ingredient ingredient)
        {
            if (GetHeroId() != Heroes.HeroId.Recluse) return;
            var module = GetChrMixCraftMagicPtr();

            memoryService.Write(module +
                                (int)ChrIns.ChrMixcraftMagicOffsets.Ingredient1 + slot, (byte)ingredient);
        }

        public void SetMixcraftCocktail(Cocktail cocktail)
        {
            if (GetHeroId() != Heroes.HeroId.Recluse) return;

            var module = GetChrMixCraftMagicPtr();
            var ingredients = cocktail.GetIngredients();

            memoryService.WriteBytes(module +
                                     (int)ChrIns.ChrMixcraftMagicOffsets.Ingredient1,
                [(byte)ingredients[0], (byte)ingredients[1], (byte)ingredients[2]]);
        }

        public long GetHandle() =>
            memoryService.Read<long>(GetPlayerIns() + WorldChrMan.PlayerInsOffsets.Handle);

        public bool IsNoGravity() => chrInsService.IsNoGravity(GetPlayerIns());

        public void ToggleNoGravity(bool isEnabled) => chrInsService.ToggleNoGravity(GetPlayerIns(), isEnabled);

        public int GetCurrentAnimation() => chrInsService.GetCurrentAnimation(GetPlayerIns());


        private nint GetGameDataPtr() =>
            memoryService.FollowPointers(GameDataMan.Base, [GameDataMan.PlayerGameData], true);

        private nint GetChrDataPtr() =>
            memoryService.FollowPointers(WorldChrMan.Base,
                [WorldChrMan.PlayerIns, ..ChrIns.ChrDataModule], true);

        private nint GetChrPhysicsPtr() =>
            memoryService.FollowPointers(WorldChrMan.Base,
                [WorldChrMan.PlayerIns, ..ChrIns.ChrPhysicsModule], true);

        private nint GetChrInsFlagsPtr() =>
            memoryService.FollowPointers(WorldChrMan.Base,
                [WorldChrMan.PlayerIns, ChrIns.Flags], false);

        private nint GetChrSkillModulePtr() =>
            memoryService.FollowPointers(WorldChrMan.Base,
                [WorldChrMan.PlayerIns, ..ChrIns.ChrSkillModule], true);

        private nint GetChrMixCraftMagicPtr() => memoryService.FollowPointers(WorldChrMan.Base,
            [WorldChrMan.PlayerIns, ..ChrIns.ChrMixcraftMagicModule], true);

        public Position GetPosition()
        {
            var playerIns = GetPlayerIns();
            var physicsPtr = GetChrPhysicsPtr();
            var position = chrInsService.GetChrInsMapCoords(playerIns);

            position.WorldCoords = ReadWorldCoords(playerIns, physicsPtr);

            position.Angle = GetAngle();

            return position;
        }

        public void ToggleNoRoll(bool isEnabled) => actionRequestService.ToggleNoRoll(isEnabled);
    }
}