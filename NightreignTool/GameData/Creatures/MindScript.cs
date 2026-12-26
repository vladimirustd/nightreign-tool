using System;
using System.Collections.Generic;
using System.Linq;

namespace NightreignTool.GameData.Creatures;

/// <summary>
/// What a creature's battle script does with its attacks: which it opens with, and which it lets follow, in a row or at a mark inside the animation. The game's scripts are compiled, those of some mods are
/// plain text (<see cref="MindCode"/>, <see cref="MindText"/>); both tell the same.
/// </summary>
public sealed class MindScript
{
    internal static readonly HashSet<string> Opens =
    [
        "AttackTunableSpin", "ComboAttackTunableSpin", "ComboTunable_SuccessAngle180", "ComboAttack", "Attack", "NonspinningAttack", "NonspinningComboAttack", "AttackImmediateAction", "AttackNonCancel", "EndureAttack", "GuardBreakAttack",
        "ComboAttack_SuccessAngle180"
    ];

    internal static readonly HashSet<string> Follows = ["ComboRepeat", "ComboRepeat_SuccessAngle180", "ComboFinal", "NonspinningComboFinal", "NonspinningComboRepeat"];
    private static readonly HashSet<string> Steps = ["SpinStep", "StepSafety"];
    internal const string Goal = "GOAL_COMMON_";

    private readonly Dictionary<string, List<int[]>> _acts = [];
    private readonly List<string> _order = [];
    private readonly Dictionary<int, List<int[]>> _after = [], _atMark = [];

    /// <summary>Every number that it names somewhere.</summary>
    public HashSet<int> Used { get; } = [];

    /// <summary>What it opens with, in its own order.</summary>
    public IEnumerable<int> Openers => _order.SelectMany(a => _acts[a]).SelectMany(v => v).Distinct();

    /// <summary>What it lets follow an attack.</summary>
    public IReadOnlyList<int[]> After(int attack) => _after.GetValueOrDefault(attack) ?? [];

    /// <summary>What it does when this effect comes over it: a mark inside one of its attacks.</summary>
    public IReadOnlyList<int[]> AtMark(int effect) => _atMark.GetValueOrDefault(effect) ?? [];

    /// <summary>One order to attack, in the order of the script.</summary>
    /// <param name="last">The attack before it on the same path; empty: none.</param>
    /// <param name="marks">The effects that the path asks for.</param>
    /// <returns>It is an attack.</returns>
    internal bool Add(string function, string goal, IReadOnlyList<int> numbers, IReadOnlyList<int> last, IReadOnlyList<int> marks)
    {
        if (Steps.Contains(goal)) Used.UnionWith(numbers.Where(n => n is >= 6000 and <= 6023));
        if (!Opens.Contains(goal) && !Follows.Contains(goal)) return false;
        int[] attacks = [.. numbers.Where(n => n is > 1000 and < 100000)];
        if (attacks.Length == 0) return false;
        Used.UnionWith(attacks);
        var isAnswer = function.Contains("nterrupt", StringComparison.Ordinal);
        if (last.Count > 0 && Follows.Contains(goal)) foreach (var l in last) Put(_after, l, attacks);
        else if (marks.Count > 0 && (Follows.Contains(goal) || isAnswer)) foreach (var m in marks) Put(_atMark, m, attacks);
        else if (!isAnswer)
        {
            if (!_acts.TryGetValue(function, out var act))
            {
                _acts[function] = act = [];
                _order.Add(function);
            }

            act.Add(attacks);
        }

        return true;

        static void Put(Dictionary<int, List<int[]>> into, int key, int[] what)
        {
            if (!into.TryGetValue(key, out var all)) into[key] = all = [];
            all.Add(what);
        }
    }

    public static MindScript Read(byte[] file) => MindCode.IsCompiled(file) ? MindCode.Read(file) : MindText.Read(System.Text.Encoding.UTF8.GetString(file).TrimStart('\uFEFF'));

    private const int Longest = 4, LeftTogether = 3;

    /// <summary>Its strings of attacks, its favourites first: what it opens with, then what it lets follow; behind them what it names besides, by kind.</summary>
    /// <param name="kinds">What the creatures with this mind can do.</param>
    /// <param name="marks">The effects inside each of these.</param>
    public List<int[]> Strings(IReadOnlyDictionary<int, char> kinds, IReadOnlyDictionary<int, List<int>> marks)
    {
        var have = kinds.Where(k => k.Value != MoveTable.End).ToDictionary();
        var done = new HashSet<int>();
        var strings = new List<int[]>();
        foreach (var first in Openers.Where(have.ContainsKey))
        {
            if (!done.Add(first)) continue;
            List<int> one = [first];
            while (one.Count < Longest && have[one[^1]] != MoveTable.Phase && Next(one[^1]).FirstOrDefault(n => !done.Contains(n) && have[n] != MoveTable.Phase) is var next and not 0)
            {
                one.Add(next);
                done.Add(next);
            }

            strings.Add([.. one]);
        }

        var rest = Used.Where(u => have.ContainsKey(u) && !done.Contains(u)).Order().ToList();
        foreach (var kind in new[] { MoveTable.Blow, MoveTable.Shot, MoveTable.Grab, MoveTable.Effect, MoveTable.Phase })
            strings.AddRange(rest.Where(r => have[r] == kind).Chunk(kind is MoveTable.Phase or MoveTable.Grab ? 1 : LeftTogether));
        return [.. strings.Where(s => have[s[0]] != MoveTable.Phase), .. strings.Where(s => have[s[0]] == MoveTable.Phase)];

        IEnumerable<int> Next(int attack) => After(attack).Concat((marks.GetValueOrDefault(attack) ?? []).SelectMany(AtMark)).SelectMany(v => v).Where(n => n != attack && have.ContainsKey(n)).Distinct();
    }
}
