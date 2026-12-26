using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NightreignTool.Mods;

/// <summary>As much of TOML as me3 writes and people write for it: tables, lists of tables, texts, numbers, yes and no, lists. A number or date that is not understood stays a text.</summary>
public sealed partial class Toml
{
    private readonly string _text;
    private int _at;

    private Toml(string text) => _text = text;

    /// <exception cref="FormatException">It is no TOML.</exception>
    public static Dictionary<string, object> Read(string text) => new Toml(text.TrimStart('\uFEFF')).All();

    private Dictionary<string, object> All()
    {
        var root = new Dictionary<string, object>();
        var into = root;
        for (Skip(true); _at < _text.Length; Skip(true))
        {
            if (Now != '[')
            {
                Pair(into);
                EndLine();
                continue;
            }

            _at++;
            var isList = Now == '[';
            if (isList) _at++;
            var path = Path();
            Take(']');
            if (isList) Take(']');
            EndLine();
            into = Table(root, path, isList);
        }

        return root;
    }

    private static Dictionary<string, object> Table(Dictionary<string, object> at, List<string> path, bool isList)
    {
        for (var i = 0; i < path.Count; i++)
        {
            var isLast = i == path.Count - 1;
            if (isLast && isList)
            {
                if (!at.TryGetValue(path[i], out var known)) at[path[i]] = known = new List<object>();
                if (known is not List<object> list) throw new FormatException($"{path[i]} is a table and a list");
                var one = new Dictionary<string, object>();
                list.Add(one);
                return one;
            }

            if (!at.TryGetValue(path[i], out var next)) at[path[i]] = next = new Dictionary<string, object>();
            at = next switch
            {
                Dictionary<string, object> table => table,
                List<object> { Count: > 0 } all when all[^1] is Dictionary<string, object> newest => newest,
                _ => throw new FormatException($"{path[i]} is no table")
            };
        }

        return at;
    }

    private void Pair(Dictionary<string, object> into)
    {
        var path = Path();
        Take('=');
        Skip(false);
        var value = Value();
        for (var i = 0; i < path.Count - 1; i++)
        {
            if (!into.TryGetValue(path[i], out var next)) into[path[i]] = next = new Dictionary<string, object>();
            into = next as Dictionary<string, object> ?? throw new FormatException($"{path[i]} is no table");
        }

        into[path[^1]] = value;
    }

    /// <summary>A key, or several with points between them.</summary>
    private List<string> Path()
    {
        var path = new List<string>();
        do
        {
            if (path.Count > 0) _at++;
            Skip(false);
            if (Now is '"' or '\'') path.Add((string)Value());
            else
            {
                var from = _at;
                while (char.IsLetterOrDigit(Now) || Now is '_' or '-') _at++;
                if (_at == from) throw Wrong("a key");
                path.Add(_text[from.._at]);
            }

            Skip(false);
        } while (Now == '.');

        return path;
    }

    private object Value()
    {
        switch (Now)
        {
            case '"' or '\'':
                return Text(Now);
            case '[':
                var list = new List<object>();
                for (_at++, Skip(true); Now != ']'; Skip(true))
                {
                    list.Add(Value());
                    Skip(true);
                    if (Now == ',') _at++;
                    else if (Now != ']') throw Wrong("a comma");
                }

                _at++;
                return list;
            case '{':
                var table = new Dictionary<string, object>();
                for (_at++, Skip(true); Now != '}'; Skip(true))
                {
                    Pair(table);
                    Skip(true);
                    if (Now == ',') _at++;
                    else if (Now != '}') throw Wrong("a comma");
                }

                _at++;
                return table;
        }

        var from = _at;
        while (_at < _text.Length && Now is not (',' or ']' or '}' or '#' or '\r' or '\n')) _at++;
        var word = _text[from.._at].Trim();
        return word switch
        {
            "" => throw Wrong("a value"),
            "true" => true,
            "false" => false,
            _ => double.TryParse(word.Replace("_", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number
                : word.Contains(' ') && !Day().IsMatch(word) ? throw Wrong("one value") : word
        };
    }

    /// <summary>Between ' everything is as it stands there, between " a backslash means more; three of them hold several lines.</summary>
    private string Text(char mark)
    {
        var isLong = _text.AsSpan(_at).StartsWith(new string(mark, 3));
        _at += isLong ? 3 : 1;
        if (isLong && Now == '\r') _at++;
        if (isLong && Now == '\n') _at++;
        var text = new StringBuilder();
        while (true)
        {
            if (_at >= _text.Length || !isLong && Now == '\n') throw Wrong("the end of a text");
            if (Now == mark && (!isLong || _text.AsSpan(_at).StartsWith(new string(mark, 3))))
            {
                _at += isLong ? 3 : 1;
                return text.ToString();
            }

            if (mark == '"' && Now == '\\') Escape(text);
            else text.Append(_text[_at++]);
        }
    }

    private void Escape(StringBuilder text)
    {
        _at++;
        var c = Now;
        _at++;
        switch (c)
        {
            case 'b': text.Append('\b'); break;
            case 't': text.Append('\t'); break;
            case 'n': text.Append('\n'); break;
            case 'f': text.Append('\f'); break;
            case 'r': text.Append('\r'); break;
            case '"' or '\\': text.Append(c); break;
            case 'u' or 'U':
                var length = c == 'u' ? 4 : 8;
                if (_at + length > _text.Length || !int.TryParse(_text.AsSpan(_at, length), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code) || code is < 0 or > 0x10FFFF or >= 0xD800 and < 0xE000) throw Wrong("a character's number");
                text.Append(char.ConvertFromUtf32(code));
                _at += length;
                break;
            case '\r' or '\n': // the line goes on in the next one
                while (_at < _text.Length && char.IsWhiteSpace(Now)) _at++;
                break;
            default:
                throw Wrong("something that may stand behind a backslash");
        }
    }

    [GeneratedRegex(@"^\d{4}-\d\d-\d\d \d\d:\d\d\S*$")] private static partial Regex Day(); // the only value with a blank in it

    private char Now => _at < _text.Length ? _text[_at] : '\0';

    private void Take(char c)
    {
        Skip(false);
        if (Now != c) throw Wrong($"“{c}”");
        _at++;
    }

    private void EndLine()
    {
        Skip(false);
        if (_at < _text.Length && Now is not ('\r' or '\n')) throw Wrong("the end of the line");
    }

    /// <summary>Past blanks and remarks.</summary>
    private void Skip(bool lines)
    {
        while (_at < _text.Length)
            if (Now is ' ' or '\t' || lines && Now is '\r' or '\n') _at++;
            else if (Now == '#') while (_at < _text.Length && Now != '\n') _at++;
            else return;
    }

    private FormatException Wrong(string wanted) => new($"TOML, line {_text.AsSpan(0, Math.Min(_at, _text.Length)).Count('\n') + 1}: {wanted} was expected");
}
