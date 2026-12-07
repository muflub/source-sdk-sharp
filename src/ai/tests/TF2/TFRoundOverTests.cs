using SourceSharp.Ai.TF2.Trees;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The round's end as the bots hear it (lane r5evt: <c>teamplay_round_win</c>), played as stock's tactical monitor plays
/// <c>RoundHasBeenWon</c> (tf_bot_tactical_monitor.cpp:167-191): the winners go after the losers and no objective weighs
/// anything; the losers run from a threat they see, else crouch; a new round ends it.
/// </summary>
public sealed class TFRoundOverTests
{
    private const int Red = TFField.Red, Blue = TFField.Blue, Mate = 3;
    private static readonly AiVector PointA = new(1600f, 256f, 0f), At = new(1000f, 256f, 0f);
    private static readonly ActorId Enemy = new(5, 1);

    /// <summary>A: blue's, red may capture it.</summary>
    private static ObjectiveKnowledge Points() => new([new Objective(20, ObjectiveKind.Capture, Blue, 1 << Red, ObjectiveState.Open, PointA)]);

    private static TFField Field() => new(seed: 7, mates: [Mate], tune: p => p with { GlanceRate = 0f, ScoreNoise = 0f });

    private static SelfState Bot(AiVector at) => TFField.Self(at, playerClass: TFClass.Scout);

    private static AiEvent Won(TFField f, int team) => AiEvent.Game(AiEventKind.RoundWon, f.Bot, new Tick(f.Tick + DecideSchedule.Period), team, 1);

    /// <summary>The bot's team won: the points weigh nothing and, with nobody to fight, it roams toward the enemy (stock's "Get the losers!").</summary>
    [Fact]
    public void AWonRoundWeighsNoObjective()
    {
        TFField f = Field();
        f.Decider.HoldStance(TFStance.Points);
        f.StepHearing(Bot(At), Points(), [Won(f, Red)]);
        Assert.Equal((TFRoundOutcome.Won, TFDecider.Roam), (f.Decider.RoundOutcome, f.Branch));
        // The control: no round won, and the points stance goes for A.
        TFField g = Field();
        g.Decider.HoldStance(TFStance.Points);
        g.Step(Bot(At), Points());
        Assert.Equal(TFDecider.PointsBranch, g.Branch);
    }

    /// <summary>The winners still fight what they see: the fight is the hunt's.</summary>
    [Fact]
    public void AWonRoundFightsAnEnemyInSight()
    {
        TFField f = Field();
        f.StepHearing(Bot(At), Points(), [Won(f, Red)]);
        f.Step(Bot(At), Points(), (Enemy, At + new AiVector(400f, 0f, 0f), default, Blue));
        Assert.Equal(TFDecider.Fight, f.Branch);
    }

    /// <summary>The bot's team lost and nobody is in sight: it crouches where it stands.</summary>
    [Fact]
    public void ALostRoundCrouchesWithNoThreatInSight()
    {
        TFField f = Field();
        IntentCommand i = f.StepHearing(Bot(At), Points(), [Won(f, Blue)]);
        Assert.Equal((TFRoundOutcome.Lost, TFDecider.RoundOverBranch, TFDecider.LostCrouchVerdict, MoveKind.Crouch, true),
                     (f.Decider.RoundOutcome, f.Branch, f.Decider.Doing.Verdict, i.Move.Kind, i.Move.CrouchOn));
    }

    /// <summary>A sight table where everything past <paramref name="wallX"/> sees everything past it, and nothing else.</summary>
    private sealed class WallSight(NavGraph graph, float wallX) : ICellSight
    {
        public float Range => 3000f;

        public bool Visible(int a, int b) => graph.Cell(b).Centre.X > wallX && graph.Cell(a).Centre.X > wallX;

        public float Exposure(int cell) => 0.5f;
    }

    private static readonly AiVector Loser = new(1600f, 256f, 0f), Winner = new(2000f, 256f, 0f);

    private static TFField Behind(float wallX)
        => new(seed: 7, mates: [Mate], tune: p => p with { GlanceRate = 0f, ScoreNoise = 0f }, sight: new WallSight(TFField.Floor(), wallX));

    /// <summary>
    /// The bot's team lost with an enemy in sight and cover within <see cref="TFDecider.RunFromThreatReach"/> (stock's
    /// tf_bot_retreat_to_cover_range, 1000 u): it runs there, behind the wall 900 u back, and does not fight.
    /// </summary>
    [Fact]
    public void ALostRoundRunsToCoverWithinTheReach()
    {
        TFField f = Behind(Loser.X - 900f);
        f.StepHearing(Bot(Loser), Points(), [Won(f, Blue)]);
        f.Step(Bot(Loser), Points(), (Enemy, Winner, default, Blue));
        Assert.Equal((TFDecider.RoundOverBranch, TFDecider.RunAwayVerdict), (f.Branch, f.Decider.Doing.Verdict));
        Assert.True(f.Decider.Doing.Goal.X <= Loser.X - 900f + TFField.CellSize, $"the goal {f.Decider.Doing.Goal} is not behind the wall");
    }

    /// <summary>Cover 1150 u back is past the reach: it backs away from the threat instead.</summary>
    [Fact]
    public void ALostRoundBacksAwayWithNoCoverInTheReach()
    {
        TFField f = Behind(Loser.X - 1150f);
        f.StepHearing(Bot(Loser), Points(), [Won(f, Blue)]);
        f.Step(Bot(Loser), Points(), (Enemy, Winner, default, Blue));
        Assert.Equal((TFDecider.RoundOverBranch, TFDecider.BackAwayVerdict), (f.Branch, f.Decider.Doing.Verdict));
    }

    /// <summary>Review S4: a winner does not go for health: stock's monitor suspends for the hunt before its get-health arm.</summary>
    [Fact]
    public void AWonRoundDoesNotGoForHealth()
    {
        TFField f = Field();
        f.StepHearing(TFField.Self(At, health: 40, playerClass: TFClass.Soldier), Points(), [Won(f, Red)]);
        Assert.NotEqual(TFDecider.Survive, f.Branch);
        // The control: the same hurt bot while the round runs goes for the pack.
        TFField g = Field();
        g.Step(TFField.Self(At, health: 40, playerClass: TFClass.Soldier), Points());
        Assert.Equal(TFDecider.Survive, g.Branch);
    }

    /// <summary>A stalemate's end (nobody's win) is a loss to every team, as stock's: the winning team is not the bot's.</summary>
    [Fact]
    public void NobodysWinIsALoss()
    {
        TFField f = Field();
        f.StepHearing(Bot(At), Points(), [Won(f, 0)]);
        Assert.Equal(TFRoundOutcome.Lost, f.Decider.RoundOutcome);
    }

    /// <summary>The next round's start ends the round's end: the points stance goes for A again.</summary>
    [Fact]
    public void ANewRoundEndsIt()
    {
        TFField f = Field();
        f.StepHearing(Bot(At), Points(), [Won(f, Blue)]);
        f.Decider.HoldStance(TFStance.Points);
        f.StepHearing(Bot(At), Points(), [AiEvent.Game(AiEventKind.RoundStarted, f.Bot, new Tick(f.Tick + DecideSchedule.Period))]);
        Assert.Equal((TFRoundOutcome.Running, TFDecider.PointsBranch), (f.Decider.RoundOutcome, f.Branch));
    }
}
