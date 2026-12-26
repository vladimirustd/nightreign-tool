using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading;
using NightreignTool.GameData;
using NightreignTool.Interfaces;
using static NightreignTool.Memory.Offsets;

namespace NightreignTool.Services;

/// <summary>Whom a creature fights: the game's own team numbers.</summary>
public enum Side
{
    /// <summary>With the players, against the enemies.</summary>
    Ally = 2,
    Enemy = 6,

    /// <summary>Against everybody, its own kind too. Not 24, which some enemies have: those are friends of each other.</summary>
    Everybody = 29
}

/// <summary>A creature as it shall be: its size (1: normal), its strength (0: as in its table, 20: the strongest area of the game).</summary>
public sealed record CreatureOrder(CreatureInfo Who, Side Side = Side.Enemy, float Size = 1, int Strength = 0)
{
    /// <summary>The player himself will be it (<see cref="BodyService"/>).</summary>
    public bool IsBody { get; init; }

    /// <summary>Metres, half its width.</summary>
    public float Half => MathF.Max(0.3f, Who.Radius) * Size;
}

/// <summary>Puts creatures into the world and takes them out again. Alone in the run it uses the game's own creator of test characters,
/// which has the most room; those live only in this game. With others in the run it uses <see cref="SharedCreatures"/>.</summary>
/// <param name="hasOthers">Whether others are in the run; without it, one is alone.</param>
/// <param name="isGuarded">Whether every game in the run is guarded against the creatures that can end it.</param>
/// <param name="physics">How much room the game's memory has; null: asked here.</param>
/// <param name="minds">The same for the memory of the creatures' minds.</param>
public sealed class CreatureService(IMemoryService memory, IChrInsService characters, Func<bool>? hasOthers = null, Func<bool>? isGuarded = null, PhysicsMemory? physics = null, MindMemory? minds = null)
{
    private readonly PhysicsMemory _physics = physics ?? new PhysicsMemory(memory);
    private readonly MindMemory _minds = minds ?? new MindMemory(memory);
    private readonly SharedCreatures _shared = new(memory, characters) { HasOthers = () => hasOthers?.Invoke() == true };
    private readonly LeadHold _hold = new(memory);
    private readonly Dictionary<nint, (long Handle, CreatureOrder Order, int Caught)> _orders = [];

    // game 1.3.3
    private const int CreateCharacter = 0x5180B0, DeleteCharacter = 0x51B2B0, OwnSet = 0x9B48, SetCount = 0x10, SetEntries = 0x18, EntrySize = 0x10, Size = 0x2E4;

    /// <summary>The game has room for 76; more at once only make it slow.</summary>
    private const int MostAlone = 40;

    /// <summary>The most that this mod's tables can make of a creature.</summary>
    public static int Strongest => GameData.Pack.Current.Data.Means.Strengths.Length;

    /// <summary>Who is caught more often than that has no ground to stand on.</summary>
    private const int MostCaught = 2;
    private const float CaughtBeside = 5;

    /// <summary>Others are in the run: they shall see what comes.</summary>
    public bool IsShared => hasOthers?.Invoke() == true;

    /// <summary>It can end a game that is not guarded (<see cref="CreatureInfo.Fragile"/>), or any game (<see cref="CreatureInfo.HasBrokenBones"/>).</summary>
    public bool IsRisky(CreatureInfo who) => who.HasBrokenBones || who.Fragile && isGuarded?.Invoke() != true;

    /// <summary>How many more can come now.</summary>
    public int Room => Math.Min(_physics.Room, IsShared ? SharedCreatures.Places - _shared.Mine().Count : MostAlone - All().Count);

    public SolidGround Ground { get; } = new(memory, characters);
    public string LastError { get; private set; } = "";

    private nint World => memory.Read<nint>(WorldChrMan.Base);

    /// <summary>Everybody the tool has put into the world, the dead included until they are taken away.</summary>
    public List<nint> All() => World == 0 ? [] : [.. Alone(), .. _shared.Mine()];

    private List<nint> Alone()
    {
        var world = World;
        if (world == 0) return [];
        var count = memory.Read<int>(world + OwnSet + SetCount);
        var at = memory.Read<nint>(world + OwnSet + SetEntries);
        if (at == 0 || count is <= 0 or > 512) return [];
        var bytes = memory.ReadBytes(at, count * EntrySize);
        return Enumerable.Range(0, count).Select(i => (nint)BitConverter.ToInt64(bytes, i * EntrySize)).Where(c => c != 0).ToList();
    }

    #region Coming and going

    /// <summary>So many different kinds come between two loading screens at most. The game bears some 140 to 150 of them in one map, those of the map itself among them: then the memory for the scripts of
    /// their minds is full (<see cref="MindMemory"/>, which counts them all; this number is for a game whose memory cannot be read). A loading screen frees them.</summary>
    public const int MostKinds = 80;

    /// <summary>For the dice: while the memory of the minds has no room for another kind, only those whose kind has come already, so that waves and hunts go on. When none of them has, all.</summary>
    public List<CreatureInfo> Bearable(List<CreatureInfo> some)
    {
        if (_minds.HasRoom) return some;
        lock (_kinds) return some.Where(c => _kinds.Contains(c.Model)).ToList() is { Count: > 0 } known ? known : some;
    }

    /// <summary>The checks bring more on purpose.</summary>
    public int KindsInOneMap { get; init; } = MostKinds;
    public bool FillsMinds { get; init; }
    private readonly HashSet<int> _kinds = [];

    /// <param name="at">The ground it shall stand on, a point of the loaded scene.</param>
    /// <param name="angle">Where it looks, in radians, as the game counts them.</param>
    /// <returns>The new character, or 0.</returns>
    public nint Spawn(CreatureOrder order, Vector3 at, float angle) => Spawn(order, at, angle, false);

    /// <param name="isInstead">It takes the place of one that has just been taken away, so it needs no more memory than that one had.</param>
    private nint Spawn(CreatureOrder order, Vector3 at, float angle, bool isInstead)
    {
        LastError = "";
        if (World == 0) return Fail("no character is in a map");
        if (IsShared && IsRisky(order.Who)) return Fail($"a mistake in its {(order.Who.HasBrokenBones ? "bones" : "animations")} can end teammates' games");
        if (order is { IsBody: true, Who.Chara: > 0 } or { IsBody: true, Who.Model: 0 }) return Fail("that is a person: change your hero instead");
        bool isNew;
        lock (_kinds) isNew = !order.IsBody && !_kinds.Contains(order.Who.Model); // the player's body has no mind (SharedCreatures.NoMind): it takes nothing of that memory
        if (isNew && !FillsMinds && !_minds.HasRoom)
            return Fail("the game's memory for creatures is almost full, and one more kind may crash it: take one again that has come already, or go through a loading screen first");
        lock (_kinds)
            if (isNew && _kinds.Count >= KindsInOneMap)
                return Fail($"{KindsInOneMap} different kinds have come since the last loading screen, and many more would crash the game: take one of those again, or go through a loading screen first");
        if (!isInstead && _physics.Room <= 0)
            return Fail(_physics.IsLoading ? "the game's memory is getting full: wait until the last ones have loaded" : "the game's memory is almost full, and it may crash: restart the game soon");
        var isShared = IsShared || order.IsBody;
        var who = isShared ? _shared.Spawn(order, at, angle) : SpawnAlone(order, at + Vector3.UnitY * 0.2f, angle);
        if (who == 0) return isShared ? Fail(_shared.LastError) : 0;
        _physics.Came();
        if (!order.IsBody) lock (_kinds) _kinds.Add(order.Who.Model);
        if (isNew) _minds.Came();
        if (order.IsBody && _shared.OnMap(at) is { } place) _firm = (who, place.Map, place.Spot, at.Y); // it may run off an edge before it was seen to stand anywhere
        if (Math.Abs(order.Size - 1) > 1e-3) SetSize(who, order.Size);
        lock (_orders) _orders[who] = (characters.GetHandleByChrIns(who), order, 0);
        return who;
    }

    private nint SpawnAlone(CreatureOrder order, Vector3 at, float angle)
    {
        if (All().Count >= MostAlone) return Fail($"{MostAlone} are the most at once: take some away first");
        var game = memory.Game;
        if (!game.CallRva(CreateCharacter, out var made, World, game.Scratch(Order(order, at, angle)))) return Fail(game.LastError);
        if (made == 0) return Fail("the game did not make it");
        var who = (nint)made;
        characters.SetTeamType(who, (int)order.Side);
        if (Scaling(order.Strength) is var effect and > 0) game.Call(Functions.SetSpEffect, who, effect, 1);
        return who;
    }

    /// <summary>The special effect by which the game makes an enemy this strong; 0: none, it stays as it is.</summary>
    public static int Scaling(int strength) => strength > 0 && Strongest > 0 ? GameData.Pack.Current.Data.Means.Strengths[Math.Min(strength, Strongest) - 1] : 0;

    public void Remove(nint who)
    {
        lock (_orders) _orders.Remove(who);
        Ground.Forget(who);
        if (_shared.Remove(who)) return;
        if (Alone().Contains(who)) memory.Game.CallRva(DeleteCharacter, World, who);
    }

    public int RemoveAll()
    {
        var all = All();
        foreach (var who in all) Remove(who);
        return all.Count;
    }

    /// <summary>A shared one stands and can be driven.</summary>
    public bool IsStanding(nint who) => _shared.IsStanding(who);

    /// <summary>Somebody waits for his next step: <see cref="Settle"/>.</summary>
    public bool IsBusy => _shared.IsBusy;

    /// <summary>Lets those who have come stand up once they are loaded, and tells everybody whose side they are on. Not on the window's thread.</summary>
    public void Settle()
    {
        _shared.Settle();
        foreach (var who in _shared.Mine())
            if (OrderOf(who) is { } order && Math.Abs(SizeOf(who) - order.Size) > 0.01f) SetSize(who, order.Size);
    }

    /// <summary>What was ordered when it came; null: none of the tool's.</summary>
    public CreatureOrder? OrderOf(nint who)
    {
        lock (_orders) return _orders.TryGetValue(who, out var o) && o.Handle == characters.GetHandleByChrIns(who) ? o.Order : null;
    }

    /// <summary>Puts those who fall out of the map back onto the ground beside a place, and takes away who has nowhere to stand. Not on the
    /// window's thread.</summary>
    public void CatchFalling(Vector3 beside)
    {
        foreach (var who in Ground.Lost(All().Where(c => OrderOf(c)?.IsBody != true))) // the player looks after his own body
        {
            (long Handle, CreatureOrder Order, int Caught) o;
            lock (_orders)
            {
                if (!_orders.TryGetValue(who, out o)) o = (characters.GetHandleByChrIns(who), new CreatureOrder(new CreatureInfo()), 0);
                _orders[who] = o with { Caught = o.Caught + 1 };
            }

            if (o.Caught >= MostCaught || !PutBeside(who, beside, o.Caught * 2f)) Remove(who);
        }
    }

    #region The player's own body

    private const float StandsWithin = 1.5f, FallenFrom = 1.8f, HeroDrops = 4, Falls = 0.3f; // metres; the last between two looks
    private const int FirmEvery = 4;
    private (nint Who, uint Map, Vector3 Spot, float Height)? _firm; // the height in the scene of that moment: enough to see that nobody falls, without asking the game
    private int _looks;
    private float _height;

    /// <summary>Where the player's creature last stood, in the loaded scene; null: not known.</summary>
    public Vector3? FirmPlace(nint body) => _firm is { } f && f.Who == body ? characters.ToSceneCoords(f.Spot, f.Map) : null;

    /// <summary>He is under the ground on which the player's creature last stood, or over nothing at all. A leap off a cliff onto ground is something else.</summary>
    /// <param name="hasDied">It has died below the place where it last stood: whatever lies under it, it was the fall.</param>
    private Vector3? BackFromVoid(nint who, nint body, bool hasDied = false) =>
        characters.GetLocalCoords(who) is var at && _firm is { } f && f.Height - at.Y > FallenFrom && FirmPlace(body) is { } firm && firm.Y - at.Y > FallenFrom && (hasDied || SolidGround.IsLost(at, firm.Y, Ground.Look))
            ? firm + Vector3.UnitY * 0.2f
            : null;

    /// <summary>The player's own creature is big, quick, and steps over every edge. When it falls out of the map it gets back to where it last stood: down there it dies, and the hero with
    /// it (with No Death on the game itself went down). Some ten times a second, for death can lie two steps below the floor; not on the window's thread.</summary>
    /// <returns>True: it has been put back.</returns>
    public bool CatchBody(nint who)
    {
        if (BackFromVoid(who, who) is { } back)
        {
            _shared.MoveIfThere(who, back, AngleOf(who));
            return true;
        }

        // whoever falls past a ledge does not stand on it
        var at = characters.GetLocalCoords(who);
        var isFalling = _height - at.Y > Falls;
        _height = at.Y;
        if (_looks++ % FirmEvery == 0 && !isFalling && Ground.Under(at, StandsWithin, StandsWithin) is { } ground && _shared.OnMap(ground) is { } place) _firm = (who, place.Map, place.Spot, ground.Y);
        return false;
    }

    /// <summary>The hero is himself again and stands where his creature was. In the void he gets the place where it last stood. Not on the window's thread.</summary>
    /// <param name="hasDied">It has fallen, in either sense.</param>
    public void GiveGround(nint hero, nint body, bool hasDied)
    {
        var isInAir = Ground.Under(characters.GetLocalCoords(hero), StandsWithin, HeroDrops) == null;
        if (BackFromVoid(hero, body, hasDied || isInAir) is { } back) characters.SetLocalCoords(hero, back);
    }

    #endregion

    /// <summary>Onto firm ground beside a place where somebody stands. Not on the window's thread.</summary>
    /// <param name="turn">To which side of it, in radians.</param>
    /// <returns>False: there is no ground.</returns>
    public bool PutBeside(nint who, Vector3 beside, float turn)
    {
        var half = OrderOf(who)?.Half ?? 0.5f;
        if (Ground.Walk(beside, new Vector3(MathF.Sin(turn), 0, MathF.Cos(turn)) * (CaughtBeside + half), half) is not { } spot) return false;
        Ground.Forget(who);
        _shared.Move(who, spot + Vector3.UnitY * 0.2f, turn);
        return true;
    }

    /// <summary>Another map: nobody of them is there any more.</summary>
    public void Forget()
    {
        lock (_kinds) _kinds.Clear();
        lock (_orders) _orders.Clear();
        _hold.Forget();
    }

    #endregion

    /// <summary>Somebody who was there already to another place on the ground; without an angle he goes on looking where he looked. Not on the window's thread.</summary>
    public void Place(nint who, Vector3 ground, float? angle = null) => _shared.Move(who, ground + Vector3.UnitY * 0.1f, angle ?? AngleOf(who));

    private const int RideNode = 0x10, IsRidden = 0x33, RideState = 0x50; // game 1.3.3

    /// <summary>A rider or his horse: the game holds the two together, so neither may be moved or replaced alone.</summary>
    public bool IsMounted(nint who)
    {
        var ride = memory.FollowPointers(who, ChrIns.ChrRideModule, true, false);
        return ride != 0 && (memory.Read<byte>(ride + IsRidden) != 0 || memory.Read<nint>(ride + RideNode) is var node and not 0 && memory.Read<int>(node + RideState) != 0);
    }

    public float AngleOf(nint who)
    {
        var physics = memory.FollowPointers(who, ChrIns.ChrPhysicsModule, true, false);
        var q = memory.Read<Vector4>(physics + (int)ChrIns.ChrPhysicsOffsets.Orientation);
        return -(float)Math.Atan2(2f * (q.X * q.Z - q.W * q.Y), 1f - 2f * (q.Y * q.Y + q.Z * q.Z));
    }

    #region Sides

    /// <summary>Whoever stands in the raise places of other players (such as the Revenant's summons).</summary>
    public List<nint> OfOthers(IEnumerable<nint> players) => _shared.Of(players);

    /// <summary>Before a change to somebody who was there already: with others in the run, his game may be another player's.</summary>
    public void Lead(nint who) => Lead([who]);

    /// <summary>The same for all of them in one frame of the game.</summary>
    public void Lead(IReadOnlyCollection<nint> whom)
    {
        if (!IsShared || WithoutPlayers(whom) is not { Count: > 0 } led) return;
        var until = DateTime.Now.AddSeconds(KeptFor);
        lock (_lately) // first, so that nobody lets them go again just now
            foreach (var who in led) _lately[who] = (characters.GetHandleByChrIns(who), until);
        Take(led, led);
    }

    /// <summary>A player leads himself.</summary>
    private List<nint> WithoutPlayers(IEnumerable<nint> whom) => whom.Where(w => w != 0 && NumberOf(w) < 0).ToList();

    /// <summary>The raised ones, the tool's own among them, are led by a claim that their owner decides about; everybody else by the bids of this game.</summary>
    /// <param name="claimed">Of the raised ones, those whose claim is made anew.</param>
    private void Take(IReadOnlyCollection<nint> whom, IReadOnlyCollection<nint> claimed)
    {
        var raised = SharedCreatures.Raised(memory);
        if (claimed.Where(raised.Contains).ToList() is { Count: > 0 } some) _shared.Lead(some);
        if (whom.Where(w => !raised.Contains(w)).ToList() is { Count: > 0 } others) _hold.Hold(others);
    }

    /// <summary>The player who decides does so every three seconds, once this game has bid; then the others' games have to hear of the change.</summary>
    private const double KeptFor = 10;
    private readonly Dictionary<nint, (long Handle, DateTime Until)> _lately = [];

    /// <summary>Whom something was done to a moment ago: until the others' games have heard of it, the lead has to stay here, or the one who had it takes the change back.</summary>
    public IReadOnlyCollection<nint> LedLately()
    {
        lock (_lately)
        {
            foreach (var (who, (handle, until)) in _lately.ToList())
                if (DateTime.Now >= until || characters.GetHandleByChrIns(who) != handle) _lately.Remove(who);
            return _lately.Keys.ToList();
        }
    }

    private bool IsLedLately(nint who)
    {
        lock (_lately) return _lately.TryGetValue(who, out var led) && DateTime.Now < led.Until && characters.GetHandleByChrIns(who) == led.Handle;
    }

    /// <summary>Whoever is wanted is led here, and whoever is not any more is let go. Not on the window's thread.</summary>
    /// <param name="again">Those of them whose claim is made anew, if they are raised ones.</param>
    public void KeepLead(IReadOnlySet<nint> whom, IReadOnlySet<nint> again)
    {
        if (IsShared && WithoutPlayers(whom) is { Count: > 0 } led) Take(led, led.Where(again.Contains).ToList());
        _hold.LetGo(who => IsShared && (whom.Contains(who) || IsLedLately(who)));
    }

    /// <summary>Enemies of the run are held here, and have to be let go one day.</summary>
    public bool IsHolding => _hold.IsHolding;

    /// <summary>Before the tool leaves the game: nobody stays with it.</summary>
    public void EndLead() => _hold.End();

    /// <summary>The lead of one of the tool's own again, which another player's game took. Not on the window's thread.</summary>
    public void Reclaim(nint who) => _shared.Lead(who);

    /// <summary>A player's number in the run, the same in everybody's game; -1: not known, or no player.</summary>
    public int NumberOf(nint player) => _shared.NumberOf(player);

    /// <summary>How many other players have a character in this world.</summary>
    public int CountOthers() => _shared.CountOthers();

    /// <summary>Tells the other players' games whose side somebody is on who was there already. Several calls: not on the window's thread.</summary>
    public void ShareSide(nint who, int team)
    {
        if (IsShared) _shared.SetSide(who, team is (int)Side.Everybody or (int)Side.Ally ? (Side)team : null);
    }

    /// <summary>One of the tool's own changes sides: everybody's game knows an enemy by an effect that cannot be taken off again, so another
    /// one of its kind comes in its place.</summary>
    /// <returns>Who stands there now; 0 when it did not work.</returns>
    public nint Turn(nint who, Side side)
    {
        if (OrderOf(who) is not { } order) return 0;
        if (!_shared.Mine().Contains(who))
        {
            characters.SetTeamType(who, (int)side);
            return who;
        }

        var at = characters.GetLocalCoords(who);
        Remove(who);
        for (var i = 0; i < 20; i++) // its place is free again at the game's next step
        {
            if (Spawn(order with { Side = side }, Ground.Under(at, 2) ?? at, 0, true) is var next and not 0) return next;
            Thread.Sleep(30);
        }

        return 0;
    }

    #endregion

    /// <summary>1: normal. Works on anybody, the player too; only this game shows it.</summary>
    public float SizeOf(nint who) => SizeAt(who) is var at and not 0 ? memory.Read<float>(at) : 1;

    public void SetSize(nint who, float size) => SetShape(who, new Vector3(size, size, size));

    /// <summary>Broad, tall and long, each on its own (1: normal); only this game shows it.</summary>
    public void SetShape(nint who, Vector3 shape)
    {
        if (SizeAt(who) is var at and not 0) memory.Write(at, shape);
    }

    public Vector3 ShapeOf(nint who) => SizeAt(who) is var at and not 0 ? memory.Read<Vector3>(at) : Vector3.One;

    private nint SizeAt(nint who) => who != 0 && memory.Read<nint>(who + ChrIns.ChrCtrl) is var control and not 0 ? control + Size : 0;

    /// <summary>What the game wants to know about a new character (0x100 bytes).</summary>
    public static byte[] Order(CreatureOrder order, Vector3 at, float angle)
    {
        var (who, _, size, _) = order;
        var b = new byte[0x100];
        void F(int o, params float[] v) => Buffer.BlockCopy(v, 0, b, o, v.Length * 4);
        void I(int o, params int[] v) => Buffer.BlockCopy(v, 0, b, o, v.Length * 4);
        F(0x00, at.X, at.Y, at.Z, 1);
        F(0x10, 0, angle, 0, 0);
        F(0x20, size, size, size, 1);
        F(0x30, size, size, size, 1);
        I(0x40, who.Npc, who.Think, 0, 0); // no entity, no talk
        var name = $"c{who.Model:D4}";
        var letters = Encoding.Unicode.GetBytes(name);
        letters.CopyTo(b, 0x50);
        I(0x90, 0x200);
        letters.CopyTo(b, 0x98); // a string short enough to lie in its own head
        I(0xA8, name.Length, 0, 7, 0, 1);
        I(0xC8, -1);
        I(0xD0, Math.Max(0, who.Chara), 6);
        return b;
    }

    private nint Fail(string why)
    {
        LastError = why;
        return 0;
    }
}
