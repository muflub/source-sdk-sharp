using System.Reflection;
using SourceSharp.Abi;
using SourceSharp.Ai.Server;
using SourceSharp.Ai.Server.Nav;
using SourceSharp.Ai.Server.Senses;
using SourceSharp.Ai.Tests.ServerBinding;
using SourceSharp.Server;
using SourceSharp.Server.Interop;
using SourceSharp.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.Senses;

/// <summary>
/// The scoreboard through a <see cref="CombatTap"/> as the game runs it (<see cref="CombatTap.OnPostThink"/> at the board's
/// ticks), not its pure parts: a bot and a human teammate on one team, the human's row carrying the team and the class the
/// game's view answers (review r5-snp3 R1); a human who goes to watch and comes back is told again (T4); brains made again
/// are told again (T3). The events are read from a recording, which holds every event the tap pushes.
/// </summary>
public sealed class CombatTapBoardTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"ss-tap-board-{Guid.NewGuid():N}.airec");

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

    /// <summary>The server's records of <paramref name="players"/>: only their list is read.</summary>
    private static IPlayerDirectory Directory(IEnumerable<EntityHandle> players)
    {
        (EntityHandle, PlayerRecord)[] all = [.. players.Select(p => (p, new PlayerRecord()))];
        return FakeEngine.Of<IPlayerDirectory>((m, _) => m.Name == "get_All" ? all : throw FakeEngine.Unasked(m));
    }

    /// <summary>HL2MP's plain view, but a scoreboard that shows each player's class from <see cref="Classes"/>.</summary>
    private sealed class BoardView : IBotGameView
    {
        private readonly PlainBotGameView _plain = new();
        public readonly Dictionary<EntityHandle, int> Classes = new();

        public SelfState Hud(EntityHandle bot, in SelfState read) => _plain.Hud(bot, in read);
        public bool Render(EntityHandle viewer, EntityHandle them, ref ActorFacts facts) => _plain.Render(viewer, them, ref facts);
        public ActorId ShownAs(EntityHandle viewer, EntityHandle them, ActorId real) => _plain.ShownAs(viewer, them, real);
        public bool Solid(EntityHandle viewer, EntityHandle them) => _plain.Solid(viewer, them);
        public bool Disguising(EntityHandle viewer, EntityHandle them) => _plain.Disguising(viewer, them);
        public void Things(List<ThingRead> into) => _plain.Things(into);
        public bool RenderThing(EntityHandle viewer, ref ThingFacts facts) => _plain.RenderThing(viewer, ref facts);
        public ObjectiveKnowledge? Objectives => null;
        public bool OwnKillFeed => false;
        public GameHud? HudOf(EntityHandle bot) => null;
        public bool Frozen(EntityHandle bot) => false;
        public HitFeedback HitShown(EntityHandle attacker, EntityHandle victim, bool critical) => _plain.HitShown(attacker, victim, critical);
        public int ScoreboardClass(EntityHandle player) => Classes.GetValueOrDefault(player);
    }

    /// <summary>HL2MP's game with the board's view.</summary>
    private sealed class Game(IBotGameView view) : IBotGame
    {
        private readonly IBotGame _hl2mp = TestGames.Hl2mp();

        public IDecider Decider(BrainSetup setup) => _hl2mp.Decider(setup);
        public WeaponKnowledge Weapons() => new([]);
        public AbilityTable Abilities => default;
        public MapKnowledge Map(string mapName, MapEntities entities, WeaponKnowledge weapons) => new(mapName, [], [], weapons);
        public KeyValuePair<string, string>[] UserInfo(AiRandom random, int team, int teams) => [];
        public string GrenadeWeapon => "";
        public bool Thrown(in WeaponType weapon) => false;
        public IBotGameView View { get; } = view;
    }

    private const int Red = 2, Sniper = 2;

    private readonly Players _players = new();
    private readonly Lines _log = new();
    private readonly AiBots _bots;
    private readonly ServerAiSession _ai;
    private readonly BoardView _view = new();
    private readonly Game _game;
    private readonly Dictionary<EntityHandle, int> _team = new();
    private readonly EntityHandle _human = new((uint)(0x0005_0000 * 8 + 2));   // slot 2
    private int _tick;

    public CombatTapBoardTests()
    {
        var game = _game = new Game(_view);
        _bots = new AiBots(_players, new Runner(), DispatchProxy.Create<IEnginePlayers, Defaults>(), DispatchProxy.Create<IEngineEntities, Defaults>(),
                           WeaponCatalog.Stock(), DispatchProxy.Create<IEngineFrame, Defaults>(), new Navigation(), game,
                           DispatchProxy.Create<IBotInventory, Defaults>(), new Names(), new ScoreboardTags(), _log);
        _ai = new ServerAiSession(new Navigation(), game, null!, _log, DeclaredConVars.Fresh<AiThreadsConVar>(), DeclaredConVars.Fresh<AiSyncConVar>());
    }

    private EntityHandle Bot => _players.Made[0].Player;

    private ActorId HumanId => ActorDirectory.HumanActor(2, _human);

    private (CombatTap Tap, AiSenses Senses) Tap()
    {
        new AiBotAddCommand(new AiRoster(_bots, new NoProfiles(), new BotRosterTests.Slots(), _log, new FakeRosterTeams()), _log, new RecordingNotices())
            .RunLine("Alyx hard");
        (_team[Bot], _team[_human]) = (Red, Red);
        _view.Classes[_human] = Sniper;
        var world = new SenseWorld();
        var pass = new VisionPass(world.Engine(), world.Entities(), world.Traces());
        IBotGame game = _game;
        var builder = new SnapshotBuilder(world.Engine(), WeaponCatalog.Stock(), null!, world.Stance(), new FakeTeams(), game, null!, new ShownActors(game));
        var senses = new AiSenses(_bots, _ai, pass, builder, null!, null!, _log, new ReferenceRecorder(_ai, pass));
        IEnginePlayers players = FakeEngine.Of<IEnginePlayers>((m, a) => m.Name switch
        {
            "IsAlive" => true,
            "GetObserverMode" => ObserverMode.None,
            "GetTeam" => _team.GetValueOrDefault((EntityHandle)a[0]!),
            _ => throw FakeEngine.Unasked(m),
        });
        IEngineEntities entities = FakeEngine.Of<IEngineEntities>((m, a) => m.Name switch
        {
            "GetIndex" => (int)((EntityHandle)a[0]!).Value & 0x1FFF,
            _ => throw FakeEngine.Unasked(m),
        });
        IEngineFrame frame = FakeEngine.Of<IEngineFrame>((m, _) => m.Name switch
        {
            "TickCount" => _tick,
            _ => throw FakeEngine.Unasked(m),
        });
        var teams = new FakeTeams().Put(Bot, Red).Put(_human, Red);
        var tap = new CombatTap(senses, pass, _bots, players, entities, Directory([Bot, _human]), frame, null!, null!, teams, game, null!);
        _ai.Recording.Start(_file, new AiRecordingHeader(1, "ss_test", 0, 0, VisionPass.Slots, ServerAiSession.SightedCapacity));
        return (tap, senses);
    }

    /// <summary>The tap's frame at <paramref name="tick"/>.</summary>
    private void At(CombatTap tap, int tick)
    {
        _tick = tick;
        tap.OnPostThink(0.015f);
    }

    /// <summary>The scoreboard rows the bot was told of the human, with the tick each was told at.</summary>
    private List<AiEvent> HumanRows()
    {
        _ai.Recording.Stop();
        return [.. Record.Recordings.Records(File.ReadAllBytes(_file)).Where(r => r.Type == AiRecordType.Event)
                         .Select(r => AiRecordFormat.ReadEvent(new BinaryReader(new MemoryStream(r.Payload))))
                         .Where(e => e.Kind == AiEventKind.ScoreboardRow && e.Other == HumanId)];
    }

    /// <summary>
    /// At the board's tick the bot is told its teammate's row with his team and his class as the game's view answers them
    /// (review r5-snp3 R1: Scores could drop or swap the two readers, and every row's class would be 0 in a game).
    /// </summary>
    [Fact]
    public void TheBotIsToldItsMatesRowWithHisTeamAndClass()
    {
        (CombatTap tap, _) = Tap();
        At(tap, 66);
        AiEvent row = Assert.Single(HumanRows());
        Assert.Equal((AiEventKind.ScoreboardRow, (float)Red, (float)Sniper), (row.Kind, row.Position.X, row.Position.Y));
    }

    /// <summary>
    /// A human who goes to watch and comes back is told again: told at 66, nothing at 132 (no change), gone to watch at 138,
    /// back at 144, and his row again at 165 (review r5-snp3 T4: the re-tell had no fact).
    /// </summary>
    [Fact]
    public void AHumanBackFromWatchingIsToldAgain()
    {
        (CombatTap tap, _) = Tap();
        At(tap, 66);
        At(tap, 132);
        _team[_human] = Observers.TeamSpectator;
        At(tap, 138);
        _team[_human] = Red;
        At(tap, 144);
        At(tap, 165);
        Assert.Equal(new[] { 66, 165 }, HumanRows().Select(e => e.Tick.Value).ToArray());
    }

    /// <summary>
    /// Brains made again (a room's navigation installed) are told the board again, though nothing on it changed: told at 66,
    /// nothing at 132, the brains remade, and the row again at 165 (review r5-snp3 T3: a remade brain was told nothing until
    /// a row changed).
    /// </summary>
    [Fact]
    public void BrainsMadeAgainAreToldTheBoardAgain()
    {
        (CombatTap tap, AiSenses senses) = Tap();
        At(tap, 66);
        At(tap, 132);
        senses.RemakeBrains();
        At(tap, 165);
        Assert.Equal(new[] { 66, 165 }, HumanRows().Select(e => e.Tick.Value).ToArray());
    }
}
