using System;
using System.Collections.Generic;
using System.Linq;

namespace NightreignTool.GameData;

/// <summary>What a hero's key is for; the creature's strings go where a player looks for them.</summary>
public enum KeyRole { Attack, Strong, Jump, Skill, Ultimate, Other }

/// <summary>The strings of a creature, page by page on the keys, and what it does instead of a step when it has none.</summary>
/// <param name="Pages">Button, and its moves.</param>
/// <param name="Dash">Its quickest way forward; empty: it has none.</param>
public sealed record KeyPlan(IReadOnlyList<IReadOnlyDictionary<int, int[]>> Pages, int[] Dash);

/// <summary>
/// Deals a creature's moves the way a hero plays: ordinary blows on attack, hard ones on strong attack, leaps on jump, what is special on the character skill, the strongest on the
/// ultimate art. No file of the game says which move is which: it is told by the kind of the move, by how hard it hits beside the creature's middle blow, and by what its body does in it.
/// </summary>
public static class KeyPlanner
{
    /// <summary>How one move goes.</summary>
    /// <param name="Hard">Beside the creature's middle blow; 0: it does no damage by itself.</param>
    /// <param name="High">Metres that its lowest part leaves the ground.</param>
    /// <param name="Far">Metres it goes.</param>
    /// <param name="IsBack">It goes away from the enemy.</param>
    public readonly record struct Feel(char Kind, float Hard, float High, float Far, float Seconds, bool IsBack = false)
    {
        /// <summary>A blow that comes from above; a hop back that hurts nobody is none.</summary>
        public bool IsLeap => High >= LeapFrom && Hard > 0 && !IsBack;
        public bool IsPlain => Kind == MoveTable.Blow;
        public bool IsDash => !IsLeap && !IsBack && Kind is MoveTable.Blow or MoveTable.Effect && Far >= DashFrom && Seconds is > 0 and <= DashLasts && Far / Seconds >= DashSpeed;

        /// <summary>It only gets out of the way.</summary>
        public bool IsEvasion => Kind == MoveTable.Effect && Hard == 0 && Far >= EvadesFrom && Seconds is > 0 and <= EvadesLast;

        /// <summary>It stays where it is and does something to itself: a roar, a blessing.</summary>
        public bool IsRite => Kind == MoveTable.Effect && Seconds >= RiteFrom && Far < EvadesFrom && High < LeapFrom;

        /// <summary>How much of an event it is: hard, long, wide.</summary>
        public float Weight => 2 * Math.Min(Hard, 5) + Math.Min(Seconds, 8) / 4 + Math.Min(High, 8) / 8;
    }

    private const float LeapFrom = 1.2f, EvadesFrom = 3, EvadesLast = 6, RiteFrom = 2, DashFrom = 4, DashLasts = 3.5f, DashSpeed = 3, HardFrom = 1.3f;

    public static Feel FeelOf(CreatureInfo who, int set, int move)
    {
        var kind = MoveTable.Current.Of(who.Model)?.GetValueOrDefault(move, MoveTable.Blow) ?? MoveTable.Blow;
        var pictures = BodyFrames.Current.Of(who.Model)?.Move(set * 1_000_000 + move) ?? [];
        return new Feel(kind, BlowTable.Current.Of(who.Npc).Of(move) ?? 0, pictures.Length == 0 ? 0 : pictures.Max(p => p.Low), pictures.Sum(p => p.Speed) * BodyFrames.Step, pictures.Length * BodyFrames.Step,
            MoveNames.Known(who.Npc, set, move) is { } name && (name.Contains("Retreat", StringComparison.Ordinal) || name.Contains("back", StringComparison.Ordinal)));
    }

    /// <param name="strings">The creature's favourites first.</param>
    /// <param name="buttons">The keys that take strings, with what each is for, in the order in which what is left over is dealt.</param>
    public static KeyPlan Plan(IReadOnlyList<int[]> strings, IReadOnlyList<(int Button, KeyRole Role)> buttons, Func<int, Feel> feel)
    {
        var all = strings.Select((s, i) => new Piece(s, s.Select(feel).ToArray(), i)).ToList();
        var last = all.Where(p => p.Feels.Any(f => f.Kind == MoveTable.End)).ToList(); // what ends the creature itself never comes under a finger by chance
        var left = all.Except(last).ToList();
        var dash = left.SelectMany(p => p.Moves.Zip(p.Feels)).Where(m => m.Second.IsDash).OrderByDescending(m => m.Second.Far / m.Second.Seconds).Select(m => m.First).FirstOrDefault();
        if (dash == 0) dash = left.SelectMany(p => p.Moves.Zip(p.Feels)).Where(m => m.Second.IsEvasion).OrderByDescending(m => m.Second.Far / m.Second.Seconds).Select(m => m.First).FirstOrDefault();
        int KeyFor(KeyRole role) => buttons.Where(b => b.Role == role).Select(b => b.Button).FirstOrDefault(-1);
        var (jump, ultimate) = (KeyFor(KeyRole.Jump), KeyFor(KeyRole.Ultimate));
        var pages = new List<IReadOnlyDictionary<int, int[]>>();
        while (left.Count > 0)
        {
            var page = new Dictionary<int, int[]>();
            foreach (var role in new[] { KeyRole.Ultimate, KeyRole.Jump, KeyRole.Skill, KeyRole.Attack, KeyRole.Strong })
                foreach (var (button, _) in buttons.Where(b => b.Role == role))
                    if (Best(left, role) is { } best)
                    {
                        page[button] = best.Moves;
                        left.Remove(best);
                    }

            foreach (var (button, role) in buttons)
                if (left.Count > 0 && !page.ContainsKey(button) && role != KeyRole.Jump) // the jump stays a jump on every page
                {
                    page[button] = left[0].Moves;
                    left.RemoveAt(0);
                }

            // no string begins with a leap: one out of the middle of a string is on both keys then
            if (pages.Count == 0 && jump >= 0 && !page.ContainsKey(jump))
            {
                var strongest = page.GetValueOrDefault(ultimate);
                var inside = all.Except(last).Where(p => p.Moves != strongest).SelectMany(p => p.Moves.Zip(p.Feels)).Where(m => m.Second.IsLeap).ToList();
                if (inside.Count > 0) page[jump] = [inside.MaxBy(m => m.Second.High).First];
            }

            if (page.Count == 0) break;
            pages.Add(page);
        }

        foreach (var end in last)
        {
            if (pages.Count == 0 || buttons.All(b => b.Role == KeyRole.Jump || pages[^1].ContainsKey(b.Button))) pages.Add(new Dictionary<int, int[]>());
            ((Dictionary<int, int[]>)pages[^1])[buttons.Last(b => b.Role != KeyRole.Jump && !pages[^1].ContainsKey(b.Button)).Button] = end.Moves;
        }

        return new KeyPlan(pages, dash == 0 ? [] : [dash]);
    }

    private sealed record Piece(int[] Moves, Feel[] Feels, int Place)
    {
        public float Weight => Feels.Max(f => f.Weight);
        public float Hard => Feels.Max(f => f.Hard);
    }

    /// <summary>The string that suits a key best; null: none of them does.</summary>
    private static Piece? Best(List<Piece> left, KeyRole role) => role switch
    {
        KeyRole.Ultimate => left.Where(p => p.Feels.All(f => f.Kind is MoveTable.Blow or MoveTable.Shot)).OrderByDescending(p => p.Weight).ThenBy(p => p.Place).FirstOrDefault(),
        KeyRole.Jump => left.Where(p => p.Feels[0].IsLeap).OrderBy(p => p.Place).FirstOrDefault(),
        KeyRole.Skill => left.Where(p => p.Feels[0].Kind == MoveTable.Shot).MinBy(p => p.Place) ?? left.Where(p => p.Feels[0].Kind == MoveTable.Grab).MinBy(p => p.Place)
                         ?? left.Where(p => p.Feels[0].IsRite).MinBy(p => p.Place) ?? left.Where(p => p.Feels.All(f => f.IsPlain) && !p.Feels[0].IsLeap && left.Count > 2).OrderByDescending(p => p.Weight).ThenBy(p => p.Place).FirstOrDefault(),
        KeyRole.Attack => left.Where(p => !p.Feels[0].IsLeap && p.Feels.All(f => f.IsPlain)).OrderBy(p => p.Hard > HardFrom).ThenBy(p => p.Moves.Length == 1).ThenBy(p => p.Place).FirstOrDefault(),
        KeyRole.Strong => left.Where(p => !p.Feels[0].IsLeap && p.Feels.All(f => f.IsPlain)).OrderByDescending(p => p.Hard > HardFrom).ThenBy(p => p.Place).FirstOrDefault(),
        _ => null
    };
}
