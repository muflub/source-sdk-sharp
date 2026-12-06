using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Server.Interop;

using Xunit;

using static SourceSharp.Tests.TestServices;

namespace SourceSharp.Tests;

/// <summary>
/// The tools' fast mode (lane r5fast): <c>ss_benchmark_mode</c> sets the
/// engine's dedicated-server benchmark mode, puts back the <c>sv_stressbots</c>
/// the engine's call moves.
/// </summary>
public sealed class DedicatedBenchmarkModeTests
{
    /// <summary>The engine's call as the real engine makes it: turning the mode on sets sv_stressbots 1.</summary>
    private sealed class Engine(SvStressBotsConVar stressBots, bool dedicated = true) : IDedicatedBenchmark
    {
        public List<bool> Calls { get; } = [];

        public bool IsDedicatedServer() => dedicated;

        public void SetBenchmarkMode(bool on)
        {
            Calls.Add(on);
            if (on)
                stressBots.Hold("1");
        }
    }

    private static (DedicatedBenchmarkMode Mode, Engine Engine, RecordingEngine Console, SvStressBotsConVar StressBots) Rig(string stressBots = "0", bool dedicated = true)
    {
        var console = Fake();
        var convar = DeclaredConVars.Holding<SvStressBotsConVar>(stressBots);
        var engine = new Engine(convar, dedicated);
        return (new DedicatedBenchmarkMode(engine, convar), engine, console, convar);
    }

    [Fact]
    public void Turning_it_on_sets_the_engines_mode()
    {
        var (mode, engine, _, _) = Rig();

        mode.Set(true);

        Assert.Equal(new[] { true }, engine.Calls);
        Assert.True(mode.On);
    }

    [Fact]
    public void Turning_it_on_puts_sv_stressbots_back_where_it_was()
    {
        var (mode, _, _, stressBots) = Rig(stressBots: "0");

        mode.Set(true);

        // The engine's call set 1; the 0 it had is back: the bots get no snapshots they would not have had.
        Assert.Equal(0, stressBots.Value);
    }

    [Fact]
    public void An_operators_sv_stressbots_1_is_kept()
    {
        var (mode, _, _, stressBots) = Rig(stressBots: "1");

        mode.Set(true);

        Assert.Equal(1, stressBots.Value);
    }

    [Fact]
    public void A_listen_server_refuses_it_and_the_command_says_so()
    {
        var (mode, engine, console, _) = Rig(dedicated: false);

        new BenchmarkModeCommand(mode, console).Execute(1);

        Assert.Empty(engine.Calls);
        Assert.False(mode.On);
        var said = Assert.Single(console.AllOf("Console.Msg"));
        Assert.StartsWith("[SourceSharp] ss_benchmark_mode refused", (string)said.Args[0]!, StringComparison.Ordinal);
    }

    [Fact]
    public void A_listen_server_may_still_turn_it_off()
    {
        var (mode, engine, _, _) = Rig(dedicated: false);

        Assert.True(mode.Set(false));
        Assert.Equal(new[] { false }, engine.Calls);
    }

    [Fact]
    public void Turning_it_off_clears_the_engines_mode()
    {
        var (mode, engine, _, _) = Rig();
        mode.Set(true);

        mode.Set(false);

        Assert.Equal(new[] { true, false }, engine.Calls);
        Assert.False(mode.On);
    }

    [Fact]
    public void The_command_sets_the_mode_and_says_it()
    {
        var (mode, engine, console, _) = Rig();

        new BenchmarkModeCommand(mode, console).Execute(1);

        Assert.Equal(new[] { true }, engine.Calls);
        var said = Assert.Single(console.AllOf("Console.Msg"));
        Assert.StartsWith("[SourceSharp] ss_benchmark_mode 1: one tick a frame", (string)said.Args[0]!, StringComparison.Ordinal);
    }

    [Fact]
    public void The_command_with_no_argument_says_the_mode_and_changes_nothing()
    {
        var (mode, engine, console, _) = Rig();

        new BenchmarkModeCommand(mode, console).Execute();

        Assert.Empty(engine.Calls);
        var said = Assert.Single(console.AllOf("Console.Msg"));
        Assert.StartsWith("[SourceSharp] ss_benchmark_mode 0: the real speed", (string)said.Args[0]!, StringComparison.Ordinal);
    }

    /// <summary>The server's registrations, as its composition builds them over a test side.</summary>
    internal static ServiceContainer ServerServices()
    {
        EngineSide side = TestSides.Create(Side.Server);
        var services = new ServiceContainer().AddInstance(new StandaloneMirror());
        new ServerModuleEngine(side).AddTo(services);
        return services;
    }

    [Fact]
    public void The_mode_and_its_command_are_built_from_the_servers_registrations()
    {
        ServiceContainer services = ServerServices();
        services.AddInstance(DeclaredConVars.Fresh<SvStressBotsConVar>());
        var mode = services.Create<DedicatedBenchmarkMode>();
        services.AddInstance(mode);

        Assert.NotNull(services.Create<BenchmarkModeCommand>());
    }
}
