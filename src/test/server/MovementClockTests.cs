using System.Runtime.InteropServices;

using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Server.Interop;
using SourceSharp.Shared;

using Xunit;

using static SourceSharp.Tests.TestServices;

namespace SourceSharp.Tests;

/// <summary>
/// The movement's CheckStuck clock (lane r5fast): the engine's wall clock at
/// the real speed, as stock's <c>engine-&gt;Time()</c>; the game's curtime in
/// the benchmark mode, where a wall second is several game seconds.
/// </summary>
public sealed unsafe class MovementClockTests : IDisposable
{
    private readonly CGlobalVarsRaw* _globals = (CGlobalVarsRaw*)NativeMemory.AllocZeroed((nuint)sizeof(CGlobalVarsRaw));

    public void Dispose() => NativeMemory.Free(_globals);

    private sealed class NoBenchmark : IDedicatedBenchmark
    {
        public void SetBenchmarkMode(bool on) { }
        public bool IsDedicatedServer() => true;
    }

    /// <summary>The engine's wall clock, at a time no game clock reads.</summary>
    private sealed class Wall : IWallClock
    {
        public float Time() => 4321.25f;
    }

    [Fact]
    public void The_clock_is_built_from_the_servers_registrations()
    {
        ServiceContainer services = DedicatedBenchmarkModeTests.ServerServices();
        services.AddInstance(DeclaredConVars.Fresh<SvStressBotsConVar>());
        services.AddInstance(services.Create<DedicatedBenchmarkMode>());

        Assert.NotNull(services.Create<MovementClock>());
    }

    private (MovementClock Clock, DedicatedBenchmarkMode Mode) Clock()
    {
        var environment = Fake();
        environment.Returns("Environment.Globals", new Globals(_globals));
        _globals->curtime = 125.5f;
        var mode = new DedicatedBenchmarkMode(new NoBenchmark(), DeclaredConVars.Holding<SvStressBotsConVar>("0"));

        return (new MovementClock(new Wall(), environment, mode), mode);
    }

    [Fact]
    public void At_the_real_speed_the_movements_clock_is_the_engines_wall_clock()
    {
        var (clock, _) = Clock();

        Assert.Equal(4321.25f, clock.Now());
    }

    [Fact]
    public void In_the_benchmark_mode_the_movements_clock_is_the_games()
    {
        var (clock, mode) = Clock();

        mode.Set(true);

        Assert.Equal(125.5f, clock.Now());
    }
}
