using System;
using System.Linq;
using System.Runtime.InteropServices;
using NightreignTool.Interfaces;
using NightreignTool.Memory;
using NightreignTool.Utilities;
using static NightreignTool.Memory.Offsets;

namespace NightreignTool.Services;

/// <summary>What to do with an item that is given.</summary>
public enum GiveMode
{
    /// <summary>Into the bag; on the ground when there is no room.</summary>
    Give,

    /// <summary>Into the chosen slot; the game puts what was there on the ground.</summary>
    Replace,

    /// <summary>On the ground, where everybody in the run can take it.</summary>
    Drop
}

/// <summary>A weapon as it shall be; -2 leaves a part to the game's own roll.</summary>
public sealed record WeaponOrder(int WeaponId)
{
    public const int Roll = -2, None = -1;

    /// <summary>The preset (EquipParamCustomWeapon) a normal drop of this weapon uses, 0: none, everything not chosen stays empty.</summary>
    public int Preset { get; init; }
    public int Level { get; init; } = -1;
    public int Art { get; init; } = Roll;
    public int[] Effects { get; init; } = [Roll, Roll, Roll];
    public int[] Spells { get; init; } = [Roll, Roll];
    public bool Cursed { get; init; }
}

/// <summary>A weapon the player carries. <see cref="Handle"/> is its number in the bag; -1 stands for no effect, no spell, or the weapon's own skill.</summary>
public sealed record HeldWeapon(uint Handle, int Id, int Level, int Art, int[] Effects, int[] Spells)
{
    public bool IsSame(HeldWeapon? other) => other != null && (Handle, Id, Level, Art) == (other.Handle, other.Id, other.Level, other.Art) && Effects.SequenceEqual(other.Effects) && Spells.SequenceEqual(other.Spells);
}

/// <summary>Gives weapons, items, talismans and garb the way a pick-up does.</summary>
public sealed class ItemService(IMemoryService memory) : IItemService
{
    private const int WeaponKind = 0, TalismanKind = 2, GoodsKind = 4;
    private const int Inventory = 0x1D8, Unarmed = 110000, WeaponSlots = 6, TalismanSlots = 2, FirstTalismanIndex = 0x2B;
    private const int CopiesAtOnce = 99;

    // game 1.3.3. The bag: +8 the index of what lies in each slot, +0x1C8 the list: indexes below [+0x1C] lie at [+0x40], the others at [+0x30], 20 bytes each with the handle first, the last one is [+0x70].
    // A weapon's state (CSWepGaitemIns; the save holds the same from +8 on, 88 bytes): +8 handle, +0xC item, +0x18 the record that BuildWeapon makes: item, skill, three effects, two spells, level;
    // from +0x60 on the statuses of its effects, made from the record by the class's own step (its table, place 5).
    private const int States = 0x3C131C8, Equip = 0x1F3430, PrepareWeapon = 0x6A2E10, SlotIndexes = 8, List = 0x1C8, EntrySize = 20, WeaponHandle = 8, Record = 0x18, RecordSize = 0x20, KindBits = 0xF << 28;

    private GameThread Game => memory.Game;
    private nint MapItems => memory.Read<nint>(MapItemManImpl.Base);
    private nint Bag => memory.FollowPointers(GameDataMan.Base, [GameDataMan.PlayerGameData], true) is var data and not 0 ? data + Inventory : 0;

    /// <summary>What the last order could not do, in words ("" after success).</summary>
    public string LastError { get; private set; } = "";

    /// <summary>The weapon in each of the six slots (0: empty), 0 bottom left to 5 top right.</summary>
    public int[] WeaponsInSlots()
    {
        var bag = Bag;
        var ids = new int[WeaponSlots];
        if (bag == 0) return ids;
        for (var i = 0; i < WeaponSlots; i++)
            if (Game.Call(Functions.GetWeaponSlotItemId, out var id, bag, i) && (int)id is not (-1 or Unarmed)) ids[i] = (int)id;
        return ids;
    }

    #region What the player carries

    /// <summary>A held weapon was changed: the others' games do not know it yet.</summary>
    public event Action? Edited;

    public HeldWeapon? Held(int slot) => StateIn(slot) is var state and not 0 ? ReadHeld(memory.ReadBytes(state, Record + RecordSize)) : null;

    /// <param name="state">The first bytes of a weapon's state.</param>
    public static HeldWeapon ReadHeld(byte[] state)
    {
        int At(int at) => BitConverter.ToInt32(state, at);
        int Some(int at) => At(at) is var v and > 0 ? v : WeaponOrder.None;
        var hasRecord = (At(Record) & KindBits) == 0; // a plain weapon, such as the one a hero starts with, may have an empty one
        return new HeldWeapon(BitConverter.ToUInt32(state, 8), At(0xC) & 0x0FFFFFFF, hasRecord ? state[Record + 0x1C] : 0, Some(Record + 4), [Some(Record + 8), Some(Record + 0xC), Some(Record + 0x10)], [Some(Record + 0x14), Some(Record + 0x18)]);
    }

    /// <summary>What is written over the record: the item, the skill, the effects and the spells. The game passes over a record without an item.</summary>
    public static byte[] RecordOf(HeldWeapon w)
    {
        int Some(int id) => id > 0 ? id : WeaponOrder.None;
        return MemoryMarshal.AsBytes<int>([w.Id, Some(w.Art), .. w.Effects.Select(Some), .. w.Spells.Select(Some)]).ToArray();
    }

    public bool Change(int slot, HeldWeapon to)
    {
        if (!Ready()) return false;
        var state = StateIn(slot);
        if (state == 0 || Held(slot) is not { } now || now.Handle != to.Handle || now.Id != to.Id) return Fail("another weapon is in this slot now");
        // The game goes by a copy of the effects behind the record, which it makes when a weapon is created or loaded, and puts them on the player when the weapon comes into its slot. Out of
        // the slot first: what goes with it then are the old ones.
        var (bag, index) = (Bag, memory.Read<int>(Bag + SlotIndexes + 4 * slot));
        if (!Game.CallRva(Equip, bag, slot, -1, 0)) return Fail(Game.LastError);
        memory.WriteBytes(state + Record, RecordOf(to));
        var isMade = Game.CallRva(PrepareWeapon, state);
        var why = Game.LastError;
        if (!Game.CallRva(Equip, bag, slot, index, 0) && !Game.CallRva(Equip, bag, slot, index, 0)) return Fail("the weapon is in your bag now, not in its slot: " + Game.LastError);
        if (!isMade) return Fail(why);
        Edited?.Invoke();
        return Good();
    }

    /// <summary>Where the game keeps the weapon of a slot; 0: there is none.</summary>
    private nint StateIn(int slot)
    {
        var bag = Bag;
        if (bag == 0 || slot is < 0 or >= WeaponSlots) return 0;
        int index = memory.Read<int>(bag + SlotIndexes + 4 * slot), first = memory.Read<int>(bag + List + 0x1C), last = memory.Read<int>(bag + List + 0x70);
        if (index < 0 || index > last) return 0;
        var entries = memory.Read<nint>(bag + List + (index < first ? 0x40 : 0x30));
        var states = memory.Read<nint>(memory.BaseAddress + States);
        if (entries == 0 || states == 0) return 0;
        var handle = memory.Read<uint>(entries + EntrySize * (index < first ? index : index - first));
        if (handle >> 28 != WeaponHandle) return 0;
        var state = memory.Read<nint>(states + 8 + 8 * (nint)(handle & 0xFFFF));
        return state != 0 && memory.Read<uint>(state + 8) == handle && (memory.Read<int>(state + 0xC) & 0x0FFFFFFF) != Unarmed ? state : 0;
    }

    #endregion

    public bool GiveWeapon(WeaponOrder order, GiveMode mode, int slot = 0)
    {
        if (!Ready()) return false;

        // the preset as the game keeps it: the weapon, its art, effect and spell tables, level and curse
        Span<int> preset = stackalloc int[12];
        preset.Fill(-1);
        (preset[0], preset[1], preset[6]) = (0, order.WeaponId, 0);
        if (order.Preset > 0)
        {
            var found = Game.Room(16);
            if (Game.Call(Functions.GetCustomWeaponParam, found, order.Preset) && memory.Read<nint>(found + 8) is var row and not 0)
                memory.ReadArray<int>(row, 12).CopyTo(preset);
        }

        var bytes = MemoryMarshal.AsBytes(preset);
        if (order.Level >= 0) bytes[0x18] = (byte)order.Level;
        if (order.Cursed) bytes[0x19] |= 1;
        var pointer = Game.Scratch(bytes.ToArray());
        var item = Game.Room(0x60);
        if (!Game.Call(Functions.BuildWeapon, Game.Scratch<long>(order.Preset > 0 ? order.Preset : -1, pointer), item, 1, 0)) return Fail(Game.LastError);

        void Put(int at, int value) { if (value != WeaponOrder.Roll) memory.Write(item + at, value); }
        Put(0x04, order.Art);
        for (var i = 0; i < 3; i++) Put(0x08 + 4 * i, order.Effects[i]);
        for (var i = 0; i < 2; i++) Put(0x14 + 4 * i, order.Spells[i]);
        Count(item, 1);

        if (mode == GiveMode.Drop) return Drop(item);
        if (mode == GiveMode.Give)
        {
            var inSlots = WeaponsInSlots();
            if (slot is < 0 or >= WeaponSlots || inSlots[slot] != 0) slot = Array.IndexOf(inSlots, 0);
            if (slot < 0) return Drop(item);
        }

        return Into(item, Math.Clamp(slot, 0, WeaponSlots - 1));
    }

    public bool GiveTalisman(int id, GiveMode mode, int slot = 0)
    {
        if (!Ready()) return false;
        var item = NewItem(id, TalismanKind, 1);
        if (mode == GiveMode.Drop) return Drop(item);

        var bag = Bag;
        int Taken(int s) => Game.Call(Functions.GetInventoryIndexForSlot, out var index, bag, FirstTalismanIndex - s) ? (int)index : -1;
        slot = Math.Clamp(slot, 0, TalismanSlots - 1);
        if (Taken(slot) >= 0)
        {
            if (mode == GiveMode.Give && Taken(1 - slot) < 0) slot = 1 - slot;
            else if (mode == GiveMode.Give) return Drop(item);
        }

        return Into(item, FirstTalismanIndex - slot);
    }

    public bool GiveGoods(int id, int count, GiveMode mode)
    {
        if (!Ready()) return false;
        count = Math.Clamp(count, 1, CopiesAtOnce);
        var item = NewItem(id, GoodsKind, count);
        if (mode == GiveMode.Drop) return Drop(item);

        var bag = Bag;
        Count(item, 1);
        for (; count > 0; count--)
        {
            if (!Game.Call(Functions.FindGoodsStack, out var stack, bag + 0x1C8, item, Game.Room(16), 1)) return Fail(Game.LastError);
            if ((int)stack < 0 && (!Game.Call(Functions.FindEmptyGoodsSlot, out var free, bag) || (int)free < 0)) break;
            if (!Acquire(item)) break;
        }

        if (count == 0) return Good();
        Count(item, count); // no room for the rest
        return Drop(item);
    }

    /// <summary>Garb, key items and vessels: things that stay with the save and take no slot. The save is copied first.</summary>
    public bool GiveKeep(int id)
    {
        if (!Ready()) return false;
        if (SaveBackup.Once() is var problem && problem != "") return Fail(problem);
        return Acquire(NewItem(id, GoodsKind, 1)) ? Good() : Fail("the game did not take it");
    }

    #region Steps

    private bool Ready()
    {
        LastError = "";
        return MapItems != 0 && Bag != 0 || Fail("no character is in a map");
    }

    private bool Good()
    {
        LastError = "";
        return true;
    }

    private bool Fail(string why)
    {
        LastError = why;
        return false;
    }

    private nint NewItem(int id, int kind, int count)
    {
        var item = Game.Room(0x60);
        Game.Call(Functions.InitItemStruct, item);
        memory.Write(item, id & 0x0FFFFFFF | kind << 28);
        Count(item, count);
        return item;
    }

    private void Count(nint item, int count)
    {
        memory.Write(item + 0x48, (ushort)count);
        memory.Write(item + 0x4A, (ushort)0xFFFF);
        memory.Write(item + 0x4C, 0);
    }

    private bool Drop(nint item) => Game.Call(Functions.DropItemOnFloor, MapItems, item, 0, 0) ? Good() : Fail(Game.LastError);

    private bool Into(nint item, int slot)
    {
        var o = Game.Room(16);
        if (!Game.Call(Functions.PopulateItemSlot, out var taken, MapItems, item, slot, 0, o, o + 8)) return Fail(Game.LastError);
        return (taken & 0xFF) != 0 ? Good() : Fail("the game did not take it");
    }

    private bool Acquire(nint item)
    {
        var o = Game.Room(16);
        return Game.Call(Functions.AcquireItem, out var taken, MapItems, item, 0, o, o + 8, o + 12) && (taken & 0xFF) != 0;
    }

    #endregion
}
