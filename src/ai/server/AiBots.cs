using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Server.Interop;
using SourceSharp.Shared;
using SourceSharp.Ai.Server;
using SourceSharp.Ai.Server.Nav;

namespace SourceSharp.Ai.Server;

/// <summary>A moment a player would recognise (§5.5): "revenge" on someone it held a grudge against, "spot" for someone found at the corner it pre-aimed, "friendly_fire" for a teammate's hit (plan_bots_teams_tf2 B.3).</summary>
public readonly record struct BotMoment(int Slot, string Kind, ActorId Other);

/// <summary>
/// One bot the binding plays: its actor, its name and its skills.
/// <see cref="SeedIndex"/> names its seeds in the match (its appearance, motion
/// and brain): the same when the roster brings it back after a map change.
/// </summary>
public readonly record struct AiBot(ActorId Id, string Name, SkillProfile Skills)
{
    public int SeedIndex { get; init; }
}

/// <summary>
/// The HL2MP binding's bots (plan_hl2mp_ai §3.1, Phase 3 step 4): adds them as
/// engine clients through <see cref="IBotPlayers"/>, plays each through the
/// <see cref="BotCommandApplier"/> once per tick before the entities think,
/// and follows the core's view of who is still connected. No brain yet: a bot
/// holds, unless a scripted drive (<c>ai_bot_drive</c>, the nav-free live
/// check) gives it an intent.
/// </summary>
[SideService(Side.Server)]
public sealed class AiBots : IFrameLifecycle
{
    /// <summary>The match seed every bot's stream is drawn from (a convar later).</summary>
    public const ulong MatchSeed = 0x5EED_0001UL;

    private readonly IBotPlayers _players;
    private readonly IEngineFrame _frame;
    private readonly ILog _log;
    private readonly IBotSelf _self;
    private readonly BotCommandApplier _applier;
    private readonly IAiNavigation _nav;
    private readonly IBotGame _game;
    private readonly List<AiBot> _bots = new();
    private readonly List<Drive> _drives = new();
    private readonly List<Goto> _gotos = new();
    private readonly WeaponCatalog _weapons;
    private readonly IBotInventory _inventory;
    private readonly IBotNameSource _names;
    private readonly IScoreboardTags _tags;

    /// <summary>Mixed into the match seed for a bot's name, so the name and the bot's other draws are separate streams.</summary>
    public const ulong NameSalt = 0x4E41_4D45UL;
    private int _serial;
    private int _seq;

    public AiBots(IBotPlayers players, IPlayerCommandRunner runner, IEnginePlayers enginePlayers, IEngineEntities entities,
                     WeaponCatalog weapons, IEngineFrame frame, IAiNavigation nav, IBotGame game, IBotInventory inventory,
                     IBotNameSource names, IScoreboardTags tags, ILog log, SourceSharp.Ai.Server.Senses.ServerAiSession? ai = null,
                     IEngineNetworking? networking = null, AiMainBudget? budget = null, IBotClientCommand? commands = null,
                     IPlayerStances? stances = null, INavLinkReports? linkReports = null, INavRouteReports? routeReports = null)
    {
        _ai = ai;
        _linkReports = linkReports;
        _routeReports = routeReports;
        _budget = budget;
        _nav = nav;
        _game = game;
        _names = names;
        _tags = tags;
        _weapons = weapons;
        _players = players;
        _frame = frame;
        _log = log;
        _self = new EngineBotSelf(enginePlayers, entities, weapons, inventory, networking, stances);
        _inventory = inventory;
        _applier = new BotCommandApplier(runner, _self, _cpu, game.Abilities, commands, game.Programs);
    }

    /// <summary>Before the entities think, so a bot's command runs in the same frame stage order every tick.</summary>
    public int FrameOrder => ModStages.First + 500;

    public IReadOnlyList<AiBot> Bots => _bots;

    /// <summary>Counts every change to <see cref="Bots"/>, so a reader keeps up with a compare.</summary>
    public int Version { get; private set; }

    public BotCommandApplier Applier => _applier;

    /// <summary>
    /// Adds a bot with <paramref name="skills"/>, called <paramref name="name"/>
    /// as given, or, with none, a name drawn from the pools by its most
    /// distinctive trait (§3.5.1); its skill label goes on the scoreboard
    /// beside the name. Answers null, or why not.
    /// </summary>
    public string? Add(string? name, SkillProfile skills)
    {
        if (AddRefusal is { } refused)
            return refused;

        int serial = _serial + 1;
        if (name is null && DrawName(skills, serial, _bots.Select(b => b.Name), out name) is { } unnamed)
            return unnamed;
        return Add(name!, skills, serial, out _);
    }

    /// <summary>No navigation, no bot (plan_hl2mp_ai §6.3): the same line the level load printed; null when bots can be added.</summary>
    public string? AddRefusal => _nav.Refusal;

    /// <summary>Whether the level's navigation is being built: a bot waits for it rather than being refused (plan_bots_teams_tf2 E.3).</summary>
    public bool NavBuilding => _nav.Building;

    /// <summary>The navigation's count of sets: a bot refused for none is asked again when it moves.</summary>
    public int NavVersion => _nav.Version;

    /// <summary>
    /// A name for a bot with <paramref name="skills"/> from the pools, by its
    /// most distinctive trait (§3.5.1), drawn from the seed
    /// <paramref name="seedIndex"/> names, apart from every one of
    /// <paramref name="taken"/>. Answers null, or why not.
    /// </summary>
    public string? DrawName(SkillProfile skills, int seedIndex, IEnumerable<string> taken, out string? name)
    {
        name = null;
        if (_names.Pools is not { } pools)
            return _names.Refusal;
        name = BotNamer.Name(pools, skills, AiRandom.SeedFor(MatchSeed ^ NameSalt, seedIndex), new HashSet<string>(taken, StringComparer.OrdinalIgnoreCase));
        return null;
    }

    /// <summary>
    /// Adds a bot called <paramref name="name"/> whose seeds are
    /// <paramref name="seedIndex"/>'s (the roster's: the same when it comes
    /// back); <paramref name="id"/> is its actor; a bot joining a fixed <paramref name="team"/>
    /// dresses in that team's models (plan_bots_teams_tf2 B.6) and is added for that team,
    /// so the mode puts it there at its first spawn rather than on the auto-assigned team
    /// it would then have to switch from (a switch kill). Answers null, or why not.
    /// </summary>
    public string? Add(string name, SkillProfile skills, int seedIndex, out ActorId id, int team = 0, int teamCount = 2)
    {
        id = ActorId.None;
        if (AddRefusal is { } refused)
            return refused;
        int serial = _serial + 1;
        var stream = new AiRandom(AiRandom.SeedFor(MatchSeed, seedIndex));
        EntityHandle player = _players.Add(name, _game.UserInfo(stream, team, teamCount), out string refusal, team);
        if (player == EntityHandle.None)
            return refusal;

        BotPlayer made = _players.Bots.Last(b => b.Player == player);
        _serial = serial;
        id = new ActorId(made.EntIndex, serial);
        MotionParams motion = _ai?.Session.Curves is { } curves ? MotionCurves.For(skills, curves.For(skills)) : MotionCurves.Scripted;
        _applier.Add(id, player, motion, stream.NextUInt64());
        _bots.Add(new AiBot(id, made.Name, skills) { SeedIndex = seedIndex });
        Added++;
        Version++;
        string label = BotSkillLabel.For(skills);
        _tags.Set(player, label);
        _log.Msg($"[SourceSharp/Ai] bot {made.Name} {label} added: client {made.EntIndex}, {skills.Name} ({skills.Spent} points, {skills.StyleName})\n");
        return null;
    }

    /// <summary>The bots this composition made a client for: <c>ai.bots.added</c>.</summary>
    public int Added { get; private set; }

    /// <summary>The bots it found in the slots after a hot reload: <c>ai.bots.adopted</c>.</summary>
    public int Adopted { get; private set; }

    /// <summary>The engine's bots as the core knows them, whether or not this binding plays them.</summary>
    public IReadOnlyList<BotPlayer> InGame => _players.Bots;

    /// <summary>
    /// Plays a bot already in the game (a hot reload left it there): the same
    /// slot and entity, a new brain, seeded as <see cref="Add(string, SkillProfile, int, out ActorId)"/>
    /// seeds one. Answers null, or why not; then nothing plays it.
    /// </summary>
    public string? Adopt(BotPlayer live, string name, SkillProfile skills, int seedIndex, out ActorId id)
    {
        id = ActorId.None;
        if (AddRefusal is { } refused)
            return refused;
        var stream = new AiRandom(AiRandom.SeedFor(MatchSeed, seedIndex));
        _game.UserInfo(stream, 0, 2);   // its draws, so the motion's seed is the one it had
        id = new ActorId(live.EntIndex, ++_serial);
        MotionParams motion = _ai?.Session.Curves is { } curves ? MotionCurves.For(skills, curves.For(skills)) : MotionCurves.Scripted;
        _applier.Add(id, live.Player, motion, stream.NextUInt64());
        _bots.Add(new AiBot(id, live.Name.Length > 0 ? live.Name : name, skills) { SeedIndex = seedIndex });
        Adopted++;
        Version++;
        string label = BotSkillLabel.For(skills);
        _tags.Set(live.Player, label);
        _log.Msg($"[SourceSharp/Ai] bot {name} {label} back after a reload: client {live.EntIndex}, {skills.Name} ({skills.Spent} points)\n");
        return null;
    }

    /// <summary>Ends a bot this binding does not play; false when the core does not know it.</summary>
    public bool Kick(BotPlayer live, string reason) => _players.Kick(live.Player, reason);

    /// <summary>Kicks the bot <paramref name="id"/>, saying <paramref name="reason"/>; false when it is not in the game.</summary>
    public bool Kick(ActorId id, string reason)
    {
        EntityHandle player = _applier.PlayerOf(id);
        return player != EntityHandle.None && _players.Kick(player, reason);
    }

    /// <summary>Kicks the bot called <paramref name="name"/>, or every bot for "all"; answers how many.</summary>
    public int Kick(string name)
    {
        int kicked = 0;
        foreach (AiBot bot in _bots.ToArray())
        {
            if (name != "all" && !string.Equals(bot.Name, name, StringComparison.OrdinalIgnoreCase))
                continue;
            EntityHandle player = _applier.PlayerOf(bot.Id);
            if (player != EntityHandle.None && _players.Kick(player, "kicked by ai_bot_kick"))
                kicked++;
        }

        return kicked;
    }

    /// <summary>
    /// Drives the bot called <paramref name="name"/> for <paramref name="seconds"/>:
    /// it faces <paramref name="yaw"/> and runs toward a point far along it.
    /// Through the applier and the real movement, with no nav.
    /// </summary>
    public string? DriveFor(string name, float yaw, float seconds)
    {
        int at = _bots.FindIndex(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));
        if (at < 0)
            return $"no bot called '{name}'";

        AiBot bot = _bots[at];
        EntityHandle player = _applier.PlayerOf(bot.Id);
        BotSelfFacts start = _self.Read(player);
        int ticks = Math.Max(1, (int)MathF.Round(seconds / 0.015f));
        _drives.RemoveAll(d => d.Bot == bot.Id);
        float rad = yaw * (MathF.PI / 180f);
        var dir = new AiVector(MathF.Cos(rad), MathF.Sin(rad), 0f);
        _drives.Add(new Drive(bot.Id, bot.Name, _frame.TickCount() + ticks, start.Origin, seconds,
                              start.Origin + dir * 4000f, start.Eye + dir * 4000f));
        return null;
    }

    /// <summary>
    /// Sends the bot called <paramref name="name"/> along a flow field to
    /// <paramref name="target"/> (plan_hl2mp_ai Phase 3 step 5): it holds
    /// <c>Follow</c> to the cell that touches the point, logs its arrival, and
    /// logs what it picks up there.
    /// </summary>
    public string? GoTo(string name, AiVector target, string? pickup)
    {
        if (_nav.Current is not { } nav)
            return _nav.Refusal ?? "no navigation";
        int at = _bots.FindIndex(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));
        if (at < 0)
            return $"no bot called '{name}'";

        AiBot bot = _bots[at];
        if (_nav.ObstaclesFor(_applier.PlayerOf(bot.Id)) is not { } obstacles)
            return _nav.Refusal ?? "no navigation";
        BotSelfFacts self = _self.Read(_applier.PlayerOf(bot.Id));
        NavGraph graph = nav.Nav.Graph;
        CellId objective = CellId.None;
        var field = new FlowField();
        CellId from = graph.FindCell(self.Origin + new AiVector(0f, 0f, 1f));
        // Over the props a player can shove, as the follower goes when there is no
        // other way: a bot behind one had every goal refused (live, dm_lockdown).
        NavObstacleState shoved = obstacles.Shoved();
        foreach (CellId c in NavPoints.CellsNear(graph, target, ClearanceClass.Crouch).Take(8))
        {
            field.Build(graph, c, ClearanceClass.Crouch, shoved);
            if (!from.IsValid || float.IsFinite(field.CostAt(from.Index)))
            {
                objective = c;
                break;
            }
        }

        if (!objective.IsValid)
            return $"no cell reaches ({target.X:F0} {target.Y:F0} {target.Z:F0}) from the bot";

        var follower = new NavFollower(graph, objective, target, ClearanceClass.Crouch, obstacles);
        follower.Rebuild();
        _gotos.RemoveAll(g => g.Bot == bot.Id);
        _drives.RemoveAll(d => d.Bot == bot.Id);
        int tick = _frame.TickCount();
        _gotos.Add(new Goto(bot.Id, bot.Name, follower, pickup, tick, tick, float.PositiveInfinity, Weapons(_applier.PlayerOf(bot.Id))));
        _log.Msg(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"[SourceSharp/Ai] bot {bot.Id.Serial} ({bot.Name}) follows the field to cell {objective.Index} at ({target.X:F0} {target.Y:F0} {target.Z:F0}), "
            + $"{follower.Objective.Index}: cost {(from.IsValid ? field.CostAt(from.Index) : float.NaN):F0} from ({self.Origin.X:F0} {self.Origin.Y:F0} {self.Origin.Z:F0})\n"));
        return null;
    }

    /// <summary>The player of the bot called <paramref name="name"/> (any case), or <see cref="EntityHandle.None"/> with no such bot.</summary>
    public EntityHandle PlayerNamed(string name)
    {
        int at = _bots.FindIndex(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));
        return at < 0 ? EntityHandle.None : _applier.PlayerOf(_bots[at].Id);
    }

    /// <summary>
    /// A scripted action for the bot called <paramref name="name"/> (the
    /// scenario harness's, §6.6): fire for <paramref name="seconds"/>, stand
    /// doing nothing for as long (<see cref="ActionKind.None"/>), or a one-shot
    /// reload or weapon select, holding where it stands and looking where it
    /// looks, or at <paramref name="lookAt"/> when given (a scenario's aim that a
    /// view read just after a teleport cannot give: the eye can still be the old).
    /// </summary>
    public string? Act(string name, ActionKind kind, float seconds, int slot, AiVector? lookAt = null)
    {
        int at = _bots.FindIndex(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));
        if (at < 0)
            return $"no bot called '{name}'";
        AiBot bot = _bots[at];
        AiVector looks = ScriptedLook(_self.Read(_applier.PlayerOf(bot.Id)), lookAt);
        int tick = _frame.TickCount();
        int until = tick + (kind is ActionKind.Fire or ActionKind.None ? Math.Max(1, (int)MathF.Round(seconds / 0.015f)) : 2);
        _acts.RemoveAll(a => a.Bot == bot.Id);
        _gotos.RemoveAll(g => g.Bot == bot.Id);
        _drives.RemoveAll(d => d.Bot == bot.Id);
        _acts.Add(new ScriptedAct(bot.Id, until, looks, kind switch
        {
            ActionKind.Fire => new ActionIntent(ActionKind.Fire, FireStyle.Tap, 0, 0),
            ActionKind.None => ActionIntent.None,
            _ => new ActionIntent(kind, FireStyle.Tap, slot, ++_oneShot),
        }));
        return null;
    }

    /// <summary>Where a scripted act looks: at <paramref name="lookAt"/> when given, else 1,000 u along the view from the eye.</summary>
    public static AiVector ScriptedLook(in BotSelfFacts self, AiVector? lookAt)
    {
        float yaw = self.View.Yaw * (MathF.PI / 180f), pitch = self.View.Pitch * (MathF.PI / 180f);
        return lookAt ?? self.Eye + new AiVector(MathF.Cos(yaw) * MathF.Cos(pitch), MathF.Sin(yaw) * MathF.Cos(pitch), -MathF.Sin(pitch)) * 1000f;
    }

    private readonly List<ScriptedAct> _acts = new();
    private int _oneShot;

    private void Acting(Tick tick)
    {
        for (int i = _acts.Count - 1; i >= 0; i--)
        {
            ScriptedAct a = _acts[i];
            if (tick.Value >= a.UntilTick)
            {
                _acts.RemoveAt(i);
                continue;
            }

            var look = new LookIntent(LookKind.Point, a.LookAt, ActorId.None, AimPoint.Body, 0f, 0);
            var intent = new IntentCommand(a.Bot, tick, ++_seq, tick + IntentCommand.LifetimeTicks, MoveIntent.Hold, look, a.Action, default);
            _applier.Submit(in intent);
        }
    }

    private readonly record struct ScriptedAct(ActorId Bot, int UntilTick, AiVector LookAt, ActionIntent Action);

    /// <summary>The weapons a player holds, by class.</summary>
    private HashSet<string> Weapons(EntityHandle player) => new(_inventory.Held(player), StringComparer.Ordinal);

    /// <summary>How often a follower says where it is (2 s).</summary>
    public const int ProgressTicks = 133;

    /// <summary>How long a follower may make no progress before it says it is stuck.</summary>
    public const int StuckTicks = BrainDriver.StuckTicks;

    private readonly int[] _stuckLines = new int[SourceSharp.Ai.Server.Senses.VisionPass.Slots];

    /// <summary>The stuck lines said of the bot in <paramref name="slot"/> since this service was made (the A/B harness's count, not a log scrape).</summary>
    public int StuckLines(int slot) => (uint)slot < (uint)_stuckLines.Length ? _stuckLines[slot] : 0;

    public void OnPreThink(float frameTime)
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        double cpuStart = _cpu?.Invoke() ?? 0d;
        _budget?.Begin(_ai?.Sync ?? false);
        MainThreadBudget? budget = _budget?.Current;
        Follow();
        var tick = new Tick(_frame.TickCount());
        Steer(tick);
        Walk(tick);
        Acting(tick);
        TakeDrives(tick);
        _applier.ApplyTick(tick, frameTime > 0f ? frameTime : 0.015f, budget);
        double handStart = budget?.Now ?? 0d;
        HandDrives(tick);
        budget?.Charge(budget.Now - handStart);
        double all = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMicroseconds;
        _runUs[_applySamples % ApplyWindow] = _applier.RunMicrosLastTick;
        _applyCpuUs[_applySamples % ApplyWindow] = (_cpu is null ? all : _cpu() - cpuStart) - _applier.RunCpuMicrosLastTick;
        _applyUs[_applySamples++ % ApplyWindow] = all - _applier.RunMicrosLastTick;
    }

    private readonly double[] _runUs = new double[ApplyWindow];

    /// <summary>The bots' commands run as players, a 300-tick mean in microseconds: <c>ai.run.us</c>.</summary>
    public double RunMeanUs => Mean(_runUs);

    private double Mean(double[] window)
    {
        int n = Math.Min(_applySamples, ApplyWindow);
        double sum = 0;
        for (int i = 0; i < n; i++)
            sum += window[i];
        return n == 0 ? 0 : sum / n;
    }

    private const int ApplyWindow = 300;
    private readonly double[] _applyUs = new double[ApplyWindow];
    private readonly double[] _applyCpuUs = new double[ApplyWindow];
    private readonly Func<double>? _cpu = SourceSharp.Ai.Server.Senses.ThreadCpuClock.Micros();
    private int _applySamples;

    /// <summary>
    /// The main thread's apply (the intents taken back, the followers, the
    /// motion model, each bot's command made), a 300-tick mean in
    /// microseconds: <c>ai.apply.us</c>. The commands' run as players is
    /// <see cref="RunMeanUs"/>.
    /// </summary>
    public double ApplyMeanUs => Mean(_applyUs);

    /// <summary>The same in the main thread's own CPU time: <c>ai.main.cpu.us</c>'s third part.</summary>
    public double ApplyCpuMeanUs => Mean(_applyCpuUs);

    private readonly SourceSharp.Ai.Server.Senses.ServerAiSession? _ai;
    private readonly AiMainBudget? _budget;

    // What each bot's follower says of its route's next link, handed to the game's brains (lane G5c-2b); null without links.
    private readonly INavLinkReports? _linkReports;
    private readonly INavRouteReports? _routeReports;

    // A scripted walk's ladders (ai_bot_goto): a dev command's, on the main thread. The brains' drivers are the lanes'.
    private readonly BrainDriver _scripted = new();

    /// <summary>The living players and where they are, as of the senses' last tick: who a bot walks into. Never changed once set, so a step may hold it.</summary>
    public IReadOnlyList<NearbyPlayer> Players { get; set; } = [];

    /// <summary>Whether the brains drive the bots (<c>ai_think</c>); a scripted act, drive or walk overrides a bot's brain while it lasts.</summary>
    public bool Thinking { get; set; } = true;

    /// <summary>The bot's scripted walk (<c>ai_bot_goto</c>) if it has one, which overrides its brain; for the debug views.</summary>
    public NavFollower? ScriptedFollowerOf(int slot)
    {
        foreach (Goto g in _gotos)
        {
            if (g.Bot.Slot == slot)
                return g.Follower;
        }

        return null;
    }

    /// <summary>
    /// Each bot's newest finished drive step, carried out for this tick (§2.3):
    /// its command submitted and what it found said. One still on a worker
    /// leaves the bot its last command, its keys held (<see cref="BotCommandApplier.Late"/>).
    /// </summary>
    private void TakeDrives(Tick tick)
    {
        if (_ai is null)
            return;
        foreach (AiBot bot in _bots)
        {
            DriveTaken taken = _ai.Drives.Take(bot.Id, out DriveOutput step, out BotSelfFacts self);
            if (taken == DriveTaken.None || !Thinking || Scripted(bot.Id))
                continue;
            if (taken != DriveTaken.Fresh)
            {
                if (taken == DriveTaken.Faulted)
                    _log.Warning($"[SourceSharp/Ai] a drive step threw: {_ai.Drives.LastFault}\n");
                _applier.Late(bot.Id);
                continue;
            }

            IntentCommand now = step.Command with { Seq = ++_seq };
            _wantedBreakable[bot.Id.Slot] = step.BreakableCell;
            _linkReports?.Note(bot.Id, step.Command.FromTick, step.Link);
            _routeReports?.Dashes(bot.Id, step.Command.FromTick, step.Dashes);
            _applier.Submit(in now);
            SayLadder(bot.Id, bot.Name, self, tick);
            SayJump(bot.Id, bot.Name, now.Move.Kind, tick, self);
            if (step.Unreachable is { } goal && _ai.Session.World is { } world)
                ForgetPickupsAt(bot.Id, goal, tick, world);
            if (step.StuckLine is { } stuck)
            {
                _log.Msg($"[SourceSharp/Ai] bot {bot.Id.Serial} ({bot.Name}) {stuck}, tick {tick.Value}\n");
                _stuckLines[bot.Id.Slot]++;
            }
            if (_ai.Session.LastDoing(bot.Id.Slot) is { } doing)
            {
                if (LogThink)
                    SayDoing(bot, doing, self.Origin, tick);
                NoteMoment(bot, doing, tick);
                _applier.SetStreakReaction(bot.Id, doing.StreakReactionMs);
                SayStreak(bot, doing, tick);
            }
        }
    }

    /// <summary>
    /// Each bot's next drive step, on its lane (§2.7): what only the main
    /// thread can read is read here, after its command has run, so the step
    /// starts from where the bot now stands and has the rest of the frame.
    /// A bot whose last step is still running gets none this tick.
    /// </summary>
    private void HandDrives(Tick tick)
    {
        if (_ai is null || !Thinking)
            return;
        // The steps the pool has finished, in hand-over order: the newest intents.
        _ai.Session.Drain();
        NavGraph? graph = _nav.Current?.Nav.Graph;
        IReadOnlyList<AiVector> ladders = _nav.Current?.Entities.Ladders ?? [];
        IBreakableAim? breakables = _nav.Breakables;
        _ai.Drives.Hold();
        foreach (AiBot bot in _bots)
        {
            if (Scripted(bot.Id) || !_ai.Session.TryLatestIntent(bot.Id.Slot, out IntentCommand brain) || brain.Bot != bot.Id || _ai.Drives.Busy(bot.Id.Slot))
                continue;
            EntityHandle player = _applier.PlayerOf(bot.Id);
            if (player == EntityHandle.None)
                continue;
            // A bot whose commands wait for the budget has not moved since it was read.
            BotSelfFacts self = _applier.WaitingOf(bot.Id) > 0 ? _applier.LastFactsOf(bot.Id) : _self.Read(player);
            BreakableSight sight = BreakableSight.None;
            if (breakables is not null && _wantedBreakable.TryGetValue(bot.Id.Slot, out int wanted) && wanted >= 0)
                sight = new BreakableSight(wanted, breakables.TryAim(wanted, self.Origin + new AiVector(0f, 0f, BrainDriver.EyeHeight), player, out AiVector point), point);
            var input = new DriveInput(brain, self.Origin, tick, graph, _nav.ObstaclesFor(player), self.OnLadder, self.View, player, ladders, Players, breakables is not null, sight,
                                      _game.View.Frozen(player));
            _ai.Drives.Hand(in input, in self);
        }

        _ai.Drives.Flush();
    }

    private readonly Dictionary<int, int> _wantedBreakable = new();

    /// <summary>How near a goal out of reach a pickup is that goal, across and up.</summary>
    public const float PickupAtGoal = 32f;

    /// <summary>A goal the bot cannot get to, if it is a pickup, is no pickup for now: told as seeing it gone, until it sees it there again.</summary>
    private void ForgetPickupsAt(ActorId bot, AiVector goal, Tick tick, MemoryWorld world)
    {
        foreach (ItemSpawn item in world.Map.Items)
        {
            if (item.Position.DistanceTo(goal) <= PickupAtGoal)
                _ai!.Session.Push(AiEvent.ItemSeen(bot, tick, item.Index, false));
        }
    }

    /// <summary>Whether streaks can start, as <c>ai_bot_streaks</c> says (§5.5): told to each brain by the senses.</summary>
    public bool Streaks { get; set; } = true;

    /// <summary>Whether each change of a bot's branch, leaf or verdict is written to the console (<c>ai_think_log</c>).</summary>
    public bool LogThink { get; set; }

    private readonly Dictionary<int, (string, string, string)> _said = new();

    private readonly Dictionary<int, int> _momentSeen = new();
    private readonly List<BotMoment> _moments = new();

    /// <summary>How many moments wait for a reader before the oldest goes: chat may be off.</summary>
    public const int MomentsKept = 16;

    /// <summary>The grudge and habit moments since the last read, oldest first (§5.5): chat's to take.</summary>
    public IReadOnlyList<BotMoment> TakeMoments()
    {
        if (_moments.Count == 0)
            return [];
        BotMoment[] all = [.. _moments];
        _moments.Clear();
        return all;
    }

    private readonly Dictionary<int, string> _streakSaid = new();

    /// <summary>The streaks begun since the game started (§5.5): the inspector's counters.</summary>
    public int HotStreaks { get; private set; }

    public int ColdStreaks { get; private set; }

    /// <summary>Each streak's start and end, in the console with what it did to the aim (§5.5).</summary>
    private void SayStreak(AiBot bot, in DoingRecord d, Tick tick)
    {
        _streakSaid.TryGetValue(bot.Id.Slot, out string? said);
        if (string.Equals(said ?? "", d.Streak, StringComparison.Ordinal))
            return;
        _streakSaid[bot.Id.Slot] = d.Streak;
        HotStreaks += d.Streak == "hot" ? 1 : 0;
        ColdStreaks += d.Streak == "cold" ? 1 : 0;
        _log.Msg(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"[SourceSharp/Ai] streak {tick.Value} {bot.Name}: {(d.Streak.Length == 0 ? "over" : d.Streak)}, aim error {d.StreakAimErrorDeg:F2} deg, reaction {d.StreakReactionMs:F0} ms, recognition {d.StreakRecognizeSeconds:F2} s\n"));
    }

    private void NoteMoment(AiBot bot, in DoingRecord d, Tick tick)
    {
        _momentSeen.TryGetValue(bot.Id.Slot, out int seen);
        if (d.MomentSeq == seen || d.MomentKind.Length == 0)
            return;
        _momentSeen[bot.Id.Slot] = d.MomentSeq;
        if (_moments.Count == MomentsKept)
            _moments.RemoveAt(0);
        _moments.Add(new BotMoment(bot.Id.Slot, d.MomentKind, d.MomentOther));
        _log.Msg(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"[SourceSharp/Ai] moment {tick.Value} {bot.Name}: {d.MomentKind} on slot {d.MomentOther.Slot}\n"));
    }

    private void SayDoing(AiBot bot, in DoingRecord d, AiVector at, Tick tick)
    {
        SelfFlags flags = _ai is not null && _ai.Session.Snapshots.TryGet(new Tick(tick.Value - 1), out AiSnapshot snap) && snap.ViewFor(bot.Id.Slot) is { } v
            ? v.Self.Flags : SelfFlags.None;
        (string, string, string) key = (d.Branch, d.Leaf, d.Verdict + ((flags & SelfFlags.Reloading) != 0 ? "+r" : "") + d.Prefire + d.AltFire);
        if (_said.TryGetValue(bot.Id.Slot, out (string, string, string) last) && last == key)
            return;
        _said[bot.Id.Slot] = key;
        _log.Msg(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"[SourceSharp/Ai] think {tick.Value} {bot.Name}: {d.Branch}/{d.Leaf} verdict '{d.Verdict}' target {(d.Target.IsValid ? d.Target.Slot : -1)} "
            + $"at ({at.X:F0} {at.Y:F0} {at.Z:F0}) goal {(d.HasGoal ? $"({d.Goal.X:F0} {d.Goal.Y:F0} {d.Goal.Z:F0})" : "-")} "
            + $"P(empty) {d.PEmpty:F2} P(reloading) {d.PReloading:F2} window {d.WindowSeconds:F2}s arrive {d.ArriveSeconds:F2}s "
            + $"scoreboard {d.ScoreboardTerm:F2} ammo {d.AmmoTerm:F2} self {flags} prefire '{d.Prefire}' alt '{d.AltFire}'\n"));
    }

    private bool Scripted(ActorId bot)
    {
        foreach (Goto g in _gotos)
            if (g.Bot == bot)
                return true;
        foreach (Drive d in _drives)
            if (d.Bot == bot)
                return true;
        foreach (ScriptedAct a in _acts)
            if (a.Bot == bot)
                return true;
        return false;
    }

    /// <summary>The core's bots are the truth: one kicked or gone leaves, one a level change moved is rebound.</summary>
    private void Follow()
    {
        IReadOnlyList<BotPlayer> live = _players.Bots;
        for (int i = _bots.Count - 1; i >= 0; i--)
        {
            AiBot bot = _bots[i];
            int at = -1;
            for (int j = 0; j < live.Count; j++)
            {
                if (live[j].EntIndex == bot.Id.Slot)
                    at = j;
            }

            if (at < 0)
            {
                _applier.Remove(bot.Id.Slot);
                // Its scripts go with it: left, they were submitted every tick
                // for an actor that is gone (the live gate's stale refusals).
                _drives.RemoveAll(d => d.Bot == bot.Id);
                _gotos.RemoveAll(g => g.Bot == bot.Id);
                _acts.RemoveAll(a => a.Bot == bot.Id);
                _ai?.Drives.Forget(bot.Id.Slot);
                _scripted.Forget(bot.Id.Slot);
                _wantedBreakable.Remove(bot.Id.Slot);
                _bots.RemoveAt(i);
                Version++;
                _log.Msg($"[SourceSharp/Ai] bot {bot.Name} left\n");
                continue;
            }

            _applier.Rebind(bot.Id.Slot, live[at].Player);
        }
    }

    private void Steer(Tick tick)
    {
        for (int i = _drives.Count - 1; i >= 0; i--)
        {
            Drive d = _drives[i];
            EntityHandle player = _applier.PlayerOf(d.Bot);
            BotSelfFacts now = _self.Read(player);
            if (tick.Value >= d.UntilTick)
            {
                float moved = new AiVector(now.Origin.X - d.From.X, now.Origin.Y - d.From.Y, 0f).Length;
                _log.Msg($"[SourceSharp/Ai] bot {d.Name} drove {moved:F0} units in {d.Seconds:F1} s, from "
                         + $"({d.From.X:F0} {d.From.Y:F0} {d.From.Z:F0}) to ({now.Origin.X:F0} {now.Origin.Y:F0} {now.Origin.Z:F0}), "
                         + $"view yaw {now.View.Yaw:F0}\n");
                _drives.RemoveAt(i);
                continue;
            }

            // One point to face and one to run to, fixed at the start: the
            // same look is one stimulus, reacted to once, then held.
            var move = new MoveIntent(MoveKind.Follow, MoveSpeed.Run, 1, d.RunTo, default, default, default, default, false, 0);
            var look = new LookIntent(LookKind.Point, d.LookAt, ActorId.None, AimPoint.Body, 0f, 0);
            var intent = new IntentCommand(d.Bot, tick, ++_seq, tick + IntentCommand.LifetimeTicks, move, look, ActionIntent.None, default);
            _applier.Submit(in intent);
        }
    }

    private void Walk(Tick tick)
    {
        for (int i = _gotos.Count - 1; i >= 0; i--)
        {
            Goto g = _gotos[i];
            EntityHandle player = _applier.PlayerOf(g.Bot);
            if (player == EntityHandle.None)
            {
                _gotos.RemoveAt(i);
                continue;
            }

            BotSelfFacts self = _self.Read(player);
            if (tick.Value % 16 == 0)
                g.Follower.Rebuild();
            MoveIntent move = g.Follower.Next(self.Origin, out FollowState state);

            // What it picked up on the way: a weapon it did not hold before.
            HashSet<string> held = Weapons(player);
            foreach (string w in held.Where(w => !g.Held.Contains(w)))
            {
                var ev = AiEvent.PickedUp(g.Bot, tick, _weapons.IndexOf(w) + 1, self.Origin);
                _log.Msg($"[SourceSharp/Ai] bot {g.Bot.Serial} ({g.Name}) picked up {w} at ({self.Origin.X:F0} {self.Origin.Y:F0} {self.Origin.Z:F0}): {ev.Kind}\n");
            }

            g.Held.UnionWith(held);
            if (state == FollowState.Arrived)
            {
                _log.Msg(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"[SourceSharp/Ai] bot {g.Bot.Serial} arrived cell {g.Follower.At.Index} at ({self.Origin.X:F0} {self.Origin.Y:F0} {self.Origin.Z:F0}) "
                    + $"after {(tick.Value - g.StartTick) * 0.015f:F1} s ({g.Name})\n"));
                _gotos.RemoveAt(i);
                continue;
            }

            float cost = g.Follower.CostLeft;
            if ((tick.Value - g.StartTick) % ProgressTicks == 0)
            {
                _log.Msg(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"[SourceSharp/Ai] bot {g.Bot.Serial} at ({self.Origin.X:F0} {self.Origin.Y:F0} {self.Origin.Z:F0}), cell {g.Follower.At.Index}, "
                    + $"{state}, cost left {cost:F0}, {move.Kind} {move.CornerCount} corners, next {g.Follower.NextStep()}\n"));
            }

            // On a ladder its climb is the driver's: it has a stall of its own, and the field no cell mid-way.
            if (cost < g.BestCost - 1f || self.OnLadder)
                _gotos[i] = g = g with { BestCost = self.OnLadder ? float.PositiveInfinity : cost, ProgressTick = tick.Value };
            else if (_game.View.Frozen(player))
                _gotos[i] = g = g with { ProgressTick = tick.Value };
            else if (tick.Value - g.ProgressTick > StuckTicks)
            {
                _log.Msg(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"[SourceSharp/Ai] bot {g.Bot.Serial} ({g.Name}) is stuck at ({self.Origin.X:F0} {self.Origin.Y:F0} {self.Origin.Z:F0}), "
                    + $"cell {g.Follower.At.Index}, {state}, cost left {cost:F0}, next {g.Follower.NextStep()}; {Steering(g.Bot, move)}; "
                    + $"{(g.Follower.ReportStuck(self.Origin) ? $"routes round {g.Follower.Avoided.Count} cells" : "no way round: jumps at it")}\n"));
                _gotos[i] = g = g with { ProgressTick = tick.Value, BestCost = float.PositiveInfinity };
            }

            var look = new LookIntent(LookKind.Path, default, ActorId.None, AimPoint.Body, 0f, 0);
            ActionIntent action = ActionIntent.None;
            if (_nav.Current?.Nav.Graph is { } graph)
            {
                _scripted.Ladders = _nav.Current?.Entities.Ladders ?? [];
                _scripted.Players = Players;
                _scripted.LadderFor(g.Bot.Slot, g.Follower, self.Origin, self.View, tick, self.OnLadder, graph, ref move, ref look, ref action);
            }

            SayLadder(g.Bot, g.Name, self, tick);
            SayJump(g.Bot, g.Name, move.Kind, tick, self);
            var intent = new IntentCommand(g.Bot, tick, ++_seq, tick + IntentCommand.LifetimeTicks, move, look, action, default);
            _applier.Submit(in intent);
        }
    }

    private readonly Dictionary<int, (bool On, AiVector From)> _ladder = new();

    /// <summary>A bot getting on and off a ladder, said once each way, with how far it climbed.</summary>
    private void SayLadder(ActorId bot, string name, in BotSelfFacts self, Tick tick)
    {
        (bool on, AiVector from) = _ladder.GetValueOrDefault(bot.Slot);
        if (self.OnLadder == on)
            return;
        _ladder[bot.Slot] = (self.OnLadder, self.Origin);
        AiVector at = self.Origin;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        _log.Msg(self.OnLadder
            ? string.Create(inv, $"[SourceSharp/Ai] bot {bot.Serial} ({name}) is on a ladder at ({at.X:F0} {at.Y:F0} {at.Z:F0}), tick {tick.Value}\n")
            : string.Create(inv, $"[SourceSharp/Ai] bot {bot.Serial} ({name}) got off the ladder at ({at.X:F0} {at.Y:F0} {at.Z:F0}), {at.Z - from.Z:F0} u from where it got on, tick {tick.Value}\n"));
    }

    private readonly Dictionary<int, (MoveKind Kind, int Tick)> _jumping = new();

    /// <summary>How long a bot's jump is one take-off, for the line that says it (1 s).</summary>
    public const int JumpSayTicks = 66;

    /// <summary>A bot taking off, said once a jump, and with which jump.</summary>
    private void SayJump(ActorId bot, string name, MoveKind kind, Tick tick, in BotSelfFacts self)
    {
        if (kind is not (MoveKind.Jump or MoveKind.CrouchJump))
            return;
        if (_jumping.TryGetValue(bot.Slot, out (MoveKind Kind, int Tick) last) && last.Kind == kind && tick.Value - last.Tick < JumpSayTicks)
            return;
        _jumping[bot.Slot] = (kind, tick.Value);
        AiVector at = self.Origin;
        _log.Msg(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"[SourceSharp/Ai] bot {bot.Serial} ({name}) {(kind == MoveKind.CrouchJump ? "crouch-jumps" : "jumps")} at ({at.X:F0} {at.Y:F0} {at.Z:F0})\n"));
    }

    /// <summary>The corners a move carries and what the applier made of them, for a stuck line.</summary>
    private string Steering(ActorId bot, in MoveIntent move)
    {
        var corners = new List<string>();
        for (int c = 0; c < move.CornerCount; c++)
        {
            AiVector p = move.Corner(c);
            corners.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"({p.X:F0} {p.Y:F0} {p.Z:F0})"));
        }

        (AiVector? corner, float forward, float side) = _applier.LastOf(bot);
        string to = corner is { } k ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"({k.X:F0} {k.Y:F0} {k.Z:F0})") : "none";
        return string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{move.Kind} corners {string.Join(" ", corners)}, steering to {to}, forward {forward:F0} side {side:F0}");
    }

    private sealed record Goto(ActorId Bot, string Name, NavFollower Follower, string? Pickup, int StartTick, int ProgressTick, float BestCost,
                               HashSet<string> Held);

    private readonly record struct Drive(ActorId Bot, string Name, int UntilTick, AiVector From, float Seconds,
                                         AiVector RunTo, AiVector LookAt);
}
