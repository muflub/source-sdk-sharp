using Xunit;

namespace SourceSharp.Ai.Tests.Memory;

/// <summary>
/// What the memory makes of its own hit's place (lane r3hit, step 3): an enemy out of sight is there, sure, as a sound
/// would place him and nearer; a hit nobody was seen to take is a place to look into and fire at; a building's hit is
/// kept for the step's readers. Nothing of it with no place (the control arm's hits, ai_bot_hit_use 0).
/// </summary>
public sealed class HitPlacementTests
{
    private static readonly ActorId Bot = new(1, 1);
    private static readonly ActorId Them = new(2, 0x4000_0001);
    private static readonly AiVector Lost = new(500, 0, 0), Shown = new(700, 120, 0);

    private static BotMemory Memory()
    {
        var map = new MapKnowledge("t", [], [], new WeaponKnowledge([]));
        return new BotMemory(Bot, 8, new MemoryParams(5f, 120f), new MemoryWorld(map, null, 0.015f, id => id.ToString()), new HabitStore());
    }

    private static PerceivedView View(int tick, bool sees)
    {
        var v = new PerceivedView(4);
        v.Reset(Bot, new Tick(tick), new SelfState(default, default, default, 100, 0, 3, 10, 50, SelfFlags.Alive));
        if (sees)
            v.AddSighted(new ActorFacts(Them, Lost, default, 3, ActorActivity.None, 1f));
        return v;
    }

    /// <summary>Seen at <see cref="Lost"/> from tick 1, lost there at tick 20.</summary>
    private static BotMemory SeenThenLost()
    {
        BotMemory m = Memory();
        m.Step(new Tick(1), View(1, true), [AiEvent.SightGained(Bot, new Tick(1), Them, Lost, default, 1f)]);
        m.Step(new Tick(20), View(20, false), [AiEvent.SightLost(Bot, new Tick(20), Them, Lost, default)]);
        return m;
    }

    private static AiEvent Hit(int tick, HitCues cues, ActorId? who = null, AiVector? at = null)
        => AiEvent.HitSeen(Bot, new Tick(tick), who ?? Them, at ?? Shown, 25f, cues);

    [Fact]
    public void AnEnemyOutOfSightIsPlacedWhereTheHitShowedHim()
    {
        BotMemory m = SeenThenLost();
        m.Step(new Tick(1000), View(1000, false), []);
        Assert.True(m.Board.Of(Them, make: false)!.Confidence < 0.5f, "the control: fifteen seconds on, the bot is unsure of him");
        m.Step(new Tick(1006), View(1006, false), [Hit(1006, HitCues.Number | HitCues.Placed)]);
        KnownActor a = m.Board.Of(Them, make: false)!;
        Assert.Equal((Shown, new Tick(1006)), (a.BelievedAt(null), a.LastPerceivedTick));
        Assert.True(a.Confidence > 0.95f, $"sure of him again: {a.Confidence}");
    }

    /// <summary>An enemy the bot never saw nor heard (a Spy it met only cloaked or disguised) placed by a hit is sure there: a target.</summary>
    [Fact]
    public void AnEnemyNeverSeenPlacedByAHitIsSureThere()
    {
        BotMemory m = Memory();
        m.Step(new Tick(10), View(10, false), [Hit(10, HitCues.Bled | HitCues.Placed)]);
        KnownActor a = m.Board.Of(Them, make: false)!;
        Assert.Equal(Shown, a.BelievedAt(null));
        Assert.True(a.Confidence > 0.95f, $"sure of him: {a.Confidence}");
    }

    /// <summary>An enemy the kill feed said died, not seen since, placed by a hit: alive again to the bot.</summary>
    [Fact]
    public void AnEnemyDeadSinceLastSeenPlacedByAHitIsAlive()
    {
        BotMemory m = SeenThenLost();
        m.Step(new Tick(30), View(30, false), [AiEvent.KillFeed(Bot, new Tick(30), Them, ActorId.None)]);
        Assert.True(m.Board.Of(Them, make: false)!.Dead, "the control: the feed said he died");
        m.Step(new Tick(4000), View(4000, false), [Hit(4000, HitCues.Number | HitCues.Placed)]);
        Assert.False(m.Board.Of(Them, make: false)!.Dead);
    }

    [Fact]
    public void AnEnemyInSightIsNotPlacedByAHit()
    {
        BotMemory m = Memory();
        m.Step(new Tick(1), View(1, true), [AiEvent.SightGained(Bot, new Tick(1), Them, Lost, default, 1f), Hit(1, HitCues.Number | HitCues.Placed)]);
        Assert.Equal(new Tick(0), m.Board.Of(Them, make: false)!.LastHitTick);
    }

    [Fact]
    public void AHitWithNoPlaceDoesNotPlace()
    {
        BotMemory m = SeenThenLost();
        m.Step(new Tick(40), View(40, false), [Hit(40, HitCues.Number)]);
        KnownActor a = m.Board.Of(Them, make: false)!;
        Assert.Equal((Lost, new Tick(0)), (a.BelievedAt(null), a.LastHitTick));
    }

    [Fact]
    public void AHitNobodySawIsAPlaceToLookInto()
    {
        BotMemory m = Memory();
        m.Step(new Tick(10), View(10, false), [Hit(10, HitCues.Ding | HitCues.Placed, ActorId.None)]);
        Assert.Equal((Shown, new Tick(10)), m.LastBlindHit);
        Assert.Contains(m.Board.Investigations.ToArray(), i => i.Position == Shown && i.Kind == SoundKind.Pain);
    }

    [Fact]
    public void AHitNobodySawWithNoPlaceIsNothing()
    {
        BotMemory m = Memory();
        m.Step(new Tick(10), View(10, false), [Hit(10, HitCues.Ding, ActorId.None, AiVector.Zero)]);
        Assert.Equal(new Tick(0), m.LastBlindHit.Tick);
        Assert.Empty(m.Board.Investigations.ToArray());
    }

    /// <summary>Lane r4hit's counters: a hit nobody was seen to take, placed, is counted, and its investigation is known for a hit's.</summary>
    [Fact]
    public void ABlindHitPlacedIsCountedAndItsPlaceKnownForAHits()
    {
        BotMemory m = Memory();
        m.Step(new Tick(10), View(10, false), [Hit(10, HitCues.Ding | HitCues.Placed, ActorId.None)]);
        Investigation sound = Assert.Single(m.Board.Investigations.ToArray());
        Assert.Equal((1, 0, true), (m.BlindHitsPlaced, m.BodiesPlacedByHit, m.FromBlindHit(in sound)));
    }

    /// <summary>A cry of pain heard from nobody known is a place to look into the same kind as a hit's, and no hit's.</summary>
    [Fact]
    public void APainHeardFromNobodyIsNoHitsPlace()
    {
        BotMemory m = Memory();
        m.Step(new Tick(10), View(10, false), [AiEvent.SoundHeard(Bot, new Tick(10), SoundKind.Pain, Shown, 1f, ActorId.None, -1)]);
        Investigation sound = Assert.Single(m.Board.Investigations.ToArray());
        Assert.Equal((SoundKind.Pain, 0, false), (sound.Kind, m.BlindHitsPlaced, m.FromBlindHit(in sound)));
    }

    /// <summary>An enemy out of sight placed by a hit on his body is counted; one in sight is not placed, and not counted.</summary>
    [Fact]
    public void ABodyPlacedByAHitIsCountedAndOneInSightIsNot()
    {
        BotMemory seen = Memory();
        seen.Step(new Tick(1), View(1, true), [AiEvent.SightGained(Bot, new Tick(1), Them, Lost, default, 1f), Hit(1, HitCues.Number | HitCues.Placed)]);
        BotMemory lost = SeenThenLost();
        lost.Step(new Tick(40), View(40, false), [Hit(40, HitCues.Number | HitCues.Placed)]);
        Assert.Equal((0, 1, 0), (seen.BodiesPlacedByHit, lost.BodiesPlacedByHit, lost.BlindHitsPlaced));
    }

    [Fact]
    public void ABuildingsHitIsKeptForItsStepOnly()
    {
        BotMemory m = Memory();
        AiEvent sentry = AiEvent.HitSeen(Bot, new Tick(10), ActorId.None, Shown, 25f, HitCues.Number | HitCues.Placed | HitCues.Building, 77, new AiVector(20, 3, 2));
        m.Step(new Tick(10), View(10, false), [sentry]);
        Assert.Equal(new BotMemory.ThingHit(77, 20, 3, 2, Shown, new Tick(10)), Assert.Single(m.ThingHits));
        m.Step(new Tick(16), View(16, false), []);
        Assert.Empty(m.ThingHits);
    }

    [Fact]
    public void AHitsPlaceIsBelievedForAHeardSoundsWhile()
    {
        BotMemory m = SeenThenLost();
        // Long after the sight's while (2.5 s from tick 20): only the hit tells where he is.
        m.Step(new Tick(1000), View(1000, false), [Hit(1000, HitCues.Number | HitCues.Placed)]);
        KnownActor a = m.Board.Of(Them, make: false)!;
        int within = 1000 + (int)(PrefireBelief.HitSeconds / 0.015f) - 1, past = 1000 + (int)(PrefireBelief.HitSeconds / 0.015f) + 2;
        Assert.True(PrefireBelief.Of(a, new Tick(within), 0.015f, null, null, out AiVector at, out _, out _, out _));
        Assert.Equal(Shown, at);
        Assert.False(PrefireBelief.Of(a, new Tick(past), 0.015f, null, null, out _, out _, out _, out _));
    }
}
