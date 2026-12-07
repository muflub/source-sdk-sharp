using SourceSharp.Abi;
using SourceSharp.Shared;

namespace SourceSharp.Server;

/// <summary>
/// The round, its timer, the control points and the flags as the teamplay game events tell them (lane r5evt), for a
/// mod's listener: a mod reaches events only as hook interfaces (the user's ruling of 2026-09-30; SS0013), so a class
/// that wants them implements this and joins the chain, and <see cref="TeamplayEventLink"/> calls it as each event is
/// dispatched. Every member has an empty default: a listener writes only the events it hears. Several listeners order
/// by <see cref="IOrderedHook"/>.
/// </summary>
public interface ITeamplayEventHook
{
    void OnRoundStart(TeamplayRoundStartArgs e) { }

    void OnRoundActive() { }

    void OnRoundWin(TeamplayRoundWinArgs e) { }

    void OnRoundStalemate(TeamplayRoundStalemateArgs e) { }

    void OnSetupFinished() { }

    void OnRestartRound() { }

    void OnGameOver(TeamplayGameOverArgs e) { }

    void OnUpdateTimer() { }

    void OnTimerTimeAdded(TeamplayTimerTimeAddedArgs e) { }

    void OnPreRoundTimeLeft(TeamplayPreRoundTimeLeftArgs e) { }

    void OnPointStartCapture(TeamplayPointStartCaptureArgs e) { }

    void OnPointCaptured(TeamplayPointCapturedArgs e) { }

    void OnCaptureBlocked(TeamplayCaptureBlockedArgs e) { }

    void OnCaptureBroken(TeamplayCaptureBrokenArgs e) { }

    void OnPointLocked(TeamplayPointLockedArgs e) { }

    void OnPointUnlocked(TeamplayPointUnlockedArgs e) { }

    void OnFlagEvent(TeamplayFlagEventArgs e) { }

    void OnFlagCaptured(CtfFlagCapturedArgs e) { }
}

/// <summary>
/// The core's adapter of the teamplay events to <see cref="ITeamplayEventHook"/>: it takes each event by constructor and
/// calls the chain as the engine dispatches it. Registered by the server module beside its chain's factory (the core
/// declares no side services); a lifecycle participant only so the side builds it when it composes (the driver resolves
/// every <see cref="IGameLifecycle"/>), before the first map's events; it has nothing to do at any stage.
/// </summary>
public sealed class TeamplayEventLink : IGameLifecycle
{
    private readonly IHooks<ITeamplayEventHook> _hooks;

    /// <summary>Its own stage: two participants at one order refuse the side's load (live: at 0 beside NetTrafficProfiler).</summary>
    public int LifecycleOrder => (int)LifecycleStage.TeamplayEvents;

    /// <summary>Events passed to the chain, all told: for the facts and the counters.</summary>
    public long Passed { get; private set; }

    public TeamplayEventLink(IHooks<ITeamplayEventHook> hooks,
                             IGameEvent<TeamplayRoundStartArgs> roundStart, IGameEvent<TeamplayRoundActiveArgs> roundActive,
                             IGameEvent<TeamplayRoundWinArgs> roundWin, IGameEvent<TeamplayRoundStalemateArgs> stalemate,
                             IGameEvent<TeamplaySetupFinishedArgs> setupFinished, IGameEvent<TeamplayRestartRoundArgs> restartRound,
                             IGameEvent<TeamplayGameOverArgs> gameOver, IGameEvent<TeamplayUpdateTimerArgs> updateTimer,
                             IGameEvent<TeamplayTimerTimeAddedArgs> timeAdded, IGameEvent<TeamplayPreRoundTimeLeftArgs> preRound,
                             IGameEvent<TeamplayPointStartCaptureArgs> startCapture, IGameEvent<TeamplayPointCapturedArgs> captured,
                             IGameEvent<TeamplayCaptureBlockedArgs> blocked, IGameEvent<TeamplayCaptureBrokenArgs> broken,
                             IGameEvent<TeamplayPointLockedArgs> locked, IGameEvent<TeamplayPointUnlockedArgs> unlocked,
                             IGameEvent<TeamplayFlagEventArgs> flag, IGameEvent<CtfFlagCapturedArgs> flagCaptured)
    {
        _hooks = hooks ?? throw new ArgumentNullException(nameof(hooks));
        roundStart.Fired += e => Pass(nameof(ITeamplayEventHook.OnRoundStart), h => h.OnRoundStart(e));
        roundActive.Fired += _ => Pass(nameof(ITeamplayEventHook.OnRoundActive), h => h.OnRoundActive());
        roundWin.Fired += e => Pass(nameof(ITeamplayEventHook.OnRoundWin), h => h.OnRoundWin(e));
        stalemate.Fired += e => Pass(nameof(ITeamplayEventHook.OnRoundStalemate), h => h.OnRoundStalemate(e));
        setupFinished.Fired += _ => Pass(nameof(ITeamplayEventHook.OnSetupFinished), h => h.OnSetupFinished());
        restartRound.Fired += _ => Pass(nameof(ITeamplayEventHook.OnRestartRound), h => h.OnRestartRound());
        gameOver.Fired += e => Pass(nameof(ITeamplayEventHook.OnGameOver), h => h.OnGameOver(e));
        updateTimer.Fired += _ => Pass(nameof(ITeamplayEventHook.OnUpdateTimer), h => h.OnUpdateTimer());
        timeAdded.Fired += e => Pass(nameof(ITeamplayEventHook.OnTimerTimeAdded), h => h.OnTimerTimeAdded(e));
        preRound.Fired += e => Pass(nameof(ITeamplayEventHook.OnPreRoundTimeLeft), h => h.OnPreRoundTimeLeft(e));
        startCapture.Fired += e => Pass(nameof(ITeamplayEventHook.OnPointStartCapture), h => h.OnPointStartCapture(e));
        captured.Fired += e => Pass(nameof(ITeamplayEventHook.OnPointCaptured), h => h.OnPointCaptured(e));
        blocked.Fired += e => Pass(nameof(ITeamplayEventHook.OnCaptureBlocked), h => h.OnCaptureBlocked(e));
        broken.Fired += e => Pass(nameof(ITeamplayEventHook.OnCaptureBroken), h => h.OnCaptureBroken(e));
        locked.Fired += e => Pass(nameof(ITeamplayEventHook.OnPointLocked), h => h.OnPointLocked(e));
        unlocked.Fired += e => Pass(nameof(ITeamplayEventHook.OnPointUnlocked), h => h.OnPointUnlocked(e));
        flag.Fired += e => Pass(nameof(ITeamplayEventHook.OnFlagEvent), h => h.OnFlagEvent(e));
        flagCaptured.Fired += e => Pass(nameof(ITeamplayEventHook.OnFlagCaptured), h => h.OnFlagCaptured(e));
    }

    private void Pass(string what, Action<ITeamplayEventHook> call)
    {
        Passed++;
        _hooks.Each(what, call);
    }
}
