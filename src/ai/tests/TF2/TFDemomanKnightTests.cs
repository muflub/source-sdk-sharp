using SourceSharp.Ai.Server;
using SourceSharp.Ai.TF2.Nav;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using TF2.Server.Econ;
using TF2.Shared;
using Xunit;
using static SourceSharp.Ai.Tests.TF2.TFDemomanTests;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The Demoknight and the hybrid knight (plan_bots_teams_tf2 P7; .scratch/p7-research/demoman.md §4.3 "Demoknight", A2, A5,
/// the review's D3): the charge on a full meter at a target along the eye in its band, the swing at the charge's reach, never
/// at a Pyro, the Tide Turner's shorter band, the knight's targets, the heads' caution, the hybrid knight's sword for a charge.
/// </summary>
public sealed class TFDemomanKnightTests
{
    private static readonly ActorId Other = new(6, 0x4000_0001);

    /// <summary>A knight's kit: Ali Baba's Wee Booties, a shield (the Targe, or the Tide Turner), the Eyelander; the HUD's meter and heads.</summary>
    private static TFHud KnightKit(float meter, int heads = 0, bool tideTurner = false)
        => new([Item(TFLoadoutSlot.Primary, 405, "tf_wearable", -1, new TFOwnKitAttribute("add_maxhealth", 25f)),
                tideTurner ? Item(TFLoadoutSlot.Secondary, 1099, "tf_wearable_demoshield", -1, new TFOwnKitAttribute("lose_demo_charge_on_damage_when_charging", 1f))
                           : Item(TFLoadoutSlot.Secondary, 131, "tf_wearable_demoshield", -1),
                Item(TFLoadoutSlot.Melee, 132, "tf_weapon_sword", Sword, new TFOwnKitAttribute("is_a_sword", 72f))],
               [new TFMeter(TFDemomanMeters.Charge, meter), new TFMeter(TFDemomanMeters.Heads, heads)], []);

    /// <summary>The hybrid knight's: the pipes, the Targe, the Eyelander.</summary>
    private static TFHud HybridKnightKit(float meter)
        => new([Item(TFLoadoutSlot.Primary, 19, "tf_weapon_grenadelauncher", Pipes), Item(TFLoadoutSlot.Secondary, 131, "tf_wearable_demoshield", -1),
                Item(TFLoadoutSlot.Melee, 132, "tf_weapon_sword", Sword, new TFOwnKitAttribute("is_a_sword", 72f))],
               [new TFMeter(TFDemomanMeters.Charge, meter)], []);

    private static bool Charges(TFField f, in IntentCommand i)
        => i.Action.Kind == ActionKind.Ability && f.Memory.World.Map.Abilities.TryGet(AbilityCall.Row(i.Action.WeaponSlot), out AbilityRow row)
           && row.Name == TFDemomanClass.Charge;

    private static ActorFacts Enemy(AiVector at, TFClass cls = TFClass.Soldier, ActorId? id = null)
        => new(id ?? TFDemomanTests.Enemy, at, AiVector.Zero, Pipes, ActorActivity.None, 1f, TFField.Blue, (int)cls);

    /// <summary>The knight holding his sword, looking along +x (yaw <paramref name="yaw"/>).</summary>
    private static SelfState Knight(float yaw = 0f, int health = 175) => Self(Mid, Sword, 0, 0, health) with { Eye = new AiAngles(0f, yaw, 0f) };

    /// <summary>Whether a charge is sent within a few decides at a target <paramref name="distance"/> along +x.</summary>
    private static bool ChargesAt(TFHud hud, float distance, float yaw = 0f, TFClass cls = TFClass.Soldier)
    {
        var f = new TFField(weapons: Weapons) { Hud = hud };
        for (int n = 0; n < 4; n++)
        {
            IntentCommand i = f.StepDrawn(Knight(yaw), null, Enemy(Mid + new AiVector(distance, 0f, 0f), cls));
            if (Charges(f, in i))
                return true;
        }

        return false;
    }

    /// <summary>A full meter and a target 900 u along the eye: the knight charges.</summary>
    [Fact]
    public void AFullMeterChargesATargetAlongTheEye() => Assert.True(ChargesAt(KnightKit(100f), 900f));

    /// <summary>A meter not full: no charge (the game starts one only at 100).</summary>
    [Fact]
    public void AMeterNotFullDoesNotCharge() => Assert.False(ChargesAt(KnightKit(60f), 900f));

    /// <summary>A target 40° off the eye: no charge (the charge steers little).</summary>
    [Fact]
    public void ATargetOffTheEyeIsNotCharged() => Assert.False(ChargesAt(KnightKit(100f), 900f, yaw: 40f));

    /// <summary>A Pyro is never charged: an airblast stops a charge.</summary>
    [Fact]
    public void APyroIsNeverCharged() => Assert.False(ChargesAt(KnightKit(100f), 900f, cls: TFClass.Pyro));

    /// <summary>A target 300 u off, inside the band, is walked to, not charged (the meter would not drain to a crit).</summary>
    [Fact]
    public void ATargetInsideTheBandIsNotCharged() => Assert.False(ChargesAt(KnightKit(100f), 300f));

    /// <summary>The Tide Turner never crits: its band ends at the mini-crit's, so 900 u is not charged and 550 u is.</summary>
    [Fact]
    public void TheTideTurnersBandIsTheMiniCrits()
        => Assert.Equal((false, true), (ChargesAt(KnightKit(100f, tideTurner: true), 900f), ChargesAt(KnightKit(100f, tideTurner: true), 550f)));

    /// <summary>In the charge, the swing goes when the target comes within the charge's reach (250 u: 128 and 0.2 s of the run).</summary>
    [Fact]
    public void TheChargesSwingGoesAtItsReach()
    {
        var f = new TFField(weapons: Weapons) { Hud = KnightKit(100f) };
        IntentCommand charge = f.StepDrawn(Knight(), null, Enemy(Mid + new AiVector(900f, 0f, 0f)));
        Assert.True(Charges(f, in charge));
        f.Hud = KnightKit(70f);
        IntentCommand swing = f.StepDrawn(Knight(), null, Enemy(Mid + new AiVector(250f, 0f, 0f)));
        Assert.Equal(ActionKind.Fire, swing.Action.Kind);
    }

    /// <summary>
    /// A charge that never began (the meter still full past the take's 0.25 s: the tap was lost) is no charge: at 250 u, in
    /// the charge's reach, the sword is not swung at the air (review: a 1.5 s timer alone kept the bot swinging).
    /// </summary>
    [Fact]
    public void AChargeThatNeverBeganSwingsNot()
    {
        var f = new TFField(weapons: Weapons) { Hud = KnightKit(100f) };
        IntentCommand charge = f.StepDrawn(Knight(), null, Enemy(Mid + new AiVector(900f, 0f, 0f)));
        Assert.True(Charges(f, in charge));
        for (int n = 0; n < 5; n++)
            f.StepDrawn(Knight(), null, Enemy(Mid + new AiVector(800f, 0f, 0f)));
        IntentCommand[] after = [.. Enumerable.Range(0, 3).Select(_ => f.StepDrawn(Knight(), null, Enemy(Mid + new AiVector(250f, 0f, 0f))))];
        Assert.DoesNotContain(after, i => i.Action.Kind == ActionKind.Fire);
    }

    /// <summary>A sword with stickies and no shield never charges (the second trigger detonates).</summary>
    [Fact]
    public void ASwordWithoutAShieldNeverCharges()
    {
        var hud = new TFHud([Item(TFLoadoutSlot.Primary, 19, "tf_weapon_grenadelauncher", Pipes), Item(TFLoadoutSlot.Secondary, 20, "tf_weapon_pipebomblauncher", Stickies),
                             Item(TFLoadoutSlot.Melee, 132, "tf_weapon_sword", Sword)], [new TFMeter(TFDemomanMeters.Charge, 100f)], []);
        Assert.False(ChargesAt(hud, 900f));
    }

    /// <summary>Of a Soldier and a Sniper in sight at the same distance, the knight goes for the Sniper.</summary>
    [Fact]
    public void AKnightGoesForTheSniper()
    {
        var f = new TFField(weapons: Weapons) { Hud = KnightKit(40f) };
        IntentCommand i = f.StepDrawn(Knight(), null, Enemy(Mid + new AiVector(600f, 100f, 0f)), Enemy(Mid + new AiVector(600f, -100f, 0f), TFClass.Sniper, Other));
        Assert.Equal(Other, f.Decider.Doing.Target);
    }

    /// <summary>With three heads the knight goes to heal at under half his health (60 of the field's 125), which a knight with none does not.</summary>
    [Fact]
    public void ThreeHeadsHealSooner()
    {
        string Branch(int heads)
        {
            var f = new TFField(weapons: Weapons) { Hud = KnightKit(40f, heads) };
            for (int n = 0; n < 3; n++)
                f.Step(Knight(health: 60), TFField.Ctf());
            return f.Branch;
        }

        Assert.Equal((TFDecider.Survive, false), (Branch(3), Branch(0) == TFDecider.Survive));
    }

    /// <summary>The hybrid knight with the pipes in hand and a full meter takes out the sword for a target in the charge's band.</summary>
    [Fact]
    public void TheHybridKnightTakesOutTheSwordToCharge()
    {
        var f = new TFField(weapons: Weapons) { Hud = HybridKnightKit(100f) };
        IntentCommand i = f.StepDrawn(Self(Mid, Pipes, 4), null, Enemy(Mid + new AiVector(700f, 0f, 0f)));
        Assert.Equal((ActionKind.SelectWeapon, EngineBotSelf.ByKind + Sword), (i.Action.Kind, i.Action.WeaponSlot));
    }

    /// <summary>The hybrid knight with the meter not full keeps the pipes at range.</summary>
    [Fact]
    public void TheHybridKnightKeepsThePipesWithTheMeterLow()
    {
        var f = new TFField(weapons: Weapons) { Hud = HybridKnightKit(30f) };
        IntentCommand i = f.StepDrawn(Self(Mid, Pipes, 4), null, Enemy(Mid + new AiVector(700f, 0f, 0f)));
        Assert.NotEqual(ActionKind.SelectWeapon, i.Action.Kind);
    }

    // ------------------------------------------------------------------ the knight's ways (round 2 §5: flank routes)

    private static readonly RouteCorridor[] Ways = [new(1f, [], []), new(1.05f, [], []), new(1.1f, [], [])];

    /// <summary>A flanker's life never takes the shortest way when there is another; the control (no flank) takes it often.</summary>
    [Fact]
    public void AFlankerNeverTakesTheShortestWay()
    {
        int Shortest(bool flank) => Enumerable.Range(1, 200).Count(seed => TFRouteVariation.Choose(Ways, (ulong)seed, 0f, null, flank) == 0);
        Assert.Equal((0, true), (Shortest(flank: true), Shortest(flank: false) > 50));
    }

    /// <summary>
    /// A flanker takes the flank way fewest teammates are on: with teammates on the shortest and the second, the third; with
    /// the shortest free, one on the second and two on the third, the second (the shortest's being free does not count).
    /// </summary>
    [Theory]
    [InlineData(3, 1, 0, 2)]
    [InlineData(0, 1, 2, 1)]
    public void AFlankerKeepsOffHisTeammatesWays(int onShortest, int onSecond, int onThird, int takes)
        => Assert.All(Enumerable.Range(1, 50), seed => Assert.Equal(takes, TFRouteVariation.Choose(Ways, (ulong)seed, 0f, [onShortest, onSecond, onThird], flank: true)));

    /// <summary>The knights flank (a shield worn: the Demoknight, the hybrid knight); the stock Hybrid does not.</summary>
    [Fact]
    public void TheKnightsFlankAndTheHybridDoesNot()
    {
        bool Flanks(TFHud hud)
        {
            var f = new TFField(weapons: Weapons) { Hud = hud };
            f.Step(Knight(), null);
            return f.Decider.Flanks;
        }

        Assert.Equal((true, true, false), (Flanks(KnightKit(40f)), Flanks(HybridKnightKit(40f)), Flanks(StockKit())));
    }

    // ------------------------------------------------------------------ the knight's counters and loadouts (round 2 §5)

    /// <summary>Whether a full-meter knight charges a Heavy 900 u along the eye, spun up (aiming) or not.</summary>
    private static bool ChargesAHeavy(bool spun)
    {
        var f = new TFField(weapons: Weapons) { Hud = KnightKit(100f) };
        ActorFacts heavy = Enemy(Mid + new AiVector(900f, 0f, 0f), TFClass.HeavyWeapons) with { Conditions = spun ? ActorConditions.Aiming : ActorConditions.None };
        return Enumerable.Range(0, 4).Select(_ => f.StepDrawn(Knight(), null, heavy)).Any(i => Charges(f, in i));
    }

    /// <summary>A knight never charges into a spun Heavy (the guide's counter); the same Heavy with his minigun still is charged.</summary>
    [Fact]
    public void ASpunHeavyIsNeverCharged() => Assert.Equal((false, true), (ChargesAHeavy(spun: true), ChargesAHeavy(spun: false)));

    /// <summary>The Tide Turner's kit: the Booties, the Tide Turner with its turn control, the Eyelander.</summary>
    private static TFHud TideKit()
        => new([Item(TFLoadoutSlot.Primary, 405, "tf_wearable", -1, new TFOwnKitAttribute("add_maxhealth", 25f)),
                Item(TFLoadoutSlot.Secondary, 1099, "tf_wearable_demoshield", -1, new TFOwnKitAttribute("lose_demo_charge_on_damage_when_charging", 1f),
                     new TFOwnKitAttribute("charge_turn_control", 3f)),
                Item(TFLoadoutSlot.Melee, 132, "tf_weapon_sword", Sword, new TFOwnKitAttribute("is_a_sword", 72f))],
               [new TFMeter(TFDemomanMeters.Charge, 100f), new TFMeter(TFDemomanMeters.Heads, 0f)], []);

    /// <summary>The Tide Turner steers its charge: a target 20° off the eye at 550 u is charged with it, not with the Targe (8°).</summary>
    [Fact]
    public void TheTideTurnerChargesFurtherOffTheEye()
        => Assert.Equal((true, false), (ChargesAt(TideKit(), 550f, yaw: 20f), ChargesAt(KnightKit(100f), 550f, yaw: 20f)));

    private static readonly BotWorksItem[] DemoWorks =
    [
        new(19, "tf_weapon_grenadelauncher", ""), new(1151, "tf_weapon_grenadelauncher", "grenade_no_bounce"),
        new(131, "tf_wearable_demoshield", "mult_dmgtaken_from_fire"), new(1099, "tf_wearable_demoshield", "charge_turn_control"),
    ];

    private static TFArchetype Named(string name) => TFDemomanClass.Archetypes().Rows.Single(a => a.Name == name);

    /// <summary>The hybrid knight draws the Iron Bomber (the guide's pick) over the stock pipes; the Tide Turner knight draws the Tide Turner.</summary>
    [Fact]
    public void TheHybridKnightDrawsTheIronBomberAndTheTideKnightTheTideTurner()
        => Assert.Equal((1151, 1099), (TFArchetypeChoice.Choose(Named(TFDemomanClass.HybridKnight), 7, TFLoadoutSlot.Primary, DemoWorks),
                                       TFArchetypeChoice.Choose(Named(TFDemomanClass.TideKnight), 7, TFLoadoutSlot.Secondary, DemoWorks)));

    // ------------------------------------------------------------------ the trimp (round 2 §5)

    /// <summary>
    /// Decides of a knight in a lull walking along +x, looking along it (yaw <paramref name="yaw"/>), his feet rising
    /// <paramref name="rise"/> per unit run (25 u a decide), the HUD's meter at <paramref name="meter"/>: whether he charges.
    /// </summary>
    private static bool Trimps(float rise, float meter = 100f, float yaw = 0f)
    {
        var f = new TFField(weapons: Weapons) { Hud = KnightKit(meter) };
        for (int n = 0; n < 6; n++)
        {
            AiVector at = Mid + new AiVector(25f * n, 0f, 25f * n * rise);
            IntentCommand i = f.Step(Self(at, Sword, 0, 0) with { Eye = new AiAngles(0f, yaw, 0f) }, null);
            if (Charges(f, in i))
                return f.Decider.Doing.Verdict == "trimp";
        }

        return false;
    }

    /// <summary>A knight climbing a 27° slope (rise 0.5 a unit) with a full meter charges up it: the game's slope launch.</summary>
    [Fact]
    public void AKnightChargesUpASteepSlope() => Assert.True(Trimps(0.5f));

    /// <summary>On flat ground, or a gentle 11° slope the charge would not leave, no trimp.</summary>
    [Theory]
    [InlineData(0f)]
    [InlineData(0.2f)]
    public void NoTrimpOnAGentleSlope(float rise) => Assert.False(Trimps(rise));

    /// <summary>
    /// A single 16 u step-up (a curb, one stair) between two decides on flat ground, then flat again: no trimp. It reads 16 over
    /// 25 u of run, 0.64, past the slope, for one decide; a ramp holds its climb.
    /// </summary>
    [Fact]
    public void ASingleStepUpDoesNotTrimp()
    {
        var f = new TFField(weapons: Weapons) { Hud = KnightKit(100f) };
        bool charged = false;
        for (int n = 0; n < 8; n++)
        {
            AiVector at = Mid + new AiVector(25f * n, 0f, n >= 4 ? 16f : 0f);
            IntentCommand i = f.Step(Self(at, Sword, 0, 0) with { Eye = new AiAngles(0f, 0f, 0f) }, null);
            charged |= Charges(f, in i);
        }

        Assert.False(charged);
    }

    /// <summary>With the meter not full, or looking 40° off the climb (the charge goes along the eye), no trimp.</summary>
    [Fact]
    public void NoTrimpWithoutAFullMeterOrOffTheClimb() => Assert.Equal((false, false), (Trimps(0.5f, meter: 60f), Trimps(0.5f, yaw: 40f)));

    /// <summary>The decider says when it has decided alive in this life (its class play is this life's, for the routes): not after a dead decide, yes after an alive one.</summary>
    [Fact]
    public void TheDeciderSaysWhenItHasDecidedAliveInThisLife()
    {
        var f = new TFField(weapons: Weapons) { Hud = KnightKit(40f) };
        f.Step(Knight(), null);
        bool alive = f.Decider.AliveDecided;
        f.Step(Knight() with { Flags = SelfFlags.None, Health = 0 }, null);
        Assert.Equal((true, false), (alive, f.Decider.AliveDecided));
    }
}
