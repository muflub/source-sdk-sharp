using SourceSharp.Abi;
using SourceSharp.Server.Interop;

namespace SourceSharp.Server;

/// <summary>
/// The engine's dedicated-server benchmark mode, as this side holds it (lane
/// r5fast): the tools' fast mode for bot-only games, in place of
/// <c>host_timescale</c>. On, the host runs one tick a frame with no wait
/// (<c>IVEngineServer::SetDedicatedServerBenchmarkMode</c>, read by the
/// engine's Host_AccumulateTime and FilterTime), so every tick is a
/// frame of its own: no once-a-frame work falls behind a frame of several
/// ticks, as it did at host_timescale 8 (40 frames for 2002 ticks).
///
/// <para>
/// The engine's call also sets <c>sv_stressbots 1</c>, which makes the server
/// build and send snapshots to the bots as to clients (stock's server
/// benchmark wanted that load). That is not the game being measured, so the
/// value it had before is put back.
/// </para>
/// </summary>
public sealed class DedicatedBenchmarkMode
{
    private readonly IDedicatedBenchmark _engine;
    private readonly SvStressBotsConVar _stressBots;

    public DedicatedBenchmarkMode(IDedicatedBenchmark engine, SvStressBotsConVar stressBots)
    {
        _engine = engine;
        _stressBots = stressBots;
    }

    /// <summary>Whether the mode is on: one tick a frame, the game's clock in place of the wall's.</summary>
    public bool On { get; private set; }

    /// <summary>Whether the last <see cref="Set"/> was refused: a listen server.</summary>
    public bool Refused { get; private set; }

    /// <summary>
    /// Turns the mode on or off, putting <c>sv_stressbots</c> back where turning
    /// it on moved it. Refused on a listen server (false), where the engine's
    /// flag also lifts fps_max: its game would run at its
    /// frame rate over one tick, not as fast as a dedicated server computes.
    /// </summary>
    public bool Set(bool on)
    {
        Refused = on && !_engine.IsDedicatedServer();
        if (Refused)
            return false;

        int stress = _stressBots.Value;
        _engine.SetBenchmarkMode(on);
        if (on)
            _stressBots.SetValue(stress);
        On = on;
        return true;
    }

    /// <summary>The state, as the command prints it: one line, read by the tools.</summary>
    public string Line()
        => Refused
            ? "[SourceSharp] ss_benchmark_mode refused: a dedicated server's mode, and this is a listen server\n"
            : $"[SourceSharp] ss_benchmark_mode {(On ? 1 : 0)}: "
            + (On ? "one tick a frame, no wait" : "the real speed")
            + $" (sv_stressbots {_stressBots.Value})\n";
}

/// <summary>
/// <c>ss_benchmark_mode [0|1]</c>: sets the engine's dedicated-server benchmark
/// mode (<see cref="DedicatedBenchmarkMode"/>), or with no argument says it.
/// A cheat, as <c>host_timescale</c> is.
/// </summary>
[ConCommand("ss_benchmark_mode", Flags = ConVarFlags.Cheat,
    Help = "1 runs the host one tick a frame with no wait (a dedicated server as fast as it can compute), the movement "
         + "on the game's clock; 0 the real speed. No argument says which.")]
public sealed class BenchmarkModeCommand(DedicatedBenchmarkMode mode, IEngineConsole console)
{
    public void Execute(int? on = null)
    {
        if (on is { } value)
            mode.Set(value != 0);
        console.Msg(mode.Line());
    }
}
