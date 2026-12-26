using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace NightreignTool.GameData.Creatures;

/// <summary>A script as text: gone through once, its blocks followed by their keywords.</summary>
internal static partial class MindText
{
    [GeneratedRegex("""--\[\[.*?\]\]|--[^\n]*|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'|[A-Za-z_][A-Za-z0-9_]*|\d+\.?\d*(?:e[+-]?\d+)?|==|~=|<=|>=|\.\.\.?|[^\sA-Za-z0-9_]""", RegexOptions.Singleline)] private static partial Regex Word();
    [GeneratedRegex(@"^\d+(\.0*)?$")] private static partial Regex Whole();
    [GeneratedRegex(@"^[A-Za-z_]\w*$")] private static partial Regex Name();
    [GeneratedRegex(@"GetRandam_Int \( (\d+) , (\d+) \)$")] private static partial Regex Dice();
    [GeneratedRegex(@"(?:GetSpecialEffectActivateInterruptId \( |HasSpecialEffectId \( TARGET_SELF , )(\d{4,})")] private static partial Regex Asked();
    [GeneratedRegex(@"== (\d{4,})")] private static partial Regex Compared();
    [GeneratedRegex(@"[\w\)\]\}""']$")] private static partial Regex EndsValue();

    private enum Kind { Top, Function, If, Block }

    /// <summary>A block of the script, and what is known in it.</summary>
    private sealed class Block(Kind kind, Dictionary<string, int[]> known, int[] marks, int[] last, string? name, Block? around)
    {
        public Kind Kind => kind;
        public Dictionary<string, int[]> Known => known;
        public int[] Marks => marks;
        public int[] Last { get; set; } = last;
        public string? Name => name;
        public Block? Around => around;
        public Block Inside(Kind inner, int[]? asked = null) => new(inner, new Dictionary<string, int[]>(known), asked ?? marks, Last, name, this);
    }

    private static readonly HashSet<string> Ends = ["local", "if", "for", "while", "return", "end", "else", "elseif", "function", "repeat", "until", "do", "goal", "ai", ";"];
    private static readonly HashSet<string> Joins = ["+", "-", "*", "/", "(", ",", "=", "and", "or", "not", ".."];
    private static readonly HashSet<string> Logic = ["and", "or", "not"];

    public static MindScript Read(string text)
    {
        var script = new MindScript();
        var w = Word().Matches(text).Select(m => m.Value).Where(t => !t.StartsWith("--", StringComparison.Ordinal)).ToArray();
        var blocks = new Stack<Block>();
        blocks.Push(new Block(Kind.Top, [], [], [], null, null));
        var i = 0;
        while (i < w.Length)
        {
            var now = blocks.Peek();
            switch (w[i])
            {
                case "function":
                {
                    var j = i + 1;
                    var name = "";
                    while (j < w.Length && w[j] != "(") name += w[j++];
                    if (name == "" && i >= 2 && w[i - 1] == "=")
                    {
                        var k = i - 2;
                        for (name = w[k]; k >= 2 && w[k - 1] is "." or ":"; k -= 2) name = w[k - 2] + w[k - 1] + name;
                    }

                    (_, i) = Arguments(w, j);
                    blocks.Push(new Block(Kind.Function, [], [], [], name != "" ? name : now.Name, now));
                    continue;
                }
                case "if" or "elseif" or "while":
                {
                    var j = i + 1;
                    while (j < w.Length && w[j] is not ("then" or "do")) j++;
                    var condition = string.Join(' ', w[(i + 1)..Math.Min(j, w.Length)]);
                    var asked = Asked().Matches(condition).Select(m => int.Parse(m.Groups[1].Value)).ToList();
                    if (condition.Contains("nterrupt", StringComparison.Ordinal) || condition.Contains("effect", StringComparison.OrdinalIgnoreCase)) asked.AddRange(Compared().Matches(condition).Select(m => int.Parse(m.Groups[1].Value)));
                    var isNot = condition.Contains("== false", StringComparison.Ordinal) || condition.StartsWith("not ", StringComparison.Ordinal);
                    var around = w[i] == "elseif" && blocks.Count > 1 ? blocks.Pop().Around ?? now : now;
                    blocks.Push(around.Inside(w[i] == "while" ? Kind.Block : Kind.If, asked.Count > 0 && !isNot ? [.. asked] : null));
                    i = j + 1;
                    continue;
                }
                case "else":
                    blocks.Push((blocks.Count > 1 ? blocks.Pop().Around ?? now : now).Inside(Kind.If));
                    i++;
                    continue;
                case "for" or "do" or "repeat":
                    if (w[i] == "for") while (i < w.Length && w[i] != "do") i++;
                    blocks.Push(now.Inside(Kind.Block));
                    i++;
                    continue;
                case "end" or "until":
                    if (blocks.Count > 1) blocks.Pop();
                    i++;
                    continue;
                case "AddSubGoal" when i + 1 < w.Length && w[i + 1] == "(":
                {
                    (var arguments, i) = Arguments(w, i + 1);
                    if (arguments.Count > 0 && arguments[0].Count > 0)
                    {
                        var (goal, numbers) = (arguments[0][0].Replace(MindScript.Goal, ""), arguments.Count > 2 ? Values(arguments[2], now.Known) : []);
                        if (script.Add(now.Name ?? "?", goal, numbers, now.Last, now.Marks)) now.Last = [.. numbers.Where(n => n is > 1000 and < 100000)]; // what follows on this path comes behind this one
                    }

                    continue;
                }
                case "ClearSubGoal":
                    now.Last = [];
                    i++;
                    continue;
            }

            if (w[i] == "local" || Name().IsMatch(w[i]) && i + 1 < w.Length && w[i + 1] == "=" && (i == 0 || w[i - 1] is not ("." or ":"))) i = Assign(w, i, now);
            else i++;
        }

        return script;
    }

    /// <summary>One or several names get values; only whole numbers are of interest.</summary>
    private static int Assign(string[] w, int i, Block now)
    {
        var j = w[i] == "local" ? i + 1 : i;
        if (j >= w.Length) return w.Length;
        if (w[j] == "function") return j; // a function of its own: the next step takes it
        List<string> names = [w[j++]];
        while (j + 1 < w.Length && w[j] == ",")
        {
            names.Add(w[j + 1]);
            j += 2;
        }

        if (j >= w.Length || w[j] != "=") return Math.Max(j, i + 1);
        var k = j + 1;
        if (k < w.Length && w[k] == "function") return k;
        // the value goes on until something that cannot be part of it
        List<List<string>> values = [[]];
        for (var deep = 0; k < w.Length; k++)
        {
            var x = w[k];
            if (x is "(" or "[" or "{") deep++;
            if (x is ")" or "]" or "}") deep--;
            if (deep == 0 && values[^1].Count > 0 && k > j + 1)
            {
                var before = w[k - 1];
                if (Ends.Contains(x) && !Joins.Contains(before)) break;
                if (Name().IsMatch(x) && !Logic.Contains(x) && EndsValue().IsMatch(before) && !Logic.Contains(before)) break;
            }

            if (x == "," && deep == 0) values.Add([]);
            else values[^1].Add(x);
        }

        foreach (var (name, value) in names.Zip(values))
            if (Values(value, now.Known) is { Length: > 0 } numbers) now.Known[name] = numbers;
            else now.Known.Remove(name);
        return k > i ? k : i + 1;
    }

    /// <summary>The numbers that a value may be.</summary>
    private static int[] Values(List<string> value, Dictionary<string, int[]> known)
    {
        if (value.Count == 1) return Whole().IsMatch(value[0]) ? [(int)double.Parse(value[0], CultureInfo.InvariantCulture)] : known.GetValueOrDefault(value[0]) ?? [];
        if (Dice().Match(string.Join(' ', value)) is { Success: true } dice && int.Parse(dice.Groups[1].Value) is var from && int.Parse(dice.Groups[2].Value) is var to && to - from <= 12) return [.. Enumerable.Range(from, Math.Max(0, to - from + 1))];
        if (value.Count == 3 && value[1] is "+" or "-" && known.TryGetValue(value[0], out var all) && Whole().IsMatch(value[2]) && (int)double.Parse(value[2], CultureInfo.InvariantCulture) is var by) return [.. all.Select(n => value[1] == "+" ? n + by : n - by)];
        return [];
    }

    /// <summary>What stands between the brackets that open at this place, by commas; and the place behind them.</summary>
    private static (List<List<string>> Arguments, int Behind) Arguments(string[] w, int i)
    {
        List<List<string>> all = [[]];
        for (var deep = 0; i < w.Length; i++)
        {
            var t = w[i];
            if (t is "(" or "[" or "{")
            {
                if (++deep > 1) all[^1].Add(t);
            }
            else if (t is ")" or "]" or "}")
            {
                if (--deep == 0) return (all, i + 1);
                all[^1].Add(t);
            }
            else if (t == "," && deep == 1) all.Add([]);
            else all[^1].Add(t);
        }

        return (all, i);
    }
}
