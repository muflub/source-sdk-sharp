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
