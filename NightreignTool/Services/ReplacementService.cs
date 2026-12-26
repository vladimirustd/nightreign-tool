using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using NightreignTool.Interfaces;
using static NightreignTool.Memory.Offsets;

namespace NightreignTool.Services;

/// <summary>
/// Puts another creature in the place of one that is there. The old one is not killed: it waits out of sight, takes its health from
/// the new one, and falls when the new one falls. So the run goes on as if it had been beaten: its reward, its door, its health bar.
/// </summary>
/// <param name="lead">Takes the lead of somebody whom another player's game may move.</param>
/// <param name="isShared">Others are in the run.</param>
public sealed class ReplacementService(IChrInsService characters, CreatureService creatures, Action<nint>? lead = null, Func<bool>? isShared = null)
{
    private bool IsShared => isShared?.Invoke() ?? creatures.IsShared;
    private void Lead(nint who) => (lead ?? creatures.Lead)(who);

    private const float Below = 40, Hidden = 0.01f; // metres under its place; its size there

    // No place is kept: the game moves the origin of its coordinates while the player travels.
    private sealed record Pair(nint Old, long OldHandle, bool HadNoAi, bool HadNoDamage, bool HadNoGravity, float Size)
    {
        public nint New { get; set; }

        /// <summary>The new one has been seen alive: before its model is loaded it may have no health yet.</summary>
        public bool HasLived { get; set; }

        /// <summary>Another one is about to take the new one's place.</summary>
        public bool IsHeld { get; set; }
    }

    /// <summary>What has become of the new one.</summary>
    public enum Fate { Comes, Fights, Fell, Gone }

    /// <summary>Only who was alive and then has no health left was beaten. One that is simply not there any more never came, found no ground
    /// or was taken away: nobody has earned the old one's reward.</summary>
    public static Fate FateOf(bool isThere, int health, bool hasLived) => !isThere ? Fate.Gone : health > 0 ? Fate.Fights : hasLived ? Fate.Fell : Fate.Comes;

    private readonly List<Pair> _pairs = [];

    // A single move of somebody can get lost between two steps of the game: whoever comes back up is held until he is there.
    private sealed class Return(Pair pair, Vector3 at, bool falls)
    {
        public Pair Pair { get; } = pair;
        public Vector3 At { get; } = at;
        public bool Falls { get; } = falls; // he dies when he stands
        public int Steady, Ticks;
    }

    // With others in the run whoever comes back has to stand there until their games have heard of it: one of them may have got the lead of him
    // back, and moves him under the ground again as soon as this game lets go.
    private const int SteadyTicks = 4, SteadyShared = 25, MostTicks = 40, MostShared = 120, LeadEvery = 10, MostMoves = 8;
    private const float Close = 1.5f;
    private readonly List<Return> _returns = [];

    public int Count => _pairs.Count + _returns.Count;
    public string LastError { get; private set; } = "";

    /// <summary>Who waits, his handle, and who stands in his place.</summary>
    public IReadOnlyList<(nint Old, long Handle, nint New)> Pairs => _pairs.Select(p => (p.Old, p.OldHandle, p.New)).ToList();

    public bool Has(nint who) => _pairs.Any(p => p.Old == who || p.New == who) || _returns.Any(r => r.Pair.Old == who);

    public bool Replace(nint old, CreatureOrder with)
    {
        LastError = "";
        if (old == 0 || characters.GetCurrentHp(old) <= 0) return Fail("nobody is there to be replaced");
        if (_pairs.FirstOrDefault(p => p.New == old) is { } again) // the new one is replaced once more: the first one still waits
        {
            var next = creatures.Spawn(with, GroundUnder(old), AngleOf(old));
            if (next == 0) return Fail(creatures.LastError);
            creatures.Remove(old);
            Renew(old, next);
            return true;
        }

        if (Has(old)) return Fail("it is already replaced");
        if (creatures.IsMounted(old)) return Fail("a rider and his horse belong together and stay");
        var place = characters.GetLocalCoords(old);
        var made = creatures.Spawn(with, GroundUnder(old), AngleOf(old));
        if (made == 0) return Fail(creatures.LastError);
        if (creatures.All().Contains(old)) // one of the tool's own: nothing hangs on it
        {
            creatures.Remove(old);
            return true;
        }

        var pair = new Pair(old, characters.GetHandleByChrIns(old), characters.IsAiDisabled(old), characters.IsNoDamageEnabled(old), characters.IsNoGravity(old), creatures.SizeOf(old)) { New = made };
        _pairs.Add(pair);
        Lead(old); // its place and its health must follow this game, in the others' games too
        Hide(pair);
        for (var i = 0; i < MostMoves; i++) // a move can get lost between two steps of the game
        {
            characters.SetLocalCoords(old, place - Vector3.UnitY * Below);
            Thread.Sleep(20);
            if (place.Y - characters.GetLocalCoords(old).Y > Below / 2) break;
        }

        return true;
    }

    /// <summary>The old ones, who wait out of sight or are just coming back up: this game has to keep moving them, or they are back where they
    /// stood. Their fall is the new one's, and has been counted.</summary>
    public IReadOnlyCollection<nint> Waiting => [.. _pairs.Select(p => p.Old), .. _returns.Select(r => r.Pair.Old)];

    /// <summary>The new one makes room for another: until <see cref="Renew"/> nothing is made of it that it is gone.</summary>
    public void Hold(nint who)
    {
        if (_pairs.FirstOrDefault(p => p.New == who) is { } p) p.IsHeld = true;
    }

    /// <summary>Another one stands in the new one's place now; 0: nobody, so the old one comes back.</summary>
    public void Renew(nint was, nint now)
    {
        if (_pairs.FirstOrDefault(p => p.New == was) is { } p) (p.New, p.HasLived, p.IsHeld) = (now, false, false);
    }

    /// <summary>Several times a second while a character is in a map. Gives how many fell just now.</summary>
    public int Tick()
    {
        if (Count == 0) return 0;
        var there = creatures.All().ToHashSet();
        var near = characters.GetNearbyChrInsEntries().Select(e => e.ChrIns).ToHashSet();
        var fell = Settle(near);
        foreach (var p in _pairs.ToList())
        {
            // the game took the old one away: it left the loaded part of the world, or the map has ended
            if (!near.Contains(p.Old) || characters.GetHandleByChrIns(p.Old) != p.OldHandle)
            {
                _pairs.Remove(p);
                continue;
            }

            var isThere = there.Contains(p.New);
            var now = isThere ? characters.GetCurrentHp(p.New) : 0;
            var fate = p.IsHeld ? Fate.Comes : FateOf(isThere, now, p.HasLived);
            if (fate is Fate.Fell or Fate.Gone)
            {
                _pairs.Remove(p);
                Show(p, fate == Fate.Fell ? characters.GetLocalCoords(p.New) : Above(p), fate == Fate.Fell);
                continue;
            }

            if (fate == Fate.Fights)
            {
                p.HasLived = true;
                characters.SetHp(p.Old, Math.Max(1, (int)((long)now * characters.GetMaxHp(p.Old) / Math.Max(1, characters.GetMaxHp(p.New)))));
            }

            Hide(p);
        }

        return fell;
    }

    private Vector3 GroundUnder(nint who) => characters.GetLocalCoords(who) is var at && creatures.Ground.Under(at, 1.5f, 40) is { } ground ? ground : at;

    /// <summary>The old one stands where it stood; the new one is gone.</summary>
    public void Undo(nint who)
    {
        if (_pairs.FirstOrDefault(p => p.New == who || p.Old == who) is not { } p) return;
        _pairs.Remove(p);
        creatures.Remove(p.New);
        if (characters.GetNearbyChrInsEntries().Any(e => e.ChrIns == p.Old) && characters.GetHandleByChrIns(p.Old) == p.OldHandle) Show(p, Above(p), false);
    }

    /// <summary>The old ones stand where they stood; the new ones are gone.</summary>
    public void UndoAll()
    {
        var near = characters.GetNearbyChrInsEntries().Select(e => e.ChrIns).ToHashSet();
        foreach (var p in _pairs)
        {
            creatures.Remove(p.New);
            if (near.Contains(p.Old) && characters.GetHandleByChrIns(p.Old) == p.OldHandle) Show(p, Above(p), false);
        }

        _pairs.Clear();
    }

    /// <summary>For the last moment before the tool leaves the game: waits until everybody stands where he belongs.</summary>
    public void Finish()
    {
        for (var i = 0; i < MostShared && _returns.Count > 0; i++)
        {
            Settle(characters.GetNearbyChrInsEntries().Select(e => e.ChrIns).ToHashSet());
            Thread.Sleep(30);
        }
    }

    private int Settle(HashSet<nint> near)
    {
        var fell = 0;
        foreach (var r in _returns.ToList())
        {
            var p = r.Pair;
            if (!near.Contains(p.Old) || characters.GetHandleByChrIns(p.Old) != p.OldHandle)
            {
                _returns.Remove(r);
                continue;
            }

            if (r.Ticks % LeadEvery == 0) Lead(p.Old);
            if (Vector3.Distance(characters.GetLocalCoords(p.Old), r.At) < Close) r.Steady++;
            else
            {
                r.Steady = 0;
                characters.SetLocalCoords(p.Old, r.At);
            }

            var isLong = IsShared && !r.Falls; // the fall itself goes to everybody
            r.Ticks++;
            if (r.Steady < (isLong ? SteadyShared : SteadyTicks) && r.Ticks < (isLong ? MostShared : MostTicks)) continue;
            _returns.Remove(r);
            characters.ToggleNoGravity(p.Old, p.HadNoGravity);
            characters.ToggleNoDamage(p.Old, p.HadNoDamage);
            characters.ToggleTargetAi(p.Old, p.HadNoAi);
            if (!r.Falls) continue;
            characters.SetHp(p.Old, 0);
            fell++;
        }

        return fell;
    }

    /// <summary>Another map: nobody of them is there any more.</summary>
    public void Forget()
    {
        _pairs.Clear();
        _returns.Clear();
    }

    private void Hide(Pair p)
    {
        characters.ToggleTargetAi(p.Old, true);
        characters.ToggleNoDamage(p.Old, true); // the ring must not kill it early
        characters.ToggleNoGravity(p.Old, true); // it hangs there; once it falls, no move stops it any more
        creatures.SetSize(p.Old, Hidden);
    }

    private Vector3 Above(Pair p) => characters.GetLocalCoords(p.Old) + Vector3.UnitY * Below;

    private void Show(Pair p, Vector3 at, bool falls)
    {
        creatures.SetSize(p.Old, p.Size);
        characters.SetLocalCoords(p.Old, at);
        _returns.Add(new Return(p, at, falls));
    }

    /// <summary>Those whom an earlier start of the tool has hidden and could not bring back, because it was ended by force or crashed: they hang under their places, and
    /// the run waits for their fall for ever. Nobody else is that small and has no mind.</summary>
    /// <returns>How many come back.</returns>
    public int BringBackForgotten()
    {
        var own = creatures.All().ToHashSet();
        var forgotten = characters.GetNearbyChrInsEntries().Select(e => e.ChrIns).Where(c => Math.Abs(creatures.SizeOf(c) - Hidden) < Hidden / 10 && !own.Contains(c) && !Has(c) && characters.IsAiDisabled(c) && characters.GetCurrentHp(c) > 0).ToList();
        foreach (var who in forgotten)
        {
            var pair = new Pair(who, characters.GetHandleByChrIns(who), false, false, false, 1);
            Show(pair, Above(pair), false);
        }

        return forgotten.Count;
    }

    public float AngleOf(nint who) => creatures.AngleOf(who);

    private bool Fail(string why)
    {
        LastError = why;
        return false;
    }
}
