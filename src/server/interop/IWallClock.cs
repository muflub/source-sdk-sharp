namespace SourceSharp.Server.Interop;

/// <summary>
/// The engine's wall clock, <c>IVEngineServer::Time</c> (through the
/// <c>Time</c> forwarder): stock CheckStuck's throttle clock, which the
/// server's <c>MovementClock</c> answers outside the benchmark mode.
/// </summary>
public interface IWallClock
{
    /// <summary><c>engine-&gt;Time()</c>: seconds of the process's wall clock.</summary>
    float Time();
}
