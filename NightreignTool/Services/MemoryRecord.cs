using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using NightreignTool.Utilities;

namespace NightreignTool.Services;

/// <summary>
/// A small file of its own (data\memory record.txt) with a line whenever the game's own memory gets clearly fuller, and what was done with the tool just before. Once the memory for physics was full
/// and ended the game, and nobody knows by what: the next time the last lines say it. Each line is written at once, for a crash asks nobody. Nothing of it leaves this computer.
/// </summary>
/// <param name="place">Where the player is, and how many creatures the tool has brought.</param>
public sealed class MemoryRecord(PhysicsMemory physics, MindMemory minds, Func<string> place, Func<DateTime>? now = null)
{
    public const string FileName = "memory record.txt";
    public const double RiseOfPhysics = 15, RiseOfMinds = 2; // MB
    private const int MostDone = 12, MostLines = 400, LinesKept = 200;
    private const double Mb = 1 << 20;

    private readonly List<(DateTime At, string What, string How, int Times)> _done = [];
    private double? _physics, _minds; // in use at the last line, or since then at the least
    private int _lines = -1;

    /// <summary>The user wants it; a switch on the page Settings.</summary>
    public Func<bool> IsOn { get; init; } = () => true;
    private DateTime Now => now?.Invoke() ?? DateTime.Now;

    /// <summary>The user has done this with the tool.</summary>
    public void Did(string what, string how = "")
    {
        if (_done.Count > 0 && _done[^1].What == what) _done[^1] = (Now, what, how, _done[^1].Times + 1);
        else _done.Add((Now, what, how, 1));
        if (_done.Count > MostDone) _done.RemoveAt(0);
    }

    /// <summary>The game has gone: its memory is a new one the next time.</summary>
    public void Forget()
    {
        (_physics, _minds) = (null, null);
        _done.Clear();
    }

    /// <summary>Every few seconds: a line, when more is in use by a clear step.</summary>
    public void Look()
    {
        if (!IsOn() || physics.Look() is not { } p) return;
        var used = (p.Total - p.Free) / Mb;
        double? mind = minds.Look() is { } m ? (m.Total - m.Free) / Mb : null;
        var isFirst = _physics == null;
        if (!isFirst && used - _physics < RiseOfPhysics && !(mind - _minds >= RiseOfMinds))
        {
            _physics = Math.Min(used, _physics!.Value);
            _minds = mind is { } less && _minds is { } before ? Math.Min(less, before) : mind;
            return;
        }

        var done = _done.Count == 0 ? "nothing done with the tool" : string.Join(", ", _done.Select(d => $"{d.What}{(d.How == "" ? "" : $": {d.How}")}{(d.Times > 1 ? $" x{d.Times}" : "")} ({Math.Max(0, (Now - d.At).TotalSeconds):F0} s ago)"));
        Write(string.Create(CultureInfo.InvariantCulture, $"{Now:yyyy-MM-dd HH:mm:ss} | {(isFirst ? "start" : $"{used - _physics:+0;-0} MB")} | physics {used:F0} of {p.Total / Mb:F0} MB | minds {(mind is { } u ? $"{u:F1} MB" : "?")} | {place()} | {done}"));
        (_physics, _minds) = (used, mind);
        _done.Clear();
    }

    private void Write(string line)
    {
        var path = AppPaths.PathOf(FileName);
        try
        {
            if (_lines < 0) _lines = File.Exists(path) ? File.ReadLines(path).Count() : 0;
            if (_lines >= MostLines)
            {
                var last = File.ReadLines(path).TakeLast(LinesKept).ToList();
                AppPaths.Save(FileName, string.Join("\n", last) + "\n");
                _lines = last.Count;
            }

            File.AppendAllText(path, line + "\n");
            _lines++;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // another program reads it just now: the next line comes
        }
    }
}
