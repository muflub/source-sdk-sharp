namespace SourceSharp.Server.Interop;

/// <summary>
/// The engine's dedicated-server benchmark mode (lane r5fast):
/// <c>IVEngineServer::SetDedicatedServerBenchmarkMode</c>, through the
/// <c>SetDedicatedServerBenchmarkMode</c> forwarder. On, the host runs one tick
/// a frame with no wait (the engine's Host_AccumulateTime takes the tick
/// interval as the frame time, and a dedicated server's FilterTime no longer
/// waits for the next tick), so a bot-only game runs as fast as one frame can
/// be computed. Turning it on also sets the engine's <c>sv_stressbots 1</c>.
/// </summary>
public interface IDedicatedBenchmark
{
    /// <summary><c>engine-&gt;SetDedicatedServerBenchmarkMode( on )</c>.</summary>
    void SetBenchmarkMode(bool on);

    /// <summary>
    /// <c>engine-&gt;IsDedicatedServer()</c>: the mode is a dedicated server's; on
    /// a listen server the engine's flag would also lift fps_max
    /// and run the game at its frame rate over one tick.
    /// </summary>
    bool IsDedicatedServer();
}
