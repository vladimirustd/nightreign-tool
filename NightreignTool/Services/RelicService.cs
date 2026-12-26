using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NightreignTool.Interfaces;
using NightreignTool.Memory;
using static NightreignTool.Memory.Offsets;

namespace NightreignTool.Services;

/// <summary>A relic the player owns. <see cref="Index"/> is its place in the bag, <see cref="Handle"/> its number in the save.</summary>
public sealed record OwnedRelic(int Index, uint Handle, int Id, int[] Effects, int[] Curses);

/// <summary>A preset of the Relic Rites; <see cref="Place"/> is where it lies in the save.</summary>
public sealed record RelicPreset(int Place, int Hero, string Name, int Vessel, uint[] Relics, int Recency);

/// <summary>Relics, vessels and presets of the running game, changed the way the Relic Rites menu does it, at any time.</summary>
public sealed class RelicService(IMemoryService memory)
{
    // game 1.3.3
    private const int Equip = 0x1F3430, SetVesselRelics = 0x1DFDC0, ChooseVessel = 0x1DFE00, FillSlots = 0x20D8B0, RefreshPlayer = 0x670070, States = 0x3C131C8;
    private const int Bag = 0x1D8, Slots = Bag + 8, List = Bag + 0x1C8, Hero = 0xC7, Loadouts = 0x6F8;
    private const int FirstRelicSlot = 0x1A, EntrySize = 20, StateSize = 0x4C, RelicKind = 0xC;
    private const int PresetSize = 80, Presets = 100;
    public const int SlotCount = 6, NoEffect = -1;

    public string LastError { get; private set; } = "";
    private GameThread Game => memory.Game;
    private nint Player => memory.FollowPointers(GameDataMan.Base, [GameDataMan.PlayerGameData], true);
    private nint Book => Player is var p and not 0 ? memory.Read<nint>(p + Loadouts) : 0;

    public bool IsReady => Player != 0 && Book != 0;
    public int CurrentHero => Player is var p and not 0 ? memory.Read<byte>(p + Hero) : 0;

    #region Reading

    /// <summary>Every relic in the bag.</summary>
    public List<OwnedRelic> Owned()
    {
        var all = new List<OwnedRelic>();
        var player = Player;
        if (player == 0) return all;
        int first = memory.Read<int>(player + List + 0x1C), last = memory.Read<int>(player + List + 0x70), count = last + 1 - first;
        var entries = memory.Read<nint>(player + List + 0x30);
        var states = memory.Read<nint>(memory.BaseAddress + States);
        if (entries == 0 || states == 0 || count is <= 0 or > 10000) return all;
        var bytes = memory.ReadBytes(entries, count * EntrySize);
        for (var i = 0; i < count; i++)
        {
            var handle = BitConverter.ToUInt32(bytes, i * EntrySize);
            if (handle >> 28 != RelicKind) continue;
            var state = memory.Read<nint>(states + 8 + 8 * (nint)(handle & 0xFFFF));
            if (state == 0) continue;
            var s = memory.ReadBytes(state, StateSize);
            if (BitConverter.ToUInt32(s, 8) != handle) continue;
            int[] Three(int at) => [BitConverter.ToInt32(s, at), BitConverter.ToInt32(s, at + 4), BitConverter.ToInt32(s, at + 8)];
            all.Add(new OwnedRelic(first + i, handle, BitConverter.ToInt32(s, 0xC) & 0x0FFFFFFF, Three(0x18), Three(0x40)));
        }

        return all;
    }

    /// <summary>The places in the bag of the six relics in use, -1 for an empty slot.</summary>
    public int[] InUse() => Player is var p and not 0 ? memory.ReadArray<int>(p + Slots + 4 * FirstRelicSlot, SlotCount) : [-1, -1, -1, -1, -1, -1];

    public List<RelicPreset> AllPresets()
    {
        var book = Book;
        if (book == 0) return [];
        var at = PresetsAt(book);
        return ReadPresets(memory.ReadBytes(at, PresetSize * Presets));
    }

    private static nint PresetsAt(nint book) => book + 0x30 + 7 & ~7;

    public static List<RelicPreset> ReadPresets(byte[] bytes)
    {
        var all = new List<RelicPreset>();
        for (var i = 0; i < bytes.Length / PresetSize; i++)
        {
            var b = bytes.AsSpan(i * PresetSize, PresetSize);
            if (b[0] == 0) continue;
            var name = Encoding.Unicode.GetString(b[4..0x28]);
            var relics = new uint[SlotCount];
            for (var k = 0; k < SlotCount; k++) relics[k] = BinaryPrimitives.ReadUInt32LittleEndian(b[(0x30 + 4 * k)..]);
            all.Add(new RelicPreset(i, b[1], name.IndexOf('\0') is var end and >= 0 ? name[..end] : name, BinaryPrimitives.ReadInt32LittleEndian(b[0x2C..]), relics, b[3]));
        }

        return all;
    }

    /// <summary>The vessel a hero uses, 0 when unknown.</summary>
    public int VesselOf(int hero) => HeroNode(hero) is var n and not 0 ? memory.Read<int>(n + 0x2C) : 0;

    // the heroes lie in a sorted tree: +0 left, +8 parent, +0x10 right, +0x19 the end, +0x20 the key
    private nint HeroNode(int hero)
    {
        var book = Book;
        if (book == 0) return 0;
        var node = memory.Read<nint>(memory.Read<nint>(book + 0x20) + 8);
        for (var steps = 0; node != 0 && steps < 32 && memory.Read<byte>(node + 0x19) == 0; steps++)
        {
            int key = memory.Read<byte>(node + 0x20);
            if (key == hero) return node;
            node = memory.Read<nint>(node + (hero < key ? 0 : 0x10));
        }

        return 0;
    }

    #endregion

    #region Changing

    /// <summary>Puts a relic of the bag into a slot for now: the vessel in the save stays as it is. -1 empties the slot.</summary>
    public bool Use(int slot, int index)
    {
        var player = Ready();
        if (player == 0) return false;
        if (index >= 0 && InUse() is var now && Array.IndexOf(now, index) is var other && other >= 0 && other != slot && !Put(player, other, now[slot])) return false; // one relic, one slot: they change places
        return Put(player, slot, index) && Refresh();
    }

    private bool Put(nint player, int slot, int index) => Game.CallRva(Equip, player + Bag, FirstRelicSlot + slot, index, 0) || Fail(Game.LastError);

    /// <summary>All six at once, for now.</summary>
    public bool Use(IReadOnlyList<int> indexes)
    {
        var player = Ready();
        if (player == 0) return false;
        for (var i = 0; i < SlotCount; i++) if (!Put(player, i, -1)) return false;
        for (var i = 0; i < SlotCount; i++) if (indexes[i] >= 0 && !Put(player, i, indexes[i])) return false;
        return Refresh();
    }

    /// <summary>What Relic Rites does with a vessel or a preset: the hero's vessel changes in the save too.</summary>
    public bool Choose(int vessel, uint[]? relics)
    {
        var player = Ready();
        if (player == 0) return false;
        var book = Book;
        var hero = CurrentHero;
        if (relics != null && !Game.CallRva(SetVesselRelics, book, vessel, Game.Scratch<uint>(relics), hero)) return Fail(Game.LastError);
        if (!Game.CallRva(ChooseVessel, book, hero, vessel)) return Fail(Game.LastError);
        return FromVessel();
    }

    /// <summary>Back to what the vessel in the save holds.</summary>
    public bool FromVessel()
    {
        var player = Ready();
        return player != 0 && (Game.CallRva(FillSlots, player) || Fail(Game.LastError)) && Refresh();
    }

    /// <summary>A new relic for the bag, and so for the save. Gives its place in the bag, or -1.</summary>
    public int Make(int id, int[] effects, int[] curses)
    {
        if (Ready() == 0) return -1;
        var before = Owned().Select(r => r.Handle).ToHashSet();
        var item = Game.Room(0x60);
        if (!Game.Call(Functions.InitItemStruct, item)) return Refuse(Game.LastError);
        memory.WriteBytes(item, Item(memory.ReadBytes(item, 0x50), id, effects, curses));
        var o = Game.Room(16);
        if (!Game.Call(Functions.AcquireItem, out var taken, memory.Read<nint>(MapItemManImpl.Base), item, 0, o, o + 8, o + 12)) return Refuse(Game.LastError);
        if ((taken & 0xFF) == 0) return Refuse("the game did not take it: the relic box may be full");
        return Owned().FirstOrDefault(r => !before.Contains(r.Handle))?.Index ?? Refuse("the new relic is not in the bag");
    }

    /// <summary>The game's item order (0x50 bytes) for one relic.</summary>
    public static byte[] Item(byte[] blank, int id, int[] effects, int[] curses)
    {
        var b = (byte[])blank.Clone();
        void Put(int at, int v) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(at), v);
        Put(0, unchecked((int)0x80000000) | id);
        Put(4, -1);
        for (var i = 0; i < 3; i++)
        {
            Put(8 + 4 * i, effects[i] > 0 ? effects[i] : NoEffect);
            Put(0x30 + 4 * i, curses[i] > 0 ? curses[i] : NoEffect);
        }

        Put(0x48, unchecked((int)0xFFFF0001)); // one of it
        Put(0x4C, 0);
        return b;
    }

    private bool Refresh()
    {
        var me = memory.Read<nint>(memory.Read<nint>(WorldChrMan.Base) + WorldChrMan.PlayerIns);
        return me != 0 && Game.CallRva(RefreshPlayer, me) || Fail(Game.LastError);
    }

    private nint Ready()
    {
        LastError = "";
        if (IsReady) return Player;
        Fail("no character is in a map");
        return 0;
    }

    private bool Fail(string why)
    {
        LastError = why;
        return false;
    }

    private int Refuse(string why)
    {
        LastError = why;
        return -1;
    }

    #endregion
}
