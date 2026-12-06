using SourceSharp.Abi;
using SourceSharp.Server.Interop;

namespace SourceSharp.Server;

/// <summary>
/// The clock the movement's CheckStuck throttle reads (stock's
/// <c>engine-&gt;Time()</c>, gamemovement.cpp's <c>CheckStuck</c>): the wall
/// clock at the real speed, as stock; in the benchmark mode the game's
/// (<c>gpGlobals-&gt;curtime</c>, the command's tick), because a wall second
/// is then several game seconds and a wedged player would try to unstick
/// itself that many times less often a game second. The clock goes back when
/// it changes source or a level restarts curtime: GameMovement.CheckStuck
/// takes a stamp ahead of the clock as stale.
/// </summary>
public sealed class MovementClock(IWallClock wall, IEngineEnvironment environment, DedicatedBenchmarkMode benchmark)
{
    public float Now()
    {
        if (benchmark.On)
        {
            Globals globals = environment.Globals;
            if (globals.IsAvailable)
                return globals.CurTime;
        }

        return wall.Time();
    }
}
