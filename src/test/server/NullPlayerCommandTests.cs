using System.Reflection;
using System.Runtime.InteropServices;

using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Server.Interop;
using SourceSharp.Shared;

using Xunit;

namespace SourceSharp.Tests;

/// <summary>
/// Stock's null command for a silent player (<c>CBasePlayer::PhysicsSimulate</c>, player.cpp:3385-3390): a human
/// whose commands have not run for <c>sv_player_usercommand_timeout</c> (3 s) runs one null command a frame, so its
/// PreThink still runs; a bot never does (player.h:606). Since each player's PreThink runs once a command (74a83e782e),
/// without it a stalled client would get none.
/// </summary>
public sealed unsafe class NullPlayerCommandTests : IDisposable
{
    private static readonly EntityHandle Human = new(0x0001_0002u);
    private static readonly EntityHandle Bot = new(0x0002_0003u);

    private sealed class Env : IEngineEnvironment, IDisposable
    {
        public readonly CGlobalVarsRaw* Raw = (CGlobalVarsRaw*)NativeMemory.AllocZeroed((nuint)sizeof(CGlobalVarsRaw));
        public nint GetInterface(string name) => 0;
        public Globals Globals => new(Raw);
        public void Dispose() => NativeMemory.Free(Raw);
    }

    private readonly Env _env = new();

    public NullPlayerCommandTests()
    {
        _env.Raw->interval_per_tick = 0.015f;
        _env.Raw->frametime = 0.015f;
        _env.Raw->curtime = 10f;
        _env.Raw->tickcount = 667;
        _env.Raw->maxClients = 8;
    }

    public void Dispose() => _env.Dispose();

    private sealed class Player : ScriptedEntity;

    private sealed class Directory(params EntityHandle[] players) : IEntityDirectory
    {
        private readonly ScriptedEntity[] _players = [.. players.Select(h => new Player { Handle = h })];
        public ScriptedEntity? Get(EntityHandle handle) => _players.FirstOrDefault(p => p.Handle == handle);
        public ScriptedEntity? FindByName(string name) => null;
        public IEnumerable<ScriptedEntity> OfClass(string className) => className == EntityNames.Player ? _players : [];
        public bool IsRegistered(string className) => false;
        public IReadOnlyList<ScriptedClassInfo> DescribeClasses() => [];
    }

    private sealed class Nulls : INullPlayerCommands
    {
        public readonly List<EntityHandle> Ran = new();

        public bool Run(EntityHandle player)
        {
            Ran.Add(player);
            return true;
        }
    }

    private (PlayerUsercommandTimeout Timeout, Nulls Nulls, PlayerCommandQueue Queue, ServerPlayerMoves Moves) Rig(
        string? timeout = null, params EntityHandle[] players)
    {
        var queue = new PlayerCommandQueue(new RecordingLog());
        var moves = new ServerPlayerMoves();
        var nulls = new Nulls();
        var rule = new PlayerUsercommandTimeout(new Directory(players.Length > 0 ? players : [Human]), moves, queue, nulls,
                                                _env, DeclaredConVars.Holding<PlayerUsercommandTimeoutConVar>(timeout));
        return (rule, nulls, queue, moves);
    }

    //-------------------------------------------------------------------------
    // The timeout: who runs a null command, and when.
    //-------------------------------------------------------------------------

    [Fact]
    public void A_human_silent_past_the_timeout_runs_one_null_command_a_frame()
    {
        var (timeout, nulls, queue, _) = Rig();
        queue.StampCommandTime(Human, 10f);
        _env.Raw->curtime = 13.5f;

        Assert.Equal(1, timeout.RunFrame());
        Assert.Equal([Human], nulls.Ran);

        // A null command is not a usercmd: the next frame, still silent, runs another (stock's time is only set by one).
        _env.Raw->curtime = 13.515f;
        Assert.Equal(1, timeout.RunFrame());
        Assert.Equal([Human, Human], nulls.Ran);
    }

    [Fact]
    public void A_human_inside_the_timeout_runs_none()
    {
        var (timeout, nulls, queue, _) = Rig();
        queue.StampCommandTime(Human, 10f);

        _env.Raw->curtime = 12.9f;
        Assert.Equal(0, timeout.RunFrame());

        // Stock's test is "more than": exactly the timeout is not past it.
        _env.Raw->curtime = 13f;
        Assert.Equal(0, timeout.RunFrame());

        Assert.Empty(nulls.Ran);
    }

    [Fact]
    public void A_bot_never_runs_one()
    {
        var (timeout, nulls, _, moves) = Rig(null, Bot, Human);
        moves.For(Bot).Move.Flags |= ServerCommandRules.FlClient | ServerCommandRules.FlFakeClient;
        _env.Raw->curtime = 500f;

        timeout.RunFrame();

        // The human beside it, silent as long, does: the bot's flag is what kept it out.
        Assert.Equal([Human], nulls.Ran);
    }

    [Fact]
    public void A_human_who_never_sent_a_command_counts_from_zero()
    {
        // m_flLastUserCommandTime starts at 0 (player.cpp:651).
        var (timeout, _, _, _) = Rig();

        Assert.False(timeout.Due(Human, 2.9f));
        Assert.True(timeout.Due(Human, 3.1f));
    }

    [Fact]
    public void A_last_command_time_ahead_of_the_clock_counts_as_zero()
    {
        // An earlier level's time (the clock restarts at a level change; stock's new player entity starts from 0).
        var (timeout, _, queue, _) = Rig();
        queue.StampCommandTime(Human, 900f);

        Assert.True(timeout.Due(Human, 5f));
    }

    [Fact]
    public void The_timeout_is_the_convars()
    {
        var (timeout, _, queue, _) = Rig("10");
        queue.StampCommandTime(Human, 10f);

        Assert.False(timeout.Due(Human, 15f));
        Assert.True(timeout.Due(Human, 20.5f));
    }

    [Fact]
    public void The_convar_mirrors_stocks_default()
        => Assert.Equal(3f, DeclaredConVars.Fresh<PlayerUsercommandTimeoutConVar>().Value);

    //-------------------------------------------------------------------------
    // The queue: the null command's run, and the time it is measured from.
    //-------------------------------------------------------------------------

    private sealed class Sink : IPlayerCommandSink
    {
        public readonly List<string> Calls;
        public Sink(List<string> calls) => Calls = calls;
        public void Command(EntityHandle player, in UserCmd cmd, int phase) => Calls.Add($"phase {phase}");
        public void Buttons(EntityHandle player, int buttons) => Calls.Add($"buttons {buttons}");
    }

    [Fact]
    public void A_null_command_runs_its_stages_and_its_PreThink_once()
    {
        var queue = new PlayerCommandQueue(new RecordingLog());
        var calls = new List<string>();
        UserCmd cmd = default;

        bool ran = queue.RunNull(Human, in cmd, new Sink(calls), (_, _, stage, in _) =>
        {
            calls.Add($"stage {stage}");
            return 1;
        });

        Assert.True(ran);
        Assert.Equal(["stage 0", "phase 0", "stage 3", "stage 1", "phase 1", "buttons 0", "stage 2"], calls);
        Assert.Equal(1, queue.Counters().Ran);
        Assert.Equal(0, queue.Depth(Human));
    }

    [Fact]
    public void A_refused_null_command_runs_no_PreThink()
    {
        var queue = new PlayerCommandQueue(new RecordingLog());
        var calls = new List<string>();
        UserCmd cmd = default;

        Assert.False(queue.RunNull(Human, in cmd, new Sink(calls), (_, _, _, in _) => 0));

        Assert.Empty(calls);
        Assert.Equal(0, queue.Counters().Ran);
    }

    [Fact]
    public void A_silent_players_last_command_time_outlives_other_players_batches()
    {
        // The queues are pruned after 256 batches unwritten; with eight players that is under a second, so the time a
        // timeout of three seconds is measured from may not live in them.
        var queue = new PlayerCommandQueue(new RecordingLog());
        queue.StampCommandTime(Human, 10f);
        UserCmd one = default;
        int order;
        queue.Queue(Human, &one, 1, 1, 0, &order, 1);

        for (uint i = 0; i < 300; i++)
            queue.Queue(new EntityHandle(0x0100_0000u + i), &one, 1, 1, 0, &order, 1);

        Assert.Equal(10f, queue.LastCommandTime(Human));
        Assert.Equal(0f, queue.LastCommandTime(Bot));
    }

    //-------------------------------------------------------------------------
    // The wiring, over IL: the time is stamped when a human's commands run, and the timeout runs each frame.
    //-------------------------------------------------------------------------

    [Fact]
    public void A_humans_commands_stamp_its_last_command_time()
    {
        MethodInfo run = typeof(PlayerCommandsBinding).GetMethod(nameof(PlayerCommandsBinding.PlayerRunCommands))!;
        string[] callees = [.. IlCallCensus.CalleesOf(run).Select(m => m.DeclaringType?.Name + "." + m.Name)];

        Assert.Contains("PlayerCommandQueue.StampCommandTime", callees);
    }

    [Fact]
    public void Each_frame_runs_the_timeout_after_the_queued_commands()
    {
        InterfaceMapping map = typeof(StandaloneHierarchy).GetInterfaceMap(typeof(IFrameLifecycle));
        MethodInfo think = map.TargetMethods[Array.FindIndex(map.InterfaceMethods, m => m.Name == nameof(IFrameLifecycle.OnThink))];
        string[] callees = [.. IlCallCensus.CalleesOf(think).Select(m => m.DeclaringType?.Name + "." + m.Name)];

        int commands = Array.IndexOf(callees, "IEngineFrame.StandalonePlayerCommands");
        int timeout = Array.IndexOf(callees, "PlayerUsercommandTimeout.RunFrame");
        Assert.True(commands >= 0 && timeout > commands, string.Join(", ", callees));
    }
}
