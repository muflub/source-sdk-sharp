using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using TF2.Shared;
using Xunit;
using static SourceSharp.Ai.Tests.TF2.TFPyroTests;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// Round 2 §6's counter: the Pyro airblasts a charging knight, whose charge the push ends (the game's InterruptCharge).
/// A charge is what every client sees: the knight drawn charging (<see cref="ActorConditions.Charging"/>), not his speed.
/// </summary>
public sealed class TFPyroCounterTests
{
    private static long Counter(TFField f, string name) => f.Decider.ClassCounters().Where(c => c.Key == name).Sum(c => c.Value);

    private static TFField Sure(ulong? seed = null, TFHud? kit = null)
        => new(seed: seed ?? SeedOf(TFPyroClass.Stock), weapons: Weapons, tune: TFPyroTests.Sure) { Hud = kit ?? Kit() };

    private static ActorFacts Knight(AiVector at, float speed, bool charging = true)
        => Drawn(Enemy, at, TFField.Blue, TFClass.Demoman, velocity: new AiVector(-speed, 0f, 0f), conditions: charging ? ActorConditions.Charging : ActorConditions.None);

    private static long Run(TFField f, string counter, int decides, params ActorFacts[] sighted)
    {
        for (int n = 0; n < decides; n++)
            f.StepDrawn(Pyro(Mid), null, sighted);
        return Counter(f, counter);
    }

    [Fact]
    public void AChargingKnightInReachIsShoved()
        => Assert.True(Run(Sure(), "pyro.charge_shoves", 10, Knight(Mid + new AiVector(200f, 0f, 0f), 750f)) > 0);

    [Fact]
    public void AWalkingDemomanIsNoChargeShove()
        => Assert.Equal(0, Run(Sure(), "pyro.charge_shoves", 30, Knight(Mid + new AiVector(200f, 0f, 0f), 250f, charging: false)));

    /// <summary>A Demoman running at the bot at the charge's 750 u/s but not drawn charging is no charge: the condition is read, not the speed.</summary>
    [Fact]
    public void AFastDemomanNotDrawnChargingIsNoCharge()
        => Assert.Equal(0, Run(Sure(), "pyro.charge_shoves", 30, Knight(Mid + new AiVector(200f, 0f, 0f), 750f, charging: false)));

    [Fact]
    public void AFastScoutIsNoCharge()
        => Assert.Equal(0, Run(Sure(), "pyro.charge_shoves", 30,
                                Drawn(Enemy, Mid + new AiVector(200f, 0f, 0f), TFField.Blue, TFClass.Scout, velocity: new AiVector(-600f, 0f, 0f))));

    /// <summary>A knight charging 400 u out in front: the view is on him, and no blast is pressed while he is past the push's reach.</summary>
    [Fact]
    public void AKnightChargingFromAfarTurnsTheViewWithoutAPress()
    {
        TFField f = Sure();
        AiVector at = Mid + new AiVector(400f, 0f, 0f);
        IntentCommand i = f.StepDrawn(Pyro(Mid), null, Knight(at, 750f));
        Assert.Equal(LookKind.Actor, i.Look.Kind);
        Assert.True(i.Look.Point.DistanceTo(at + new AiVector(0f, 0f, 40f)) < 1f, $"look at {i.Look.Point}");
        Assert.Equal("", Ability(f, in i));
        Assert.Equal(0, Counter(f, "pyro.charge_shoves"));
    }

    /// <summary>A burning teammate in reach and a charging knight: the knight is shoved, the teammate waits.</summary>
    [Fact]
    public void AChargeOutranksABurningTeammate()
    {
        TFField f = Sure();
        ActorFacts mate = Drawn(Mate, Mid + new AiVector(120f, 30f, 0f), TFField.Red, conditions: ActorConditions.Burning);
        Assert.True(Run(f, "pyro.charge_shoves", 10, mate, Knight(Mid + new AiVector(200f, 0f, 0f), 750f)) > 0);
        Assert.Equal(0, Counter(f, "pyro.extinguishes"));
    }

    /// <summary>The Backburner, which spends a blast on nothing but a rocket or an Über, still shoves a charge.</summary>
    [Fact]
    public void TheBackburnerShovesACharge()
    {
        TFKitItem backburner = Item(TFLoadoutSlot.Primary, 40, TFPyroClass.FlamethrowerClass, Flamer);
        TFField f = Sure(SeedOf(TFPyroClass.Backburner), Kit(backburner));
        Assert.True(Run(f, "pyro.charge_shoves", 10, Knight(Mid + new AiVector(200f, 0f, 0f), 750f)) > 0);
    }

    /// <summary>A knight charging across the bot's front, not at it, is no charge shove (review r3pyr B5).</summary>
    [Fact]
    public void AKnightChargingAcrossIsNoChargeShove()
        => Assert.Equal(0, Run(Sure(), "pyro.charge_shoves", 20,
                                Drawn(Enemy, Mid + new AiVector(200f, 0f, 0f), TFField.Blue, TFClass.Demoman, velocity: new AiVector(0f, 750f, 0f), conditions: ActorConditions.Charging)));

    /// <summary>A knight charging 400 u out does not outrank an Über in reach: the Über is shoved.</summary>
    [Fact]
    public void AFarKnightDoesNotOutrankAShoveInReach()
    {
        ActorFacts uber = Drawn(new ActorId(7, 0x4000_0001), Mid + new AiVector(200f, 0f, 0f), TFField.Blue, conditions: ActorConditions.Invulnerable);
        ActorFacts knight = Drawn(Enemy, Mid + new AiVector(0f, 400f, 0f), TFField.Blue, TFClass.Demoman, velocity: new AiVector(0f, -750f, 0f), conditions: ActorConditions.Charging);
        Assert.True(Run(Sure(), "pyro.uber_shoves", 10, uber, knight) > 0);
    }

    /// <summary>A knight charging 400 u out does not outrank putting out a burning teammate in reach.</summary>
    [Fact]
    public void AFarKnightDoesNotOutrankAnExtinguish()
    {
        ActorFacts mate = Drawn(Mate, Mid + new AiVector(120f, 30f, 0f), TFField.Red, conditions: ActorConditions.Burning);
        ActorFacts knight = Drawn(Enemy, Mid + new AiVector(0f, 400f, 0f), TFField.Blue, TFClass.Demoman, velocity: new AiVector(0f, -750f, 0f), conditions: ActorConditions.Charging);
        Assert.True(Run(Sure(), "pyro.extinguishes", 10, mate, knight) > 0);
    }
}
