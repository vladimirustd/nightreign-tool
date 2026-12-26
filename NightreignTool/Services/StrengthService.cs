using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NightreignTool.GameData;
using NightreignTool.Interfaces;
using NightreignTool.Memory;
using Iced.Intel;
using static NightreignTool.Memory.Offsets;
using static Iced.Intel.AssemblerRegisters;

namespace NightreignTool.Services;

/// <summary>What the status screen says of the hero, with his level, weapon, relics and whatever else works on him now.</summary>
/// <param name="Attack">The attack power of the weapon in his hand, all kinds of damage together.</param>
/// <param name="Defense">Physical, against slashes, blows and thrusts, then magic, fire, lightning, holy.</param>
/// <param name="Taken">In the same order: the share of a hit that he takes (1: all of it).</param>
/// <param name="Resistance">Poison, rot, bleeding, death blight, frost, sleep, madness.</param>
/// <param name="Rates">What relics and other effects make of his damage beside the attack power, which does not show them: physical, magic, fire, lightning, holy.</param>
public sealed record HeroNumbers(int MaxHp, int Attack, int[] Defense, float[] Taken, int[] Resistance, float[] Rates);

/// <summary>How a creature that the player is shall be scaled. Each factor comes on top: of the hero's numbers, or of its own.</summary>
public sealed record BodyScale(bool IsHeros, float Health = 1, float Damage = 1, float Taken = 1, float Poise = 1, float Resistance = 1)
{
    public bool DoesNothing => !IsHeros && this == new BodyScale(false);
}

/// <summary>
/// The creature that the player is, as strong as his hero. The game asks a creature's row in NpcParam for its defense at every hit, so its own copy of that row says what the hero's status screen says,
/// less what the effects on the creature make of it. What its blows do is counted from the attack's row at one place (0x6C2EB0), before anybody's defense: there each blow of this one creature becomes the hero's
/// attack power, a harder one as much more as it is harder than the creature's typical one. The effects most creatures come with (an area's scaling) are left out by that.
/// </summary>
public sealed class StrengthService(IMemoryService memory, HookManager hooks)
{
    // game 1.3.3
    private const int MakeStatus = 0x82F210, ReadStatus = 0x830460, StatusSize = 0x148;
    private const int WantsAll = 0x340; // damage negation, defense, resistances; never 0x800, that one asks for memory
    private const int StatusDefense = 0xA0, StatusTaken = 0xC0, StatusResistance = 0xE0;
    private const int DefenseEffects = 0x503F40, TakenEffects = 0x503C40, EffectsOf = 0x190;
    private const int MakeHit = 0x6D17B0, MakeHitPart = 0x50EE20, HitPart = 0xFC, HitSize = 0x120, ArmOf = 0x260; // what the game notes of an attacker before it counts his blow
    private static readonly int[] HitRates = [0x90, 0xA4, 0xA8, 0xAC, 0xB0];
    private const int BlowSite = 0x6C31C7, HasRow = 0x6C31CC, HasNoRow = 0x6C31D7;
    private static readonly byte[] BlowOriginal = [0x4D, 0x85, 0xC0, 0x74, 0x0B]; // test r8,r8; je without a row

    // the hero's own data
    private const int MostHp = 0x14, AttackPowers = 0x72C, RightSlot = 0x278, Slots = 6;

    // the row in NpcParam
    private const int Physical = 0xF8, Cut = 0x1A4, Poise = 0x2A8;
    private static readonly int[] OtherDefenses = [0x100, 0x102, 0x104, 0x15E], Resistances = [0x108, 0x10A, 0x10C, 0x10E, 0x1E0, 0x126, 0x128];
    private static readonly int[] StatusResistances = [1, 4, 0, 3, 2, 5, 6]; // where the status screen has poison, rot, bleeding, death blight, frost, sleep, madness

    // the health of any character
    private const int Hp = 0x140, MostNow = 0x144, BaseHp = 0x14C, MostPossible = 0x7FFFF;
    private static readonly int[] CountedHps = [0x148, 0x178]; // the same without some of the effects, and what it was at the last count

    // what the detour works with
    private const int Whose = 0x00, Mode = 0x08, Factors = 0x0C; // one for each kind of damage
    private const int Multiplies = 0, CountsAnew = 1;
    private static readonly int[] RowDamage = [0x50, 0x52, 0x54, 0x56, 0x188]; // physical, magic, fire, lightning, holy

    private static nint Cave(int at) => CodeCaveOffsets.Base == 0 ? 0 : CodeCaveOffsets.Base + at;
    private static nint Data => Cave(CodeCaveOffsets.StrengthData);

    private nint _who;
    private byte[] _own = []; // its row as the game has it
    private int _ownBase; // its health before any effect
    private BodyScale? _scale;
    private readonly object _gate = new();
    private int _turn; // each creature is one: whoever still counts for the last one does not write any more

    public string LastError { get; private set; } = "";

    /// <summary>What was read last; null: nothing yet.</summary>
    public HeroNumbers? Hero { get; private set; }

    #region The hero

    /// <summary>Reads the status screen's numbers of the hero, and what the effects on this creature make of its defense. On the game's thread, in one frame: not on the window's.</summary>
    private (HeroNumbers Hero, float[] Rates, float[] Taken)? Look(nint body)
    {
        var mine = memory.Read<nint>(memory.Read<nint>(GameDataMan.Base) + GameDataMan.PlayerGameData);
        if (mine == 0) return Fail("no hero is there");
        var game = memory.Game;
        var status = game.Room(StatusSize);
        var rates = game.Scratch<float>(1, 1, 1, 1, 1, 0, 0, 0, 0, 0);
        var taken = game.Scratch<float>(1, 1, 1, 1, 1, 1, 1, 1);
        var hit = game.Scratch(FreshHit());
        var module = memory.BaseAddress;
        if (!game.RunCode(Asks(module, status, mine, body + EffectsOf, rates, taken, hit, memory.Read<nint>(WorldChrMan.Base) + WorldChrMan.PlayerIns))) return Fail(game.LastError);
        var b = memory.ReadBytes(status, StatusSize);
        int I(int at, int i) => BitConverter.ToInt32(b, at + 4 * i);
        var hero = new HeroNumbers(memory.Read<int>(mine + MostHp), AttackOf(memory.ReadArray<int>(mine + AttackPowers, Slots), memory.Read<int>(mine + RightSlot)),
            [.. Enumerable.Range(0, 8).Select(i => I(StatusDefense, i))], [.. Enumerable.Range(0, 8).Select(i => BitConverter.ToSingle(b, StatusTaken + 4 * i))], [.. StatusResistances.Select(i => I(StatusResistance, i))],
            [.. HitRates.Select(at => memory.Read<float>(hit + at) is > 0 and < 100 and var rate ? rate : 1)]);
        return (hero, memory.ReadArray<float>(rates, 10), memory.ReadArray<float>(taken, 8));

        (HeroNumbers, float[], float[])? Fail(string why)
        {
            LastError = why;
            return null;
        }
    }

    /// <summary>As the game makes it before it notes anything: nothing asked, every rate 1.</summary>
    private static byte[] FreshHit()
    {
        var hit = new byte[HitSize];
        for (var at = 0x6C; at <= 0xB0; at += 4) BitConverter.GetBytes(1f).CopyTo(hit, at);
        for (var at = 0xCC; at <= 0xE0; at += 4) BitConverter.GetBytes(1f).CopyTo(hit, at);
        foreach (var (at, value) in new[] { (0x08, -1), (0xE4, 0x10), (0xE8, -1), (0xEC, 0x10), (0xF0, -1), (0xF4, -1) }) BitConverter.GetBytes(value).CopyTo(hit, at);
        return hit;
    }

    /// <summary>The attack power that counts: of the weapon in the right hand, or of the strongest one when that is a staff, a seal or nothing, which hit no harder than a fist.</summary>
    /// <param name="powers">Of the six slots: left, right, left, right, left, right.</param>
    public static int AttackOf(IReadOnlyList<int> powers, int rightSlot)
    {
        var hand = powers[2 * Math.Clamp(rightSlot, 0, 2) + 1];
        var best = powers.Max();
        return hand * 2 < best ? best : hand;
    }

    #endregion

    #region The creature

    /// <summary>Makes the creature that the player is as strong as it shall be; again and again, for the hero's numbers change with his weapon, his relics and his level. Not on the window's thread.</summary>
    /// <param name="row">Its own copy of its row, which nobody else has.</param>
    public bool Apply(nint body, nint row, CreatureInfo who, BodyScale scale)
    {
        LastError = "";
        var turn = _turn;
        if (Data == 0 || body == 0 || row == 0) return Fail("no creature is there");
        if (body != _who)
        {
            (_who, _own, _ownBase, _scale) = (body, memory.ReadBytes(row, BodyService.RowSize), memory.Read<int>(DataOf(body) + BaseHp), null);
        }

        if (scale.DoesNothing && _scale == null) return true; // never touched
        HeroNumbers? hero = null;
        var (rates, taken) = (Enumerable.Repeat(1f, 5).Concat(new float[5]).ToArray(), Enumerable.Repeat(1f, 8).ToArray());
        if (scale.IsHeros)
        {
            if (Look(body) is not { } look) return false;
            (hero, rates, taken) = look;
            Hero = hero;
        }

        lock (_gate)
        {
            if (turn != _turn || SharedCreatures.EntryOf(memory, body) == 0) return true; // it has gone meanwhile
            memory.WriteBytes(row, RowFor(_own, hero, scale, rates, taken, memory.ReadBytes(row, BodyService.RowSize)));
            SetHealth(body, hero?.MaxHp, scale.Health);
            SetPoise(body, _scale?.Poise ?? 1, scale.Poise);
            var typical = BlowTable.Current.Of(who.Npc).Typical;
            _scale = scale;
            return hero != null && typical > 0 ? SetBlows(body, true, [.. hero.Rates.Select(r => r * hero.Attack * scale.Damage / typical)]) : SetBlows(body, false, [.. Enumerable.Repeat(scale.Damage, RowDamage.Length)]);
        }
    }

    /// <summary>Its row with the hero's numbers. What the effects on it do is taken out, so that afterwards the hero's numbers stand there.</summary>
    /// <param name="rates">What they make of its defense: five factors, then five numbers that are added (physical, magic, fire, lightning, holy).</param>
    /// <param name="taken">And of what it takes, for the eight kinds.</param>
    /// <param name="now">What does not belong to its strength stays as it is now.</param>
    public static byte[] RowFor(byte[] own, HeroNumbers? hero, BodyScale scale, IReadOnlyList<float> rates, IReadOnlyList<float> taken, byte[] now)
    {
        var row = (byte[])now.Clone();
        void Word(int at, float value) => BitConverter.GetBytes((ushort)Math.Clamp(MathF.Round(value), 0, ushort.MaxValue)).CopyTo(row, at);
        float Bare(int kind, float whole) => rates[kind] <= 0 ? whole : MathF.Max(0, (whole - rates[5 + kind]) / rates[kind]);
        if (hero == null) own.AsSpan(Physical, 14).CopyTo(row.AsSpan(Physical));
        else
        {
            var physical = MathF.Max(1, Bare(0, hero.Defense[0]));
            Word(Physical, physical);
            for (var i = 0; i < 3; i++) BitConverter.GetBytes((short)Math.Clamp(MathF.Round(100 * (Bare(0, hero.Defense[1 + i]) / physical - 1)), -100, 1000)).CopyTo(row, Physical + 2 + 2 * i); // in per cent more
        }

        for (var i = 0; i < 4; i++) Word(OtherDefenses[i], hero == null ? BitConverter.ToUInt16(own, OtherDefenses[i]) : Bare(1 + i, hero.Defense[4 + i]));
        for (var i = 0; i < 8; i++)
            BitConverter.GetBytes((hero == null ? BitConverter.ToSingle(own, Cut + 4 * i) : hero.Taken[i] / (taken[i] <= 0 ? 1 : taken[i])) * scale.Taken).CopyTo(row, Cut + 4 * i);
        BitConverter.GetBytes(BitConverter.ToSingle(own, Poise) * scale.Poise).CopyTo(row, Poise); // the game takes the most from here in every frame
        for (var i = 0; i < 7; i++) Word(Resistances[i], (hero?.Resistance[i] ?? BitConverter.ToUInt16(own, Resistances[i])) * scale.Resistance);
        return row;
    }

    private nint DataOf(nint body) => memory.Read<nint>(memory.Read<nint>(body + ChrIns.Modules));

    /// <summary>
    /// What its health has to be before any effect, and its most with them. The game counts the most anew from the first one (0x428BF0) whenever an effect asks for it: 1395 of 1604 creatures come with an effect
    /// that makes it 0.2 to 11.8 times as much. A finished most written there was multiplied once more at each count, and cutting that back took the health with it: a few counts later any hit was the last.
    /// </summary>
    /// <param name="before">Its base now, and its most now: their share is what the effects do.</param>
    /// <param name="ownBase">Its base as it came.</param>
    /// <param name="heros">The hero's most; null: its own strength.</param>
    /// <returns>null: it is right as it is.</returns>
    public static (int Base, int Most)? HealthFor((int Base, int Most) before, int ownBase, int? heros, float times)
    {
        if (before.Base <= 0 || before.Most <= 0 || ownBase <= 0) return null;
        var rate = (double)before.Most / before.Base;
        int Whole(double value) => (int)Math.Clamp(Math.Round(value), 1, MostPossible);
        if (heros is not { } his)
        {
            var own = Whole(ownBase * (double)times);
            return own == before.Base ? null : (own, Whole(own * rate));
        }

        var most = Whole(his * (double)times);
        return Math.Abs(most - before.Most) <= rate ? null : (Whole(most / rate), most); // the game's own count of a whole base may be off by less than that
    }

    /// <summary>Another most: what it has now keeps its share of it.</summary>
    private void SetHealth(nint body, int? heros, float times)
    {
        var data = DataOf(body);
        if (data == 0) return;
        var before = (Base: memory.Read<int>(data + BaseHp), Most: memory.Read<int>(data + MostNow));
        if (HealthFor(before, _ownBase, heros, times) is not { } wanted) return;
        int Share(int value) => (int)Math.Clamp(Math.Round((double)value * wanted.Most / before.Most), 1, MostPossible);
        var now = memory.Read<int>(data + Hp);
        memory.Write(data + BaseHp, wanted.Base);
        memory.Write(data + MostNow, wanted.Most);
        foreach (var at in CountedHps)
            if (memory.Read<int>(data + at) is > 0 and var counted) memory.Write(data + at, Share(counted));
        if (now > 0) memory.Write(data + Hp, Math.Min(Share(now), wanted.Most));
    }

    /// <summary>The most comes from its row; what it has now keeps its share of it.</summary>
    private void SetPoise(nint body, float before, float times)
    {
        if (before == times || memory.Read<nint>(memory.Read<nint>(body + ChrIns.Modules) + ChrIns.ChrSuperArmorModule[1]) is not (var armor and not 0)) return;
        var now = memory.Read<float>(armor + (int)ChrIns.ChrSuperArmorOffsets.CurrentPoise);
        if (now > 0) memory.Write(armor + (int)ChrIns.ChrSuperArmorOffsets.CurrentPoise, now * times / before);
    }

    private bool SetBlows(nint body, bool countsAnew, float[] factors)
    {
        var code = Cave(CodeCaveOffsets.StrengthCode);
        if (!hooks.IsHookInstalled(code) && !countsAnew && MathF.Abs(factors[0] - 1) < 1e-4f) return true;
        for (var i = 0; i < factors.Length; i++) memory.Write(Data + Factors + 4 * i, factors[i]);
        memory.Write(Data + Mode, countsAnew ? CountsAnew : Multiplies);
        memory.Write(Data + Whose, (long)body);
        if (hooks.IsHookInstalled(code)) return true;
        var module = memory.BaseAddress;
        memory.WriteBytes(code, Blow(code, Data, module + HasRow, module + HasNoRow));
        return hooks.InstallHook(code, module + BlowSite, BlowOriginal) || Fail(hooks.LastError);
    }

    /// <summary>Nobody is scaled any more. The creature goes, so its numbers stay with it.</summary>
    public void End()
    {
        lock (_gate)
        {
            _turn++;
            (_who, _scale, Hero) = (0, null, null);
            if (Data == 0 || !memory.IsAttached) return;
            memory.Write(Data + Whose, 0L);
            hooks.UninstallHook(Cave(CodeCaveOffsets.StrengthCode));
        }
    }

    #endregion

    #region One health for both

    /// <summary>The health of both after this look. The creature's counts; what heals the hero (a relic, a teammate) heals it too. He never falls by that: when it falls he is himself again.</summary>
    /// <param name="wrote">What the tool has given the hero the last time; -1: nothing yet.</param>
    public static (int Body, int Hero) Shared(int body, int mostBody, int hero, int mostHero, int wrote)
    {
        if (body <= 0 || mostBody <= 0 || mostHero <= 0) return (body, hero);
        if (wrote >= 0 && hero > wrote) body = Math.Min(mostBody, body + (int)MathF.Round((float)(hero - wrote) * mostBody / mostHero));
        return (body, Math.Clamp((int)MathF.Round((float)body * mostHero / mostBody), 1, mostHero));
    }

    #endregion

    private bool Fail(string why)
    {
        LastError = why;
        return false;
    }

    #region Machine code

    /// <param name="effects">Where the creature has the list of its effects.</param>
    /// <param name="player">Where the game names the player's hero.</param>
    private static byte[] Asks(nint module, nint status, nint hero, nint effects, nint rates, nint shares, nint hit, nint player) => Made(0, c =>
    {
        Label end = c.CreateLabel(), nobody = c.CreateLabel();
        c.push(rbx);
        c.sub(rsp, 0x50);
        c.mov(rcx, (ulong)status);
        c.mov(rax, (ulong)(module + MakeStatus));
        c.call(rax);
        c.mov(rcx, (ulong)status);
        c.mov(rdx, (ulong)hero);
        c.mov(r8d, WantsAll);
        c.mov(rax, (ulong)(module + ReadStatus));
        c.call(rax);
        c.mov(rax, (ulong)player);
        c.mov(rbx, __qword_ptr[rax]);
        c.test(rbx, rbx);
        c.je(nobody);
        c.mov(rcx, (ulong)(hit + HitPart));
        c.mov(rax, (ulong)(module + MakeHitPart));
        c.call(rax);
        c.mov(rcx, rbx);
        c.mov(rax, __qword_ptr[rbx]);
        c.call(__qword_ptr[rax + ArmOf]);
        c.mov(__dword_ptr[rsp + 0x38], 1);
        c.mov(__qword_ptr[rsp + 0x30], 0);
        c.mov(__dword_ptr[rsp + 0x28], eax);
        c.mov(__qword_ptr[rsp + 0x20], 0);
        c.mov(r9d, -1);
        c.mov(r8d, -1);
        c.mov(rdx, rbx);
        c.mov(rcx, (ulong)hit);
        c.mov(rax, (ulong)(module + MakeHit));
        c.call(rax);
        c.Label(ref nobody);
        c.mov(rax, (ulong)effects);
        c.mov(rbx, __qword_ptr[rax]);
        c.test(rbx, rbx);
        c.je(end);
        c.mov(rcx, rbx);
        c.mov(rdx, (ulong)rates);
        c.xor(r8d, r8d);
        c.mov(rax, (ulong)(module + DefenseEffects));
        c.call(rax);
        c.mov(rcx, rbx);
        c.mov(rdx, (ulong)shares);
        c.mov(rax, (ulong)(module + TakenEffects));
        c.call(rax);
        c.Label(ref end);
        c.add(rsp, 0x50);
        c.pop(rbx);
        c.ret();
    });

    /// <summary>Where the game has just counted what a creature's blow does (rdi: five numbers; rbx: whose blow; r8: the attack's row, or none). For the one creature they are counted anew from the row, or multiplied.</summary>
    public static byte[] Blow(nint at, nint data, nint hasRow, nint hasNoRow) => Made(at, c =>
    {
        Label own = c.CreateLabel(), times = c.CreateLabel(), none = c.CreateLabel();
        c.mov(rax, (ulong)data);
        c.mov(rcx, __qword_ptr[rbx]);
        c.test(rcx, rcx);
        c.je(own);
        c.cmp(rcx, __qword_ptr[rax + Whose]);
        c.jne(own);
        c.cmp(__dword_ptr[rax + Mode], CountsAnew);
        c.jne(times);
        c.test(r8, r8);
        c.je(own);
        for (var i = 0; i < RowDamage.Length; i++)
        {
            c.movzx(ecx, __word_ptr[r8 + RowDamage[i]]);
            c.cvtsi2ss(xmm0, ecx);
            c.mulss(xmm0, __dword_ptr[rax + Factors + 4 * i]);
            c.movss(__dword_ptr[rdi + 4 * i], xmm0);
        }

        c.jmp(own);
        c.Label(ref times);
        for (var i = 0; i < RowDamage.Length; i++)
        {
            c.movss(xmm0, __dword_ptr[rdi + 4 * i]);
            c.mulss(xmm0, __dword_ptr[rax + Factors + 4 * i]);
            c.movss(__dword_ptr[rdi + 4 * i], xmm0);
        }

        c.Label(ref own);
        c.test(r8, r8);
        c.je(none);
        c.jmp((ulong)hasRow);
        c.Label(ref none);
        c.jmp((ulong)hasNoRow);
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
}
