using SourceSharp.Abi;
using SourceSharp.Host.Sdk;
using SourceSharp.Server;

using TF2.Descent.Server.Level;

using TF2.Descent.Server.Mode;

namespace TF2.Descent.Server.Horde;

/// <summary>
/// The horde's life with the level (plan_descent_logic HO2). At level ready,
/// when the Descent mode plays and the map is a level (<see cref="DescentLevelName"/>:
/// a generated <c>tf2_descent-&lt;depth&gt;-s&lt;seed&gt;</c>; or a hosted pool instance,
/// <c>tf2_descent-&lt;depth&gt;-&lt;hash&gt;</c> (<see cref="LevelNames"/>), whose seed is
/// Booting's: one ready before Booting answers waits for it and begins on the next tick;
/// never the town), it asks the level source for the level, measures each pack
/// marker's clearance (HO9), asks the party present (D11), makes the one
/// controller, has it roll the roster through the spawn director and make the
/// pool, logs the census. The level's navigation (<see cref="Nav.HordeNav"/>) is derived first, at
/// level ready (the director plans with each hull's floor: <see cref="Nav.NavHullReach"/>); its
/// static props are probed a few cells a tick after.
/// Every server tick it runs the controller's tick (timed while the timer is
/// on). At level shutdown, while the entities still exist, the controller
/// drops what it owns and the parking table is cleared; the engine removes the
/// entities with the level.
/// </summary>
[SideService(Side.Server)]
public sealed class HordeService(IDescentModeState mode, IHordeLevelSource levels, IHordeSpawner spawner, IHordeClock clock,
                                 HordeParking parking, HordeCensus census, HordeTickTimer timer, ILog log,
                                 Director.IMarkerClearances clearances, Director.IHordeParty party, Nav.HordeNav nav, LevelMemory memory)
    : IGameLifecycle, IFrameLifecycle, IHostBootHook
{
    /// <summary>This level's seed as Booting gave it (hosted), until the level shuts down.</summary>
    private ulong? _bootSeed;

    /// <summary>A hosted level that was ready before Booting answered: its horde begins at the next tick after.</summary>
    private string? _waiting;

    public const int Order = ModStages.First + 500;

    public int LifecycleOrder => Order;

    public int FrameOrder => Order;

    /// <summary>This level's controller; null when the level has no horde.</summary>
    public HordeController? Current { get; private set; }

    /// <summary>Controllers made since the server started: one a level with a horde.</summary>
    public int ControllersMade { get; private set; }

    public void OnLevelReady(string mapName)
    {
        if (Current is not null)
            Drop();

        if (!mode.Active)
            return;

        if (!DescentLevelName.TryParse(mapName, out int depth, out ulong seed))
        {
            if (!LevelNames.IsLevel(mapName))
            {
                log.Msg($"[TF2Descent/Horde] {mapName} is not a level: no horde\n");
                return;
            }

            if (_bootSeed is not { } booted)
            {
                _waiting = mapName;
                log.Msg($"[TF2Descent/Horde] {mapName}: a hosted level; the horde waits for Booting's seed\n");
                return;
            }

            depth = LevelNames.Depth(mapName);
            seed = booted;
        }

        Begin(mapName, depth, seed);
    }

    /// <summary>Booting answered: a hosted level's horde rolls from its instance seed.</summary>
    public void OnBooted(BootInfo info) => _bootSeed = info.InstanceSeed;

    private void Begin(string mapName, int depth, ulong seed)
    {
        var level = levels.LevelFor(mapName, depth, seed);
        if (level is null)
        {
            log.Warning($"[TF2Descent/Horde] {mapName}: the level source has no level: no horde\n");
            return;
        }

        // The spawn director plans from each marker's clearance, which no level ships: measure it now (HO9).
        level = clearances.Measure(level);
        // A level left before keeps its roster (L27): the party size it was rolled for, and its dead stay dead.
        var kept = memory.Kept(mapName)?.Horde;
        int partySize = kept?.PartySize ?? party.PartySize();
        var (markers, inSolid) = clearances.Last;
        string again = kept is null ? "" : $" (kept from the last visit: {kept.Dead.Count} robots killed stay dead, kills go on from {kept.KillsTold})";
        log.Msg($"[TF2Descent/Horde] {mapName}: measured {markers} pack markers ({inSolid} in solid); the roster is rolled for a party of {partySize}{again}\n");

        int map = spawner.Edicts();
        var controller = spawner.Controller();
        if (controller is null)
        {
            log.Warning($"[TF2Descent/Horde] {mapName}: the engine refused the horde controller\n");
            return;
        }

        ControllersMade++;
        Current = controller;

        // The level's navigation first: the director posts no robot where its hull's floor does not join the level's (HO9).
        var navData = nav.BeginNow(mapName, level);
        if (!controller.Begin(level, clock.TicksPerSecond, partySize, clock.Tick, navData is null ? null : new Nav.NavHullReach(navData), kept))
        {
            Drop();
            return;
        }

        census.LevelReady(controller, map);
    }

    public void OnThink(float frameTime)
    {
        // A tick after Booting, so the level's own services have heard it first.
        if (_waiting is { } map && _bootSeed is { } seed && mode.Active)
        {
            _waiting = null;
            Begin(map, LevelNames.Depth(map), seed);
        }

        if (Current is not { Begun: true } controller)
            return;

        timer.Enter();
        nav.Tick();
        controller.Tick(clock.Tick);
        timer.Leave();
        census.Watch(controller);
    }

    public void OnLevelShutdownPreEntity()
    {
        Keep();
        Drop();
        _bootSeed = null;
        _waiting = null;
    }

    /// <summary>The level is left: what its horde keeps for the next visit (L27), when this process keeps levels.</summary>
    private void Keep()
    {
        if (Current is not { Begun: true, Roster: { } roster, Roll: not null } controller || memory.Leaving() is not { } kept)
            return;
        kept.Horde = KeptHorde.Of(kept.Horde, controller);
        int alive = 0;
        for (int i = 0; i < roster.Count; i++)
            if (roster.State(i) is not (TF2.Descent.Ai.Roster.RobotState.Dead or TF2.Descent.Ai.Roster.RobotState.Empty) && !roster.IsAlly(i))
                alive++;
        log.Msg($"[TF2Descent/Horde] {kept.Map} left: kept for re-entry, {kept.Horde.Dead.Count} robots killed stay dead, {alive} alive go back to their posts, {kept.Horde.KillsTold} kills told, a party of {kept.Horde.PartySize}\n");
    }

    private void Drop()
    {
        Current?.End();
        nav.End();
        Current = null;
        parking.Clear();
        census.Forget();
    }
}

/// <summary>
/// The horde's edicts against the engine's (plan_descent_logic section 2): the
/// pool's bodies and weapons, lent and parked, and the engine's count beside
/// the map's. One line at level ready, and a loud warning, once a level, when
/// the count passes the map's plus the run's 512.
/// </summary>
[SideService(Side.Server)]
public sealed class HordeCensus(IHordeSpawner spawner, HordeParking parking, ILog log)
{
    /// <summary>The edicts a level's run may add to its map's (the mine plan's budget).</summary>
    public const int RunBudget = 512;

    private int _checkEvery;

    /// <summary>The engine's edicts at level ready, before the horde made anything: the map's count.</summary>
    public int MapEdicts { get; private set; }

    /// <summary>The most the engine held since level ready.</summary>
    public int MaxEdicts { get; private set; }

    public bool OverBudget { get; private set; }

    /// <summary>The pool's own count, from the controller.</summary>
    public static (int Bodies, int Weapons, int Lent, int Parked) Pool(HordeController c) =>
        c.Bodies is { } b ? (c.BodiesMade, c.WeaponsMade, b.Lent, b.LastBody - b.Lent) : (0, 0, 0, 0);

    public void LevelReady(HordeController controller, int mapEdicts)
    {
        MapEdicts = mapEdicts;
        OverBudget = false;
        int now = spawner.Edicts();
        MaxEdicts = now;
        var roll = controller.Roll!;
        log.Msg($"[TF2Descent/Horde] level ready: {roll.Robots} robots in {roll.Packs} packs, {controller.BodiesMade} bodies, {controller.WeaponsMade} weapons, {now} entities (map {mapEdicts})\n");
        if (!roll.Dropped.IsEmpty)
            log.Warning($"[TF2Descent/Horde] {roll.Summary}\n");
        Check(now);
    }

    /// <summary>Reads the count once a second or so and remembers the most.</summary>
    public void Watch(HordeController controller)
    {
        if (++_checkEvery < 64)
            return;
        _checkEvery = 0;
        Check(spawner.Edicts());
    }

    public void Forget()
    {
        MapEdicts = 0;
        MaxEdicts = 0;
        OverBudget = false;
    }

    /// <summary>The census as one line.</summary>
    public string Line(HordeController controller)
    {
        int now = spawner.Edicts();
        Check(now);
        var (bodies, weapons, lent, parked) = Pool(controller);
        return $"census: entities {now} (map {MapEdicts}, most {MaxEdicts}, budget {MapEdicts + RunBudget}), bodies {bodies} (lent {lent}, parked {parked}), weapons {weapons}, parked entities {parking.Count}";
    }

    private void Check(int now)
    {
        if (now > MaxEdicts)
            MaxEdicts = now;
        if (OverBudget || MapEdicts == 0 || now <= MapEdicts + RunBudget)
            return;
        OverBudget = true;
        log.Warning($"[TF2Descent/Horde] OVER THE EDICT BUDGET: {now} entities, the map's {MapEdicts} plus {RunBudget} is {MapEdicts + RunBudget}\n");
    }
}
