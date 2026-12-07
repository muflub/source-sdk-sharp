using SourceSharp.Ai.TF2.Trees;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// What the bots do with the points' events (lane r5evt), where stock's TF bots answer NextBot's territory events
/// (<c>CTFBot::FireGameEvent</c>, tf_bot.cpp:1663-1700): a point the team just lost sends a defender to the next own point
/// for 10 to 20 seconds (<c>m_justLostPointTimer</c>, <c>WasPointJustLost</c>); a capture begun anywhere ends a bot's
/// roaming (<c>CTFBotSeekAndDestroy::OnTerritoryContested</c>) and a point the team captured ends it too
/// (<c>OnTerritoryCaptured</c>): on a points level the team stance is that roaming, and the points stance the scenario.
/// </summary>
public sealed class TFPointEventTests
{
    private const int Red = TFField.Red, Blue = TFField.Blue, Mate = 3;
    private const float DecideSeconds = DecideSchedule.Period * 0.015f;

    private static readonly AiVector PointA = new(1600f, 256f, 0f), PointB = new(2400f, 256f, 0f), At = new(1000f, 256f, 0f);

    /// <summary>
    /// A: blue's, red may capture it (the team's stage). B: red's, blue may capture it (an own point in play, nobody on it).
    /// </summary>
    private static ObjectiveKnowledge Front()
        => new([
            new Objective(20, ObjectiveKind.Capture, Blue, 1 << Red, ObjectiveState.Open, PointA),
            new Objective(21, ObjectiveKind.Capture, Red, 1 << Blue, ObjectiveState.Open, PointB),
        ]);

    private static TFField Field(Func<DecisionParams, DecisionParams>? tune = null)
        => new(seed: 7, mates: [Mate], tune: p => (tune ?? (q => q))(p with { GlanceRate = 0f, ScoreNoise = 0f }));

    /// <summary>A lone wolf: neither heeds nor calls a rally, so no rule but a pull moves it from the team stance to the points.</summary>
    private static TFField LoneWolf() => Field(p => p with { Teamwork = TFDecider.RallyIgnoreTeamwork });

    private static SelfState Bot(AiVector at) => TFField.Self(at, playerClass: TFClass.Scout);

    private static int Decides(float seconds) => (int)MathF.Ceiling(seconds / DecideSeconds);

    private static AiEvent Lost(TFField f, int point = 5) => AiEvent.Game(AiEventKind.PointCaptured, f.Bot, new Tick(f.Tick + DecideSchedule.Period), point, Blue);

    private static AiEvent Taken(TFField f, int point = 5) => AiEvent.Game(AiEventKind.PointCaptured, f.Bot, new Tick(f.Tick + DecideSchedule.Period), point, Red);

    private static AiEvent Contested(TFField f, int point = 1)
        => AiEvent.Game(AiEventKind.PointContested, f.Bot, new Tick(f.Tick + DecideSchedule.Period), point, Blue, 0f, new AiVector(Red, 0f, 0f));

    /// <summary>
    /// Red's defence: A red's, blue may capture it; B red's, locked behind it. Red may capture nothing (no stage): stock's
    /// defender. With <paramref name="bOpen"/> B is in play too.
    /// </summary>
    private static ObjectiveKnowledge Defence(bool bOpen = false)
        => new([
            new Objective(20, ObjectiveKind.Capture, Red, 1 << Blue, ObjectiveState.Open, PointA),
            new Objective(21, ObjectiveKind.Capture, Red, bOpen ? 1 << Blue : 0, bOpen ? ObjectiveState.Open : ObjectiveState.Locked, PointB),
        ]);

    /// <summary>
    /// Review S1: a point just lost changes nothing for a bot whose team has a point to capture: stock's bot goes for it
    /// (tf_bot_scenario_monitor.cpp:272-275); only its defenders read <c>WasPointJustLost</c>. On cp_granary a stock bot
    /// retakes mid.
    /// </summary>
    [Fact]
    public void APointJustLostLeavesABotWithAPointToCaptureOnIt()
    {
        TFField f = Field();
        f.Decider.HoldStance(TFStance.Points);
        f.StepHearing(Bot(At), Front(), [Lost(f)]);
        Assert.Equal((PointA, true), (f.Decider.PointsGoal?.Position, f.Decider.JustLostPoint));
    }

    /// <summary>With a point just lost and nothing to capture, the points stance stands on an own point the enemy may take.</summary>
    [Fact]
    public void APointJustLostSendsABotWithNothingToCaptureToAnOwnPoint()
    {
        TFField f = Field();
        f.Decider.HoldStance(TFStance.Points);
        f.StepHearing(Bot(At), Defence(), [Lost(f)]);
        Assert.Equal(PointA, f.Decider.PointsGoal?.Position);
        // The control: nothing lost, nothing to capture, nobody on A: no goal.
        TFField g = Field();
        g.Decider.HoldStance(TFStance.Points);
        g.Step(Bot(At), Defence());
        Assert.Null(g.Decider.PointsGoal);
    }

    /// <summary>
    /// Review S6: the own point is drawn at random from those in play, as stock's <c>SelectPointToDefend</c> does
    /// (tf_bot.cpp:1950-1965), not the nearest: over twenty seeds both A (nearer) and B are drawn.
    /// </summary>
    [Fact]
    public void TheOwnPointIsDrawnAtRandomFromThoseInPlay()
    {
        var drawn = new HashSet<AiVector>();
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var f = new TFField(seed: seed, mates: [Mate], tune: p => p with { GlanceRate = 0f, ScoreNoise = 0f });
            f.Decider.HoldStance(TFStance.Points);
            f.StepHearing(Bot(At), Defence(bOpen: true), [Lost(f)]);
            if (f.Decider.PointsGoal is { } g)
                drawn.Add(g.Position);
        }

        Assert.Equal([PointA, PointB], drawn.OrderBy(p => p.X));
    }

    /// <summary>The draw holds 1 to 2 s, as stock's evaluate timer: over twenty seeds, the next decide keeps the point drawn.</summary>
    [Fact]
    public void TheDrawnPointIsHeldBetweenDraws()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var f = new TFField(seed: seed, mates: [Mate], tune: p => p with { GlanceRate = 0f, ScoreNoise = 0f });
            f.Decider.HoldStance(TFStance.Points);
            f.StepHearing(Bot(At), Defence(bOpen: true), [Lost(f)]);
            AiVector? first = f.Decider.PointsGoal?.Position;
            f.Step(Bot(At), Defence(bOpen: true));
            Assert.Equal(first, f.Decider.PointsGoal?.Position);
        }
    }

    /// <summary>The stretch is stock's: at least 10 seconds, at most 20; after it no goal again.</summary>
    [Fact]
    public void TheJustLostStretchLastsTenToTwentySeconds()
    {
        TFField f = Field();
        f.Decider.HoldStance(TFStance.Points);
        f.StepHearing(Bot(At), Defence(), [Lost(f)]);
        int held = 0;
        while (f.Decider.JustLostPoint && held < Decides(30f))
        {
            f.Decider.HoldStance(TFStance.Points);
            f.Step(Bot(At), Defence());
            held++;
        }

        Assert.InRange(held * DecideSeconds, TFDecider.JustLostMinSeconds - 2 * DecideSeconds, TFDecider.JustLostMinSeconds + TFDecider.JustLostSpreadSeconds);
        Assert.Null(f.Decider.PointsGoal);
    }

    /// <summary>A point just lost pulls a defender in the team stance to the points, as stock's defender falls back to the next.</summary>
    [Fact]
    public void APointJustLostPullsADefenderInTheTeamStance()
    {
        TFField f = LoneWolf();
        f.Decider.HoldStance(TFStance.Team);
        f.StepHearing(Bot(At), Defence(), [Lost(f)]);
        Assert.Equal((TFStance.Points, 1, PointA), (f.Decider.Stance, f.Decider.EventPulls, f.Decider.PointsGoal?.Position));
        // The control: no loss, and the lone wolf stays with the team stance (A is in play but quiet).
        TFField g = LoneWolf();
        g.Decider.HoldStance(TFStance.Team);
        g.Step(Bot(At), Defence());
        Assert.Equal((TFStance.Team, 0), (g.Decider.Stance, g.Decider.StancePulls));
    }

    /// <summary>Review S1: with a point to capture, a point just lost pulls nobody (stock's attacker is no defender).</summary>
    [Fact]
    public void APointJustLostPullsNoBotWithAPointToCapture()
    {
        TFField f = LoneWolf();
        f.Decider.HoldStance(TFStance.Team);
        f.StepHearing(Bot(At), Front(), [Lost(f)]);
        // The stance itself is chosen again on that decide (S5: a loss ends a team stretch); only the pull is the fact's.
        Assert.Equal(0, f.Decider.EventPulls);
    }

    /// <summary>
    /// A capture begun pulls a bot in the team stance to the points from any distance: the poll's own pull reaches only
    /// <see cref="TFDecider.PullReach"/>, and stock's roaming ends at any contest.
    /// </summary>
    [Fact]
    public void ACaptureBegunPullsABotInTheTeamStanceFromBeyondThePullsReach()
    {
        AiVector far = PointA - new AiVector(TFDecider.PullReach + 64f, 0f, 0f);
        TFField f = LoneWolf();
        f.Decider.HoldStance(TFStance.Team);
        f.StepHearing(Bot(far), Front(), [Contested(f)]);
        Assert.Equal((TFStance.Points, 1), (f.Decider.Stance, f.Decider.EventPulls));
        // The control: the same contest unheard, and no pull from there.
        TFField g = LoneWolf();
        g.Decider.HoldStance(TFStance.Team);
        g.Step(Bot(far), Front());
        Assert.Equal(TFStance.Team, g.Decider.Stance);
    }

    /// <summary>A contest is heard once: the decide after it pulls nobody back.</summary>
    [Fact]
    public void ACaptureBegunPullsOnce()
    {
        AiVector far = PointA - new AiVector(TFDecider.PullReach + 64f, 0f, 0f);
        TFField f = LoneWolf();
        f.Decider.HoldStance(TFStance.Team);
        f.StepHearing(Bot(far), Front(), [Contested(f)]);
        f.Decider.HoldStance(TFStance.Team);
        f.Step(Bot(far), Front());
        Assert.Equal((TFStance.Team, 1), (f.Decider.Stance, f.Decider.EventPulls));
    }

    /// <summary>A point the team captured ends a team stance's stretch: the bot chooses its stance again at once.</summary>
    [Fact]
    public void APointTakenEndsATeamStretch()
    {
        TFField f = LoneWolf();
        f.Decider.HoldStance(TFStance.Team);
        f.StepHearing(Bot(At), Front(), [Taken(f)]);
        Assert.Equal(1, f.Decider.StretchesEnded);
        Assert.False(float.IsNaN(f.Decider.LastPointsChance), "the bot did not choose its stance again");
        // The control: nothing captured, and the held stretch stands unchosen.
        TFField g = LoneWolf();
        g.Decider.HoldStance(TFStance.Team);
        g.Step(Bot(At), Front());
        Assert.True(float.IsNaN(g.Decider.LastPointsChance));
    }

    /// <summary>Review S5: a point lost ends a team stance's stretch too, for a bot with a point to capture (stock gives up on any loss, tf_bot_seek_and_destroy.cpp:246-249).</summary>
    [Fact]
    public void APointLostEndsATeamStretch()
    {
        TFField f = LoneWolf();
        f.Decider.HoldStance(TFStance.Team);
        f.StepHearing(Bot(At), Front(), [Lost(f)]);
        Assert.Equal(1, f.Decider.StretchesEnded);
        Assert.False(float.IsNaN(f.Decider.LastPointsChance), "the bot did not choose its stance again");
    }

    private static SelfState Dead(AiVector at) => Bot(at) with { Flags = SelfFlags.None, Health = 0 };

    /// <summary>
    /// Review S2: a capture begun while the bot was dead does nothing at its respawn three seconds on: a dead stock bot's
    /// roaming is gone, and the event is stale.
    /// </summary>
    [Fact]
    public void ACaptureBegunWhileDeadPullsNobodyAtTheRespawn()
    {
        AiVector far = PointA - new AiVector(TFDecider.PullReach + 64f, 0f, 0f);
        TFField f = LoneWolf();
        f.Step(Bot(far), Front());
        f.StepHearing(Dead(far), Front(), [Contested(f)]);
        for (int i = 0; i < Decides(3f); i++)
            f.Step(Dead(far), Front());
        f.Decider.HoldStance(TFStance.Team);
        f.Step(Bot(far), Front());
        Assert.Equal((TFStance.Team, 0), (f.Decider.Stance, f.Decider.EventPulls));
    }

    /// <summary>
    /// Review N2: a loss heard while the bot was dead starts no just-lost stretch at its respawn three seconds on: stock's timer
    /// starts dead too, but its Spawn invalidates it (tf_bot.cpp:1336).
    /// </summary>
    [Fact]
    public void ALossHeardWhileDeadStartsNoStretchAtTheRespawn()
    {
        TFField f = Field();
        f.Step(Bot(At), Defence());
        f.StepHearing(Dead(At), Defence(), [Lost(f)]);
        for (int i = 0; i < Decides(3f); i++)
            f.Step(Dead(At), Defence());
        f.Step(Bot(At), Defence());
        Assert.False(f.Decider.JustLostPoint);
        // The control: the same loss heard alive holds the stretch three seconds on.
        TFField g = Field();
        g.StepHearing(Bot(At), Defence(), [Lost(g)]);
        for (int i = 0; i < Decides(3f); i++)
            g.Step(Bot(At), Defence());
        Assert.True(g.Decider.JustLostPoint);
    }

    /// <summary>Review N2: a stretch begun alive ends with the bot's death: respawned a second on, it holds none.</summary>
    [Fact]
    public void AStretchEndsWithTheBotsDeath()
    {
        TFField f = Field();
        f.StepHearing(Bot(At), Defence(), [Lost(f)]);
        Assert.True(f.Decider.JustLostPoint);
        for (int i = 0; i < Decides(1f); i++)
            f.Step(Dead(At), Defence());
        f.Step(Bot(At), Defence());
        Assert.False(f.Decider.JustLostPoint);
    }

    /// <summary>Review S2: a point taken while the bot was dead ends no stretch at its respawn.</summary>
    [Fact]
    public void APointTakenWhileDeadEndsNoStretchAtTheRespawn()
    {
        TFField f = LoneWolf();
        f.Step(Bot(At), Front());
        f.StepHearing(Dead(At), Front(), [Taken(f)]);
        for (int i = 0; i < Decides(3f); i++)
            f.Step(Dead(At), Front());
        f.Decider.HoldStance(TFStance.Team);
        int ended = f.Decider.StretchesEnded;
        f.Step(Bot(At), Front());
        Assert.Equal(ended, f.Decider.StretchesEnded);
    }

    /// <summary>
    /// Review P3: a class changed alive is a respawn (CTFBot::Spawn), which ends the stretch as a death does: the same loss
    /// with the class kept holds it.
    /// </summary>
    [Fact]
    public void AClassChangedAliveEndsTheStretch()
    {
        TFField f = Field();
        f.StepHearing(Bot(At), Defence(), [Lost(f)]);
        f.Step(TFField.Self(At, playerClass: TFClass.Soldier), Defence());
        Assert.False(f.Decider.JustLostPoint);
        TFField g = Field();
        g.StepHearing(Bot(At), Defence(), [Lost(g)]);
        g.Step(Bot(At), Defence());
        Assert.True(g.Decider.JustLostPoint);
    }

    /// <summary>
    /// A round's restart respawns the bot alive (its lives meter rises, 1 to 2): a new life, as at every <c>CTFBot::Spawn</c>
    /// (tf_bot.cpp:1336), so a loss told before the respawn and heard at its decide starts no stretch. The control keeps the
    /// lives at 1: the same loss starts one.
    /// </summary>
    [Fact]
    public void ARoundRestartStartsANewLifeForTheStretch()
    {
        Assert.False(HeardAt(respawned: true).Decider.JustLostPoint);
        Assert.True(HeardAt(respawned: false).Decider.JustLostPoint);

        static TFField HeardAt(bool respawned)
        {
            TFField f = Field();
            for (int n = 0; n < 3; n++)
            {
                f.Hud = TFSniperSpotWalkTests.KitAt(1);
                f.Step(Bot(At), Defence());
            }

            f.Hud = TFSniperSpotWalkTests.KitAt(respawned ? 2 : 1);
            f.StepHearing(Bot(At), Defence(), [AiEvent.Game(AiEventKind.PointCaptured, f.Bot, new Tick(f.Tick + 1), 5, Blue)]);
            return f;
        }
    }
}
