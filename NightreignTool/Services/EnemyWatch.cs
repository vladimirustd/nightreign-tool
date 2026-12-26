using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using NightreignTool.GameData;
using NightreignTool.Interfaces;
using NightreignTool.ViewModels;
using static NightreignTool.Memory.Offsets;

namespace NightreignTool.Services;

/// <summary>Who of the enemies is near, who has been hurt and who has fallen: read once for everything in the tool that asks for it.</summary>
public sealed class EnemyWatch(IMemoryService memory, CreatureService creatures)
{
    /// <summary>
    /// The teams against the players, from the game's own two tables of sides (0x399A120, 0x398D410): their minds seek the players, and blows count both ways; and 29,
    /// the rival of all. Most bosses in the open, in evergaols and in forts are of 33, which was missing here: nothing in the tool saw them.
    /// </summary>
    public static bool IsEnemyTeam(int team) => team is >= 6 and <= 9 or 11 or 12 or >= 16 and <= 22 or 24 or 25 or 27 or 29 or >= 32 and <= 45 or >= 48 and <= 76 or 80;

    /// <summary>Where a character says that he has appeared.</summary>
    public const int Awake = 0x1F2, IsAwakeBit = 0x80;

    /// <summary>One enemy as it was at the last look.</summary>
    /// <param name="Handle">Tells it from the next one that gets the same place.</param>
    /// <param name="IsOwn">The tool has brought it.</param>
    /// <param name="IsAwake">False: the run has loaded it, but it does not appear yet (the boss of the coming night; a sealed prisoner has no block number and is left out before).</param>
    public sealed record Foe(nint Who, long Handle, int Npc, int Model, int Team, Vector3 At, float Distance, int Hp, int MostHp, bool IsOwn, bool IsAwake)
    {
        /// <summary>The game drew a boss's health bar for it a moment ago, or for the one in whose place it stands. Only told of one that falls.</summary>
        public bool HasBar { get; init; }

        /// <summary>The game names another player as the one who brought it down. When it names nobody, this is false. Only told of one that falls.</summary>
        public bool IsAnothers { get; init; }

        public bool IsBoss => Team == BossTeam || BossKinds.Of(Npc) != BossKind.None;
        public double Share => MostHp > 0 ? Math.Clamp((double)Hp / MostHp, 0, 1) : 0;
    }

    /// <summary>Another player of the run.</summary>
    public sealed record Friend(nint Who, Vector3 At, float Distance, int Hp, int MostHp)
    {
        public double Share => MostHp > 0 ? Math.Clamp((double)Hp / MostHp, 0, 1) : 0;
    }

    public const int BossTeam = 7, BigFoeTeam = 33; // 33: most bosses in the open, in evergaols and in forts

    private const int HeadSize = 0x200, ModulesSize = 0x70, PhysicsModule = 0x68, Health = 0x140, MostCharacters = 4096;
    private const float FarAway = 250;

    private Dictionary<nint, Foe> _last = [];
    private readonly HashSet<long> _lie = [], _wereLying = []; // of the tool's own, by their handles: whose fall is known, and who had no health at the last look though nobody had seen him alive
    private bool _rested = true;

    /// <summary>The living ones, the nearest first.</summary>
    public IReadOnlyList<Foe> All { get; private set; } = [];

    /// <summary>The other players whose characters this game has loaded, also those who are down.</summary>
    public IReadOnlyList<Friend> Players { get; private set; } = [];

    /// <summary>One that was seen alive has no health any more.</summary>
    public event Action<Foe>? Fell;

    /// <summary>One has lost this much health since the last look.</summary>
    public event Action<Foe, int>? Hurt;

    /// <summary>Who wants to know about them all the time. When nobody does, nobody looks: an idle tool shall cost the game nothing.</summary>
    public List<Func<bool>> Askers { get; } = [];
    public bool IsWanted => Askers.Any(a => a());

    private const int Fresh = 200, Stale = 2000; // milliseconds
    private long _looked;

    /// <summary>For what happens once: a new look, unless the last one is only a moment old.</summary>
    public void Refresh(nint me)
    {
        if (Environment.TickCount64 - _looked > Fresh) Look(me);
    }

    /// <summary>Whom nobody shall count, such as those who wait out of sight while another one stands in their place.</summary>
    public Func<nint, bool> Ignored { get; set; } = _ => false;

    /// <summary>Who stands in whose place: the handle of the old one, whose health bar it is, and the new one, who is fought.</summary>
    public Func<IEnumerable<(long Old, nint New)>> StandIns { get; set; } = () => [];

    private const int BarLasts = 3000, MostInBar = 32; // milliseconds: the game may take a bar away just when its boss falls
    private readonly Dictionary<long, long> _bars = []; // handles, and when they were last seen in a bar

    /// <summary>Whose health bars the game draws at the bottom of the screen now.</summary>
    private void LookAtBars()
    {
        var now = Environment.TickCount64;
        foreach (var old in _bars.Where(b => now - b.Value > BarLasts).Select(b => b.Key).ToList()) _bars.Remove(old);
        if (Hud.Base == 0 || memory.Read<nint>(Hud.Base) is not (var hud and not 0)) return;
        var bars = new byte[Hud.BossBarSize * Hud.BossBarCount];
        if (!memory.TryReadBytes(hud + Hud.BossBars, bars)) return;
        for (var bar = 0; bar < bars.Length; bar += Hud.BossBarSize)
        {
            long first = BitConverter.ToInt64(bars, bar + Hud.BarFirst), count = (BitConverter.ToInt64(bars, bar + Hud.BarEnd) - first) / 8;
            if (BitConverter.ToInt32(bars, bar + Hud.BarName) == -1 || first == 0 || count is <= 0 or > MostInBar) continue;
            foreach (var handle in memory.ReadArray<long>((nint)first, (int)count)) _bars[handle] = now;
        }

        if (_bars.Count == 0) return;
        foreach (var (old, stands) in StandIns())
            if (stands != 0 && _bars.TryGetValue(old, out var seen)) _bars[memory.Read<long>(stands + ChrIns.Handle)] = seen;
    }

    /// <summary>In a version of the game whose bars are not known, whoever counts as a boss.</summary>
    private bool HasBar(Foe foe) => Hud.Base == 0 ? foe.IsBoss : _bars.ContainsKey(foe.Handle);

    /// <summary>Nobody asks at the moment: what happens until the next look is no news.</summary>
    public void Rest() => _rested = true;

    /// <param name="me">The player's character; its place is the middle.</param>
    public void Look(nint me)
    {
        var world = memory.Read<nint>(WorldChrMan.Base);
        if (world == 0 || me == 0) return;
        var own = creatures.All().ToHashSet();
        // what happened in a pause is no news. But when the window stood still for a moment, the tool's own are still counted on: the next boss of a rush waits for the fall of the last one
        if (_rested || Environment.TickCount64 - _looked > Stale) _last = _rested ? [] : _last.Where(l => own.Contains(l.Key)).ToDictionary();
        _looked = Environment.TickCount64;
        LookAtBars();
        var from = PlaceOf(me);
        nint first = memory.Read<nint>(world + WorldChrMan.ChrInsByUpdatePrioBegin), end = memory.Read<nint>(world + WorldChrMan.ChrInsByUpdatePrioEnd);
        var count = (end - first) / 8;
        if (first == 0 || count is <= 0 or > MostCharacters) return;
        var now = new Dictionary<nint, Foe>();
        var fallen = new List<Foe>();
        var killers = new Dictionary<long, long>(); // of the fallen, by their handles
        var others = new HashSet<long>(); // the other players' handles
        var hurt = new List<(Foe, int)>();
        var players = new List<Friend>();
        var head = new byte[HeadSize];
        foreach (var at in memory.ReadArray<long>(first, (int)count))
        {
            var who = (nint)at;
            if (who == 0 || who == me || !memory.TryReadBytes(who, head)) continue;
            int team = head[ChrIns.TeamType], model = BitConverter.ToInt32(head, ChrIns.ChrId);
            var modules = (nint)BitConverter.ToInt64(head, ChrIns.Modules);
            var isPlayer = model == 0 && team is 1 or 2 && !own.Contains(who);
            if (BitConverter.ToUInt32(head, ChrIns.BlockId) == uint.MaxValue || !isPlayer && !IsEnemyTeam(team) || modules == 0 || Ignored(who)) continue;
            var parts = memory.ReadBytes(modules, ModulesSize);
            nint data = (nint)BitConverter.ToInt64(parts), physics = (nint)BitConverter.ToInt64(parts, PhysicsModule);
            if (data == 0 || physics == 0) continue;
            var place = memory.Read<Vector3>(physics + (int)ChrIns.ChrPhysicsOffsets.Coords);
            var health = memory.ReadArray<int>(data + Health, 2);
            if (isPlayer)
            {
                others.Add(BitConverter.ToInt64(head, ChrIns.Handle));
                players.Add(new Friend(who, place, Vector3.Distance(from, place), health[0], health[1]));
                continue;
            }

            var foe = new Foe(who, BitConverter.ToInt64(head, ChrIns.Handle), BitConverter.ToInt32(head, ChrIns.NpcParamId), model, team, place, Vector3.Distance(from, place), health[0], health[1], own.Contains(who),
                (head[Awake] & IsAwakeBit) != 0);
            if (foe.Distance > FarAway) continue;
            if (foe.Hp <= 0) killers[foe.Handle] = BitConverter.ToInt64(head, ChrIns.KilledBy);
            if (_last.TryGetValue(who, out var before) && before.Handle == foe.Handle && before.Hp > foe.Hp)
            {
                hurt.Add((foe, before.Hp - Math.Max(0, foe.Hp)));
                if (foe.Hp <= 0 && (!foe.IsOwn || _lie.Add(foe.Handle))) fallen.Add(foe);
            }

            if (foe.Hp > 0)
            {
                now[who] = foe;
                _lie.Remove(foe.Handle); // the game gives the next one in a place the handle of the last one: what is known is known of him who has gone
                _wereLying.Remove(foe.Handle);
            }
            else if (foe.IsOwn && foe.MostHp > 0 && !_lie.Contains(foe.Handle)) // nobody has seen him alive: one who is just being made has no health either, but not at two looks
            {
                if (_rested) _lie.Add(foe.Handle);
                else if (!_wereLying.Add(foe.Handle) && _lie.Add(foe.Handle)) fallen.Add(foe);
            }
        }

        _rested = false;
        All = now.Values.OrderBy(f => f.Distance).ToList();
        foreach (var (who, before) in _last) // left out of this look for a moment: he is remembered as he was
            if (own.Contains(who) && !now.ContainsKey(who) && !_lie.Contains(before.Handle)) now[who] = before;
        _last = now;
        Players = players;
        foreach (var (foe, by) in hurt) Hurt?.Invoke(foe, by);
        foreach (var foe in fallen) Fell?.Invoke(foe with { HasBar = HasBar(foe), IsAnothers = others.Contains(killers[foe.Handle]) });
        foreach (var foe in fallen) _bars.Remove(foe.Handle); // the next one in this place may get his handle
    }

    /// <summary>Another map: nobody of them is there any more.</summary>
    public void Forget()
    {
        (_last, All, Players, _rested) = ([], [], [], true);
        _lie.Clear();
        _wereLying.Clear();
        _bars.Clear();
    }

    private Vector3 PlaceOf(nint who) => memory.Read<Vector3>(memory.FollowPointers(who, ChrIns.ChrPhysicsModule, true, false) + (int)ChrIns.ChrPhysicsOffsets.Coords);
}
