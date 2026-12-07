using System.Reflection;

using SourceSharp.Abi;
using SourceSharp.Ai.Server.Senses;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Server;
using SourceSharp.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The bots hear TF2's round, timer, point and flag events (lane r5evt): the tap answers every teamplay event the core's
/// link passes on, and tells each as an <see cref="AiEvent"/> of its own kind carrying what the event said.
/// </summary>
public sealed class TFGameEventTapTests
{
    private static readonly ActorId Bot = new(2, 1), Blocker = new(6, 3);
    private static readonly Tick At = new(500);

    private static AiEvent Told(object e) => TFGameEventTap.Of(e, Bot, At, slot => slot == Blocker.Slot ? Blocker : new ActorId(slot, 9));

    /// <summary>Every member of the hook is the tap's own: an event the link passes on is never left to the hook's empty default.</summary>
    [Fact]
    public void TheTapAnswersEveryTeamplayEventTheLinkPassesOn()
    {
        InterfaceMapping map = typeof(TFGameEventTap).GetInterfaceMap(typeof(ITeamplayEventHook));
        Assert.Equal(typeof(ITeamplayEventHook).GetMethods().Length, map.TargetMethods.Length);
        Assert.All(map.TargetMethods, m => Assert.Equal(typeof(TFGameEventTap), m.DeclaringType));
    }

    /// <summary>The eighteen events are eighteen kinds, format 14's 66 to 83, each its own.</summary>
    [Fact]
    public void EachTeamplayEventIsItsOwnKind()
    {
        object[] all =
        [
            new TeamplayRoundStartArgs(true), default(TeamplayRoundActiveArgs), new TeamplayRoundWinArgs(2, 1, 0, true, 1f, 0, false),
            new TeamplayRoundStalemateArgs(1), default(TeamplaySetupFinishedArgs), default(TeamplayRestartRoundArgs), new TeamplayGameOverArgs("x"),
            default(TeamplayUpdateTimerArgs), new TeamplayTimerTimeAddedArgs(1, 2), new TeamplayPreRoundTimeLeftArgs(3),
            new TeamplayPointStartCaptureArgs(0, "", 2, 3, "", 0f), new TeamplayPointCapturedArgs(0, "", 3, ""), new TeamplayCaptureBlockedArgs(0, "", 6, 0),
            new TeamplayCaptureBrokenArgs(0, "", 1f), new TeamplayPointLockedArgs(0, "", 2), new TeamplayPointUnlockedArgs(0, "", 2),
            new TeamplayFlagEventArgs(6, 0, 1, true, 3), new CtfFlagCapturedArgs(2, 1, 12),
        ];
        AiEventKind[] kinds = [.. all.Select(e => Told(e).Kind)];
        Assert.Equal(Enumerable.Range(66, 18).Select(k => (AiEventKind)k), kinds);
        Assert.All(kinds, k => Assert.True(AiEvent.IsGameEvent(k)));
    }

    [Fact]
    public void ARoundWinTellsTheTeamTheReasonTheLengthAndSuddenDeath()
    {
        AiEvent e = Told(new TeamplayRoundWinArgs(3, 1, 0, true, 245.5f, 0, true));
        Assert.Equal((AiEventKind.RoundWon, Bot, At, 3, 1, 245.5f, new AiVector(1f, 1f, 0f)), (e.Kind, e.Bot, e.Tick, e.Code, e.Code2, e.Amount, e.Position));
    }

    [Fact]
    public void ACaptureBegunTellsThePointTheTeamTakingItItsOwnerAndTheTime()
    {
        AiEvent e = Told(new TeamplayPointStartCaptureArgs(2, "#mid", 2, 3, "\x05", 4.5f));
        Assert.Equal((AiEventKind.PointContested, 2, 3, 2f, 4.5f), (e.Kind, e.Code, e.Code2, e.Position.X, e.Amount));
    }

    [Fact]
    public void ACaptureTellsThePointAndTheTeamThatTookIt()
    {
        AiEvent e = Told(new TeamplayPointCapturedArgs(4, "#last", 3, "\x05\x06"));
        Assert.Equal((AiEventKind.PointCaptured, 4, 3), (e.Kind, e.Code, e.Code2));
    }

    /// <summary>A block names its blocker as the actor in his slot (the event's entity index), and the dead capper's slot.</summary>
    [Fact]
    public void ABlockNamesTheBlockerAsHisActor()
    {
        AiEvent e = Told(new TeamplayCaptureBlockedArgs(1, "#b", Blocker.Slot, 7));
        Assert.Equal((AiEventKind.CaptureBlocked, 1, Blocker, 7), (e.Kind, e.Code, e.Other, e.Code2));
    }

    /// <summary>A flag's event names its player as his actor, the defended carrier's slot and a pick-up from home.</summary>
    [Fact]
    public void AFlagEventNamesThePlayerTheCarrierAndHome()
    {
        AiEvent e = Told(new TeamplayFlagEventArgs(Blocker.Slot, 4, 3, true, 2));
        Assert.Equal((AiEventKind.FlagEvent, 3, 2, Blocker, 4f, 1f), (e.Kind, e.Code, e.Code2, e.Other, e.Position.X, e.Position.Y));
    }

    /// <summary>A flag's event with no player set (the field reads 0) names nobody: slot 0 is the world, never a player.</summary>
    [Fact]
    public void AFlagEventWithNoPlayerNamesNobody()
        => Assert.Equal(ActorId.None, Told(new TeamplayFlagEventArgs(0, 0, 5, false, 2)).Other);

    [Fact]
    public void TimeAddedTellsTheTimerAndTheSeconds()
    {
        AiEvent e = Told(new TeamplayTimerTimeAddedArgs(44, 120));
        Assert.Equal((AiEventKind.TimerTimeAdded, 44, 120), (e.Kind, e.Code, e.Code2));
    }

    [Fact]
    public void AFullResetRoundStartSaysSo()
        => Assert.Equal((AiEventKind.RoundStarted, 1), (Told(new TeamplayRoundStartArgs(true)).Kind, Told(new TeamplayRoundStartArgs(true)).Code));

    [Fact]
    public void ArgsOfNoTeamplayEventAreRefused()
        => Assert.Throws<ArgumentException>(() => Told(new PlayerDeathArgs(1, 2, "x", false)));

    [Fact]
    public void ACountersNameIsItsKindInLowerCaseWords()
        => Assert.Equal(("round_won", "timer_seconds_left", "point_contested"),
                        (TFGameEventTap.KeyOf(AiEventKind.RoundWon), TFGameEventTap.KeyOf(AiEventKind.TimerSecondsLeft), TFGameEventTap.KeyOf(AiEventKind.PointContested)));

    /// <summary>
    /// The tf2 mod's server list registers the tap where the link and the counters route find it: in the teamplay chain
    /// and as the game's counters (one of them).
    /// </summary>
    [Fact]
    public void TheTF2ListRegistersTheTapInTheChainAndAsTheGamesCounters()
    {
        var services = new ServiceContainer();
        IReadOnlyList<Type> registered = SideServices.Register(services, Side.Server,
            [.. typeof(global::TF2.Server.Player.TFServerActorFacts).Assembly.GetTypes(), .. typeof(VisionPass).Assembly.GetTypes(), .. typeof(TFGameEventTap).Assembly.GetTypes()]);
        Type[] concrete = [.. registered.Where(t => t.IsClass && !t.IsAbstract).Distinct()];
        // The chain holds the tap and the mod's own capture count (TFRoundCaps), at orders of their own.
        Type[] chain = [.. concrete.Where(typeof(ITeamplayEventHook).IsAssignableFrom)];
        Assert.Contains(typeof(TFGameEventTap), chain);
        int[] orders = [.. chain.Select(t => ((IOrderedHook)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t)).HookOrder)];
        Assert.Equal(orders.Length, orders.Distinct().Count());
        Assert.True(services.IsRegistered(typeof(IAiGameCounters)));
        Assert.Equal([typeof(TFGameEventTap)], concrete.Where(typeof(IAiGameCounters).IsAssignableFrom));
    }
}
