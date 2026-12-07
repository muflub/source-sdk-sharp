using Xunit;

namespace SourceSharp.Ai.Tests.Memory;

/// <summary>
/// What a bot's memory keeps of format 14's round, timer and objective events (lane r5evt): the round's end until the next
/// round; the round timer; a point captured as lost or taken by the bot's own team; a capture begun.
/// </summary>
public sealed class GameEventMemoryTests
{
    private const int Red = 2, Blue = 3;
    private static readonly ActorId Bot = new(2, 1);

    private static BotMemory Memory(int team = Red)
    {
        var m = new BotMemory(Bot, 8, new MemoryParams(4f, 120f), MemoryWorld.Empty(0.015f), new HabitStore());
        m.Apply(AiEvent.ActorTeam(Bot, new Tick(1), Bot, team, 0));
        return m;
    }

    private static AiEvent Game(AiEventKind kind, int tick, int code = 0, int code2 = 0) => AiEvent.Game(kind, Bot, new Tick(tick), code, code2);

    [Fact]
    public void ARoundWonIsKeptWithItsWinnerAndTick()
    {
        BotMemory m = Memory();
        m.Apply(Game(AiEventKind.RoundWon, 40, Blue));
        Assert.Equal((Blue, new Tick(40)), m.RoundEnd);
    }

    [Theory]
    [InlineData(AiEventKind.RoundStarted)]
    [InlineData(AiEventKind.RoundRestart)]
    [InlineData(AiEventKind.RoundActive)]
    public void ANewRoundClearsTheRoundsEnd(AiEventKind kind)
    {
        BotMemory m = Memory();
        m.Apply(Game(AiEventKind.RoundWon, 40, Blue));
        m.Apply(Game(kind, 50));
        Assert.Null(m.RoundEnd);
    }

    [Fact]
    public void APointCapturedByAnotherTeamIsLost()
    {
        BotMemory m = Memory();
        m.Apply(Game(AiEventKind.PointCaptured, 70, 2, Blue));
        Assert.Equal((1, 0, (2, new Tick(70))), (m.PointsLost, m.PointsTaken, m.LastPointLost));
    }

    [Fact]
    public void APointCapturedByTheBotsTeamIsTaken()
    {
        BotMemory m = Memory();
        m.Apply(Game(AiEventKind.PointCaptured, 70, 1, Red));
        Assert.Equal((0, 1, (1, new Tick(70))), (m.PointsLost, m.PointsTaken, m.LastPointTaken));
    }

    /// <summary>A bot on no game team (a spectator) has no side to lose or take a point for.</summary>
    [Fact]
    public void ABotOnNoTeamCountsNoPointLostOrTaken()
    {
        BotMemory m = Memory(team: 1);
        m.Apply(Game(AiEventKind.PointCaptured, 70, 1, Red));
        Assert.Equal((0, 0), (m.PointsLost, m.PointsTaken));
    }

    [Fact]
    public void ACaptureBegunIsKeptWithItsPointOwnerAndTakers()
    {
        BotMemory m = Memory();
        m.Apply(AiEvent.Game(AiEventKind.PointContested, Bot, new Tick(90), 3, Blue, 0f, new AiVector(Red, 0f, 0f)));
        Assert.Equal((1, (3, Red, Blue, new Tick(90))), (m.Contests, m.LastContest));
    }

    /// <summary>Review S8: the game's end clears the round's end (stock's RoundHasBeenWon is the win state alone).</summary>
    [Fact]
    public void AGameOverClearsTheRoundsEnd()
    {
        BotMemory m = Memory();
        m.Apply(Game(AiEventKind.RoundWon, 40, Blue));
        m.Apply(Game(AiEventKind.GameOver, 50));
        Assert.Null(m.RoundEnd);
    }

    /// <summary>The round timer counts down from what the bot was last shown: 200 s at tick 100, 190 s ten seconds on.</summary>
    [Fact]
    public void TheRoundTimerCountsDownFromWhatTheBotWasShown()
    {
        BotMemory m = Memory();
        m.Apply(AiEvent.Game(AiEventKind.TimerUpdated, Bot, new Tick(100), amount: 200f));
        Assert.Equal(190f, m.RoundTimeLeft(new Tick(100 + (int)(10f / 0.015f))), 1);
    }

    /// <summary>A timer event with no timer (-1) is 0 left, as stock's GetTimeLeftToCapture; never shown one is infinite.</summary>
    [Fact]
    public void NoTimerIsZeroLeftAndNoneShownIsInfinite()
    {
        BotMemory m = Memory();
        Assert.Equal(float.PositiveInfinity, m.RoundTimeLeft(new Tick(5)));
        m.Apply(AiEvent.Game(AiEventKind.RoundActive, Bot, new Tick(10), amount: -1f));
        Assert.Equal(0f, m.RoundTimeLeft(new Tick(20)));
    }

    /// <summary>The count-down stops at 0.</summary>
    [Fact]
    public void TheRoundTimerNeverGoesBelowZero()
    {
        BotMemory m = Memory();
        m.Apply(AiEvent.Game(AiEventKind.TimerTimeAdded, Bot, new Tick(100), 9, 30, 5f));
        Assert.Equal(0f, m.RoundTimeLeft(new Tick(100 + (int)(60f / 0.015f))));
    }

    /// <summary>Review N1: a timer told paused (Velocity's X 1) does not count down: 200 s ten seconds on.</summary>
    [Fact]
    public void APausedTimerDoesNotCountDown()
    {
        BotMemory m = Memory();
        m.Apply(AiEvent.Game(AiEventKind.TimerUpdated, Bot, new Tick(100), amount: 200f) with { Velocity = new AiVector(1f, 0f, 0f) });
        Assert.Equal(200f, m.RoundTimeLeft(new Tick(100 + (int)(10f / 0.015f))));
    }
}
