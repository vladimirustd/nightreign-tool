using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using NightreignTool.Enums;
using NightreignTool.Features;
using NightreignTool.GameData;
using NightreignTool.Interfaces;
using NightreignTool.Memory;
using NightreignTool.Mods;
using NightreignTool.Services;
using NightreignTool.Utilities;
using NightreignTool.ViewModels;

namespace NightreignTool;

/// <summary>Everything behind the window, put together: services, view models, the catalog of functions.</summary>
public sealed class Toolbox : IDisposable
{
    private readonly HookManager _hooks;
    private readonly IPlayerService _playerService;
    private readonly SharedPlayer _shared;
    private readonly CameraService _camera;
    private readonly CreatureService _brought;

    public ModFollower Mods { get; }
    public MemoryService Memory { get; } = new();
    public IStateService States { get; }
    public PartyService Party { get; }
    public GameWatch Watch { get; }
    public HotkeyManager Hotkeys { get; }
    public Catalog Catalog { get; }
    public Profiles Profiles { get; }

    public PlayerViewModel Player { get; }
    public EnemyViewModel Enemy { get; }
    public TargetViewModel Target { get; }
    public UtilityViewModel Utility { get; }
    public EventViewModel Event { get; }
    public AdvancedViewModel Advanced { get; }
    public RunViewModel Run { get; }
    public ItemsViewModel Items { get; }
    public EffectsViewModel Effects { get; }
    public RulesViewModel Rules { get; }
    public CreaturesViewModel Creatures { get; }
    public PlayViewModel Play { get; }
    public OverlayViewModel Overlay { get; }
    public HelpViewModel Help { get; }
    public RelicsViewModel Relics { get; }
    public SettingsViewModel Settings { get; }

    /// <param name="mods">null: nobody follows the game (tests).</param>
    public Toolbox(ModFollower? mods = null)
    {
        Mods = mods ?? new ModFollower();
        States = new StateService(Memory);
        _hooks = new HookManager(Memory, States);
        Hotkeys = new HotkeyManager(Memory);
        Party = new PartyService(Memory, States);
        IMultiplayerGuardService you = new PartyGuard(Party, Reach.You), run = new PartyGuard(Party, Reach.Run);

        IActionRequestService requests = new ActionRequestService(Memory, _hooks);
        IParamService parameters = new ParamService(Memory);
        IChrInsService characters = new ChrInsService(Memory);
        _playerService = new PlayerService(Memory, _hooks, characters, requests);
        IUtilityService utility = new UtilityService(Memory, _hooks, _playerService, requests);
        IEventService events = new EventService(Memory, _hooks);
        IEnemyService enemies = new EnemyService(Memory, _hooks);
        IEzStateService talk = new EzStateService(Memory);
        ISpEffectService effects = new SpEffectService(Memory);
        IEmevdService emevd = new EmevdService(Memory);
        IGameTickService ticks = new GameTickService(States);
        IAiService ai = new AiService(Memory);
        IAiWindowService aiWindows = new AiWindowService(ai, ticks, effects);
        IDlcService dlc = new DlcService(Memory);
        var items = new ItemService(Memory);
        items.Edited += () => _shared!.TellWorn();

        Player = new PlayerViewModel(_playerService, States, Hotkeys, ticks, you, new DamageService(Memory, _hooks), characters);
        Enemy = new EnemyViewModel(enemies, States, Hotkeys, emevd, effects, parameters, run, characters, dlc);
        var target = new TargetService(Memory, _hooks, _playerService, characters);
        Target = new TargetViewModel(target, States, run, enemies, new AttackInfoService(Memory, _hooks), Hotkeys, effects, emevd, ticks, aiWindows);
        Event = new EventViewModel(events, States, items, dlc, talk, run, emevd, Hotkeys, utility, new EventLogReader(Memory));
        Utility = new UtilityViewModel(utility, States, talk, _playerService, Hotkeys, Player, dlc, you, run, events);
        Advanced = new AdvancedViewModel(States, parameters, new ParamRepository(), you, run, effects, _playerService, Hotkeys, ticks, ai, utility, characters, aiWindows);
        Run = new RunViewModel(new RunService(Memory, _playerService), _playerService, characters, talk, Memory, States, ticks, Party);
        Items = new ItemsViewModel(items, States, Run);
        Effects = new EffectsViewModel(effects, _playerService, States, ticks);
        var tables = new TableService(Memory);
        States.Subscribe(State.Loaded, tables.TakeBackLeftovers); // before the rules and the camera change anything
        Rules = new RulesViewModel(tables, States, Party);
        _camera = new CameraService(tables);
        States.Subscribe(State.Loaded, _camera.Renew);
        States.Subscribe(State.Detached, () =>
        {
            tables.Forget();
            _camera.Forget();
        });
        var guard = new CrashGuard(Memory, _hooks);
        PhysicsMemory physics = new(Memory);
        MindMemory minds = new(Memory);
        var creatures = _brought = new CreatureService(Memory, characters, () => Party.Others > 0, () => guard.IsOn && Party.Others == 0, physics, minds);
        var foes = new EnemyWatch(Memory, creatures);
        Run.IsOwn = who => creatures.All().Contains(who);
        Run.Lead = creatures.Lead;
        target.Lead = Advanced.Lead = Enemy.Lead = creatures.Lead;
        Run.IsShared = target.IsShared = () => creatures.IsShared;
        Creatures = new CreaturesViewModel(creatures, new ReplacementService(characters, creatures), characters, _playerService, target, items, Party, States, ticks)
        {
            Bodies = new BodyService(Memory, _hooks),
            Strengths = new StrengthService(Memory, _hooks),
            RealKeys = new GameKeys(Memory),
            Camera = _camera,
            Foes = foes,
            OnMap = Run.PlaceOf,
            Plays = Player.SetBody,
            IsNightFight = () => Run.IsInRun && Run.Service.RingRadius is > 1 and < 60 // 40 when it has closed on the night's circle
        };
        Party.CountHere = creatures.CountOthers;
        foes.Ignored = Run.Waits = Creatures.Waits;
        foes.StandIns = Creatures.StandIns;
        Play = new PlayViewModel(new PlayParts(Player, Creatures, _playerService, characters, effects, target, items, new BattlefieldService(Memory, characters, creatures, tables), foes, Party, Run, new UnseenService(Memory, _hooks)), States, ticks);
        var meter = new FightMeter(foes);
        Overlay = new OverlayViewModel(new OverlayParts(_playerService, characters, effects, target, Target, Effects, foes, meter, Run, Creatures.Tell) { Shape = () => Creatures.ShapeNow }, States, ticks);
        Help = new HelpViewModel(_playerService, utility, Memory, Run, Overlay, Creatures.Tell, States, ticks) { Camera = _camera };
        Help.PlayerFell += meter.PlayerFell;
        Effects.Team = Creatures.Allies;
        Relics = new RelicsViewModel(new RelicService(Memory), States);
        Settings = new SettingsViewModel(new SettingsService(_hooks), Hotkeys, States, Mods) { SetCrashGuard = guard.Set };

        States.Subscribe(State.Detached, guard.Forget);
        _shared = new SharedPlayer(Memory, creatures, () => Party.Others);

        Catalog = new Catalog(Hotkeys, Party, Player, Enemy, Target, Utility, Event, Advanced, Run, Items, Effects, Rules, Creatures, Relics, Settings, Play, Overlay, Help);
        Overlay.OnNow = () => Catalog.Active.Select(f => (f.Name, f is Choice or Number ? f.StateText : ""));
        Profiles = new Profiles(Catalog);
        Watch = new GameWatch(Memory, States, dlc, Party);
        ShareWithTeam(creatures, target, ticks);
        KeepRecord(new MemoryRecord(physics, minds, () => $"map {_playerService.GetBlockId():X8}, {creatures.All().Count} brought") { IsOn = () => SettingsManager.Default.MemoryRecord }, ticks);
    }

    private const int RecordEveryTicks = 32; // two seconds

    /// <summary>What fills the game's memory, for the next time it ends for want of it.</summary>
    private void KeepRecord(MemoryRecord record, IGameTickService ticks)
    {
        var tick = 0;
        ticks.Subscribe(() => { if (++tick % RecordEveryTicks == 0) record.Look(); });
        States.Subscribe(State.Detached, record.Forget);
        Catalog.Used += f => record.Did(f.Name, f.StateText);
    }

    /// <summary>What the others see of this player and of what he does to the enemies, using the game's own sync only.</summary>
    private void ShareWithTeam(CreatureService creatures, ITargetService target, IGameTickService ticks)
    {
        // whoever is changed here has to be led here so teammates see the same enemy state
        var lead = new LeadKeeper(creatures, () =>
        [
            .. Target.ChangesTarget && target.GetTargetChrIns() is var t && t != 0 && t != _playerService.GetPlayerIns() && creatures.NumberOf(t) < 0 ? new[] { t } : [],
            .. Enemy.ChangesEnemies || Target.IsDisableAllExceptTargetEnabled || Player.ScalesDamage || Player.IsOneShotEnabled ? Creatures.EnemiesNear() : [],
            .. Enemy.StopsEnemies ? Creatures.EnemiesNearAnybody() : [],
            .. Enemy.LockedBosses(),
            .. Creatures.Replaced,
            .. Play.Held,
            .. Advanced.ChangedEnemies
        ]);
        States.Subscribe(State.FadedIn, () => _shared.SetReady(true));
        States.Subscribe(State.NotLoaded, () => _shared.SetReady(false));
        ticks.Subscribe(() =>
        {
            _shared.Tick();
            lead.Look();
        });
    }

    /// <summary>After the window is there: hotkeys, favorites, the start profile, and the search for the game.</summary>
    public void Start(bool attach = true)
    {
        foreach (var id in SettingsManager.Default.Favorites.Split(',', StringSplitOptions.RemoveEmptyEntries))
            if (!Catalog.ById.TryGetValue(id, out var f)) _otherFavorites.Add(id);
            else if (!_favorites.Contains(f))
            {
                _favorites.Add(f);
                f.IsFavorite = true;
            }

        Catalog.TakeRecent(SettingsManager.Default.Recent);
        if (SettingsManager.Default.LastCreature != 0) Creatures.SelectedNpc = SettingsManager.Default.LastCreature;
        Creatures.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Creatures.SelectedNpc)) SettingsManager.Default.LastCreature = Creatures.SelectedNpc; }; // written when the window closes
        Hotkeys.Connect(Catalog.ById);
        Settings.Connect(Catalog);

        var started = false;
        States.Subscribe(State.FadedIn, () =>
        {
            if (started) return;
            started = true;
            if (SettingsManager.Default.StartProfile != "") Profiles.Apply(SettingsManager.Default.StartProfile);
        });
        States.Subscribe(State.Detached, () => started = false);
        States.Subscribe(State.Attached, () => { if (Memory.TargetProcess is { } game) _ = Mods.See(game); });
        States.Subscribe(State.Detached, Mods.Gone);
        States.Publish(State.AppStart);
        if (!attach) return;
        Memory.StartAutoAttach();
        Watch.Start();
    }

    #region Over a start of the program for another mod

    private const string AgainFile = "again.json";
    private const int AgainMinutes = 3; // older than that it is of another day

    /// <summary>What is on now goes on again when the program has started anew.</summary>
    public void KeepForNextStart() => AppPaths.Save(AgainFile, JsonSerializer.Serialize(Profiles.Capture()));

    public void TakeUp()
    {
        var file = AppPaths.PathOf(AgainFile);
        if (!File.Exists(file)) return;
        Dictionary<string, double>? on = null;
        try
        {
            if (File.GetLastWriteTime(file) > DateTime.Now.AddMinutes(-AgainMinutes)) on = JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(file));
            File.Delete(file);
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            // then everything stays off
        }

        if (on is not { Count: > 0 }) return;
        States.Subscribe(State.FadedIn, () =>
        {
            if (on != null) Profiles.Put(on);
            on = null;
        });
    }

    #endregion

    private readonly List<Feature> _favorites = [];
    private readonly List<string> _otherFavorites = []; // of functions that this mod has nothing for: they are there again with another one

    /// <summary>What the user keeps on the Quick page, in his own order.</summary>
    public IReadOnlyList<Feature> Favorites => _favorites;
    public event Action? FavoritesChanged;

    public void SetFavorite(Feature feature, bool on)
    {
        _favorites.Remove(feature);
        if (on) _favorites.Add(feature);
        feature.IsFavorite = on;
        KeepFavorites();
    }

    public void MoveFavorite(Feature feature, int by)
    {
        var from = _favorites.IndexOf(feature);
        var to = from + by;
        if (from < 0 || to < 0 || to >= _favorites.Count) return;
        _favorites.RemoveAt(from);
        _favorites.Insert(to, feature);
        KeepFavorites();
    }

    private void KeepFavorites()
    {
        SettingsManager.Default.Favorites = string.Join(',', _favorites.Select(f => f.Id).Concat(_otherFavorites));
        SettingsManager.Default.Save();
        FavoritesChanged?.Invoke();
    }

    /// <summary>Leaves the game the way it was: every function off, hooks out, the call queue unhooked.</summary>
    public void Dispose()
    {
        Watch.Stop();
        Hotkeys.Dispose();
        if (Memory.IsAttached)
        {
            Catalog.TurnAllOff(true);
            foreach (var page in new BaseViewModel[] { Player, Enemy, Utility, Event }) page.Leave();
            Play.UndoAll();
            Help.UndoAll();
            Creatures.UndoAll();
            _brought.EndLead();
            _playerService.Landing.End();
            _playerService.UninstallPlayerUpdateHooks();
            Rules.UndoAll();
            _camera.Undo();
            _hooks.UninstallAllHooks();
            Memory.Game.Uninstall();
        }

        Memory.Dispose();
    }
}
