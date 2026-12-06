using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Ai.Server.Senses;

namespace SourceSharp.Ai.Server;

/// <summary>
/// The start of each tick under <c>ai_lockstep 1</c>: the brains' steps still on the workers are finished, and the game's
/// own work they asked for settled, before anything of the tick runs (<see cref="AiSession.FinishInFlight"/>).
/// At the real speed the engine waits between ticks and the workers usually finish in that wait (4 to 12% of the steps
/// were still running at the next tick's start in lane r5fast2's real-speed lockstep runs); the benchmark mode
/// (<c>ss_benchmark_mode 1</c>) has no wait, and its steps ran alongside the next tick's bot moves and world. First of the
/// AI's tick work: before the navigation (<see cref="Nav.AiNav"/>, +400), the jumps and the bots' commands (+500).
/// </summary>
[SideService(Side.Server)]
public sealed class AiLockstepTickStart(ServerAiSession ai) : IFrameLifecycle
{
    public int FrameOrder => ModStages.First + 390;

    public void OnPreThink(float frameTime) => ai.Session.FinishInFlight();
}
