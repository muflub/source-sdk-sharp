using SourceSharp.Abi;
using SourceSharp.Ai.Server;
using SourceSharp.Ai.Server.Nav;
using SourceSharp.Ai.Server.Senses;
using SourceSharp.Ai.Tests.Senses;
using SourceSharp.Ai.Tests.ServerNav;
using SourceSharp.Server;
using SourceSharp.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.ServerBinding;

/// <summary>
/// The brains' world follows the level's navigation (plan_bots_teams_tf2_part_g R.2 item 6): when a
/// room of a level in rooms is installed (the navigation's version moves and its graph is another),
/// the world is made again over the new graph, the map's knowledge kept, and a recording says so with
/// a NavChange record (format 9). A version that moves with the same graph changes nothing.
/// </summary>
public sealed class NavChangeTests : IDisposable
{
    private sealed class Rooms : IAiNavigation
    {
        public LoadedNav? Current { get; set; }
        public string? Refusal => Current is null ? "coming" : null;
        public NavObstacleState? Obstacles => null;
        public NavObstacleState? ObstaclesFor(EntityHandle player) => null;
        public NavSight? Sight => null;
        public ChokeSlot? Chokes => null;
        public int Version { get; set; }
        public int RoomInPlay { get; set; } = -1;
    }

    private sealed class Quiet : ILog
    {
        public List<string> All { get; } = [];
        public void Msg(string message) => All.Add(message);
        public void Warning(string message) => All.Add(message);
    }

    private readonly string _file = Path.Combine(Path.GetTempPath(), "ai-navchange-" + Guid.NewGuid().ToString("N") + ".airec");

    public void Dispose()
    {
        if (File.Exists(_file))
            File.Delete(_file);
    }

    /// <summary>HL2MP's game with no weapons and an empty map.</summary>
    private sealed class Game : IBotGame
    {
        private readonly IBotGame _hl2mp = TestGames.Hl2mp();

        public IDecider Decider(BrainSetup setup) => _hl2mp.Decider(setup);
        public WeaponKnowledge Weapons() => new([]);
        public AbilityTable Abilities => default;
        public MapKnowledge Map(string mapName, MapEntities entities, WeaponKnowledge weapons) => new(mapName, [], [], weapons);
        public KeyValuePair<string, string>[] UserInfo(AiRandom random, int team, int teams) => [];
        public string GrenadeWeapon => "";
        public bool Thrown(in WeaponType weapon) => false;
        public IBotGameView View { get; } = new PlainBotGameView();
    }

    private sealed class NoSpace : IVoxelSpace
    {
        public bool Free(AiVector p) => true;
    }

    private static LoadedNav Room(int columns, string name)
    {
        var src = new FakeNavSource();
        for (int x = 0; x < columns; x++)
            src.Add(x, 0, 0f, 200f);
        DerivedNav d = NavGraphFromNav3d.Derive(src, SourceSharp.Ai.TF2.Nav.TFNavProfile.ModNumbers, NavEdgeCosts.Default, []);
        return new LoadedNav(name, new NavFile(NavFile.Hull, $"maps/{name}.navhull", src, new NoSpace()), d, new MapEntities([], null), "bsp", "nav", false, 0);
    }

    private sealed class CountedWork : IAiLockstepWork
    {
        public int Settles { get; private set; }

        public void Settle() => Settles++;
    }

    /// <summary>
    /// The session follows <c>ai_lockstep</c> with the game's lockstep work it was given: on, its settle is that work's,
    /// and runs; off again, there is none (review r4-fast 1: the work reached no session in a game).
    /// </summary>
    [Fact]
    public void FollowingLockstepWiresTheGamesWorkToTheSessionsSettle()
    {
        IEnginePlayers nobody = FakeEngine.Of<IEnginePlayers>((m, _) => m.Name == "GetHandle" ? EntityHandle.None : throw FakeEngine.Unasked(m));
        var lockstep = DeclaredConVars.FreshAt<AiLockstepConVar>("1");
        var work = new CountedWork();
        var ai = new ServerAiSession(new Rooms(), new Game(), nobody, new Quiet(), DeclaredConVars.Fresh<AiThreadsConVar>(),
                                     DeclaredConVars.FreshAt<AiSyncConVar>("0"), lockstepConVar: lockstep, lockstepWork: work);
        Assert.Null(ai.Session.LockstepSettle);

        ai.FollowSync();

        Assert.True(ai.Session.Lockstep);
        Assert.NotNull(ai.Session.LockstepSettle);
        ai.Session.LockstepSettle!();
        Assert.Equal(1, work.Settles);
        var off = new ServerAiSession(new Rooms(), new Game(), nobody, new Quiet(), DeclaredConVars.Fresh<AiThreadsConVar>(),
                                      DeclaredConVars.FreshAt<AiSyncConVar>("0"), lockstepConVar: DeclaredConVars.FreshAt<AiLockstepConVar>("0"), lockstepWork: work);
        off.FollowSync();
        Assert.False(off.Session.Lockstep);
        Assert.Null(off.Session.LockstepSettle);
    }

    /// <summary>
    /// The tick's start under lockstep (lane r5fast2): <see cref="AiLockstepTickStart"/> finishes what the workers still run
    /// and settles the game's work, which in a game is the session's settle; out of lockstep it settles nothing.
    /// </summary>
    [Theory]
    [InlineData("1", 1)]
    [InlineData("0", 0)]
    public void ATicksStartSettlesTheGamesWorkInLockstepOnly(string lockstep, int settles)
    {
        IEnginePlayers nobody = FakeEngine.Of<IEnginePlayers>((m, _) => m.Name == "GetHandle" ? EntityHandle.None : throw FakeEngine.Unasked(m));
        var work = new CountedWork();
        var ai = new ServerAiSession(new Rooms(), new Game(), nobody, new Quiet(), DeclaredConVars.Fresh<AiThreadsConVar>(),
                                     DeclaredConVars.FreshAt<AiSyncConVar>("0"), lockstepConVar: DeclaredConVars.FreshAt<AiLockstepConVar>(lockstep),
                                     lockstepWork: work);
        ai.FollowSync();
        // A settle the session would run in any mode: only the lockstep guard may keep it from the tick's start.
        ai.Session.LockstepSettle ??= work.Settle;

        new AiLockstepTickStart(ai).OnPreThink(0.015f);

        Assert.Equal(settles, work.Settles);
    }

    /// <summary>
    /// And it is first of the AI's tick work: before every frame participant of the AI's server assemblies (the core's,
    /// HL2MP's and TF2's) that has a PreThink of its own, a new one included. The control: there are such participants.
    /// </summary>
    [Fact]
    public void ATicksStartRunsBeforeTheAIsOtherTickWork()
    {
        static int Order(Type t) => ((IFrameLifecycle)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t)).FrameOrder;
        int start = Order(typeof(AiLockstepTickStart));
        Type[] withPreThink = [.. new[] { typeof(AiBots).Assembly, typeof(SourceSharp.Ai.TF2.Jump.TFJumps).Assembly, typeof(SourceSharp.Ai.Hl2mp.Hl2mpAiService).Assembly }
            .Distinct()
            .SelectMany(a => a.GetTypes())
            .Where(t => t is { IsClass: true, IsAbstract: false } && t != typeof(AiLockstepTickStart) && typeof(IFrameLifecycle).IsAssignableFrom(t))
            .Where(t =>
            {
                System.Reflection.InterfaceMapping map = t.GetInterfaceMap(typeof(IFrameLifecycle));
                int at = Array.FindIndex(map.InterfaceMethods, m => m.Name == nameof(IFrameLifecycle.OnPreThink));
                return map.TargetMethods[at].DeclaringType == t;
            })];

        Assert.Contains(typeof(AiBots), withPreThink);
        Assert.Contains(typeof(SourceSharp.Ai.TF2.Jump.TFJumps), withPreThink);
        Assert.All(withPreThink, t => Assert.True(start < Order(t), t.Name));
    }

    private static ServerAiSession Session(Rooms nav, Quiet log)
    {
        IEnginePlayers nobody = FakeEngine.Of<IEnginePlayers>((m, _) => m.Name == "GetHandle" ? EntityHandle.None : throw FakeEngine.Unasked(m));
        return new ServerAiSession(nav, new Game(), nobody, log, DeclaredConVars.Fresh<AiThreadsConVar>(), DeclaredConVars.FreshAt<AiSyncConVar>("1"));
    }

    private List<(AiRecordType Type, byte[] Payload)> Records()
    {
        using var f = File.OpenRead(_file);
        AiRecordFormat.ReadFileHeader(f);
        var all = new List<(AiRecordType, byte[])>();
        while (AiRecordFormat.TryReadRecord(f, out AiRecordType type, out byte[] payload))
            all.Add((type, payload));
        return all;
    }

    [Fact]
    public void ARoomInstalledRemakesTheWorldOverItsGraphAndTheRecordingSaysSo()
    {
        var nav = new Rooms();
        var log = new Quiet();
        ServerAiSession ai = Session(nav, log);
        ai.OnLevelInitPostEntity("jump_test");
        MapKnowledge map = ai.Session.World!.Map;
        Assert.Null(ai.Session.World.Graph);
        Assert.False(ai.FollowNav());
        ai.Recording.Start(_file, new AiRecordingHeader(1, "jump_test", 0, 0, 8, 4));

        LoadedNav hub = Room(6, "jump_test.r19");
        (nav.Current, nav.Version, nav.RoomInPlay) = (hub, 1, 19);
        Assert.True(ai.FollowNav());
        Assert.Same(hub.Nav.Graph, ai.Session.World!.Graph);
        Assert.Same(map, ai.Session.World.Map);
        Assert.Equal("maps/jump_test.r19.navhull", ai.RoomNav);
        Assert.False(ai.FollowNav());

        LoadedNav course = Room(9, "jump_test.r62");
        (nav.Current, nav.Version, nav.RoomInPlay) = (course, 2, 62);
        Assert.True(ai.FollowNav());
        Assert.Same(course.Nav.Graph, ai.Session.World!.Graph);
        ai.Recording.Stop();

        AiRecordedNavChange[] changes = [.. Records().Where(r => r.Type == AiRecordType.NavChange)
                                                      .Select(r => AiRecordFormat.ReadNavChange(new BinaryReader(new MemoryStream(r.Payload))))];
        Assert.Equal([new AiRecordedNavChange(hub.Nav.Graph.Hash, "maps/jump_test.r19.navhull"), new AiRecordedNavChange(course.Nav.Graph.Hash, "maps/jump_test.r62.navhull")], changes);
        ai.OnLevelShutdownPreEntity();
    }

    [Fact]
    public void AVersionThatMovesWithTheSameGraphChangesNothing()
    {
        LoadedNav level = Room(6, "dm_test");
        var nav = new Rooms { Current = level, Version = 1 };
        ServerAiSession ai = Session(nav, new Quiet());
        ai.OnLevelInitPostEntity("dm_test");
        Assert.Same(level.Nav.Graph, ai.Session.World!.Graph);
        nav.Version = 2;
        Assert.False(ai.FollowNav());
        Assert.Null(ai.RoomNav);
        ai.OnLevelShutdownPreEntity();
    }
}
