using SourceSharp.Ai.Server;
using SourceSharp.Ai.TF2.Knowledge;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

using static SourceSharp.Ai.Tests.TF2.TFSniperFixture;

/// <summary>
/// The Sniper's spot, held only where the bot stands, given up when the walk to it gets no nearer, and only where a player walks (the code review's C3, C4).
/// </summary>
public sealed class TFSniperSpotWalkTests
{
    /// <summary>The field with a ledge (y 576-704, z 128) a player drops off onto the floor and no edge leads up to.</summary>
    private static NavGraph FloorWithDropLedge()
    {
        var b = new NavGraphBuilder();
        var ids = new CellId[TFField.Length, TFField.Width];
        for (int x = 0; x < TFField.Length; x++)
        {
            for (int y = 0; y < TFField.Width; y++)
            {
                ids[x, y] = b.AddCell(new NavCell(x * TFField.CellSize, y * TFField.CellSize, (x + 1) * TFField.CellSize, (y + 1) * TFField.CellSize, 0f,
                                                  ClearanceClasses.Stand | ClearanceClasses.Crouch, NavCellFlags.None, 1f));
                if (x > 0)
                    b.AddBoth(ids[x - 1, y], ids[x, y], NavEdgeType.Walk);
                if (y > 0)
                    b.AddBoth(ids[x, y - 1], ids[x, y], NavEdgeType.Walk);
            }
        }

        CellId? last = null;
        for (int x = 10; x < 30; x++)
        {
            CellId c = b.AddCell(new NavCell(x * TFField.CellSize, 576f, (x + 1) * TFField.CellSize, 704f, 128f, ClearanceClasses.Stand | ClearanceClasses.Crouch, NavCellFlags.None, 1f));
            if (last is { } l)
                b.AddBoth(l, c, NavEdgeType.Walk);
            b.AddEdge(c, ids[x, TFField.Width - 1], NavEdgeType.Drop);
            last = c;
        }

        return b.Build();
    }

    /// <summary>At its spot, then moved 600 u off it (a heal, a knock-back), the bot does not hold there: it walks back.</summary>
    [Fact]
    public void MovedOffItsSpotItWalksBack()
    {
        TFField f = Field();
        AiVector spot = Walk(f, 4, _ => TFField.Ctf(), Start);
        Assert.Equal("holding a sight line", f.Decider.Doing.Verdict);
        f.Hud = TFSniperPlayTests.Kit();
        f.StepDrawn(TFSniperPlayTests.Me(spot + new AiVector(0f, 0f, 0f) - new AiVector(600f, 0f, 0f)), TFField.Ctf());
        Assert.Equal(("to a sniper spot", spot), (f.Decider.Doing.Verdict, f.Decider.Doing.Goal));
    }

    /// <summary>A walk to a spot that gets no nearer (the bot stands where it is) gives the spot up after 8 s for another, and not before.</summary>
    [Fact]
    public void AWalkThatGetsNoNearerGivesTheSpotUp()
    {
        TFField f = Field();
        f.Hud = TFSniperPlayTests.Kit();
        f.StepDrawn(TFSniperPlayTests.Me(Start), TFField.Ctf());
        AiVector first = f.Decider.Doing.Goal;
        int changed = -1;
        for (int n = 1; n < 160 && changed < 0; n++)
        {
            f.Hud = TFSniperPlayTests.Kit();
            f.StepDrawn(TFSniperPlayTests.Me(Start), TFField.Ctf());
            if (f.Decider.Doing.Goal != first)
                changed = n;
        }

        float seconds = changed * DecideSchedule.Period * 0.015f;
        Assert.InRange(seconds, 7.9f, 9f);
        Assert.Equal(1, Counter(f, "sniper.spots_given_up"));
    }

    /// <summary>
    /// A spot given up as one the walk cannot reach is not drawn again in the next life (review r5-cls finding 4): a Sniper told of
    /// a teammate Sniper at slot 9 draws its first spot by rank and the team's coin, the same every life; it stands still until
    /// the walk gives the spot up, dies, and in the next life heads elsewhere.
    /// </summary>
    [Fact]
    public void ASpotGivenUpIsNotDrawnInTheNextLife()
    {
        TFField f = Field(mates: [9]);
        f.Memory.Apply(AiEvent.ScoreboardRow(f.Bot, new Tick(1), new ActorId(9, 1), 0, 0, 0, TFField.Red, (int)TFClass.Sniper));
        f.Hud = TFSniperPlayTests.Kit();
        f.StepDrawn(TFSniperPlayTests.Me(Start), TFField.Ctf());
        AiVector first = f.Decider.Doing.Goal;
        for (int n = 0; n < 160 && Counter(f, "sniper.spots_given_up") == 0; n++)
        {
            f.Hud = TFSniperPlayTests.Kit();
            f.StepDrawn(TFSniperPlayTests.Me(Start), TFField.Ctf());
        }

        f.StepDrawn(TFSniperPlayTests.Me(Start) with { Flags = SelfFlags.None }, TFField.Ctf());
        f.Hud = TFSniperPlayTests.Kit();
        f.StepDrawn(TFSniperPlayTests.Me(Start), TFField.Ctf());
        Assert.True(Counter(f, "sniper.spots_given_up") == 1 && f.Decider.Doing.Goal.DistanceTo(first) > 1f,
                    $"given up {Counter(f, "sniper.spots_given_up")}, first {first}, next life {f.Decider.Doing.Goal}");
    }

    /// <summary>Decides standing at <see cref="TFSniperFixture.Start"/> (a stalled walk), as <paramref name="self"/> shapes the bot, until <paramref name="until"/> or 1,200 decides.</summary>
    private static void Stall(TFField f, Func<SelfState, SelfState> self, Func<bool> until, ObjectiveKnowledge? objectives = null)
    {
        for (int n = 0; n < 1200 && !until(); n++)
        {
            f.Hud = TFSniperPlayTests.Kit();
            f.StepDrawn(self(TFSniperPlayTests.Me(Start)), objectives ?? TFField.Ctf());
        }
    }

    /// <summary>
    /// A rank whose own first spot was given up on this level draws, in its next life, a spot no other rank's first draw owns
    /// (review r5-cls round 2, finding 2): slot 2, of two Snipers (slot 9 the other), not the next index, which is slot 9's first.
    /// </summary>
    [Fact]
    public void ARankWhoseSpotWasGivenUpDrawsNoOtherRanksFirstSpot()
    {
        TFField other = Field(mates: [2]);
        other.Memory.Apply(AiEvent.ScoreboardRow(other.Bot, new Tick(1), new ActorId(2, 1), 0, 0, 0, TFField.Red, (int)TFClass.Sniper));
        other.Hud = TFSniperPlayTests.Kit();
        other.StepDrawn(TFSniperPlayTests.Me(Start), TFField.Ctf());
        TFField f = Field(mates: [9]);
        f.Memory.Apply(AiEvent.ScoreboardRow(f.Bot, new Tick(1), new ActorId(9, 1), 0, 0, 0, TFField.Red, (int)TFClass.Sniper));
        f.Hud = TFSniperPlayTests.Kit();
        f.StepDrawn(TFSniperPlayTests.Me(Start), TFField.Ctf());
        AiVector mine = f.Decider.Doing.Goal;
        Stall(f, x => x, () => Counter(f, "sniper.spots_given_up") > 0);
        f.StepDrawn(TFSniperPlayTests.Me(Start) with { Flags = SelfFlags.None }, TFField.Ctf());
        f.Hud = TFSniperPlayTests.Kit();
        f.StepDrawn(TFSniperPlayTests.Me(Start), TFField.Ctf());
        AiVector next = f.Decider.Doing.Goal, theirs = other.Decider.Doing.Goal;
        Assert.True(next.DistanceTo(mine) > 1f && next.DistanceTo(theirs) > 1f, $"given up {mine}, the other rank's {theirs}, next life {next}");
    }

    /// <summary>
    /// Rank 0 of two, a band of four and the coin 0: its own spot 0 given up, it draws 2, not 1 (the next index, rank 1's first spot).
    /// </summary>
    [Fact]
    public void AGivenUpRanksDrawSkipsTheOtherRanksFirstSpot()
        => Assert.Equal(2, TFSniperClass.FirstDrawPastGivenUp(4, 6, 0, 0, 2, 0, i => i == 0, _ => false, _ => false));

    /// <summary>A rank whose own spot stands draws as ever (-1: the caller's usual draw).</summary>
    [Fact]
    public void ARankWhoseOwnSpotStandsDrawsAsEver()
        => Assert.Equal(-1, TFSniperClass.FirstDrawPastGivenUp(4, 6, 0, 0, 2, 0, _ => false, _ => false, _ => false));

    /// <summary>The other ranks' first spots: of two Snipers, a band of four and the coin 1, rank 0's other is rank 1's, 2.</summary>
    [Fact]
    public void TheOtherRanksFirstSpotsAreTheirs()
        => Assert.Equal(new[] { 2 }, TFSniperClass.OthersFirstSpots(4, 6, 0, 2, 1));

    /// <summary>A walk stalled while the bot is frozen (a round's start) gives nothing up: the round holds it, not the way.</summary>
    [Fact]
    public void AFrozenWalkGivesNothingUp()
    {
        TFField f = Field();
        int n = 0;
        Stall(f, x => x with { Flags = SelfFlags.Alive | SelfFlags.Frozen }, () => ++n > 160);
        Assert.Equal(0L, Counter(f, "sniper.spots_given_up"));
    }

    /// <summary>A walk stalled while the HUD shows a setup (the gates shut) gives nothing up.</summary>
    [Fact]
    public void AWalkStalledInASetupGivesNothingUp()
    {
        TFField f = Field();
        var setup = new ObjectiveKnowledge([.. TFField.Ctf().All.Select(o => o with { Setup = true })]);
        int n = 0;
        Stall(f, x => x, () => ++n > 160, setup);
        Assert.Equal(0L, Counter(f, "sniper.spots_given_up"));
    }

    /// <summary>
    /// Every spot given up, the level's memory starts again and the bot still has spots to walk to: a stalled bot gives up more
    /// spots than its list holds (six at most), where with none left it stopped at the list's length.
    /// </summary>
    [Fact]
    public void WithEverySpotGivenUpTheMemoryStartsAgain()
    {
        TFField f = Field();
        f.Hud = TFSniperPlayTests.Kit();
        f.StepDrawn(TFSniperPlayTests.Me(Start), TFField.Ctf());
        Stall(f, x => x, () => Counter(f, "sniper.spots_given_up") > TFSniperSpots.Kept);
        Assert.True(Counter(f, "sniper.spots_given_up") > TFSniperSpots.Kept, $"{Counter(f, "sniper.spots_given_up")} given up");
    }

    /// <summary>The Sniper's kit with the bot's lives meter at <paramref name="life"/> (<see cref="TFLifeMeters.Life"/>), or none.</summary>
    internal static TFHud KitAt(int? life)
    {
        TFHud kit = TFSniperPlayTests.Kit();
        return life is { } n ? new TFHud(kit.Kit, [.. kit.Meters, new TFMeter(TFLifeMeters.Life, n)], kit.Mates) : kit;
    }

    /// <summary>Three decides at <see cref="TFSniperFixture.Start"/> with the lives meter at <paramref name="before"/>, then one at <paramref name="to"/> with it at <paramref name="after"/>, alive throughout.</summary>
    private static TFField Decided(int? before, int? after, AiVector? to = null)
    {
        TFField f = Field();
        for (int n = 0; n < 3; n++)
        {
            f.Hud = KitAt(before);
            f.StepDrawn(TFSniperPlayTests.Me(Start), TFField.Ctf());
        }

        f.Hud = KitAt(after);
        f.StepDrawn(TFSniperPlayTests.Me(to ?? Start), TFField.Ctf());
        return f;
    }

    /// <summary>
    /// The game respawned the bot alive (its lives meter, the spawn hook's count, rose from 1 to 2: a round's restart): the decider
    /// ends the life as stock's bot restarts its behaviour at a spawn (review r5-cls round 2, finding 3).
    /// </summary>
    [Fact]
    public void ARespawnTheGameCountsEndsTheLife()
        => Assert.Equal(1L, Decided(1, 2).Decider.Respawns);

    /// <summary>The meter unchanged, a move into its team's spawn 1,436 u off in one decide (a teleport) is no respawn.</summary>
    [Fact]
    public void AMoveIntoTheSpawnWithoutARespawnIsNone()
        => Assert.Equal(0L, Decided(1, 1, TFField.RedSpawn).Decider.Respawns);

    /// <summary>A HUD that had no lives meter before reads no respawn when one appears.</summary>
    [Fact]
    public void ALivesMeterThatWasNotThereBeforeIsNoRespawn()
        => Assert.Equal(0L, Decided(null, 2).Decider.Respawns);

    /// <summary>The respawn restarts the Sniper's watch: its spots are searched again, where a decide with the same lives searches nothing new.</summary>
    [Fact]
    public void ARespawnTheGameCountsSearchesTheSniperSpotsAgain()
        => Assert.Equal((2L, 1L), (Counter(Decided(1, 2), "sniper.spot_searches"), Counter(Decided(1, 1), "sniper.spot_searches")));

    /// <summary>The decider's respawns are on the counters' route (<c>life.respawns</c>), so a live run shows them.</summary>
    [Fact]
    public void TheRespawnsAreCounted()
        => Assert.Equal(1L, Counter(Decided(1, 2), "life.respawns"));

    /// <summary>The lives meter reads the spawn hook's count for the bot: spawned twice, 2.</summary>
    [Fact]
    public void TheLivesMeterReadsTheSpawnsCounted()
    {
        var lives = new TFPlayerLives();
        var bot = new SourceSharp.Abi.EntityHandle(0x0001_0003u);
        lives.OnSpawned(bot, 0f);
        lives.OnSpawned(bot, 1f);
        var into = new List<TFMeter>();
        new TFLifeMeters(lives).Read(bot, TFClass.Sniper, into);
        Assert.Equal(new TFMeter(TFLifeMeters.Life, 2f), Assert.Single(into));
    }

    /// <summary>
    /// A ledge only a drop leaves (one joined-up part with the floor, no way up) is no spot from the floor; the control: from the
    /// ledge itself, its cells are spots.
    /// </summary>
    [Fact]
    public void ALedgeOnlyADropLeavesIsNoSpotFromTheFloor()
    {
        NavGraph g = FloorWithDropLedge();
        var fromFloor = TFSniperSpots.Find(g, null, null, Mid, TFField.RedSpawn, attack: true, from: Start);
        var fromLedge = TFSniperSpots.Find(g, null, null, Mid, TFField.RedSpawn, attack: true, from: new AiVector(1000f, 640f, 128f));
        Assert.NotEmpty(fromFloor);
        Assert.All(fromFloor, s => Assert.True(s.At.Y < 512f, $"spot {s.At}"));
        Assert.Contains(fromLedge, s => s.At.Y > 512f);
    }
    /// <summary>
    /// A walk on which the bot moves (back and forth, 100 u a decide: a route round first leads away) but never comes nearer is
    /// not given up at 8 s, as a stall is; it is at 30 s.
    /// </summary>
    [Fact]
    public void AWalkThatMovesButComesNoNearerIsGivenUpAtThirtySeconds()
    {
        TFField f = Field();
        f.Hud = TFSniperPlayTests.Kit();
        f.StepDrawn(TFSniperPlayTests.Me(Start), TFField.Ctf());
        AiVector first = f.Decider.Doing.Goal;
        int changed = -1;
        for (int n = 1; n < 400 && changed < 0; n++)
        {
            f.Hud = TFSniperPlayTests.Kit();
            f.StepDrawn(TFSniperPlayTests.Me(Start + new AiVector(0f, n % 2 == 0 ? 0f : 100f, 0f)), TFField.Ctf());
            if (f.Decider.Doing.Goal != first)
                changed = n;
        }

        Assert.InRange(changed * DecideSchedule.Period * 0.015f, 29.9f, 31f);
    }

    /// <summary>
    /// Three seconds of a stalled walk, ten of a fight (another branch has the bot), then the walk again: the fight's time is no
    /// stall, so the spot is not given up on the walk's return (its clocks start again).
    /// </summary>
    [Fact]
    public void AFightBetweenIsNoPartOfTheWalksStall()
    {
        TFField f = Field();
        int Decides(float seconds) => (int)(seconds / (DecideSchedule.Period * 0.015f));
        for (int n = 0; n < Decides(3f); n++)
        {
            f.Hud = TFSniperPlayTests.Kit();
            f.StepDrawn(TFSniperPlayTests.Me(Start), TFField.Ctf());
        }

        var soldier = TFSniperPlayTests.Drawn(A, Start + new AiVector(1600f, 0f, 0f), TFClass.Soldier);
        int walkedInFight = 0;
        for (int n = 0; n < Decides(10f); n++)
        {
            f.Hud = TFSniperPlayTests.Kit();
            f.StepDrawn(TFSniperPlayTests.Me(Start), TFField.Ctf(), soldier);
            walkedInFight += f.Decider.Doing.Verdict == "to a sniper spot" ? 1 : 0;
        }

        for (int n = 0; n < Decides(2f); n++)
        {
            f.Hud = TFSniperPlayTests.Kit();
            f.StepDrawn(TFSniperPlayTests.Me(Start), TFField.Ctf());
        }

        Assert.Equal((0, 0L), (walkedInFight, Counter(f, "sniper.spots_given_up")));
    }
}
