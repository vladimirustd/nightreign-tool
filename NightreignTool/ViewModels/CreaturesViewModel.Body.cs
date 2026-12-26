using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using NightreignTool.Features;
using NightreignTool.GameData;
using NightreignTool.Services;

namespace NightreignTool.ViewModels;

/// <summary>What the player is now, for the panel over the game.</summary>
/// <param name="IsPad">Its keys are the controller's buttons.</param>
public sealed record Shape(string Name, int Hp, int MostHp, IReadOnlyList<KeyMoves> Keys, string Page, bool IsPad = false);

/// <summary>The player himself as one of the creatures.</summary>
public sealed partial class CreaturesViewModel
{
    private const int AgainAfter = 8, MostChanging = 12;
    private const double LongestWait = 6;

    /// <summary>Drives a creature with the player's pad; null: this tool cannot (tests).</summary>
    public BodyService? Bodies { get; init; }
    public CameraService? Camera { get; init; }

    private nint _self;
    private CreatureOrder? _selfOrder, _selfAgain;
    private Framing? _framing; // how the camera sees it
    private (int Animation, float Time) _seenMove;
    private DateTime _seenAt;
    private bool _isDriving, _isStarting, _hasSelfLived, _catchingBody, _givingGround, _takingAlong;
    private (nint Body, bool HasDied, DateTime Until) _lastSelf; // whose place the hero has taken: he is looked after a little longer
    private const double LooksAfterSeconds = 2.5;
    private DateTime _selfSince, _unseenAgain, _changeAt, _becomeAt;

    /// <summary>The player is a creature now, or becomes one.</summary>
    public bool IsChanged => _self != 0;

    /// <summary>He is one, and the pad drives it.</summary>
    public bool IsDriving => _isDriving;

    private int _bodySide;
    public IReadOnlyList<string> BodySideNames { get; } = ["With your team", "Against your team", "Against everybody"];
    private static readonly Side[] BodySides = [Side.Ally, Side.Enemy, Side.Everybody];

    /// <summary>For whom the player's creature fights.</summary>
    public int BodySideIndex { get => _bodySide; set => SetProperty(ref _bodySide, Math.Clamp(value, 0, BodySides.Length - 1)); }

    public string BodyText => _self == 0 ? "" : _isDriving ? $"You are {ShortName(_selfOrder!.Who)}" : $"You become {ShortName(_selfOrder!.Who)}";

    /// <summary>What the buttons do now, for the page and for the overlay.</summary>
    public string MovesText { get; private set; } = "";

    /// <summary>The creature's health, of its most; null: the player is himself.</summary>
    public (int Now, int Most)? BodyHealth => _isDriving ? (_characters.GetCurrentHp(_self), _characters.GetMaxHp(_self)) : null;

    /// <summary>Whoever can be driven: people have a body like the hero's and no controller for the pad.</summary>
    public static bool CanBe(CreatureInfo who) => who.Model > 0 && who.Chara <= 0;

    public void BecomeChosen()
    {
        if (Pick(true) is { } who) _ = Become(who);
    }

    public void BecomeRandom()
    {
        var fit = Shapes();
        if (fit.Count > 0) _ = Become(fit[_dice.Next(fit.Count)]);
    }

    /// <summary>Who may come by the dice: what the list shows when “Another one each time” is on, else everybody of some strength.</summary>
    private List<CreatureInfo> Shapes() => (IsRandom ? View.Cast<CreatureInfo>() : _all.Where(c => c.Group is PackBuilder.Bosses or PackBuilder.Enemies && c.Hp >= 150)).Where(c => CanBe(c) && !_creatures.IsRisky(c)).ToList();

    /// <summary>The same kind as the one the player locks on to.</summary>
    public void BecomeTarget()
    {
        var target = _target.GetTargetChrIns();
        if (target == 0 || target == _player.GetPlayerIns() || target == _self) Note = "Lock on to somebody first (Target Options in the Target tab must be on)";
        else if (KindOf(target) is { } who) _ = Become(who);
        else Note = "The tool does not know this creature";
    }

    /// <summary>The creature of the list that somebody in the world is.</summary>
    public CreatureInfo? KindOf(nint who)
    {
        int npc = (int)_characters.GetNpcParamId(who), model = _characters.GetChrId(who);
        return _all.FirstOrDefault(c => c.Npc == npc) ?? _all.Where(c => c.Model == model && model > 0).MinBy(c => Math.Abs((long)c.Npc - npc));
    }

    /// <summary>The player turns into a creature where he stands. When he is one already, that one goes first.</summary>
    public async Task<bool> Become(CreatureInfo who)
    {
        if (Bodies == null || !_ready) return false;
        if (!CanBe(who))
        {
            Note = $"{who.Name} is a person: choose another hero in the Player tab instead";
            return false;
        }

        var order = ++_bodyOrders;
        if (!await MayBecome(order) || !_party.Allows(Reach.Run, "Become a Creature")) return false;
        if (_player.GetCurrentHp() <= 0)
        {
            Note = "You have to be on your feet for that";
            return false;
        }

        if (_self != 0) await TurnBack();
        if (!await MayBecome(order)) return false;
        if (!Bodies.Prepare()) // without the guard of its control the game may go down
        {
            Note = $"Nobody can be made to play: {Bodies.LastError}";
            return false;
        }

        var body = new CreatureOrder(who, BodySides[BodySideIndex], (float)Size, IsHeroStrength ? 0 : Strength) { IsBody = true };
        var came = await Come([body], Here);
        if (came.Who.Count == 0) return false;
        (_self, _selfOrder, _selfSince, _isDriving, _hasSelfLived) = (came.Who[0], body, DateTime.Now, false, false);
        Bodies.Expect(_self);
        TellBody();
        return true;
    }

    private int _bodyOrders; // the newest one counts

    /// <summary>An order that came while somebody else was just being brought was lost without a word: it waits for its turn.</summary>
    private async Task<bool> MayBecome(int order)
    {
        var isFree = await WaitUntilFree(() => _busy || _isStarting, () => _ready && order == _bodyOrders);
        if (!isFree && _ready && order == _bodyOrders) Note = "The tool is still busy with something else: try again in a moment";
        return isFree;
    }

    /// <returns>False: it is not wanted any more, or it was busy all the time.</returns>
    public static async Task<bool> WaitUntilFree(Func<bool> isBusy, Func<bool> isWanted, double seconds = LongestWait)
    {
        for (var since = DateTime.Now; isWanted(); await Task.Delay(50))
        {
            if (!isBusy()) return true;
            if ((DateTime.Now - since).TotalSeconds > seconds) return false;
        }

        return false;
    }

    /// <summary>The hero is himself again; the creature goes.</summary>
    public async Task TurnBack(string text = "", bool falls = false)
    {
        if (_self == 0) return;
        if (_isDriving && !falls) SlowDown();
        var (who, wasDriving, me) = (_self, _isDriving, _player.GetPlayerIns());
        (_self, _selfOrder, _isDriving) = (0, null, false);
        if (wasDriving) _lastSelf = (who, falls, DateTime.Now.AddSeconds(LooksAfterSeconds));
        Camera?.Sees(null);
        if (falls && wasDriving) PayForFall();
        ForgetStrength();
        TellBody();
        if (text != "") Say(text);
        await Task.Run(() =>
        {
            if (wasDriving) Bodies?.End(me);
            if (wasDriving) _creatures.GiveGround(me, who, falls);
            if (!falls) _creatures.Remove(who); // the fallen one lies there for a while, as every one of the tool's
        });
    }

    public void TurnBackNow()
    {
        _selfAgain = null;
        NoChanges();
        if (_self == 0) Note = "You are yourself";
        else _ = TurnBack("You are yourself again");
    }

    /// <summary>Whose attacks the player's buttons make now; 0: his own.</summary>
    public Action<nint>? Plays { get; init; }

    private void TellBody()
    {
        Plays?.Invoke(_isDriving ? _self : 0);
        MovesText = _isDriving ? MovesText : "";
        ShowKeys();
        foreach (var name in new[] { nameof(IsChanged), nameof(IsDriving), nameof(BodyText), nameof(MovesText), nameof(PageText), nameof(BodyHealth) }) OnPropertyChanged(name);
    }

    /// <summary>Another map: the creature is gone, and the hero is a new one.</summary>
    private void ForgetBody()
    {
        if (_self != 0 && StaysChanged && _selfOrder != null) (_selfAgain, _becomeAt) = (_selfOrder, DateTime.Now.AddSeconds(AgainAfter));
        (_self, _selfOrder, _isDriving, _isStarting) = (0, null, false, false);
        Bodies?.Forget();
        Camera?.Sees(null);
        ForgetStrength();
        TellBody();
    }

    #region Every tick

    private void WatchBody()
    {
        if (_self == 0)
        {
            // where he stands is settled a few frames after he is himself again, and his creature may just have been caught: once is not enough
            if (DateTime.Now < _lastSelf.Until && !_givingGround && _player.GetPlayerIns() is var late and not 0) _ = Aside(() => _creatures.GiveGround(late, _lastSelf.Body, _lastSelf.HasDied), on => _givingGround = on);

            if (Bodies is { } hidden && !_isStarting && !_busy && DateTime.Now >= _unseenAgain && _player.GetPlayerIns() is var hero and not 0 && hidden.IsLeftUnseen(hero))
            {
                _unseenAgain = DateTime.Now.AddSeconds(1);
                _ = Task.Run(() => hidden.Show(hero));
            }

            if (_selfAgain is { } again && StaysChanged && DateTime.Now >= _becomeAt && !_busy && _player.GetCurrentHp() > 0)
            {
                _becomeAt = DateTime.Now.AddSeconds(AgainAfter);
                _ = BecomeAgain(again.Who);
            }

            return;
        }

        // only what this game leads follows the pad; another player's game may take the lead of anybody near him
        if (Bodies is { } b && b.HasLostLead() && DateTime.Now >= _leadAgain)
        {
            var who = _self;
            _leadAgain = DateTime.Now.AddSeconds(LeadAgainSeconds);
            _ = Task.Run(() => _creatures.Reclaim(who));
        }

        var me = _player.GetPlayerIns();
        if (!_isDriving)
        {
            if (!_creatures.All().Contains(_self) || (DateTime.Now - _selfSince).TotalSeconds > MostChanging) _ = TurnBack("It could not come");
            else if (_creatures.IsStanding(_self) && !_isStarting) _ = Drive(me, _self, _selfOrder!);
            return;
        }

        if (!_creatures.All().Contains(_self)) // the game has taken it away: what lies there now is somebody else's
        {
            if (StaysChanged) (_selfAgain, _becomeAt) = (_selfOrder, DateTime.Now.AddSeconds(AgainAfter));
            _ = TurnBack("Your creature is gone: you are yourself again", true);
            return;
        }

        var hp = _characters.GetCurrentHp(_self);
        _hasSelfLived |= hp > 0;
        if (hp <= 0 && _hasSelfLived)
        {
            var name = ShortName(_selfOrder!.Who);
            if (StaysChanged) (_selfAgain, _becomeAt) = (_selfOrder, DateTime.Now.AddSeconds(AgainAfter));
            _ = TurnBack($"{name} has fallen: you are yourself again", true);
            return;
        }

        if (_player.GetCurrentHp() <= 0)
        {
            _ = TurnBack("Your hero has fallen: you are yourself again");
            return;
        }

        if (!Bodies!.Keep(me))
        {
            _ = TurnBack("The game has ended the change: you are yourself again");
            return;
        }

        if (Bodies.IsSeen(me) && DateTime.Now >= _unseenAgain)
        {
            _unseenAgain = DateTime.Now.AddSeconds(1);
            _ = Task.Run(() => Bodies.Hide(me));
        }

        if (!_takingAlong && Bodies.IsOnOldMap(me)) _ = Aside(() => Bodies.TakeAlong(me), on => _takingAlong = on); // else the others see him stand where he turned
        MoveCamera();
        WatchStrength();
        WatchMoves();
    }

    /// <summary>In a leap the point that the camera follows stays on the ground, and a long body needs more room in one move than in another.</summary>
    private void MoveCamera()
    {
        if (_framing == null || Camera == null) return;
        var now = DateTime.Now;
        var since = (now - _seenAt).TotalSeconds;
        var (animation, time) = Bodies!.MoveOf(_self);
        // between two frames the list of what runs may be empty: then the move has gone on since the last look
        _seenMove = (animation, time ?? (animation == _seenMove.Animation ? _seenMove.Time + (float)since : 0));
        _seenAt = now;
        Camera.Sees(_framing.Look(Bodies.SetOf(_self), animation, _seenMove.Time, since));
    }

    private async Task BecomeAgain(CreatureInfo who)
    {
        if (await Become(who)) _selfAgain = null;
    }

    private async Task Drive(nint me, nint body, CreatureOrder order)
    {
        _isStarting = true;
        try
        {
            BodyFrames.Body? pictures = null;
            var began = await Task.Run(() =>
            {
                pictures = BodyFrames.Current.Of(order.Who.Model); // the first time the file has to be opened
                return Bodies!.Begin(me, body);
            });
            if (_self != body) // meanwhile he has turned back: nobody else has let the hero go
            {
                if (began && _player.GetPlayerIns() == me) await Task.Run(() => Bodies!.End(me));
                return;
            }

            if (!began)
            {
                await TurnBack($"{order.Who.Name}: {Bodies!.LastError}");
                return;
            }

            (_strings, _steps, _there, _isDriving, _set, _movePage, MovesText) = ([], [], [], true, 0, 0, ""); // nothing of the last one
            _toShow.Clear();
            (_heldSince, _speedBefore) = (null, null);
            _framing = new Framing(pictures, order.Size, (order.Who.Height, order.Who.Radius));
            (_seenMove, _seenAt) = ((-1, 0), DateTime.Now);
            Camera?.Sees(_framing.Home(Bodies!.SetOf(body)));
            ForgetStrength();
            await ReadMoves(body, order.Who);
            if (_self != body) return;
            Say($"You are {ShortName(order.Who)}");
            TellBody();
        }
        finally
        {
            _isStarting = false;
        }
    }

    #endregion

    #region By itself

    private bool _staysChanged;
    /// <summary>After a fall and after a loading screen the player becomes the same creature again.</summary>
    public bool StaysChanged { get => _staysChanged; set { if (SetProperty(ref _staysChanged, value) && !value) _selfAgain = null; } }

    private bool _isShapeshifter;
    /// <summary>Again and again another creature.</summary>
    public bool IsShapeshifter
    {
        get => _isShapeshifter;
        set
        {
            if (!Allowed(value, "Shapeshifter") || !SetProperty(ref _isShapeshifter, value)) return;
            _changeAt = DateTime.Now.AddSeconds(2);
        }
    }

    private int _changeEvery = 45;
    public int ChangeEvery { get => _changeEvery; set => SetProperty(ref _changeEvery, Math.Clamp(value, 10, 600)); }

    private bool _isSoulThief;
    /// <summary>Whoever falls beside the player gives him his shape.</summary>
    public bool IsSoulThief { get => _isSoulThief; set { if (Allowed(value, "Soul Thief")) SetProperty(ref _isSoulThief, value); } }

    private bool _becomesKilled, _becomesBosses;
    /// <summary>The player becomes every enemy that he kills, also a weaker one.</summary>
    public bool BecomesKilled { get => _becomesKilled; set { if (Allowed(value, "Become Whoever You Kill")) SetProperty(ref _becomesKilled, value); } }

    /// <summary>The player becomes every boss with a health bar that falls, whoever brought it down.</summary>
    public bool BecomesBosses { get => _becomesBosses; set { if (Allowed(value, "Become Every Beaten Boss")) SetProperty(ref _becomesBosses, value); } }

    /// <summary>Something here has to know who falls.</summary>
    private bool TakesShapes => IsSoulThief || BecomesKilled || BecomesBosses;

    /// <summary>Nothing turns the player into somebody else by itself any more.</summary>
    private void NoChanges() => (IsShapeshifter, IsSoulThief, BecomesKilled, BecomesBosses) = (false, false, false, false);

    private const float ThiefReach = 14, KillReach = 45;

    /// <summary>One of the enemies has fallen.</summary>
    public void SomebodyFell(EnemyWatch.Foe foe)
    {
        if (!TakesShapes || !_ready || foe.Who == _self || foe.Who == _lastSelf.Body && DateTime.Now < _lastSelf.Until) return; // his own creature is nobody he has killed
        var isWanted = BecomesBosses && foe.HasBar || BecomesKilled && foe.Distance <= KillReach && !foe.IsAnothers;
        if (!isWanted && !(IsSoulThief && foe.Distance <= ThiefReach && !_busy && !_isStarting)) return;
        if (KindOf(foe) is not { } who) return;
        if (!CanBe(who) || _creatures.IsRisky(who))
        {
            if (isWanted) Say($"Nobody can become {ShortName(who)}");
            return;
        }

        if (!isWanted && _self != 0 && _selfOrder!.Who.Hp > who.Hp) return; // the thief does not give up a dragon for a rat
        if (isWanted && _self != 0 && _selfOrder!.Who.Npc == who.Npc) return; // he is one already
        TakesShape(who);
    }

    /// <summary>While somebody is still coming the newest one waits for its turn (<see cref="MayBecome"/>).</summary>
    internal Action<CreatureInfo> TakesShape { get => field ?? (who => _ = Become(who)); set; }

    public CreatureInfo? KindOf(EnemyWatch.Foe foe) => _all.FirstOrDefault(c => c.Npc == foe.Npc) ?? _all.Where(c => c.Model == foe.Model && foe.Model > 0).MinBy(c => Math.Abs((long)c.Npc - foe.Npc));

    private void TickBodyIdeas()
    {
        if (!IsShapeshifter || DateTime.Now < _changeAt || _busy || _isStarting) return;
        _changeAt = DateTime.Now.AddSeconds(ChangeEvery);
        BecomeRandom();
    }

    #endregion
}
