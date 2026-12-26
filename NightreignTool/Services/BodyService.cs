using System;
using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using NightreignTool.Interfaces;
using NightreignTool.Memory;
using Iced.Intel;
using static NightreignTool.Memory.Offsets;
using static Iced.Intel.AssemblerRegisters;

namespace NightreignTool.Services;

/// <summary>
/// The player as a creature. The game has this for one hero: the Executor's beast is a character of its own that follows the player's pad,
/// while the hero stands unseen in the same place. Here a shared creature is that beast: the others' games see an ordinary creature that
/// this game leads, and need no tool. What is missing for another creature and another hero is given here: the module that ties the two
/// together, the flag that only the Executor's own animation holds (a detour for this player alone), the way from a button to the
/// creature's own attacks, an answer where its script asks for the mind it does not have, and a guard for its control (below).
/// </summary>
public sealed class BodyService(IMemoryService memory, HookManager hooks)
{
    // game 1.3.3
    private const int MakeModule = 0x457270, KeepModule = 0x4CDA00, Allocate = 0x214E8D0, Heap = 0x3C2D9C0, ModuleSize = 0x70, ModulePlace = 0x32;
    private const int RequestAnimation = 0x42A5E0, HasAnimation = 0x3FB380, ReturnsTrue = 0x1887C0;
    private const int KeepSite = 0x4587BA, GoesOff = 0x4587C1, Leaves = 0x458814, EveryHero = 0x521FA6;
    private static readonly byte[] KeepOriginal = [0x75, 0x58, 0x38, 0x47, 0x20, 0x74, 0x53]; // jne leave; cmp [rdi+20],al; je leave
    private static readonly byte[] OnlyExecutor = [0x74, 0x30], Everybody = [0x90, 0x90];

    // SetControl(control, who drives): the game calls it for every character in every frame
    private const int ControlSite = 0x39D010;
    private static readonly byte[] ControlOriginal = [0x48, 0x89, 0x5C, 0x24, 0x10]; // mov [rsp+10],rbx

    // what a creature of the pad tells the others in every frame: only its animations. The three after it are what the game's own creatures do besides, for the place: its line in what is shared, filled from the
    // character (place, direction), and marked as to be sent
    private const int TellSite = 0x3AC960, PlaceLine = 0x51AFD0, FillPlace = 0xDE5CD0, IsToldHere = 0x3D42A0, SendPlace = 0x51B040, DrivenOne = 0xA8;
    private static readonly byte[] TellOriginal = [0x48, 0x89, 0x5C, 0x24, 0x10]; // mov [rsp+10],rbx

    // where a creature's script asks how far its mind has noticed an enemy, now (1008) and before (1010): mov rcx,[rsi]; call GetMind
    private const int GetMind = 0x27AEF0, MindAnswered = 0x3FAD04;
    private static readonly (int Site, byte[] Original)[] MindSites = [(0x3FA9DB, [0x48, 0x8B, 0x0E, 0xE8, 0x0D, 0x05, 0xE8, 0xFF]), (0x3FA9F9, [0x48, 0x8B, 0x0E, 0xE8, 0xEF, 0x04, 0xE8, 0xFF])];
    private const int InBattle = 5;

    // how much a blow helps up somebody who is near death: every kind of character answers for its own blows, creatures with a number of the attack's row (AtkParam_Npc.reviveDamage). The attacker's game puts it into the hit
    private const int ReviveSite = 0x4DA6A0, ReviveOfRow = 0x6CD640;
    private static readonly byte[] ReviveOriginal = [0x48, 0x8B, 0xCA, 0xE9, 0x98, 0x2F, 0x1F, 0x00]; // mov rcx,rdx; jmp ReviveOfRow

    /// <summary>What a blow does whose row says nothing, as 5469 of the attacks with damage: as much as most others. 40 are needed the first time.</summary>
    public const float Revives = 15;

    // at a death the game gives loot and runes only when these two marks say that it has not done so yet (0x3DF550, 0x3DE710)
    private const int GivenFlags = 0x1F4, HasGivenAll = 2 | 4;

    private const int BeastModule = 0x190, TimeModule = 0x18, EventModule = 0x58, ActionModule = 0x80, NetHandle = 0x78, Controller = 0x5A0, Marks = 0x1F9, IsDriven = 1;
    private const int ModuleOwner = 0x08, BeastName = 0x10, PlayerName = 0x18, BeastMode = 0x20;

    /// <summary>
    /// The game's camera takes the beast's rows of its table (<see cref="CameraService.BeastRows"/>) when the hero's module says so, which in the Executor's own change an animation does, and when the creature's says no
    /// longer that it has not been free of walls since it came. The game asks that only of those that are its own from the first moment on, so for a creature of the tool it would stay for ever. Nothing else reads the two.
    /// </summary>
    private const int BeastCamera = 0x58, IsStuck = 0x25;
    private const int ActionDown = 0x18, ActionFresh = 0x20, ActionAttack = 0x114, ActionAnimation = 0x98, ActionWindows = 0x120, GoesOn = 0x30; // may go on to another attack

    /// <summary>In the module of its animations: what the body itself does. The action module only knows what began last in any layer, and many (Radahn, the Tree Sentinels, horses) have an empty
    /// layer over the body that begins again and again: from there no attack of theirs was ever seen to begin.</summary>
    private const int BodyAnimation = 0xF8;

    /// <summary>In the same module: what runs in each frame, in all layers, in a ring of ten entries: number, from which second, to which, how long it is. This frame's go from the first to the last.</summary>
    private const int Runs = 0x20, RunSize = 0x14, RunCount = 10, RunTo = 0x08, LastRun = 0xE8, FirstRun = 0xEC;

    /// <summary>How fast a creature turns, in degrees a second: its own number in the object that turns it, and for a frame that of its animation (-1: none) in the module of its
    /// animations' flags. Big ones turn by animations, which a player's creature does not do, for no button works in them; else a dragon needs seven seconds to look back, Radahn three.</summary>
    private const int FlagModule = 0x08, AnimationTurns = 0xCC, Turner = 0x190, TurnerSpeed = 0x08;
    public const float TurnsAtLeast = 240;

    /// <summary>A creature's own way to its row in NpcParam, asked every time. Nine of the tool's creatures are made to sit still (Malenia under her tree, a Giant Ant, the large Putrid Flesh):
    /// they have all their animations and do not walk because of one number there.</summary>
    private const int RowHolder = 0x5B8, MoveType = 0x134;
    public const int RowSize = 0x350;
    private const byte Sits = 0, Walks = 3;
    private const int TableSize = 0x200, AsksForCombo = 0xF0;
    private const int AnimationSet = 0x20, SetShift = 0x18; // in the control object: which of its sets of moves a creature uses, a million each

    /// <summary>The hero stands unseen and untouchable for 100 s; every hero has it, and the others' games play it too.</summary>
    public const int Unseen = 60507;

    /// <summary>He fades in again.</summary>
    private const int Seen = 60131;

    // the ground under a character, and: he stands on this ground from now on, on its map too. The game's own beast mode gives the hero the beast's ground with them when it ends.
    private const int GroundOf = 0x3CFB80, StandsOn = 0x3D65F0, MapOf = 0x40;

    // what the detours work with
    public const int DataSize = 0x600, Buttons = 32, Longest = 8;
    private const int Me = 0x00, Act = 0x08, Mask = 0x10, Beat = 0x18, Pending = 0x1C, Left = 0x20, Same = 0x24, Held = 0x28, Button = 0x2C;
    private const int Driven = 0x30, Mind = 0x38, Guards = 0x3C, Control = 0x40, Lost = 0x48, Refused = 0x4C, Refusals = 0x50, Notice = 0x54, Animations = 0x58, Place = 0x1E0, Flags = 0x1E8;
    private const int Noticed = 0x60, Used = 0xE0, At = 0x160, Strings = 0x200;
    private const int MostBeats = 900, Remembered = 90, WhileBusy = 180, ShortPress = 15, AttackKinds = 1_000_000; // frames; an animation's number without its set
    private const int FirstAttack = 3000, GuardRequest = 9910;

    /// <summary>The pad's buttons as the game's action module counts them.</summary>
    public const int R1 = 0, R2 = 1, L1 = 2, L2 = 3, Step = 5, Jump = 6, Item = 7, NextRight = 9, NextLeft = 10, Skill = 16, Ultimate = 17;

    private static nint Cave(int at) => CodeCaveOffsets.Base == 0 ? 0 : CodeCaveOffsets.Base + at;
    private nint Code => Cave(CodeCaveOffsets.BodyCode);
    private static nint Data => Cave(CodeCaveOffsets.BodyData);
    private static nint Table => Cave(CodeCaveOffsets.BodyTable);

    private long _before; // the Executor's own beast, for later
    private nint _row; // the row it came with; it has a copy of its own while it is the body
    private nint _me;
    private int _lost, _refusals;

    /// <summary>Who the player is now; 0: himself.</summary>
    public nint Body { get; private set; }
    public string LastError { get; private set; } = "";

    #region Its control and its mind

    /// <summary>
    /// Before a body is made. In every frame the game chooses who drives a character: its own control, that of its mount, or, when another
    /// player's game leads it, one for what the net brings. A body made for the pad has only the first; it got nothing for the others, and the
    /// game went down on that: at once when its model lay ready before this game had the lead, or later when somebody else took it. From
    /// now on nobody loses the control he has for none.
    /// And the others have to hear where it is: the pad's control never says it, for in the Executor's own change every game ties the beast to its hero. Theirs know nothing of a creature of the tool's being
    /// somebody's body, so there it fought on from wherever its steps took it, away from the player's name.
    /// </summary>
    public bool Prepare()
    {
        LastError = "";
        if (Code == 0) return Fail("no character is in a map");
        var module = memory.BaseAddress;
        var guard = Cave(CodeCaveOffsets.BodyControlCode);
        if (!hooks.IsHookInstalled(guard))
        {
            memory.WriteBytes(Data, new byte[DataSize]);
            memory.WriteBytes(guard, KeepsControl(guard, Data, module + ControlSite + ControlOriginal.Length));
            if (!hooks.InstallHook(guard, module + ControlSite, ControlOriginal)) return Fail(hooks.LastError);
        }

        var tells = Cave(CodeCaveOffsets.BodyPlaceCode);
        if (!hooks.IsHookInstalled(tells))
        {
            memory.WriteBytes(tells, TellsPlace(tells, Data, WorldChrMan.Base, module + PlaceLine, module + FillPlace, module + IsToldHere, module + SendPlace, module + TellSite + TellOriginal.Length));
            if (!hooks.InstallHook(tells, module + TellSite, TellOriginal)) return Fail(hooks.LastError);
        }

        for (var i = 0; i < MindSites.Length; i++)
        {
            var (site, original) = MindSites[i];
            var code = Cave(CodeCaveOffsets.BodyMindCode + 0x40 * i);
            if (hooks.IsHookInstalled(code)) continue;
            memory.WriteBytes(code, Answers(code, Data, module + GetMind, module + site + original.Length, module + MindAnswered));
            if (!hooks.InstallHook(code, module + site, original)) return Fail(hooks.LastError);
        }

        return true;
    }

    /// <summary>It has just been made: from now on its script thinks it is in a fight. Without that it takes its weapon down after every
    /// blow, and no blow follows on another; and it could not walk sideways.</summary>
    public void Expect(nint body)
    {
        if (Data == 0) return;
        memory.Write(Data + Mind, InBattle);
        memory.Write(Data + Control, memory.Read<long>(body + ChrIns.ChrCtrl));
        memory.Write(Data + Driven, (long)body);
        _lost = memory.Read<int>(Data + Lost);
    }

    /// <summary>Since the last question the game wanted to give its control away: another player's game leads it.</summary>
    public bool HasLostLead()
    {
        if (Data == 0) return false;
        var now = memory.Read<int>(Data + Lost);
        var isMore = now != _lost;
        _lost = now;
        return isMore;
    }

    #endregion

    /// <summary>From now on the pad drives this creature, and the hero is out of sight. It must have been made for that
    /// (<see cref="CreatureOrder.IsBody"/>) and stand already. Several calls into the game: not on the window's thread.</summary>
    public bool Begin(nint me, nint body)
    {
        LastError = "";
        if (Body != 0) End(me);
        if (Code == 0 || me == 0 || body == 0) return Fail("no character is in a map");
        if (!Prepare()) return false;
        var mine = Module(me);
        if (mine == 0) return Fail("the game has no room for a second body yet");
        var game = memory.Game;
        if (Module(body) == 0)
        {
            if (!game.CallRva(Allocate, out var made, ModuleSize, 8, memory.Read<nint>(memory.BaseAddress + Heap)) || made == 0) return Fail(game.LastError);
            if (!game.CallRva(MakeModule, (nint)made, body) || !game.CallRva(KeepModule, memory.Read<nint>(body + ChrIns.Modules), ModulePlace, (nint)made)) return Fail(game.LastError);
        }

        var theirs = Module(body);
        if (theirs == 0) return Fail("the creature took no player");
        var animations = ModuleOf(body, TimeModule);
        if (animations == 0) return Fail("the creature has no animations");
        var place = SharedCreatures.EntryOf(memory, body);
        if (place == 0) return Fail("the creature is gone already");
        var module = memory.BaseAddress;
        memory.WriteBytes(Data, Fresh(me, ModuleOf(body, ActionModule), animations, place, ModuleOf(body, FlagModule)));
        _refusals = 0;
        Expect(body);
        memory.WriteBytes(Code, Loop(Code, Data, module + Leaves, module + GoesOff));
        if (!hooks.InstallHook(Code, module + KeepSite, KeepOriginal) || !hooks.SetCode(module + EveryHero, Everybody, OnlyExecutor, true))
        {
            var why = hooks.LastError;
            Release();
            return Fail(why);
        }

        var revives = Cave(CodeCaveOffsets.BodyReviveCode);
        memory.WriteBytes(revives, HelpsUp(revives, Data, module + ReviveOfRow));
        if (!hooks.InstallHook(revives, module + ReviveSite, ReviveOriginal))
        {
            var why = hooks.LastError;
            Release();
            return Fail(why);
        }

        LeavesNothing(body);
        if (memory.Read<nint>(memory.Read<nint>(body + ChrIns.ChrCtrl) + Turner) is var turner and not 0 && memory.Read<float>(turner + TurnerSpeed) is >= 0 and < TurnsAtLeast)
            memory.Write(turner + TurnerSpeed, TurnsAtLeast);

        _row = 0;
        if (memory.Read<nint>(body + RowHolder) is var holder and not 0 && memory.Read<nint>(holder) is var row and not 0)
        {
            var copy = memory.ReadBytes(row, RowSize);
            if (copy[MoveType] == Sits) copy[MoveType] = Walks;
            memory.WriteBytes(Cave(CodeCaveOffsets.BodyRow), copy);
            memory.Write(holder, Cave(CodeCaveOffsets.BodyRow));
            _row = row;
        }

        // a creature's script goes on from one attack into the next only when its mind asks for that; the pad has no such question
        var control = memory.Read<nint>(body + Controller);
        var table = memory.ReadBytes(memory.Read<nint>(control) - 8, TableSize);
        BitConverter.GetBytes((long)(module + ReturnsTrue)).CopyTo(table, 8 + AsksForCombo);
        memory.WriteBytes(Table, table);
        memory.Write(control, Table + 8);

        Play(me, Unseen);
        _before = memory.Read<long>(mine + BeastName);
        memory.Write(theirs + PlayerName, memory.Read<long>(me + NetHandle));
        memory.Write(mine + BeastName, memory.Read<long>(body + NetHandle));
        memory.SetBitValue(body + Marks, IsDriven, true);
        memory.Write(mine + BeastMode, (byte)1);
        memory.Write(theirs + IsStuck, (byte)0);
        memory.Write(mine + BeastCamera, (byte)1);
        (_me, Body) = (me, body);
        return true;
    }

    /// <summary>Its own copy of its row in NpcParam, which nobody else goes by; 0: it has none.</summary>
    public nint OwnRow => Body != 0 && _row != 0 ? Cave(CodeCaveOffsets.BodyRow) : 0;

    /// <summary>What the loop starts with: no button does anything yet.</summary>
    /// <param name="place">Where the game's own list names the body.</param>
    public static byte[] Fresh(nint me, nint action, nint animations, nint place, nint flags)
    {
        var data = new byte[DataSize];
        BitConverter.GetBytes((long)me).CopyTo(data, Me);
        BitConverter.GetBytes((long)action).CopyTo(data, Act);
        BitConverter.GetBytes((long)animations).CopyTo(data, Animations);
        BitConverter.GetBytes((long)place).CopyTo(data, Place);
        BitConverter.GetBytes((long)flags).CopyTo(data, Flags);
        data.AsSpan(Strings, Buttons * Longest * 4).Fill(0xFF);
        return data;
    }

    /// <summary>The hero is himself again, where the creature stands. The creature stays; without a pad it does nothing any more.</summary>
    public void End(nint me)
    {
        nint body;
        lock (_hiding) // whoever hides the hero again just now ends first
        {
            if (Body == 0) return;
            body = Body;
            Body = 0;
        }

        if (_row != 0 && SharedCreatures.EntryOf(memory, body) != 0 && memory.Read<nint>(body + RowHolder) is var holder and not 0 && memory.Read<nint>(holder) == Cave(CodeCaveOffsets.BodyRow)) memory.Write(holder, _row);
        if (me == _me && Module(me) is var mine and not 0)
        {
            memory.Write(mine + BeastCamera, (byte)0);
            memory.Write(mine + BeastMode, (byte)0);
            memory.Write(mine + BeastName, _before);
            if (Module(body) is var theirs and not 0 && memory.Read<long>(theirs + PlayerName) == memory.Read<long>(me + NetHandle))
            {
                memory.SetBitValue(body + Marks, IsDriven, false);
                memory.Write(theirs + PlayerName, -1L);
            }

            Play(me, Seen);
        }

        Release();
    }

    /// <summary>Another map, or the game is gone: both are not there any more.</summary>
    public void Forget()
    {
        if (Body == 0) return;
        Body = 0;
        if (memory.IsAttached) Release();
    }

    /// <summary>The guard of its control stays: the creature is there for some more frames.</summary>
    private void Release()
    {
        if (Code == 0) return;
        hooks.UninstallHook(Code);
        hooks.UninstallHook(Cave(CodeCaveOffsets.BodyReviveCode));
        hooks.SetCode(memory.BaseAddress + EveryHero, Everybody, OnlyExecutor, false);
        memory.Write(Data + Driven, 0L);
    }

    /// <summary>Several times a second: the game sees that the tool is still there, and the hero stays out of sight. False: the game has
    /// ended it by itself.</summary>
    public bool Keep(nint me)
    {
        if (Body == 0) return true;
        memory.Write(Data + Beat, 0);
        if (SharedCreatures.EntryOf(memory, Body) != 0) LeavesNothing(Body);
        if (me != _me || Module(me) is not (var mine and not 0) || memory.Read<byte>(mine + BeastMode) != 1) return false;
        if (memory.Read<byte>(mine + BeastCamera) == 0) memory.Write(mine + BeastCamera, (byte)1); // one of the hero's animations has taken it back
        return true;
    }

    /// <summary>When it falls it leaves no loot and no runes: the game thinks it has given them. In the others' games it is a raised creature, which leaves none anyway.</summary>
    private void LeavesNothing(nint body)
    {
        if ((memory.Read<byte>(body + GivenFlags) & HasGivenAll) != HasGivenAll) memory.SetBitValue(body + GivenFlags, HasGivenAll, true);
    }

    /// <summary>He has to stand unseen again: the animation has run out, or something has pushed him out of it.</summary>
    public bool IsSeen(nint me) => Body != 0 && memory.Read<int>(ModuleOf(me, ActionModule) + ActionAnimation) != Unseen;

    /// <summary>Unseen, he touches no ground, and only from the ground does he get the number of the map he is on. His place goes to the others as a point on that map: when they no
    /// longer have the map loaded on which he turned, their games stop him where he is, in full sight, while his creature walks on.</summary>
    public bool IsOnOldMap(nint me) => Body != 0 && me == _me && memory.Read<int>(Body + MapOf) is var its && its != -1 && its != memory.Read<int>(me + MapOf);

    /// <summary>He stands on his creature's ground. On the game's thread, at its next frame.</summary>
    public void TakeAlong(nint me)
    {
        if (Body is not (var body and not 0) || me != _me || SharedCreatures.EntryOf(memory, body) is not (var entry and not 0)) return;
        var module = memory.BaseAddress;
        memory.Game.RunCode(SameGround(module + GroundOf, module + StandsOn, entry, body, memory.Read<nint>(WorldChrMan.Base) + WorldChrMan.PlayerIns, me));
    }

    private readonly object _hiding = new();

    /// <summary>Out of sight once more, but only while there is a body: this and the turning back run beside each other, and whoever is hidden last stays so for 100 s.</summary>
    public void Hide(nint me)
    {
        lock (_hiding)
            if (Body != 0) Play(me, Unseen);
    }

    /// <summary>No body, and the hero is out of sight all the same: something came between when he turned back, or the tool was closed as a creature. The Executor's own beast hides him too.</summary>
    public bool IsLeftUnseen(nint me) => Body == 0 && memory.Read<int>(ModuleOf(me, ActionModule) + ActionAnimation) == Unseen && Module(me) is var mine && (mine == 0 || memory.Read<byte>(mine + BeastMode) == 0);

    /// <summary>He fades in.</summary>
    public void Show(nint me)
    {
        lock (_hiding)
            if (Body == 0) Play(me, Seen);
    }

    /// <summary>On the game's thread, at its next frame.</summary>
    public void Play(nint who, int animation) => memory.Game.CallRva(RequestAnimation, ModuleOf(who, EventModule), memory.Game.Scratch(animation), 0);

    /// <summary>What a creature does now, without the number of its set of moves.</summary>
    public int AnimationOf(nint who) => memory.Read<int>(ModuleOf(who, TimeModule) + BodyAnimation) is var a && a > 0 ? a % AttackKinds : a;

    /// <summary>What its body does now, with the number of the set, and for how many seconds already; the time is null when this frame's entries do not tell.</summary>
    public (int Animation, float? Time) MoveOf(nint who)
    {
        var module = ModuleOf(who, TimeModule);
        return module == 0 ? (-1, null) : MoveIn(memory.ReadBytes(module, BodyAnimation + sizeof(int)));
    }

    /// <param name="module">The module of a creature's animations, up to the number of what its body does.</param>
    public static (int Animation, float? Time) MoveIn(ReadOnlySpan<byte> module)
    {
        var animation = BitConverter.ToInt32(module[BodyAnimation..]);
        int first = BitConverter.ToInt32(module[FirstRun..]), last = BitConverter.ToInt32(module[LastRun..]);
        if (first is < 0 or >= RunCount || last is < 0 or >= RunCount) return (animation, null);
        for (var i = first; i != last; i = (i + 1) % RunCount)
        {
            var run = module.Slice(Runs + RunSize * i, RunSize);
            if (BitConverter.ToInt32(run) == animation && BitConverter.ToSingle(run[RunTo..]) is var time and >= 0 and < 600) return (animation, time);
        }

        return (animation, null);
    }

    #region Attacks

    /// <summary>Which of its sets of moves it uses now: 0 at first, most often another one after a change of its phase.</summary>
    public int SetOf(nint who)
    {
        var set = memory.Read<nint>(memory.Read<nint>(who + ChrIns.ChrCtrl) + AnimationSet);
        return set == 0 ? 0 : Math.Max(0, memory.Read<int>(set + SetShift)) / AttackKinds;
    }

    /// <summary>Which of these animations it has in its present set. Asks the game for all of them in one frame: not on the window's thread.</summary>
    /// <returns>null: the game gave no answer.</returns>
    public HashSet<int>? WhichOf(nint who, IReadOnlyList<int> animations)
    {
        if (animations.Count == 0) return [];
        var game = memory.Game;
        var (list, answers) = (game.Scratch<int>(animations.ToArray()), game.Room(animations.Count + 8));
        if (!game.RunCode(Asks(memory.BaseAddress + HasAnimation, game.Scratch((long)who), who, list, answers, animations.Count))) return null;
        var there = memory.ReadBytes(answers, animations.Count);
        return animations.Where((_, i) => there[i] != 0).ToHashSet();
    }

    /// <summary>What each button does from now on: a string of attacks, one after the other. A button that is not named does nothing.</summary>
    /// <param name="guards">The left hand's key raises its shield as long as it is held.</param>
    /// <param name="notice">Buttons that only tell the tool that they were pressed (<see cref="Presses"/>).</param>
    public void Assign(IReadOnlyDictionary<int, int[]> strings, bool guards = false, params int[] notice)
    {
        if (Body == 0) return;
        memory.Write(Data + Mask, 0L);
        var all = new int[Buttons * Longest];
        Array.Fill(all, -1);
        var mask = 0L;
        foreach (var (button, attacks) in strings.Where(s => s.Key is >= 0 and < Buttons && s.Value.Length > 0))
        {
            attacks.Take(Longest).ToArray().CopyTo(all, button * Longest);
            mask |= 1L << button;
        }

        memory.WriteBytes(Data + At, new byte[Buttons * 4]);
        memory.WriteBytes(Data + Strings, System.Runtime.InteropServices.MemoryMarshal.AsBytes(all.AsSpan()).ToArray());
        memory.Write(Data + Guards, guards ? 1 : 0);
        memory.Write(Data + Notice, notice.Aggregate(0, (m, b) => m | 1 << b));
        memory.Write(Data + Mask, mask);
    }

    /// <summary>Another string for one button alone (its steps); how far it has come in it stays.</summary>
    public void Change(int button, int[] attacks)
    {
        if (Body == 0) return;
        var all = Enumerable.Repeat(-1, Longest).ToArray();
        attacks.Take(Longest).ToArray().CopyTo(all, 0);
        memory.WriteBytes(Data + Strings + 4 * Longest * button, System.Runtime.InteropServices.MemoryMarshal.AsBytes(all.AsSpan()).ToArray());
    }

    /// <summary>Every button begins its string anew.</summary>
    public void Rewind()
    {
        if (Body != 0) memory.WriteBytes(Data + At, new byte[Buttons * 4]);
    }

    /// <summary>Does this one move now, as if a key held it. The strings of the keys stay where they are.</summary>
    public void Do(int move)
    {
        if (Body == 0 || move <= 0) return;
        var now = AnimationOf(Body);
        memory.Write(Data + Button, Buttons - 1); // no key has this number: what it counts, nobody asks for
        memory.Write(Data + Pending, move);
        memory.Write(Data + Same, now == move ? 1 : 0);
        memory.Write(Data + Left, now >= FirstAttack ? WhileBusy : Remembered); // last: from now on the loop asks for it
    }

    /// <summary>A button is held.</summary>
    public bool IsDown(int button) => Body != 0 && (memory.Read<long>(ModuleOf(Body, ActionModule) + ActionDown) >> button & 1) != 0;

    private const int PhysicsModule = 0x68, HeightAt = (int)ChrIns.ChrPhysicsOffsets.Coords + sizeof(float), HasNoGravity = (int)ChrIns.ChrPhysicsOffsets.NoGravity;
    private const float JumpPull = 15; // metres a second, each second: quicker than on earth, as heroes jump

    /// <summary>How high a creature of this height jumps, in metres.</summary>
    public static float JumpOf(float height) => Math.Clamp(0.8f * height, 1.4f, 4);

    /// <summary>How long it rises, and how high it is after so many seconds.</summary>
    public static float RiseOf(float jump) => MathF.Sqrt(2 * jump / JumpPull);
    public static float HeightAfter(float jump, float seconds) => Math.Min(seconds, RiseOf(jump)) is var t ? RiseOf(jump) * JumpPull * t - JumpPull * t * t / 2 : 0;

    /// <summary>The body rises from the ground; at the top the game has it again, and it falls and lands as from any ledge. Only its height is written, so it goes on the way it runs. Some half a second: not on the window's
    /// thread. Nothing is touched unless the game's own list still names the body.</summary>
    public void Jumps(nint who, float jump)
    {
        bool IsThere() => Body == who && who != 0 && SharedCreatures.EntryOf(memory, who) != 0;
        if (!IsThere() || ModuleOf(who, PhysicsModule) is not (var physics and not 0)) return;
        var (from, had, watch) = (memory.Read<float>(physics + HeightAt), memory.Read<byte>(physics + HasNoGravity), Stopwatch.StartNew());
        memory.Write(physics + HasNoGravity, (byte)1);
        try
        {
            while (watch.Elapsed.TotalSeconds < RiseOf(jump) && IsThere() && AnimationOf(who) < FirstAttack)
            {
                memory.Write(physics + HeightAt, from + HeightAfter(jump, (float)watch.Elapsed.TotalSeconds));
                Thread.Sleep(5);
            }
        }
        finally
        {
            if (SharedCreatures.EntryOf(memory, who) != 0) memory.Write(physics + HasNoGravity, had);
        }
    }

    /// <summary>A button's attack waits for its moment.</summary>
    public bool IsWaiting => Body != 0 && memory.Read<int>(Data + Left) > 0;

    /// <summary>How often each button's attack has begun.</summary>
    public int[] Uses() => Body == 0 ? new int[Buttons] : memory.ReadArray<int>(Data + Used, Buttons);

    /// <summary>How often each of the buttons that only tell the tool was pressed.</summary>
    public int[] Presses() => Body == 0 ? new int[Buttons] : memory.ReadArray<int>(Data + Noticed, Buttons);

    /// <summary>An attack that the creature, standing idle, has not begun although it was asked for a second and a half; 0: none since the last question.</summary>
    public int TakeRefused()
    {
        if (Body == 0 || memory.Read<int>(Data + Refusals) is var now && now == _refusals) return 0;
        _refusals = now;
        return memory.Read<int>(Data + Refused);
    }

    #endregion

    #region Machine code

    /// <summary>The hero gets the creature's ground, if both are still there and it touches one.</summary>
    /// <param name="entry">Where the game's own list names the creature.</param>
    /// <param name="player">Where the game names the player's hero.</param>
    public static byte[] SameGround(nint groundOf, nint standsOn, nint entry, nint body, nint player, nint me) => Made(0, c =>
    {
        var end = c.CreateLabel();
        c.sub(rsp, 0x28);
        c.mov(rcx, (ulong)body);
        c.mov(rax, (ulong)entry);
        c.cmp(__qword_ptr[rax], rcx);
        c.jne(end);
        c.mov(rdx, (ulong)me);
        c.mov(rax, (ulong)player);
        c.cmp(__qword_ptr[rax], rdx);
        c.jne(end);
        c.mov(rax, (ulong)groundOf);
        c.call(rax);
        c.test(rax, rax);
        c.je(end);
        c.mov(rdx, rax);
        c.mov(rcx, (ulong)me);
        c.mov(rax, (ulong)standsOn);
        c.call(rax);
        c.Label(ref end);
        c.add(rsp, 0x28);
        c.ret();
    });

    /// <summary>Instead of taking a character's control away for none (rdx = 0), nothing is done; for the player's own body it is counted.</summary>
    public static byte[] KeepsControl(nint at, nint data, nint goOn) => Made(at, c =>
    {
        Label none = c.CreateLabel(), end = c.CreateLabel();
        c.test(rdx, rdx);
        c.je(none);
        c.mov(__qword_ptr[rsp + 0x10], rbx);
        c.jmp((ulong)goOn);
        c.Label(ref none);
        c.mov(rax, (ulong)data);
        c.cmp(rcx, __qword_ptr[rax + Control]);
        c.jne(end);
        c.inc(__dword_ptr[rax + Lost]);
        c.Label(ref end);
        c.ret();
    });

    /// <summary>Before the pad's control (rcx) tells the others what its creature does, the player's body also tells where it is, as every creature with a mind of its own does. A name is used up by each question.</summary>
    /// <param name="world">Where the game names its world of characters.</param>
    public static byte[] TellsPlace(nint at, nint data, nint world, nint line, nint fill, nint isToldHere, nint send, nint goOn) => Made(at, c =>
    {
        Label own = c.CreateLabel(), end = c.CreateLabel();
        c.mov(rax, (ulong)data);
        c.mov(rdx, __qword_ptr[rcx + DrivenOne]);
        c.cmp(rdx, __qword_ptr[rax + Driven]);
        c.jne(own);
        c.mov(__qword_ptr[rsp + 0x08], rcx);
        c.sub(rsp, 0x38);
        Ask(line);
        c.test(rax, rax);
        c.je(end);
        c.mov(rcx, rax);
        Body(rdx);
        c.mov(rax, (ulong)fill);
        c.call(rax);
        Body(rcx);
        c.mov(rax, (ulong)isToldHere);
        c.call(rax);
        c.test(al, al);
        c.je(end);
        Ask(send);
        c.Label(ref end);
        c.add(rsp, 0x38);
        c.mov(rcx, __qword_ptr[rsp + 0x08]);
        c.Label(ref own);
        c.mov(__qword_ptr[rsp + 0x10], rbx);
        c.jmp((ulong)goOn);

        void Body(AssemblerRegister64 into)
        {
            c.mov(into, __qword_ptr[rsp + 0x40]);
            c.mov(into, __qword_ptr[into + DrivenOne]);
        }

        void Ask(nint what) // what(world, &name)
        {
            Body(rax);
            c.mov(rax, __qword_ptr[rax + NetHandle]);
            c.mov(__qword_ptr[rsp + 0x28], rax);
            c.mov(rax, (ulong)world);
            c.mov(rcx, __qword_ptr[rax]);
            c.lea(rdx, __[rsp + 0x28]);
            c.mov(rax, (ulong)what);
            c.call(rax);
        }
    });

    /// <summary>How much a creature's blow (rcx: the creature, rdx: the blow) helps up somebody near death: as its row says, but none of the player's body does nothing.</summary>
    public static byte[] HelpsUp(nint at, nint data, nint ofRow) => Made(at, c =>
    {
        var own = c.CreateLabel();
        c.mov(rax, (ulong)data);
        c.cmp(rcx, __qword_ptr[rax + Driven]);
        c.mov(rcx, rdx);
        c.jne(own);
        c.sub(rsp, 0x28);
        c.mov(rax, (ulong)ofRow);
        c.call(rax);
        c.add(rsp, 0x28);
        c.xorps(xmm1, xmm1);
        c.comiss(xmm0, xmm1);
        var says = c.CreateLabel();
        c.ja(says);
        c.mov(eax, BitConverter.SingleToInt32Bits(Revives));
        c.movd(xmm0, eax);
        c.Label(ref says);
        c.ret();
        c.Label(ref own);
        c.jmp((ulong)ofRow);
    });

    /// <summary>The body's script gets the tool's answer, everybody else's his own mind's.</summary>
    public static byte[] Answers(nint at, nint data, nint mind, nint goOn, nint answered) => Made(at, c =>
    {
        var own = c.CreateLabel();
        c.mov(rcx, __qword_ptr[rsi]);
        c.mov(rax, (ulong)data);
        c.cmp(rcx, __qword_ptr[rax + Driven]);
        c.jne(own);
        c.mov(edi, __dword_ptr[rax + Mind]);
        c.jmp((ulong)answered);
        c.Label(ref own);
        c.mov(rax, (ulong)mind);
        c.call(rax);
        c.jmp((ulong)goOn);
    });

    /// <summary>Asks the game for a list of animations: a byte for each.</summary>
    public static byte[] Asks(nint has, nint context, nint who, nint list, nint answers, int count) => Made(0, c =>
    {
        var next = c.CreateLabel();
        c.push(rbx);
        c.push(rsi);
        c.push(rdi);
        c.sub(rsp, 0x20);
        c.mov(rbx, (ulong)list);
        c.mov(rsi, (ulong)answers);
        c.mov(edi, count);
        c.Label(ref next);
        c.mov(rcx, (ulong)context);
        c.mov(rdx, (ulong)who);
        c.mov(r8, rbx);
        c.mov(rax, (ulong)has);
        c.call(rax);
        c.mov(__byte_ptr[rsi], al);
        c.add(rbx, 4);
        c.inc(rsi);
        c.dec(edi);
        c.jne(next);
        c.add(rsp, 0x20);
        c.pop(rdi);
        c.pop(rsi);
        c.pop(rbx);
        c.ret();
    });

    /// <summary>
    /// Runs once a frame inside the game, where it asks whether the hero's animation still holds the beast (rdi: the module of whoever is
    /// asked, al: the answer). For this player the answer is yes, as long as the tool gives a sign of life. Then a newly pressed button
    /// becomes the next attack of its string, where the game's own creatures find what their mind has chosen. It is remembered until the
    /// attack begins: a second and a half, twice as long while the creature is still busy with the last one. When it begins, the next one of the
    /// string is ready. The key for steps is also the one for running: only a short press counts, when it ends.
    /// The game may have taken the body away since the last frame (another map, the hero's death): then its memory is somebody else's by now, and
    /// one number written there ends the game some time later. So nothing is touched unless the game's own list still names the body.
    /// And it turns quickly (<see cref="TurnsAtLeast"/>).
    /// </summary>
    public static byte[] Loop(nint at, nint data, nint leave, nint off) => Made(at, c =>
    {
        Label toLeave = c.CreateLabel(), toOff = c.CreateLabel(), noticed = c.CreateLabel(), up = c.CreateLabel(), pressed = c.CreateLabel(), isBusy = c.CreateLabel(), held = c.CreateLabel(), put = c.CreateLabel(),
            turns = c.CreateLabel(), isSame = c.CreateLabel(), isClosed = c.CreateLabel(), began = c.CreateLabel(), anew = c.CreateLabel(), kept = c.CreateLabel(), gaveUp = c.CreateLabel(), none = c.CreateLabel(), nothing = c.CreateLabel();
        c.test(al, al);
        c.jne(toLeave);
        c.cmp(__byte_ptr[rdi + BeastMode], al);
        c.je(toLeave);
        c.mov(r11, (ulong)data);
        c.mov(rcx, __qword_ptr[rdi + ModuleOwner]);
        c.cmp(rcx, __qword_ptr[r11 + Me]);
        c.jne(toOff);
        c.inc(__dword_ptr[r11 + Beat]);
        c.cmp(__dword_ptr[r11 + Beat], MostBeats);
        c.ja(toOff);
        c.mov(rcx, __qword_ptr[r11 + Place]);
        c.test(rcx, rcx);
        c.je(toLeave);
        c.mov(rcx, __qword_ptr[rcx]);
        c.test(rcx, rcx);
        c.je(toLeave);
        c.cmp(rcx, __qword_ptr[r11 + Driven]);
        c.jne(toLeave);
        c.mov(r8, __qword_ptr[r11 + Act]);
        c.test(r8, r8);
        c.je(toLeave);

        // while it stands or walks it turns quickly, whatever its animation says; in a blow that number belongs to the blow
        Current(c);
        c.cmp(edx, FirstAttack);
        c.jae(turns);
        c.mov(rax, __qword_ptr[r11 + Flags]);
        c.test(rax, rax);
        c.je(turns);
        c.mov(ecx, BitConverter.SingleToInt32Bits(TurnsAtLeast));
        c.cmp(__dword_ptr[rax + AnimationTurns], ecx); // as whole numbers without a sign: -1 is above all others
        c.jae(turns);
        c.mov(__dword_ptr[rax + AnimationTurns], ecx);
        c.Label(ref turns);

        c.mov(rax, __qword_ptr[r8 + ActionFresh]);
        c.mov(ecx, __dword_ptr[r11 + Notice]);
        c.and(ecx, eax);
        c.je(noticed);
        c.bsf(ecx, ecx);
        c.inc(__dword_ptr[r11 + rcx * 4 + Noticed]);
        c.Label(ref noticed);
        c.btr(rax, Step);
        c.mov(rdx, __qword_ptr[r8 + ActionDown]);
        c.bt(rdx, Step);
        c.jae(up); // no carry: the key is up
        c.inc(__dword_ptr[r11 + Held]);
        c.jmp(pressed);
        c.Label(ref up);
        c.mov(edx, __dword_ptr[r11 + Held]);
        c.mov(__dword_ptr[r11 + Held], 0);
        c.dec(edx); // never pressed: a huge number
        c.cmp(edx, ShortPress);
        c.jae(pressed);
        c.bts(rax, Step);

        c.Label(ref pressed);
        c.and(rax, __qword_ptr[r11 + Mask]);
        c.je(held);
        c.bsf(r9, rax);
        c.mov(edx, __dword_ptr[r11 + r9 * 4 + At]);
        c.lea(ecx, __[rdx + r9 * Longest]);
        c.mov(r10d, __dword_ptr[r11 + rcx * 4 + Strings]);
        c.test(r10d, r10d);
        c.js(held);
        c.mov(__dword_ptr[r11 + Button], r9d);
        c.mov(__dword_ptr[r11 + Pending], r10d);
        c.mov(__dword_ptr[r11 + Same], 0);
        Current(c);
        c.mov(ecx, WhileBusy);
        c.cmp(edx, FirstAttack);
        c.jae(isBusy);
        c.mov(ecx, Remembered);
        c.Label(ref isBusy);
        c.mov(__dword_ptr[r11 + Left], ecx);
        c.cmp(edx, r10d);
        c.jne(held);
        c.mov(__dword_ptr[r11 + Same], 1); // it is just doing that: it begins again when its time for another attack comes and has gone

        c.Label(ref held);
        c.cmp(__dword_ptr[r11 + Left], 0);
        c.je(none);
        c.dec(__dword_ptr[r11 + Left]);
        c.je(gaveUp);
        c.mov(r10d, __dword_ptr[r11 + Pending]);
        Current(c);
        c.cmp(edx, r10d);
        c.je(isSame);
        c.mov(__dword_ptr[r11 + Same], 0);
        c.Label(ref put);
        c.mov(__dword_ptr[r8 + ActionAttack], r10d);
        c.jmp(toLeave);
        c.Label(ref isSame);
        c.cmp(__dword_ptr[r11 + Same], 0);
        c.je(began);
        c.test(__dword_ptr[r8 + ActionWindows], GoesOn);
        c.je(isClosed);
        c.mov(__dword_ptr[r11 + Same], 2);
        c.jmp(put);
        c.Label(ref isClosed);
        c.cmp(__dword_ptr[r11 + Same], 2);
        c.jne(put);

        c.Label(ref began);
        c.mov(r9d, __dword_ptr[r11 + Button]);
        c.inc(__dword_ptr[r11 + r9 * 4 + Used]);
        c.mov(edx, __dword_ptr[r11 + r9 * 4 + At]);
        c.inc(edx);
        c.cmp(edx, Longest);
        c.jae(anew);
        c.lea(ecx, __[rdx + r9 * Longest]);
        c.cmp(__dword_ptr[r11 + rcx * 4 + Strings], 0);
        c.jge(kept);
        c.Label(ref anew);
        c.xor(edx, edx);
        c.Label(ref kept);
        c.mov(__dword_ptr[r11 + r9 * 4 + At], edx);
        c.mov(__dword_ptr[r11 + Left], 0);
        c.jmp(none);
        c.Label(ref gaveUp);
        Current(c);
        c.cmp(edx, FirstAttack);
        c.jae(none);
        c.mov(ecx, __dword_ptr[r11 + Pending]);
        c.mov(__dword_ptr[r11 + Refused], ecx);
        c.inc(__dword_ptr[r11 + Refusals]);

        c.Label(ref none);
        c.cmp(__dword_ptr[r11 + Guards], 0);
        c.je(nothing);
        c.test(__dword_ptr[r8 + ActionDown], 1 << L1);
        c.je(nothing);
        c.mov(__dword_ptr[r8 + ActionAttack], GuardRequest);
        c.jmp(toLeave);
        c.Label(ref nothing);
        c.mov(__dword_ptr[r8 + ActionAttack], -1);

        c.Label(ref toLeave);
        c.jmp((ulong)leave);
        c.Label(ref toOff);
        c.jmp((ulong)off);

        static void Current(Assembler c) // edx = the animation's number without its set
        {
            c.mov(rax, __qword_ptr[r11 + Animations]);
            c.mov(eax, __dword_ptr[rax + BodyAnimation]);
            c.xor(edx, edx);
            c.mov(ecx, AttackKinds);
            c.div(ecx);
        }
    });

    private static byte[] Made(nint at, Action<Assembler> write)
    {
        var c = new Assembler(64);
        write(c);
        using var stream = new MemoryStream();
        c.Assemble(new StreamCodeWriter(stream), (ulong)at);
        return stream.ToArray();
    }

    #endregion

    private nint Module(nint who) => ModuleOf(who, BeastModule);
    private nint ModuleOf(nint who, int module) => who == 0 || memory.Read<nint>(who + ChrIns.Modules) is not (var all and not 0) ? 0 : memory.Read<nint>(all + module);

    private bool Fail(string why)
    {
        LastError = why;
        return false;
    }
}
