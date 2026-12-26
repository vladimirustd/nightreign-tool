using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Numerics;
using NightreignTool.Interfaces;
using Iced.Intel;
using static NightreignTool.Memory.Offsets;
using static Iced.Intel.AssemblerRegisters;

namespace NightreignTool.Services;

/// <summary>
/// Creatures every player of the run sees and fights. The game has a way of its own to bring a character into everybody's game: the
/// raised enemies of the Revenant. Each player, whatever his hero, has six places for them; the game tells the others which character
/// stands in a place, and from then on carries its position, health and hits over. A raised one is a friend of all players; an enemy
/// becomes of it through a special effect that changes the side, which the game tells the others too. They need no tool for any of it.
/// </summary>
public sealed class SharedCreatures(IMemoryService memory, IChrInsService characters)
{
    // game 1.3.3
    private const int MakeInPlace = 0x3918D0, Hold = 0x3D78D0, LetGo = 0x3D7920, SetKind = 0x3D7490, PutAt = 0x3D7130, StandUp = 0x5B0;
    private const int MakeInSet = 0x4ABDF0, PlaceInSet = 0x4AC790, Delete = 0x51B2B0, SetTeam = 0x3D77C0, ShortText = 0x2C08C90;
    private const int LeadHere = 0x4EAFE0, ClaimLead = 0x4EA470, TellEverybody = 0xDF24D0, Clock = 0x3CEFA0;
    private const int VoiceReady = 0x4706E98, Voice = 0x3B0F800, SetVoice = 0x610;
    private const int RaisedSet = 0x9AF0, SetCount = 0x10, SetEntries = 0x18, EntrySize = 0x10, NetSync = 0x17530;
    private const int RaiseModule = 0x168, ModuleTable = 0x10, MapOf = 0x40, MapAround = 0x44, NetHandle = 0x78, LoadedFlags = 0x1F6;
    private const int HoldControl = 0x18, HoldFlags = 0x0A;
    private const int RaisedKind = 5, Highest = 0xFFF, PlaceMessage = 0x1B, EffectMessage = 0x24;
    private const byte IsLoaded = 0x40, IsHeldFlag = 0x04;

    // The game marks whoever stands in a raise place: he looks like a spirit, has no health bar, and leaves no runes and no loot.
    private const int RaisedFlags = 0x1F9, IsRaised = 0x40, RaisedKindFlags = 0x1F7, IsPlainRaised = 0x10;
    private const byte RaisedTeam = 0x2F;

    /// <summary>The special effects by which a side, a look or a stance changes in every player's game. What this mod has not is 0, and the game is not asked for it.</summary>
    private static GameData.Means Means => GameData.Pack.Current.Data.Means;

    /// <summary>So long lasts the Bewitching Branch, and it cannot be taken off the others.</summary>
    public const int CharmSeconds = 180;

    /// <summary>Places for one player.</summary>
    public const int Places = 6;
    private const int FirstPlace = 4, PlacesInSet = 10, SetsBefore = 2, MostNumber = 32;

    /// <summary>The game is built for three players and has places for their creatures; a co-op mod may let more play. Whoever has no places there may not bring any: the game would write behind the end of its list.</summary>
    private bool HasPlaces(int number) =>
        number is >= 0 and < MostNumber && memory.Read<nint>(WorldChrMan.Base) is var world and not 0 && memory.Read<nint>(world + RaisedSet + SetEntries) != 0 && (number + SetsBefore + 1) * PlacesInSet <= memory.Read<int>(world + RaisedSet + SetCount);

    // a player's table: his name, his number in the run, then the places
    public const int TableSize = 0x240;
    private const int Number = 8, FirstRow = 0x50, RowSize = 0x50, RowState = 8, RowFlags = 0x44;
    private const byte Free = 0xFF, Ending = 3, Ours = 4; // the game knows 0 to 3; it leaves 4 alone, so nothing drains or ends ours
    private const byte Placed = 1;

    public const int MessageSize = 0x30;
    private const byte Comes = 0, Stands = 1, Went = 2;

    // Give remote peers time to finish async-loading cold custom models (e.g. 28 MB c2120) before 0x1B Stands runs 0x390D40,
    // which calls StandUp + LetGo without checking IsLoaded on the receiving machine.
    public const double RemoteLoadGrace = 2.0;
    private const double GiveUpAfter = 12, FirstTelling = 0.4, LastingTelling = 15;
    private static readonly double[] Tellings = [1, 2, 5, 10];

    public enum StandState { Wait, Stand, GiveUp }

    /// <summary>When a raised creature may stand up: only once locally loaded, held (as in vanilla 0x392810), and past
    /// <see cref="RemoteLoadGrace"/> so teammates without this tool finish loading before 0x1B Stands arrives.</summary>
    /// <param name="grace">Nobody else is there: nobody has to be waited for (0).</param>
    public static StandState ReadyToStand(bool isLoaded, bool isHeld, double elapsedSeconds, double grace = RemoteLoadGrace) =>
        isLoaded && isHeld && elapsedSeconds >= grace ? StandState.Stand
        : elapsedSeconds >= GiveUpAfter ? StandState.GiveUp
        : StandState.Wait;

    public string LastError { get; private set; } = "";

    /// <summary>Others are in the run: what comes has to load in their games too.</summary>
    public Func<bool> HasOthers { get; init; } = () => true;

    /// <summary>One creature in a player's table.</summary>
    public readonly record struct Row(int Place, long Name, byte State)
    {
        public bool IsOurs => State == Ours;
        public bool IsThere => State != Free && State != Ending;
    }

    /// <summary>What is known of one of ours: it is held until its model is loaded, then it stands up.</summary>
    private sealed class Known(nint who, long name, CreatureOrder order, float angle, uint map, Vector3 spot)
    {
        public nint Who { get; } = who;
        public long Name { get; } = name;
        public CreatureOrder Order { get; } = order;
        public float Angle { get; } = angle;
        public uint Map { get; } = map;
        public Vector3 Spot { get; } = spot; // on the map: the scene's origin moves while the player travels
        public DateTime Since { get; } = DateTime.Now;
        public DateTime Next { get; set; }
        public bool IsStanding { get; set; }
        public int Told { get; set; }
    }

    private readonly Dictionary<nint, Known> _known = [];

    #region Mine

    /// <summary>Those this tool has brought into everybody's game.</summary>
    public List<nint> Mine() => TableOf(Me) is var table and not 0 ? In(table, r => r.IsOurs).Select(x => x.Who).ToList() : [];

    /// <summary>Brings one. It stands up a moment later, through <see cref="Settle"/>.</summary>
    /// <param name="at">The ground it shall stand on, in the loaded scene.</param>
    public nint Spawn(CreatureOrder order, Vector3 at, float angle)
    {
        LastError = "";
        var me = Me;
        var table = TableOf(me);
        if (table == 0) return Fail("the game has no room for shared creatures yet");
        var bytes = memory.ReadBytes(table, TableSize);
        var number = BitConverter.ToInt32(bytes, Number);
        if (number is < 0 or >= MostNumber) return Fail("your number in the run is not known yet");
        if (!HasPlaces(number)) return Fail($"the game has no places for creatures of a player with your number ({number + 1}); it is made for three. Whoever joined before you can bring some");
        foreach (var lost in Rows(bytes).Where(r => r.IsOurs && !(At(number, r.Place) is var stands and not 0 && HandleOf(stands) == r.Name))) // the game took him away by itself: his place is free
        {
            memory.Write(table + FirstRow + lost.Place * RowSize + RowState, Free);
            bytes[FirstRow + lost.Place * RowSize + RowState] = Free;
        }

        var place = FreePlace(bytes);
        if (place < 0) return Fail($"{Places} are the most while others play with you: take some away first");

        if (OnMap(at) is not var (map, spot)) return Fail("this place cannot be told to the others");

        var game = memory.Game;
        if (memory.Read<nint>(Matchmaking.GameSessionManager) == 0) return Fail("the game is not connected");
        var (npc, think, chara) = (order.Who.Npc, order.Who.Think, order.Who.Chara > 0 ? order.Who.Chara : -1);
        nint who;
        long name;
        if (order.IsBody)
        {
            who = MakeBody(order.Who, number, place, at, PlainAngle(angle));
            name = who == 0 ? 0 : HandleOf(who);
        }
        else
        {
            var given = game.Room(16);
            if (!game.CallRva(MakeInPlace, table, given, number, place, game.Scratch(npc, think, chara), 1)) return Fail(game.LastError);
            name = memory.Read<long>(given);
            who = At(number, place);
        }

        if (who == 0 || name is 0 or -1) return Fail(game.LastError == "" ? "the game did not make it" : game.LastError);

        // our own mark first: if a later step fails, the creature can still be taken away
        var row = table + FirstRow + place * RowSize;
        memory.Write(row, name);
        memory.Write(row + RowFlags, (byte)(memory.Read<byte>(row + RowFlags) | Placed));
        memory.Write(row + RowState, Ours);
        if (order.Side != Side.Ally) Unmark(who);

        var yaw = PlainAngle(angle);
        var ready = game.CallRva(Hold, who)
                    && game.CallRva(SetKind, who, RaisedKind)
                    && game.CallRva(PutAt, who, game.Scratch(at.X, at.Y, at.Z, 1f), game.Scratch(0f, yaw, 0f, 0f))
                    && Lead(who);
        if (ready && memory.Read<nint>(memory.BaseAddress + VoiceReady) != 0)
            ready = game.Call(memory.Read<nint>(memory.Read<nint>(who) + SetVoice), who, memory.BaseAddress + Voice);
        ready = ready && Tell(PlaceMessage, Arrival(name, npc, think, chara, yaw, map, spot));
        if (!ready)
        {
            var why = game.LastError;
            Remove(who);
            return Fail(why);
        }

        lock (_known) _known[who] = new Known(who, name, order, yaw, map, spot);
        return who;
    }

    /// <summary>One that follows this player's pad instead of a mind of its own (<see cref="BodyService"/>): the same steps as the game's own
    /// for a raised creature, with the one mark it sets for the Executor's beast. In the others' games it is made as every raised creature.</summary>
    private nint MakeBody(GameData.CreatureInfo who, int number, int place, Vector3 at, float yaw)
    {
        var game = memory.Game;
        var world = memory.Read<nint>(WorldChrMan.Base);
        if (!game.CallRva(PlaceInSet, out var old, world + RaisedSet, number, FirstPlace + place) || old != 0 && !game.CallRva(Delete, world, (nint)old)) return 0;
        var room = game.Room(BodyOrderSize);
        memory.WriteBytes(room, BodyOrder(room, memory.BaseAddress + ShortText, who, at, yaw));
        var (made, module) = (game.Room(3 * 8), memory.BaseAddress);
        if (!game.RunCode(MadeAndLed(module + MakeInSet, module + LeadHere, module + ClaimLead, world + RaisedSet, room, number, FirstPlace + place, memory.Read<nint>(world + NetSync), made))) return 0;
        var body = memory.Read<nint>(made);
        if (body == 0) return 0;
        memory.SetBitValue(body + RaisedFlags, IsRaised, true);
        memory.SetBitValue(body + RaisedKindFlags, IsPlainRaised, true);
        return game.CallRva(SetTeam, body, game.Scratch<byte>(RaisedTeam)) ? body : 0;
    }

    /// <summary>Makes a character and takes its lead before the game's next frame begins, as the game does itself for a raised creature. Between two
    /// calls of the tool lie frames, and in a session nobody led the new one in them.</summary>
    /// <param name="made">Room for the character's address, and for its name twice: each call uses up the one it gets.</param>
    public static byte[] MadeAndLed(nint make, nint leadHere, nint claim, nint set, nint order, int number, int place, nint net, nint made)
    {
        var c = new Assembler(64);
        var end = c.CreateLabel();
        c.push(rbx);
        c.sub(rsp, 0x20);
        c.mov(rcx, (ulong)set);
        c.mov(rdx, (ulong)order);
        c.mov(r8d, number);
        c.mov(r9d, place);
        c.mov(rax, (ulong)make);
        c.call(rax);
        c.mov(r11, (ulong)made);
        c.mov(__qword_ptr[r11], rax);
        c.test(rax, rax);
        c.je(end);
        c.mov(rbx, __qword_ptr[rax + NetHandle]);
        c.cmp(rbx, -1);
        c.je(end); // it has no name between the games: nobody to share with
        foreach (var (call, last, room) in new[] { (leadHere, 1, made + 8), (claim, Highest, made + 16) })
        {
            c.mov(rcx, (ulong)net);
            c.test(rcx, rcx);
            c.je(end);
            c.mov(rdx, (ulong)room);
            c.mov(__qword_ptr[rdx], rbx);
            c.mov(r8d, last);
            c.mov(rax, (ulong)call);
            c.call(rax);
        }

        c.Label(ref end);
        c.add(rsp, 0x20);
        c.pop(rbx);
        c.ret();
        using var stream = new MemoryStream();
        c.Assemble(new StreamCodeWriter(stream), 0);
        return stream.ToArray();
    }

    /// <summary>The next step for each of ours: stand up once loaded, held, and past <see cref="RemoteLoadGrace"/>, then say whose side
    /// it is on. Several calls into the game, so not on the window's thread.</summary>
    public void Settle()
    {
        List<Known> all;
        lock (_known) all = [.. _known.Values];
        if (all.Count == 0) return;
        var mine = Mine().ToHashSet();
        foreach (var k in all)
        {
            if (!mine.Contains(k.Who) || HandleOf(k.Who) != k.Name)
            {
                lock (_known) _known.Remove(k.Who);
                continue;
            }

            var now = DateTime.Now;
            if (!k.IsStanding)
            {
                var isLoaded = (memory.Read<byte>(k.Who + LoadedFlags) & IsLoaded) != 0;
                var holder = memory.Read<nint>(k.Who + HoldControl);
                var isHeld = holder != 0 && (memory.Read<byte>(holder + HoldFlags) & IsHeldFlag) != 0;
                var state = ReadyToStand(isLoaded, isHeld, (now - k.Since).TotalSeconds, HasOthers() ? RemoteLoadGrace : 0);
                if (state == StandState.Wait) continue;
                if (state == StandState.GiveUp || !MakeStand(k))
                {
                    Remove(k.Who);
                    continue;
                }

                k.IsStanding = true;
                k.Next = now.AddSeconds(FirstTelling); // standing up clears the effects, in the others' games too
            }
            else if (now >= k.Next && characters.GetCurrentHp(k.Who) > 0)
            {
                Show(k);
                k.Next = now.AddSeconds(k.Told < Tellings.Length ? Tellings[k.Told] : LastingTelling);
                k.Told++;
            }
        }
    }

    /// <summary>Its model is loaded and it stands: from now on it can be driven.</summary>
    public bool IsStanding(nint who)
    {
        lock (_known) return _known.TryGetValue(who, out var k) && k.IsStanding;
    }

    /// <summary>Somebody is still held or has not been given his side yet.</summary>
    public bool IsBusy
    {
        get { lock (_known) return _known.Values.Any(k => !k.IsStanding || DateTime.Now >= k.Next); }
    }

    private bool MakeStand(Known k)
    {
        var game = memory.Game;
        if (characters.ToSceneCoords(k.Spot, k.Map) is not { } at) return false;
        return game.Call(memory.Read<nint>(memory.Read<nint>(k.Who) + StandUp), k.Who, game.Scratch(at.X, at.Y, at.Z, 1f), game.Scratch(0f, k.Angle, 0f, 0f), -1, 0)
               && game.CallRva(LetGo, k.Who, 0)
               && Tell(PlaceMessage, Message(k.Name, Stands));
    }

    private void Show(Known k)
    {
        if (k.Order.Side == Side.Enemy) Effect(k.Who, Means.AsEnemy);
        else if (k.Order.Side == Side.Everybody) Effect(k.Who, Means.AgainstEverybody);
        if (k.Order.Strength > 0 && k.Told < Tellings.Length) Effect(k.Who, CreatureService.Scaling(k.Order.Strength));
        if (k.Order.Side != Side.Ally || k.Order.IsBody) Effect(k.Who, Means.NoSpiritLook);
        if (k.Order.IsBody)
        {
            foreach (var effect in new[] { Means.NoTurning, Means.NoStance }.Where(e => e > 0)) memory.Game.Call(Functions.SetSpEffect, k.Who, effect, 1); // only this game's script asks for them
            if (GameData.MoveTable.Current.HasStanceBlows(k.Order.Who.Model) && Means.FreeStance > 0) SpEffectService.Hold(memory, k.Who, Means.FreeStance); // it strikes its stance blows (3200 to 3204) at once; without it only out of a stance that no key takes
        }

        if (k.Order.Side != Side.Ally) Unmark(k.Who);

        characters.SetTeamType(k.Who, (int)k.Order.Side);
    }

    /// <summary>In this game he is an enemy like any other from now on: his look, his health bar, his runes and his loot.</summary>
    private void Unmark(nint who)
    {
        if (memory.IsBitSet(who + RaisedFlags, IsRaised)) memory.SetBitValue(who + RaisedFlags, IsRaised, false);
    }

    /// <summary>Out of everybody's game. False: it is none of these.</summary>
    public bool Remove(nint who)
    {
        lock (_known) _known.Remove(who);
        var table = TableOf(Me);
        if (who == 0 || table == 0) return false;
        foreach (var (row, there) in In(table, r => r.IsOurs))
        {
            if (there != who) continue;
            Tell(PlaceMessage, Message(row.Name, Went));
            memory.Write(table + FirstRow + row.Place * RowSize + RowState, Ending); // the game itself takes it away at its next step
            return true;
        }

        return false;
    }

    #endregion

    #region Those who were there already

    /// <summary>From now on this game decides what a raised character does, and the others follow. For an enemy of the run itself the claim is void: <see cref="LeadHold"/>.</summary>
    public bool Lead(nint who)
    {
        var net = memory.Read<nint>(memory.Read<nint>(WorldChrMan.Base) + NetSync);
        var name = who == 0 ? -1 : HandleOf(who);
        if (net == 0 || name == -1) return true; // nobody to share with
        var game = memory.Game;
        return game.CallRva(LeadHere, net, game.Scratch(name), 1) && game.CallRva(ClaimLead, net, game.Scratch(name), Highest);
    }

    private const int LedAtOnce = 24;

    /// <summary>The same for many, some two dozen in each step of the game; one by one each took two of its frames.</summary>
    public bool Lead(IReadOnlyCollection<nint> whom)
    {
        var net = memory.Read<nint>(memory.Read<nint>(WorldChrMan.Base) + NetSync);
        var names = whom.Where(w => w != 0).Select(HandleOf).Where(n => n is not (0 or -1)).ToList();
        if (net == 0) return true;
        foreach (var some in names.Chunk(LedAtOnce))
        {
            var room = memory.Game.Scratch<long>(some.SelectMany(n => new[] { n, n }).ToArray()); // each call uses up the name it gets
            if (!memory.Game.RunCode(ManyLed(memory.BaseAddress + LeadHere, memory.BaseAddress + ClaimLead, net, room, some.Length))) return false;
        }

        return true;
    }

    /// <param name="names">Every name twice.</param>
    public static byte[] ManyLed(nint leadHere, nint claim, nint net, nint names, int count)
    {
        var c = new Assembler(64);
        var next = c.CreateLabel();
        c.push(rbx);
        c.push(rsi);
        c.sub(rsp, 0x28);
        c.mov(rbx, (ulong)names);
        c.mov(esi, count);
        c.Label(ref next);
        foreach (var (call, last, at) in new[] { (leadHere, 1, 0), (claim, Highest, 8) })
        {
            c.mov(rcx, (ulong)net);
            c.lea(rdx, __[rbx + at]);
            c.mov(r8d, last);
            c.mov(rax, (ulong)call);
            c.call(rax);
        }

        c.add(rbx, 16);
        c.dec(esi);
        c.jne(next);
        c.add(rsp, 0x28);
        c.pop(rsi);
        c.pop(rbx);
        c.ret();
        using var stream = new MemoryStream();
        c.Assemble(new StreamCodeWriter(stream), 0);
        return stream.ToArray();
    }

    /// <summary>Whose side an enemy of the game's own is on, in everybody's game; null gives him back his own. To be repeated now and then:
    /// a charm ends, and another player who comes nearer may get the lead back.</summary>
    public void SetSide(nint who, Side? side)
    {
        if (!Lead(who)) return;
        Effect(who, side == Side.Everybody ? Means.Frenzy : Means.NoFrenzy);
        // nobody may charm himself, so here the side is only set in memory; the others' games do not ask who gave the effect
        if (side == Side.Ally && Means.Charm > 0 && memory.Game.CallRva(Clock, out var now)) Tell(EffectMessage, Effects(HandleOf(who), (int)now, Means.Charm));
    }

    private void Effect(nint who, int id)
    {
        if (id > 0) memory.Game.Call(Functions.SetSpEffect, who, id, 0); // 0: tell the others
    }

    /// <summary>A place of the loaded scene as the map knows it: the scene's origin moves while the player travels.</summary>
    public (uint Map, Vector3 Spot)? OnMap(Vector3 at)
    {
        var me = Me;
        var map = memory.Read<uint>(me + MapOf) is var inside && inside != uint.MaxValue ? inside : memory.Read<uint>(me + MapAround);
        return me == 0 || map == uint.MaxValue || characters.ToMapCoords(at, map) is not { } spot ? null : (map, spot);
    }

    /// <summary>Its place goes out as the way from here, a point that every game notes when the character is made. The game's own function for putting somebody somewhere (<see cref="PutAt"/>) makes the new place that
    /// point, in this game alone: from then on the others would see him as far off as he was moved. So it is set back at once. Where he belongs in his own mind is another number (+0x90).</summary>
    private const int CountsFrom = 0x80;

    /// <summary>To another place of the loaded scene; the others see it follow.</summary>
    public void Move(nint who, Vector3 to, float angle) => PutThere(0, who, to, angle);

    /// <summary>The same for one of ours whom the game may be taking away just now: looked up and moved in one step on the game's thread.</summary>
    public void MoveIfThere(nint who, Vector3 to, float angle)
    {
        if (EntryOf(memory, who) is var entry and not 0) PutThere(entry, who, to, angle);
    }

    private void PutThere(nint entry, nint who, Vector3 to, float angle)
    {
        var game = memory.Game;
        game.RunCode(Moves(memory.BaseAddress + PutAt, entry, who, game.Scratch(to.X, to.Y, to.Z, 1f), game.Scratch(0f, PlainAngle(angle), 0f, 0f)));
    }

    /// <param name="entry">Where the game's own list names him: he is moved only when it still does. 0: without asking.</param>
    public static byte[] Moves(nint put, nint entry, nint who, nint place, nint turn)
    {
        var c = new Assembler(64);
        var end = c.CreateLabel();
        c.sub(rsp, 0x38);
        c.mov(rcx, (ulong)who);
        if (entry != 0)
        {
            c.mov(rax, (ulong)entry);
            c.cmp(__qword_ptr[rax], rcx);
            c.jne(end);
        }

        c.movups(xmm0, __xmmword_ptr[rcx + CountsFrom]);
        c.movups(__xmmword_ptr[rsp + 0x20], xmm0);
        c.mov(rdx, (ulong)place);
        c.mov(r8, (ulong)turn);
        c.mov(rax, (ulong)put);
        c.call(rax);
        c.mov(rcx, (ulong)who);
        c.movups(xmm0, __xmmword_ptr[rsp + 0x20]);
        c.movups(__xmmword_ptr[rcx + CountsFrom], xmm0);
        c.Label(ref end);
        c.add(rsp, 0x38);
        c.ret();
        using var stream = new MemoryStream();
        c.Assemble(new StreamCodeWriter(stream), 0);
        return stream.ToArray();
    }

    #endregion

    #region Those of others

    /// <summary>Whoever stands in the raise places of other players (such as the Revenant's summons).</summary>
    public List<nint> Of(IEnumerable<nint> players)
    {
        var all = new List<nint>();
        foreach (var player in players)
            if (TableOf(player) is var table and not 0)
                foreach (var (_, who) in In(table, r => r.IsThere))
                    all.Add(who);
        return all;
    }

    #endregion

    #region Layouts

    /// <summary>Plain yaw in radians within [-pi, pi], as the game itself sends.</summary>
    public static float PlainAngle(float angle) => float.IsFinite(angle) ? (float)Math.IEEERemainder(angle, Math.Tau) : 0f;

    public static byte[] Arrival(long name, int npc, int think, int chara, float angle, uint map, Vector3 spot)
    {
        var b = Message(name, Comes);
        BitConverter.GetBytes(npc).CopyTo(b, 0x0C);
        BitConverter.GetBytes(think).CopyTo(b, 0x10);
        BitConverter.GetBytes(chara).CopyTo(b, 0x14);
        BitConverter.GetBytes(angle).CopyTo(b, 0x18);
        BitConverter.GetBytes(map).CopyTo(b, 0x1C);
        BitConverter.GetBytes(spot.X).CopyTo(b, 0x20);
        BitConverter.GetBytes(spot.Y).CopyTo(b, 0x24);
        BitConverter.GetBytes(spot.Z).CopyTo(b, 0x28);
        return b;
    }

    public const int BodyOrderSize = 0x100;

    /// <summary>What the game itself gives the Executor's beast (0x457AB6) instead of a row of NpcThinkParam. The row says whose scripts are loaded, and they stay in the memory of the minds until the next
    /// loading screen; whoever follows a pad never uses them. So everybody whom the player became filled that memory for nothing. The others' games hear of its real row, for there it has a mind.</summary>
    public const int NoMind = 0;

    /// <summary>What the game wants to know about a new character of the raised set, with the mark for the pad (+0x54).</summary>
    /// <param name="at">Where these bytes will lie: the model's name is found through a pointer into them.</param>
    /// <param name="shortText">The game's kind of text that carries its letters itself.</param>
    public static byte[] BodyOrder(nint at, nint shortText, GameData.CreatureInfo who, Vector3 spot, float yaw)
    {
        const int size = 0x20, unity = 0x30, stats = 0x40, drivenByPad = 0x54, text = 0x58, letters = 0x78, unicode = 0x10002;
        var b = new byte[BodyOrderSize];
        void F(int o, params float[] v) => Buffer.BlockCopy(v, 0, b, o, v.Length * 4);
        F(0x00, spot.X, spot.Y, spot.Z, 1);
        F(0x10, 0, yaw, 0, 0);
        F(size, 1, 1, 1, 1);
        F(unity, 1, 1, 1, 1);
        Buffer.BlockCopy(new[] { who.Npc, NoMind, -1 }, 0, b, stats, 12);
        b[drivenByPad] = 1;
        var name = $"c{who.Model:D4}";
        BitConverter.GetBytes((long)shortText).CopyTo(b, text);
        BitConverter.GetBytes((long)(at + letters)).CopyTo(b, text + 8);
        BitConverter.GetBytes((long)name.Length).CopyTo(b, text + 16);
        BitConverter.GetBytes(unicode).CopyTo(b, text + 28);
        System.Text.Encoding.Unicode.GetBytes(name).CopyTo(b, letters);
        return b;
    }

    /// <summary>One that only names a creature and says what it does; the rest is as empty as the game leaves it.</summary>
    public static byte[] Message(long name, byte what)
    {
        var b = new byte[MessageSize];
        BitConverter.GetBytes(name).CopyTo(b, 0);
        b[8] = what;
        foreach (var at in new[] { 0x0C, 0x10, 0x14, 0x1C }) BitConverter.GetBytes(-1).CopyTo(b, at);
        return b;
    }

    /// <summary>Special effects somebody has got: a count, then name, time and number of each.</summary>
    public static byte[] Effects(long name, int time, params int[] ids)
    {
        var b = new byte[4 + 16 * ids.Length];
        BitConverter.GetBytes(ids.Length).CopyTo(b, 0);
        for (var i = 0; i < ids.Length; i++)
        {
            BitConverter.GetBytes(name).CopyTo(b, 4 + 16 * i);
            BitConverter.GetBytes(time).CopyTo(b, 12 + 16 * i);
            BitConverter.GetBytes(ids[i]).CopyTo(b, 16 + 16 * i);
        }

        return b;
    }

    public static IEnumerable<Row> Rows(byte[] table) => Enumerable.Range(0, Places).Select(i =>
    {
        var at = FirstRow + i * RowSize;
        return new Row(i, BitConverter.ToInt64(table, at), table[at + RowState]);
    });

    /// <summary>The last free place: the game itself fills them from the first on. -1: none.</summary>
    public static int FreePlace(byte[] table) => Rows(table).Where(r => r.State == Free).Select(r => r.Place).DefaultIfEmpty(-1).Max();

    #endregion

    private bool Tell(int message, byte[] data)
    {
        var net = memory.Read<nint>(Matchmaking.GameSessionManager);
        return net != 0 && memory.Game.CallRva(TellEverybody, net, message, memory.Game.Scratch(data), data.Length);
    }

    private nint Me => memory.Read<nint>(WorldChrMan.Base) is var world and not 0 ? memory.Read<nint>(world + WorldChrMan.PlayerIns) : 0;

    /// <summary>What a character is called between the players' games; not the handle the rest of the tool uses (+8).</summary>
    public long HandleOf(nint who) => memory.Read<long>(who + NetHandle);

    /// <summary>A player's number in the run, the same in everybody's game; -1: not known, or no player.</summary>
    public int NumberOf(nint player) => TableOf(player) is var table and not 0 && memory.Read<int>(table + Number) is var n and >= 0 and < MostNumber ? n : -1;

    /// <summary>How many other players have a character in this world: each has a number of his own, which no character of the game's has.</summary>
    public int CountOthers() => NumberOf(Me) is var mine and >= 0 ? characters.GetNearbyChrInsEntries().Select(e => NumberOf(e.ChrIns)).Where(n => n >= 0 && n != mine).Distinct().Count() : 0;

    /// <summary>The table hangs on every player's character, the other players' too.</summary>
    private nint TableOf(nint player)
    {
        if (player == 0 || memory.Read<nint>(player + ChrIns.Modules) is not (var modules and not 0)) return 0;
        if (memory.Read<nint>(modules + RaiseModule) is not (var module and not 0)) return 0;
        var table = memory.Read<nint>(module + ModuleTable);
        return table != 0 && memory.Read<long>(table) == HandleOf(player) ? table : 0;
    }

    private List<(Row Row, nint Who)> In(nint table, Func<Row, bool> fits)
    {
        var bytes = memory.ReadBytes(table, TableSize);
        var number = BitConverter.ToInt32(bytes, Number);
        return Rows(bytes).Where(fits).Select(r => (r, At(number, r.Place))).Where(x => x.Item2 != 0 && HandleOf(x.Item2) == x.r.Name).ToList();
    }

    /// <summary>Everybody who stands in a raise place, whoever has raised him.</summary>
    public static HashSet<nint> Raised(IMemoryService memory)
    {
        var set = memory.Read<nint>(WorldChrMan.Base) + RaisedSet;
        var (count, entries) = (memory.Read<int>(set + SetCount), memory.Read<nint>(set + SetEntries));
        if (entries == 0 || count is <= 0 or > 1000) return [];
        var bytes = memory.ReadBytes(entries, count * EntrySize);
        return Enumerable.Range(0, count).Select(i => (nint)BitConverter.ToInt64(bytes, i * EntrySize)).Where(c => c != 0).ToHashSet();
    }

    /// <summary>Where the game's own list names somebody who stands in a raise place; it is emptied when he goes. 0: he is not in it.</summary>
    public static nint EntryOf(IMemoryService memory, nint who)
    {
        var set = memory.Read<nint>(WorldChrMan.Base) + RaisedSet;
        var (count, entries) = (memory.Read<int>(set + SetCount), memory.Read<nint>(set + SetEntries));
        if (who == 0 || entries == 0 || count is <= 0 or > 1000) return 0;
        var bytes = memory.ReadBytes(entries, count * EntrySize);
        for (var i = 0; i < count; i++)
            if (BitConverter.ToInt64(bytes, i * EntrySize) == who) return entries + i * EntrySize;
        return 0;
    }

    private nint At(int number, int place)
    {
        var set = memory.Read<nint>(WorldChrMan.Base) + RaisedSet;
        var index = (number + SetsBefore) * PlacesInSet + FirstPlace + place;
        var entries = memory.Read<nint>(set + SetEntries);
        return number is < 0 or >= MostNumber || entries == 0 || index >= memory.Read<int>(set + SetCount) ? 0 : memory.Read<nint>(entries + index * EntrySize);
    }

    private nint Fail(string why)
    {
        LastError = why;
        return 0;
    }
}
