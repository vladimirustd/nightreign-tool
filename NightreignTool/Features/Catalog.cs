using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Input;
using NightreignTool.Enums;
using NightreignTool.Services;
using NightreignTool.Utilities;
using NightreignTool.ViewModels;

namespace NightreignTool.Features;

/// <summary>Every function of the tool, by tab and group. A tab that shows a function binds to the same view model property that
/// is wrapped here, so both always agree.</summary>
public sealed partial class Catalog
{
    private readonly List<Feature> _all = [];
    private readonly HotkeyManager _hotkeys;
    private readonly PartyService _party;
    private readonly EffectsViewModel _effects;
    private readonly CreaturesViewModel _creatures;
    private string _tab = "", _group = "";

    public IReadOnlyList<Feature> All => _all;
    public IReadOnlyDictionary<string, Feature> ById { get; private set; }

    /// <summary>What is on now.</summary>
    public IEnumerable<Feature> Active => _all.Where(f => f is Toggle { On: true, IsOption: false } or Choice { IsSwitch: true, Index: > 0 });

    /// <summary>A switch changed or a value was set, from wherever.</summary>
    public event Action? StateChanged;

    public Catalog(HotkeyManager hotkeys, PartyService party, PlayerViewModel p, EnemyViewModel e, TargetViewModel t, UtilityViewModel u, EventViewModel v,
        AdvancedViewModel a, RunViewModel run, ItemsViewModel items, EffectsViewModel effects, RulesViewModel rules, CreaturesViewModel creatures, RelicsViewModel relics, SettingsViewModel settings,
        PlayViewModel play, OverlayViewModel overlay, HelpViewModel help)
    {
        _hotkeys = hotkeys;
        _party = party;
        _effects = effects;
        _creatures = creatures;
        Player(p, run, u);
        Items(items);
        Relics(relics, u);
        Effects(effects);
        Travel(run, u, v, help);
        Enemies(e, run, creatures);
        Creatures(creatures);
        Bosses(e, creatures);
        Fun(play, creatures);
        Target(t);
        Rules(rules);
        Camera(u, help);
        Utility(u, v, help);
        Advanced(a, v);
        Overlay(overlay, help);
        AtHand(help);
        In("Settings", "Tool");
        T("set.top", "Always On Top", settings, nameof(settings.IsAlwaysOnTopEnabled), "The tool's window stays above the game");
        ById = _all.ToDictionary(f => f.Id);
        SayWhatIsShown();
        ShareLines();
        Fit(GameData.Pack.Current.Data);
        ById = _all.ToDictionary(f => f.Id);
    }

    #region The list

    private void Player(PlayerViewModel p, RunViewModel run, UtilityViewModel u)
    {
        In("Player", "Health and focus");
        T("p.lockhp", "Lock HP", p, nameof(p.IsHpLocked), "HP stays at what it is now", "freeze health");
        T("p.autoheal", "Auto Heal", run, nameof(run.IsAutoHealEnabled), "Heals you to full as soon as HP falls below the chosen share", "health safety emergency",
            [N("p.autoheal.at", "below %", run, nameof(run.AutoHealBelow), 5, 95, 5)]);
        T("p.regenhp", "HP Regen", p, nameof(p.IsHotEnabled), "3.3 % of max HP, about 16 times a second", "heal over time");
        T("p.regenfp", "FP Regen", p, nameof(p.IsFpRegenEnabled), "3.3 % of max FP, about 16 times a second", "focus mana");
        H("p.maxhp", "Max HP", HotkeyActions.SetMaxHp, "Heals you to full", "heal full health");
        H("p.rfbs", "RFBS", HotkeyActions.SetRfbs, "Sets HP low enough for effects that work at low HP", "red feather low health");
        H("p.customhp", "Set Custom HP", HotkeyActions.PlayerSetCustomHp, "The number or percentage typed beside it on the Player page");
        H("p.maxfp", "Max FP", HotkeyActions.SetMaxFp, "Fills your focus", "focus full");
        H("p.emptyfp", "Empty FP", HotkeyActions.EmptyFp, "Takes all your focus");
        H("p.customfp", "Set Custom FP", HotkeyActions.PlayerSetCustomFp, "The number or percentage typed beside it on the Player page");

        In("Player", "Survival");
        T("p.nodeath", "No Death", p, nameof(p.IsNoDeathEnabled), "HP can fall to 1, but you do not die", "immortal god mode");
        T("p.nodamage", "No Damage", p, nameof(p.IsNoDamageEnabled), "Hits land but take no HP", "invincible god mode");
        T("p.nohit", "No Hit", p, nameof(p.IsNoHitEnabled), "Attacks pass through you", "untouchable ghost");
        T("p.nobuildup", "No Status Build-up", run, nameof(run.IsNoBuildupEnabled), "Poison, rot, bleed, frost, sleep, madness and death blight never fill up", "immune resistance");
        T("p.poise", "Infinite Poise", p, nameof(p.IsInfinitePoiseEnabled), "Nothing staggers you", "stagger hyper armor");
        T("p.runeloss", "No Rune Loss on Death", p, nameof(p.IsNoRuneLossEnabled), "Runes and level stay after a death");
        T("p.silent", "Silent", p, nameof(p.IsSilentEnabled), "Enemies do not hear you", "stealth");
        T("p.hidden", "Hidden", p, nameof(p.IsHiddenEnabled), "Enemies do not see you", "stealth invisible");

        In("Player", "Never runs out");
        T("p.stamina", "Infinite Stamina", p, nameof(p.IsInfiniteStaminaEnabled), "Running, dodging and blows cost no stamina");
        T("p.fp", "Infinite FP", p, nameof(p.IsInfiniteFpEnabled), "Spells and skills cost no focus", "focus mana");
        T("p.goods", "Infinite Consumables", p, nameof(p.IsInfiniteConsumablesEnabled), "Items and flasks are not used up", "goods flask");
        T("p.skill", "No Skill Cooldown", p, nameof(p.IsNoSkillCooldownEnabled), "The character skill is ready at once");
        T("p.ultimate", "No Ultimate Cooldown", p, nameof(p.IsNoUltimateCooldownEnabled), "The ultimate art is always charged", "ultimate art gauge");

        In("Player", "Damage");
        T("p.oneshot", "One Shot", p, nameof(p.IsOneShotEnabled), "Your hits kill", "one hit kill");
        T("p.damage", "Damage Multiplier", p, nameof(p.IsDamageMultiplierEnabled), "Scales the damage you deal (out) and take (in): 1 is normal, 2 double, 0.5 half. What your summons deal counts as yours", "",
            [N("p.damage.out", "out", p, nameof(p.OutgoingDamageMultiplier), 0, 100, 0.5, 2), N("p.damage.in", "in", p, nameof(p.IncomingDamageMultiplier), 0, 100, 0.5, 2)]);
        T("p.poisedamage", "Poise Multiplier", p, nameof(p.IsPoiseDamageMultiplierEnabled), "Scales the poise damage you deal (out) and take (in)", "stance stagger damage",
            [N("p.poisedamage.out", "out", p, nameof(p.OutgoingPoiseDamageMultiplier), 0, 100, 0.5, 2), N("p.poisedamage.in", "in", p, nameof(p.IncomingPoiseDamageMultiplier), 0, 100, 0.5, 2)]);

        In("Player", "Level and attributes");
        H("p.levelup", "Level Up", HotkeyActions.PlayerLevelUp, "One level, without runes");
        H("p.level1", "Level 1", HotkeyActions.Level1, "Back to the first level");
        H("p.level15", "Level 15", HotkeyActions.MaxLevel, "The highest level", "max");

        In("Player", "Nightfarer");
        H("p.hero", "Change Hero", HotkeyActions.ChangeHero, "To the hero and garb chosen on the Player page. Teammates see the new garb and weapons", "nightfarer character");
        A("p.randomhero", "Random Hero", p.ChangeToRandomHero, "Another Nightfarer in one of their garbs, by the dice", "dice roulette chaos character garb");

        In("Player", "Runes and flasks");
        H("p.currency", "Give Currency", HotkeyActions.GiveCurrency, "The kind and amount chosen on the Player page", "runes murk sigils money");
        A("r.flaskup", "Flask +1", () => run.ChangeFlasks(1), "One more flask charge, up to 14", "estus crimson tears increase");
        A("r.flaskdown", "Flask -1", () => run.ChangeFlasks(-1), "One flask charge less", "estus challenge");

        In("Player", "Moving");
        N("p.speed", "Player Speed", p, nameof(p.PlayerSpeed), 0, 10, 0.25, 2, 1, "x", "fast slow", hint: "How fast you walk, run and strike; 1 is normal");
        H("p.speedtoggle", "Toggle Player Speed", HotkeyActions.TogglePlayerSpeed, "Between normal and the last other speed");
        H("p.speedup", "Player Speed +0.25", HotkeyActions.IncreasePlayerSpeed, "");
        H("p.speeddown", "Player Speed -0.25", HotkeyActions.DecreasePlayerSpeed, "");
        T("p.speedkept", "Remember the Speed", p, nameof(p.IsRememberSpeedEnabled), "The speed is there again at the next start of the tool", isOption: true);
        T("u.noclip", "No Clip", u, nameof(u.IsNoClipEnabled), "Fly through everything, and do not die meanwhile; up and down with Ctrl and Space or L2 and R2", "fly ghost wall",
            [N("u.noclip.speed", "speed", u, nameof(u.NoClipSpeed), 0.5, 20, 0.5, 2)]);
        H("u.ncup", "No Clip Speed +0.5", HotkeyActions.IncreaseNoClipSpeed, "");
        H("u.ncdown", "No Clip Speed -0.5", HotkeyActions.DecreaseNoClipSpeed, "");
        T("u.nckb", "No Clip Without Ctrl and Space", u, nameof(u.IsNoClipKeyboardDisableEnabled), "Leaves Ctrl and Space to the game", isOption: true);
        H("p.save1", "Save Position 1", HotkeyActions.SavePos1, "Remembers where you stand");
        H("p.load1", "Restore Position 1", HotkeyActions.RestorePos1, "Puts you back there", "teleport");
        H("p.save2", "Save Position 2", HotkeyActions.SavePos2, "Remembers where you stand");
        H("p.load2", "Restore Position 2", HotkeyActions.RestorePos2, "Puts you back there", "teleport");
        T("p.posstate", "Position With HP And Stamina", p, nameof(p.IsStateIncluded), "Saving a position also remembers HP, FP and stamina");

        In("Player", "At the start of an expedition");
        T("r.startlevel", "Start at Level", run, nameof(run.IsStartLevelEnabled), "Raises you to this level when an expedition begins", "expedition begin", [N("r.startlevel.x", "", run, nameof(run.StartLevel), 1, 15, 1)]);
        T("r.startrunes", "Start With Runes", run, nameof(run.IsStartRunesEnabled), "Gives you runes when an expedition begins", "expedition begin money", [N("r.startrunes.x", "", run, nameof(run.StartRunes), 0, 9999999, 5000)]);
        T("r.startflasks", "Start With Flasks", run, nameof(run.IsStartFlasksEnabled), "Sets your flask charges when an expedition begins", "expedition begin estus", [N("r.startflasks.x", "", run, nameof(run.StartFlasks), 0, 14, 1)]);
    }

    private void Travel(RunViewModel r, UtilityViewModel u, EventViewModel v, HelpViewModel h)
    {
        In("Map", "Ring and time");
        T("r.freeze", "Freeze the Ring", r, nameof(r.IsRingFrozen), "The expedition's clock stands still: the ring neither closes nor does the night come. Each player's game runs its own clock", "circle night timer stop", null, Reach.Run);
        N("r.speed", "Ring Speed", r, nameof(r.RingSpeed), 0, 20, 0.5, 2, 1, "x", "circle night timer fast slow", Reach.Run, hint: "How fast the expedition's clock runs; 0 stops it");
        T("u.rain", "Stop Waves", u, nameof(u.IsRainToggleEnabled), "The night's rain sends no more waves", "rain damage weather", null, Reach.Run);

        In("Map", "Go somewhere");
        A("r.toring", "Go to the Ring's Center", () => r.GoToRing(), "Moves you to where the ring closes", "warp teleport circle");
        A("r.toplayer", "Go to the Nearest Player", () => r.GoToPlayer(), "Moves you beside another player of the run", "warp teleport friend ally");
        A("q.fell", "Back to Where You Fell", h.BackToFall, "To the place of your last fall in this expedition, where your runes lie", "death corpse runes teleport");
        A("q.near", "Go to the Nearest Place", h.GoToNearest, "Of the kind chosen below; once more takes you to the next one", "teleport warp church evergaol");
        C("q.near.kind", "Kind of place", h, nameof(h.NearKind), OverlayViewModel.GuideKinds, "Where Go to the Nearest Place takes you", "church evergaol merchant");
        H("v.roundtable", "Warp to Roundtable", HotkeyActions.WarpToRoundtable, "Leaves for the Roundtable Hold", "hold hub teleport");
        H("v.shelter", "Warp to Spirit Shelter", HotkeyActions.WarpToSpiritShelter, "To the shelter between the second day and the Nightlord", "teleport");
    }

    private void Enemies(EnemyViewModel e, RunViewModel r, CreaturesViewModel c)
    {
        In("Enemies", "All enemies");
        var run = Reach.Run;
        T("e.nodeath", "All No Death", e, nameof(e.IsNoDeathEnabled), "Enemies cannot fall", "enemies", null, run);
        T("e.nodamage", "All No Damage", e, nameof(e.IsNoDamageEnabled), "Hits take no health from enemies", "enemies invincible", null, run);
        T("e.nohit", "All No Hit", e, nameof(e.IsNoHitEnabled), "Attacks pass through enemies", "enemies", null, run);
        T("e.noattack", "All No Attack", e, nameof(e.IsNoAttackEnabled), "Enemies never attack", "peaceful", null, run);
        T("e.nomove", "All No Move", e, nameof(e.IsNoMoveEnabled), "Enemies stand still", "freeze", null, run);
        T("e.noai", "All Disable AI", e, nameof(e.IsDisableAiEnabled), "Enemies do nothing at all", "freeze peaceful", null, run);
        A("e.kill", "Kill Nearby Enemies", r.KillNearby, "Every enemy the game has loaded, up to half the map; bosses in the open only within 100 m", "slay clear", run);
        T("e.deload", "Deload All", e, nameof(e.IsDeloadAllEnabled), "Takes every enemy out of the world while it is on", "remove", null, run);

        In("Enemies", "Show");
        T("e.view", "Targeting View", e, nameof(e.IsTargetingViewEnabled), "Draws what enemies see and hear");
        T("e.viewnear", "Reduced Targeting View", e, nameof(e.IsDrawReducedTargetViewEnabled), "Only the views near you", "",
            [N("e.viewnear.distance", "m", e, nameof(e.ReducedTargetViewDistance), 10, 500, 10)]);
        T("e.route", "Draw Navigation Route", e, nameof(e.IsDrawNavigationRouteEnabled), "Draws where enemies mean to go", "path");

        In("Enemies", "Whose side they are on");
        T("c.allies", "Enemies on Your Side", c, nameof(c.AreAllies), "The enemies near you fight for you and your team", "friendly charm team", null, run);
        T("c.war", "Civil War", c, nameof(c.IsCivilWar), "The enemies near you fight each other, and all of you", "chaos infighting team", null, run);
        A("c.turn", "Target Changes Sides", c.TurnTarget, "The one you lock on to fights for you, or against you again", "charm ally betray", run);

        In("Enemies", "Sizes");
        N("c.enemysize", "Enemy Size", c, nameof(c.EnemySize), 0.1, 5, 0.25, 2, 1, "x", "giant tiny big small scale", run, hint: "On your screen only; 1 is normal");
        N("c.mysize", "My Size", c, nameof(c.MySize), 0.1, 5, 0.25, 2, 1, "x", "giant tiny big small scale", hint: "On your screen only; 1 is normal");
    }

    private void Bosses(EnemyViewModel e, CreaturesViewModel c)
    {
        const Reach run = Reach.Run;
        In("Bosses", BossReplacer);
        C("k.field", "Field bosses", c, nameof(c.FieldBosses), CreaturesViewModel.BossChoices, "Bosses in the open. The new one stands in for the old one and everybody fights it; when it falls, the run pays as if the old one had fallen", "replace swap randomizer", run);
        C("k.gaol", "Evergaol prisoners", c, nameof(c.GaolBosses), CreaturesViewModel.BossChoices, "Who comes when a seal is opened", "replace swap randomizer jail", run);
        C("k.night", "Night bosses", c, nameof(c.NightBosses), CreaturesViewModel.BossChoices, "Who waits at the end of the first and the second day", "replace swap randomizer", run);
        C("k.lord", "Nightlord", c, nameof(c.LordBosses), CreaturesViewModel.BossChoices, "Who waits at the end of the expedition", "replace swap randomizer final boss", run);
        C("k.place", "Camps, forts, ruins", c, nameof(c.PlaceBosses), CreaturesViewModel.BossChoices, "Those who hold a place: forts, ruins, churches, camps, basements", "replace swap randomizer castle", run);
        T("k.twin", "Double Bosses", c, nameof(c.HaveBossesTwins), "Every boss that is not replaced brings a second one like itself; only the first one opens the door and pays", "twin two pair hard", null, run);
        A("k.all", "All of Them, or None", c.EveryBoss, "Any other boss in every one of these places; once more: all as they were", "boss randomizer replace everything", run);
        T("k.fair", "About as Strong as the Old One", c, nameof(c.AreBossesFair), "The new boss gets about the health of the one it stands in for; off: the strength set on this page", "scaling difficulty balance", isOption: true);
        T("k.once", "No Boss Twice in a Session", c, nameof(c.IsNoBossTwice), "Nobody who has already stood in comes again", "unique", isOption: true);

        In("Bosses", "What they leave");
        T("c.loot", "Bosses Leave a Weapon", c, nameof(c.DoBossesPay), "A boss you bring against you leaves a rare or legendary weapon when it falls, for everybody to take", "loot drop reward treasure");

        In("Bosses", "Phases");
        H("e.gladius", "Gladius: Split or Join", HotkeyActions.GladiusTogglePhase, "", "tricephalos phase", run);
        T("e.gladiuslock", "Gladius: Lock Phase", e, nameof(e.IsGladiusPhaseLockEnabled), "", "tricephalos", null, run);
        H("e.edgladius", "Everdark Gladius: Converge or Split", HotkeyActions.EverdarkTogglePhase, "", "tricephalos phase", run);
        T("e.edgladiuslock", "Everdark Gladius: Lock Phase", e, nameof(e.IsEverdarkGladiusPhaseLockEnabled), "", "tricephalos", null, run);
        H("e.lionlightning", "Dancing Lion: Lightning", HotkeyActions.LionLightning, "", "divine beast phase", run);
        H("e.lionfrost", "Dancing Lion: Frost", HotkeyActions.LionFrost, "", "divine beast phase", run);
        H("e.lionwind", "Dancing Lion: Wind", HotkeyActions.LionWind, "", "divine beast phase", run);
        T("e.lionlock", "Dancing Lion: Lock Phase", e, nameof(e.IsLionPhaseLockEnabled), "", "divine beast", null, run);
    }

    private void Target(TargetViewModel t)
    {
        In("Target", "Target");
        var run = Reach.Run;
        T("t.on", "Target Options", t, nameof(t.IsTargetOptionsEnabled), "Follows the enemy you lock on to; the other target functions need it", "lock on enable", null, run);
        H("t.kill", "Kill Target", HotkeyActions.KillTarget, "It falls at once", "slay", run);
        H("t.maxhp", "Target Max HP", HotkeyActions.SetTargetMaxHp, "Heals it to full", "heal", run);
        H("t.customhp", "Target Custom HP", HotkeyActions.SetTargetCustomHp, "The number typed beside it on the Target page", "", run);
        T("t.freezehp", "Freeze Target HP", t, nameof(t.IsFreezeHealthEnabled), "Its health stays at what it is now", "", null, run, by: HotkeyActions.FreezeTargetHp);

        In("Target", "What it does");
        T("t.noai", "Disable Target AI", t, nameof(t.IsFreezeAiEnabled), "It does nothing at all", "freeze", null, run, by: HotkeyActions.DisableTargetAi);
        T("t.others", "Disable All AI But Target", t, nameof(t.IsDisableAllExceptTargetEnabled), "Only your target fights", "duel", null, run, by: HotkeyActions.DisableAllExceptTargetAi);
        T("t.nomove", "Target No Move", t, nameof(t.IsNoMoveEnabled), "It stays where it is", "", null, run, by: HotkeyActions.TargetNoMove);
        T("t.noattack", "Target No Attack", t, nameof(t.IsNoAttackEnabled), "It never attacks", "", null, run, by: HotkeyActions.TargetNoAttack);
        T("t.nostagger", "Target No Stagger", t, nameof(t.IsNoStaggerEnabled), "Its stance never breaks", "poise", null, run, by: HotkeyActions.TargetNoStagger);
        N("t.speed", "Target Speed", t, nameof(t.TargetSpeed), 0, 10, 0.25, 2, double.NaN, "x", "fast slow", run, hint: "How fast it moves and strikes; 1 is normal");
        H("t.speedtoggle", "Toggle Target Speed", HotkeyActions.ToggleTargetSpeed, "Between normal and the last other speed", "", run);
        H("t.speedup", "Target Speed +0.25", HotkeyActions.IncreaseTargetSpeed, "", "", run);
        H("t.speeddown", "Target Speed -0.25", HotkeyActions.DecreaseTargetSpeed, "", "", run);
        H("t.reset", "Reset Target Position", HotkeyActions.ResetTargetPosition, "Puts it back where it was first seen", "", run);

        In("Target", "Moves");
        T("t.repeat", "Repeat Act", t, nameof(t.IsRepeatActEnabled), "The target repeats its last move", "attack", null, run, by: HotkeyActions.TargetRepeatAct);
        N("t.act", "Force Act", t, nameof(t.ForceAct), 0, 255, 1, 0, double.NaN, "", "attack move loop", run, hint: "The number of a move that it makes again and again; 0: its own choice");
        H("t.actup", "Force Act +1", HotkeyActions.IncrementForceAct, "", "attack move", run);
        H("t.actdown", "Force Act -1", HotkeyActions.DecrementForceAct, "", "attack move", run);
        H("t.act0", "Force Act 0", HotkeyActions.SetForceActToZero, "Back to its own choice of moves", "attack move", run);
        H("t.acts", "Force Act Sequence", HotkeyActions.ForceActSequence, "The acts typed on the Target page, with spaces between them, 10 at most. Best on a hotkey, pressed as another move ends", "attack move", run);
        H("t.anim", "Play Animation", HotkeyActions.PlayAnimation, "The animation typed on the Target page. Not every one can be forced", "", run);

        In("Target", "Windows");
        T("t.popout", "Pop Out Resistances", t, nameof(t.IsResistancesWindowOpen), "A small window over the game with the target's HP, poise and resistances", "overlay boss health bar", isOption: true, by: HotkeyActions.PopoutResistances);
        T("t.attack", "Attack Info", t, nameof(t.IsShowAttackInfoEnabled), "Damage numbers of every hit", "log meter", isOption: true, by: HotkeyActions.ShowAttackInfo);
        T("t.defense", "Defenses", t, nameof(t.IsShowDefensesEnabled), "What it is weak to and what it resists", "weakness", isOption: true, by: HotkeyActions.ShowDefenses);
        T("t.effects", "Special Effects", t, nameof(t.IsShowSpEffectEnabled), "What works on it now", "buffs", isOption: true, by: HotkeyActions.ShowTargetSpEffects);
        T("t.ai", "Target AI Window", t, nameof(t.IsShowAiInfoEnabled), "What its mind is about", isOption: true, by: HotkeyActions.AiInfo);

        In("Target", "Draw in the game");
        T("t.view", "Target Targeting View", t, nameof(t.IsTargetingViewEnabled), "What it sees and hears", isOption: true, by: HotkeyActions.TargetTargetingView);
        T("t.crit", "Draw Stance Crit", t, nameof(t.IsDrawCritViewEnabled), "Where a critical hit works when its stance is broken", isOption: true, by: HotkeyActions.DrawStance);
        T("t.backstab", "Draw Backstab", t, nameof(t.IsDrawBackstabViewEnabled), "Where a backstab works", isOption: true, by: HotkeyActions.DrawBackstab);
        T("t.nav", "Draw Target Navigation", t, nameof(t.IsDrawNavigationPathEnabled), "Where it means to go", isOption: true, by: HotkeyActions.DrawTargetNav);
        T("t.skeleton", "Draw Target Skeleton", t, nameof(t.IsDrawSkeletonEnabled), "Its bones", isOption: true, by: HotkeyActions.DrawSkeleton);

        In("Target", "Bars");
        H("t.resist", "Show All Resistances", HotkeyActions.ShowAllResistances, "Every bar on the Target page and in the small window", "poise bleed frost");
        T("t.showpoise", "Show Poise", t, nameof(t.ShowPoise), "", isOption: true, by: HotkeyActions.TogglePoise);
        T("t.showsleep", "Show Sleep", t, nameof(t.ShowSleep), "", isOption: true, by: HotkeyActions.ToggleSleep);
        T("t.showpoison", "Show Poison", t, nameof(t.ShowPoison), "", isOption: true, by: HotkeyActions.TogglePoison);
        T("t.showrot", "Show Rot", t, nameof(t.ShowRot), "", isOption: true, by: HotkeyActions.ToggleRot);
        T("t.showfrost", "Show Frost", t, nameof(t.ShowFrost), "", isOption: true, by: HotkeyActions.ToggleFrost);
        T("t.showbleed", "Show Bleed", t, nameof(t.ShowBleed), "", isOption: true, by: HotkeyActions.ToggleBleed);
        T("t.showmadness", "Show Madness", t, nameof(t.ShowMadness), "", isOption: true, by: HotkeyActions.ToggleMadness);
        T("t.showblight", "Show Death Blight", t, nameof(t.ShowDeathBlight), "", isOption: true, by: HotkeyActions.ToggleDeathblight);
    }

    private void Camera(UtilityViewModel u, HelpViewModel h)
    {
        In("Camera", "Where you look from");
        C("m.view", "View", h, nameof(h.View), HelpViewModel.Views, "Where you look from, on your screen only", "first person above fisheye zoom far", isSwitch: true);
        N("m.distance", "Distance", h, nameof(h.CameraDistance), 0.2, 6, 0.1, 2, 1, "x", "camera far near zoom", hint: "How far the camera stands from you");
        N("m.angle", "Field of View", h, nameof(h.FieldOfView), 0.4, 2.2, 0.05, 2, 1, "x", "fov wide angle zoom", hint: "How much of the world you see at once");

        In("Camera", "Free camera");
        T("u.freecam", "Free Cam", u, nameof(u.IsFreeCamEnabled), "The camera flies on its own. Keyboard: arrow keys move, Page Up and Page Down rise and sink, numpad 4, 6, 8 and 5 look around, numpad 2 changes the speed", "camera photo");
        H("u.freecammove", "Move While Free Cam", HotkeyActions.ToggleFreeCamPlayerMovement, "Your hero walks while the camera flies, or stands still again");
        H("u.camtoplayer", "Move Free Cam to Player", HotkeyActions.MoveCamToPlayer, "The camera comes back to you");
        H("u.playertocam", "Move Player to Free Cam", HotkeyActions.MovePlayerToCam, "You come to where the camera is", "teleport");

        In("Camera", "Hide for a picture");
        T("u.hidemap", "Hide Map", u, nameof(u.IsHideMapEnabled), "The world is not drawn", "geometry");
        T("u.hidechr", "Hide Characters", u, nameof(u.IsHideCharactersEnabled), "Nobody is drawn");
    }

    private void Utility(UtilityViewModel u, EventViewModel v, HelpViewModel h)
    {
        In("Utility", "Speed");
        N("u.speed", "Game Speed", u, nameof(u.GameSpeed), 0, 10, 0.5, 2, 1, "x", "fast slow motion", Reach.Solo, hint: "How fast everything runs; 1 is normal");
        H("u.speedtoggle", "Toggle Game Speed", HotkeyActions.ToggleGameSpeed, "Between normal and the last other speed", "", Reach.Solo);
        H("u.speed7", "Toggle 7x Game Speed", HotkeyActions.ToggleSevenSpeed, "", "fast", Reach.Solo);
        H("u.speedup", "Game Speed +0.5", HotkeyActions.IncreaseGameSpeed, "", "", Reach.Solo);
        H("u.speeddown", "Game Speed -0.5", HotkeyActions.DecreaseGameSpeed, "", "", Reach.Solo);
        T("u.speedkept", "Remember the Game Speed", u, nameof(u.IsRememberSpeedEnabled), "The speed is there again at the next start of the tool", isOption: true);
        T("u.freeze", "Freeze World", u, nameof(u.IsFreezeWorldEnabled), "Stops everything; F6 or triangle goes on by one frame", "pause", null, Reach.Solo);
        N("u.fps", "FPS Cap", u, nameof(u.Fps), 20, 1000, 10, 0, 60, "", "frames limit unlock", hint: "The most frames a second");
        foreach (var (fps, action) in new[] { (20, HotkeyActions.Set20Fps), (30, HotkeyActions.Set30Fps), (60, HotkeyActions.Set60Fps), (90, HotkeyActions.Set90Fps), (120, HotkeyActions.Set120Fps), (180, HotkeyActions.Set180Fps), (240, HotkeyActions.Set240Fps) })
            H($"u.fps{fps}", $"Set {fps} FPS", action, "", "frames limit");
        T("q.quiet", "Save Power Outside the Game", h, nameof(h.IsSavingPower), "30 frames a second while another program is in front, your own cap again when the game is", "fps background alt tab gpu fan");

        In("Utility", "Draw in the game");
        T("u.hitbox", "Draw Hitbox", u, nameof(u.IsDrawHitboxEnabled), "Draws attacks as shapes", "debug");
        T("u.poise", "Poise Bars", u, nameof(u.IsDrawPoiseBarsEnabled), "Poise above every enemy's head", "stagger");
        T("u.sound", "Player Sound", u, nameof(u.IsDrawPlayerSoundEnabled), "Draws how far you are heard");
        T("u.ragdoll", "Ragdolls", u, nameof(u.IsDrawRagdollsEnabled), "Draws the bodies of the fallen as shapes");
        T("u.low", "Draw Low Hit", u, nameof(u.IsDrawLowHitEnabled), "The ground's simple collision");
        T("u.high", "Draw High Hit", u, nameof(u.IsDrawHighHitEnabled), "The ground's detailed collision");
        N("u.colmode", "Collision Colours", u, nameof(u.ColDrawMode), 0, 5, 1, 0, double.NaN, "", "mode draw low high hit", hint: "How Draw Low Hit and Draw High Hit colour the ground");

        In("Utility", "Menus from anywhere");
        H("u.expedition", "Expedition Menu", HotkeyActions.OpenCommenceExpeditionMenu, "Starts an expedition from anywhere", "commence nightlord");
        H("u.relics", "Relic Rites", HotkeyActions.OpenRelicMenu, "Change relics and vessels", "vessel chalice");
        H("u.upgrade", "Upgrade", HotkeyActions.Upgrade, "The smithing table", "smith weapon");
        H("u.legendary", "Legendary Upgrade", HotkeyActions.OpenLegendaryEnhanceShop, "The table for legendary weapons", "smith weapon");
        H("u.duplicate", "Duplicate Item", HotkeyActions.OpenReplicateArmamentMenu, "A second one of a weapon you carry", "replicate copy");
        H("u.jar", "Jar Shop", HotkeyActions.OpenJarShop, "The Small Jar Bazaar", "bazaar murk buy");
        H("u.catalog", "Collector's Catalog", HotkeyActions.OpenCatalogShop, "The Collector's shop", "signboard sigil buy");
        H("u.garb", "Garb Shop", HotkeyActions.OpenGarbShop, "Garbs for your heroes", "outfit skin");
        H("u.sparequip", "Sparring Equipment", HotkeyActions.OpenSparringEquipmentMenu, "Weapons for the training ground", "training");
        H("u.sparset", "Sparring Settings", HotkeyActions.OpenSparringSettingsMenu, "How the training dummy behaves", "training");

        In("Utility", "Shifting earth");
        H("u.mountain", "Mountaintop", HotkeyActions.Mountaintop, "In the Roundtable: the next expeditions have it", "shifting earth");
        H("u.crater", "Crater", HotkeyActions.Crater, "In the Roundtable: the next expeditions have it", "shifting earth");
        H("u.woods", "Rotted Woods", HotkeyActions.RottedWoods, "In the Roundtable: the next expeditions have it", "shifting earth");
        H("u.noklateo", "Noklateo", HotkeyActions.Noklateo, "In the Roundtable: the next expeditions have it", "shifting earth");
        H("u.hollow", "Great Hollow", HotkeyActions.GreatHollow, "In the Roundtable: the next expeditions have it", "shifting earth");
        H("u.pass", "Pass Time", HotkeyActions.PassTime, "In the Roundtable: ends the shifting earth");

        In("Utility", "Weather");
        H("v.weather", "Set Weather", HotkeyActions.SetSelectedWeather, "The weather chosen on the Utility page", "rain fog snow", Reach.Run);

        In("Utility", "Unlock");
        H("v.heroes", "Unlock All Nightfarers", HotkeyActions.UnlockAllHeroes, "Every hero can be chosen", "characters");
        H("v.skins", "Unlock All Skins", HotkeyActions.UnlockAllHeroSkins, "Every garb is yours", "garb outfit");
        H("v.expeditions", "Unlock All Expeditions", HotkeyActions.UnlockAllExpeditions, "Every Nightlord can be chosen", "nightlords");
        H("v.earths", "Unlock All Shifting Earths", HotkeyActions.UnlockAllShiftingEarths, "They can come in your expeditions");
        H("v.gestures", "Unlock All Gestures", HotkeyActions.UnlockGestures, "Every gesture is yours");

        In("Utility", "Leave");
        H("u.end", "End Expedition", HotkeyActions.EndExpedition, "The expedition is over, as if you had lost", "leave finish", Reach.Run);
        H("u.quit", "Instant Quitout", HotkeyActions.Quitout, "Back to the title screen", "exit");
    }

    private void Advanced(AdvancedViewModel a, EventViewModel v)
    {
        In("Advanced", "Windows");
        H("a.params", "Param Editor", HotkeyActions.OpenParamPatcher, "Change any number of the game's tables until the game is closed", "regulation patcher");
        H("a.list", "Character List", HotkeyActions.OpenCharactersList, "Every character near you, with switches for each", "enemies npc", Reach.Run);
        A("a.log", "Character Logger", () => a.OpenCharacterLogWindowCommand.Execute(null), "Writes down who comes and what they do", "enemies npc window");
        H("v.log", "Event Logger", HotkeyActions.OpenEventLogger, "Lists every event flag as it changes", "flag window");
        T("a.effects", "Your Special Effects", a, nameof(a.IsSpEffectWindowOpen), "A window with everything that works on you now", "speffect buff window", isOption: true);
        H("a.script", "Inject AI Script", HotkeyActions.InjectAiScript, "A script file of yours for the minds of the enemies", "lua");

        In("Advanced", "By number");
        H("a.apply", "Apply Special Effect", HotkeyActions.ApplySpEffect, "The ID typed beside it", "speffect buff");
        H("a.remove", "Remove Special Effect", HotkeyActions.RemoveSpEffect, "The ID typed beside it", "speffect buff");
        H("a.init", "Swap CharaInitParam", HotkeyActions.SwapCharaInitParamId, "The ID typed beside it", "character");
        H("v.get", "Get Event", HotkeyActions.GetEvent, "Whether the event typed beside it is on", "flag");
        H("v.set", "Set Event", HotkeyActions.SetEvent, "The event typed beside it", "flag", Reach.Run);

        In("Advanced", "Events");
        T("v.draw", "Draw Events", v, nameof(v.IsDrawEventsEnabled), "Draws the areas and points the game's scripts use", "debug");
        T("v.disable", "Disable Events", v, nameof(v.IsDisableEventsEnabled), "The game's scripts stop", "", null, Reach.Run);
    }

    private void Rules(RulesViewModel rules)
    {
        foreach (var r in rules.All)
        {
            In("Rules", r.Group);
            T("rule." + r.Id, r.Name, r, nameof(r.IsOn), r.Hint, r.Words, [N($"rule.{r.Id}.x", "x", r, nameof(r.Factor), 0, r.Most, 0.25, 2)], r.Reach);
        }
    }

    private void Items(ItemsViewModel items)
    {
        In("Items", "Items");
        A("i.give", "Give the Chosen Item", () => items.GiveCommand.Execute(null), "The item that is open in the Items tab, as it is set up", "spawn weapon");
        A("i.giveset", "Give the Chosen Set", () => items.GiveSetCommand.Execute(null), "The set that is chosen in the Items tab", "spawn loadout kit");
        A("i.random", "Random Loadout", items.GiveRandomLoadout, "Six weapons and two talismans by the dice, in place of yours; what you carried lies at your feet", "dice chaos roulette weapons gear");
    }

    private void Creatures(CreaturesViewModel c)
    {
        const Reach run = Reach.Run;
        In("Creatures", "Bring and replace");
        A("c.spawn", "Spawn the Chosen Creature", c.Spawn, "As it is set up in the Creatures tab: which one, how many, whose side, where. With others in the run they see it too, and you can have 6 at once", "summon enemy boss npc", run);
        A("c.target", "Replace the Target", c.ReplaceTarget, "The chosen creature takes the place of the one you lock on to; when it falls, the run goes on as if the old one had fallen", "swap npc boss", run);
        A("c.near", "Replace Nearby Enemies", c.ReplaceNear, "The chosen creature takes the place of every enemy near you, bosses left out", "swap npc", run);
        T("c.keep", "Replace Whoever Comes Near", c, nameof(c.IsReplacing), "Every enemy you come near becomes the chosen creature", "swap npc randomizer", null, run);
        A("c.clear", "Take Away Everybody I Brought", c.Clear, "Your creatures go; replaced enemies stand in their old place again", "remove despawn delete");

        In(Views.Tabs.BodyTab.Name_, "Be one of them");
        A("b.become", "Become the Chosen Creature", c.BecomeChosen, "You turn into the creature that is chosen on this page or in the list of creatures and play it: walk, run, lock on and fight with its own attacks, a string of them on each key. Your team sees it without this tool. When it falls, you are yourself again", "transform possess boss enemy morph play as shape", run);
        A("b.random", "Become a Random Creature", c.BecomeRandom, "Any enemy or boss; with “Another one each time” one that the list shows", "transform possess morph dice shape", run);
        A("b.target", "Become Your Target's Kind", c.BecomeTarget, "You turn into the same creature as the one you lock on to", "transform copy mimic morph shape", run);
        A("b.next", "Next Moves", c.NextMoves, "Other attacks of your creature come onto the keys, when it has more than fit. In the game the keys that change your weapon do the same", "transform attacks page");
        A("b.back", "Turn Back Into Yourself", c.TurnBackNow, "Your creature goes, and your hero stands in its place", "transform undo human");
        T("b.stay", "Stay a Creature", c, nameof(c.StaysChanged), "After a fall and after a loading screen you become the same creature again", "transform keep always");
        T("b.shift", "Shapeshifter", c, nameof(c.IsShapeshifter), "Again and again you turn into another creature", "transform random chaos roulette", [N("b.shift.every", "s", c, nameof(c.ChangeEvery), 10, 600, 5)], run);
        T("b.thief", "Soul Thief", c, nameof(c.IsSoulThief), "Whoever falls close to you gives you his shape, but nobody weaker than what you are", "transform kill steal absorb", null, run);
        T("b.kill", "Become Whoever You Kill", c, nameof(c.BecomesKilled), "Every enemy that you kill within 45 m gives you its shape, a weaker one too. What a teammate kills does not count, as far as the game names him", "transform killed enemy shape steal absorb defeat", null, run);
        T("b.killboss", "Become Every Beaten Boss", c, nameof(c.BecomesBosses), "When a boss with a health bar at the bottom of the screen falls, you become it, whoever brought it down. Other enemies change nothing", "transform kill killed boss bar bossbar shape defeat", null, run);

        In(Views.Tabs.BodyTab.Name_, "Strength");
        C("b.strength", "Whose strength", c, nameof(c.BodyStrengthIndex), c.BodyStrengthNames, "Its own, with the scaling set on this page; or your hero's: the health, damage and defense that he has now, with his level, weapon and relics", "scaling nightfarer health damage stats balance");
        N("b.health", "Its Health", c, nameof(c.BodyHealthTimes), 0.1, 10, 0.25, 2, 1, "x", "scaling hp strength", hint: "What its health is multiplied with");
        N("b.damage", "Its Damage", c, nameof(c.BodyDamageTimes), 0.1, 10, 0.25, 2, 1, "x", "scaling attack strength", hint: "What its blows are multiplied with");
        N("b.taken", "Damage It Takes", c, nameof(c.BodyTakenTimes), 0.1, 10, 0.25, 2, 1, "x", "scaling defense negation", hint: "What the damage to it is multiplied with: 0.5 is half");
        N("b.poise", "Its Poise", c, nameof(c.BodyPoiseTimes), 0.1, 10, 0.25, 2, 1, "x", "scaling stagger stance", hint: "How much it bears before it staggers");
        N("b.resist", "Its Resistances", c, nameof(c.BodyResistTimes), 0.1, 10, 0.25, 2, 1, "x", "scaling poison bleed frost sleep madness rot", hint: "How much poison, rot, bleeding, frost, sleep and madness it bears");
        T("b.onehealth", "One Health for Both", c, nameof(c.IsOneHealth), "With your hero's strength: what your creature loses you lose, and what heals you heals it. When it falls you are yourself again with a tenth of your health", "share hp", isOption: true);

        In(Views.Tabs.BodyTab.Name_, "Side and size");
        C("b.side", "It fights", c, nameof(c.BodySideIndex), c.BodySideNames, "For whom the creature that you are fights. It counts from the next change on", "transform team side enemy ally");

        In("Creatures", "Other Nightfarers");
        A("c.nightfarers", "Call the Nightfarers", c.CallNightfarers, "Three of the other heroes come and fight beside you", "summon ally helpers npc team", run);
        A("c.invade", "Invasion", c.Invade, "One of the other heroes comes and fights against you", "invader pvp enemy nightfarer duel", run);

        In("Creatures", "At your side");
        T("c.companion", "Companion", c, nameof(c.HasCompanion), "The chosen creature stays at your side: it keeps up with you, and comes again when it has fallen and after every loading screen", "pet ally summon friend follow", null, run);
        T("c.keepup", "Allies Keep Up", c, nameof(c.DoAlliesKeepUp), "Creatures on your side that stay more than 40 m behind are put beside you", "follow teleport pet");

        In("Creatures", "Waves");
        T("c.waves", "Waves", c, nameof(c.AreWavesOn), "Wave after wave against you, each larger and stronger: the chosen creature, or with “Another one each time” whoever the list shows. Every fifth is a boss with a legendary weapon",
            "horde arena survival endless", [N("c.waves.pause", "s", c, nameof(c.WavePause), 5, 120, 5)], run);

        In("Creatures", "Surprises");
        T("c.surprises", "Surprises", c, nameof(c.AreSurprisesOn), "Again and again something happens: an ambush, a giant, an invader, a helper, a civil war, a gift, runes, healing, a scarab with a treasure, tiny or giant enemies, or you yourself so", "chaos random twitch",
            [N("c.surprises.every", "s", c, nameof(c.SurpriseEvery), 10, 600, 10)], run);
        A("c.surprise", "One Surprise Now", () => { if (_party.Allows(Reach.Run, "Surprise")) c.Surprise(); }, "One of the surprises, at once", "chaos random dice");
        A("c.gifts", "Gift Shower", c.DropGifts, "Three rare or legendary weapons fall at your feet, for everybody to take", "loot drop team weapons", run);
    }

    /// <summary>The last function that did something at once.</summary>
    private Act? _last;

    #region What was used last

    private const int MostRecent = 8;
    private readonly List<Feature> _recent = [];

    /// <summary>The functions that were used last, the newest first.</summary>
    public IReadOnlyList<Feature> Recent => _recent;
    public event Action? RecentChanged;

    /// <summary>The user has used it, also twice in a row.</summary>
    public event Action<Feature>? Used;

    private void Remember(Feature f)
    {
        var listed = ById.GetValueOrDefault(f.Id) ?? _all.OfType<Toggle>().FirstOrDefault(t => t.Values.Contains(f));
        if (listed != null) Used?.Invoke(f);
        if (listed == null || listed.Tab == "Settings" || _recent.FirstOrDefault() == listed) return;
        _recent.Remove(listed);
        _recent.Insert(0, listed);
        if (_recent.Count > MostRecent) _recent.RemoveAt(MostRecent);
        SettingsManager.Default.Recent = string.Join(',', _recent.Select(r => r.Id)); // written with the window's place when it closes
        RecentChanged?.Invoke();
    }

    /// <summary>As the tool was left the last time.</summary>
    public void TakeRecent(string ids)
    {
        _recent.Clear();
        _recent.AddRange(ids.Split(',', StringSplitOptions.RemoveEmptyEntries).Where(ById.ContainsKey).Select(id => ById[id]).Take(MostRecent));
        RecentChanged?.Invoke();
    }

    #endregion

    #region Undo

    private const int MostSteps = 40;
    private readonly LinkedList<(Feature What, Action Back)> _steps = [];
    private bool _isUndoing;

    /// <summary>What <see cref="Undo"/> puts back next; null: nothing.</summary>
    public Feature? NextUndo => _steps.Last?.Value.What;

    /// <summary>Something was put back as it was.</summary>
    public event Action<Feature>? Undone;

    private void Keep(Feature f, Action back)
    {
        Remember(f);
        if (_isUndoing) return;
        // a number that is turned step by step is one change
        if (f is Number && _steps.Last?.Value.What == f) return;
        _steps.AddLast((f, back));
        if (_steps.Count > MostSteps) _steps.RemoveFirst();
        StateChanged?.Invoke();
    }

    /// <summary>The last change of a switch, number or choice goes back.</summary>
    public void Undo()
    {
        if (_steps.Last is not { } step) return;
        _steps.RemoveLast();
        _isUndoing = true;
        try
        {
            step.Value.Back();
        }
        finally
        {
            _isUndoing = false;
        }

        Undone?.Invoke(step.Value.What);
        StateChanged?.Invoke();
    }

    #endregion

    private void Overlay(OverlayViewModel o, HelpViewModel h)
    {
        In("Overlay", "Sets");
        foreach (var (name, hint, panels) in OverlayViewModel.Sets) A("o.set." + name.ToLowerInvariant().Replace(" ", ""), $"Panels: {name}", () => o.Use(panels), hint, "overlay set preset hud");

        In("Overlay", "Fight");
        T("o.target", "Your Target", o, nameof(o.ShowsTarget), "The enemy you lock on to: health, poise, what it is weak to and what builds up on it. Switches Target Options on", "hp weakness enemy info", isOption: true);
        T("o.boss", "Boss Bar", o, nameof(o.ShowsBoss), "The boss at hand, large: his health in numbers and his poise", "hp bar big enemy", isOption: true);
        T("o.bosses", "All Bosses Near", o, nameof(o.ShowsBosses), "The health of the bosses near you", "hp bar percent", isOption: true);
        T("o.meter", "Fight Meter", o, nameof(o.ShowsMeter), "What the enemies near you have lost in this fight, whoever hurt them, and who has fallen", "dps damage kills statistics", isOption: true);

        In("Overlay", "You and your team");
        T("o.you", "You", o, nameof(o.ShowsYou), "Your health and focus in numbers, your skill and your ultimate art", "hp fp cooldown player", isOption: true);
        T("o.buildup", "Build-up on You", o, nameof(o.ShowsBuildup), "Poison, rot, bleeding, frost, sleep, madness and death blight, as soon as one of them begins to fill", "status ailment resistance", isOption: true);
        T("o.effects", "Effects That End", o, nameof(o.ShowsEffects), "What is on you for a time, and how long it still lasts", "buff timer duration", isOption: true);
        T("o.health", "Low Health", o, nameof(o.WarnsOfLowHealth), "A line in the middle while you have less than 30 % of your health", "warning hp danger", isOption: true);
        T("o.team", "Your Team", o, nameof(o.ShowsTeam), "The other players: how far, which way, how much health", "players friends distance arrow", isOption: true);
        T("o.active", "What the Tool Has On", o, nameof(o.ShowsActive), "Every function of this tool that is on, so that you do not forget one", "functions list cheats", isOption: true);
        T("o.moves", "Your Creature's Moves", o, nameof(o.ShowsMoves), "Only while you are a creature: what each of your keys does, and how to turn the page when it has more moves than keys", "transform boss attacks buttons keys", isOption: true);

        In("Overlay", "Way and time");
        T("o.compass", "Compass", o, nameof(o.ShowsCompass), "A strip at the top: where north is, where your team, the bosses, the next ring and the nearest places are, and how far", "direction north way", isOption: true);
        T("o.map", "Small Map", o, nameof(o.ShowsMap), "The part of the map around you, with places, bosses, your team and the next ring", "minimap", isOption: true);
        T("r.overlay", "Clock", o, nameof(o.ShowsClock), "When the ring moves next, and who waits this night", "overlay timer hud night boss show over the game", isOption: true);
        T("o.radar", "Radar", o, nameof(o.ShowsRadar), "Who is within 60 metres: enemies yellow, bosses red, players green; ahead of you is up", "minimap enemies near", isOption: true);
        T("o.guide", "Guide", o, nameof(o.ShowsGuide), "Which way and how far to the next ring and to the nearest places you have not been to", "compass arrow map church evergaol", isOption: true);
        C("o.guide.kind", "The guide looks for", o, nameof(o.GuideKind), OverlayViewModel.GuideKinds, "Which places the guide, the compass and the small map show", "church evergaol merchant");
        T("o.cross", "Crosshair", o, nameof(o.ShowsCross), "A dot in the middle of the screen", "aim bow reticle", isOption: true);

        In("Overlay", "How it looks");
        N("o.scale", "Size of All", o, nameof(o.Scale), 0.7, 2, 0.1, 2, double.NaN, "x", "big small text", hint: "Of all panels");
        N("o.strength", "Dark Ground", o, nameof(o.Strength), 0, 1, 0.1, 2, double.NaN, "", "dark transparent opacity", hint: "How dark the ground of the panels is");
        T("o.arrange", "Move the Panels", o, nameof(o.IsArranging), "While this is on, take a panel with the mouse and put it where you want it; the wheel over a panel makes it larger or smaller", "drag position place", isOption: true);
        A("o.back", "Panels Back to Their Places", o.PutBack, "Every panel where it was at first, in its first size", "reset position");
        T("o.elsewhere", "Hide Outside the Game", h, nameof(h.HidesElsewhere), "What lies over the game goes while another program is in front, the clock too", "alt tab focus", isOption: true);

        In("Overlay", "Tells you");
        T("o.announce", "Bosses Nearby", o, nameof(o.AnnouncesBosses), "Names every boss as you come within 70 metres of it", "notice warning name", isOption: true);
        T("o.falls", "A Teammate Falls", o, nameof(o.TellsOfFalls), "A line over the game when another player goes down, with the distance", "notice warning down revive", isOption: true);
        T("o.ring", "The Ring Moves Soon", o, nameof(o.TellsOfRing), "A line over the game half a minute before the ring begins to close", "notice warning circle night", isOption: true);
    }

    /// <summary>What is wanted again and again, whatever else goes on.</summary>
    private void AtHand(HelpViewModel h)
    {
        In("Quick", "At hand");
        A("q.refill", "Refill Everything", h.Refill, "Health, focus, flasks and the character skill", "heal full restore estus");
        A("q.flasks", "Refill the Flasks", h.RefillFlasks, "All charges are there again", "estus crimson cerulean");
        A("q.again", "Once More", () => _last?.Trigger(), "Does again what was done last, for example the last trick of the Fun page: one hotkey for all of them", "repeat last");
        A("q.undo", "Undo the Last Change", Undo, "The switch or number you changed last is as it was before; once more: the one before it (Ctrl+Z in this window)", "back revert");
        A("q.off", "Turn Everything Off", () => TurnAllOff(), "Every function goes off and every speed is normal again", "panic reset stop");
    }

    private const string BossReplacer = "Boss Replacer";

    private void Fun(PlayViewModel f, CreaturesViewModel c)
    {
        const Reach run = Reach.Run;
        In("Fun", "Tricks");
        A("g.blink", "Blink", f.Blink, "9 metres ahead at once; walls and edges stop you", "teleport dash");
        A("g.leap", "Sky Jump", f.Leap, "25 metres straight up; a fall does no harm", "high fly super");
        A("g.rewind", "Rewind", f.Rewind, "Back to where you were five seconds ago, with the health and focus you had there", "time undo teleport");
        A("g.hole", "Black Hole", f.BlackHole, "Every enemy within 40 m ends up in one heap in front of you", "pull gather vacuum", run);
        A("g.wave", "Shockwave", f.Shockwave, "The enemies around you are thrown 12 metres back", "push knock force", run);
        A("g.chairs", "Musical Chairs", f.MusicalChairs, "Every enemy near you stands where another one stood", "swap shuffle", run);
        A("g.time", "Time Stop", f.StopTime, "Everybody hostile near you stands still for 6 seconds, bosses too", "freeze pause", run);
        A("g.float", "Zero Gravity", f.ZeroGravity, "The enemies near you rise into the air and fall after 5 seconds", "levitate float lift", run);
        A("g.plague", "Plague", f.Plague, "All enemies near you suffer from what is chosen below; who is immune stays so", "poison rot bleed frost sleep", run);
        C("g.ailment", "Plague brings", f, nameof(f.AilmentPick), f.Ailments, "Aura and Contagion bring the same", "poison rot bleed frost sleep");

        In("Fun", "Invisible admin");
        T("g.unseen", "Invisible to Teammates", f, nameof(f.IsUnseen), "Their games show neither you nor your name tag nor where you are; nothing hurts you and no enemy notices you", "ghost hide vanish nickname name troll god", null);
        T("g.countout", "Count Me Out", f, nameof(f.IsCountedOut), "Enemies near you and your teammates are as strong as if you were not in the run", "scaling players health fewer ghost", null, run);
        A("g.behind", "Behind a Teammate", f.SendBehind, "The one you lock on to, else the nearest enemy, stands right behind the teammate nearest to you", "troll scare sneak teleport", run);

        In("Fun", "With the one you lock on to");
        A("g.zip", "Zip to the Target", f.ZipToTarget, "You stand right in front of the one you lock on to", "teleport dash hook grapple");
        A("g.pull", "Pull the Target", f.PullTarget, "The one you lock on to stands in front of you", "hook grab chain", run);
        A("g.places", "Trade Places", f.TradePlaces, "You stand where it stood, and it where you stood", "swap teleport", run);
        A("g.launch", "Launch the Target", f.Launch, "18 metres up, and what goes up comes down; bosses are too heavy", "throw air fall", run);
        A("g.health", "Trade Health", f.TradeHealth, "It gets your share of health, you get its share", "swap hp blood", run);
        A("g.clone", "Clone the Target", f.CloneTarget, "One like it comes and fights on your side", "copy double summon", run);
        A("g.duel", "Duel", f.Duel, "Only you and the one you lock on to: all others near stand still and watch, 45 seconds at most", "1v1 freeze", run);

        In("Fun", "When an enemy falls near you");
        T("g.thief", "Life Thief", f, nameof(f.IsLifeThief), "You get a fifth of your health", "vampire heal lifesteal kill");
        T("g.rhythm", "Battle Rhythm", f, nameof(f.IsInRhythm), "Your skill is ready again; the ultimate art and your focus fill by a tenth", "cooldown charge kill");
        T("g.spree", "Killing Spree", f, nameof(f.IsSpree), "Every further fall within 10 seconds makes you 10 % faster, up to 60 %", "streak speed frenzy combo");
        T("g.snow", "Snowball", f, nameof(f.IsSnowball), "Every fall makes you 2 % stronger, up to twice the damage, until you fall yourself", "stack damage grow");
        T("g.contagion", "Contagion", f, nameof(f.IsContagious), "Its neighbours within 7 m suffer from what is chosen under Tricks", "poison rot bleed frost sleep spread", null, run);
        T("g.domino", "Domino", f, nameof(f.IsDomino), "Its neighbours within 7 m lose a quarter of their health, bosses less; so one brings down the next", "explode chain explosion", null, run);
        T("g.lucky", "Lucky Falls", f, nameof(f.IsLucky), "Every twelfth or so leaves a rare weapon for everybody; bosses a legendary one", "loot drop chance", null, run);
        T("g.necro", "Necromancer", f, nameof(f.IsNecromancer), "It rises again on your side for a minute, three at most; bosses do not", "undead summon raise army", null, run);
        T("g.hydra", "Hydra", f, nameof(f.IsHydra), "Two smaller ones grow out of it, once; bosses do not", "split double", null, run);

        In("Fun", "Around you");
        T("g.thorns", "Thorns", f, nameof(f.IsThorny), "Whoever is within 8 m loses three times the health that you lose", "reflect damage spikes", null, run);
        T("g.aura", "Aura", f, nameof(f.HasAura), "Every 5 seconds enemies within 7 m suffer from what is chosen under Tricks", "poison rot bleed frost sleep", null, run);
        T("g.slow", "Slow Field", f, nameof(f.IsSlowField), "Enemies within 14 m move at half their speed", "slow motion time", null, run);
        T("g.angel", "Guardian Angel", f, nameof(f.IsGuarded), "When your health falls below a fifth, you are healed and your enemies are pushed away; once in two minutes", "save heal second chance");
        T("g.switch", "Dead Man's Switch", f, nameof(f.HasDeadMansSwitch), "When you fall, the enemies around you stand still for 12 seconds, so that somebody can raise you", "revive freeze death", null, run);

        In("Fun", "Challenges");
        T("g.clock", "Against the Clock", f, nameof(f.IsAgainstTheClock), "In a fight your health runs out, but never to nothing; every enemy that falls near you gives a fifth back", "drain timer");
        T("g.glass", "Glass Cannon", f, nameof(f.IsGlassCannon), "You deal three times the damage and take three times the damage", "hard risk");
        T("g.sudden", "Sudden Death", f, nameof(f.IsSuddenDeath), "One hit decides, yours or theirs", "one hit kill hard");
        T("g.berserk", "Berserker", f, nameof(f.IsBerserker), "The less health you have, the more damage you deal: up to three times", "rage low hp");
        T("g.restless", "Restless", f, nameof(f.IsRestless), "In a fight, whoever stands still for 3 seconds loses health", "move lava floor");
        T("g.others", "Let Others Fight", f, nameof(f.DoOthersFight), "Your own hits do nothing: your creatures and your team have to win", "pacifist summoner");
        T("g.powers", "Power Roulette", f, nameof(f.IsPowerRoulette), "Another of the powers of a run again and again; the last one goes", "random buff dice", [N("g.powers.every", "s", f, nameof(f.PowerEvery), 10, 600, 5)]);

        In("Fun", "Who comes for you");
        T("g.hunted", "Hunted", f, nameof(f.IsHunted), "In an expedition a strong boss comes for you again and again. Beaten in time, it leaves a legendary weapon", "boss chase stalker", [N("g.hunted.every", "s", f, nameof(f.HuntEvery), 30, 900, 30)], run);
        T("g.nemesis", "Nemesis", f, nameof(f.HasNemesis), "One of the other heroes comes again and again, and grows stronger with every fall, his and yours", "invader rival npc", null, run);
        T("g.rush", "Boss Rush", f, nameof(f.IsBossRush), "In an expedition boss after boss, each stronger than the last, with a time at the end and two legendary weapons", "arena gauntlet survival", [N("g.rush.length", "bosses", f, nameof(f.RushLength), 2, 20, 1)], run);
        A("g.wanted", "Wanted", f.PutPrice, "A price on the head of one of the enemies near you: a rare weapon if it falls within a minute", "bounty hunt loot", run);
        A("g.scarab", "Scarab Hunt", c.ScarabHunt, "A scarab with a legendary weapon: you have a minute", "treasure chase loot", run);

        In("Fun", "Gifts and dice");
        A("g.box", "Mystery Box", f.MysteryBox, "Any weapon or talisman falls at your feet, for everybody to take", "random loot drop", run);
        A("g.supply", "Supply Drop", f.SupplyDrop, "Four kinds of pots, boluses, greases and throwing things, for everybody to take", "items consumables team", run);
        A("g.wolves", "Wolf Pack", f.WolfPack, "Three wolves run with you", "summon ally animals", run);
        A("g.three", "Three Random Powers", f.RandomPowers, "Three of the powers of a run at once; once more: three others", "buff dice dormant");
        A("g.roll", "Roll the Dice", f.Roll, "One of many things happens, good or bad", "random chaos", run);
        T("g.wheel", "Wheel of Fortune", f, nameof(f.IsWheelOn), "The dice roll by themselves", "random chaos twitch", [N("g.wheel.every", "s", f, nameof(f.WheelEvery), 15, 600, 5)], run);

        In("Fun", "Only on your screen");
        C("g.shape", "Your shape", c, nameof(c.MyShape), CreaturesViewModel.ShapeNames, "What you look like to yourself; your size (Creatures) counts too", "paper flat broad thin size", isSwitch: true);
        T("g.mirrors", "Hall of Mirrors", c, nameof(c.IsFunHouse), "Every enemy has odd proportions of its own", "funny shapes size");
    }

    private void Relics(RelicsViewModel r, UtilityViewModel u)
    {
        In("Relics", "Relics in a run");
        A("x.next", "Next Preset", () => r.Step(1), "The hero's next preset of the Relic Rites, at once and also during an expedition", "loadout vessel change swap");
        A("x.previous", "Previous Preset", () => r.Step(-1), "The hero's previous preset of the Relic Rites", "loadout vessel change swap");
        A("x.random", "Random Relics", r.Shuffle, "Any six of your relics, for now; the vessel in the save stays as it is", "dice chaos shuffle");
        A("x.back", "Back to the Vessel", r.Back, "The relics that lie in the vessel again", "undo reset relics");
    }

    private void Effects(EffectsViewModel effects)
    {
        In("Effects", "Effects");
        A("f.apply", "Apply the Chosen Effect", () => effects.ApplyCommand.Execute(null), "The effect that is open in the Effects tab", "buff power speffect");
        A("f.team", "Give the Chosen Effect to You and Your Allies", effects.PutOnTeam, "The effect that is open in the Effects tab, for you and the creatures on your side", "buff power allies friends heal", Reach.Run);
        A("f.remove", "Remove the Chosen Effect", () => effects.RemoveCommand.Execute(null), "The effect that is open in the Effects tab", "buff power speffect");
    }

    #endregion

    #region Lines

    /// <summary>What does not need a line of its own: steps of a number, what goes with a switch, pairs.</summary>
    private void ShareLines()
    {
        On("p.speed", ("p.speeddown", "-0.25"), ("p.speedup", "+0.25"), ("p.speedtoggle", "on / off"));
        On("u.noclip", ("u.ncdown", "-0.5"), ("u.ncup", "+0.5"));
        On("u.speed", ("u.speeddown", "-0.5"), ("u.speedup", "+0.5"), ("u.speedtoggle", "on / off"), ("u.speed7", "7 x"));
        On("u.fps", [.. new[] { 20, 30, 60, 90, 120, 180, 240 }.Select(n => ($"u.fps{n}", $"{n}"))]);
        On("u.freecam", ("u.freecammove", "Hero walks"), ("u.camtoplayer", "Camera to me"), ("u.playertocam", "Me to camera"));
        On("t.speed", ("t.speeddown", "-0.25"), ("t.speedup", "+0.25"), ("t.speedtoggle", "on / off"));
        On("t.act", ("t.actdown", "-1"), ("t.actup", "+1"), ("t.act0", "0"));
        On("e.gladiuslock", ("e.gladius", "Split or join"));
        On("e.edgladiuslock", ("e.edgladius", "Converge or split"));
        On("e.lionlock", ("e.lionlightning", "Lightning"), ("e.lionfrost", "Frost"), ("e.lionwind", "Wind"));
        Together("Position 1", ("p.save1", "Save"), ("p.load1", "Restore"));
        Together("Position 2", ("p.save2", "Save"), ("p.load2", "Restore"));
        Together("Level", ("p.levelup", "+1"), ("p.level1", "1"), ("p.level15", "15"));
        Together("Flask charges", ("r.flaskdown", "-1"), ("r.flaskup", "+1"));
        Together("Show", [.. OverlayViewModel.Sets.Select(x => ("o.set." + x.Name.ToLowerInvariant().Replace(" ", ""), x.Name))]);
        Together("Bars on this page", ("t.showpoise", "Poise"), ("t.showpoison", "Poison"), ("t.showrot", "Rot"), ("t.showbleed", "Bleed"), ("t.showfrost", "Frost"), ("t.showsleep", "Sleep"), ("t.showmadness", "Madness"), ("t.showblight", "Death Blight"), ("t.resist", "All"));
    }

    private void On(string id, params (string Id, string Short)[] chips) => ById[id].Chips = Chips(ById[id], chips);

    private void Together(string name, params (string Id, string Short)[] chips)
    {
        var all = new List<Feature>();
        var bundle = new Bundle(name, all);
        all.AddRange(Chips(bundle, chips));
    }

    private List<Feature> Chips(object line, (string Id, string Short)[] chips) => chips.Select(c =>
    {
        var f = ById[c.Id];
        (f.Line, f.Short) = (line, c.Short);
        return f;
    }).ToList();

    /// <summary>What a page shows of these functions, line by line: a <see cref="Feature"/> or a <see cref="Bundle"/>.</summary>
    public static IEnumerable<object> LinesOf(IEnumerable<Feature> functions) => functions.Select(f => f.Line is Bundle b ? b : f.Line == null ? (object)f : null).OfType<object>().Distinct();

    /// <summary>The groups of a page, in their order.</summary>
    public IEnumerable<string> GroupsOf(string tab) => _all.Where(f => f.Tab == tab).Select(f => f.Group).Distinct();
    public IEnumerable<object> LinesOf(string tab, string group) => LinesOf(_all.Where(f => f.Tab == tab && f.Group == group));

    #endregion

    #region How a function gets on the list

    private void In(string tab, string group) => (_tab, _group) = (tab, group);

    private T Keep<T>(T feature) where T : Feature
    {
        feature.Tab = _tab;
        feature.Group = _group;
        feature.Keeps = Keep;
        feature.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Feature.StateText)) StateChanged?.Invoke(); };
        _all.Add(feature);
        return feature;
    }

    /// <param name="by">The base's own way to switch it, which does more than the property alone: it follows a target first.</param>
    private void T(string id, string name, INotifyPropertyChanged owner, string property, string hint, string words = "", Number[]? values = null, Reach reach = Reach.You, bool isOption = false, HotkeyActions? by = null)
    {
        var (get, set) = Toggle.Of(owner, property);
        if (by is { } action)
        {
            var (write, run) = (set, _hotkeys.Registered(action));
            set = v =>
            {
                run();
                if (!v && get()) write(false); // without a target the action does nothing, but off must stay possible
            };
        }

        var toggle = Keep(new Toggle(get, set) { Id = id, Name = name, Hint = hint, Words = words, Reach = reach, Values = values ?? [], IsOption = isOption });
        owner.PropertyChanged += (_, e) => { if (e.PropertyName == property) toggle.Refresh(); };
    }

    /// <summary>A number on its own.</summary>
    private void N(string id, string name, INotifyPropertyChanged owner, string property, double min, double max, double step, int decimals, double normal, string unit, string words = "", Reach reach = Reach.You, string hint = "") =>
        Keep(Value(id, name, owner, property, min, max, step, decimals, normal, unit, words, reach, hint));

    /// <summary>A number that belongs to a switch and stands beside it.</summary>
    private Number N(string id, string name, INotifyPropertyChanged owner, string property, double min, double max, double step, int decimals = 0)
    {
        var number = Value(id, name, owner, property, min, max, step, decimals, double.NaN, "", "", Reach.You);
        number.Keeps = Keep;
        return number;
    }

    private static Number Value(string id, string name, INotifyPropertyChanged owner, string property, double min, double max, double step, int decimals, double normal, string unit, string words, Reach reach, string hint = "")
    {
        var (get, set) = Number.Of(owner, property);
        var number = new Number(get, set) { Id = id, Name = name, Hint = hint, Min = min, Max = max, Step = step, Decimals = decimals, Default = normal, Unit = unit, Words = words, Reach = reach };
        owner.PropertyChanged += (_, e) => { if (e.PropertyName == property) number.Refresh(); };
        return number;
    }

    /// <summary>One of several.</summary>
    /// <param name="isSwitch">The first one means "off".</param>
    private void C(string id, string name, INotifyPropertyChanged owner, string property, IReadOnlyList<string> options, string hint, string words = "", Reach reach = Reach.You, bool isSwitch = false)
    {
        var (get, set) = Number.Of(owner, property);
        var choice = Keep(new Choice(() => (int)get(), v => set(v)) { Id = id, Name = name, Options = options, Hint = hint, Words = words, Reach = reach, IsSwitch = isSwitch || _group == BossReplacer });
        owner.PropertyChanged += (_, e) => { if (e.PropertyName == property) choice.Refresh(); };
    }

    /// <summary>Something the base's view models do under a hotkey name; they ask their own guard.</summary>
    private void H(string id, string name, HotkeyActions action, string hint, string words = "", Reach reach = Reach.You) =>
        Keep(new Act(_hotkeys.Registered(action)) { Id = id, Name = name, Hint = hint, Words = words, Reach = reach }).Done += Remember;

    private void A(string id, string name, Action run, string hint, string words = "", Reach reach = Reach.You)
    {
        var act = Keep(new Act(run) { Id = id, Name = name, Hint = hint, Words = words, Reach = reach, Gate = _party.Allows });
        if (id is "q.again" or "q.off" or "q.undo") return;
        act.Done += a => _last = a;
        act.Done += Remember;
    }

    #endregion

    /// <summary>The functions that fit what was typed, best first: every word must appear in the name, the hint, the place or the
    /// extra words.</summary>
    public IReadOnlyList<Feature> Search(string text, int most = int.MaxValue)
    {
        var words = text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];
        return _all.Select(f => (f, score: Score(f, words))).Where(x => x.score > 0).OrderByDescending(x => x.score).ThenByDescending(x => x.f.IsFavorite).Take(most).Select(x => x.f).ToList();
    }

    /// <summary>The nearest words that would find something, for one that was mistyped; null: none is near.</summary>
    public string? Meant(string text)
    {
        _words ??= _all.SelectMany(f => $"{f.Name} {f.Words}".ToLowerInvariant().Split([' ', ':', '/', ',', '+', '-'], StringSplitOptions.RemoveEmptyEntries)).Where(w => w.Length > 2).Distinct().ToList();
        var meant = text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => _words.Any(k => k.Contains(w, StringComparison.Ordinal)) ? w : GameData.NameSearch.Closest(w, _words)).ToList();
        return meant.Contains(null) || Search(string.Join(' ', meant)).Count == 0 ? null : string.Join(' ', meant);
    }

    private List<string>? _words;

    private static int Score(Feature f, string[] words)
    {
        string name = f.Name.ToLowerInvariant(), rest = $"{f.Words} {f.Hint} {f.Place}".ToLowerInvariant();
        var score = 0;
        foreach (var w in words)
        {
            var at = name.IndexOf(w, StringComparison.Ordinal);
            if (at == 0) score += 8;
            else if (at > 0) score += name[at - 1] == ' ' ? 6 : 3;
            else if (rest.Contains(w)) score += 1;
            else return 0;
        }

        return score;
    }

    /// <summary>Everything back to normal: switches off, speeds to 1, no effect is kept on.</summary>
    /// <param name="isLeaving">The tool ends: which effects are kept on is still known at its next start.</param>
    public int TurnAllOff(bool isLeaving = false)
    {
        var on = _all.OfType<Toggle>().Where(t => t is { On: true, IsOption: false } && t.Tab != "Settings").ToList();
        foreach (var t in on) t.On = false;
        var changed = on.Count;
        foreach (var c in _all.OfType<Choice>().Where(c => c is { IsSwitch: true, Index: > 0 }))
        {
            c.Index = 0;
            changed++;
        }

        foreach (var n in _all.OfType<Number>().Where(n => n.Default is 1 && Math.Abs(n.Value - n.Default) > 1e-3))
        {
            n.Value = n.Default;
            changed++;
        }

        return changed + _creatures.DropSwaps() + _effects.KeepNothing(!isLeaving);
    }
}
