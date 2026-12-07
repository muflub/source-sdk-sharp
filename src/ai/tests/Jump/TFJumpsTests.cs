using System.Globalization;
using SourceSharp.Abi;
using SourceSharp.Ai.Server.Nav;
using SourceSharp.Ai.Tests.ServerNav;
using SourceSharp.Ai.TF2;
using SourceSharp.Ai.TF2.Jump;
using SourceSharp.Ai.TF2.Knowledge;
using SourceSharp.Ai.TF2.Nav;
using SourceSharp.Ai.TF2.Trees;
using SourceSharp.MapFormats.Nav;
using SourceSharp.Shared;
using SourceSharp.Tests;
using TF2.Shared;
using Xunit;
using static SourceSharp.Ai.Tests.Jump.JumpRig;

namespace SourceSharp.Ai.Tests.Jump;

/// <summary>
/// The rocket jump's service as the game composes it (plan_bots_teams_tf2_part_g G.5 steps 2 and
/// 6), over this tree's built nav of ss_ai_tf_jump: a navigation set opens the level's desk without
/// reading the nav on the game's thread, a brain's ask is answered by a task and never by the
/// brain, the run lane has a jump and the low lane's slab has none, and the binding hands the
/// book to its trees and the program to the applier.
/// </summary>
public class TFJumpsTests
{
    /// <summary>The game's files: the rocket launcher's script, as the mod's tests hold it.</summary>
    private sealed class LauncherScript(bool present = true, bool sticky = false) : IEngineFiles
    {
        private const string Script = "scripts/tf_weapon_rocketlauncher.txt", StickyScript = "scripts/tf_weapon_pipebomblauncher.txt";

        public int GameFileSize(string path) => ReadGameFileBytes(path)?.Length ?? -1;

        public string? ReadGameFile(string path) => ReadGameFileBytes(path) is { } bytes ? System.Text.Encoding.UTF8.GetString(bytes) : null;

        // The sticky launcher's script only when asked (round 2's S3): every other fact's level opens no sticky pass.
        public byte[]? ReadGameFileBytes(string path)
            => present && path == Script ? File.ReadAllBytes(RepoLayout.Repo("src", "tf2", "tests", "TestData", "weapons", "tf_weapon_rocketlauncher.txt"))
               : sticky && path == StickyScript ? File.ReadAllBytes(RepoLayout.Repo("src", "tf2", "tests", "TestData", "weapons", "tf_weapon_pipebomblauncher.txt"))
               : null;

        public byte[]? ReadFileOnPath(string path, string pathId) => ReadGameFileBytes(path);
    }

    private sealed class Log : ILog
    {
        public readonly List<string> Lines = [];

        public void Msg(string message) => Lines.Add(message);

        public void Warning(string message) => Lines.Add("warning: " + message);
    }

    private sealed class Navigation : IAiNavigation
    {
        public LoadedNav? Current { get; set; }

        public string? Refusal => Current is null ? "no navigation" : null;

        public NavObstacleState? Obstacles => null;

        public NavObstacleState? ObstaclesFor(EntityHandle player) => null;

        public NavSight? Sight => null;

        public ChokeSlot? Chokes => null;

        public string? CacheDirectory { get; set; }

        public IReadOnlyList<AiVector> RoomWaysIn { get; set; } = [];
    }

    /// <summary>A level whose placed entities are these.</summary>
    private sealed class Placed(params MapEntity[] all) : ITFLevelEntities
    {
        public MapEntities Read() => new(all, null);
    }

    /// <summary>This tree's built nav of the jump map, loaded as the binding's loader hands it on.</summary>
    private static LoadedNav Level()
    {
        byte[] bytes = File.ReadAllBytes(JumpRecording.NavPath);
        Nav3dReader reader = Nav3dReader.Open(bytes);
        DerivedNav derived = NavGraphFromNav3d.Derive(new Nav3dNavSource(reader), TFNavProfile.ModNumbers, NavEdgeCosts.Default, []);
        return new LoadedNav(JumpRecording.Map, NavFile.Of(reader, "maps/" + JumpRecording.Map + ".nav3d"), derived, null!, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("bsp"u8)), Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), false, 0d);
    }

    private sealed record Rig(TFJumps Jumps, Navigation Nav, Log Log)
    {
        /// <summary>The rig with <paramref name="water"/>'s brushes handed to its jumps, as the bot game hands a level's on.</summary>
        public Rig Handed((string Map, TFWaterBrushes? Brushes)? water)
        {
            if (water is { } w)
                Jumps.LevelWater(w.Map, w.Brushes);
            return this;
        }

        /// <summary>The experience's slot the service reads its snapshots from, when a fact gave it one.</summary>
        public ExperienceSlot? Snapshots { get; init; }
    }

    private static Rig Service(bool script = true, ITFLevelEntities? placed = null, string? cache = null, string? skip = null, ExperienceSlot? snapshots = null,
                               TFBlastLinks? published = null, bool sticky = false, (string Map, TFWaterBrushes? Brushes)? water = null)
    {
        var log = new Log();
        var nav = new Navigation { CacheDirectory = cache };
        return new Rig(new TFJumps(Sims(), new global::TF2.Shared.TFWeaponScripts(log, new LauncherScript(script, sticky)), Classes(), nav, log, placed, published: published,
                                   skip: DeclaredConVars.Holding<TFLinksSkipConVar>(skip), snapshots: snapshots), nav, log)
               .Handed(water);
    }

    /// <summary>
    /// A bot's jump floor said to the service's book reaches the links it publishes, where the navigation profile budgets that bot's
    /// route by it (lane r3sol: a roamer's 70; the review's F2, the wire between the decider and <c>TFNavProfile.LinksFor</c>).
    /// </summary>
    [Fact]
    public void AFloorSaidToTheBookReachesThePublishedLinks()
    {
        var published = new TFBlastLinks();
        Rig rig = Service(published: published);
        var bot = new SourceSharp.Ai.ActorId(4, 1);
        Assert.Equal(90f, published.Floors.Of(bot.Slot, 90f));
        rig.Jumps.Book.Floor(bot, 70f);
        Assert.Equal(70f, published.Floors.Of(bot.Slot, 90f));
    }

    /// <summary>The service with the level's navigation set and its desk open.</summary>
    private static Rig Opened(ITFLevelEntities? placed = null, string? cache = null, LoadedNav? level = null, string? skip = null, ExperienceSlot? snapshots = null,
                              (string Map, TFWaterBrushes? Brushes)? water = null)
    {
        Rig rig = Service(placed: placed, cache: cache, skip: skip, snapshots: snapshots, water: water);
        rig.Nav.Current = level ?? Level();
        rig.Jumps.OnPreThink(TickSeconds);
        Assert.False(rig.Jumps.Desk.IsOpen, "the desk opened in the frame the navigation was set: its free space was read on the game's thread");
        Assert.True(rig.Jumps.Reading!.Wait(TimeSpan.FromSeconds(60)), "the navigation's free space was not read in a minute");
        rig.Jumps.OnPreThink(TickSeconds);
        Assert.True(rig.Jumps.Desk.IsOpen, string.Join("", rig.Log.Lines));
        return rig;
    }

    /// <summary>The desk's planner holds the level's water (review b22 D1): the dev API counts its wade and deep cells (none on the jump map), where a planner given none says -1.</summary>
    [JumpMapFact]
    public void TheDesksPlannerHoldsTheLevelsWater()
    {
        Rig rig = Opened();
        using var json = System.Text.Json.JsonDocument.Parse(rig.Jumps.Json());
        Assert.Equal((0, 0), (json.RootElement.GetProperty("ai.jump.water.wade").GetInt32(), json.RootElement.GetProperty("ai.jump.water.deep").GetInt32()));
        Assert.NotNull(((JumpPlanner)rig.Jumps.Desk.Planner!).Water);
    }

    private static int WaterBrushes(Rig rig)
    {
        using var json = System.Text.Json.JsonDocument.Parse(rig.Jumps.Json());
        return json.RootElement.GetProperty("ai.jump.water.brushes").GetInt32();
    }

    /// <summary>The jumps open with the water brushes handed on for their level (review b22 D2): the map file's one brush.</summary>
    [JumpMapFact]
    public void TheJumpsTakeTheWaterBrushesHandedForTheirLevel()
        => Assert.Equal(1, WaterBrushes(Opened(water: (JumpRecording.Map, TFWaterBrushes.Read(OneWaterBrush())))));

    /// <summary>Brushes handed on for another level are not taken: none read (-1).</summary>
    [JumpMapFact]
    public void WaterBrushesHandedForAnotherLevelAreNotTaken()
        => Assert.Equal(-1, WaterBrushes(Opened(water: ("ss_another_map", TFWaterBrushes.Read(OneWaterBrush())))));

    /// <summary>
    /// The level's water goes with its navigation (review r5-cls finding 13): open with one brush handed on, then the navigation
    /// gone, none read (-1). An open that fails follows a navigation change, which has cleared it already.
    /// </summary>
    [JumpMapFact]
    public void TheLevelsWaterGoesWithItsNavigation()
    {
        Rig rig = Opened(water: (JumpRecording.Map, TFWaterBrushes.Read(OneWaterBrush())));
        Assert.Equal(1, WaterBrushes(rig));
        rig.Nav.Current = null;
        rig.Jumps.OnPreThink(TickSeconds);
        Assert.Equal(-1, WaterBrushes(rig));
    }

    private static byte[] OneWaterBrush() => global::SourceSharp.Ai.Tests.TF2.TFWaterBrushesTests.Bsp((0x20, (0f, 0f, -50f, 100f, 100f, 30f)));

    /// <summary>A fresh jumps service, nothing opened, for a fact elsewhere that hands it a level's water.</summary>
    internal static TFJumps Jumps() => Service().Jumps;

    // ------------------------------------------------------------------ the level's water through the jumps (review r5-cls finding 5)

    private const string WaterYardMap = "ss_water_yard";

    /// <summary>
    /// A yard of 96 by 64 columns with a block 16 columns square raised three tenths of the blast's rise, its own nav (the
    /// pass finds links onto the block). <paramref name="wet"/>: every floor leaf is two wet voxels (its run 32 u, the voxel
    /// bound's wade), a dry leaf over it.
    /// </summary>
    private static LoadedNav WaterYard(bool wet)
    {
        float height = 16f * MathF.Round(0.3f * Envelope().Rise / 16f);
        var src = new FakeNavSource();
        for (int x = 0; x < 96; x++)
        {
            for (int y = 0; y < 64; y++)
            {
                float floor = x >= 44 && x < 60 && y >= 24 && y < 40 ? height : 0f;
                if (!wet)
                {
                    src.Add(x, y, floor);
                    continue;
                }

                int under = src.Add(x, y, floor, water: true, top: floor + 32f);
                src.Stack(under, src.Add(x, y, floor + 32f, walkable: false));
            }
        }

        DerivedNav d = NavGraphFromNav3d.Derive(src, TFNavProfile.ModNumbers, NavEdgeCosts.Default, []);
        return new LoadedNav(WaterYardMap, new NavFile(NavFile.Nav3d, $"maps/{WaterYardMap}.nav3d", src, new OpenSpace()), d, new MapEntities([], null),
                             "0123456789abcdef0123456789abcdef", "fedcba9876543210fedcba9876543210", false, 0);
    }

    /// <summary>The yard's water brushes: one over the whole yard, its top 400 u up (deep everywhere).</summary>
    private static (string, TFWaterBrushes?) DeepWater()
        => (WaterYardMap, TFWaterBrushes.Read(global::SourceSharp.Ai.Tests.TF2.TFWaterBrushesTests.Bsp((0x20, (-16f, -16f, -64f, 96f * 16f + 16f, 64f * 16f + 16f, 400f)))));

    /// <summary>Both link passes on <paramref name="level"/>, <paramref name="water"/> handed on for it, cached in <paramref name="cache"/>.</summary>
    private static Rig WaterLinks(LoadedNav level, (string, TFWaterBrushes?) water, string? cache = null) => StickyDone(level, cache, water);

    private static int Count(Rig rig, string key)
    {
        using var json = System.Text.Json.JsonDocument.Parse(rig.Jumps.Json());
        return json.RootElement.GetProperty(key).GetInt32();
    }

    /// <summary>
    /// The jumps sort the level's water by its map file's brushes: the yard's two wet voxels a cell read a wade by the voxels
    /// alone, and deep by the brush's top.
    /// </summary>
    [Fact]
    public void TheLevelsWaterIsSortedByItsMapFilesBrushes()
    {
        Rig rig = WaterLinks(WaterYard(wet: true), DeepWater());
        Assert.True(Count(rig, "ai.jump.water.deep") > 0 && Count(rig, "ai.jump.water.wade") == 0, rig.Jumps.Json());
    }

    /// <summary>The control: the same yard dry has rocket links and sticky links, which the facts below take away.</summary>
    [Fact]
    public void TheDryYardHasRocketAndStickyLinks()
    {
        Rig rig = WaterLinks(WaterYard(wet: false), DeepWater());
        Assert.True(rig.Jumps.LinkSet!.Links.Count > 0 && rig.Jumps.StickySet!.Links.Count > 0, rig.Jumps.Json());
    }

    /// <summary>The rocket links' pass reads the level's water: from takeoffs all deep, no link.</summary>
    [Fact]
    public void TheRocketLinksPassMakesNoLinkFromDeepWater()
        => Assert.Equal(0, WaterLinks(WaterYard(wet: true), DeepWater()).Jumps.LinkSet!.Links.Count);

    /// <summary>The sticky links' pass reads it too: from takeoffs all deep, no link.</summary>
    [Fact]
    public void TheStickyLinksPassMakesNoLinkFromDeepWater()
        => Assert.Equal(0, WaterLinks(WaterYard(wet: true), DeepWater()).Jumps.StickySet!.Links.Count);

    /// <summary>
    /// The links' cache key holds the water, for both kinds: the wet yard's links cached while its water is the voxels' wade, the
    /// same yard (the same graph and file names, so the same cache files) with deep brushes handed on is not served them but
    /// searched again, and finds none.
    /// </summary>
    [Fact]
    public void ALevelWhoseWaterChangedIsNotServedItsCachedLinks()
    {
        string dir = Path.Combine(Path.GetTempPath(), "r5cls-water-cache-" + Guid.NewGuid().ToString("N"));
        try
        {
            Rig wade = WaterLinks(WaterYard(wet: true), (WaterYardMap, null), dir);
            Assert.True(wade.Jumps.LinkSet!.Links.Count > 0 && wade.Jumps.StickySet!.Links.Count > 0, $"the wading yard found no links to cache: {wade.Jumps.Json()}");
            Rig deep = WaterLinks(WaterYard(wet: true), DeepWater(), dir);
            Assert.Equal((0, 0), (deep.Jumps.LinkSet!.Links.Count, deep.Jumps.StickySet!.Links.Count));
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>Waits for the worker's task to have answered <paramref name="answers"/> stretches.</summary>
    private static void Answered(TFJumps jumps, long answers)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (jumps.Book.Counts.Planned + jumps.Book.Counts.Refused < answers)
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(120), $"the worker answered {jumps.Book.Counts.Planned + jumps.Book.Counts.Refused} of {answers} stretches in two minutes");
            Thread.Sleep(5);
        }
    }

    // The map's numbers (TFAiTestMaps): the run lane's middle, the low lane's, the floor, the blue flag by the run's east end, the red flag at the west of the low lane.
    private static readonly AiVector East = new(1f, 0f, 0f), West = new(-1f, 0f, 0f);

    private static JumpStretchAsk AlongTheRun(float from = 200f) => new(new AiVector(from, 232f, 16f), East, new AiVector(1736f, 232f, 24f), new Tick(100));

    private static JumpStretchAsk UnderTheSlab => new(new AiVector(1650f, 632f, 16f), West, new AiVector(128f, 720f, 24f), new Tick(100));

    [JumpMapFact]
    public void ANavigationSetOpensTheDeskOnceItsFreeSpaceHasBeenReadOffTheGamesThread()
    {
        Rig rig = Opened();
        Assert.Contains(rig.Log.Lines, l => l.Contains("TF2 rocket jumps: the simulator is up for " + JumpRecording.Map, StringComparison.Ordinal));
    }

    [JumpMapFact]
    public void ABrainsAskIsAnsweredByTheWorkersTaskAndTheRunLaneHasAJumpThatBeatsTheWalk()
    {
        Rig rig = Opened();
        JumpDeskCounts before = rig.Jumps.Desk.Counts;
        Assert.Null(rig.Jumps.Book.Advise(AlongTheRun()));
        Answered(rig.Jumps, 1);
        JumpPlan? plan = rig.Jumps.Book.Advise(AlongTheRun(from: 240f) with { At = new Tick(112) });
        Assert.True(plan is not null, $"the run lane has no jump: {string.Join(", ", Enum.GetValues<JumpRefusal>().Where(r => rig.Jumps.Book.Refused(r) > 0))}");
        Assert.True(plan!.Seconds <= plan.WalkSeconds * new JumpPlanSettings().PaysShare, $"{plan.Seconds} s against a walk of {plan.WalkSeconds} s");

        // What it cost the worker, written down for the tool and the plan (bin/<config>/ai-jump/plan.json).
        JumpDeskCounts after = rig.Jumps.Desk.Counts;
        string json = string.Create(CultureInfo.InvariantCulture,
            $"{{\n \"map\": \"{JumpRecording.Map}\",\n \"config\": \"{PerTreeNav.Config}\",\n \"flights\": {after.Flights - before.Flights},\n \"floods\": {after.Floods - before.Floods},\n"
            + $" \"worker_cpu_ms\": {(after.WorkMicros - before.WorkMicros) / 1000d:F1},\n \"jump_units\": {plan.Recipe.Landing.X - plan.Recipe.Takeoff.X:F0},\n \"seconds\": {plan.Seconds:F3},\n"
            + $" \"air_seconds\": {plan.AirSeconds:F3},\n \"walk_seconds\": {plan.WalkSeconds:F3},\n \"health\": {plan.Health:F1},\n \"robustness\": {plan.Robustness:F2},\n \"apex\": {plan.Apex:F1},\n"
            + $" \"pitch\": {plan.Recipe.Pitch:F1},\n \"yaw_offset\": {plan.Recipe.YawOffset:F1},\n \"shot_delay\": {plan.Recipe.ShotDelay},\n \"slide\": {plan.Slide:F0},\n \"hold_run\": {plan.HoldRun:F0},\n \"hold_seconds\": {plan.HoldSeconds:F3}\n}}\n");
        Directory.CreateDirectory(Path.GetDirectoryName(BlastJumpDifferentialTests.ReportPath("plan.json"))!);
        File.WriteAllText(BlastJumpDifferentialTests.ReportPath("plan.json"), json);
        Assert.InRange(after.Flights - before.Flights, 1, new JumpSearchSettings().MaxFlights + 40);
    }

    [JumpMapFact]
    public void UnderTheLowLanesSlabThereIsNoJump()
    {
        Rig rig = Opened();
        Assert.Null(rig.Jumps.Book.Advise(UnderTheSlab));
        Answered(rig.Jumps, 1);
        Assert.Equal((0L, 1L), (rig.Jumps.Book.Counts.Planned, rig.Jumps.Book.Counts.Refused));
        Assert.Null(rig.Jumps.Book.Advise(UnderTheSlab with { Origin = new AiVector(1610f, 632f, 16f), At = new Tick(112) }));
    }

    [JumpMapFact]
    public void WhenTheNavigationGoesTheDeskClosesAndItsJumpsAreForgotten()
    {
        Rig rig = Opened();
        rig.Jumps.Book.Advise(AlongTheRun());
        Answered(rig.Jumps, 1);
        Assert.Equal(1, rig.Jumps.Book.Counts.Plans);
        rig.Nav.Current = null;
        rig.Jumps.OnPreThink(TickSeconds);
        Assert.False(rig.Jumps.Desk.IsOpen);
        Assert.Equal(0, rig.Jumps.Book.Counts.Plans);
    }

    /// <summary>A strip of floor (<paramref name="columns"/> leaves, 200 u of headroom), its own nav: no map file needed.</summary>
    private static LoadedNav Strip(int columns, string name)
    {
        var src = new FakeNavSource();
        for (int x = 0; x < columns; x++)
            src.Add(x, 0, 0f, 200f);
        DerivedNav d = NavGraphFromNav3d.Derive(src, TFNavProfile.ModNumbers, NavEdgeCosts.Default, []);
        return new LoadedNav(name, new NavFile(NavFile.Hull, $"maps/{name}.navhull", src, new OpenSpace()), d, new MapEntities([], null), "bsp", "nav", false, 0);
    }

    private sealed class OpenSpace : IVoxelSpace
    {
        public bool Free(AiVector p) => true;
    }

    /// <summary>
    /// The level's free space is served on the book (<see cref="JumpBook.Columns"/>, the Demoman's sentry aim flies through
    /// it) once its read completes, and taken away the frame the navigation changes: none while another level's is read.
    /// </summary>
    [Fact]
    public async Task TheLevelsFreeSpaceIsServedOnceReadAndClearedWhenTheNavigationChanges()
    {
        Rig rig = Service();
        rig.Nav.Current = Strip(4, "ss_strip_a");
        rig.Jumps.OnPreThink(TickSeconds);
        await rig.Jumps.Reading!.WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Null(rig.Jumps.Book.Columns);
        rig.Jumps.OnPreThink(TickSeconds);
        VoxelColumns? first = rig.Jumps.Book.Columns;
        Assert.NotNull(first);
        rig.Nav.Current = null;
        rig.Jumps.OnPreThink(TickSeconds);
        Assert.Null(rig.Jumps.Book.Columns);
        rig.Nav.Current = Strip(6, "ss_strip_b");
        rig.Jumps.OnPreThink(TickSeconds);
        Assert.Null(rig.Jumps.Book.Columns);
        await rig.Jumps.Reading!.WaitAsync(TimeSpan.FromSeconds(60));
        rig.Jumps.OnPreThink(TickSeconds);
        Assert.NotNull(rig.Jumps.Book.Columns);
        Assert.NotSame(first, rig.Jumps.Book.Columns);
    }

    [JumpMapFact]
    public void WithNoRocketLauncherScriptTheJumpsAreOffAndSaySo()
    {
        Rig rig = Service(script: false);
        rig.Nav.Current = Level();
        rig.Jumps.OnPreThink(TickSeconds);
        Assert.True(rig.Jumps.Reading!.Wait(TimeSpan.FromSeconds(60)));
        rig.Jumps.OnPreThink(TickSeconds);
        Assert.False(rig.Jumps.Desk.IsOpen);
        Assert.Contains(rig.Log.Lines, l => l.StartsWith("warning: ", StringComparison.Ordinal) && l.Contains("no rocket launcher script", StringComparison.Ordinal));
    }

    /// <summary>Waits for the links' work to have ended, however it ended.</summary>
    private static void LinksDone(TFJumps jumps)
    {
        Task work = jumps.LinkWork ?? throw new Xunit.Sdk.XunitException("no links' work was started");
        Assert.True(((IAsyncResult)work).AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(300)), "the links' work did not end in five minutes");
    }

    [JumpMapFact]
    public void TheLevelsBlastLinksAreFoundOnAWorkerAndPublished()
    {
        Rig rig = Opened();
        // The pass flies for a second or more: the frame that opened the desk came back with it under way, the slot empty.
        Assert.False(rig.Jumps.LinkWork!.IsCompleted, "the links were found in the frame that opened the desk");
        Assert.Null(rig.Jumps.LinkSlot.Links);
        LinksDone(rig.Jumps);
        NavLinks links = rig.Jumps.LinkSlot.Links ?? throw new Xunit.Sdk.XunitException($"no links: {rig.Jumps.Json()}");
        Assert.True(links.Count > 0 && links.IsOver(rig.Nav.Current!.Nav.Graph), $"{links.Count} links");
        Assert.Same(links, rig.Jumps.LinkSet!.Links);
        Assert.False(rig.Jumps.LinkOutcome!.FromCache);
        using var json = System.Text.Json.JsonDocument.Parse(rig.Jumps.Json());
        Assert.Equal((links.Count, "found", false), (json.RootElement.GetProperty("links").GetInt32(), json.RootElement.GetProperty("links.state").GetString(),
                                                      json.RootElement.GetProperty("links.from_cache").GetBoolean()));
        Assert.True(json.RootElement.GetProperty("links.flights").GetInt32() > 0);
        // Lane G5c-2b: published for the Soldiers' searches, and each link's plan in the book, flown once from its start.
        Assert.Same(rig.Jumps.LinkSet, rig.Jumps.Published.Set);
        JumpPlan[] plans = rig.Jumps.Book.LinkPlans();
        Assert.Equal(links.Count, plans.Length);
        for (int i = 0; i < plans.Length; i++)
        {
            Assert.Same(plans[i], rig.Jumps.Book.Plan(NavLinks.Argument(i)));
            Assert.True(plans[i].StartsStanding && plans[i].Apex > 0f && plans[i].AirSeconds > 0f, $"link {i}'s plan: apex {plans[i].Apex}, air {plans[i].AirSeconds}");
            Assert.Equal(rig.Jumps.LinkSet!.JumpOf(i).Recipe, plans[i].Recipe);
        }

        Assert.Equal(links.Count, json.RootElement.GetProperty("links.list").GetArrayLength());
    }

    private static int SeedsOf(Rig rig)
    {
        using var json = System.Text.Json.JsonDocument.Parse(rig.Jumps.Json());
        return json.RootElement.GetProperty("links.seeds").GetInt32();
    }

    private static readonly MapEntity RedSpawn = new("info_player_teamspawn", null, new AiVector(200f, 232f, 16f), null, null);

    /// <summary>
    /// A level in rooms seeds its link pass from the room's ways in too (plan_bots_teams_tf2_part_g stage A: a course's room
    /// holds no spawn): a way in on another cell is one seed more, one on the spawn's cell none; a level with no ways in
    /// (any not in rooms) is seeded by its spawns alone, as before.
    /// </summary>
    [JumpMapFact]
    public void ARoomsWaysInSeedTheLinkPassAfterTheSpawns()
    {
        Rig plain = Opened(new Placed(RedSpawn));
        LinksDone(plain.Jumps);
        Assert.Equal(1, SeedsOf(plain));

        Rig rooms = Service(placed: new Placed(RedSpawn));
        rooms.Nav.RoomWaysIn = [Ledge250, RedSpawn.Origin];
        rooms.Nav.Current = Level();
        rooms.Jumps.OnPreThink(TickSeconds);
        Assert.True(rooms.Jumps.Reading!.Wait(TimeSpan.FromSeconds(60)));
        rooms.Jumps.OnPreThink(TickSeconds);
        LinksDone(rooms.Jumps);
        Assert.Equal(2, SeedsOf(rooms));

        Rig none = Service();
        none.Nav.RoomWaysIn = [Ledge250];
        none.Nav.Current = Level();
        none.Jumps.OnPreThink(TickSeconds);
        Assert.True(none.Jumps.Reading!.Wait(TimeSpan.FromSeconds(60)));
        none.Jumps.OnPreThink(TickSeconds);
        LinksDone(none.Jumps);
        Assert.Equal(1, SeedsOf(none));
    }

    /// <summary>
    /// With the sticky launcher's script, the level's sticky links (round 2's S3, the Demoman's) are found on a worker beside the
    /// rocket's and published apart: the sticky set for the profile, the sticky book with a plan for each link that lays its
    /// sticky an arm's time before the jump; the ability's name gets the sticky program, not the rocket's; the dev API counts
    /// them. Without the script there is none, and the dev API says why.
    /// </summary>
    [JumpMapFact]
    public void TheLevelsStickyLinksAreFoundAndPublishedApart()
    {
        Rig rig = Service(sticky: true);
        rig.Nav.Current = Level();
        rig.Jumps.OnPreThink(TickSeconds);
        Assert.True(rig.Jumps.Reading!.Wait(TimeSpan.FromSeconds(60)));
        rig.Jumps.OnPreThink(TickSeconds);
        Task work = rig.Jumps.StickyWork ?? throw new Xunit.Sdk.XunitException("no sticky links' work was started");
        Assert.True(((IAsyncResult)work).AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(300)), "the sticky links' work did not end in five minutes");
        LinksDone(rig.Jumps);
        JumpLinkSet set = rig.Jumps.StickySet ?? throw new Xunit.Sdk.XunitException($"no sticky links: {rig.Jumps.Json()}");
        Assert.True(set.Links.Count > 0, "no sticky link on the jump map");
        Assert.Same(set, rig.Jumps.Published.StickySet);
        Assert.NotSame(rig.Jumps.LinkSet, set);
        JumpPlan[] plans = rig.Jumps.StickyBook.LinkPlans();
        Assert.Equal(set.Links.Count, plans.Length);
        Assert.All(plans, p => Assert.True(p.Recipe.ShotDelay <= -60 && p.Recipe.RunUp == 0f, $"recipe {p.Recipe}"));
        Assert.DoesNotContain(rig.Jumps.Book.LinkPlans(), p => plans.Contains(p));
        IAbilityProgram? sticky = rig.Jumps.Named(TFDemomanClass.StickyJump), rocket = rig.Jumps.Named(TFAbilities.RocketJump);
        Assert.True(sticky is not null && rocket is not null && !ReferenceEquals(sticky, rocket));
        using var json = System.Text.Json.JsonDocument.Parse(rig.Jumps.Json());
        Assert.Equal((set.Links.Count, "found"), (json.RootElement.GetProperty("sticky.links").GetInt32(), json.RootElement.GetProperty("sticky.links.state").GetString()));

        Rig none = Opened();
        LinksDone(none.Jumps);
        using var noneJson = System.Text.Json.JsonDocument.Parse(none.Jumps.Json());
        Assert.Equal((0, "no sticky launcher script"), (noneJson.RootElement.GetProperty("sticky.links").GetInt32(), noneJson.RootElement.GetProperty("sticky.links.state").GetString()));
    }

    /// <summary>A service with the sticky launcher's script, <paramref name="level"/> set, its sticky links' work ended and the rocket's.</summary>
    private static Rig StickyDone(LoadedNav level, string? cache = null, (string Map, TFWaterBrushes? Brushes)? water = null)
    {
        Rig rig = Service(sticky: true, cache: cache, water: water);
        rig.Nav.Current = level;
        rig.Jumps.OnPreThink(TickSeconds);
        // A small level's free space can be read before the frame that started it looks (the yard's is): then the desk opened in
        // that frame and there is no read left to wait on.
        Assert.True(rig.Jumps.Reading?.Wait(TimeSpan.FromSeconds(60)) ?? true);
        rig.Jumps.OnPreThink(TickSeconds);
        Task work = rig.Jumps.StickyWork ?? throw new Xunit.Sdk.XunitException("no sticky links' work was started");
        Assert.True(((IAsyncResult)work).AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(300)), "the sticky links' work did not end in five minutes");
        LinksDone(rig.Jumps);
        return rig;
    }

    private static string StickyState(Rig rig)
    {
        using var json = System.Text.Json.JsonDocument.Parse(rig.Jumps.Json());
        return json.RootElement.GetProperty("sticky.links.state").GetString()!;
    }

    /// <summary>
    /// The sticky links' cache is a file of its own beside the rocket's (review r5-dem, finding 6): the first load finds them and
    /// writes both files, the second reads the sticky set back from its own.
    /// </summary>
    [JumpMapFact]
    public void TheStickyLinksAreReadBackFromTheirOwnCache()
    {
        string dir = Path.Combine(Path.GetTempPath(), "r5dem-sticky-cache-" + Guid.NewGuid().ToString("N"));
        try
        {
            LoadedNav level = Level();
            Rig first = StickyDone(level, dir);
            Assert.Equal("found", StickyState(first));
            string[] files = Directory.GetFiles(dir);
            Assert.Contains(files, f => f.EndsWith(".navgraph." + new JumpLinkCache().Suffix, StringComparison.Ordinal));
            Assert.Contains(files, f => f.EndsWith(".navgraph." + new JumpLinkCache(kind: "sticky").Suffix, StringComparison.Ordinal));

            Rig second = StickyDone(level, dir);
            Assert.Equal("read from the cache", StickyState(second));
            Assert.Equal(first.Jumps.StickySet!.Links.Hash, second.Jumps.StickySet!.Links.Hash);
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>A level change empties the sticky links (review r5-dem, finding 6): the set, the published set and the book's plans.</summary>
    [JumpMapFact]
    public void ALevelChangeEmptiesTheStickyLinks()
    {
        Rig rig = StickyDone(Level());
        Assert.NotEmpty(rig.Jumps.StickyBook.LinkPlans());
        rig.Nav.Current = null;
        rig.Jumps.OnPreThink(TickSeconds);
        Assert.Null(rig.Jumps.StickySet);
        Assert.Null(rig.Jumps.Published.StickySet);
        Assert.Empty(rig.Jumps.StickyBook.LinkPlans());
    }

    /// <summary>
    /// The wiring (round 2's S3): the TF2 binding hands each bot's decider the service's sticky book beside its rocket book, and
    /// its programs answer the sticky jump's row with the sticky program.
    /// </summary>
    [Fact]
    public void TheBindingHandsADeciderTheStickyBook()
    {
        Rig rig = Service();
        var feel = new TFFeelSwitchConVars(DeclaredConVars.Fresh<TFFeelCarrierConVar>(), DeclaredConVars.Fresh<TFFeelSearchConVar>(), DeclaredConVars.Fresh<TFFeelAimConVar>(),
                                           DeclaredConVars.Fresh<TFFeelRetreatConVar>(), DeclaredConVars.Fresh<TFFeelFriendGateConVar>(), DeclaredConVars.Fresh<TFFeelGlanceConVar>(),
                                           DeclaredConVars.Fresh<TFFeelPrefireConVar>(), DeclaredConVars.Fresh<TFFeelJumpHealthConVar>(),
                                           DeclaredConVars.Fresh<TFFeelFightConVar>(), DeclaredConVars.Fresh<TFFeelRoutesConVar>(),
                                           DeclaredConVars.Fresh<TFFeelSpyTouchConVar>());
        var game = new TFBotGame(WeaponCatalog.Stock(), null!, Classes(), null!, null!, feel, new TF2.NoGameFiles(), jumps: rig.Jumps);
        var duel = new SourceSharp.Ai.Tests.Trees.Duel(SourceSharp.Ai.Tests.Trees.Duel.Preset("normal"));
        var decider = (TFDecider)game.Decider(new BrainSetup(new ActorId(1, 1), 7UL, duel.Memory, duel.Params, 0.015f));
        Assert.Same(rig.Jumps.StickyBook, decider.StickyJumps);
        Assert.Same(rig.Jumps.Book, decider.Jumps);
        Assert.NotSame(decider.Jumps, decider.StickyJumps);
        Assert.NotNull(game.Programs!.Named(TFDemomanClass.StickyJump));
        Assert.Contains(game.Abilities.Rows, r => r.Name == TFDemomanClass.StickyJump && r.Run == AbilityRun.Program);
    }

    /// <summary>A follower's report reaches the sticky book too: a Demoman's route link is read from it (round 2's S3).</summary>
    [Fact]
    public void AFollowersReportGoesToTheStickyBook()
    {
        Rig rig = Service();
        var (g, ids) = SourceSharp.Ai.Tests.Nav.Grids.Parse("..... .....");
        NavLinks links = NavLinks.Build(g, [new NavLink(ids[4, 0], ids[6, 0], NavLinkKind.Blast, 1f, 30f, 1f, 0)], new NavLinkCosts { RunSpeed = 280f });
        JumpPlan plan = SourceSharp.Ai.Tests.TF2.TFJumpAdvice.Plan(id: NavLinks.Argument(0)) with { StartsStanding = true };
        rig.Jumps.StickyBook.SetLinks(links, [plan]);
        var goal = new AiVector(10f, 20f, 0f);
        ((SourceSharp.Ai.Server.INavLinkReports)rig.Jumps).Note(new ActorId(4, 1), new Tick(7), new NavLinkStep(0, links.Hash, goal, true));
        Assert.Same(plan, rig.Jumps.StickyBook.RouteLink(4, new Tick(8), goal));
        Assert.Null(rig.Jumps.Book.RouteLink(4, new Tick(8), goal));
    }

    /// <summary>What a follower said, as the main thread hands it over, is what the tree then reads from the book.</summary>
    [Fact]
    public void AFollowersReportGoesToTheBook()
    {
        Rig rig = Service();
        var (g, ids) = SourceSharp.Ai.Tests.Nav.Grids.Parse("..... .....");
        NavLinks links = NavLinks.Build(g, [new NavLink(ids[4, 0], ids[6, 0], NavLinkKind.Blast, 1f, 30f, 1f, 0)], new NavLinkCosts { RunSpeed = 240f });
        JumpPlan plan = SourceSharp.Ai.Tests.TF2.TFJumpAdvice.Plan(id: NavLinks.Argument(0)) with { StartsStanding = true };
        rig.Jumps.Book.SetLinks(links, [plan]);
        var goal = new AiVector(10f, 20f, 0f);
        ((SourceSharp.Ai.Server.INavLinkReports)rig.Jumps).Note(new ActorId(4, 1), new Tick(7), new NavLinkStep(0, links.Hash, goal, true));
        Assert.Same(plan, rig.Jumps.Book.RouteLink(4, new Tick(8), goal));
    }

    [JumpMapFact]
    public void ASecondLoadOfTheLevelReadsItsLinksFromTheCacheBesideTheGraph()
    {
        string dir = Path.Combine(Path.GetTempPath(), "g5c2-tfjumps-" + Guid.NewGuid().ToString("N"));
        try
        {
            LoadedNav level = Level();
            Rig first = Opened(cache: dir, level: level);
            LinksDone(first.Jumps);
            Assert.False(first.Jumps.LinkOutcome!.FromCache);
            string file = Assert.Single(Directory.GetFiles(dir));
            Assert.EndsWith(".navgraph." + new JumpLinkCache().Suffix, file, StringComparison.Ordinal);

            Rig second = Opened(cache: dir, level: level);
            LinksDone(second.Jumps);
            Assert.True(second.Jumps.LinkOutcome!.FromCache, second.Jumps.Json());
            Assert.Equal(first.Jumps.LinkSet!.Links.Hash, second.Jumps.LinkSet!.Links.Hash);
            using var json = System.Text.Json.JsonDocument.Parse(second.Jumps.Json());
            Assert.Equal(("read from the cache", true), (json.RootElement.GetProperty("links.state").GetString(), json.RootElement.GetProperty("links.from_cache").GetBoolean()));
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>The 250 u ledge's top (TFAiTestMaps.LedgeTop(1)), and <c>ai_tf_links_skip</c> naming it (lane G6b).</summary>
    private static readonly AiVector Ledge250 = new(1028f, 1150f, 266f);

    private const string SkipLedge250 = "1028 1150 266 200";

    /// <summary>The links of <paramref name="set"/> that land on the 250 u ledge's top.</summary>
    private static int OntoLedge250(JumpLinkSet set)
        => set.Jumps.Count(j => MathF.Abs(j.Recipe.Landing.Z - Ledge250.Z) <= 24f && MathF.Abs(j.Recipe.Landing.X - Ledge250.X) <= 160f
                                && MathF.Abs(j.Recipe.Landing.Y - Ledge250.Y) <= 160f);

    [JumpMapFact]
    public void APlaceThePassIsToldToSkipGetsNoLink()
    {
        Rig plain = Opened();
        LinksDone(plain.Jumps);
        Assert.True(OntoLedge250(plain.Jumps.LinkSet!) > 0, $"the control: no link onto the 250 u ledge in {plain.Jumps.Json()}");

        Rig told = Opened(skip: SkipLedge250);
        LinksDone(told.Jumps);
        Assert.Equal(0, OntoLedge250(told.Jumps.LinkSet!));
        Assert.True(told.Jumps.LinkSet!.Links.Count > 0, "the rest of the level keeps its links");
        using var json = System.Text.Json.JsonDocument.Parse(told.Jumps.Json());
        Assert.Equal("1028 1150 266 200", json.RootElement.GetProperty("links.skip").GetString());
    }

    [JumpMapFact]
    public void ASkippedPassIsCachedUnderItsOwnKey()
    {
        string dir = Path.Combine(Path.GetTempPath(), "g6b-tfjumps-" + Guid.NewGuid().ToString("N"));
        try
        {
            LoadedNav level = Level();
            Rig first = Opened(cache: dir, level: level);
            LinksDone(first.Jumps);
            Assert.False(first.Jumps.LinkOutcome!.FromCache);

            // The file of a pass with no skip does not answer for one told to skip: the pass runs, and its file replaces it.
            Rig told = Opened(cache: dir, level: level, skip: SkipLedge250);
            LinksDone(told.Jumps);
            Assert.False(told.Jumps.LinkOutcome!.FromCache, told.Jumps.Json());
            Assert.Equal(0, OntoLedge250(told.Jumps.LinkSet!));

            Rig again = Opened(cache: dir, level: level, skip: SkipLedge250);
            LinksDone(again.Jumps);
            Assert.True(again.Jumps.LinkOutcome!.FromCache, again.Jumps.Json());
            Assert.Equal(told.Jumps.LinkSet!.Links.Hash, again.Jumps.LinkSet!.Links.Hash);
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>
    /// A snapshot of the jump map holding one Soldier's rocket jump onto the 250 u ledge from the ground east of it, from
    /// standing, the shot looking down and back the way it went two commands after the jump, seen <paramref name="seen"/>
    /// times (lane G6b), and a cell row besides; of <paramref name="map"/>.
    /// </summary>
    private static MapExperience ShownOnto250(double seen = 1d, string map = JumpRecording.Map, bool jump = true)
    {
        var takeoff = new AiVector(1330f, 1150f, 16f);
        var landing = new AiVector(1110f, 1150f, 266f);
        var trace = System.Collections.Immutable.ImmutableArray.CreateBuilder<ShownJumpCommand>(4);
        for (int i = 0; i < 4; i++)
        {
            byte buttons = (byte)(ShownJumpCommand.Duck | (i == 0 ? ShownJumpCommand.Jump : 0) | (i == 2 ? ShownJumpCommand.Attack : 0));
            trace.Add(new ShownJumpCommand(buttons, 65f, 0f, 0f, 0f));
        }

        var shown = new ShownJumpRecipe(ShownJumpKind.Blast, ShownJumpFlags.JumpPressed | ShownJumpFlags.OwnBlast | ShownJumpFlags.ShotSeen, takeoff, landing,
                                        default, default, default, default, 105, 40, 0, 0, 2, 3, trace.MoveToImmutable());
        var rows = new ExperienceDelta();
        rows.Add(new CellKey(new ExperienceContext(0, 2, (int)TFClass.Soldier), WorldBin.Of(takeoff), ExperienceSource.Human), new CellStat(10d, 0d, 0d, 0d, 0d));
        if (jump)
        {
            rows.Add(shown.CountKey((int)TFClass.Soldier), new LinkStat(seen, seen, seen * 1.6d, seen * 40d));
            rows.Add(shown.ExemplarKey((int)TFClass.Soldier), default);
        }

        return new MapExperience(new ExperienceKey(map, "0123456789abcdef", "ctf"), 3, rows);
    }

    /// <summary>The level opened with <paramref name="snapshot"/> in its experience, its shape links found, and a frame for the learn pass to start in.</summary>
    private static Rig Learning(MapExperience snapshot, string? skip = SkipLedge250)
    {
        var slot = new ExperienceSlot { Current = snapshot };
        Rig rig = Opened(skip: skip, snapshots: slot);
        LinksDone(rig.Jumps);
        Assert.NotNull(rig.Jumps.LinkSet);
        rig.Jumps.OnPreThink(TickSeconds);
        return rig with { Snapshots = slot };
    }

    /// <summary>Waits for the learn pass to have ended.</summary>
    private static void LearnDone(TFJumps jumps)
    {
        Task work = jumps.LearnWork ?? throw new Xunit.Sdk.XunitException($"no learn pass was started: {jumps.Json()}");
        Assert.True(((IAsyncResult)work).AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(300)), "the learn pass did not end in five minutes");
    }

    [JumpMapFact]
    public void AJumpAPlayerShowedWhereThePassWasToldToSkipJoinsTheLinks()
    {
        Rig rig = Learning(ShownOnto250());
        JumpLinkSet shape = rig.Jumps.LinkOutcome!.Set;
        Assert.Equal(0, OntoLedge250(shape));
        LearnDone(rig.Jumps);
        JumpLinkSet set = rig.Jumps.LinkSet!;
        Assert.Equal(shape.Links.Count + 1, set.Links.Count);
        Assert.Equal(shape.Jumps, set.Jumps.Take(shape.Jumps.Count));
        JumpLink learned = set.JumpOf(set.Links.Count - 1);
        Assert.True(learned.Shown && learned.Robustness >= new JumpSearchSettings().Keep, $"{learned}");
        Assert.Equal(1, OntoLedge250(set));

        // Published as the shape pass's are: the slot, the Soldiers' searches and the book, its plan flown from its start.
        Assert.Same(set.Links, rig.Jumps.LinkSlot.Links);
        Assert.Same(set, rig.Jumps.Published.Set);
        JumpPlan plan = rig.Jumps.Book.LinkPlans()[set.Links.Count - 1];
        Assert.Equal(learned.Recipe, plan.Recipe);
        Assert.True(plan.StartsStanding && plan.Apex > 0f);
        using var json = System.Text.Json.JsonDocument.Parse(rig.Jumps.Json());
        Assert.Equal((1, 1, 1), (json.RootElement.GetProperty("links.learned").GetInt32(), json.RootElement.GetProperty("links.learn.fitted").GetInt32(),
                                 json.RootElement.GetProperty("links.learn.publishes").GetInt32()));
        Assert.Equal("shown", json.RootElement.GetProperty("links.list")[set.Links.Count - 1].GetProperty("origin").GetString());
        Assert.Equal("shape", json.RootElement.GetProperty("links.list")[0].GetProperty("origin").GetString());
    }

    [JumpMapFact]
    public void ASnapshotWithNothingNewPublishesNothing()
    {
        Rig rig = Learning(ShownOnto250());
        LearnDone(rig.Jumps);
        JumpLinkSet grown = rig.Jumps.LinkSet!;
        Assert.NotSame(rig.Jumps.LinkOutcome!.Set, grown);

        // The next round's snapshot: the same jump, seen again. Read, and searched no more.
        rig.Snapshots!.Current = ShownOnto250(seen: 2d);
        rig.Jumps.OnPreThink(TickSeconds);
        LearnDone(rig.Jumps);
        Assert.Same(grown, rig.Jumps.LinkSet);
        Assert.Null(rig.Jumps.LearnOutcome!.Set);
        Assert.Equal(0, rig.Jumps.LearnOutcome.Flights);
        using var json = System.Text.Json.JsonDocument.Parse(rig.Jumps.Json());
        Assert.Equal((2, 1), (json.RootElement.GetProperty("links.learn.passes").GetInt32(), json.RootElement.GetProperty("links.learn.publishes").GetInt32()));
    }

    [JumpMapFact]
    public void ALearnedLinkWhoseJumpFadesLeavesTheShapePasssOwnLinks()
    {
        Rig rig = Learning(ShownOnto250());
        LearnDone(rig.Jumps);
        Assert.NotSame(rig.Jumps.LinkOutcome!.Set, rig.Jumps.LinkSet);

        // Rounds later: seen under the floor, and no bot has landed its link.
        rig.Snapshots!.Current = ShownOnto250(seen: new ShownJumpFitSettings().MinSightings * 0.5d);
        rig.Jumps.OnPreThink(TickSeconds);
        LearnDone(rig.Jumps);
        Assert.Equal(ShownFitVerdict.Few, Assert.Single(rig.Jumps.LearnOutcome!.Fits.Fits).Verdict);
        Assert.Same(rig.Jumps.LinkOutcome.Set, rig.Jumps.LinkSet);
        Assert.Same(rig.Jumps.LinkOutcome.Set, rig.Jumps.Published.Set);
        Assert.Equal(rig.Jumps.LinkOutcome.Set.Links.Count, rig.Jumps.Book.LinkPlans().Length);
    }

    [JumpMapFact]
    public void WithNoJumpShownTheLinksAreTheShapePasssOwn()
    {
        Rig rig = Learning(ShownOnto250(jump: false));
        LearnDone(rig.Jumps);
        Assert.Same(rig.Jumps.LinkOutcome!.Set, rig.Jumps.LinkSet);
        Assert.Same(rig.Jumps.LinkSet, rig.Jumps.Published.Set);
        Assert.Equal(0, OntoLedge250(rig.Jumps.LinkSet!));
    }

    [JumpMapFact]
    public void AJumpTheShapePassAlsoFoundGivesOneLinkNotTwo()
    {
        Rig rig = Learning(ShownOnto250(), skip: null);
        LearnDone(rig.Jumps);
        Assert.True(OntoLedge250(rig.Jumps.LinkOutcome!.Set) > 0, "the control: the shape pass has a link onto the ledge");
        Assert.Same(rig.Jumps.LinkOutcome.Set, rig.Jumps.LinkSet);
        Assert.Equal(ShownFitVerdict.Known, Assert.Single(rig.Jumps.LearnOutcome!.Fits.Fits).Verdict);
    }

    [JumpMapFact]
    public void AnEmptySnapshotOrAnotherMapsIsNotRead()
    {
        Rig empty = Learning(MapExperience.Empty);
        Assert.Null(empty.Jumps.LearnWork);
        Rig other = Learning(ShownOnto250(map: "ctf_2fort"));
        Assert.Null(other.Jumps.LearnWork);
        Assert.Same(other.Jumps.LinkOutcome!.Set, other.Jumps.LinkSet);
    }

    [JumpMapFact]
    public void ANavigationChangeCancelsThePassAndEmptiesTheSlot()
    {
        Rig rig = Opened();
        NavLinkSlot before = rig.Jumps.LinkSlot;
        Task work = rig.Jumps.LinkWork!;
        Assert.False(work.IsCompleted, "the control: the pass is under way");
        rig.Nav.Current = null;
        rig.Jumps.OnPreThink(TickSeconds);
        Assert.NotSame(before, rig.Jumps.LinkSlot);
        LinksDone(rig.Jumps);
        Assert.Null(before.Links);
        Assert.Null(rig.Jumps.LinkSlot.Links);
        Assert.Null(rig.Jumps.LinkSet);
        using var json = System.Text.Json.JsonDocument.Parse(rig.Jumps.Json());
        Assert.Equal((0, "no navigation"), (json.RootElement.GetProperty("links").GetInt32(), json.RootElement.GetProperty("links.state").GetString()));
    }

    [JumpMapFact]
    public void TheLevelsTeamSpawnsSeedThePass()
    {
        // Two spawns on the jump map's floor, and an entity of another class there that is none.
        Rig rig = Opened(new Placed(new MapEntity("info_player_teamspawn", null, new AiVector(200f, 232f, 16f), null, null, Team: 2),
                                    new MapEntity("info_player_teamspawn", null, new AiVector(1700f, 232f, 16f), null, null, Team: 3),
                                    new MapEntity("item_teamflag", null, new AiVector(128f, 720f, 16f), null, null)));
        LinksDone(rig.Jumps);
        using var json = System.Text.Json.JsonDocument.Parse(rig.Jumps.Json());
        Assert.Equal(2, json.RootElement.GetProperty("links.seeds").GetInt32());
        Assert.True(json.RootElement.GetProperty("links").GetInt32() > 0, rig.Jumps.Json());
    }

    [Fact]
    public void TheBindingHandsItsTreesTheBookAndTheApplierTheProgram()
    {
        Rig rig = Service();
        var game = new TFBotGame(WeaponCatalog.Stock(), null!, Classes(), null!, null!, TF2.TFFeelSwitchTests.Switches(), new TF2.NoGameFiles(), rig.Jumps);
        Assert.IsType<RocketJumpProgram>(game.Programs?.Named(TFAbilities.RocketJump));
        Assert.Null(game.Programs?.Named(TFAbilities.SpinUp));
        var field = new TF2.TFField();
        var decider = Assert.IsType<TFDecider>(game.Decider(new BrainSetup(field.Bot, 7, field.Memory, field.Params, TickSeconds)));
        Assert.Same(rig.Jumps.Book, decider.Jumps);
        // A binding composed without the service has no program and its trees no book.
        var bare = new TFBotGame(WeaponCatalog.Stock(), null!, Classes(), null!, null!, TF2.TFFeelSwitchTests.Switches(), new TF2.NoGameFiles());
        Assert.Null(bare.Programs);
        Assert.Null(Assert.IsType<TFDecider>(bare.Decider(new BrainSetup(field.Bot, 7, field.Memory, field.Params, TickSeconds))).Jumps);
    }

    /// <summary>
    /// The tf2 mod's server list as mods.yaml has it (the mod, the generic binding, TF2's): no other frame member
    /// has the service's frame order and no other route provider its order. Two at one order stop the server at
    /// load (StageCollisionException: live, the first boot with the service, which shared order 0 with TFAutobalance).
    /// </summary>
    [Fact]
    public void TheServiceSharesItsFrameOrderAndItsRouteOrderWithNoOtherOfTheTF2List()
    {
        var services = new ServiceContainer();
        IReadOnlyList<Type> registered = SideServices.Register(services, Side.Server,
            [.. typeof(global::TF2.Server.Player.TFServerActorFacts).Assembly.GetTypes(), .. typeof(SourceSharp.Ai.Server.AiBots).Assembly.GetTypes(), .. typeof(TFJumps).Assembly.GetTypes()]);
        Type[] concrete = [.. registered.Where(t => t.IsClass && !t.IsAbstract).Distinct()];
        Assert.Contains(typeof(TFJumps), concrete);
        static object Bare(Type t) => System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t);
        string[] frames = [.. concrete.Where(t => typeof(IFrameLifecycle).IsAssignableFrom(t))
                                      .Where(t => ((IFrameLifecycle)Bare(t)).FrameOrder == ((IFrameLifecycle)Bare(typeof(TFJumps))).FrameOrder)
                                      .Select(t => t.Name)];
        Assert.Equal([nameof(TFJumps)], frames);
        string[] routes = [.. concrete.Where(t => typeof(global::Debug.Api.Server.Interfaces.IDebugRouteProvider).IsAssignableFrom(t))
                                      .Where(t => (Bare(t) as IOrderedHook)?.HookOrder == ((IOrderedHook)Bare(typeof(TFJumps))).HookOrder)
                                      .Select(t => t.Name)];
        Assert.Equal([nameof(TFJumps)], routes);
        string[] lifecycles = [.. concrete.Where(t => typeof(IGameLifecycle).IsAssignableFrom(t))
                                          .Where(t => ((IGameLifecycle)Bare(t)).LifecycleOrder == ((IGameLifecycle)Bare(typeof(TFJumps))).LifecycleOrder)
                                          .Select(t => t.Name)];
        Assert.Equal([nameof(TFJumps)], lifecycles);
        // The control: the list has other frame members and another route provider to clash with.
        Assert.True(concrete.Count(t => typeof(IFrameLifecycle).IsAssignableFrom(t)) > 5);
        Assert.Contains(concrete, t => t != typeof(TFJumps) && typeof(global::Debug.Api.Server.Interfaces.IDebugRouteProvider).IsAssignableFrom(t));
    }

    /// <summary>
    /// The main thread hands the followers' link steps to whatever the container has as the link reports
    /// (AiBots, lane G5c-2b): in the tf2 mod's list that is the jumps. Live, without it the reports reached nobody and
    /// no bot began a link.
    /// </summary>
    [Fact]
    public void TheTF2ListHasTheJumpsAsTheLinkReports()
    {
        var services = new ServiceContainer();
        SideServices.Register(services, Side.Server,
            [.. typeof(global::TF2.Server.Player.TFServerActorFacts).Assembly.GetTypes(), .. typeof(SourceSharp.Ai.Server.AiBots).Assembly.GetTypes(), .. typeof(TFJumps).Assembly.GetTypes()]);
        Assert.True(services.IsRegistered(typeof(SourceSharp.Ai.Server.INavLinkReports)), "nothing is registered as the link reports");
        Assert.Contains(typeof(SourceSharp.Ai.Server.INavLinkReports), typeof(TFJumps).GetCustomAttributes(typeof(SideServiceAttribute), false).Cast<SideServiceAttribute>().SelectMany(a => a.As));
    }

    /// <summary>
    /// Under <c>ai_lockstep 1</c> the session settles the game's own work through whatever the container has as
    /// <see cref="SourceSharp.Ai.Server.IAiLockstepWork"/>: in the tf2 mod's list that is the jumps (their desk), and the
    /// session's constructor takes it. Without the registration the settle was never wired in a game (review r4-fast 1).
    /// </summary>
    [Fact]
    public void TheTF2ListHasTheJumpsAsTheLockstepWorkTheSessionTakes()
    {
        var services = new ServiceContainer();
        IReadOnlyList<Type> registered = SideServices.Register(services, Side.Server,
            [.. typeof(global::TF2.Server.Player.TFServerActorFacts).Assembly.GetTypes(), .. typeof(SourceSharp.Ai.Server.AiBots).Assembly.GetTypes(), .. typeof(TFJumps).Assembly.GetTypes()]);
        Assert.True(services.IsRegistered(typeof(SourceSharp.Ai.Server.IAiLockstepWork)), "nothing is registered as the lockstep work");
        Assert.Equal([typeof(TFJumps)], registered
                                            .Where(t => t.GetCustomAttributes(typeof(SideServiceAttribute), false).Cast<SideServiceAttribute>()
                                                         .Any(a => a.As.Contains(typeof(SourceSharp.Ai.Server.IAiLockstepWork))))
                                            .ToArray());
        Assert.Contains(typeof(SourceSharp.Ai.Server.Senses.ServerAiSession).GetConstructors().Single().GetParameters(),
                        p => p.ParameterType == typeof(SourceSharp.Ai.Server.IAiLockstepWork));
    }

    [Fact]
    public void TheCountersRouteListsTheJumpsTheBookAndTheWorker()
    {
        Rig rig = Service();
        Assert.Equal(TFJumps.Route, Assert.Single(rig.Jumps.Routes).Path);
        using var json = System.Text.Json.JsonDocument.Parse(rig.Jumps.Handle(TFJumps.Route, new Dictionary<string, string>()).Json);
        System.Text.Json.JsonElement root = json.RootElement;
        foreach (string counter in (string[])["ai.jump.begun", "ai.jump.ended", "ai.jump.landed.near", "ai.jump.landed.short", "ai.jump.landed.elsewhere", "ai.jump.called_off.view",
                                              "ai.jump.called_off.astray", "ai.jump.fizzled", "ai.jump.died", "ai.jump.timed_out", "ai.jump.book.asked", "ai.jump.book.planned",
                                              "ai.jump.refused.ceiling", "ai.jump.refused.notfaster", "ai.jump.work.flights", "ai.jump.work.cpu.us"])
            Assert.Equal(0, root.GetProperty(counter).GetInt64());
        Assert.Equal(("no navigation", 0, 0), (root.GetProperty("state").GetString(), root.GetProperty("last").GetArrayLength(), root.GetProperty("plans").GetArrayLength()));
    }
}
