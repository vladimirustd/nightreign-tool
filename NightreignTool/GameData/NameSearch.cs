using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace NightreignTool.GameData;

/// <summary>Finds names the way people type them: any order of the words, no matter the punctuation, accents and capitals, and what comes close when nothing fits.</summary>
public static class NameSearch
{
    private const int LongEnough = 4; // shorter words fit too many others with a letter changed

    /// <summary>Only small letters and digits, one space between the words: "Gladius, Beast of Night" and "Gladius - Beast of Night" are the same. The plus of "+2" stays, for it tells effects apart.</summary>
    public static string Plain(string text)
    {
        var plain = new StringBuilder(text.Length);
        text = text.Normalize(NormalizationForm.FormD);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '\'' or '\u2019' || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue; // Night's: nights
            if (char.IsLetterOrDigit(c) || c == '+' && i + 1 < text.Length && char.IsDigit(text[i + 1])) plain.Append(char.ToLowerInvariant(c));
            else if (plain.Length > 0 && plain[^1] != ' ') plain.Append(' ');
        }

        return plain.ToString().TrimEnd();
    }

    public static string[] Words(string text) => Plain(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Every word is somewhere in the name.</summary>
    /// <param name="name">As <see cref="Plain"/> gives it.</param>
    public static bool Fits(string name, IReadOnlyList<string> words) => words.All(w => name.Contains(w, StringComparison.Ordinal));

    /// <summary>0: it begins with the first word; 1: a word of it does; 2: it stands within a word. Lists put the better ones first.</summary>
    public static int Rank(string name, IReadOnlyList<string> words) =>
        words.Count == 0 || name.StartsWith(words[0], StringComparison.Ordinal) ? 0 : name.Contains(' ' + words[0], StringComparison.Ordinal) ? 1 : 2;

    /// <summary>The names' own words that come closest to one that no name has: "artorius" gives "artorias". null: nothing is close.</summary>
    public static string? Closest(string word, IEnumerable<string> known)
    {
        if (word.Length < LongEnough) return null;
        var most = word.Length < 7 ? 1 : 2;
        var best = known.Where(k => Math.Abs(k.Length - word.Length) <= most).Select(k => (Word: k, Steps: Steps(word, k, most))).Where(k => k.Steps <= most).OrderBy(k => k.Steps).ThenBy(k => k.Word[0] == word[0] ? 0 : 1).FirstOrDefault();
        return best.Word;
    }

    /// <summary>What was meant, word by word; null: at least one word is like nothing known.</summary>
    /// <param name="names">As <see cref="Plain"/> gives them.</param>
    public static string? Meant(string text, IReadOnlyCollection<string> names)
    {
        var known = names.SelectMany(n => n.Split(' ')).Where(w => w.Length >= LongEnough - 1).ToHashSet();
        var meant = Words(text).Select(w => names.Any(n => n.Contains(w, StringComparison.Ordinal)) ? w : Closest(w, known)).ToList();
        if (meant.Count == 0 || meant.Contains(null)) return null;
        var one = string.Join(' ', meant);
        return one == Plain(text) || !names.Any(n => Fits(n, meant!)) ? null : one;
    }

    /// <summary>How many letters have to be changed, put in, left out or swapped with their neighbour; more than <paramref name="most"/> is not counted to the end.</summary>
    public static int Steps(string a, string b, int most = int.MaxValue)
    {
        int[] before = new int[b.Length + 1], last = Enumerable.Range(0, b.Length + 1).ToArray(), now = new int[b.Length + 1];
        for (var i = 1; i <= a.Length; i++)
        {
            now[0] = i;
            for (var k = 1; k <= b.Length; k++)
            {
                now[k] = Math.Min(Math.Min(last[k], now[k - 1]) + 1, last[k - 1] + (a[i - 1] == b[k - 1] ? 0 : 1));
                if (i > 1 && k > 1 && a[i - 1] == b[k - 2] && a[i - 2] == b[k - 1]) now[k] = Math.Min(now[k], before[k - 2] + 1);
            }

            if (now.Min() > most) return most + 1;
            (before, last, now) = (last, now, before);
        }

        return last[b.Length];
    }
}
