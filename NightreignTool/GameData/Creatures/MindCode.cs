using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;

namespace NightreignTool.GameData.Creatures;

/// <summary>A compiled script (Lua 5.0, 64 bit), read without running it: every path through each function is followed once, with what is known of the registers on the way.</summary>
internal static class MindCode
{
    public static bool IsCompiled(byte[] file) => file.AsSpan().StartsWith("\u001bLua"u8);

    #region The file

    private sealed class Function
    {
        public int Upvalues;
        public object?[] Constants = [];
        public Function[] Inner = [];
        public uint[] Code = [];
    }

    private sealed class Reader(byte[] b)
    {
        private int _at;
        private int _size;

        public Function Read()
        {
            // version 5.0, this byte order, int 4, size_t, instruction 4, its parts 6 8 9 9, number 8
            if (b[4] != 0x50 || b[5] != 1 || b[6] != 4 || b[7] is not (4 or 8) || b[8] != 4 || b[9] != 6 || b[10] != 8 || b[11] != 9 || b[12] != 9 || b[13] != 8) throw new FormatException("a script compiled another way");
            _size = b[7];
            _at = 14 + 8; // and a number to try it with
            return One();
        }

        private Function One()
        {
            Text();
            _at += 4; // the line it begins in
            var f = new Function { Upvalues = b[_at] };
            _at += 4; // and how many arguments and registers it has
            var lines = Count(); // on its own: it moves the place itself
            _at += 4 * lines;
            for (var locals = Count(); locals > 0; locals--)
            {
                Text();
                _at += 8;
            }

            for (var names = Count(); names > 0; names--) Text();
            f.Constants = new object?[Count()];
            for (var i = 0; i < f.Constants.Length; i++)
                switch (b[_at++])
                {
                    case 0:
                        break;
                    case 3:
                        f.Constants[i] = ReadDoubleLittleEndian(b.AsSpan(_at));
                        _at += 8;
                        break;
                    case 4:
                        f.Constants[i] = Text();
                        break;
                    default:
                        throw new FormatException("a constant of an unknown kind");
                }

            f.Inner = new Function[Count()];
            for (var i = 0; i < f.Inner.Length; i++) f.Inner[i] = One();
            f.Code = new uint[Count()];
            for (var i = 0; i < f.Code.Length; i++, _at += 4) f.Code[i] = ReadUInt32LittleEndian(b.AsSpan(_at));
            return f;
        }

        private int Count()
        {
            var n = ReadInt32LittleEndian(b.AsSpan(_at));
            _at += 4;
            return n >= 0 && n <= b.Length ? n : throw new FormatException("a list longer than the script");
        }

        private string Text()
        {
            var length = _size == 8 ? (int)ReadInt64LittleEndian(b.AsSpan(_at)) : ReadInt32LittleEndian(b.AsSpan(_at));
            _at += _size;
            if (length <= 0) return "";
            var text = Encoding.Latin1.GetString(b, _at, length - 1);
            _at += length;
            return text;
        }
    }

    #endregion

    #region What is known of a value

    private sealed record Numbers(int[] All);
    private sealed record Global(string Name);
    private sealed record Method(string Name);
    private sealed record Closure(int Index);

    /// <summary>The answer to “has this effect just come over me?”; without a number: which one has.</summary>
    private sealed record Marked(int? Effect);

    private sealed record State(object?[] Registers, int[] Last, int[] Marks, int MarkedAt)
    {
        public State Copy() => this with { Registers = (object?[])Registers.Clone() };
    }

    #endregion

    private enum Op { Move, LoadK, LoadBool, LoadNil, GetUpvalue, GetGlobal, GetTable, SetGlobal, SetUpvalue, SetTable, NewTable, Self, Add, Sub, Mul, Div, Pow, Minus, Not, Concat, Jump, Eq, Lt, Le, Test, Call, TailCall, Return, ForLoop, TForLoop, TForPrep, SetList, SetListO, Close, Closure }

    private const int FirstConstant = 250, Registers = 256, Bias = 131071, OneCondition = 14; // so many steps apart two questions still belong to one "if"

    public static MindScript Read(byte[] file)
    {
        var script = new MindScript();
        Walk(new Reader(file).Read(), "?", script, 0);
        return script;
    }

    private static void Walk(Function f, string name, MindScript script, int deep)
    {
        if (deep > 20) return;
        var names = new Dictionary<int, string>();
        var orders = new SortedDictionary<int, (string Goal, int[] Numbers, int[] Last, int[] Marks)>();
        var seen = new HashSet<int>();
        var open = new Stack<(int At, State State)>();
        open.Push((0, new State(new object?[Registers], [], [], -100)));
        while (open.TryPop(out var path))
        {
            var (at, now) = path;
            var isEnd = false;
            while (!isEnd && at >= 0 && at < f.Code.Length && seen.Add(at))
            {
                var code = f.Code[at];
                int a = (int)(code >> 24), b = (int)(code >> 15 & 0x1FF), c = (int)(code >> 6 & 0x1FF), wide = (int)(code >> 6 & 0x3FFFF);
                var r = now.Registers;
                object? Rk(int x) => x >= FirstConstant ? Known(f.Constants.ElementAtOrDefault(x - FirstConstant)) : r[x];
                switch ((Op)(code & 0x3F))
                {
                    case Op.Move: r[a] = r[b]; break;
                    case Op.LoadK: r[a] = Known(f.Constants.ElementAtOrDefault(wide)); break;
                    case Op.LoadBool:
                        r[a] = b != 0;
                        if (c != 0) at++;
                        break;
                    case Op.LoadNil:
                        for (var i = a; i <= b && i < Registers; i++) r[i] = null;
                        break;
                    case Op.GetGlobal: r[a] = f.Constants.ElementAtOrDefault(wide) is string g ? new Global(g) : null; break;
                    case Op.GetTable: r[a] = r[b] is Global t && Rk(c) is Global field ? new Global($"{t.Name}.{field.Name}") : null; break;
                    case Op.SetGlobal:
                        if (r[a] is Closure made && f.Constants.ElementAtOrDefault(wide) is string called) names[made.Index] = called;
                        break;
                    case Op.SetTable:
                        if (Rk(c) is Closure one && Rk(b) is Global key) names[one.Index] = r[a] is Global table ? $"{table.Name}.{key.Name}" : key.Name;
                        break;
                    case Op.Self:
                        r[a + 1] = r[b];
                        r[a] = Rk(c) is Global method ? new Method(method.Name) : null;
                        break;
                    case Op.Add or Op.Sub:
                        r[a] = Rk(b) is Numbers x && Rk(c) is Numbers { All: [var by] } ? new Numbers([.. x.All.Select(n => (Op)(code & 0x3F) == Op.Add ? n + by : n - by)]) : null;
                        break;
                    case Op.NewTable or Op.GetUpvalue or Op.Mul or Op.Div or Op.Pow or Op.Minus or Op.Not or Op.Concat: r[a] = null; break;
                    case Op.Jump: at += wide - Bias; break;
                    case Op.Eq or Op.Lt or Op.Le or Op.Test:
                    {
                        // the next one is a jump; it is skipped on one of the two ways
                        var kind = (Op)(code & 0x3F);
                        var jump = at + 1 < f.Code.Length ? at + 2 + (int)(f.Code[at + 1] >> 6 & 0x3FFFF) - Bias : f.Code.Length;
                        var marks = kind == Op.Test ? r[b] is Marked { Effect: { } own } ? [own] : [] : kind == Op.Eq ? MarksOf(Rk(b), Rk(c)) : [];
                        var isYesBehind = kind == Op.Test ? c == 0 : a == 0; // the way that skips the jump is the one on which the answer is yes
                        var yes = marks.Length == 0 ? now.Copy() : now.Copy() with { Marks = at - now.MarkedAt <= OneCondition ? [.. now.Marks.Union(marks)] : marks, MarkedAt = at };
                        var no = now.Copy();
                        // what lies behind both ways knows only what was known before the question: so the way of “no” is gone first
                        open.Push((isYesBehind ? at + 2 : jump, yes));
                        open.Push((isYesBehind ? jump : at + 2, no));
                        isEnd = true;
                        break;
                    }
                    case Op.Call or Op.TailCall:
                    {
                        object? Argument(int i) => a + 2 + i < Registers && (b == 0 || i + 2 < b) ? r[a + 2 + i] : null;
                        object? answer = null;
                        switch (r[a])
                        {
                            case Method { Name: "AddSubGoal" } when Argument(0) is Global goal && goal.Name.StartsWith(MindScript.Goal, StringComparison.Ordinal):
                                var (kind, numbers) = (goal.Name[MindScript.Goal.Length..], Argument(2) is Numbers n ? n.All : []);
                                orders[at] = (kind, numbers, now.Last, now.Marks);
                                if ((MindScript.Opens.Contains(kind) || MindScript.Follows.Contains(kind)) && numbers.Where(x => x is > 1000 and < 100000).ToArray() is { Length: > 0 } attacks) now = now with { Last = attacks };
                                break;
                            case Method { Name: "ClearSubGoal" }: now = now with { Last = [] }; break;
                            case Method { Name: "GetRandam_Int" } when Argument(0) is Numbers { All: [var from] } && Argument(1) is Numbers { All: [var to] } && to >= from && to - from <= 12: answer = new Numbers([.. Enumerable.Range(from, to - from + 1)]); break;
                            case Method { Name: "GetSpecialEffectActivateInterruptId" }: answer = new Marked(Argument(0) is Numbers { All: [>= 1000 and var asked] } ? asked : null); break;
                            case Method { Name: "HasSpecialEffectId" } when Argument(0) is Global { Name: "TARGET_SELF" } && Argument(1) is Numbers { All: [>= 1000 and var worn] }: answer = new Marked(worn); break;
                            case Method m when m.Name.Contains("nterrupt", StringComparison.Ordinal) || m.Name.Contains("effect", StringComparison.OrdinalIgnoreCase): answer = new Marked(null); break;
                        }

                        for (var i = a; i < Registers && (c == 0 ? i == a : i < a + Math.Max(1, c - 1)); i++) now.Registers[i] = i == a ? answer : null;
                        if ((Op)(code & 0x3F) == Op.TailCall) isEnd = true;
                        break;
                    }
                    case Op.Return: isEnd = true; break;
                    case Op.ForLoop or Op.TForLoop or Op.TForPrep or Op.SetList or Op.SetListO or Op.Close: break;
                    case Op.Closure:
                        r[a] = new Closure(wide);
                        at += f.Inner.ElementAtOrDefault(wide)?.Upvalues ?? 0; // the next ones only say what it takes along
                        break;
                    case Op.SetUpvalue: break;
                    default: throw new FormatException("a step that Lua 5.0 does not know");
                }

                at++;
            }
        }

        foreach (var o in orders.Values) script.Add(name, o.Goal, o.Numbers, o.Last, o.Marks);
        for (var i = 0; i < f.Inner.Length; i++) Walk(f.Inner[i], names.GetValueOrDefault(i, name), script, deep + 1);

        static object? Known(object? constant) => constant switch { double d when d == Math.Floor(d) && Math.Abs(d) < 1e9 => new Numbers([(int)d]), string s => new Global(s), _ => null };

        static int[] MarksOf(object? x, object? y) => (x is Marked ? (x, y) : (y, x)) switch
        {
            (Marked { Effect: { } asked }, true) => [asked],
            (Marked, Numbers { All: [>= 1000 and var which] }) => [which],
            _ => []
        };
    }
}
