using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// What a TF2 bot does with what its own hits showed (lane r3hit, step 3) on the synthetic field (<see cref="TFField"/>):
/// a Soldier puts another rocket where a hit nobody was seen to take landed, once a hit, while the hits keep coming; one
/// shown out of sight by a hit is fired at there; an enemy sentry a hit's number showed is remembered as one seen.
/// </summary>
public sealed class TFHitUseTests
{
    private static readonly ActorId Enemy = new(5, 0x4000_0001);
    private static readonly AiVector Mid = new(1024f, 256f, 0f);
    private static readonly AiVector Blind = Mid + new AiVector(640f, 64f, 0f);

    private static TFField Sure() => new(slot: 2, tune: p => p with { PrefireChance = 0f, PrefireThrift = 1f });

    private static AiEvent BlindHit(TFField f, AiVector at, int ago = 0)
        => AiEvent.HitSeen(f.Bot, new Tick(f.Tick + 1 - ago), ActorId.None, at, 0f, HitCues.Ding | HitCues.Placed);

    private static AiEvent[] Answer(TFField f)
    {
        DoingRecord d = f.Decider.Doing;
        return d.LineAsk > 0 ? [AiEvent.LineAnswer(f.Bot, new Tick(f.Tick + 1), d.LineAt, d.LineAsk, true)] : [];
    }

    private static bool Prefired(IntentCommand i) => i.Action.Kind == ActionKind.Fire && i.Look.Kind == LookKind.CornerCheck;

    /// <summary>Decides answering each line clear, with <paramref name="more"/>'s events on the k-th; the intents.</summary>
    private static List<IntentCommand> Run(TFField f, int decides, Func<int, AiEvent[]> more)
    {
        var intents = new List<IntentCommand>();
        for (int k = 0; k < decides; k++)
            intents.Add(f.StepHearing(TFField.Self(Mid), null, [.. Answer(f), .. more(k)]));
        return intents;
    }

    [Fact]
    public void AHitNobodySawDrawsARocketAtItsPlace()
    {
        TFField f = Sure();
        List<IntentCommand> intents = Run(f, 4, k => k == 0 ? [BlindHit(f, Blind)] : []);
        IntentCommand fire = intents.Find(Prefired);
        Assert.True(Prefired(fire), $"branch {f.Decider.Doing.Branch}, prefire '{f.Decider.Doing.Prefire}'");
        Assert.True(new AiVector(fire.Look.Point.X, fire.Look.Point.Y, 0f).DistanceTo(Blind) < 1f, $"at {fire.Look.Point}");
        Assert.Equal((ActorId.None, 1, 1), (fire.Look.Actor, f.Decider.HitShotChances, f.Decider.HitShotAims));
    }

    [Fact]
    public void AHitShotIsOneChanceAHit()
    {
        TFField f = Sure();
        Run(f, 40, k => k == 0 ? [BlindHit(f, Blind)] : []);
        Assert.Equal(1, f.Decider.HitShotChances);
        Run(f, 40, k => k == 0 ? [BlindHit(f, Blind)] : []);
        Assert.Equal(2, f.Decider.HitShotChances);
    }

    [Fact]
    public void AHitPastItsWhileDrawsNoShot()
    {
        TFField f = Sure();
        Run(f, 40, _ => []);
        int ago = (int)(TFDecider.HitShotSeconds / 0.015f) + 1;
        Assert.True(f.Tick > ago, "the stimulus: a hit that happened in the game, before its while");
        Assert.DoesNotContain(Run(f, 10, k => k == 0 ? [BlindHit(f, Blind, ago)] : []), Prefired);
        Assert.Equal((0, 0), (f.Decider.HitShotChances, f.Decider.PrefireRefused[(int)TFPrefireRefusal.Old]));
    }

    /// <summary>No hit yet is no hit shot, though the game is young (the memory's "none" is tick 0, within a while of the start).</summary>
    [Fact]
    public void NoHitIsNoHitShot()
    {
        TFField f = Sure();
        for (int k = 0; k < 10; k++)
            f.StepHearing(TFField.Self(Mid), TFField.Ctf(), []);
        Assert.Equal(0, f.Decider.HitShotChances);
        Assert.Equal(0, f.Decider.PrefireRefused.ToArray().Sum());
    }

    [Fact]
    public void AnEnemyShownOutOfSightByAHitIsFiredAtThere()
    {
        var f = new TFField(slot: 2, tune: p => p with { PrefireChance = 1f, PrefireThrift = 1f });
        var them = new ActorFacts(Enemy, Mid + new AiVector(600f, 0f, 0f), AiVector.Zero, TFField.Launcher, ActorActivity.None, 1f, TFField.Blue, (int)TFClass.Soldier);
        f.StepHearing(TFField.Self(Mid), null, [AiEvent.SightGained(f.Bot, new Tick(f.Tick + 1), Enemy, them.Origin, AiVector.Zero, 1f)], them);
        // Lost from sight, and in the same while its hit showed him further round (a splash on him behind the crate).
        AiVector shown = Mid + new AiVector(600f, 192f, 0f);
        f.StepHearing(TFField.Self(Mid), null, [AiEvent.SightLost(f.Bot, new Tick(f.Tick + 1), Enemy, them.Origin, AiVector.Zero),
                                                AiEvent.HitSeen(f.Bot, new Tick(f.Tick + 2), Enemy, shown, 40f, HitCues.Number | HitCues.Placed)]);
        List<IntentCommand> intents = Run(f, 4, _ => []);
        IntentCommand fire = intents.Find(Prefired);
        Assert.True(Prefired(fire), $"prefire '{f.Decider.Doing.Prefire}'");
        Assert.True(new AiVector(fire.Look.Point.X, fire.Look.Point.Y, 0f).DistanceTo(new AiVector(shown.X, shown.Y, 0f)) < TFField.CellSize, $"at {fire.Look.Point}");
    }

    /// <summary>Seen <paramref name="east"/> of the bot, then lost from sight there: a belief the prefire draws at.</summary>
    private static void SeeThenLose(TFField f, float east)
    {
        var them = new ActorFacts(Enemy, Mid + new AiVector(east, 0f, 0f), AiVector.Zero, TFField.Launcher, ActorActivity.None, 1f, TFField.Blue, (int)TFClass.Soldier);
        f.StepHearing(TFField.Self(Mid), null, [AiEvent.SightGained(f.Bot, new Tick(f.Tick + 1), Enemy, them.Origin, AiVector.Zero, 1f)], them);
        f.StepHearing(TFField.Self(Mid), null, [AiEvent.SightLost(f.Bot, new Tick(f.Tick + 1), Enemy, them.Origin, AiVector.Zero)]);
    }

    /// <summary>A belief's draw that failed (its chance 0) spends the prefire's wait; a hit newer than the belief does not wait on it.</summary>
    [Fact]
    public void AFailedBeliefDrawDoesNotHoldTheHitShot()
    {
        TFField f = Sure();
        SeeThenLose(f, 600f);
        Assert.True(f.Decider.PrefireChances > 0, "the stimulus: the belief drew, and failed");
        Run(f, 4, k => k == 0 ? [BlindHit(f, Blind)] : []);
        Assert.Equal(1, f.Decider.HitShotAims);
    }

    /// <summary>A hit newer than the belief goes before it: the rocket goes where the hit was, not where the target was lost.</summary>
    [Fact]
    public void AHitNewerThanTheBeliefGoesFirst()
    {
        var f = new TFField(slot: 2, tune: p => p with { PrefireChance = 1f, PrefireThrift = 1f });
        var them = new ActorFacts(Enemy, Mid + new AiVector(600f, -128f, 0f), AiVector.Zero, TFField.Launcher, ActorActivity.None, 1f, TFField.Blue, (int)TFClass.Soldier);
        f.StepHearing(TFField.Self(Mid), null, [AiEvent.SightGained(f.Bot, new Tick(f.Tick + 1), Enemy, them.Origin, AiVector.Zero, 1f)], them);
        IntentCommand first = f.StepHearing(TFField.Self(Mid), null, [AiEvent.SightLost(f.Bot, new Tick(f.Tick + 1), Enemy, them.Origin, AiVector.Zero),
                                                                     BlindHit(f, Blind, ago: -1)]);
        List<IntentCommand> intents = [first, .. Run(f, 4, _ => [])];
        IntentCommand fire = intents.Find(Prefired);
        Assert.True(Prefired(fire), $"prefire '{f.Decider.Doing.Prefire}'");
        Assert.True(new AiVector(fire.Look.Point.X, fire.Look.Point.Y, 0f).DistanceTo(new AiVector(Blind.X, Blind.Y, 0f)) < 1f, $"at {fire.Look.Point}");
    }

    /// <summary>
    /// While the hits keep coming the bot keeps firing: its hit shot's rocket makes a new hit there, and the next rocket goes
    /// at the launcher's refire, not the prefire's two seconds after.
    /// </summary>
    [Fact]
    public void ItKeepsFiringWhileTheHitsKeepComing()
    {
        TFField f = Sure();
        int clip = 4, went = -1;
        for (int k = 0; k < 40 && f.Decider.HitShotRockets < 2; k++)
        {
            AiEvent[] events = k == 0 ? [BlindHit(f, Blind)] : [];
            // Its rocket lands half a second after it went, and hurts someone there again.
            if (went >= 0 && k == went + 4)
                events = [BlindHit(f, Blind)];
            IntentCommand i = f.StepHearing(TFField.Self(Mid, clip: clip), null, [.. Answer(f), .. events]);
            if (Prefired(i) && clip == 4 - f.Decider.HitShotRockets)
            {
                clip--;
                went = k;
            }
        }

        Assert.Equal(2, f.Decider.HitShotRockets);
    }

    /// <summary>
    /// After a hit shot's rocket the next waits the launcher's refire (0.8 s on this field's launcher), no more and no less:
    /// a hit at once draws nothing until the refire is past, then draws.
    /// </summary>
    [Fact]
    public void AHitInsideTheRefireWaitsForIt()
    {
        TFField f = Sure();
        int clip = 4, wentTick = -1;
        for (int k = 0; k < 40 && wentTick < 0; k++)
        {
            IntentCommand i = f.StepHearing(TFField.Self(Mid, clip: clip), null, [.. Answer(f), .. (k == 0 ? [BlindHit(f, Blind)] : Array.Empty<AiEvent>())]);
            if (f.Decider.HitShotRockets == 1)
                wentTick = f.Tick;
            else if (Prefired(i) && clip == 4)
                clip--;
        }

        Assert.True(wentTick > 0, "the stimulus: the first hit shot's rocket went");
        var chances = new List<(float After, int Chances)>();
        for (int k = 0; k < 16; k++)
        {
            f.StepHearing(TFField.Self(Mid, clip: clip), null, [.. Answer(f), .. (k == 0 ? [BlindHit(f, Blind)] : Array.Empty<AiEvent>())]);
            chances.Add(((f.Tick - wentTick) * 0.015f, f.Decider.HitShotChances));
        }

        Assert.All(chances.Where(c => c.After < 0.8f - 0.015f), c => Assert.Equal(1, c.Chances));
        Assert.Equal(2, chances.Last(c => c.After < 0.8f + 0.1f).Chances);
    }

    /// <summary>A hit whose line the game answers blocked is one chance, not one a decide while the hit is fresh: the next chance is the next hit's.</summary>
    [Fact]
    public void AHitWhoseLineIsBlockedIsOneChance()
    {
        TFField f = Sure();
        for (int k = 0; k < 15; k++)
        {
            DoingRecord d = f.Decider.Doing;
            AiEvent[] blocked = d.LineAsk > 0 ? [AiEvent.LineAnswer(f.Bot, new Tick(f.Tick + 1), d.LineAt, d.LineAsk, false)] : [];
            f.StepHearing(TFField.Self(Mid), null, [.. blocked, .. (k == 0 ? [BlindHit(f, Blind)] : Array.Empty<AiEvent>())]);
        }

        Assert.True(f.Decider.PrefireRefused[(int)TFPrefireRefusal.Blocked] > 0, "the stimulus: the line was answered blocked");
        Assert.Equal(1, f.Decider.HitShotChances);
    }

    /// <summary>
    /// The user's ruling of 2026-11-27 ("fire close even if taking a small amount of damage"): a hit 250 u off, inside the old
    /// 320 u near range and past the blast's reach of the bot, draws its rocket; one 100 u off, inside stock's 146 u for a
    /// rocket on the world, does not.
    /// </summary>
    [Fact]
    public void AHitShotGoesCloseButNotInsideStocksWorldBlastRange()
    {
        TFField near = Sure(), inside = Sure();
        Run(near, 4, k => k == 0 ? [BlindHit(near, Mid + new AiVector(250f, 0f, 0f))] : []);
        Run(inside, 4, k => k == 0 ? [BlindHit(inside, Mid + new AiVector(100f, 0f, 0f))] : []);
        Assert.Equal((1, 0), (near.Decider.HitShotAims, inside.Decider.HitShotAims));
        Assert.True(inside.Decider.PrefireRefused[(int)TFPrefireRefusal.Near] > 0, "the control: the near one was refused as near");
    }

    /// <summary>
    /// A hit's floor 140 u off is past stock's 146 u from the eye and past the 121 u radius from his feet, but he closes about
    /// 30 u over the flight (review r4-hit finding 1): at 98 health the shot would leave him about 49, so it is refused as
    /// near; at full health it goes.
    /// </summary>
    [Fact]
    public void AHitShotThatWouldBurstInsideTheRadiusAfterHisClosingIsRefusedUnderTheFloor()
    {
        TFField full = Sure(), low = Sure();
        AiVector floor = Mid + new AiVector(140f, 0f, 0f);
        for (int k = 0; k < 4; k++)
        {
            full.StepHearing(TFField.Self(Mid), null, [.. Answer(full), .. (k == 0 ? [BlindHit(full, floor)] : Array.Empty<AiEvent>())]);
            low.StepHearing(TFField.Self(Mid, health: 98), null, [.. Answer(low), .. (k == 0 ? [BlindHit(low, floor)] : Array.Empty<AiEvent>())]);
        }

        Assert.Equal((1, 0), (full.Decider.HitShotAims, low.Decider.HitShotAims));
        Assert.True(low.Decider.CloseRocketRefusals > 0, $"the control: the low one's was refused for its cost ({low.Decider.Doing.Branch}, {string.Join(",", low.Decider.PrefireRefused.ToArray())}, {low.Decider.HitShotChances})");
    }

    private static AiEvent SentryHit(TFField f, int team, TFThingType type = TFThingType.Sentry)
        => AiEvent.HitSeen(f.Bot, new Tick(f.Tick + 1), ActorId.None, Mid + new AiVector(900f, 0f, 0f), 30f,
                           HitCues.Number | HitCues.Placed | HitCues.Building, 77, new AiVector((int)type, team, 2));

    [Fact]
    public void AnEnemySentryAHitShowedIsRememberedAsSeen()
    {
        TFField f = Sure();
        f.StepHearing(TFField.Self(Mid), null, [SentryHit(f, TFField.Blue)]);
        SeenSentry s = Assert.Single(f.Decider.Sentries.ToArray());
        Assert.Equal((77, 2, 1), (s.Id, s.Level, f.Decider.SentriesFoundByHit));
    }

    /// <summary>Lane r4hit's counter: a sentry a hit found that the kill feed then names destroyed is counted, once.</summary>
    [Fact]
    public void ASentryAHitFoundThenDestroyedIsCountedOnce()
    {
        TFField f = Sure();
        f.StepHearing(TFField.Self(Mid), null, [SentryHit(f, TFField.Blue)]);
        Assert.Equal(0, f.Decider.HitFoundSentriesDestroyed);
        f.StepHearing(TFField.Self(Mid), null, [AiEvent.BuildingDestroyed(f.Bot, new Tick(f.Tick + 1), 77, Enemy)]);
        f.StepHearing(TFField.Self(Mid), null, []);
        f.StepHearing(TFField.Self(Mid), null, []);
        Assert.Equal(1, f.Decider.HitFoundSentriesDestroyed);
    }

    /// <summary>A sentry the feed names destroyed that no hit found, or destroyed before a hit found one by its id, is none.</summary>
    [Fact]
    public void ASentryDestroyedThatNoHitFoundIsNotCounted()
    {
        TFField f = Sure();
        f.StepHearing(TFField.Self(Mid), null, [AiEvent.BuildingDestroyed(f.Bot, new Tick(f.Tick + 1), 77, Enemy)]);
        f.StepHearing(TFField.Self(Mid), null, [AiEvent.BuildingDestroyed(f.Bot, new Tick(f.Tick + 1), 78, Enemy)]);
        f.StepHearing(TFField.Self(Mid), null, [SentryHit(f, TFField.Blue)]);
        f.StepHearing(TFField.Self(Mid), null, []);
        Assert.Equal((1, 0), (f.Decider.SentriesFoundByHit, f.Decider.HitFoundSentriesDestroyed));
    }

    [Fact]
    public void ASentryAlreadyKnownIsNoFind()
    {
        TFField f = Sure();
        f.StepHearing(TFField.Self(Mid), null, [SentryHit(f, TFField.Blue)]);
        f.StepHearing(TFField.Self(Mid), null, [SentryHit(f, TFField.Blue)]);
        Assert.Equal((1, 1), (f.Decider.Sentries.Length, f.Decider.SentriesFoundByHit));
    }

    [Fact]
    public void AFriendlySentryOrAnEnemyDispenserIsNoSentryFound()
    {
        TFField f = Sure();
        f.StepHearing(TFField.Self(Mid), null, [SentryHit(f, TFField.Red), SentryHit(f, TFField.Blue, TFThingType.Dispenser)]);
        Assert.Equal((0, 0), (f.Decider.Sentries.Length, f.Decider.SentriesFoundByHit));
    }
}
