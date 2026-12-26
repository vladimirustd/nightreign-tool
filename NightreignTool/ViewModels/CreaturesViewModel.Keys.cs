using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NightreignTool.Core;
using NightreignTool.GameData;
using NightreignTool.Services;

namespace NightreignTool.ViewModels;

/// <summary>What one key does for the creature the player is.</summary>
/// <param name="Key">What he really presses; "": the game has nothing set for it.</param>
/// <param name="Action">What the game's own settings call it.</param>
/// <param name="Moves">All of them, one after the other.</param>
/// <param name="IsOwn">The user has put this there himself.</param>
/// <param name="Short">The first one, and how many follow: for the panel over the game, where there is no room for more.</param>
public sealed record KeyMoves(string Key, string Action, string Moves, bool IsOwn = false, string Short = "")
{
    public string Short { get; init; } = Short == "" ? Moves : Short;
}

/// <summary>What lies on the keys: the user's own strings, and on the other keys the creature's strings, page by page.</summary>
/// <param name="Chains">Button, and its moves one after the other.</param>
/// <param name="Own">The buttons whose strings are the user's.</param>
/// <param name="Guards">The left hand's key raises the shield.</param>
/// <param name="Jumps">The jump key makes a plain jump: the creature has no attack that leaps.</param>
/// <param name="Dash">Its quickest way forward, for a creature without steps; null or empty: it has none.</param>
public sealed record KeyLayout(IReadOnlyDictionary<int, int[]> Chains, IReadOnlySet<int> Own, bool Guards, int Page, int Pages, bool Jumps = false, int[]? Dash = null);

/// <summary>The keys of the creature that the player is, and of the one he looks at.</summary>
public sealed partial class CreaturesViewModel
{
    private const int FirstMove = 3000, MoveCount = 40, FirstStep = 6000, StepKinds = 3, Ways = 4, GuardStance = 30, MostRefusals = 2;
    private const double RestSeconds = 1.2, LeadAgainSeconds = 0.2, ReadAgainSeconds = 1, KeysAgainSeconds = 1;

    /// <summary>The buttons that make the creature do something, and what they are called in the game's own settings. The strings are dealt over them.</summary>
    private static readonly (int Button, string Name)[] Keys =
    [
        (BodyService.R1, "Attack"), (BodyService.R2, "Strong attack"), (BodyService.L1, "Guard"), (BodyService.L2, "Skill"), (BodyService.Skill, "Character skill"), (BodyService.Ultimate, "Ultimate art"),
        (BodyService.Jump, "Jump"), (BodyService.Item, "Use item")
    ];

    /// <summary>These have something else to do: steps, and the pages. They get moves only when the user puts some there.</summary>
    private static readonly (int Button, string Name)[] OtherKeys = [(BodyService.Step, "Dodge"), (BodyService.NextRight, "Switch right hand"), (BodyService.NextLeft, "Switch left hand")];

    public static IReadOnlyList<int> EveryButton { get; } = Keys.Select(k => k.Button).ToArray();

    /// <summary>The names of the real keys; null: nobody knows them (tests).</summary>
    public GameKeys? RealKeys { get; init; }

    private readonly CreatureKeys _ownKeys = new();
    private List<int[]> _strings = [];
    private IReadOnlyDictionary<int, char> _kinds = new Dictionary<int, char>();
    private readonly Dictionary<int, int> _refused = [];
    private HashSet<int> _steps = [], _there = [], _asked = [];
    private int[] _presses = [];
    private int _movePage, _set, _way;
    private bool _guards, _isReading, _isRewound;
    private DateTime _lastBusy, _leadAgain, _readAgain, _keysAgain;
    private KeyLayout _layout = new(new Dictionary<int, int[]>(), new HashSet<int>(), false, 0, 1);

    #region How the strings are dealt

    /// <summary>One string of attacks for each button, and the next page takes the next ones; what a page has too few of it takes from the first strings again, so no button is empty while there is an
    /// attack at all. The user's own strings stay on their keys on every page, and every other key keeps what was dealt to it: whoever changes one key changes that key alone. What lay under his strings comes
    /// after the last dealt one, so that no string is lost, unless he has put the same one somewhere himself. A string of his of which this creature has nothing now (another phase) makes room for the dealt
    /// one, for no key shall be dead that he has not emptied himself.</summary>
    /// <param name="own">Button, and its moves; none: the key does nothing.</param>
    /// <param name="has">Whether the creature has a move in its present set.</param>
    /// <param name="guards">It has a shield to raise.</param>
    /// <param name="planner">What the strings are, for the keys that take them; null: they are dealt one after the other.</param>
    public static KeyLayout Lay(IReadOnlyList<int[]> strings, IReadOnlyDictionary<int, int[]> own, Func<int, bool> has, bool guards, int page, Func<IReadOnlyList<int>, KeyPlan>? planner = null)
    {
        var mine = own.Where(o => o.Value.Length == 0 || o.Value.Any(has)).ToDictionary(o => o.Key, o => o.Value.Where(has).ToArray());
        var all = Keys.Select(k => k.Button).Where(b => b != BodyService.L1 || !guards).ToArray(); // a shield keeps its key; when the user puts a move there, the others still stay where they are
        var free = all.Where(b => !mine.ContainsKey(b)).ToArray();
        var plan = planner?.Invoke(all);
        var dealt = plan?.Pages ?? strings.Chunk(all.Length).Select(c => (IReadOnlyDictionary<int, int[]>)c.Select((s, i) => (s, i)).ToDictionary(x => all[x.i], x => x.s)).ToList();
        var pages = new List<Dictionary<int, int[]>> { new() };
        var under = new Queue<int[]>();
        for (var i = 0; i < dealt.Count; i++)
        {
            if (i > 0) pages.Add([]);
            foreach (var (button, moves) in dealt[i].OrderBy(d => Array.IndexOf(all, d.Key)))
                if (!mine.ContainsKey(button)) pages[^1][button] = moves;
                else if (!mine.Values.Any(m => m.SequenceEqual(moves))) under.Enqueue(moves);
        }

        var takes = plan == null ? free : free.Where(b => b != BodyService.Jump).ToArray(); // the jump is only for leaps
        while (under.Count > 0 && takes.Length > 0)
        {
            if (takes.FirstOrDefault(b => !pages[^1].ContainsKey(b), -1) is var room and not -1) pages[^1][room] = under.Dequeue();
            else pages.Add([]);
        }

        while (pages.Count > 1 && pages[^1].Count == 0) pages.RemoveAt(pages.Count - 1); // nothing but keys of his: no page of its own, and none to turn when all keys are his
        page = Math.Clamp(page, 0, pages.Count - 1);
        var chains = new Dictionary<int, int[]>(mine);
        var again = 0;
        foreach (var button in strings.Count == 0 ? [] : free)
            if (pages[page].TryGetValue(button, out var moves) || plan != null && pages[0].TryGetValue(button, out moves)) chains[button] = moves; // what a page has nothing for stays as on the first one
            else if (plan == null || button != BodyService.Jump) chains[button] = strings[again++ % strings.Count]; // too few for this page: the first ones once more
        return new KeyLayout(chains, mine.Keys.ToHashSet(), guards && !mine.ContainsKey(BodyService.L1), page, pages.Count, plan != null && !chains.ContainsKey(BodyService.Jump), plan?.Dash);
    }

    /// <summary>What each key is for. The user plays his hero with the ultimate art on Q and the character skill on E, whatever the game's settings call the actions there; where no such key is set, and on a
    /// controller, the game's own actions count.</summary>
    /// <param name="key">The name of the real key of a button.</param>
    public static List<(int Button, KeyRole Role)> RolesOf(IReadOnlyList<int> buttons, Func<int, string>? key)
    {
        int On(string name, int other) => buttons.FirstOrDefault(b => b != BodyService.Jump && key?.Invoke(b) == name, other);
        var (ultimate, skill) = (On("Q", BodyService.Ultimate), On("E", BodyService.Skill));
        if (skill == ultimate) skill = ultimate == BodyService.Skill ? BodyService.Ultimate : BodyService.Skill;
        return buttons.Select(b => (b, b == ultimate ? KeyRole.Ultimate : b == skill ? KeyRole.Skill : b switch { BodyService.R1 => KeyRole.Attack, BodyService.R2 => KeyRole.Strong, BodyService.Jump => KeyRole.Jump, _ => KeyRole.Other })).ToList();
    }

    private Func<IReadOnlyList<int>, KeyPlan> PlannerFor(CreatureInfo who, int set, IReadOnlyList<int[]> strings) =>
        buttons => KeyPlanner.Plan(strings, RolesOf(buttons, RealKeys is { IsPad: false } keys ? keys.Of : null), m => KeyPlanner.FeelOf(who, set, m));

    /// <summary>What each key does, for the player to read.</summary>
    /// <param name="move">What a move is called.</param>
    /// <param name="key">The name of the real key of a button.</param>
    /// <param name="combo">What the user calls these moves together; null or "": he has no name for them.</param>
    public static List<KeyMoves> LinesOf(KeyLayout layout, Func<int, string> move, Func<int, string> key, bool hasSteps, Func<int[], string>? combo = null)
    {
        var lines = new List<KeyMoves>();
        foreach (var (button, action) in Keys.Concat(OtherKeys))
        {
            var isOwn = layout.Own.Contains(button);
            var text = layout.Chains.TryGetValue(button, out var moves) && moves.Length > 0 ? string.Join(" > ", moves.Select(move))
                : isOwn ? "nothing"
                : button == BodyService.L1 && layout.Guards ? "hold: its shield"
                : button == BodyService.Step ? (hasSteps ? "a step the way you walk" : layout.Dash is { Length: > 0 } dash ? move(dash[0]) : "") is { Length: > 0 } tap ? $"{tap}; hold: run faster" : "hold: run faster"
                : button == BodyService.Jump && layout.Jumps ? "a jump"
                : button == BodyService.NextRight && layout.Pages > 1 ? "next moves"
                : button == BodyService.NextLeft && layout.Pages > 1 ? "moves before"
                : button == BodyService.R1 ? "it has none" : "";
            if (text != "") lines.Add(new KeyMoves(key(button), action, text, isOwn, moves is { Length: > 1 } ? ComboText(moves, move, combo) : ""));
        }

        return lines;
    }

    /// <summary>A string of moves in few words: the user's own for it, else its first move and how many follow.</summary>
    private static string ComboText(int[] moves, Func<int, string> move, Func<int[], string>? combo) => combo?.Invoke(moves) is { Length: > 0 } own ? own : $"{move(moves[0])} +{moves.Length - 1}";

    /// <summary>Where it steps to: the way it walks, of each kind of step one after the other; standing, back.</summary>
    public static int[] StepsFor(int way, IReadOnlySet<int> there)
    {
        foreach (var w in new[] { way, 1, 0, 2, 3 })
            if (Enumerable.Range(0, StepKinds).Select(k => FirstStep + 10 * k + w).Where(there.Contains).ToArray() is { Length: > 0 } steps) return steps;
        return [];
    }

    /// <summary>Forward, back, left, right, by the animation of its walk.</summary>
    public static int WayOf(int animation) => animation is >= 2000 and < 2050 && animation % 10 < Ways ? animation % 10 : animation is >= 2000 and < 2400 ? 0 : 1;

    #endregion

    #region The creature the player is

    private bool Has(int move) => _there.Contains(move) && _refused.GetValueOrDefault(move) < MostRefusals;

    /// <summary>What it has in its present set of moves, asked of the game itself.</summary>
    private async Task ReadMoves(nint body, CreatureInfo who, bool isSamePage = false)
    {
        _isReading = true;
        try
        {
            var table = MoveTable.Current;
            var (strings, known) = (table.For(who), table.Of(who.Model));
            if (known == null) strings = Enumerable.Range(FirstMove, MoveCount).Chunk(3).ToList();
            var steps = Enumerable.Range(0, StepKinds).SelectMany(k => Enumerable.Range(FirstStep + 10 * k, Ways)).ToList();
            var own = _ownKeys.Of(who.Model, Bodies!.SetOf(body)).Values.SelectMany(m => m);
            var asked = strings.SelectMany(s => s).Concat(known?.Keys ?? []).Concat(own).Concat(steps).Append(GuardStance).Append(Run).Distinct().ToList();
            var (set, there) = await Task.Run(() => (Bodies.SetOf(body), Bodies.WhichOf(body, asked)));
            if (_self != body) return;
            _readAgain = DateTime.Now.AddSeconds(ReadAgainSeconds);
            if (there == null) return; // the game was busy: the next look asks again
            (_set, _kinds, _movePage) = (set, known ?? new Dictionary<int, char>(), isSamePage ? _movePage : 0);
            if (!isSamePage) _refused.Clear();
            (_there, _asked) = (there, [.. asked]);
            _strings = strings.Select(s => s.Where(there.Contains).ToArray()).Where(s => s.Length > 0).ToList();
            (_steps, _guards) = (steps.Where(there.Contains).ToHashSet(), there.Contains(GuardStance));
            if (!isSamePage) (_presses, _way) = (Bodies.Presses(), 1);
            Deal();
        }
        finally
        {
            _isReading = false;
        }
    }

    public void NextMoves() => TurnPage(1);

    private void TurnPage(int by)
    {
        if (!_isDriving)
        {
            Note = "You are yourself: nothing to choose";
            return;
        }

        if (_layout.Pages == 1)
        {
            Say(_strings.Count == 0 ? "This creature has no attacks" : "These are all of its moves");
            return;
        }

        _movePage = ((_layout.Page + by) % _layout.Pages + _layout.Pages) % _layout.Pages;
        Deal();
        Say($"Moves {_layout.Page + 1} of {_layout.Pages}");
    }

    /// <summary>Puts the strings on the keys, in the game and on the page.</summary>
    private void Deal()
    {
        if (_selfOrder is not { } order) return;
        var strings = _strings.Select(s => s.Where(Has).ToArray()).Where(s => s.Length > 0).ToList();
        _layout = Lay(strings, _ownKeys.Of(order.Who.Model, _set), Has, _guards, _movePage, PlannerFor(order.Who, _set, strings));
        _movePage = _layout.Page;
        var chains = _layout.Chains.ToDictionary(c => c.Key, c => c.Value);
        if (!_layout.Own.Contains(BodyService.Step)) chains[BodyService.Step] = _steps.Count > 0 ? StepsFor(_way, _steps) : _layout.Dash ?? [];
        Bodies!.Assign(chains, _layout.Guards, new[] { BodyService.NextRight, BodyService.NextLeft, BodyService.Jump }.Where(b => b == BodyService.Jump ? _layout.Jumps : !_layout.Own.Contains(b)).ToArray());
        Name();
    }

    private List<KeyMoves> _lines = [];

    /// <summary>The words for what lies on the keys now.</summary>
    private void Name()
    {
        if (_isDriving && _selfOrder is { } order)
        {
            _lines = LinesOf(_layout, n => MoveText(order.Who, _set, n), b => RealKeys?.Of(b) ?? "", _steps.Count > 0, m => OwnComboName(order.Who, m));
            MovesText = string.Join("\n", _lines.Select(l => $"{(l.Key == "" ? l.Action : $"{l.Key} ({l.Action})")}: {l.Moves}"));
        }

        ShowKeys();
        foreach (var name in new[] { nameof(MovesText), nameof(PageText) }) OnPropertyChanged(name);
    }

    /// <summary>What a move is called: the user's word for it, else the table's; a move that the table does not know keeps its number.</summary>
    private string MoveText(CreatureInfo who, int set, int move) => _ownKeys.NameOf(who.Model, move) is { Length: > 0 } own ? own : GivenName(who, set, move);

    private static string GivenName(CreatureInfo who, int set, int move) =>
        MoveNames.NameOf(who, set, move);

    /// <summary>The user's word for a whole combo. It is kept under the number of its first move, with a minus: no move has such a number, and no two combos of a creature begin with the same one.</summary>
    private string OwnComboName(CreatureInfo who, int[] moves) => _ownKeys.NameOf(who.Model, -moves[0]) is { Length: > 0 } own && MoveTable.Current.OwnOf(who).Any(s => s.SequenceEqual(moves)) ? own : "";

    /// <summary>What the player is and what his keys do; null: he is himself.</summary>
    public Shape? ShapeNow => _isDriving && _selfOrder is { } order && BodyHealth is var (hp, most) ? new Shape(ShortName(order.Who), hp, most, _lines, PageText, RealKeys?.IsPad == true) : null;

    /// <summary>Which page of moves lies on the buttons; how to turn it where no key does.</summary>
    public string PageText
    {
        get
        {
            if (!_isDriving || _layout.Pages == 1) return "";
            var isTurned = !_layout.Own.Contains(BodyService.NextRight) || !_layout.Own.Contains(BodyService.NextLeft);
            return $"Page {_layout.Page + 1} of {_layout.Pages}{(isTurned ? "" : ": “Next Moves” turns it")}"; // else the lines above it say which keys do
        }
    }

    /// <summary>While the pad drives it: other moves after a change of its phase, the page keys, steps the way it walks, and strings that begin anew
    /// after a rest. A rest begins when it stands or walks again, however long its last blow took.</summary>
    private void WatchMoves()
    {
        var bodies = Bodies!;
        if (_isReading || _selfOrder is not { } order) return;
        var now = DateTime.Now;
        if (bodies.SetOf(_self) != _set || MovesText == "" && now >= _readAgain)
        {
            var isOther = MovesText != "";
            _ = ReadMoves(_self, order.Who);
            if (isOther) Say($"{ShortName(order.Who)} fights another way now: other moves");
            return;
        }

        var presses = bodies.Presses();
        if (_presses.Length == presses.Length && presses[BodyService.Jump] != _presses[BodyService.Jump]) Leap();
        if (_presses.Length == presses.Length && (presses[BodyService.NextRight] - _presses[BodyService.NextRight]) - (presses[BodyService.NextLeft] - _presses[BodyService.NextLeft]) is var turn and not 0) TurnPage(turn);
        _presses = presses;

        var animation = bodies.AnimationOf(_self);
        WatchRun(animation, now);
        if (animation >= FirstMove || bodies.IsWaiting) (_lastBusy, _isRewound) = (now, false);
        else if (!_isRewound && (now - _lastBusy).TotalSeconds > RestSeconds)
        {
            bodies.Rewind();
            _isRewound = true;
        }

        if (WayOf(animation) is var way && way != _way && animation < FirstMove)
        {
            _way = way;
            if (!_layout.Own.Contains(BodyService.Step) && _steps.Count > 0) bodies.Change(BodyService.Step, StepsFor(way, _steps));
        }

        if (bodies.TakeRefused() is var number and not 0) Refuse(number);
        if (_toShow.Count > 0 && !bodies.IsWaiting) bodies.Do(_toShow.Dequeue());
    }

    #region Running and jumping

    private const int Run = 2100;
    private const double HeldSeconds = 0.25; // a shorter press is a step
    private const float FasterRun = 1.5f, FasterWalk = 1.9f; // who has no run walks quicker
    private DateTime? _heldSince;
    private float? _speedBefore; // it runs faster now; this is its own speed

    /// <summary>The key for steps, held: it runs faster as long as it only walks or runs. In a blow it has its own speed again.</summary>
    private void WatchRun(int animation, DateTime now)
    {
        _heldSince = Bodies!.IsDown(BodyService.Step) ? _heldSince ?? now : null;
        var isFast = _heldSince is { } since && (now - since).TotalSeconds >= HeldSeconds && IsWalk(animation);
        if (isFast == _speedBefore is not null) return;
        if (isFast)
        {
            _speedBefore = _characters.GetSpeed(_self);
            _characters.SetSpeed(_self, _speedBefore.Value * (_there.Contains(Run) ? FasterRun : FasterWalk));
        }
        else SlowDown();
    }

    /// <summary>It walks or runs, whatever the way.</summary>
    public static bool IsWalk(int animation) => animation is >= 2000 and < 2400;

    private void SlowDown()
    {
        if (_speedBefore is { } own) _characters.SetSpeed(_self, own);
        _speedBefore = null;
    }

    /// <summary>A plain jump, for a creature without a leap of its own: none of them has an animation for it, but nearly all have those for falling and landing.</summary>
    private void Leap()
    {
        if (_isJumping || Bodies is not { } bodies || _selfOrder is not { } order || bodies.AnimationOf(_self) is not (>= 0 and < FirstMove)) return;
        var (body, height) = (_self, BodyService.JumpOf(order.Who.Height * order.Size));
        _ = Aside(() => bodies.Jumps(body, height), on => _isJumping = on);
    }

    private bool _isJumping;

    #endregion

    /// <summary>The rest of a combo that the creature shows: each move waits for its moment in the one before.</summary>
    private readonly Queue<int> _toShow = [];

    /// <summary>It was asked for this while it stood idle, and did not do it. The second time the number leaves its string: no button shall be dead.</summary>
    private void Refuse(int number)
    {
        if ((_refused[number] = _refused.GetValueOrDefault(number) + 1) < MostRefusals) return;
        if (!_there.Any(Has))
        {
            _refused.Remove(number); // the last one it has: better a key that does nothing now and then than none
            return;
        }

        Deal();
    }

    #endregion

    #region The page of the keys

    /// <summary>A move on a key.</summary>
    /// <param name="IsThere">false: the creature does not have it now.</param>
    public sealed record Chip(int Place, int Move, string Text, string Tip, bool IsThere);

    /// <summary>One of the creature's keys on the page.</summary>
    public sealed class KeyLine(CreaturesViewModel owner, int button, string action) : BaseViewModel
    {
        public int Button => button;
        public string Action => action;

        /// <summary>It can hold a string without the user's doing.</summary>
        public bool IsDealt => Keys.Any(k => k.Button == button);

        private string _key = "";
        /// <summary>The real key; "": the game has none set.</summary>
        public string Key { get => _key; set => SetProperty(ref _key, value); }

        private bool _isPad;
        /// <summary>It is a button of the controller.</summary>
        public bool IsPad { get => _isPad; set => SetProperty(ref _isPad, value); }

        private IReadOnlyList<Chip> _chips = [];
        public IReadOnlyList<Chip> Chips { get => _chips; set { if (!_chips.SequenceEqual(value)) SetProperty(ref _chips, value); } }

        private string _instead = "";
        /// <summary>What it does when no moves lie on it.</summary>
        public string Instead { get => _instead; set => SetProperty(ref _instead, value); }

        private bool _isOwn;
        public bool IsOwn { get => _isOwn; set { if (SetProperty(ref _isOwn, value)) OnPropertyChanged(nameof(State)); } }
        public string State => IsOwn ? "yours" : "";

        public DelegateCommand Empty { get; } = new(() => owner.SetKey(button, []));
        public DelegateCommand Reset { get; } = new(() => owner.SetKey(button, null));
        public DelegateCommand Take { get; } = new(o => owner.TakeOff(button, ((Chip)o!).Place));
    }

    /// <summary>A line of the list of moves: a single one, a combo with its moves one after the other, or, without any, the line that folds away what the creature itself never uses.</summary>
    public sealed class MoveLine(CreaturesViewModel owner, CreatureInfo who, int set, int[] moves, string kind, string what) : BaseViewModel
    {
        public IReadOnlyList<int> Moves => moves;

        /// <summary>The first one; 0: the line that folds.</summary>
        public int Move => moves.Length > 0 ? moves[0] : 0;
        public string Kind => kind;
        public bool IsCombo => moves.Length > 1;
        public bool IsFold => moves.Length == 0;
        public bool CanOpen => moves.Length != 1;
        public bool CanDo => moves.Length > 0;

        /// <summary>It belongs to the line above it.</summary>
        public bool IsPart { get; init; }

        /// <summary>How it goes: how hard, how far, how long; of a combo, what follows its first move.</summary>
        public string What => IsCombo ? "then " + string.Join(", ", moves.Skip(1).Select(m => Small(owner.MoveText(who, set, m)))) : what;

        /// <summary>+2: two more follow.</summary>
        public string More => IsCombo ? $"+{moves.Length - 1}" : "";

        public string Tip => IsFold ? "Moves that lie in the creature's files, but that it never uses by itself: from its scenes, its phases or another creature like it"
            : IsCombo ? $"{string.Join(", then ", moves.Select((m, i) => i == 0 ? owner.MoveText(who, set, m) : Small(owner.MoveText(who, set, m))))}. The creature itself strings these together: they go on a key as one"
            : $"{Title}{(what == "" ? "" : $": {what}")}. In the game's files it is number {moves[0]}";

        private bool _isOpen;
        /// <summary>What belongs to it is shown under it.</summary>
        public bool IsOpen { get => _isOpen; set { if (SetProperty(ref _isOpen, value)) owner.ListMoves(); } }

        private bool _isThere = true;
        /// <summary>false: the creature does not have it now, in this phase.</summary>
        public bool IsThere { get => _isThere; set => SetProperty(ref _isThere, value); }

        private string _on = "";
        /// <summary>The keys it lies on.</summary>
        public string On { get => _on; set => SetProperty(ref _on, value); }

        private bool _isPad;
        /// <summary>They are the controller's.</summary>
        public bool IsPad { get => _isPad; set => SetProperty(ref _isPad, value); }

        private int Name => IsCombo ? -moves[0] : Move;

        /// <summary>What the user calls it.</summary>
        public string Called
        {
            get => IsFold ? "" : owner._ownKeys.NameOf(who.Model, Name);
            set
            {
                if (IsFold) return;
                owner._ownKeys.Call(who.Model, Name, value ?? "");
                owner.Name();
                foreach (var line in owner.Listed.Concat(owner.AllMoves).Distinct()) line.Say(); // a combo names its moves too
            }
        }

        private void Say()
        {
            foreach (var name in new[] { nameof(Called), nameof(Title), nameof(What), nameof(Tip) }) OnPropertyChanged(name);
        }

        /// <summary>His word for it, else what it is called; a combo is called by its first move.</summary>
        public string Title => IsFold ? what : Called is { Length: > 0 } own ? own : owner.MoveText(who, set, moves[0]);

        public DelegateCommand Add { get; } = new(() => owner.AddMoves(moves));
        public DelegateCommand Do { get; } = new(() => owner.DoMoves(moves));
        public DelegateCommand Turn { get; } = new(o => ((MoveLine)o!).IsOpen ^= true);
    }

    private static string Small(string text) => text.Length > 1 && char.IsLower(text[1]) ? char.ToLowerInvariant(text[0]) + text[1..] : text;

    private IReadOnlyList<KeyLine>? _keyLines;
    public IReadOnlyList<KeyLine> KeyLines
    {
        get
        {
            if (_keyLines != null) return _keyLines;
            _keyLines = Keys.Concat(OtherKeys).Select(k => new KeyLine(this, k.Button, k.Name)).ToList();
            RealKeys?.Look();
            ShowKeys(); // from now on they are kept up to date
            return _keyLines;
        }
    }

    private KeyLine? _chosenKey;
    /// <summary>The key that gets the moves which are clicked.</summary>
    public KeyLine? ChosenKey { get => _chosenKey ?? KeyLines[0]; set { if (value != null) SetProperty(ref _chosenKey, value); } }

    /// <summary>Every single move of the creature, by its number.</summary>
    public IReadOnlyList<MoveLine> AllMoves { get; private set; } = [];

    /// <summary>What the list shows: one line for each attack and each combo that the creature itself uses; what else lies in its files is folded away.</summary>
    public IReadOnlyList<MoveLine> Listed { get; private set; } = [];

    private List<MoveLine> _ownLines = [], _otherLines = [];
    private MoveLine? _fold;

    /// <summary>How many lines the creature uses itself, and how many moves more lie in its files.</summary>
    public (int Own, int Others) MoveCounts => (_ownLines.Count, _otherLines.Count);

    /// <summary>The lines of the list for a creature in this way of fighting.</summary>
    private void MakeMoves(CreatureInfo? who, int set)
    {
        var table = MoveTable.Current;
        var kinds = who == null ? null : table.Of(who.Model);
        (AllMoves, _ownLines, _otherLines, _fold) = ([], [], [], null);
        if (who == null || kinds == null)
        {
            ListMoves();
            return;
        }

        var own = table.OwnOf(who);
        var parts = own.Where(s => s.Length > 1).SelectMany(s => s).ToHashSet();
        AllMoves = kinds.Keys.Order().Select(m => new MoveLine(this, who, set, [m], MoveTable.KindOf(kinds[m]), WhatIs(who, set, m)) { IsPart = parts.Contains(m) }).ToList();
        var single = AllMoves.ToDictionary(m => m.Move);
        _ownLines = own.Select(s => s.Length > 1 ? new MoveLine(this, who, set, s, "combo", "") : single[s[0]]).ToList();
        var used = own.SelectMany(s => s).ToHashSet();
        _otherLines = AllMoves.Where(m => !used.Contains(m.Move)).ToList();
        if (_ownLines.Count == 0) (_ownLines, _otherLines) = (_otherLines, []); // nobody knows what it uses itself: a plain list
        if (_otherLines.Count > 0) _fold = new MoveLine(this, who, set, [], "", "Also in its files");
        ListMoves();
    }

    private void ListMoves()
    {
        var single = AllMoves.ToDictionary(m => m.Move);
        Listed = [.. _ownLines.SelectMany(l => l is { IsCombo: true, IsOpen: true } ? [l, .. l.Moves.Select(m => single[m])] : new[] { l }), .. _fold == null ? [] : _fold.IsOpen ? [_fold, .. _otherLines] : new[] { _fold }];
        OnPropertyChanged(nameof(Listed));
    }

    /// <summary>Whose keys the page shows: the creature that the player is, else the one that is chosen on the list.</summary>
    public CreatureInfo? KeysOf => _isDriving && _selfOrder is { } order ? order.Who : Selected is { } who && CanBe(who) ? who : null;
    private int KeysSet => _isDriving ? _set : 0;

    public string KeysTitle => KeysOf is not { } who ? "Choose a creature above" : _isDriving ? _set == 0 ? $"You are {ShortName(who)}" : $"You are {ShortName(who)}, who fights another way now" : $"When you are {ShortName(who)}";

    /// <summary>Another page of dealt strings, or the only one.</summary>
    public string KeysPage => _shown.Pages == 1 ? "" : $"Page {_shown.Page + 1} of {_shown.Pages}";
    public bool HasKeyPages => _shown.Pages > 1;
    public bool HasOwnKeys => KeysOf is { } who && (_ownKeys.HasOwn(who.Model, KeysSet) || _ownKeys.Of(who.Model, KeysSet).Count > 0);

    private KeyLayout _shown = new(new Dictionary<int, int[]>(), new HashSet<int>(), false, 0, 1);
    private int _plannedPage;
    private (int Npc, int Set) _movesOf = (-1, 0);

    /// <summary>Their files do not name the stance, but in the game they raised a shield.</summary>
    private static readonly int[] AlsoWithShield = [3500, 4290, 5105, 8410];

    /// <summary>Whether it raises a shield: the game itself says so once the player is one, until then its files do. Of the 328 models seen in the game nobody is wrong here.</summary>
    private static bool HasShield(int model) => AlsoWithShield.Contains(model) || BodyFrames.Current.Of(model)?.Has(GuardStance) == true;

    private bool HasSteps(int model) => _isDriving ? _steps.Count > 0 : BodyFrames.Current.Of(model) is { } body && Enumerable.Range(FirstStep, Ways).Any(body.Has);

    /// <summary>What the page shows, from what lies on the keys now, or would when the player became this one.</summary>
    private void ShowKeys()
    {
        if (_keyLines == null) return; // nobody has opened the page
        var who = KeysOf;
        if (who == null) _shown = new KeyLayout(new Dictionary<int, int[]>(), new HashSet<int>(), false, 0, 1);
        else if (_isDriving) _shown = _layout;
        else
        {
            var strings = MoveTable.Current.For(who);
            _shown = Lay(strings, _ownKeys.Of(who.Model, 0), _ => true, HasShield(who.Model), _plannedPage, PlannerFor(who, 0, strings));
            _plannedPage = _shown.Page;
        }

        foreach (var line in KeyLines)
        {
            var moves = _shown.Chains.GetValueOrDefault(line.Button) ?? [];
            (line.Key, line.IsPad) = (RealKeys?.Of(line.Button) ?? "", RealKeys?.IsPad == true);
            line.IsOwn = _shown.Own.Contains(line.Button);
            line.Chips = moves.Select((m, i) => new Chip(i, m, MoveText(who!, KeysSet, m), TipOf(who!, KeysSet, m), !_isDriving || Has(m))).ToList();
            line.Instead = moves.Length > 0 || who == null ? "" : line.IsOwn ? "nothing" : line.Button switch
            {
                BodyService.L1 when _shown.Guards => "its shield, while you hold it",
                BodyService.Step => (HasSteps(who.Model) ? "a step the way you walk" : _shown.Dash is { Length: > 0 } dash ? MoveText(who, KeysSet, dash[0]) : "") is { Length: > 0 } tap ? $"{tap}; hold it to run faster" : "hold it to run faster",
                BodyService.Jump when _shown.Jumps => "a jump",
                BodyService.NextRight => "the next page of moves",
                BodyService.NextLeft => "the page before",
                _ => "it has no attacks"
            };
        }

        if (_movesOf != (who?.Npc ?? -1, KeysSet))
        {
            _movesOf = (who?.Npc ?? -1, KeysSet);
            MakeMoves(who, KeysSet);
            OnPropertyChanged(nameof(AllMoves));
        }

        foreach (var line in _ownLines.Concat(AllMoves))
        {
            (line.IsThere, line.IsPad) = (!_isDriving || line.Moves.Any(Has), RealKeys?.IsPad == true);
            line.On = string.Join(" / ", KeyLines.Where(k => line.IsCombo ? k.Chips.Select(c => c.Move).SequenceEqual(line.Moves) : k.Chips.Any(c => c.Move == line.Move)).Select(k => k.Key == "" ? k.Action : k.Key));
        }

        foreach (var name in new[] { nameof(KeysOf), nameof(KeysTitle), nameof(KeysPage), nameof(HasKeyPages), nameof(HasOwnKeys) }) OnPropertyChanged(name);
    }

    /// <summary>How a move goes: how hard it hits beside the creature's middle blow, and what the pictures of the body in it tell.</summary>
    private static string WhatIs(CreatureInfo who, int set, int move)
    {
        var how = MoveTable.HowItGoes(BodyFrames.Current.Of(who.Model)?.Move(set * 1_000_000 + move) ?? []);
        return string.Join(", ", new[] { BlowTable.Current.Of(who.Npc).Of(move) is { } hard ? $"{hard:0.0} x damage" : "", how }.Where(w => w != ""));
    }

    private string TipOf(CreatureInfo who, int set, int move) => WhatIs(who, set, move) is { Length: > 0 } how ? $"{MoveText(who, set, move)}: {how}" : MoveText(who, set, move);

    /// <summary>What lies on a key becomes the user's: from now on it stays there on every page.</summary>
    /// <param name="moves">None: the key does nothing. null: the tool deals it again.</param>
    public void SetKey(int button, IReadOnlyList<int>? moves)
    {
        if (KeysOf is not { } who) return;
        _ownKeys.Put(who.Model, KeysSet, button, moves);
        KeysChanged(who);
    }

    private void KeysChanged(CreatureInfo who)
    {
        if (!_isDriving) ShowKeys();
        else if (_ownKeys.Of(who.Model, _set).Values.SelectMany(m => m).All(_asked.Contains)) Deal();
        else if (!_isReading) _ = ReadMoves(_self, who, true); // numbers that the table does not know: the game has to say whether it has them
    }

    /// <summary>One more move at the end of the chosen key's string.</summary>
    public void AddMove(int move) => AddMoves([move]);

    /// <summary>A combo takes the chosen key for itself; a single move comes after those that lie there.</summary>
    public void AddMoves(IReadOnlyList<int> moves)
    {
        if (ChosenKey is { } key) PutMoves(key.Button, moves, int.MaxValue);
    }

    /// <summary>A line of the list comes onto a key: a single move at this place of its string, a combo instead of all that lay there.</summary>
    public bool PutMoves(int button, IReadOnlyList<int> moves, int place)
    {
        if (moves.Count == 1) return PutMove(button, moves[0], place);
        if (moves.Count > 1) SetKey(button, moves);
        return moves.Count > 1;
    }

    /// <summary>A move comes onto a key, at this place of its string; beyond the end: last.</summary>
    /// <returns>false: the key can hold no more.</returns>
    public bool PutMove(int button, int move, int place)
    {
        if (With(button, move, place) is not { } now) return false;
        SetKey(button, now);
        return true;
    }

    /// <summary>A key's string with one move more; null: it can hold no more.</summary>
    private List<int>? With(int button, int move, int place)
    {
        var now = (_shown.Chains.GetValueOrDefault(button) ?? []).ToList();
        if (now.Count >= BodyService.Longest)
        {
            Note = $"{KeyLines.First(k => k.Button == button).Action} has {BodyService.Longest} moves: that is all a key can hold";
            return null;
        }

        now.Insert(Math.Clamp(place, 0, now.Count), move);
        return now;
    }

    /// <summary>A move goes from its key to another one, or to another place on the same.</summary>
    public void CarryMove(int from, int place, int to, int toPlace)
    {
        var moves = _shown.Chains.GetValueOrDefault(from) ?? [];
        if (place < 0 || place >= moves.Length) return;
        if (from == to) MoveOn(from, place, Math.Min(toPlace, moves.Length - 1));
        else if (KeysOf is { } who && With(to, moves[place], toPlace) is { } longer)
        {
            // both at once: between two changes the keys are laid anew
            _ownKeys.Put(who.Model, KeysSet, to, longer);
            _ownKeys.Put(who.Model, KeysSet, from, moves.Where((_, i) => i != place));
            KeysChanged(who);
        }
    }

    private void TakeOff(int button, int place) => SetKey(button, (_shown.Chains.GetValueOrDefault(button) ?? []).Where((_, i) => i != place).ToArray());

    /// <summary>Moves of a key change their order.</summary>
    public void MoveOn(int button, int from, int to)
    {
        var now = (_shown.Chains.GetValueOrDefault(button) ?? []).ToList();
        if (from < 0 || from >= now.Count || to < 0 || to >= now.Count || from == to) return;
        var move = now[from];
        now.RemoveAt(from);
        now.Insert(to, move);
        SetKey(button, now);
    }

    /// <summary>Two keys change their strings.</summary>
    public void SwapKeys(int one, int other)
    {
        if (one == other || KeysOf is not { } who) return;
        var (first, second) = (_shown.Chains.GetValueOrDefault(one) ?? [], _shown.Chains.GetValueOrDefault(other) ?? []);
        _ownKeys.Put(who.Model, KeysSet, one, second);
        _ownKeys.Put(who.Model, KeysSet, other, first);
        KeysChanged(who);
    }

    /// <summary>What lies on the keys now stays there, on every page.</summary>
    public void KeepPage()
    {
        if (KeysOf is not { } who) return;
        foreach (var (button, moves) in _shown.Chains) _ownKeys.Put(who.Model, KeysSet, button, moves);
        KeysChanged(who);
        Note = $"These keys stay as they are for {ShortName(who)}";
    }

    /// <summary>The tool deals all keys again.</summary>
    public void ForgetKeys()
    {
        if (KeysOf is not { } who) return;
        _ownKeys.Forget(who.Model);
        KeysChanged(who);
        Note = "All keys are dealt by the tool again";
    }

    /// <summary>The page before or after, of the one the player is or of the one he looks at.</summary>
    public void ShowPage(int by)
    {
        if (_isDriving)
        {
            TurnPage(by);
            return;
        }

        _plannedPage = ((_shown.Page + by) % _shown.Pages + _shown.Pages) % _shown.Pages;
        ShowKeys();
    }

    /// <summary>The creature does this move at once, to see what it is.</summary>
    public void DoMove(int move) => DoMoves([move]);

    public void DoMoves(IReadOnlyList<int> moves)
    {
        if (moves.Count == 0) return;
        _toShow.Clear();
        if (!_isDriving) Note = "Become the creature first: then it shows you the move";
        else if (moves.Where(m => !_asked.Contains(m) || _there.Contains(m)).ToList() is { Count: > 0 } there)
        {
            Bodies!.Do(there[0]);
            foreach (var move in there.Skip(1)) _toShow.Enqueue(move);
        }
        else Note = $"{MoveText(_selfOrder!.Who, _set, moves[0])}: it does not have this move now";
    }

    /// <summary>The names of the keys can change at any time: another setting in the game, or the controller in the hand.</summary>
    private void WatchKeys()
    {
        if (RealKeys == null || DateTime.Now < _keysAgain) return;
        _keysAgain = DateTime.Now.AddSeconds(KeysAgainSeconds);
        if (!RealKeys.Look()) return;
        if (_isDriving && MovesText != "") Deal(); // which key is Q counts too
        else Name();
    }

    #endregion
}
