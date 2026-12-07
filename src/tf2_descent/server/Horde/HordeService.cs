using System.Collections.Immutable;
using System.Globalization;

using SourceSharp.Abi;
using SourceSharp.Host.Sdk;
using SourceSharp.Server;

using TF2.Descent.Server.Level;

using TF2.Descent.Server.Mode;
using TF2.Descent.Shared;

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
///
/// <para>
/// <b>A hot reload</b> (plan_descent_logic L35) carries the level's horde rather than ending it:
/// the controller's images and numbers, and its bodies and weapons by handle
/// (<see cref="ISaveCustom"/>); the reloaded build's <see cref="OnLevelCarried"/> resumes the
/// horde over them (<see cref="HordeController.Resume"/>), so every robot goes on from where it
/// stood, an alerted one still hunting.
/// </para>
/// </summary>
[HotReload(HotReload.Carried, "the roster's and pool's images, bodies and weapons by handle")]
[SideService(Side.Server)]
public sealed class HordeService(IDescentModeState mode, IHordeLevelSource levels, IHordeSpawner spawner, IHordeClock clock,
                                 HordeParking parking, HordeCensus census, HordeTickTimer timer, ILog log,
                                 Director.IMarkerClearances clearances, Director.IHordeParty party, Nav.HordeNav nav, LevelMemory memory,
                                 IEntityDirectory directory)
    : IGameLifecycle, IFrameLifecycle, IHostBootHook, ISaveCustom
{
    /// <summary>What the reload before carried, until the level is carried: the horde to resume.</summary>
    private Carried? _carried;

    private sealed record Carried(string Map, int Depth, ulong Seed, int MapEdicts, HordeCarry Horde, EntityHandle Controller,
                                  EntityHandle[] Bodies, EntityHandle[] Weapons);

    /// <summary>The map the horde was begun for (what a reload names it by).</summary>
    private string? _map;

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
        _map = mapName;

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
        _carried = null;
        _map = null;
    }

    //-------------------------------------------------------------------------
    // A hot reload (plan_descent_logic L35)
    //-------------------------------------------------------------------------

    void ISaveCustom.OnSave(ISaveWriter writer)
    {
        writer.Write("controllersMade", ControllersMade);
        if (_bootSeed is { } boot)
            writer.Write("bootSeed", boot.ToString(CultureInfo.InvariantCulture));
        if (_waiting is { } waiting)
            writer.Write("waiting", waiting);
        if (Current is not { Begun: true, Level: { } level, Bodies: { } bodies } controller || _map is not { } map
            || controller.Carry() is not { } carry)
            return;

        writer.Write("map", map);
        writer.Write("depth", level.Depth);
        writer.Write("seed", level.Seed.ToString(CultureInfo.InvariantCulture));
        writer.Write("mapEdicts", census.MapEdicts);
        writer.Write("party", carry.PartySize);
        writer.Write("firstKill", carry.FirstKill.ToString(CultureInfo.InvariantCulture));
        writer.Write("bodiesMade", carry.BodiesMade);
        writer.Write("weaponsMade", carry.WeaponsMade);
        writer.Write("roster", Convert.ToBase64String(carry.Roster));
        writer.Write("pool", Convert.ToBase64String(carry.Pool));
        writer.Write("controller", controller.Handle);
        if (carry.Kept is { } kept)
        {
            writer.Write("keptParty", kept.PartySize);
            writer.Write("keptKills", kept.KillsTold.ToString(CultureInfo.InvariantCulture));
            writer.Write("keptDead", string.Join(";", kept.Dead.Select(d => string.Create(CultureInfo.InvariantCulture, $"{d.Room},{d.Marker},{d.Seed}"))));
        }

        for (int b = 1; b <= bodies.LastBody; b++)
        {
            var body = bodies.Body(b);
            writer.AddRow().Set("body", b).Set("handle", body.Handle).Set("weapon", body.Weapon?.Handle ?? EntityHandle.None);
        }
    }

    void ISaveCustom.OnRestore(ISaveReader reader)
    {
        ControllersMade = reader.ReadInt("controllersMade");
        if (reader.Has("bootSeed") && ulong.TryParse(reader.ReadString("bootSeed"), NumberStyles.None, CultureInfo.InvariantCulture, out ulong boot))
            _bootSeed = boot;
        if (reader.Has("waiting"))
            _waiting = reader.ReadString("waiting");
        if (!reader.Has("map"))
            return;

        KeptHorde? kept = null;
        if (reader.Has("keptParty"))
        {
            var dead = ImmutableHashSet.CreateBuilder<KeptRobot>();
            foreach (string d in reader.ReadString("keptDead").Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = d.Split(',');
                dead.Add(new KeptRobot(int.Parse(p[0], CultureInfo.InvariantCulture), int.Parse(p[1], CultureInfo.InvariantCulture),
                                       ulong.Parse(p[2], CultureInfo.InvariantCulture)));
            }
            kept = new KeptHorde(reader.ReadInt("keptParty"), dead.ToImmutable(), uint.Parse(reader.ReadString("keptKills"), CultureInfo.InvariantCulture));
        }

        var horde = new HordeCarry(reader.ReadInt("party"), kept, uint.Parse(reader.ReadString("firstKill"), CultureInfo.InvariantCulture),
                                   Convert.FromBase64String(reader.ReadString("roster")), Convert.FromBase64String(reader.ReadString("pool")),
                                   reader.ReadInt("bodiesMade"), reader.ReadInt("weaponsMade"));
        int last = reader.Rows.Count == 0 ? 0 : reader.Rows.Max(r => r.GetInt("body"));
        var bodies = new EntityHandle[last + 1];
        var weapons = new EntityHandle[last + 1];
        foreach (var row in reader.Rows)
        {
            int b = row.GetInt("body");
            bodies[b] = reader.Resolve(row.GetHandle("handle"));
            weapons[b] = reader.Resolve(row.GetHandle("weapon"));
        }

        _carried = new Carried(reader.ReadString("map"), reader.ReadInt("depth"),
                               ulong.Parse(reader.ReadString("seed"), CultureInfo.InvariantCulture), reader.ReadInt("mapEdicts"), horde,
                               reader.ReadHandle("controller"), bodies, weapons);
    }

    /// <summary>The reloaded build under the level: the carried horde resumes, over the bodies the build before made.</summary>
    public void OnLevelCarried(string mapName)
    {
        if (_carried is not { } carried)
            return;
        _carried = null;
        if (!mode.Active || !string.Equals(carried.Map, mapName, StringComparison.OrdinalIgnoreCase))
            return;
        Resume(carried);
    }

    private void Resume(Carried carried)
    {
        var level = levels.LevelFor(carried.Map, carried.Depth, carried.Seed);
        if (level is null)
        {
            log.Warning($"[TF2Descent/Horde] {carried.Map}: the level source has no level: the carried horde is not resumed\n");
            return;
        }

        level = clearances.Measure(level);
        var bodies = new RobotBody[carried.Bodies.Length];
        var weapons = new RobotWeapon[carried.Weapons.Length];
        for (int b = 1; b < bodies.Length; b++)
        {
            bodies[b] = directory.Get<RobotBody>(carried.Bodies[b])!;
            weapons[b] = directory.Get<RobotWeapon>(carried.Weapons[b])!;
        }

        var controller = directory.Get<HordeController>(carried.Controller) ?? spawner.Controller();
        if (controller is null)
        {
            log.Warning($"[TF2Descent/Horde] {carried.Map}: the engine refused the horde controller: the carried horde is not resumed\n");
            return;
        }

        var navData = nav.BeginNow(carried.Map, level);
        if (!controller.Resume(level, clock.TicksPerSecond, clock.Tick, carried.Horde, bodies, weapons,
                               navData is null ? null : new Nav.NavHullReach(navData)))
        {
            nav.End();
            return;
        }

        Current = controller;
        _map = carried.Map;
        census.Carried(carried.MapEdicts);
        var roster = controller.Roster!;
        int embodied = 0, dead = 0;
        for (int i = 0; i < roster.Count; i++)
        {
            if (roster.State(i) == TF2.Descent.Ai.Roster.RobotState.Embodied)
                embodied++;
            else if (roster.State(i) == TF2.Descent.Ai.Roster.RobotState.Dead)
                dead++;
        }
        log.Msg($"[TF2Descent/Horde] {carried.Map}: the horde carried across the reload: {roster.Count} robots ({embodied} embodied, {dead} dead), {controller.Bodies!.Lent} bodies lent of {controller.Pool!.LastBody}\n");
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
[HotReload(HotReload.Rebuilt, "the map's count carried, the most read again", By = typeof(TF2.Descent.Server.Horde.HordeService))]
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

    /// <summary>A hot reload resumed the level's horde: the map's count as the level ready read it, carried.</summary>
    public void Carried(int mapEdicts)
    {
        MapEdicts = mapEdicts;
        OverBudget = false;
        MaxEdicts = spawner.Edicts();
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
