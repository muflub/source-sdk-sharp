using SourceSharp.Abi;

namespace SourceSharp.Shared;

// The round, its clock, the control points and the flags, as the teamplay game
// events tell every client (lane r5evt, the user's ask of 2026-12-06: "the ai
// system should subscribe to all game events like round timer, round ending,
// point being capped, point capped"). TF2's own event file (resource/
// modevents.res in its content) declares each, and the fields here are the ones
// it declares and the TF port's firing sites set: the round announcer
// (GameEventRoundAnnouncer), the round timer (TeamRoundTimer), the objectives'
// bus (ObjectiveGameEvents) and the flags' (CtfGameEvents). A field the sender
// never set reads zero, as the engine's KeyValues answers it.
//
// A class here is also what makes the server create the event at all: the
// engine's unforced create answers none for an event nobody listens for, so in a
// game with no client (a dedicated server of bots) an event without a class was
// never made. Every args type is its own, so each event is reachable as
// IGameEvent<TArgs> (AddEventsTo registers the first holder of an args type
// only).

/// <summary><c>teamplay_round_active</c>: the pre-round is over and the round is under way (the HUD's round start).</summary>
public readonly record struct TeamplayRoundActiveArgs;

[GameEvent("teamplay_round_active")]
public sealed class TeamplayRoundActiveEvent : IGameEvent<TeamplayRoundActiveArgs>
{
    public event Action<TeamplayRoundActiveArgs>? Fired;

    public void Raise(TeamplayRoundActiveArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader) => Raise(default);
}

/// <summary>
/// <c>teamplay_round_win</c>: a team won the round. <see cref="RoundTime"/> is the round's length in seconds (sent as text
/// for want of a float setter; the reader parses it); <see cref="FlagCapLimit"/> the flag capture limit and
/// <see cref="LosingTeamNumCaps"/> the captures the losing team made this round, as stock's
/// <c>FillOutTeamplayRoundWinEvent</c> fills them.
/// </summary>
public readonly record struct TeamplayRoundWinArgs(
    int Team, int WinReason, int FlagCapLimit, bool FullRound, float RoundTime, int LosingTeamNumCaps, bool WasSuddenDeath);

[GameEvent("teamplay_round_win")]
public sealed class TeamplayRoundWinEvent : IGameEvent<TeamplayRoundWinArgs>
{
    public event Action<TeamplayRoundWinArgs>? Fired;

    public void Raise(TeamplayRoundWinArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader)
        => Raise(new TeamplayRoundWinArgs(
            reader.GetInt("team"),
            reader.GetInt("winreason"),
            reader.GetInt("flagcaplimit"),
            reader.GetInt("full_round") != 0,
            reader.GetFloat("round_time"),
            reader.GetInt("losing_team_num_caps"),
            reader.GetInt("was_sudden_death") != 0));
}

/// <summary><c>teamplay_round_stalemate</c>: sudden death or a stalemate begins, and why (the rules' stalemate reason).</summary>
public readonly record struct TeamplayRoundStalemateArgs(int Reason);

[GameEvent("teamplay_round_stalemate")]
public sealed class TeamplayRoundStalemateEvent : IGameEvent<TeamplayRoundStalemateArgs>
{
    public event Action<TeamplayRoundStalemateArgs>? Fired;

    public void Raise(TeamplayRoundStalemateArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader) => Raise(new TeamplayRoundStalemateArgs(reader.GetInt("reason")));
}

/// <summary><c>teamplay_setup_finished</c>: the setup timer ran out and the gates open.</summary>
public readonly record struct TeamplaySetupFinishedArgs;

[GameEvent("teamplay_setup_finished")]
public sealed class TeamplaySetupFinishedEvent : IGameEvent<TeamplaySetupFinishedArgs>
{
    public event Action<TeamplaySetupFinishedArgs>? Fired;

    public void Raise(TeamplaySetupFinishedArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader) => Raise(default);
}

/// <summary><c>teamplay_restart_round</c>: the round is being restarted (mp_restartgame, a ready-up's restart).</summary>
public readonly record struct TeamplayRestartRoundArgs;

[GameEvent("teamplay_restart_round")]
public sealed class TeamplayRestartRoundEvent : IGameEvent<TeamplayRestartRoundArgs>
{
    public event Action<TeamplayRestartRoundArgs>? Fired;

    public void Raise(TeamplayRestartRoundArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader) => Raise(default);
}

/// <summary><c>teamplay_game_over</c>: the map is over, with the reason's text (the time limit, the win limit).</summary>
public readonly record struct TeamplayGameOverArgs(string Reason);

[GameEvent("teamplay_game_over")]
public sealed class TeamplayGameOverEvent : IGameEvent<TeamplayGameOverArgs>
{
    public event Action<TeamplayGameOverArgs>? Fired;

    public void Raise(TeamplayGameOverArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader) => Raise(new TeamplayGameOverArgs(reader.GetString("reason")));
}

/// <summary><c>teamplay_round_restart_seconds</c>: the restart's countdown, in seconds.</summary>
public readonly record struct TeamplayRoundRestartSecondsArgs(int Seconds);

[GameEvent("teamplay_round_restart_seconds")]
public sealed class TeamplayRoundRestartSecondsEvent : IGameEvent<TeamplayRoundRestartSecondsArgs>
{
    public event Action<TeamplayRoundRestartSecondsArgs>? Fired;

    public void Raise(TeamplayRoundRestartSecondsArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader) => Raise(new TeamplayRoundRestartSecondsArgs(reader.GetInt("seconds")));
}

/// <summary><c>teamplay_round_selected</c>: a multi-stage map chose its next round, by the round entity's name.</summary>
public readonly record struct TeamplayRoundSelectedArgs(string Round);

[GameEvent("teamplay_round_selected")]
public sealed class TeamplayRoundSelectedEvent : IGameEvent<TeamplayRoundSelectedArgs>
{
    public event Action<TeamplayRoundSelectedArgs>? Fired;

    public void Raise(TeamplayRoundSelectedArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader) => Raise(new TeamplayRoundSelectedArgs(reader.GetString("round")));
}

/// <summary><c>teamplay_map_time_remaining</c>: the map's time left, in seconds.</summary>
public readonly record struct TeamplayMapTimeRemainingArgs(int Seconds);

[GameEvent("teamplay_map_time_remaining")]
public sealed class TeamplayMapTimeRemainingEvent : IGameEvent<TeamplayMapTimeRemainingArgs>
{
    public event Action<TeamplayMapTimeRemainingArgs>? Fired;

    public void Raise(TeamplayMapTimeRemainingArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader) => Raise(new TeamplayMapTimeRemainingArgs(reader.GetInt("seconds")));
}

/// <summary><c>winlimit_changed</c>: the win limit changed.</summary>
public readonly record struct WinlimitChangedArgs;

[GameEvent("winlimit_changed")]
public sealed class WinlimitChangedEvent : IGameEvent<WinlimitChangedArgs>
{
    public event Action<WinlimitChangedArgs>? Fired;

    public void Raise(WinlimitChangedArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader) => Raise(default);
}

/// <summary><c>teamplay_team_ready</c>: a team readied up (tournament mode).</summary>
public readonly record struct TeamplayTeamReadyArgs(int Team);

[GameEvent("teamplay_team_ready")]
public sealed class TeamplayTeamReadyEvent : IGameEvent<TeamplayTeamReadyArgs>
{
    public event Action<TeamplayTeamReadyArgs>? Fired;

    public void Raise(TeamplayTeamReadyArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader) => Raise(new TeamplayTeamReadyArgs(reader.GetInt("team")));
}

/// <summary><c>teamplay_ready_restart</c>: every team is ready and the round restarts.</summary>
public readonly record struct TeamplayReadyRestartArgs;

[GameEvent("teamplay_ready_restart")]
public sealed class TeamplayReadyRestartEvent : IGameEvent<TeamplayReadyRestartArgs>
{
    public event Action<TeamplayReadyRestartArgs>? Fired;

    public void Raise(TeamplayReadyRestartArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader) => Raise(default);
}

/// <summary><c>teamplay_teambalanced_player</c>: the balancer moved the player (an entity index) to the team.</summary>
public readonly record struct TeamplayTeamBalancedPlayerArgs(int Player, int Team);

[GameEvent("teamplay_teambalanced_player")]
public sealed class TeamplayTeamBalancedPlayerEvent : IGameEvent<TeamplayTeamBalancedPlayerArgs>
{
    public event Action<TeamplayTeamBalancedPlayerArgs>? Fired;

    public void Raise(TeamplayTeamBalancedPlayerArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader)
        => Raise(new TeamplayTeamBalancedPlayerArgs(reader.GetInt("player"), reader.GetInt("team")));
}

/// <summary><c>teamplay_alert</c>: a HUD alert by type (the scramble's, 0).</summary>
public readonly record struct TeamplayAlertArgs(int AlertType);

[GameEvent("teamplay_alert")]
public sealed class TeamplayAlertEvent : IGameEvent<TeamplayAlertArgs>
{
    public event Action<TeamplayAlertArgs>? Fired;

    public void Raise(TeamplayAlertArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader) => Raise(new TeamplayAlertArgs(reader.GetInt("alert_type")));
}

/// <summary>
/// <c>teamplay_broadcast_audio</c>: the announcer's line for a team (0 everyone): the sound's script name, its extra sound
/// flags and the player it comes from (an entity index, -1 none), as stock's <c>BroadcastSound</c> sets them.
/// </summary>
public readonly record struct TeamplayBroadcastAudioArgs(int Team, string Sound, int AdditionalFlags, int Player);

[GameEvent("teamplay_broadcast_audio")]
public sealed class TeamplayBroadcastAudioEvent : IGameEvent<TeamplayBroadcastAudioArgs>
{
    public event Action<TeamplayBroadcastAudioArgs>? Fired;

    public void Raise(TeamplayBroadcastAudioArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader)
        => Raise(new TeamplayBroadcastAudioArgs(
            reader.GetInt("team"), reader.GetString("sound"), reader.GetInt("additional_flags"), reader.GetInt("player")));
}

/// <summary><c>overtime_nag</c>: the announcer's overtime nag.</summary>
public readonly record struct OvertimeNagArgs;

[GameEvent("overtime_nag")]
public sealed class OvertimeNagEvent : IGameEvent<OvertimeNagArgs>
{
    public event Action<OvertimeNagArgs>? Fired;

    public void Raise(OvertimeNagArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader) => Raise(default);
}

// ---- the round timer -----------------------------------------------------------------------------------------------

/// <summary><c>teamplay_update_timer</c>: the round timer the HUD shows changed (read it again).</summary>
public readonly record struct TeamplayUpdateTimerArgs;

[GameEvent("teamplay_update_timer")]
public sealed class TeamplayUpdateTimerEvent : IGameEvent<TeamplayUpdateTimerArgs>
{
    public event Action<TeamplayUpdateTimerArgs>? Fired;

    public void Raise(TeamplayUpdateTimerArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader) => Raise(default);
}

/// <summary><c>teamplay_timer_time_added</c>: seconds added to the timer the HUD shows (the timer's entity index).</summary>
public readonly record struct TeamplayTimerTimeAddedArgs(int Timer, int SecondsAdded);

[GameEvent("teamplay_timer_time_added")]
public sealed class TeamplayTimerTimeAddedEvent : IGameEvent<TeamplayTimerTimeAddedArgs>
{
    public event Action<TeamplayTimerTimeAddedArgs>? Fired;

    public void Raise(TeamplayTimerTimeAddedArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader)
        => Raise(new TeamplayTimerTimeAddedArgs(reader.GetInt("timer"), reader.GetInt("seconds_added")));
}

/// <summary><c>teamplay_pre_round_time_left</c>: the whole seconds left on a counting-down timer, once a second.</summary>
public readonly record struct TeamplayPreRoundTimeLeftArgs(int Time);

[GameEvent("teamplay_pre_round_time_left")]
public sealed class TeamplayPreRoundTimeLeftEvent : IGameEvent<TeamplayPreRoundTimeLeftArgs>
{
    public event Action<TeamplayPreRoundTimeLeftArgs>? Fired;

    public void Raise(TeamplayPreRoundTimeLeftArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader) => Raise(new TeamplayPreRoundTimeLeftArgs(reader.GetInt("time")));
}

// ---- the control points --------------------------------------------------------------------------------------------

/// <summary>
/// <c>teamplay_point_startcapture</c>: a capture of point <see cref="Point"/> began. <see cref="Team"/> owns it,
/// <see cref="CapTeam"/> is taking it; <see cref="Cappers"/> holds each capper's entity index as one char;
/// <see cref="CapTime"/> is the time since the point last changed hands (text on the wire, parsed here).
/// </summary>
public readonly record struct TeamplayPointStartCaptureArgs(int Point, string PointName, int Team, int CapTeam, string Cappers, float CapTime);

[GameEvent("teamplay_point_startcapture")]
public sealed class TeamplayPointStartCaptureEvent : IGameEvent<TeamplayPointStartCaptureArgs>
{
    public event Action<TeamplayPointStartCaptureArgs>? Fired;

    public void Raise(TeamplayPointStartCaptureArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader)
        => Raise(new TeamplayPointStartCaptureArgs(
            reader.GetInt("cp"), reader.GetString("cpname"), reader.GetInt("team"), reader.GetInt("capteam"),
            reader.GetString("cappers"), reader.GetFloat("captime")));
}

/// <summary><c>teamplay_point_captured</c>: <see cref="Team"/> captured point <see cref="Point"/>; the cappers as above.</summary>
public readonly record struct TeamplayPointCapturedArgs(int Point, string PointName, int Team, string Cappers);

[GameEvent("teamplay_point_captured")]
public sealed class TeamplayPointCapturedEvent : IGameEvent<TeamplayPointCapturedArgs>
{
    public event Action<TeamplayPointCapturedArgs>? Fired;

    public void Raise(TeamplayPointCapturedArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader)
        => Raise(new TeamplayPointCapturedArgs(reader.GetInt("cp"), reader.GetString("cpname"), reader.GetInt("team"), reader.GetString("cappers")));
}

/// <summary>
/// <c>teamplay_capture_blocked</c>: a capture of point <see cref="Point"/> was blocked by the player
/// <see cref="Blocker"/> (an entity index); <see cref="Victim"/> the capper whose death blocked it, 0 when it was a
/// defender standing on the point.
/// </summary>
public readonly record struct TeamplayCaptureBlockedArgs(int Point, string PointName, int Blocker, int Victim);

[GameEvent("teamplay_capture_blocked")]
public sealed class TeamplayCaptureBlockedEvent : IGameEvent<TeamplayCaptureBlockedArgs>
{
    public event Action<TeamplayCaptureBlockedArgs>? Fired;

    public void Raise(TeamplayCaptureBlockedArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader)
        => Raise(new TeamplayCaptureBlockedArgs(reader.GetInt("cp"), reader.GetString("cpname"), reader.GetInt("blocker"), reader.GetInt("victim")));
}

/// <summary><c>teamplay_capture_broken</c>: the cappers left point <see cref="Point"/> with this much of the capture still to go, in seconds.</summary>
public readonly record struct TeamplayCaptureBrokenArgs(int Point, string PointName, float TimeRemaining);

[GameEvent("teamplay_capture_broken")]
public sealed class TeamplayCaptureBrokenEvent : IGameEvent<TeamplayCaptureBrokenArgs>
{
    public event Action<TeamplayCaptureBrokenArgs>? Fired;

    public void Raise(TeamplayCaptureBrokenArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader)
        => Raise(new TeamplayCaptureBrokenArgs(reader.GetInt("cp"), reader.GetString("cpname"), reader.GetFloat("time_remaining")));
}

/// <summary><c>teamplay_point_locked</c>: point <see cref="Point"/>, owned by <see cref="Team"/>, is locked.</summary>
public readonly record struct TeamplayPointLockedArgs(int Point, string PointName, int Team);

[GameEvent("teamplay_point_locked")]
public sealed class TeamplayPointLockedEvent : IGameEvent<TeamplayPointLockedArgs>
{
    public event Action<TeamplayPointLockedArgs>? Fired;

    public void Raise(TeamplayPointLockedArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader)
        => Raise(new TeamplayPointLockedArgs(reader.GetInt("cp"), reader.GetString("cpname"), reader.GetInt("team")));
}

/// <summary><c>teamplay_point_unlocked</c>: point <see cref="Point"/>, owned by <see cref="Team"/>, is unlocked.</summary>
public readonly record struct TeamplayPointUnlockedArgs(int Point, string PointName, int Team);

[GameEvent("teamplay_point_unlocked")]
public sealed class TeamplayPointUnlockedEvent : IGameEvent<TeamplayPointUnlockedArgs>
{
    public event Action<TeamplayPointUnlockedArgs>? Fired;

    public void Raise(TeamplayPointUnlockedArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader)
        => Raise(new TeamplayPointUnlockedArgs(reader.GetInt("cp"), reader.GetString("cpname"), reader.GetInt("team")));
}

/// <summary><c>capper_killed</c>: the blocker killed a capper (both entity indexes).</summary>
public readonly record struct CapperKilledArgs(int Blocker, int Victim);

[GameEvent("capper_killed")]
public sealed class CapperKilledEvent : IGameEvent<CapperKilledArgs>
{
    public event Action<CapperKilledArgs>? Fired;

    public void Raise(CapperKilledArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader) => Raise(new CapperKilledArgs(reader.GetInt("blocker"), reader.GetInt("victim")));
}

// ---- the flags -----------------------------------------------------------------------------------------------------

/// <summary>
/// <c>teamplay_flag_event</c>: something happened to <see cref="Team"/>'s flag. <see cref="EventType"/> is the flag
/// event's number (pick-up 1, capture 2, defend 3, dropped 4, returned 5); <see cref="Player"/> the player it was (an
/// entity index, 0 unset), <see cref="Carrier"/> the carrier a defence was of; <see cref="Home"/> set by a pick-up only.
/// </summary>
public readonly record struct TeamplayFlagEventArgs(int Player, int Carrier, int EventType, bool Home, int Team);

[GameEvent("teamplay_flag_event")]
public sealed class TeamplayFlagEventEvent : IGameEvent<TeamplayFlagEventArgs>
{
    public event Action<TeamplayFlagEventArgs>? Fired;

    public void Raise(TeamplayFlagEventArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader)
        => Raise(new TeamplayFlagEventArgs(
            reader.GetInt("player"), reader.GetInt("carrier"), reader.GetInt("eventtype"), reader.GetInt("home") != 0, reader.GetInt("team")));
}

/// <summary>
/// <c>ctf_flag_captured</c>: <see cref="CappingTeam"/> capped a flag and now has <see cref="CappingTeamScore"/>;
/// <see cref="Capper"/> the capper's userid, which stock sets for its SourceTV director (tf_hltvdirector.cpp:153-155).
/// </summary>
public readonly record struct CtfFlagCapturedArgs(int CappingTeam, int CappingTeamScore, int Capper);

[GameEvent("ctf_flag_captured")]
public sealed class CtfFlagCapturedEvent : IGameEvent<CtfFlagCapturedArgs>
{
    public event Action<CtfFlagCapturedArgs>? Fired;

    public void Raise(CtfFlagCapturedArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader)
        => Raise(new CtfFlagCapturedArgs(reader.GetInt("capping_team"), reader.GetInt("capping_team_score"), reader.GetInt("capper")));
}

/// <summary><c>flagstatus_update</c>: the flag (an entity index) has a new holder (a userid, -1 none).</summary>
public readonly record struct FlagStatusUpdateArgs(int UserId, int EntIndex);

[GameEvent("flagstatus_update")]
public sealed class FlagStatusUpdateEvent : IGameEvent<FlagStatusUpdateArgs>
{
    public event Action<FlagStatusUpdateArgs>? Fired;

    public void Raise(FlagStatusUpdateArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader) => Raise(new FlagStatusUpdateArgs(reader.GetInt("userid"), reader.GetInt("entindex")));
}

/// <summary><c>flag_carried_in_detection_zone</c>: a carried flag is in a detection zone (the HUD's alarm).</summary>
public readonly record struct FlagCarriedInDetectionZoneArgs;

[GameEvent("flag_carried_in_detection_zone")]
public sealed class FlagCarriedInDetectionZoneEvent : IGameEvent<FlagCarriedInDetectionZoneArgs>
{
    public event Action<FlagCarriedInDetectionZoneArgs>? Fired;

    public void Raise(FlagCarriedInDetectionZoneArgs args) => Fired?.Invoke(args);

    public void Dispatch(GameEventReader reader) => Raise(default);
}
