using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Data;
using NightreignTool.Controls;
using NightreignTool.Core;
using NightreignTool.Enums;
using NightreignTool.Features;
using NightreignTool.GameData;
using NightreignTool.Interfaces;
using NightreignTool.Services;
using NightreignTool.Utilities;

namespace NightreignTool.ViewModels;

/// <summary>The page for fun with the inhabitants: putting creatures into the run, replacing the ones that are there, changing sides
/// and sizes. What comes by itself (surprises, waves, a companion) is in the other half of this class.</summary>
public sealed partial class CreaturesViewModel : BaseViewModel
{
    private const string AllGroups = "Everything", Starred = "Starred", StarsFile = "starred_creatures.json";
    private const float FrontDistance = 4, AroundDistance = 6, FarthestFront = 25, NearDistance = 60, LeftBehind = 150, KeepUpDistance = 40;

    /// <summary>A shared creature is moved by this game alone, and only near the player has this game ground for it.</summary>
    private const float SharedReach = 110;
    private const int ForgottenEveryTicks = 160; // some ten seconds
    private const int LookEveryTicks = 4, SlowEveryTicks = 8, CorpseSeconds = 12, MostReplaced = 12, CivilWarSeconds = 25, AgainSeconds = 20, MostSharing = 3000;

    private readonly CreatureService _creatures;
    private readonly ReplacementService _replacements;
    private readonly IChrInsService _characters;
    private readonly IPlayerService _player;
    private readonly ITargetService _target;
    private readonly IItemService _items;
    private readonly PartyService _party;
    private readonly Random _dice;
    private readonly List<CreatureInfo> _all;
    private readonly CreatureLines _joined;
    private readonly HashSet<int> _stars = [];
    private readonly Dictionary<nint, DateTime> _dead = [];
    private readonly Dictionary<nint, (long Handle, int Team)> _sides = []; // who changed sides, and what they were
    private readonly Dictionary<nint, (long Handle, int Team)> _turned = []; // the same for single ones: they stay so when a war ends
    private readonly Dictionary<nint, (long Handle, float Size)> _sizes = [];

    private bool _ready, _busy;
    private volatile bool _settling, _catching, _walking;
    private volatile int _map; // counts the maps: what was meant for the last one must not reach this one
    private int _tick;
    private DateTime _sidesAgain;
    private HashSet<nint> _ofOthers = []; // what the other players' tools have brought

    public CreaturesViewModel(CreatureService creatures, ReplacementService replacements, IChrInsService characters, IPlayerService player, ITargetService target, IItemService items, PartyService party,
        IStateService states, IGameTickService ticks, Random? dice = null)
    {
        (_creatures, _replacements, _characters, _player, _target, _items, _party, _dice) = (creatures, replacements, characters, player, target, items, party, dice ?? new Random());
        (_all, _joined) = (Pack.Current.Data.Creatures, Pack.Current.Data.Lines);
        _places = _all.Select((c, i) => (c, i)).ToDictionary(x => x.c, x => x.i);
        _names = _all.Select(c => c.Plain).Distinct().ToList();
        ReadStars();
        View = new ListCollectionView(_all) { Filter = Fits };
        Count();
        SpawnCommand = new DelegateCommand(Spawn, () => CanAct);
        ClearCommand = new DelegateCommand(Clear);
        ReplaceTargetCommand = new DelegateCommand(ReplaceTarget, () => CanAct);
        ReplaceNearCommand = new DelegateCommand(ReplaceNear, () => CanAct);
        StarCommand = new DelegateCommand(Star, () => Selected != null);
        Selected = View.Cast<CreatureInfo>().FirstOrDefault();

        states.Subscribe(State.FadedIn, () => SetReady(true));
        states.Subscribe(State.NotLoaded, () =>
        {
            _map++;
            SetReady(false);
            ForgetIdeas();
            _replacements.Forget();
            _dead.Clear();
            _sides.Clear();
            _turned.Clear();
            _sizes.Clear();
            _ofOthers = [];
            ForgetBody();
            ForgetBosses(false);
            Foes?.Forget();
            _creatures.Forget();
        });
        states.Subscribe(State.CheatsBlocked, () =>
        {
            (IsReplacing, IsCivilWar, AreAllies, AreSurprisesOn, AreWavesOn, HasCompanion, EnemySize) = (false, false, false, false, false, false, 1);
            NoChanges();
            NoBossChoices();
            DropSwaps();
            HaveBossesTwins = false;
            if (_self != 0) _ = TurnBack("Somebody has joined: you are yourself again");
        });
        ticks.Subscribe(Tick);
    }

    public DelegateCommand SpawnCommand { get; }
    public DelegateCommand ClearCommand { get; }
    public DelegateCommand ReplaceTargetCommand { get; }
    public DelegateCommand ReplaceNearCommand { get; }
    public DelegateCommand StarCommand { get; }

    /// <summary>Something happened by itself; the text says what.</summary>
    public event Action<string>? Happened;

    #region The list

    public ListCollectionView View { get; }
    public IReadOnlyList<ItemsViewModel.GroupLine> Groups { get; private set; } = [];

    private void Count()
    {
        Groups = [new(AllGroups, _joined.All.Count), new(Starred, _joined.All.Count(HasStar)), .. new[] { PackBuilder.Bosses, PackBuilder.People, PackBuilder.Enemies, PackBuilder.NeverPlaced }.Select(g => new ItemsViewModel.GroupLine(g, _joined.All.Count(c => IsOf(c, g))))];
        OnPropertyChanged(nameof(Groups));
        OnPropertyChanged(nameof(Group));
    }

    private string _group = AllGroups;
    public string Group { get => _group; set { if (value != null && SetProperty(ref _group, value)) Refresh(); } }

    private string _find = "";
    public string Find { get => _find; set { if (SetProperty(ref _find, value)) Refresh(); } }

    private bool _onlyNew;
    /// <summary>The mod brings some of its own.</summary>
    public bool HasNew => _all.Any(c => c.New);
    public bool OnlyNew { get => _onlyNew; set { if (SetProperty(ref _onlyNew, value)) Refresh(); } }

    private string[] _words = [];

    private void Refresh()
    {
        _words = NameSearch.Words(Find);
        View.CustomSort = _words.Length == 0 ? null : Comparer<CreatureInfo>.Create((a, b) => NameSearch.Rank(a.Plain, _words).CompareTo(NameSearch.Rank(b.Plain, _words)) is var better and not 0 ? better : _places[a].CompareTo(_places[b]));
        View.Refresh();
        Meant = View.Count > 0 || Find.Trim() == "" ? "" : Elsewhere() is { } group ? $"Show all {group} in “{AllGroups}”" : NameSearch.Meant(Find, _names) ?? "";
        OnPropertyChanged(nameof(FoundText));
    }

    private readonly Dictionary<CreatureInfo, int> _places;
    private readonly List<string> _names;

    /// <summary>How many the whole list has, when only the chosen kind of creature or “New in this mod” leaves nobody.</summary>
    private int? Elsewhere() => (Group != AllGroups || OnlyNew) && _all.Count(c => IsShown(c) && HasWords(c)) is var n and > 0 ? n : null;

    private string _meant = "";
    /// <summary>What to look for instead when nothing fits; "": there is no better idea.</summary>
    public string Meant { get => _meant; private set => SetProperty(ref _meant, value); }

    /// <summary>Looks for what was probably meant.</summary>
    public void TakeMeant()
    {
        if (Meant == "") return;
        if (Elsewhere() == null)
        {
            Find = Meant;
            return;
        }

        (_group, _onlyNew) = (AllGroups, false);
        OnPropertyChanged(nameof(Group));
        OnPropertyChanged(nameof(OnlyNew));
        Refresh();
    }

    public string FoundText => View.Count switch
    {
        0 => Group == Starred && Find == "" ? "The star beside a creature's name keeps it here" : Meant == "" ? "Nothing fits" : Elsewhere() != null ? "Nobody of this kind" : "Nothing fits. Did you mean:",
        1 => "1 creature",
        _ => $"{View.Count} creatures"
    };

    private bool Fits(object o)
    {
        var c = (CreatureInfo)o;
        return IsShown(c) && (Group == AllGroups || (Group == Starred ? HasStar(c) : IsOf(c, Group))) && (!OnlyNew || _joined.Same(c).Any(s => s.New))
               && HasWords(c);
    }

    /// <summary>Nobody stands on the list twice, but whoever is looked for by his ID is shown himself.</summary>
    private bool IsShown(CreatureInfo c) => _joined.Of(c) == c || _words.Contains(c.Npc.ToString());

    private bool IsOf(CreatureInfo c, string group) => _joined.Same(c).Any(s => s.Group == group);
    private bool HasStar(CreatureInfo c) => _joined.Same(c).Any(s => _stars.Contains(s.Npc));

    private bool HasWords(CreatureInfo c) => _words.All(w => c.Plain.Contains(w, StringComparison.Ordinal) || c.Npc.ToString() == w || $"c{c.Model:D4}" == w);

    private CreatureInfo? _selected;
    public CreatureInfo? Selected { get => _selected; set { if (value != null && SetProperty(ref _selected, value)) { OnPropertyChanged(nameof(SelectedText)); OnPropertyChanged(nameof(SelectedNpc)); OnPropertyChanged(nameof(IsStarred)); Update(); _plannedPage = 0; ShowKeys(); } } }

    /// <summary>The same by his number in the game's table; from any number of a line comes the one who stands for it.</summary>
    public int SelectedNpc { get => Selected?.Npc ?? 0; set { if (value != SelectedNpc) Selected = _all.FirstOrDefault(c => c.Npc == value) is { } c ? _joined.Of(c) : null; } }

    public string SelectedText => Selected is { } c ? $"{(c.Title == "" ? "" : $"In the game: {c.Title}\n")}{c.Hp} HP before scaling · {(c.Look == "" ? "" : c.Look + " · ")}c{c.Model:D4} · ID {c.Npc}{(c.Fragile ? "\nIts animations hold a mistake that can end the game: Crash Guard (Settings) prevents that for you. With others in the run it cannot be spawned, because teammates have no Crash Guard." : "")}{(c.HasBrokenBones ? "\nIts bones are broken in the mod's own file: the game can crash when it falls to the ground. With others in the run it cannot be spawned, and it never comes by chance." : "")}" : "";

    public bool IsStarred => Selected is { } c && HasStar(c);

    /// <summary>A line of a drop-down; every number of those it stands for finds it.</summary>
    public static PickLine PickLineOf(CreatureInfo c) => new(c.Npc, c.Name, $"{c.Kind}, {c.Hp} HP before scaling{(c.HasBrokenBones || c.Fragile ? ", can crash a game" : "")}", others: Pack.Current.Data.Lines.Same(c).Skip(1).Select(s => s.Npc).ToArray());

    private void Star()
    {
        if (Selected is not { } c) return;
        if (HasStar(c)) _stars.ExceptWith(_joined.Same(c).Select(s => s.Npc));
        else _stars.Add(c.Npc);
        AppPaths.SaveForMod(StarsFile, JsonSerializer.Serialize(_stars));
        OnPropertyChanged(nameof(IsStarred));
        Count();
        if (Group == Starred) Refresh();
    }

    private void ReadStars()
    {
        try
        {
            if (AppPaths.LoadForMod(StarsFile) is { } json) _stars.UnionWith(JsonSerializer.Deserialize<List<int>>(json) ?? []);
        }
        catch (JsonException)
        {
            // a damaged file: nobody is starred
        }
    }

    #endregion

    #region How it shall be

    public IReadOnlyList<string> SideNames { get; } = ["Against you", "On your side", "Against everybody"];
    private static readonly Side[] Sides = [Side.Enemy, Side.Ally, Side.Everybody];

    private int _side;
    public int SideIndex { get => _side; set => SetProperty(ref _side, Math.Clamp(value, 0, Sides.Length - 1)); }

    private const int InFront = 0, Around = 1, AtTarget = 2, BesideEverybody = 3, Behind = 4, Here = 5, Beside = 6, NextTo = 7; // the last three are not on the list
    public IReadOnlyList<string> Places { get; } = ["In front of you", "All around you", "At your target", "Beside every player", "Behind you"];
    private int _place;
    public int Place { get => _place; set => SetProperty(ref _place, Math.Clamp(value, 0, Places.Count - 1)); }

    private int _distance = (int)FrontDistance;
    /// <summary>Metres between the player and whoever comes; big ones stand further away by themselves.</summary>
    public int Distance { get => _distance; set => SetProperty(ref _distance, Math.Clamp(value, 2, (int)FarthestFront)); }

    private int _count = 1;
    public int CountWanted { get => _count; set => SetProperty(ref _count, Math.Clamp(value, 1, 20)); }

    private double _size = 1;
    public double Size { get => _size; set => SetProperty(ref _size, Math.Clamp(value, 0.1, 5)); }

    private int _strength = 5;
    /// <summary>0: the bare numbers of its table; 20: the strongest area of the game (7 times the HP).</summary>
    public int Strength { get => _strength; set => SetProperty(ref _strength, Math.Clamp(value, 0, CreatureService.Strongest)); }

    private bool _isRandom;
    /// <summary>Every one is drawn from what the list shows now.</summary>
    public bool IsRandom { get => _isRandom; set { if (SetProperty(ref _isRandom, value)) Update(); } }

    /// <summary>By the dice only comes who cannot end the game; whoever wants such a one chooses him.</summary>
    /// <param name="isBody">The player himself will be it: that takes nothing of the memory which others need.</param>
    private CreatureInfo? Pick(bool isBody = false)
    {
        if (!IsRandom) return Selected;
        var shown = View.Cast<CreatureInfo>().Where(c => !_creatures.IsRisky(c)).ToList();
        if (!isBody) shown = _creatures.Bearable(shown);
        return shown.Count > 0 ? shown[_dice.Next(shown.Count)] : Selected;
    }

    private CreatureOrder? Order() => Pick() is { } who ? new CreatureOrder(who, Sides[SideIndex], (float)Size, Strength) : null;

    #endregion

    #region Actions

    private string _note = "";
    /// <summary>What the last order did.</summary>
    public string Note { get => _note; private set => SetProperty(ref _note, value); }
    public string ReadyText => _ready ? "" : "Creatures can come while a character is in a map.";
    private bool CanAct => _ready && !_busy && (Selected != null || IsRandom);

    private int _alive;
    public int Alive { get => _alive; private set { if (SetProperty(ref _alive, value)) OnPropertyChanged(nameof(AliveText)); } }
    public string AliveText => Alive == 0 ? "" : Alive == 1 ? "1 of yours is there" : $"{Alive} of yours are there";

    private void SetReady(bool ready)
    {
        _ready = ready;
        _nextSurprise = DateTime.Now.AddSeconds(SurpriseEvery);
        if (!ready) Alive = 0;
        Update();
        OnPropertyChanged(nameof(ReadyText));
    }

    private void Update()
    {
        foreach (var c in new[] { SpawnCommand, ReplaceTargetCommand, ReplaceNearCommand, StarCommand }) c?.RaiseCanExecuteChanged();
    }

    /// <summary>The calls wait for the game's next frame each, so many of them must not hold up the window.</summary>
    private async Task Work(Func<string> work)
    {
        if (_busy) return;
        _busy = true;
        Update();
        try
        {
            Note = await Task.Run(work);
        }
        finally
        {
            _busy = false;
            Update();
        }
    }

    /// <summary>What came of an order: who is there now, and the same in words. Nobody is announced who did not come.</summary>
    public sealed record Arrival(IReadOnlyList<nint> Who, string Text)
    {
        public static readonly Arrival None = new([], "");
    }

    private static readonly Arrival Nobody = new([], "");

    /// <summary>Brings them, beside the window's thread.</summary>
    private async Task<Arrival> Come(IReadOnlyList<CreatureOrder> orders, int place, nint target = 0, Vector3? at = null)
    {
        var got = Nobody;
        if (orders.Count == 0) return got;
        await Work(() => (got = Put(orders, place, target, at)).Text);
        if (DoBossesPay)
            foreach (var who in got.Who)
                if (_creatures.OrderOf(who) is { Side: not Side.Ally, Who.Group: PackBuilder.Bosses } boss) _bounties[who] = new Bounty(RarityFor(boss.Who.Hp));
        return got;
    }

    public void Spawn()
    {
        if (!CanAct || !_party.Allows(Reach.Run, "Spawn")) return;
        var orders = Enumerable.Range(0, CountWanted).Select(_ => Order()).OfType<CreatureOrder>().ToList();
        var target = _target.GetTargetChrIns();
        if (Place == AtTarget && (target == 0 || _characters.GetCurrentHp(target) <= 0))
        {
            Note = "Lock on to somebody first (Target Options in the Target tab must be on)";
            return;
        }

        _ = Come(orders, Place, target);
    }

    #region For the functions of other pages

    /// <summary>Brings them beside a point of the scene, or around the player; whoever is announced has come.</summary>
    public Task<Arrival> Bring(IReadOnlyList<CreatureOrder> orders, Vector3? at = null) => Come(orders, at == null ? Around : Beside, 0, at);

    /// <summary>Calls into the game are under way; another order would be lost.</summary>
    public bool IsBusy => _busy || !_ready;
    public int RoomLeft => _creatures.Room;

    /// <summary>In the last line, and over the game.</summary>
    public void Tell(string text) => Say(text);

    /// <summary>Takes one of the tool's own away again.</summary>
    public void Take(nint who) => _creatures.Remove(who);

    /// <summary>When it is beaten, a weapon lies there for everybody.</summary>
    public void PutPriceOn(nint who, bool isLegendary, int? seconds = null) => _bounties[who] = new Bounty(isLegendary ? Legendary : Rare, seconds is { } s ? DateTime.Now.AddSeconds(s) : null);

    /// <summary>Weapons at the player's feet, for everybody to take.</summary>
    public void Pay(bool isLegendary, int count = 1) => _ = Reward(isLegendary ? Legendary : Rare, count);

    /// <summary>One by the dice who fits and cannot end the game; null: nobody fits.</summary>
    public CreatureInfo? Draw(Func<CreatureInfo, bool> fits)
    {
        var some = _creatures.Bearable(_all.Where(c => !_creatures.IsRisky(c) && fits(c)).ToList());
        return some.Count == 0 ? null : some[_dice.Next(some.Count)];
    }

    /// <summary>It can be brought without a danger for this game or the others'.</summary>
    public bool CanCome(CreatureInfo who) => !_creatures.IsRisky(who);

    /// <summary>One of the other heroes, by the dice.</summary>
    public CreatureInfo? DrawNightfarer() => Fighters().ToList() is { Count: > 0 } some ? some[_dice.Next(some.Count)] : null;

    public void ScarabHunt() => _ = Surprise(Scarab);

    public bool IsAlive(nint who) => IsStillThere(who) && _characters.GetCurrentHp(who) > 0;

    /// <summary>One the tool has brought and not taken away yet; the beaten lie there for a while.</summary>
    public bool IsStillThere(nint who) => _creatures.All().Contains(who);

    #endregion

    private Arrival Put(IReadOnlyList<CreatureOrder> orders, int place, nint target, Vector3? point = null)
    {
        var look = _player.GetAngle() + (place == Behind ? MathF.PI : 0);
        List<(nint Player, Vector3 At)> centers = [(0, point ?? (place == AtTarget ? _characters.GetLocalCoords(target) : _player.GetPlayerPos()))];
        if (place == BesideEverybody) centers.AddRange(OtherPlayers().Select(p => (p, _characters.GetLocalCoords(p))));
        var made = new List<nint>();
        var far = new List<nint>();
        string? problem = null;
        // one beside each player in turn, so that nobody is left out when the room ends
        for (var i = 0; i < orders.Count && problem == null; i++)
            foreach (var (player, center) in centers.ToList())
            {
                var (order, half) = (orders[i], orders[i].Half);
                var way = place == Here || place == Beside && orders.Count == 1 ? Vector3.Zero : place == NextTo ? Ring(i + _dice.Next(8), 8, order.Size, half, 0) : place == Beside ? Ring(i, orders.Count, order.Size, half, 0) / 2 : place is InFront or Behind ? Row(look, i, orders.Count, order.Size, half, Distance) : Ring(i, orders.Count, order.Size, half, Distance);
                if (_creatures.Ground.Walk(center, way, half) is not { } at)
                {
                    centers.Remove((player, center));
                    if (player != 0) far.Add(player);
                    else if (place != BesideEverybody) return new Arrival([], place == AtTarget ? "There is no firm ground under your target" : "There is no firm ground under you: land first");
                    continue;
                }

                if (_creatures.Spawn(order, at, place == Here ? look : Towards(center - at)) is var who and not 0)
                {
                    made.Add(who);
                    continue;
                }

                problem = _creatures.LastError;
                break;
            }

        return new Arrival(made, Said(made.Count, orders[0].Who.Name, problem, far.Count));
    }

    /// <summary>What became of an order, in words.</summary>
    /// <param name="problem">Why it ended early; null: it did not.</param>
    /// <param name="tooFar">Players nobody could reach.</param>
    public static string Said(int made, string first, string? problem, int tooFar = 0)
    {
        var text = made switch { 0 => problem != null ? $"{first}: {problem}" : "Nobody came", 1 => $"{first} is there", _ => $"{made} are there" };
        if (made > 0 && problem != null) text = $"{made} came, then: {problem}";
        if (tooFar > 0) text += tooFar == 1 ? "; one player is too far away" : $"; {tooFar} players are too far away";
        return text;
    }

    private void Say(string text)
    {
        Note = text;
        Happened?.Invoke(text);
    }

    /// <summary>Metres from the player for number i of a row in front of him; big ones stand further away and wider apart.</summary>
    /// <param name="half">Metres, half the width of one of them.</param>
    public static Vector3 Row(float look, int i, int count, float size, float half = 0.5f, float distance = FrontDistance)
    {
        var ahead = Ahead(look);
        var beside = new Vector3(ahead.Z, 0, -ahead.X);
        return ahead * MathF.Min(FarthestFront, MathF.Max(distance * MathF.Max(1, size), 2 * half + 2)) + beside * (i - (count - 1) / 2f) * MathF.Max(2 * MathF.Max(1, size), 2 * half + 0.5f);
    }

    /// <summary>The way somebody looks who is turned by this angle (0: south, a quarter turn: west).</summary>
    public static Vector3 Ahead(float look) => new(-MathF.Sin(look), 0, -MathF.Cos(look));

    /// <summary>The angle of somebody who looks this way; the reverse of <see cref="Ahead"/>.</summary>
    public static float Towards(Vector3 way) => MathF.Atan2(-way.X, -way.Z);

    private static Vector3 Ring(int i, int count, float size, float half, float distance)
    {
        var turn = i * 2 * MathF.PI / Math.Max(1, count);
        return new Vector3(MathF.Sin(turn), 0, MathF.Cos(turn)) * MathF.Min(FarthestFront, MathF.Max(MathF.Max(AroundDistance, distance) * MathF.Max(1, size), 2 * half + 2));
    }

    /// <summary>The player's own allies among those the tool has brought.</summary>
    public IReadOnlyList<nint> Allies() => _creatures.All().Where(c => _characters.GetTeamType(c) == (int)Side.Ally && _characters.GetCurrentHp(c) > 0).ToList();

    /// <summary>Full health for them; how many they are.</summary>
    public int HealAllies()
    {
        if (!_ready) return 0;
        var allies = Allies();
        foreach (var who in allies) _characters.SetHp(who, _characters.GetMaxHp(who));
        return allies.Count;
    }

    private IEnumerable<nint> OtherPlayers()
    {
        var me = _player.GetPlayerIns();
        var own = _creatures.All();
        return _characters.GetNearbyChrInsEntries().Select(e => e.ChrIns).Where(c => c != me && !own.Contains(c) && !_ofOthers.Contains(c) && _characters.GetChrId(c) == 0 && _characters.GetTeamType(c) is 1 or 2);
    }

    /// <summary>The other players' heroes whom this game knows, the nearest first.</summary>
    public IReadOnlyList<nint> Teammates()
    {
        if (!_ready) return [];
        var from = _player.GetPlayerPos();
        return [.. OtherPlayers().OrderBy(p => Vector3.Distance(from, _characters.GetLocalCoords(p)))];
    }

    /// <summary>Takes away everybody the tool has brought, and gives back everybody it has replaced.</summary>
    public void Clear()
    {
        (IsReplacing, AreWavesOn, HasCompanion) = (false, false, false); // else they come again at once
        DropSwaps();
        TurnBackNow();
        _bounties.Clear();
        _replacements.UndoAll();
        var gone = _creatures.RemoveAll();
        _dead.Clear();
        Alive = 0;
        Note = gone == 0 ? "None of yours is there" : $"{gone} taken away";
    }

    public void ReplaceTarget()
    {
        if (!CanAct || Order() is not { } order || !_party.Allows(Reach.Run, "Replace the Target")) return;
        var target = _target.GetTargetChrIns();
        Note = target == 0 ? "Lock on to somebody first (Target Options in the Target tab must be on)"
            : target == _player.GetPlayerIns() ? "That is you" : _replacements.Replace(target, order) ? $"{order.Who.Name} takes its place" : _replacements.LastError;
    }

    /// <summary>Everybody hostile near the player, bosses left out; the nearest first.</summary>
    private List<nint> NearEnemies(bool bosses = false, bool besideAnybody = false)
    {
        var me = _player.GetPlayerIns();
        var from = _player.GetPlayerPos();
        var players = besideAnybody ? OtherPlayers().Select(_characters.GetLocalCoords).Append(from).ToList() : [from];
        var own = _creatures.All().ToHashSet();
        own.UnionWith(_ofOthers); // else two tools would replace each other's creatures for ever
        own.UnionWith(_turned.Where(t => t.Value.Handle == _characters.GetHandleByChrIns(t.Key)).Select(t => t.Key));
        return _characters.GetNearbyChrInsEntries().Select(e => e.ChrIns).Where(c => c != me && !own.Contains(c) && !_replacements.Has(c) && _characters.HasAppeared(c) && _characters.GetCurrentHp(c) > 0)
            .Where(c => TeamOf(c) is var team && (bosses ? EnemyWatch.IsEnemyTeam(team) : team == (int)Side.Enemy))
            .Select(c => (c, d: _characters.GetLocalCoords(c) is var at ? players.Min(p => Vector3.Distance(p, at)) : 0)).Where(x => x.d < NearDistance).OrderBy(x => x.d).Select(x => x.c).ToList();
    }

    /// <summary>Everybody hostile near the player, bosses too, the tool's own left out.</summary>
    public IReadOnlyCollection<nint> EnemiesNear() => _ready ? NearEnemies(true) : [];

    /// <summary>Everybody hostile near any player of the run, bosses too, the tool's own left out.</summary>
    public IReadOnlyCollection<nint> EnemiesNearAnybody() => _ready ? NearEnemies(true, true) : [];

    /// <summary>Those who wait out of sight while others stand in their place.</summary>
    public IReadOnlyCollection<nint> Replaced => _ready ? _replacements.Waiting : [];

    /// <summary>He hangs out of sight below his place.</summary>
    public bool Waits(nint who) => _replacements.Waiting.Contains(who);

    /// <summary>The team somebody belongs to by nature.</summary>
    private int TeamOf(nint who) => _sides.TryGetValue(who, out var was) && was.Handle == _characters.GetHandleByChrIns(who) ? was.Team : _characters.GetTeamType(who);

    public void ReplaceNear()
    {
        if (!CanAct || !_party.Allows(Reach.Run, "Replace Nearby Enemies")) return;
        var done = 0;
        var near = NearEnemies();
        foreach (var who in near.Where(w => !_creatures.IsMounted(w)).Take(MostReplaced - _replacements.Count))
        {
            if (Order() is not { } order || !_replacements.Replace(who, order)) break;
            done++;
        }

        Note = near.Count == 0 ? "No enemy is near" : done == 0 ? _replacements.LastError : done == 1 ? "1 replaced" : $"{done} replaced";
    }

    #endregion

    #region Switches

    private bool _isReplacing;
    /// <summary>Every enemy that comes near becomes the chosen creature.</summary>
    public bool IsReplacing { get => _isReplacing; set { if (Allowed(value, "Replace Whoever Comes Near")) SetProperty(ref _isReplacing, value); } }

    private bool _isCivilWar;
    public bool IsCivilWar
    {
        get => _isCivilWar;
        set
        {
            if (!Allowed(value, "Civil War") || !SetProperty(ref _isCivilWar, value)) return;
            if (value) AreAllies = false;
            SetSides();
        }
    }

    private bool _areAllies;
    public bool AreAllies
    {
        get => _areAllies;
        set
        {
            if (!Allowed(value, "Enemies on Your Side") || !SetProperty(ref _areAllies, value)) return;
            if (value) IsCivilWar = false;
            SetSides();
        }
    }

    private double _mySize = 1;
    public double MySize { get => _mySize; set { if (SetProperty(ref _mySize, Math.Clamp(value, 0.1, 5))) SetSizes(); } }

    private double _enemySize = 1;
    public double EnemySize { get => _enemySize; set { if (Allowed(Math.Abs(value - 1) > 1e-3, "Enemy Size") && SetProperty(ref _enemySize, Math.Clamp(value, 0.1, 5))) SetSizes(); } }

    /// <summary>What the player looks like, on this screen only.</summary>
    public static IReadOnlyList<string> ShapeNames { get; } = ["Normal", "Flat as paper", "Broad", "Thin", "Stretched", "Squashed"];
    private static readonly Vector3[] Forms = [Vector3.One, new(1, 1, 0.1f), new(1.9f, 1, 1.4f), new(0.55f, 1, 0.55f), new(0.8f, 1.7f, 0.8f), new(1.5f, 0.5f, 1.5f)];

    private int _myShape;
    public int MyShape { get => _myShape; set { if (SetProperty(ref _myShape, Math.Clamp(value, 0, Forms.Length - 1))) SetSizes(); } }

    private bool _isFunHouse;
    /// <summary>Every enemy has proportions of its own, as in a hall of mirrors; on this screen only.</summary>
    public bool IsFunHouse { get => _isFunHouse; set { if (SetProperty(ref _isFunHouse, value)) SetSizes(); } }

    /// <summary>The same one always looks the same.</summary>
    public static Vector3 MirrorForm(long handle)
    {
        var dice = new Random((int)(handle ^ handle >> 32));
        return new Vector3(0.5f + 1.4f * dice.NextSingle(), 0.5f + 1.1f * dice.NextSingle(), 0.5f + 1.4f * dice.NextSingle());
    }

    private bool AreSizesChanged => Math.Abs(MySize - 1) > 1e-3 || Math.Abs(EnemySize - 1) > 1e-3 || MyShape != 0 || IsFunHouse;

    private bool Allowed(bool on, string what) => !on || _party.Allows(Reach.Run, what);

    /// <summary>Everybody hostile gets the side that is wanted now; when none is, each gets back his own.</summary>
    private void SetSides()
    {
        if (!_ready) return;
        var war = IsCivilWar || DateTime.Now < _warUntil;
        if (AreAllies || war)
        {
            foreach (var who in NearEnemies(true))
            {
                var wanted = (int)(war ? Side.Everybody : Side.Ally);
                var team = _characters.GetTeamType(who);
                if (team == wanted) continue;
                if (TeamOf(who) == team) _sides[who] = (_characters.GetHandleByChrIns(who), team);
                SetTeam(who, wanted);
            }

            return;
        }

        GiveBack(_sides, (who, was) => SetTeam(who, was.Team), was => was.Handle);
    }

    private Task _sharing = Task.CompletedTask;

    /// <summary>Here at once, in the others' games one after the other. That takes a while: whoever is gone when his turn comes, and
    /// everybody after a change of the map, is left out.</summary>
    private void SetTeam(nint who, int team)
    {
        _characters.SetTeamType(who, team);
        if (!_creatures.IsShared) return;
        var (map, name) = (_map, _characters.GetHandleByChrIns(who));
        _sharing = _sharing.ContinueWith(_ =>
        {
            if (map == _map && _characters.GetHandleByChrIns(who) == name) _creatures.ShareSide(who, team);
        }, TaskScheduler.Default);
    }

    private void SetSizes()
    {
        if (!_ready) return;
        var me = _player.GetPlayerIns();
        var mine = Forms[MyShape] * (float)MySize;
        if (Vector3.Distance(_creatures.ShapeOf(me), mine) > 1e-3) _creatures.SetShape(me, mine);
        if (Math.Abs(EnemySize - 1) < 1e-3 && !IsFunHouse)
        {
            GiveBack(_sizes, (who, was) => _creatures.SetSize(who, was.Size), was => was.Handle);
            return;
        }

        foreach (var who in NearEnemies(true))
        {
            var handle = _characters.GetHandleByChrIns(who);
            if (!_sizes.TryGetValue(who, out var was) || was.Handle != handle) _sizes[who] = was = (handle, _creatures.SizeOf(who));
            _creatures.SetShape(who, (IsFunHouse ? MirrorForm(handle) : Vector3.One) * was.Size * (float)EnemySize);
        }
    }

    /// <summary>Only to those who are still the same: the game uses the places of the gone ones again.</summary>
    private void GiveBack<T>(Dictionary<nint, T> kept, Action<nint, T> put, Func<T, long> handle)
    {
        if (kept.Count == 0) return;
        var there = _characters.GetNearbyChrInsEntries().Select(e => e.ChrIns).ToHashSet();
        foreach (var (who, was) in kept)
            if (there.Contains(who) && _characters.GetHandleByChrIns(who) == handle(was)) put(who, was);
        kept.Clear();
    }

    #endregion

    private void Tick()
    {
        if (!_ready || _player.GetPlayerIns() == 0) return;
        if (_replacements.Count > 0) _replacements.Tick();
        if (_tick % ForgottenEveryTicks == 0 && _replacements.BringBackForgotten() is var back and > 0) Say(back == 1 ? "One who was replaced before is back" : $"{back} who were replaced before are back");
        if (!_settling && _creatures.IsBusy) _ = Aside(() => _creatures.Settle(), on => _settling = on);
        WatchBody();
        if (_isDriving || _keyLines != null) WatchKeys();
        if (_isDriving && !_catchingBody && _self is var body) _ = Aside(() => _creatures.CatchBody(body), on => _catchingBody = on);
        if (++_tick % LookEveryTicks == 0 && Foes is { IsWanted: false }) Foes.Rest();
        else if (_tick % LookEveryTicks == 0 && Foes != null)
        {
            Foes.Look(_player.GetPlayerIns());
            WatchSwaps();
            WatchBosses();
            WatchTwins();
        }

        if (_tick % SlowEveryTicks != 0) return;

        _ofOthers = _creatures.IsShared ? _creatures.OfOthers(OtherPlayers()).ToHashSet() : [];
        SetSidesAgain();
        if (!_catching && Alive > 0 && _player.GetPlayerPos() is var me) _ = Aside(() => _creatures.CatchFalling(me), on => _catching = on);
        TakeCorpses();
        BringAlong();
        TakeThoseLeftBehind();
        if (IsReplacing && !_busy && _replacements.Count < MostReplaced && _creatures.Room > 0 && NearEnemies().Where(w => !_creatures.IsMounted(w)).ToList() is { Count: > 0 } near && Order() is { } order) _replacements.Replace(near[0], order);
        if (IsCivilWar || AreAllies || _warUntil != default) SetSides();
        if (_warUntil != default && DateTime.Now >= _warUntil) _warUntil = default;
        if (AreSizesChanged) SetSizes();
        TickIdeas();
    }

    /// <summary>Calls into the game wait for its next frame each: they must not hold up the window.</summary>
    private static async Task Aside(Action work, Action<bool> isRunning)
    {
        isRunning(true);
        try
        {
            await Task.Run(work);
        }
        finally
        {
            isRunning(false);
        }
    }

    /// <summary>Another player who comes nearer to an enemy may get the lead of it back, and a charm ends; then it would fight for its old
    /// side again.</summary>
    private void SetSidesAgain()
    {
        if (!_creatures.IsShared || _sides.Count + _turned.Count == 0 || DateTime.Now < _sidesAgain) return;
        _sidesAgain = DateTime.Now.AddSeconds(AgainSeconds);
        var there = _characters.GetNearbyChrInsEntries().Select(e => e.ChrIns).ToHashSet();
        foreach (var (who, was) in _sides.Concat(_turned).ToList())
            if (there.Contains(who) && _characters.GetHandleByChrIns(who) == was.Handle && _characters.GetCurrentHp(who) > 0) SetTeam(who, _characters.GetTeamType(who));
    }

    /// <summary>The dead lie for a while, then their place is free for others.</summary>
    private void TakeCorpses()
    {
        var all = _creatures.All();
        var alive = 0;
        foreach (var who in all)
        {
            if (_characters.GetCurrentHp(who) > 0)
            {
                alive++;
                _dead.Remove(who);
            }
            else if (!_dead.TryGetValue(who, out var since)) _dead[who] = DateTime.Now;
            else if ((DateTime.Now - since).TotalSeconds > CorpseSeconds)
            {
                _creatures.Remove(who);
                _dead.Remove(who);
            }
        }

        foreach (var gone in _dead.Keys.Except(all).ToList()) _dead.Remove(gone);
        Alive = alive;
    }

    private bool _doAlliesKeepUp;
    /// <summary>Whoever fights on the player's side and stays behind is put beside him.</summary>
    public bool DoAlliesKeepUp { get => _doAlliesKeepUp; set => SetProperty(ref _doAlliesKeepUp, value); }

    private bool KeepsUp(nint who) => DoAlliesKeepUp && _characters.GetTeamType(who) == (int)Side.Ally && _characters.GetCurrentHp(who) > 0 || who == _companion;

    /// <summary>One at a time; while the player is in the air there is no ground beside him, and they wait.</summary>
    private void BringAlong()
    {
        if (_walking || _busy || Alive == 0 || !DoAlliesKeepUp && _companion == 0) return;
        var me = _player.GetPlayerPos();
        if (_creatures.All().FirstOrDefault(c => KeepsUp(c) && Vector3.Distance(_characters.GetLocalCoords(c), me) > KeepUpDistance) is not (var late and not 0)) return;
        var turn = _dice.NextSingle() * MathF.Tau;
        _ = Aside(() => _creatures.PutBeside(late, me, turn), on => _walking = on);
    }

    /// <summary>The game keeps these characters at full work wherever the player goes, and their replaced ones leave without them: over a
    /// run they pile up to the limit and slow the game down. Whoever holds the place of one that is still there stays.</summary>
    private void TakeThoseLeftBehind()
    {
        var all = _creatures.All().Where(c => !KeepsUp(c)).ToList();
        if (all.Count == 0 || _busy) return;
        var me = _characters.GetLocalCoords(_player.GetPlayerIns());
        if (_creatures.IsShared)
        {
            foreach (var who in all.Where(c => Vector3.Distance(_characters.GetLocalCoords(c), me) > SharedReach))
            {
                if (_replacements.Has(who)) _replacements.Undo(who);
                else _creatures.Remove(who);
                _dead.Remove(who);
            }

            return;
        }

        var players = OtherPlayers().Select(_characters.GetLocalCoords).Append(me).ToList();
        foreach (var who in all.Where(c => !_replacements.Has(c) && IsLeftBehind(_characters.GetLocalCoords(c), players)))
        {
            _creatures.Remove(who);
            _dead.Remove(who);
        }
    }

    /// <summary>Far from every player.</summary>
    public static bool IsLeftBehind(Vector3 who, IReadOnlyCollection<Vector3> players) => players.Count > 0 && players.All(p => Vector3.Distance(who, p) > LeftBehind);

    /// <summary>Everything as it was, before the tool leaves the game.</summary>
    public void UndoAll()
    {
        ForgetIdeas();
        (IsReplacing, IsCivilWar, AreAllies, AreSurprisesOn, AreWavesOn, HasCompanion, MySize, EnemySize) = (false, false, false, false, false, false, 1, 1);
        NoChanges();
        (_selfAgain, _self, _selfOrder) = (null, 0, null);
        (MyShape, IsFunHouse, HaveBossesTwins) = (0, false, false);
        NoBossChoices();
        ForgetSwaps();
        if (_isDriving) Bodies?.End(_player.GetPlayerIns());
        _isDriving = false;
        Camera?.Undo();
        if (!_ready) return;
        SetSides();
        GiveBack(_turned, (who, was) => SetTeam(who, was.Team), was => was.Handle);
        _sharing.Wait(MostSharing);
        _replacements.UndoAll();
        _replacements.Finish();
        _creatures.RemoveAll();
    }
}
