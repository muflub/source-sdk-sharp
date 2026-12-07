using System.Globalization;

using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;

using TF2.Server.Entities;
using TF2.Server.Entities.Ctf;
using TF2.Server.Rules;
using TF2.Shared;
using TF2.Shared.Rules;

using Xunit;

namespace TF2.Tests.Rules;

/// <summary>
/// The teamplay events' classes (lane r5evt) decode what the TF port's firing sites send: each fact fires the event
/// through the site that fires it in the game (the round announcer, the objectives' and the flags' buses) over an engine
/// in miniature that hands the fired event to the registry by name, as the engine's listener dispatch does, and reads
/// the class's typed args. The round timer's three are an entity's: they are fired with the keys its Fire calls set.
/// A field set as text (a float: the area has no float setter) reads back through GetFloat as the engine's KeyValues
/// does, by parsing it.
/// </summary>
public sealed class TeamplayEventDecodeTests
{
    /// <summary>Created events hold their fields; a fire dispatches through the registry and frees the event.</summary>
    private sealed class LoopbackEvents : IEngineGameEvents
    {
        private readonly Dictionary<IntPtr, (string Name, Dictionary<string, object> Fields)> _live = new();
        private int _next = 1;
        public GameEventRegistry? Registry;

        public IntPtr EventCreate(string name)
        {
            var h = new IntPtr(_next++);
            _live[h] = (name, new Dictionary<string, object>(StringComparer.Ordinal));
            return h;
        }

        public void EventSetInt(IntPtr h, string key, int value) => _live[h].Fields[key] = value;
        public void EventSetBool(IntPtr h, string key, bool value) => _live[h].Fields[key] = value ? 1 : 0;
        public void EventSetString(IntPtr h, string key, string value) => _live[h].Fields[key] = value;

        public bool EventFire(IntPtr h, bool dontBroadcast = false)
        {
            Registry?.Dispatch(_live[h].Name, h);
            _live.Remove(h);
            return true;
        }

        public int EventGetInt(IntPtr h, string key) => _live[h].Fields.TryGetValue(key, out var v) ? v switch
        {
            int i => i,
            string s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int p) ? p : 0,
            _ => 0,
        } : 0;

        public float EventGetFloat(IntPtr h, string key) => _live[h].Fields.TryGetValue(key, out var v) ? v switch
        {
            int i => i,
            string s => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float p) ? p : 0f,
            _ => 0f,
        } : 0f;

        public bool EventGetBool(IntPtr h, string key) => EventGetInt(h, key) != 0;

        public string EventGetString(IntPtr h, string key)
            => _live[h].Fields.TryGetValue(key, out var v) ? v is string s ? s : Convert.ToString(v, CultureInfo.InvariantCulture) ?? "" : "";

        public void ListenForGameEvent(string name) { }
    }

    private sealed class NoMessages : IUserMessageSender
    {
        public void Send(string key, ReadOnlySpan<byte> payload, int player = 0, bool reliable = true) { }
    }

    private readonly LoopbackEvents _events = new();

    public TeamplayEventDecodeTests() => _events.Registry = new GameEventRegistry(_events, new RecordingLog());

    /// <summary>What <paramref name="evt"/> raises when the engine dispatches its name after <paramref name="fire"/>; fails when it raised nothing.</summary>
    private TArgs Heard<TEvent, TArgs>(TEvent evt, Action fire) where TEvent : IGameEvent<TArgs>
    {
        string name = typeof(TEvent).GetCustomAttributes(typeof(GameEventAttribute), false).Cast<GameEventAttribute>().Single().Name;
        var dispatch = (GameEventDispatch)Delegate.CreateDelegate(typeof(GameEventDispatch), evt, GameEventRegistry.DispatchMethodName);
        _events.Registry!.Subscribe(name, dispatch);
        var heard = new List<TArgs>();
        evt.Fired += heard.Add;
        fire();
        return Assert.Single(heard);
    }

    private GameEventRoundAnnouncer Announcer() => new(_events, new NoMessages());

    private ObjectiveGameEvents Objectives() => new(_events);

    private CtfGameEvents Flags() => new(_events);

    /// <summary>The timer's own Fire (TeamRoundTimer): create, set the keys it sets, fire.</summary>
    private void FireByHand(string name, params (string Key, int Value)[] fields)
    {
        IntPtr e = _events.EventCreate(name);
        foreach ((string key, int value) in fields)
            _events.EventSetInt(e, key, value);
        _events.EventFire(e);
    }

    [Fact]
    public void ARoundActiveDecodes()
        => Assert.Equal(default, Heard<TeamplayRoundActiveEvent, TeamplayRoundActiveArgs>(new(), () => Announcer().RoundActive()));

    [Fact]
    public void ARoundWinDecodesItsTeamReasonLengthAndSuddenDeath()
        => Assert.Equal(new TeamplayRoundWinArgs((int)TFTeam.Blue, (int)WinReason.AllPointsCaptured, 0, true, 312.25f, 0, true),
                        Heard<TeamplayRoundWinEvent, TeamplayRoundWinArgs>(new(),
                            () => Announcer().RoundWin(TFTeam.Blue, WinReason.AllPointsCaptured, fullRound: true, roundTime: 312.25f, wasSuddenDeath: true)));

    [Fact]
    public void ARoundStalemateDecodesItsReason()
        => Assert.Equal(new TeamplayRoundStalemateArgs((int)StalemateReason.Timer),
                        Heard<TeamplayRoundStalemateEvent, TeamplayRoundStalemateArgs>(new(), () => Announcer().RoundStalemate(StalemateReason.Timer)));

    [Fact]
    public void ARestartRoundDecodes()
        => Assert.Equal(default, Heard<TeamplayRestartRoundEvent, TeamplayRestartRoundArgs>(new(), () => Announcer().RestartRound()));

    [Fact]
    public void AGameOverDecodesItsReason()
        => Assert.Equal(new TeamplayGameOverArgs("Reached Win Limit"),
                        Heard<TeamplayGameOverEvent, TeamplayGameOverArgs>(new(), () => Announcer().GameOver("Reached Win Limit")));

    [Fact]
    public void ARestartCountdownDecodesItsSeconds()
        => Assert.Equal(new TeamplayRoundRestartSecondsArgs(5),
                        Heard<TeamplayRoundRestartSecondsEvent, TeamplayRoundRestartSecondsArgs>(new(), () => Announcer().RestartSeconds(5, null)));

    [Fact]
    public void AMapTimeRemainingDecodesItsSeconds()
        => Assert.Equal(new TeamplayMapTimeRemainingArgs(600),
                        Heard<TeamplayMapTimeRemainingEvent, TeamplayMapTimeRemainingArgs>(new(), () => Announcer().MapTimeRemaining(600)));

    [Fact]
    public void AWinlimitChangeDecodes()
        => Assert.Equal(default, Heard<WinlimitChangedEvent, WinlimitChangedArgs>(new(), () => Announcer().WinlimitChanged()));

    [Fact]
    public void ATeamReadyDecodesItsTeam()
        => Assert.Equal(new TeamplayTeamReadyArgs((int)TFTeam.Red),
                        Heard<TeamplayTeamReadyEvent, TeamplayTeamReadyArgs>(new(), () => Announcer().TeamReady(TFTeam.Red)));

    [Fact]
    public void AReadyRestartDecodes()
        => Assert.Equal(default, Heard<TeamplayReadyRestartEvent, TeamplayReadyRestartArgs>(new(), () => Announcer().ReadyRestart()));

    [Fact]
    public void ATeamBalanceDecodesThePlayerAndTheTeam()
        => Assert.Equal(new TeamplayTeamBalancedPlayerArgs(7, (int)TFTeam.Blue),
                        Heard<TeamplayTeamBalancedPlayerEvent, TeamplayTeamBalancedPlayerArgs>(new(), () => Announcer().TeamBalanced(7, TFTeam.Blue, "x")));

    [Fact]
    public void AScrambleAlertDecodesItsType()
        => Assert.Equal(new TeamplayAlertArgs(0), Heard<TeamplayAlertEvent, TeamplayAlertArgs>(new(), () => Announcer().ScrambleTeamsAlert()));

    [Fact]
    public void ARoundStartsVoiceDecodesTheTeamAndTheSound()
    {
        var heard = new List<TeamplayBroadcastAudioArgs>();
        var evt = new TeamplayBroadcastAudioEvent();
        _events.Registry!.Subscribe("teamplay_broadcast_audio", evt.Dispatch);
        evt.Fired += heard.Add;
        Announcer().StartRoundVoice();
        Assert.Equal([new TeamplayBroadcastAudioArgs((int)TFTeam.Red, "Game.TeamRoundStart2", 0, 0),
                      new TeamplayBroadcastAudioArgs((int)TFTeam.Blue, "Game.TeamRoundStart3", 0, 0)], heard);
    }

    [Fact]
    public void AnUpdateTimerDecodes()
        => Assert.Equal(default, Heard<TeamplayUpdateTimerEvent, TeamplayUpdateTimerArgs>(new(), () => Announcer().UpdateTimer()));

    /// <summary>The setup's end, as the timer fires it (TeamRoundTimer: no fields).</summary>
    [Fact]
    public void ASetupFinishedDecodes()
        => Assert.Equal(default, Heard<TeamplaySetupFinishedEvent, TeamplaySetupFinishedArgs>(new(), () => FireByHand(TFMessages.EventSetupFinished)));

    /// <summary>Time added, as the timer fires it: its entity index and the seconds (TeamRoundTimer's "timer", "seconds_added").</summary>
    [Fact]
    public void ATimeAddedDecodesTheTimerAndTheSeconds()
        => Assert.Equal(new TeamplayTimerTimeAddedArgs(44, 120),
                        Heard<TeamplayTimerTimeAddedEvent, TeamplayTimerTimeAddedArgs>(new(),
                            () => FireByHand(TFMessages.EventTimerTimeAdded, ("timer", 44), ("seconds_added", 120))));

    /// <summary>The countdown's second, as the timer fires it (TeamRoundTimer's "time").</summary>
    [Fact]
    public void APreRoundSecondDecodes()
        => Assert.Equal(new TeamplayPreRoundTimeLeftArgs(9),
                        Heard<TeamplayPreRoundTimeLeftEvent, TeamplayPreRoundTimeLeftArgs>(new(), () => FireByHand(TFMessages.EventPreRoundTimeLeft, ("time", 9))));

    [Fact]
    public void AnOvertimeNagDecodes()
        => Assert.Equal(default, Heard<OvertimeNagEvent, OvertimeNagArgs>(new(), () => FireByHand(TFMessages.EventOvertimeNag)));

    [Fact]
    public void ACaptureStartDecodesThePointTheTeamsTheCappersAndTheTime()
        => Assert.Equal(new TeamplayPointStartCaptureArgs(2, "#cp_mid", (int)TFTeam.Red, (int)TFTeam.Blue, "\x03\x05", 4.5f),
                        Heard<TeamplayPointStartCaptureEvent, TeamplayPointStartCaptureArgs>(new(),
                            () => Objectives().PointStartCapture(2, "#cp_mid", (int)TFTeam.Red, (int)TFTeam.Blue, 4.5f, [3, 5])));

    [Fact]
    public void ACaptureDecodesThePointTheTeamAndTheCappers()
        => Assert.Equal(new TeamplayPointCapturedArgs(1, "#cp_b", (int)TFTeam.Blue, "\x04"),
                        Heard<TeamplayPointCapturedEvent, TeamplayPointCapturedArgs>(new(),
                            () => Objectives().PointCaptured(1, "#cp_b", (int)TFTeam.Blue, [4])));

    [Fact]
    public void ABlockDecodesTheBlockerAndTheVictim()
        => Assert.Equal(new TeamplayCaptureBlockedArgs(3, "#cp_c", 6, 9),
                        Heard<TeamplayCaptureBlockedEvent, TeamplayCaptureBlockedArgs>(new(), () => Objectives().CaptureBlocked(3, "#cp_c", 6, 9)));

    /// <summary>A block by a defender standing on the point sets no victim (ObjectiveGameEvents only sets one over zero): it reads zero.</summary>
    [Fact]
    public void ABlockWithNoVictimDecodesZero()
        => Assert.Equal(0, Heard<TeamplayCaptureBlockedEvent, TeamplayCaptureBlockedArgs>(new(), () => Objectives().CaptureBlocked(3, "#cp_c", 6, 0)).Victim);

    [Fact]
    public void ABreakDecodesThePointAndTheTimeLeft()
        => Assert.Equal(new TeamplayCaptureBrokenArgs(0, "#cp_a", 1.75f),
                        Heard<TeamplayCaptureBrokenEvent, TeamplayCaptureBrokenArgs>(new(), () => Objectives().CaptureBroken(0, "#cp_a", 1.75f)));

    [Fact]
    public void ALockDecodesThePointAndItsOwner()
        => Assert.Equal(new TeamplayPointLockedArgs(4, "#cp_e", (int)TFTeam.Red),
                        Heard<TeamplayPointLockedEvent, TeamplayPointLockedArgs>(new(), () => Objectives().PointLocked(4, "#cp_e", (int)TFTeam.Red)));

    [Fact]
    public void AnUnlockDecodesThePointAndItsOwner()
        => Assert.Equal(new TeamplayPointUnlockedArgs(4, "#cp_e", (int)TFTeam.Red),
                        Heard<TeamplayPointUnlockedEvent, TeamplayPointUnlockedArgs>(new(), () => Objectives().PointUnlocked(4, "#cp_e", (int)TFTeam.Red)));

    [Fact]
    public void ACapperKilledDecodesBoth()
        => Assert.Equal(new CapperKilledArgs(6, 9), Heard<CapperKilledEvent, CapperKilledArgs>(new(), () => Objectives().CapperKilled(6, 9)));

    [Fact]
    public void ARoundSelectedDecodesItsName()
        => Assert.Equal(new TeamplayRoundSelectedArgs("round_2"),
                        Heard<TeamplayRoundSelectedEvent, TeamplayRoundSelectedArgs>(new(), () => Objectives().RoundSelected("round_2")));

    [Fact]
    public void APickUpDecodesThePlayerTheTypeHomeAndTheFlagsTeam()
        => Assert.Equal(new TeamplayFlagEventArgs(5, 0, (int)TFFlagEvent.Pickup, true, (int)TFTeam.Blue),
                        Heard<TeamplayFlagEventEvent, TeamplayFlagEventArgs>(new(),
                            () => Flags().FlagEvent(TFFlagEvent.Pickup, 5, TFTeam.Blue, priority: 8, home: true)));

    [Fact]
    public void ADefenceDecodesTheCarrier()
        => Assert.Equal(new TeamplayFlagEventArgs(5, 8, (int)TFFlagEvent.Defend, false, (int)TFTeam.Red),
                        Heard<TeamplayFlagEventEvent, TeamplayFlagEventArgs>(new(),
                            () => Flags().FlagEvent(TFFlagEvent.Defend, 5, TFTeam.Red, priority: 8, carrier: 8)));

    [Fact]
    public void AFlagCaptureDecodesTheTeamAndItsScore()
        => Assert.Equal(new CtfFlagCapturedArgs((int)TFTeam.Red, 3),
                        Heard<CtfFlagCapturedEvent, CtfFlagCapturedArgs>(new(), () => Flags().FlagCaptured(TFTeam.Red, 3, capperUserId: 12)));

    [Fact]
    public void AFlagStatusDecodesTheHolderAndTheFlag()
        => Assert.Equal(new FlagStatusUpdateArgs(12, 77), Heard<FlagStatusUpdateEvent, FlagStatusUpdateArgs>(new(), () => Flags().FlagStatusUpdate(12, 77)));

    [Fact]
    public void ADetectionZoneAlarmDecodes()
        => Assert.Equal(default, Heard<FlagCarriedInDetectionZoneEvent, FlagCarriedInDetectionZoneArgs>(new(), () => FireByHand("flag_carried_in_detection_zone")));
}
