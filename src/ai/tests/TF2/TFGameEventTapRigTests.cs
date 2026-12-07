using System.Reflection;
using SourceSharp.Abi;
using SourceSharp.Ai.Server;
using SourceSharp.Ai.Server.Nav;
using SourceSharp.Ai.Server.Senses;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.Tests.ServerBinding;
using SourceSharp.Ai.Tests.Senses;
using SourceSharp.Server.Interop;
using SourceSharp.Server;
using SourceSharp.Shared;
using TF2.Server.Rules;
using TF2.Shared;
using TF2.Shared.Rules;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The tap built over the AI's own senses (review T3): what it tells reaches a bot's recorded events, its counts and the
/// counters' JSON follow, and a bot it has not briefed is told the round's end and the timer on its first frame (S8).
/// </summary>
public sealed class TFGameEventTapRigTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"ss-tap-events-{Guid.NewGuid():N}.airec");

    public void Dispose() => File.Delete(_file);

    private sealed class Lines : ILog
    {
        public void Msg(string message) { }
        public void Warning(string message) { }
    }

    private sealed class NoProfiles : IBotProfileSource
    {
        public byte[]? Read(string path) => null;
    }

    private sealed class Players : IBotPlayers
    {
        public readonly List<BotPlayer> Made = new();

        public EntityHandle Add(string name, IReadOnlyList<KeyValuePair<string, string>> userInfo, out string refusal, int team = 0)
        {
            int index = Made.Count + 3;
            var player = new EntityHandle((uint)(0x0001_0000 * index + index));
            Made.Add(new BotPlayer(player, index, name));
            refusal = "";
            return player;
        }

        public bool IsBot(EntityHandle player) => Made.Any(b => b.Player == player);

        public bool Kick(EntityHandle bot, string reason) => Made.RemoveAll(b => b.Player == bot) > 0;

        public IReadOnlyList<BotPlayer> Bots => Made;
    }

    private sealed class Runner : IPlayerCommandRunner
    {
        public void Queue(EntityHandle player, in UserCmd cmd) { }
        public int RunQueued(EntityHandle player) => 0;
    }

    public class Defaults : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args)
            => method?.ReturnType is { IsValueType: true } t && t != typeof(void) ? Activator.CreateInstance(t) : null;
    }

    private sealed class Navigation : IAiNavigation
    {
        public string? Refusal => null;
        public LoadedNav? Current => null;
        public NavObstacleState? Obstacles => null;
        public NavObstacleState? ObstaclesFor(EntityHandle player) => Obstacles;
        public NavSight? Sight => null;
        public ChokeSlot? Chokes => null;
    }

    private sealed class Names : IBotNameSource
    {
        public BotNamePools? Pools { get; } = BotNamePools.Parse(File.ReadAllText(
            SourceSharp.Tests.RepoLayout.Repo("game", "mod_test", "scripts", "ai", "hl2mp_bot_names.json")));

        public string Refusal => "";
    }

    /// <summary>The HUD's round, as the fact sets it.</summary>
    private sealed class Round : ITFRoundFacts
    {
        public RoundState State { get; set; } = RoundState.RoundRunning;
        public bool InSetup => false;
        public float SetupSecondsLeft => 0f;
        public float RoundSecondsLeft { get; set; } = 240f;
        public float NextRespawnWaveIn(TFTeam team) => 0f;
        public bool IsWaitingForPlayers => false;
        public TFTeam WinningTeam { get; set; } = TFTeam.Unassigned;
    }

    private readonly Lines _log = new();
    private readonly Players _players = new();
    private readonly AiBots _bots;
    private readonly ServerAiSession _ai;
    private readonly Round _round = new();
    private int _tick = 70;

    public TFGameEventTapRigTests()
    {
        IBotGame game = TestGames.Hl2mp();
        _bots = new AiBots(_players, new Runner(), DispatchProxy.Create<IEnginePlayers, Defaults>(), DispatchProxy.Create<IEngineEntities, Defaults>(),
                           WeaponCatalog.Stock(), DispatchProxy.Create<IEngineFrame, Defaults>(), new Navigation(), game,
                           DispatchProxy.Create<IBotInventory, Defaults>(), new Names(), new ScoreboardTags(), _log);
        _ai = new ServerAiSession(new Navigation(), game, null!, _log, DeclaredConVars.Fresh<AiThreadsConVar>(), DeclaredConVars.Fresh<AiSyncConVar>());
    }

    private TFGameEventTap Tap()
    {
        new AiBotAddCommand(new AiRoster(_bots, new NoProfiles(), new BotRosterTests.Slots(), _log, new FakeRosterTeams()), _log, new RecordingNotices())
            .RunLine("Alyx hard");
        IBotGame game = TestGames.Hl2mp();
        var world = new SenseWorld();
        var pass = new VisionPass(world.Engine(), world.Entities(), world.Traces());
        var builder = new SnapshotBuilder(world.Engine(), WeaponCatalog.Stock(), null!, world.Stance(), new FakeTeams(), game, null!, new ShownActors(game));
        var senses = new AiSenses(_bots, _ai, pass, builder, null!, null!, _log, new ReferenceRecorder(_ai, pass));
        IEngineFrame frame = FakeEngine.Of<IEngineFrame>((m, _) => m.Name switch
        {
            "TickCount" => _tick,
            _ => throw FakeEngine.Unasked(m),
        });
        _ai.Recording.Start(_file, new AiRecordingHeader(1, "ss_test", 0, 0, VisionPass.Slots, ServerAiSession.SightedCapacity));
        return new TFGameEventTap(senses, _bots, frame, _round);
    }

    /// <summary>The game events the recording holds, in order.</summary>
    private List<AiEvent> Told()
    {
        _ai.Recording.Stop();
        return [.. Record.Recordings.Records(File.ReadAllBytes(_file)).Where(r => r.Type == AiRecordType.Event)
                         .Select(r => AiRecordFormat.ReadEvent(new BinaryReader(new MemoryStream(r.Payload))))
                         .Where(e => AiEvent.IsGameEvent(e.Kind))];
    }

    /// <summary>A round won reaches the bot as a RoundWon at the frame's tick, and is counted once, in the counters too.</summary>
    [Fact]
    public void ARoundWonReachesTheBotAndIsCounted()
    {
        TFGameEventTap tap = Tap();
        tap.OnRoundWin(new TeamplayRoundWinArgs((int)TFTeam.Blue, 1, 3, true, 120f, 0, false));
        long told = tap.Told(AiEventKind.RoundWon);
        string counters = tap.Counters();
        AiEvent e = Assert.Single(Told(), x => x.Kind == AiEventKind.RoundWon);
        Assert.Equal((new Tick(70), (int)TFTeam.Blue, _bots.Bots[0].Id), (e.Tick, e.Code, e.Bot));
        Assert.Equal(1, told);
        Assert.Contains("\"ai.tf.events.round_won\":1,", counters, StringComparison.Ordinal);
        Assert.Contains("\"ai.tf.events.flag_event\":0,", counters, StringComparison.Ordinal);
    }

    /// <summary>A timer-bearing event carries the HUD timer's seconds left as it fired.</summary>
    [Fact]
    public void ATimeAddedCarriesTheHudTimer()
    {
        TFGameEventTap tap = Tap();
        _round.RoundSecondsLeft = 300f;
        tap.OnTimerTimeAdded(new TeamplayTimerTimeAddedArgs(9, 60));
        AiEvent e = Assert.Single(Told(), x => x.Kind == AiEventKind.TimerTimeAdded);
        Assert.Equal((9, 60, 300f), (e.Code, e.Code2, e.Amount));
    }

    /// <summary>Review S8: a bot added while the round is won is told the round's end and the timer on its first frame, once.</summary>
    [Fact]
    public void ABotAddedInTheWinPeriodIsToldTheRoundIsOver()
    {
        TFGameEventTap tap = Tap();
        (_round.State, _round.WinningTeam, _round.RoundSecondsLeft) = (RoundState.TeamWin, TFTeam.Red, -1f);
        tap.OnPostThink(0.015f);
        _tick++;
        tap.OnPostThink(0.015f);
        List<AiEvent> told = Told();
        Assert.Equal([(AiEventKind.RoundWon, (int)TFTeam.Red), (AiEventKind.TimerUpdated, 0)], told.Select(e => (e.Kind, e.Code)));
        Assert.Equal(-1f, told[1].Amount);
    }

    /// <summary>A bot added after another is briefed alone: the one already briefed is not told again.</summary>
    [Fact]
    public void OnlyANewBotIsBriefed()
    {
        TFGameEventTap tap = Tap();
        tap.OnPostThink(0.015f);
        new AiBotAddCommand(new AiRoster(_bots, new NoProfiles(), new BotRosterTests.Slots(), _log, new FakeRosterTeams()), _log, new RecordingNotices())
            .RunLine("Barney hard");
        _tick++;
        tap.OnPostThink(0.015f);
        List<AiEvent> told = Told();
        Assert.Equal([_bots.Bots[0].Id, _bots.Bots[1].Id], told.Select(e => e.Bot));
    }

    /// <summary>While a round runs the brief is the timer alone.</summary>
    [Fact]
    public void ABotAddedWhileTheRoundRunsIsToldTheTimerAlone()
    {
        TFGameEventTap tap = Tap();
        tap.OnPostThink(0.015f);
        AiEvent e = Assert.Single(Told());
        Assert.Equal((AiEventKind.TimerUpdated, 240f), (e.Kind, e.Amount));
    }

    /// <summary>The counters route reads the game's counters: its one caller of IAiGameCounters.Counters.</summary>
    [Fact]
    public void TheCountersRouteReadsTheGamesCounters()
        => Assert.Equal([typeof(AiBotRoutes).FullName!],
                        SourceSharp.Tests.IlCallCensus.Callers(m => m.DeclaringType == typeof(IAiGameCounters), typeof(AiBotRoutes).Assembly, typeof(TFGameEventTap).Assembly));
}
