using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NightreignTool.Enums;
using NightreignTool.GameData;
using NightreignTool.Interfaces;
using NightreignTool.Utilities;
using static NightreignTool.Memory.Offsets;

namespace NightreignTool.Services;

/// <summary>Changes one field in many rows of the game's tables in memory, and puts the old values back. Nothing on the disk
/// changes; the game starts with its own values again.</summary>
public sealed class TableService(IMemoryService memory)
{
    // a table in memory: 0x48 bytes per table, then the file as it is on the disk
    private const int Stride = 0x48, Count = 0x80, First = 0x88, RowTable = 0x40, RowSize = 0x18, RowCountAt = 0x0A;

    /// <summary>One changed value: where, what was there, what was put there.</summary>
    public sealed record Change(nint At, byte[] Before, byte[] After)
    {
        /// <summary>Somebody writes there again and again (<see cref="Hold"/>): what was there comes back, whatever lies there now. In the note such a value is one that was changed into itself.</summary>
        public bool IsHeld => After.AsSpan().SequenceEqual(Before);
    }

    /// <summary>Writes <paramref name="value"/>(old value) into a field of the wanted rows. Gives what was there, or null
    /// when the table is not loaded.</summary>
    /// <param name="where">Looks at other fields of the same row, by name.</param>
    public List<Change>? Edit(Param table, string type, string field, Func<int, bool>? rows, Func<double, double> value, Func<Func<string, double>, bool>? where = null)
    {
        var f = ParamDefs.Field(type, field);
        var rowSize = where == null ? 0 : ParamDefs.Of(type).Max(x => x.Offset + x.Size);
        if (Table(table) is not var (at, count)) return null;
        var list = memory.ReadBytes(at + RowTable, count * RowSize);
        var changes = new List<Change>();
        for (var i = 0; i < count; i++)
        {
            var id = BitConverter.ToInt32(list, i * RowSize);
            if (rows != null && !rows(id)) continue;
            var start = at + (nint)BitConverter.ToInt64(list, i * RowSize + 8);
            if (where != null)
            {
                var row = memory.ReadBytes(start, rowSize);
                if (!where(name => ParamDefs.Field(type, name).Get(row))) continue;
            }

            var place = start + f.Offset;
            var before = memory.ReadBytes(place, f.Size);
            var old = Read(f, before);
            var now = Fit(f.Kind, value(old));
            if (now.Equals(old)) continue;
            var change = new Change(place, before, Bytes(f, now));
            if (!change.IsHeld) changes.Add(change); // else the field cannot tell the two apart
        }

        _book.AddRange(changes);
        KeepBook(); // first the note, then the change: a tool that is killed in between has noted too much, never too little
        foreach (var c in changes) memory.WriteBytes(c.At, c.After);
        return changes;
    }

    /// <summary>Some fields of one row for somebody who changes them all the time (<see cref="Put"/>): the note is written once, now. <see cref="Undo"/> gives them back. Empty: the table has no such row; null: it is not loaded.</summary>
    public List<Change>? Hold(Param table, string type, int id, params string[] fields)
    {
        if (Table(table) is not var (at, count)) return null;
        var held = new List<Change>();
        if (Row(at, count, id) is var row and not 0)
            foreach (var f in fields.Select(name => ParamDefs.Field(type, name)))
            {
                var now = memory.ReadBytes(row + f.Offset, f.Size);
                held.Add(new Change(row + f.Offset, now, now));
            }

        _book.AddRange(held);
        KeepBook();
        return held;
    }

    /// <summary>Another number into a held field; all of them are decimals.</summary>
    public void Put(Change held, double value) => memory.Write(held.At, (float)value);

    private nint Row(nint at, int count, int id)
    {
        var list = memory.ReadBytes(at + RowTable, count * RowSize);
        for (var i = 0; i < count; i++)
            if (BitConverter.ToInt32(list, i * RowSize) == id) return at + (nint)BitConverter.ToInt64(list, i * RowSize + 8);
        return 0;
    }

    /// <summary>Some fields of one row; null: the table is not loaded or has no such row.</summary>
    public double[]? Read(Param table, string type, int id, params string[] fields)
    {
        if (Table(table) is not var (at, count) || Row(at, count, id) is not (var start and not 0)) return null;
        return fields.Select(name => ParamDefs.Field(type, name) is var f ? Read(f, memory.ReadBytes(start + f.Offset, f.Size)) : 0).ToArray();
    }

    /// <summary>Switches one flag of one row on; its neighbours in the same number stay as they are. It lasts until the game is closed.</summary>
    public bool SetFlag(Param table, string type, string field, int id)
    {
        var f = ParamDefs.Field(type, field);
        if (Table(table) is not var (at, count) || Row(at, count, id) is not (var start and not 0)) return false;
        var place = start + f.Offset;
        var here = f with { Offset = 0 };
        var now = memory.ReadBytes(place, f.Size);
        if (here.Get(now) == 0) memory.WriteBytes(place, here.Put(now, 1));
        return true;
    }

    /// <summary>Puts the old values back, wherever the changed one still lies there; the last change first.</summary>
    public void Undo(IEnumerable<Change> changes)
    {
        var all = changes.Reverse().ToList();
        if (all.Count == 0) return;
        foreach (var c in all)
            if (c.IsHeld || memory.ReadBytes(c.At, c.After.Length).AsSpan().SequenceEqual(c.After)) memory.WriteBytes(c.At, c.Before);
        var gone = all.ToHashSet(ReferenceEqualityComparer.Instance);
        _book.RemoveAll(gone.Contains);
        KeepBook();
    }

    #region What a killed tool has left behind

    private const string BookFile = "changed numbers.bin";
    private readonly List<Change> _book = []; // everything that is changed now, in order

    /// <summary>The game this tool is attached to, so that a note about another one is never used.</summary>
    private (int Id, long Started) Game()
    {
        try
        {
            return memory.TargetProcess is { } p ? (p.Id, p.StartTime.ToUniversalTime().Ticks) : (0, 0);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return (0, 0); // it has just ended
        }
    }

    private void KeepBook()
    {
        var (id, started) = Game();
        if (id == 0) return;
        try
        {
            var path = AppPaths.PathOf(BookFile);
            if (_book.Count == 0)
            {
                File.Delete(path);
                return;
            }

            using (var to = new BinaryWriter(File.Create(path + ".new"))) Write(to, id, started, _book);
            File.Move(path + ".new", path, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // without the note only a killed tool leaves something behind
        }
    }

    /// <summary>When a map is loaded in a game this tool has just attached to: a tool that was killed left its numbers there, and they are
    /// not the game's own.</summary>
    public void TakeBackLeftovers()
    {
        var path = AppPaths.PathOf(BookFile);
        if (_book.Count > 0 || !File.Exists(path)) return;
        try
        {
            List<Change>? left;
            using (var from = new BinaryReader(File.OpenRead(path))) left = Read(from, Game());
            if (left != null) Undo(left);
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // half a note, or none that can be read: nothing is taken back
        }
    }

    /// <summary>The game is gone, and its tables with it.</summary>
    public void Forget() => _book.Clear();

    public static void Write(BinaryWriter to, int id, long started, IReadOnlyCollection<Change> changes)
    {
        to.Write(id);
        to.Write(started);
        to.Write(changes.Count);
        foreach (var c in changes)
        {
            to.Write((long)c.At);
            to.Write((byte)c.Before.Length);
            to.Write(c.Before);
            to.Write(c.After);
        }
    }

    /// <summary>null: it is about another game.</summary>
    public static List<Change>? Read(BinaryReader from, (int Id, long Started) game)
    {
        if (game.Id == 0 || from.ReadInt32() != game.Id || from.ReadInt64() != game.Started) return null;
        var changes = new List<Change>();
        for (var left = from.ReadInt32(); left > 0; left--)
        {
            var at = (nint)from.ReadInt64();
            int size = from.ReadByte();
            changes.Add(new Change(at, from.ReadBytes(size), from.ReadBytes(size)));
        }

        return changes;
    }

    #endregion

    private (nint At, int Count)? Table(Param table)
    {
        var all = memory.Read<nint>(SoloParamRepositoryImp.Base);
        if (all == 0) return null;
        var entry = all + (int)table * Stride;
        if (memory.Read<int>(entry + Count) <= 0) return null;
        var file = memory.FollowPointers(memory.Read<nint>(entry + First), [0x80, 0x80], true, false);
        return file == 0 ? null : (file, memory.Read<ushort>(file + RowCountAt));
    }

    private static double Read(ParamField f, byte[] bytes) => (f with { Offset = 0 }).Get(bytes);
    private static byte[] Bytes(ParamField f, double value) => (f with { Offset = 0 }).Put(new byte[f.Size], value);

    /// <summary>What the field can hold: whole numbers are rounded and kept in range.</summary>
    public static double Fit(string kind, double value) => kind switch
    {
        "f32" or "f64" or "angle32" => value,
        "s8" => Math.Clamp(Math.Round(value), sbyte.MinValue, sbyte.MaxValue), "u8" => Math.Clamp(Math.Round(value), 0, byte.MaxValue),
        "s16" => Math.Clamp(Math.Round(value), short.MinValue, short.MaxValue), "u16" => Math.Clamp(Math.Round(value), 0, ushort.MaxValue),
        "u32" => Math.Clamp(Math.Round(value), 0, uint.MaxValue), _ => Math.Clamp(Math.Round(value), int.MinValue, int.MaxValue)
    };
}
