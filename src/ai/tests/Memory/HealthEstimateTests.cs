using Xunit;

namespace SourceSharp.Ai.Tests.Memory;

/// <summary>
/// The health a bot believes of an enemy it hurt (lane r3hit, fix round 1): his class's spawn health less the numbers its
/// hits showed, a healed enemy's full health less a number that would have killed him, rising on a heal beam, a Medic's
/// regeneration and a health pack he is seen at, full again after a while unhurt and unseen; a format-12 recording's
/// estimate never moves on its own; HL2MP's retreat read gets what the base's exact health gave it.
/// </summary>
public sealed class HealthEstimateTests
{
    private const int Heavy = 6, Medic = 5;
    private const float Dt = 0.015f;
    private static readonly ActorId Bot = new(1, 1);
    private static readonly ActorId Them = new(2, 0x4000_0001);
    private static readonly AiVector There = new(500, 0, 0), Pack = new(900, 0, 0);

    private static BotMemory Memory(bool classes = true)
    {
        var items = System.Collections.Immutable.ImmutableArray.Create(new ItemSpawn(0, "item_healthkit_medium", ItemKind.HealthMedium, Pack, 10f));
        BodyKnowledge bodies = classes
            ? new BodyKnowledge(new BodyFacts(190f), [(Heavy, new BodyFacts(230f, 300)), (Medic, new BodyFacts(320f, 150, 3f))])
            : BodyKnowledge.Default();
        var map = new MapKnowledge("t", items, [], new WeaponKnowledge([]), bodies: bodies);
        return new BotMemory(Bot, 8, new MemoryParams(5f, 120f), new MemoryWorld(map, null, Dt, id => id.ToString()), new HabitStore());
    }

    private static PerceivedView View(int tick, bool sees, int cls = Heavy, AiVector? at = null, ActorConditions conditions = ActorConditions.None)
    {
        var v = new PerceivedView(4);
        v.Reset(Bot, new Tick(tick), new SelfState(default, default, default, 100, 0, 3, 10, 50, SelfFlags.Alive));
        if (sees)
            v.AddSighted(new ActorFacts(Them, at ?? There, default, 3, ActorActivity.None, 1f, 0, cls, conditions));
        return v;
    }

    private static AiEvent Number(int tick, float amount) => AiEvent.HitSeen(Bot, new Tick(tick), Them, There, amount, HitCues.Number | HitCues.Placed);

    private static int Estimate(BotMemory m) => m.Board.Of(Them, make: false)!.HealthEstimate;

    /// <summary>Seen as <paramref name="cls"/> at tick 1, hit for <paramref name="amount"/> at tick 2.</summary>
    private static BotMemory Hurt(int cls, float amount, bool classes = true)
    {
        BotMemory m = Memory(classes);
        m.Step(new Tick(1), View(1, true, cls), [AiEvent.SightGained(Bot, new Tick(1), Them, There, default, 1f)]);
        m.Step(new Tick(2), View(2, true, cls), [Number(2, amount)]);
        return m;
    }

    [Fact]
    public void AHitsNumberComesOffTheClasssSpawnHealth() => Assert.Equal(250, Estimate(Hurt(Heavy, 50)));

    [Fact]
    public void ANumberPastNothingSaysHeWasHealed()
    {
        BotMemory m = Hurt(Heavy, 250);
        m.Step(new Tick(3), View(3, true), [Number(3, 120)]);
        Assert.Equal(300 - 120, Estimate(m));
    }

    [Fact]
    public void AHealBeamSeenOnHimRaisesIt()
    {
        BotMemory m = Hurt(Heavy, 200);
        for (int t = 8; t <= 68; t += 6)
            m.Step(new Tick(t), View(t, true, conditions: ActorConditions.Healed), []);
        Assert.InRange(Estimate(m), 100 + 18, 100 + 30);
    }

    [Fact]
    public void WithNoBeamHeStaysWhereTheHitsLeftHim()
    {
        BotMemory m = Hurt(Heavy, 200);
        for (int t = 8; t <= 68; t += 6)
            m.Step(new Tick(t), View(t, true), []);
        Assert.Equal(100, Estimate(m));
    }

    [Fact]
    public void AMedicRegenerates()
    {
        BotMemory m = Hurt(Medic, 100);
        for (int t = 8; t <= 2 + 200; t += 6)
            m.Step(new Tick(t), View(t, true, Medic), []);
        Assert.InRange(Estimate(m), 50 + 7, 50 + 12);
    }

    [Fact]
    public void SeenAtAPackHeMayHaveTakenIt()
    {
        BotMemory m = Hurt(Heavy, 250);
        m.Step(new Tick(8), View(8, true, at: Pack), []);
        Assert.Equal(50 + 150, Estimate(m));
    }

    [Fact]
    public void UnhurtAndUnseenAWhileHeIsFullAgain()
    {
        BotMemory m = Hurt(Heavy, 250);
        m.Step(new Tick(8), View(8, false), [AiEvent.SightLost(Bot, new Tick(8), Them, There, default)]);
        int before = 8 + (int)(BotMemory.HealthRecoverSeconds / Dt) - 6, after = 8 + (int)(BotMemory.HealthRecoverSeconds / Dt) + 6;
        m.Step(new Tick(before), View(before, false), []);
        Assert.Equal(50, Estimate(m));
        m.Step(new Tick(after), View(after, false), []);
        Assert.Equal(300, Estimate(m));
    }

    [Fact]
    public void AFormatTwelveEstimateNeverMovesOnItsOwn()
    {
        BotMemory m = Memory();
        m.Step(new Tick(1), View(1, true, at: Pack), [AiEvent.SightGained(Bot, new Tick(1), Them, Pack, default, 1f), AiEvent.DealtDamage(Bot, new Tick(1), Them, 40, 37)]);
        m.Step(new Tick(8), View(8, true, at: Pack, conditions: ActorConditions.Healed), []);
        m.Step(new Tick(2000), View(2000, false), [AiEvent.SightLost(Bot, new Tick(1990), Them, There, default)]);
        Assert.Equal(37, Estimate(m));
    }

    /// <summary>
    /// HL2MP's retreat read (Hl2mpDecider.Outgunned's IntentInputs, :1546): hits of 20, 30 and 20 on a 100-health player
    /// leave the estimate the base's exact health left (30, no armour), so the classifier answers as it did.
    /// </summary>
    [Fact]
    public void HL2MPsRetreatReadGetsWhatTheBasesExactHealthGave()
    {
        BotMemory m = Memory(classes: false);
        m.Step(new Tick(1), View(1, true, 0), [AiEvent.SightGained(Bot, new Tick(1), Them, There, default, 1f)]);
        // HL2MP's hits: no number, the weapon's known damage on a body the bot saw it mark.
        foreach ((int tick, float amount) in new[] { (2, 20f), (3, 30f), (4, 20f) })
            m.Step(new Tick(tick), View(tick, true, 0), [AiEvent.HitSeen(Bot, new Tick(tick), Them, There, amount, HitCues.Bled | HitCues.Placed)]);
        Assert.Equal(30, Estimate(m));
        var ours = new IntentInputs(0.5f, 0.5f, 0f, Estimate(m), 600f, 0f, false, false);
        var basis = ours with { HealthEstimate = 30 };
        Assert.Equal(IntentClassifier.Top(in basis).Intent, IntentClassifier.Top(in ours).Intent);
    }
}
