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
/// in miniature that hands the fired event to the registry by name, as the engine's listener dispatch does
/// (<see cref="LoopbackEvents"/>), and reads the class's typed args. The round timer's four are fired through the timer
/// (RoundTimerTests), the detection zone's through the zone (FuncFlagDetectionZoneTests). A field set as text (a float: the area has no float setter) reads back through GetFloat as the engine's KeyValues
/// does, by parsing it.
/// </summary>
public sealed class TeamplayEventDecodeTests
{
    private sealed class NoMessages : IUserMessageSender
    {
        public void Send(string key, ReadOnlySpan<byte> payload, int player = 0, bool reliable = true) { }
    }

    private readonly LoopbackEvents _events = new();


    /// <summary>What <paramref name="evt"/> raises when the engine dispatches its name after <paramref name="fire"/>; fails when it raised nothing.</summary>
    private TArgs Heard<TEvent, TArgs>(TEvent evt, Action fire) where TEvent : IGameEvent<TArgs>
    {
        List<TArgs> heard = _events.Hear<TEvent, TArgs>(evt);
        fire();
        return Assert.Single(heard);
    }

    private sealed class Caps(TFTeam team, int caps) : ITFRoundCaps
    {
        public int CapsOf(TFTeam t) => t == team ? caps : 0;
    }

    private GameEventRoundAnnouncer Announcer() => new(_events, new NoMessages(), DeclaredConVars.Holding<TFFlagCapsPerRoundConVar>("5"), new Caps(TFTeam.Blue, 6));

    private ObjectiveGameEvents Objectives() => new(_events);

    private CtfGameEvents Flags() => new(_events);

    [Fact]
    public void ARoundActiveDecodes()
        => Assert.Equal(default, Heard<TeamplayRoundActiveEvent, TeamplayRoundActiveArgs>(new(), () => Announcer().RoundActive()));

    [Fact]
    public void ARoundWinDecodesItsTeamReasonLimitLengthLosersCapsAndSuddenDeath()
        => Assert.Equal(new TeamplayRoundWinArgs((int)TFTeam.Red, (int)WinReason.DefendUntilTimeLimit, 5, true, 312.25f, 6, false),
                        Heard<TeamplayRoundWinEvent, TeamplayRoundWinArgs>(new(),
                            () => Announcer().RoundWin(TFTeam.Red, WinReason.DefendUntilTimeLimit, fullRound: true, roundTime: 312.25f, wasSuddenDeath: false)));

    /// <summary>Sudden death decodes apart from the full round (review T2: both true could not tell them swapped).</summary>
    [Fact]
    public void ARoundWinInSuddenDeathDecodesSo()
    {
        TeamplayRoundWinArgs e = Heard<TeamplayRoundWinEvent, TeamplayRoundWinArgs>(new(),
            () => Announcer().RoundWin(TFTeam.Red, WinReason.DefendUntilTimeLimit, fullRound: false, roundTime: 1f, wasSuddenDeath: true));
        Assert.Equal((false, true), (e.FullRound, e.WasSuddenDeath));
    }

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
        Assert.Equal([new TeamplayBroadcastAudioArgs((int)TFTeam.Red, "Game.TeamRoundStart2", 0, -1),
                      new TeamplayBroadcastAudioArgs((int)TFTeam.Blue, "Game.TeamRoundStart3", 0, -1)], heard);
    }

    [Fact]
    public void AnUpdateTimerDecodes()
        => Assert.Equal(default, Heard<TeamplayUpdateTimerEvent, TeamplayUpdateTimerArgs>(new(), () => Announcer().UpdateTimer()));

    [Fact]
    public void ACaptureStartDecodesThePointTheTeamsTheCappersAndTheTime()
        => Assert.Equal(new TeamplayPointStartCaptureArgs(4, "#cp_mid", (int)TFTeam.Red, (int)TFTeam.Blue, "\x05\x07", 4.5f),
                        Heard<TeamplayPointStartCaptureEvent, TeamplayPointStartCaptureArgs>(new(),
                            () => Objectives().PointStartCapture(4, "#cp_mid", (int)TFTeam.Red, (int)TFTeam.Blue, 4.5f, [5, 7])));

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
        => Assert.Equal(new TeamplayCaptureBrokenArgs(5, "#cp_a", 1.75f),
                        Heard<TeamplayCaptureBrokenEvent, TeamplayCaptureBrokenArgs>(new(), () => Objectives().CaptureBroken(5, "#cp_a", 1.75f)));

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
        => Assert.Equal(new CtfFlagCapturedArgs((int)TFTeam.Red, 3, 12),
                        Heard<CtfFlagCapturedEvent, CtfFlagCapturedArgs>(new(), () => Flags().FlagCaptured(TFTeam.Red, 3, capperUserId: 12)));

    [Fact]
    public void AFlagStatusDecodesTheHolderAndTheFlag()
        => Assert.Equal(new FlagStatusUpdateArgs(12, 77), Heard<FlagStatusUpdateEvent, FlagStatusUpdateArgs>(new(), () => Flags().FlagStatusUpdate(12, 77)));
}
