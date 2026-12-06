namespace SourceSharp.Ai.Server;

/// <summary>
/// A game's own work off the main thread that its brains read back (the TF2 bots' jump desk): under <c>ai_lockstep 1</c>
/// the session settles it at each tick's start once the steps still running are finished (<see cref="AiSession.FinishInFlight"/>),
/// and again at the tick's senses, once the steps of the earlier ticks are back and before this tick's are handed over,
/// so what a brain asked for is answered by its next step however fast the server runs. The binding of a game that has
/// such work registers one; none, and nothing is settled.
/// </summary>
public interface IAiLockstepWork
{
    /// <summary>Finishes everything asked for so far, on the calling thread if no worker is at it. Main thread.</summary>
    void Settle();
}
