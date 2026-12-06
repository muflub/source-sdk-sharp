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

    /// <summary>
    /// The hit shot off (<c>ai_tf_feel_hitshot</c> 0, lane r5sol): the same hit draws no rocket, and the bot goes to look into
    /// its place (the search of a hit's place begins, review r5-sol finding 5).
    /// </summary>
    [Fact]
    public void WithTheHitShotOffAHitIsOnlySearched()
    {
        TFField on = Sure(), off = new(slot: 2, feel: TFFeelSwitches.All with { HitShot = false }, tune: p => p with { PrefireChance = 0f, PrefireThrift = 1f });
        List<IntentCommand> fired = Run(on, 20, k => k == 0 ? [BlindHit(on, Blind)] : []), held = Run(off, 20, k => k == 0 ? [BlindHit(off, Blind)] : []);
        Assert.Contains(fired, Prefired);
        Assert.DoesNotContain(held, Prefired);
        Assert.Equal(0, off.Decider.HitShotChances);
        Assert.True(off.Decider.HitSearches > 0, $"branch {off.Decider.Doing.Branch}, leaf {off.Decider.Doing.Leaf}");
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
    /// A hit whose place is out of reach does not hold the belief for its while (review r4-hit): a hit behind him, further
    /// round than a turn, newer than the target he lost ahead of him: the belief's rocket goes ahead within the hit's 1.5 s,
    /// and the hit draws no chance.
    /// </summary>
    [Fact]
    public void AHitOutOfReachFallsThroughToTheBelief()
    {
        var f = new TFField(slot: 2, tune: p => p with { PrefireChance = 1f, PrefireThrift = 1f });
        var them = new ActorFacts(Enemy, Mid + new AiVector(600f, 0f, 0f), AiVector.Zero, TFField.Launcher, ActorActivity.None, 1f, TFField.Blue, (int)TFClass.Soldier);
        f.StepHearing(TFField.Self(Mid), null, [AiEvent.SightGained(f.Bot, new Tick(f.Tick + 1), Enemy, them.Origin, AiVector.Zero, 1f)], them);
        AiVector behind = Mid + new AiVector(-640f, 0f, 0f);
        IntentCommand first = f.StepHearing(TFField.Self(Mid), null, [AiEvent.SightLost(f.Bot, new Tick(f.Tick + 1), Enemy, them.Origin, AiVector.Zero),
                                                                     BlindHit(f, behind, ago: -1)]);
        List<IntentCommand> intents = [first, .. Run(f, 4, _ => [])];
        Assert.True(f.Decider.PrefireRefused[(int)TFPrefireRefusal.Turn] > 0, "the stimulus: the hit's place was refused as too far round");
        IntentCommand fire = intents.Find(Prefired);
        Assert.True(Prefired(fire), $"prefire '{f.Decider.Doing.Prefire}', refused {string.Join(",", f.Decider.PrefireRefused.ToArray())}");
        Assert.True(fire.Look.Point.X > Mid.X + 300f, $"at {fire.Look.Point}: ahead, where he lost them");
        Assert.Equal(0, f.Decider.HitShotChances);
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
        Assert.Equal(1, f.Decider.HitShotHits);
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

    /// <summary>
    /// Any rocket of the launcher starts the hit shot's wait, not only a hit shot's (review r4-hit): a rocket at someone in
    /// sight, then the target gone and a hit nobody was seen to take at once: no chance is drawn until the launcher's 0.8 s
    /// refire is past, then one is.
    /// </summary>
    [Fact]
    public void AHitAfterARocketInSightWaitsForTheRefire()
    {
        TFField f = Sure();
        var them = new ActorFacts(Enemy, Mid + new AiVector(600f, 0f, 0f), AiVector.Zero, TFField.Launcher, ActorActivity.None, 1f, TFField.Blue, (int)TFClass.Soldier);
        f.StepHearing(TFField.Self(Mid), null, [AiEvent.SightGained(f.Bot, new Tick(f.Tick + 1), Enemy, them.Origin, AiVector.Zero, 1f)], them);
        IntentCommand shot = f.StepHearing(TFField.Self(Mid), null, [], them);
        Assert.Equal(ActionKind.Fire, shot.Action.Kind);
        // The rocket went (the clip shows one fewer), he lost them, and his rocket's blast hurt someone round the corner.
        f.StepHearing(TFField.Self(Mid, clip: 3), null, [AiEvent.SightLost(f.Bot, new Tick(f.Tick + 1), Enemy, them.Origin, AiVector.Zero), BlindHit(f, Blind)]);
        int wentTick = f.Tick;
        var chances = new List<(float After, int Chances)>();
        for (int k = 0; k < 16; k++)
        {
            f.StepHearing(TFField.Self(Mid, clip: 3), null, [.. Answer(f)]);
            chances.Add(((f.Tick - wentTick) * 0.015f, f.Decider.HitShotChances));
        }

        Assert.All(chances.Where(c => c.After < 0.8f - 0.015f), c => Assert.Equal(0, c.Chances));
        Assert.Equal(1, chances.Last(c => c.After < 0.8f + 0.1f).Chances);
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
    /// 30 u over the flight (review r4-hit finding 1): at 52 health the shot (about 49 off him) would leave him about 3, inside
    /// the estimate's margin (the user's ruling of 2026-12-05: survival), so it is refused as near; at full health it goes.
    /// </summary>
    [Fact]
    public void AHitShotThatWouldBurstInsideTheRadiusAfterHisClosingIsRefusedUnderTheFloor()
    {
        // Low, he would go for health first: here there is none to go for and no share he leaves for it, so the shot's own rule holds it.
        TFField full = Sure(), low = new(slot: 2, packs: [], tune: p => p with { PrefireChance = 0f, PrefireThrift = 1f, RetreatHealthPct = 0f, GiveUpHealth = 0f });
        AiVector floor = Mid + new AiVector(140f, 0f, 0f);
        for (int k = 0; k < 4; k++)
        {
            full.StepHearing(TFField.Self(Mid), null, [.. Answer(full), .. (k == 0 ? [BlindHit(full, floor)] : Array.Empty<AiEvent>())]);
            low.StepHearing(TFField.Self(Mid, health: 52), null, [.. Answer(low), .. (k == 0 ? [BlindHit(low, floor)] : Array.Empty<AiEvent>())]);
        }

        Assert.Equal((1, 0), (full.Decider.HitShotAims, low.Decider.HitShotAims));
        Assert.Equal((0, low.Decider.CloseRocketRefusals), (full.Decider.PrefireCostly, low.Decider.PrefireCostly));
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
        Assert.Equal((1, 0), (f.Decider.ThingHitsRead, f.Decider.ThingHitsKnown));
    }

    /// <summary>
    /// Lane r4hit's counter: a sentry a hit found that the kill feed then names destroyed is counted, once, whoever the line
    /// names, the bot itself too (review r5-spy-2 F1: the memory dropped a feed line naming the bot).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASentryAHitFoundThenDestroyedIsCountedOnce(bool byTheBot)
    {
        TFField f = Sure();
        f.StepHearing(TFField.Self(Mid), null, [SentryHit(f, TFField.Blue)]);
        Assert.Equal(0, f.Decider.HitFoundSentriesDestroyed);
        f.StepHearing(TFField.Self(Mid), null, [AiEvent.BuildingDestroyed(f.Bot, new Tick(f.Tick + 1), 77, byTheBot ? f.Bot : Enemy)]);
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
        Assert.Equal((2, 1), (f.Decider.ThingHitsRead, f.Decider.ThingHitsKnown));
    }

    /// <summary>
    /// The same two hits, read through <c>/ai/hits</c>' row for the bot (<see cref="TFHitsRoute.Of"/> then <see cref="TFHitsRoute.Row"/>):
    /// <c>thing_hits</c> 2 and <c>thing_hits_known</c> 1, beside the Soldier's counters, all ints, so a field out of its place
    /// in the route's record compiles and is caught only here (review r5-dem3, finding 2).
    /// </summary>
    [Fact]
    public void ASentryAlreadyKnownReadsThroughTheHitsRoute()
    {
        TFField f = Sure();
        f.StepHearing(TFField.Self(Mid), null, [SentryHit(f, TFField.Blue)]);
        f.StepHearing(TFField.Self(Mid), null, [SentryHit(f, TFField.Blue)]);
        using var row = System.Text.Json.JsonDocument.Parse(SourceSharp.Ai.Server.Senses.AiJson.Write(TFHitsRoute.Row(f.Bot.Slot, "demo", true, TFHitsRoute.Of(f.Brain))));
        int Read(string key) => row.RootElement.GetProperty(key).GetInt32();
        Assert.Equal((2, 1), (Read("thing_hits"), Read("thing_hits_known")));
        Assert.Equal((1, 1, 0, 0, 0), (Read("sentries_found"), Read("sentries_known"), Read("hit_shot_hits"), Read("close_rocket_refusals"), Read("prefire_costly")));
    }

    /// <summary>
    /// A sentry in the view on the decide its hit is read is known by sight, not found by the hit (review r5-dem round 2,
    /// finding 4); the control, the same hit with the sentry out of view, is a find.
    /// </summary>
    [Fact]
    public void ASentryInViewOnTheHitsDecideIsNoFind()
    {
        TFField f = Sure();
        var sentry = new ThingFacts(77, ThingKind.Building, (int)TFThingType.Sentry, Mid + new AiVector(900f, 0f, 0f), AiVector.Zero, TFField.Blue, Level: 2);
        f.StepSeeing(TFField.Self(Mid), null, [sentry], [SentryHit(f, TFField.Blue)]);
        Assert.Equal((0, 1, 1), (f.Decider.SentriesFoundByHit, f.Decider.ThingHitsKnown, f.Decider.Sentries.Length));
        TFField control = Sure();
        control.StepSeeing(TFField.Self(Mid), null, [], [SentryHit(control, TFField.Blue)]);
        Assert.Equal((1, 0), (control.Decider.SentriesFoundByHit, control.Decider.ThingHitsKnown));
    }

    [Fact]
    public void AFriendlySentryOrAnEnemyDispenserIsNoSentryFound()
    {
        TFField f = Sure();
        f.StepHearing(TFField.Self(Mid), null, [SentryHit(f, TFField.Red), SentryHit(f, TFField.Blue, TFThingType.Dispenser)]);
        Assert.Equal((0, 0), (f.Decider.Sentries.Length, f.Decider.SentriesFoundByHit));
    }
}
