namespace SourceSharp.Ai.TF2.Senses;

/// <summary>
/// What the bots were last told of the HUD's round timer, counted down as their memory counts it
/// (<see cref="BotMemory.RoundTimeLeft"/>), and whether the HUD's timer now differs from that (lane r5evt, review N1). The
/// timer events fire at moments the timer does not show what follows: <c>teamplay_setup_finished</c> fires with the setup
/// timer at 0 and the round's time set only after it (TeamRoundTimer's order, stock's
/// <c>teamplay_round_timer.cpp:883-893</c>), and a Pause, Resume or SetTime input fires none. A client's HUD reads the
/// timer every frame; the bots are told again whenever what they hold is out by more than <see cref="DriftSeconds"/>,
/// the timer appears or goes, or its pause changes.
/// </summary>
public sealed class TFTimerWatch(float tickSeconds)
{
    /// <summary>The most what the bots hold may differ from the HUD's timer before they are told it again.</summary>
    public const float DriftSeconds = 1f;

    private bool _told;
    private Tick _at;
    private float _seconds;
    private bool _paused;

    /// <summary>The bots were told <paramref name="seconds"/> left (-1 none), <paramref name="paused"/> or not, at <paramref name="at"/>.</summary>
    public void Told(Tick at, float seconds, bool paused) => (_told, _at, _seconds, _paused) = (true, at, seconds, paused);

    /// <summary>Whether the bots were told anything yet this level.</summary>
    public bool Holds => _told;

    /// <summary>Forgets what was told (a new level's bots hold nothing).</summary>
    public void Clear() => _told = false;

    /// <summary>What the bots hold at <paramref name="now"/>: the told seconds, counted down unless paused; -1 for no timer.</summary>
    public float Held(Tick now)
        => _seconds < 0f ? -1f : _paused ? _seconds : MathF.Max(0f, _seconds - (now - _at) * tickSeconds);

    /// <summary>Whether the HUD's <paramref name="seconds"/> (-1 none) and <paramref name="paused"/> at <paramref name="now"/> differ from what the bots hold.</summary>
    public bool Differs(Tick now, float seconds, bool paused)
    {
        if (!_told || paused != _paused || (seconds < 0f) != (_seconds < 0f))
            return true;
        return seconds >= 0f && MathF.Abs(seconds - Held(now)) > DriftSeconds;
    }
}
