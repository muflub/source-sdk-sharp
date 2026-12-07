using SourceSharp.Ai.TF2.Trees;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The round timer where stock's TF bots read it (review S9: <c>CTFBot::GetTimeLeftToCapture</c>, tf_bot.cpp:2275-2286),
/// from the timer events the bots are told: an attacker short of time (under 120 s, <c>tf_bot_offense_must_push_time</c>)
/// leaves its roaming for the point and stops for no enemy far off; a defender short of time (300 s or less,
/// <c>tf_bot_defense_must_defend_time</c>) stays by its point.
/// </summary>
public sealed class TFRoundTimerTests
{
    private const int Red = TFField.Red, Blue = TFField.Blue, Mate = 3;
    private static readonly AiVector PointA = new(1600f, 256f, 0f), PointB = new(2400f, 256f, 0f), At = new(1000f, 256f, 0f);
    private static readonly ActorId Enemy = new(5, 1);

    /// <summary>A: blue's, red may capture it. B: red's, blue may capture it.</summary>
    private static ObjectiveKnowledge Front()
        => new([
            new Objective(20, ObjectiveKind.Capture, Blue, 1 << Red, ObjectiveState.Open, PointA),
            new Objective(21, ObjectiveKind.Capture, Red, 1 << Blue, ObjectiveState.Open, PointB),
        ]);

    /// <summary>Red's defence: A red's, blue may capture it; B red's, locked. Red may capture nothing.</summary>
    private static ObjectiveKnowledge Defence()
        => new([
            new Objective(20, ObjectiveKind.Capture, Red, 1 << Blue, ObjectiveState.Open, PointA),
            new Objective(21, ObjectiveKind.Capture, Red, 0, ObjectiveState.Locked, PointB),
        ]);

    private static TFField LoneWolf()
        => new(seed: 7, mates: [Mate], tune: p => p with { GlanceRate = 0f, ScoreNoise = 0f, Teamwork = TFDecider.RallyIgnoreTeamwork });

    private static SelfState Bot(AiVector at) => TFField.Self(at, playerClass: TFClass.Scout);

    private static AiEvent Timer(TFField f, float secondsLeft)
        => AiEvent.Game(AiEventKind.TimerUpdated, f.Bot, new Tick(f.Tick + DecideSchedule.Period), amount: secondsLeft);

    [Fact]
    public void AnAttackerShortOfTimeLeavesTheTeamStanceForThePoint()
    {
        TFField f = LoneWolf();
        f.Decider.HoldStance(TFStance.Team);
        f.StepHearing(Bot(At), Front(), [Timer(f, 100f)]);
        Assert.Equal((TFStance.Points, 1), (f.Decider.Stance, f.Decider.TimePulls));
        // The control: 200 s left, and the stance stands.
        TFField g = LoneWolf();
        g.Decider.HoldStance(TFStance.Team);
        g.StepHearing(Bot(At), Front(), [Timer(g, 200f)]);
        Assert.Equal((TFStance.Team, 0), (g.Decider.Stance, g.Decider.TimePulls));
    }

    [Fact]
    public void ADefenderShortOfTimeStaysByItsPoint()
    {
        TFField f = LoneWolf();
        f.Decider.HoldStance(TFStance.Team);
        f.StepHearing(Bot(At), Defence(), [Timer(f, 250f)]);
        Assert.Equal((TFStance.Points, 1, PointA), (f.Decider.Stance, f.Decider.TimePulls, f.Decider.PointsGoal?.Position));
        // The control: 400 s left, a defender may roam.
        TFField g = LoneWolf();
        g.Decider.HoldStance(TFStance.Team);
        g.StepHearing(Bot(At), Defence(), [Timer(g, 400f)]);
        Assert.Equal(TFStance.Team, g.Decider.Stance);
    }

    /// <summary>An attacker on its way to the point with under 120 s left stops for no enemy 700 u off; with more it fights.</summary>
    [Fact]
    public void AnAttackerShortOfTimeStopsForNoEnemyFarOff()
    {
        var farAt = new AiVector(At.X - 700f, 256f, 0f);
        TFField f = LoneWolf();
        f.Decider.HoldStance(TFStance.Points);
        f.StepHearing(Bot(At), Front(), [Timer(f, 100f)], new ActorFacts(Enemy, farAt, default, TFField.Launcher, ActorActivity.None, 1f, Blue));
        Assert.Equal(TFDecider.PointsBranch, f.Branch);
        TFField g = LoneWolf();
        g.Decider.HoldStance(TFStance.Points);
        g.StepHearing(Bot(At), Front(), [Timer(g, 200f)], new ActorFacts(Enemy, farAt, default, TFField.Launcher, ActorActivity.None, 1f, Blue));
        Assert.Equal(TFDecider.Fight, g.Branch);
    }

    /// <summary>Never shown a timer, nobody is short of time.</summary>
    [Fact]
    public void NoTimerShownMovesNobody()
    {
        TFField f = LoneWolf();
        f.Decider.HoldStance(TFStance.Team);
        f.Step(Bot(At), Front());
        Assert.Equal((TFStance.Team, 0, float.PositiveInfinity), (f.Decider.Stance, f.Decider.TimePulls, f.Decider.TimeLeftToCapture));
    }

    /// <summary>
    /// Review N5: stock's isPushingToCapture has no distance (tf_bot_capture_point.cpp:70-84): an attacker short of time stops
    /// for no enemy it sees, 200 u off as well; with time it fights him.
    /// </summary>
    [Fact]
    public void AnAttackerShortOfTimeStopsForNoEnemyNearBy()
    {
        var nearAt = new AiVector(At.X - 200f, 256f, 0f);
        TFField f = LoneWolf();
        f.Decider.HoldStance(TFStance.Points);
        f.StepHearing(Bot(At), Front(), [Timer(f, 100f)], new ActorFacts(Enemy, nearAt, default, TFField.Launcher, ActorActivity.None, 1f, Blue));
        Assert.Equal(TFDecider.PointsBranch, f.Branch);
        TFField g = LoneWolf();
        g.Decider.HoldStance(TFStance.Points);
        g.StepHearing(Bot(At), Front(), [Timer(g, 200f)], new ActorFacts(Enemy, nearAt, default, TFField.Launcher, ActorActivity.None, 1f, Blue));
        Assert.Equal(TFDecider.Fight, g.Branch);
    }

    /// <summary>
    /// Review N5: an attacker short of time is in a hurry (ShouldHurry YES, tf_bot_capture_point.cpp:226): hurt, it runs no
    /// health errand (the tactical monitor's errands wait on not hurrying, tf_bot_tactical_monitor.cpp:285-303).
    /// </summary>
    [Fact]
    public void AnAttackerShortOfTimeRunsNoHealthErrand()
    {
        SelfState hurt = TFField.Self(At, health: 40, playerClass: TFClass.Soldier);
        TFField f = LoneWolf();
        f.Decider.HoldStance(TFStance.Points);
        f.StepHearing(hurt, Front(), [Timer(f, 100f)]);
        Assert.Equal(TFDecider.PointsBranch, f.Branch);
        TFField g = LoneWolf();
        g.Decider.HoldStance(TFStance.Points);
        g.StepHearing(hurt, Front(), [Timer(g, 200f)]);
        Assert.Equal(TFDecider.Survive, g.Branch);
    }

    /// <summary>
    /// During the setup the HUD timer is the setup's (60 s here): stock's capturer waits for the gates whatever it reads
    /// (tf_bot_capture_point.cpp:39-46), so no attacker is pulled; the same 60 s after the setup pulls him.
    /// </summary>
    [Fact]
    public void TheSetupsTimerPullsNoAttacker()
    {
        var setup = new ObjectiveKnowledge([.. Front().All.Select(o => o with { Setup = true })]);
        TFField f = LoneWolf();
        f.Decider.HoldStance(TFStance.Team);
        f.StepHearing(Bot(At), setup, [Timer(f, 60f)]);
        Assert.Equal((TFStance.Team, 0), (f.Decider.Stance, f.Decider.TimePulls));
        TFField g = LoneWolf();
        g.Decider.HoldStance(TFStance.Team);
        g.StepHearing(Bot(At), Front(), [Timer(g, 60f)]);
        Assert.Equal((TFStance.Points, 1), (g.Decider.Stance, g.Decider.TimePulls));
    }
}
