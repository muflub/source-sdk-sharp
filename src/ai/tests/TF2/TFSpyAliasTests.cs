using SourceSharp.Abi;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The Spy's round 2 leftovers on the alias (round2.md §5 "Spy"; round 1's hand-back and review 2, G7): a sighted disguise
/// is the row of the name it shows, as a real teammate is; a re-dress in plain sight keeps the suspicion mark; two Spies
/// who borrow one name get a drawn row each.
/// </summary>
public sealed class TFSpyAliasTests
{
    private const int Red = (int)TFTeam.Red, Blue = (int)TFTeam.Blue;
    private static readonly AiVector Mid = new(2048f, 256f, 0f);

    /// <summary>Bob, the RED teammate in slot 6 whose name the Spies borrow.</summary>
    private static readonly ActorId Bob = new(6, 3);

    /// <summary>A body drawn as a RED Medic named Bob under <paramref name="id"/> at <paramref name="at"/>.</summary>
    private static ActorFacts AsBob(ActorId id, AiVector at)
        => new(id, at, AiVector.Zero, TFField.Shotgun, ActorActivity.None, 1f, Red, (int)TFClass.Medic, NameSlot: 6);

    /// <summary>A RED bot that has Bob's scoreboard row (RED, a Medic, 4 frags) and has seen him at the start.</summary>
    private static TFField KnowingBob()
    {
        var f = new TFField();
        f.Memory.Apply(AiEvent.ScoreboardRow(f.Bot, new Tick(1), Bob, 4, 1, 2, Red, (int)TFClass.Medic));
        ActorFacts bob = AsBob(Bob, Mid + new AiVector(-600f, 0f, 0f));
        f.StepHearing(TFField.Self(Mid), TFField.Ctf(), [AiEvent.SightGained(f.Bot, new Tick(f.Tick + 1), Bob, bob.Origin, default, 1f)], bob);
        f.StepHearing(TFField.Self(Mid), TFField.Ctf(), [AiEvent.SightLost(f.Bot, new Tick(f.Tick + 1), Bob, bob.Origin, default)]);
        return f;
    }

    private static void Gain(TFField f, params ActorFacts[] drawn)
        => f.StepHearing(TFField.Self(Mid), TFField.Ctf(), [.. drawn.Select(d => AiEvent.SightGained(f.Bot, new Tick(f.Tick + 1), d.Id, d.Origin, default, 1f))], drawn);

    /// <summary>
    /// The round 1 hand-back's open leak (<c>f.Id != Board.Actor(f.Id.Slot).Id</c> told an alias apart): a disguise seen under
    /// Bob's name after Bob is the row the board answers for Bob's slot, with Bob's scoreboard row (team, class, frags), as
    /// the real Bob's is when he is the one seen. The control: the real Bob seen again is his slot's row once more.
    /// </summary>
    [Fact]
    public void ASightedDisguiseIsTheRowOfTheNameItShows()
    {
        TFField f = KnowingBob();
        Assert.Equal(Bob, f.Memory.Board.Actor(6).Id);
        ActorFacts spy = AsBob(ActorId.Alias(6, 1), Mid + new AiVector(300f, 0f, 0f));
        Gain(f, spy);
        KnownActor shown = f.Memory.Board.Actor(6);
        Assert.Equal(spy.Id, shown.Id);
        Assert.Equal((Red, (int)TFClass.Medic, 4), (shown.BoardTeam, shown.BoardClass, shown.Frags));

        f.StepHearing(TFField.Self(Mid), TFField.Ctf(), [AiEvent.SightLost(f.Bot, new Tick(f.Tick + 1), spy.Id, spy.Origin, default)]);
        Assert.Equal(spy.Id, f.Memory.Board.Actor(6).Id);   // out of sight, Bob is still where the bot last saw "Bob"
        Gain(f, AsBob(Bob, Mid + new AiVector(-600f, 0f, 0f)));
        Assert.Equal(Bob, f.Memory.Board.Actor(6).Id);
    }

    /// <summary>
    /// Review r3-spy finding 1: a disguise that borrows the viewing bot's own name is never its slot's row, so the loops that
    /// skip the bot by its id (the role deal, the rally, the points, the Medic's patients) count no second self. The
    /// control: the same disguise in another bot's name is that name's row.
    /// </summary>
    [Fact]
    public void ADisguiseInTheBotsOwnNameIsNoRowOfItsSlot()
    {
        var f = new TFField();
        int own = f.Bot.Slot;
        ActorFacts spy = AsBob(ActorId.Alias(own, 1), Mid + new AiVector(300f, 0f, 0f)) with { NameSlot = own };
        Gain(f, spy);
        Assert.NotEqual(spy.Id, f.Memory.Board.Actor(own).Id);
        Assert.False(f.Memory.Board.Actor(own).Known);

        TFField other = KnowingBob();
        ActorFacts bob = AsBob(ActorId.Alias(6, 1), Mid + new AiVector(300f, 0f, 0f));
        Gain(other, bob);
        Assert.Equal(bob.Id, other.Memory.Board.Actor(6).Id);
    }

    /// <summary>
    /// A player who sees his own name over another body knows it for a Spy (the research's first cue, "name is own slot:
    /// certain"): that disguise is unmasked on sight and is the bot's target. The control: in another bot's name, no cue,
    /// no target.
    /// </summary>
    [Fact]
    public void ASpyWearingTheBotsOwnNameIsAnEnemyAtOnce()
    {
        var f = new TFField();
        int own = f.Bot.Slot;
        ActorFacts spy = AsBob(ActorId.Alias(own, 1), Mid + new AiVector(300f, 0f, 0f)) with { NameSlot = own };
        Gain(f, spy);
        f.StepDrawn(TFField.Self(Mid), TFField.Ctf(), spy);
        Assert.True(f.Memory.Board.Of(spy.Id, make: false)!.Unmasked(new Tick(f.Tick), 0.015f));
        Assert.Equal(spy.Id, f.Decider.Doing.Target);

        TFField other = KnowingBob();
        ActorFacts bob = AsBob(ActorId.Alias(6, 1), Mid + new AiVector(300f, 0f, 0f));
        Gain(other, bob);
        other.StepDrawn(TFField.Self(Mid), TFField.Ctf(), bob);
        Assert.Equal(ActorId.None, other.Decider.Doing.Target);
    }

    /// <summary>
    /// Review r3-spy finding 5: the kill feed names the real Bob dead, and the "Bob" the bot remembers out of sight (a Spy it
    /// saw under his name) is the board's row of his slot: it reads dead too. The control: that disguise in sight at the
    /// kill is what the bot sees, alive.
    /// </summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ANamesDeathReachesTheDisguiseRememberedUnderIt(bool inSight, bool dead)
    {
        TFField f = KnowingBob();
        ActorFacts spy = AsBob(ActorId.Alias(6, 1), Mid + new AiVector(300f, 0f, 0f));
        Gain(f, spy);
        if (!inSight)
            f.StepHearing(TFField.Self(Mid), TFField.Ctf(), [AiEvent.SightLost(f.Bot, new Tick(f.Tick + 1), spy.Id, spy.Origin, default)]);
        Assert.Equal(spy.Id, f.Memory.Board.Actor(6).Id);
        f.Memory.Apply(AiEvent.KillFeed(f.Bot, new Tick(f.Tick + 1), Bob, new ActorId(9, 1)));
        Assert.Equal(dead, f.Memory.Board.Of(spy.Id, make: false)!.Dead);
    }

    /// <summary>
    /// The phantom (review r3-spy-2 finding 5, r3-spy-3 finding 5): the bot watched "Bob" (a Spy) die, told under his alias;
    /// the drawn row goes, and Bob's slot answers the real Bob again, alive, as the player who saw a Spy's body fall knows.
    /// The control: with no such tell the remembered "Bob" is the disguise still.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADisguiseSeenToDieDropsItsDrawnRow(bool toldDead)
    {
        TFField f = KnowingBob();
        ActorFacts spy = AsBob(ActorId.Alias(6, 1), Mid + new AiVector(300f, 0f, 0f));
        Gain(f, spy);
        var tick = new Tick(f.Tick + 1);
        f.StepHearing(TFField.Self(Mid), TFField.Ctf(), toldDead
            ? [AiEvent.KillFeed(f.Bot, tick, spy.Id, ActorId.None)]
            : [AiEvent.SightLost(f.Bot, tick, spy.Id, spy.Origin, default)]);
        KnownActor bob = f.Memory.Board.Actor(6);
        Assert.Equal(toldDead ? Bob : spy.Id, bob.Id);
        Assert.False(bob.Dead);
        Assert.Equal(toldDead, f.Memory.Board.Of(spy.Id, make: false) is null);
    }

    /// <summary>The name goes to BLU: the disguise remembered under it out of sight goes with it; the control: the disguise in sight stays as drawn.</summary>
    [Theory]
    [InlineData(false, Blue)]
    [InlineData(true, Red)]
    public void ANamesTeamChangeReachesTheDisguiseRememberedUnderIt(bool inSight, int team)
    {
        TFField f = KnowingBob();
        ActorFacts spy = AsBob(ActorId.Alias(6, 1), Mid + new AiVector(300f, 0f, 0f));
        Gain(f, spy);
        if (!inSight)
            f.StepHearing(TFField.Self(Mid), TFField.Ctf(), [AiEvent.SightLost(f.Bot, new Tick(f.Tick + 1), spy.Id, spy.Origin, default)]);
        f.Memory.Apply(AiEvent.ActorTeam(f.Bot, new Tick(f.Tick + 1), Bob, Blue, Red));
        Assert.Equal(team, f.Memory.Board.Of(spy.Id, make: false)!.Team);
    }

    /// <summary>
    /// Both in sight at once, the real Bob is his slot's row (two bodies under one name is a thing a player sees); the
    /// control: the real Bob out of sight, the disguise seen after him is.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BothInSightTheRealPlayerIsTheRowOfHisName(bool realInSight)
    {
        TFField f = KnowingBob();
        ActorFacts spy = AsBob(ActorId.Alias(6, 1), Mid + new AiVector(300f, 0f, 0f)), bob = AsBob(Bob, Mid + new AiVector(-600f, 0f, 0f));
        if (realInSight)
        {
            // Bob first, then the disguise while Bob is still in sight: the disguise is the later seen.
            Gain(f, bob);
            f.StepHearing(TFField.Self(Mid), TFField.Ctf(), [AiEvent.SightGained(f.Bot, new Tick(f.Tick + 1), spy.Id, spy.Origin, default, 1f)], bob, spy);
        }
        else
        {
            Gain(f, spy);
        }

        Assert.Equal(realInSight ? Bob : spy.Id, f.Memory.Board.Actor(6).Id);
    }

    /// <summary>A scoreboard row of the name read after the disguise was met reaches the disguise's row too (the name's); the control: before it, the old frags.</summary>
    [Fact]
    public void TheNamesScoreboardRowReachesTheBodyDrawnUnderIt()
    {
        TFField f = KnowingBob();
        ActorFacts spy = AsBob(ActorId.Alias(6, 1), Mid + new AiVector(300f, 0f, 0f));
        Gain(f, spy);
        KnownActor row = f.Memory.Board.Of(spy.Id, make: false)!;
        Assert.Equal(4, row.Frags);
        f.Memory.Apply(AiEvent.ScoreboardRow(f.Bot, new Tick(f.Tick + 1), Bob, 9, 2, 1, Red, (int)TFClass.Medic));
        Assert.Equal((9, 2, 1), (row.Frags, row.Deaths, row.Rank));
    }

    /// <summary>
    /// Review 2, G7 (stock's RealizeSpy on TF_COND_DISGUISING in sight, tf_bot_vision.cpp:419-423): a marked disguise that
    /// re-dresses in plain sight is still known, and still the target. The control: the same re-dress out of sight (the new
    /// drawing gained with no disguising seen) is a stranger, as stock forgets a hidden Spy who changes (:50-57).
    /// </summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ARedressInPlainSightKeepsTheMark(bool watched, bool unmasked)
    {
        TFField f = KnowingBob();
        ActorFacts first = AsBob(ActorId.Alias(6, 1), Mid + new AiVector(300f, 0f, 0f));
        Gain(f, first);
        f.StepHearing(TFField.Self(Mid), TFField.Ctf(), [AiEvent.Bumped(f.Bot, new Tick(f.Tick + 1), first.Id, first.Origin)], first);
        Assert.Equal(first.Id, f.Decider.Doing.Target);

        ActorFacts second = AsBob(ActorId.Alias(6, 2), first.Origin) with { Class = (int)TFClass.Engineer };
        var tick = new Tick(f.Tick + 1);
        AiEvent[] change = watched
            ? [AiEvent.SightLost(f.Bot, tick, first.Id, first.Origin, default), AiEvent.SightGained(f.Bot, tick, second.Id, second.Origin, default, 1f),
               AiEvent.SeenDisguising(f.Bot, tick, second.Id, second.Origin)]
            : [AiEvent.SightLost(f.Bot, tick, first.Id, first.Origin, default), AiEvent.SightGained(f.Bot, tick, second.Id, second.Origin, default, 1f)];
        f.StepHearing(TFField.Self(Mid), TFField.Ctf(), change, second);
        f.StepDrawn(TFField.Self(Mid), TFField.Ctf(), second);
        Assert.Equal(unmasked, f.Memory.Board.Of(second.Id, make: false)!.Unmasked(new Tick(f.Tick), 0.015f));
        Assert.Equal(unmasked ? second.Id : ActorId.None, f.Decider.Doing.Target);
    }

    /// <summary>
    /// SeenDisguising reaches a live counter (review r3-spy-2: none showed it fire in a game): a bot told it counts one in
    /// shared.seen_disguising. The control: a bot told none has no such counter.
    /// </summary>
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void ASeenDisguisingIsCounted(bool told, long count)
    {
        TFField f = KnowingBob();
        ActorFacts spy = AsBob(ActorId.Alias(6, 1), Mid + new AiVector(300f, 0f, 0f));
        var tick = new Tick(f.Tick + 1);
        f.StepHearing(TFField.Self(Mid), TFField.Ctf(), told
            ? [AiEvent.SightGained(f.Bot, tick, spy.Id, spy.Origin, default, 1f), AiEvent.SeenDisguising(f.Bot, tick, spy.Id, spy.Origin)]
            : [AiEvent.SightGained(f.Bot, tick, spy.Id, spy.Origin, default, 1f)], spy);
        Assert.Equal(count, f.Decider.ClassCounters().Where(c => c.Key == "shared.seen_disguising").Sum(c => c.Value));
    }

    /// <summary>
    /// The second after the bot's own team change every drawing changes at once, so a turn into a drawn teammate then is no
    /// disguise seen put on; the control: the same cue two seconds after it marks the body.
    /// </summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(2, true)]
    public void ADrawingChangedByTheBotsOwnTeamChangeIsNoDisguiseSeen(int secondsAfter, bool unmasked)
    {
        TFField f = KnowingBob();
        // The bot goes to BLU: Bob's name is now an enemy's, and a disguise drawn BLU is a teammate to it. The game's order:
        // the decide that first draws the bot BLU carries the events of the ticks before it (review r3-spy finding 6).
        if (secondsAfter > 0)
        {
            f.StepDrawn(TFField.Self(Mid, team: Blue), TFField.Ctf());
            for (int n = 0; n < secondsAfter * 1f / (DecideSchedule.Period * 0.015f); n++)
                f.StepDrawn(TFField.Self(Mid, team: Blue), TFField.Ctf());
        }

        ActorFacts spy = AsBob(ActorId.Alias(6, 1), Mid + new AiVector(300f, 0f, 0f)) with { Team = Blue };
        var tick = new Tick(f.Tick + 1);
        f.StepHearing(TFField.Self(Mid, team: Blue), TFField.Ctf(),
                      [AiEvent.SightGained(f.Bot, tick, spy.Id, spy.Origin, default, 1f), AiEvent.SeenDisguising(f.Bot, tick, spy.Id, spy.Origin)], spy);
        Assert.Equal(unmasked, f.Memory.Board.Of(spy.Id, make: false)!.Unmasked(new Tick(f.Tick), 0.015f));
    }

    /// <summary>
    /// Review 2, G7: two Spies who borrow one name are two bodies in sight, each with a row of its own. One bumped stays marked
    /// and the target over every decide while both are in sight; the other, unmarked, never is (with one row a slot the row
    /// was made again each time the other was named, and the mark was gone by the decide).
    /// </summary>
    [Fact]
    public void TwoSpiesInOneNameGetARowEach()
    {
        TFField f = KnowingBob();
        ActorFacts one = AsBob(ActorId.Alias(6, 1), Mid + new AiVector(300f, 0f, 0f)), two = AsBob(ActorId.Alias(6, 2), Mid + new AiVector(300f, 400f, 0f));
        Gain(f, one, two);
        f.StepHearing(TFField.Self(Mid), TFField.Ctf(), [AiEvent.Bumped(f.Bot, new Tick(f.Tick + 1), one.Id, one.Origin)], one, two);
        for (int n = 0; n < 5; n++)
        {
            f.StepDrawn(TFField.Self(Mid), TFField.Ctf(), one, two);
            Assert.Equal(one.Id, f.Decider.Doing.Target);
        }

        Assert.NotSame(f.Memory.Board.Of(one.Id, make: false), f.Memory.Board.Of(two.Id, make: false));
        Assert.False(f.Memory.Board.Of(two.Id, make: false)!.Unmasked(new Tick(f.Tick), 0.015f));
    }
}
