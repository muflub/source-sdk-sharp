using SourceSharp.Ai.TF2.Trees;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// A Soldier's rocket close by (the user's rulings: 2026-11-27, "The soldier should fire close even if taking a small amount
/// of damage", lane r4hit; 2026-12-05, "The solider can hurt it self as much as it thinks it can survive on", lane r5sol) on
/// the synthetic field (<see cref="TFField"/>): fired at an enemy in sight when what its blast is expected to take off him
/// leaves him alive by more than <see cref="TFDecider.CloseRocketEstimateMargin"/>, refused when it would not; the prefire's
/// place may be as near as stock lets a rocket burst on the world (146).
/// </summary>
public sealed class TFCloseRocketTests
{
    private static readonly ActorId Enemy = new(5, 0x4000_0001);
    private static readonly AiVector Mid = new(1024f, 256f, 0f);

    private static bool FiresCapped(float east, int health, float cap)
    {
        var f = new TFField();
        f.Decider.RocketSelfDamageMax = cap;
        bool fired = false;
        for (int k = 0; k < 4; k++)
            fired |= f.Step(TFField.Self(Mid, health: health), TFField.Ctf(), (Enemy, Mid + new AiVector(east, 0f, 0f), AiVector.Zero, TFField.Blue)).Action.Kind == ActionKind.Fire;
        return fired;
    }

    /// <summary>
    /// <c>ai_tf_soldier_rocket_selfdmg_max</c> above 0 caps one rocket's expected cost (review r4-hit finding 3): at full health
    /// a rocket 100 u off (about 73 expected) is refused under a cap of 30, and one at 400 u (none) still goes.
    /// </summary>
    [Fact]
    public void ACapOnOneRocketsCostRefusesACostlyCloseShot()
    {
        Assert.True(FiresCapped(400f, 200, 30f), "the control: a free rocket goes under the cap");
        Assert.False(FiresCapped(100f, 200, 30f));
    }

    /// <summary>The cap at 0, as shipped, is no cap: the same 100 u rocket at full health goes, as the floor alone allows.</summary>
    [Fact]
    public void ACapOfZeroIsNoCap()
    {
        Assert.Equal(0f, new TFField().Decider.RocketSelfDamageMax);
        Assert.True(FiresCapped(100f, 200, 0f));
    }

    /// <summary>The convar reaches a bot's decider when it is added: shipped at 0, and a value held before the add is the bot's.</summary>
    [Fact]
    public void TheCapConVarIsReadWhenABotIsAdded()
    {
        var shipped = DeclaredConVars.Fresh<TFSoldierRocketSelfDamageMaxConVar>();
        var held = DeclaredConVars.Fresh<TFSoldierRocketSelfDamageMaxConVar>();
        held.Hold("30");
        var field = new TFField();
        var setup = new BrainSetup(field.Bot, 7, field.Memory, field.Params, 0.015f);
        TFDecider Of(TFSoldierRocketSelfDamageMaxConVar c)
            => Assert.IsType<TFDecider>(new SourceSharp.Ai.TF2.TFBotGame(SourceSharp.Shared.WeaponCatalog.Stock(), null!, Jump.JumpRig.Classes(), null!, null!, TFFeelSwitchTests.Switches(),
                                                                       new NoGameFiles(), rocketSelfDamageMax: c).Decider(setup));
        Assert.Equal((0f, 30f), (Of(shipped).RocketSelfDamageMax, Of(held).RocketSelfDamageMax));
    }

    /// <summary>Whether the bot fired on any of four decides with the enemy <paramref name="east"/> of it in sight (a one-shot, such as a call for a Medic, may take one).</summary>
    private static bool Fires(float east, int health)
    {
        var f = new TFField();
        bool fired = false;
        for (int k = 0; k < 4; k++)
            fired |= f.Step(TFField.Self(Mid, health: health), TFField.Ctf(), (Enemy, Mid + new AiVector(east, 0f, 0f), AiVector.Zero, TFField.Blue)).Action.Kind == ActionKind.Fire;
        return fired;
    }

    /// <summary>100 u off at full health: the blast takes about 50 and leaves 150, so the rocket goes (the old rule refused under 160 u).</summary>
    [Fact]
    public void ACloseShotWithSmallSelfDamageIsFired()
    {
        var f = new TFField();
        Assert.True(f.Decider.RocketSelfDamage(103f) is > 0f and < 60f, $"the stimulus: a blast that hurts him a little ({f.Decider.RocketSelfDamage(103f)})");
        Assert.True(Fires(100f, 200));
    }

    /// <summary>20 u off at 60 health: the blast at his feet would kill him; the rocket does not go.</summary>
    [Fact]
    public void APointBlankShotThatWouldKillHimIsNotFired()
    {
        Assert.True(Fires(400f, 60), "the control: at 60 health he fires at range");
        Assert.False(Fires(20f, 60));
    }

    /// <summary>The same 100 u shot (about 73 off him) at 90 health leaves him about 17: fired; at 75 health about 2, inside the estimate's margin: not fired.</summary>
    [Fact]
    public void AtLowHealthTheSameCloseShotIsNotFired()
    {
        Assert.True(Fires(100f, 90), "the control: at 90 health he survives it and fires");
        Assert.False(Fires(100f, 75));
    }

    /// <summary>
    /// The blast is scored from the nearer of his origin and his body's middle, as the game scores it (review r4-hit finding
    /// 1): a burst on the floor 153 u off is 153 u from his feet, inside the radius and his hull's reach past it (155 u), though
    /// about 157 u from his middle.
    /// </summary>
    [Fact]
    public void AFloorBurstIsMeasuredFromHisFeet()
    {
        var f = new TFField();
        f.Step(TFField.Self(Mid), TFField.Ctf());
        AiVector floor = Mid + new AiVector(153f, 0f, 0f);
        Assert.True(f.Decider.RocketSelfDamage(157f) == 0f, "the control: from his middle it would be past his reach");
        Assert.InRange(f.Decider.RocketSelfDamageAt(floor), 45f, 45.1f);
    }

    /// <summary>
    /// A burst just past the radius still reaches his hull (review r5-sol2 finding 1: the game reaches a player by the nearest
    /// point of his box and scores him at the edge's share): an enemy 180 u off is a burst about 126 u off once the hull and his
    /// closing are taken, which costs 45; at 45 health he does not fire, at 200 he does.
    /// </summary>
    [Fact]
    public void ABurstOnHisHullPastTheRadiusIsCountedAtLowHealth()
    {
        var f = new TFField();
        f.Step(TFField.Self(Mid), TFField.Ctf());
        Assert.Equal(45f, f.Decider.RocketSelfDamage(125f), 0.01f);
        Assert.True(Fires(180f, 200), "the control: at full health the 180 u shot goes");
        Assert.False(Fires(180f, 45));
    }

    /// <summary>
    /// 125 u off, past the 121 u radius at the aim, but the rocket bursts on the enemy's hull (24 u short) while the Soldier
    /// closes about 30 u (review r4-hit finding 1: about 53 off him). At 45 health he does not fire; at 200 he does.
    /// </summary>
    [Fact]
    public void ABurstJustPastTheRadiusAtLowHealthIsNotFired()
    {
        Assert.True(Fires(125f, 200), "the control: at full health the 125 u shot goes");
        Assert.False(Fires(125f, 45));
    }

    /// <summary>A blast past the Soldier's own radius (121) and his hull's reach past it (155) takes nothing; in the air a blast takes stock's 0.6 of it.</summary>
    [Fact]
    public void TheSelfDamageFollowsStocksRadiusFalloffAndAirScale()
    {
        var f = new TFField();
        f.Step(TFField.Self(Mid), TFField.Ctf());
        float near = f.Decider.RocketSelfDamage(0f), edge = f.Decider.RocketSelfDamage(120f), past = f.Decider.RocketSelfDamage(155f);
        var air = new TFField();
        air.Step(new SelfState(Mid, default, default, 200, 0, TFField.Launcher, 4, 20, SelfFlags.Alive, Team: TFField.Red, Class: (int)global::TF2.Shared.TFClass.Soldier), TFField.Ctf());
        Assert.Equal((90f, 0f), (near, past));
        Assert.InRange(air.Decider.RocketSelfDamage(0f), 53.9f, 54.1f);
        Assert.InRange(edge, 45f, 46f);
    }

    /// <summary>
    /// Falling, a few ticks from the ground, he lands before the rocket bursts, where the game takes his blast whole (review
    /// r5-sol2 finding 2): coming down at 300 u/s his point-blank blast is reckoned 90; level in the air, the 0.6's 54.
    /// </summary>
    [Fact]
    public void AFallingSoldiersBlastIsReckonedWhole()
    {
        static SelfState Air(float vz) => new(Mid, new AiVector(0f, 0f, vz), default, 200, 0, TFField.Launcher, 4, 20, SelfFlags.Alive, Team: TFField.Red,
                                              Class: (int)global::TF2.Shared.TFClass.Soldier);
        var level = new TFField();
        level.Step(Air(0f), TFField.Ctf());
        var falling = new TFField();
        falling.Step(Air(-300f), TFField.Ctf());
        Assert.InRange(level.Decider.RocketSelfDamage(0f), 53.9f, 54.1f);
        Assert.Equal(90f, falling.Decider.RocketSelfDamage(0f), 0.01f);
    }

    /// <summary>
    /// Off the ground in water the game takes his blast whole (stock tf_player.cpp:8921: the 0.6 needs him out of the water,
    /// review r4-hit): a swimming Soldier's point-blank blast is the grounded 90, not the air's 54.
    /// </summary>
    [Fact]
    public void ASwimmingSoldiersBlastIsNotScaledAsAJumps()
    {
        static SelfState Swim(SelfFlags wet) => new(Mid, default, default, 200, 0, TFField.Launcher, 4, 20, SelfFlags.Alive | wet, Team: TFField.Red,
                                                   Class: (int)global::TF2.Shared.TFClass.Soldier);
        var air = new TFField();
        air.Step(Swim(SelfFlags.None), TFField.Ctf());
        var swim = new TFField();
        swim.Step(Swim(SelfFlags.InWater), TFField.Ctf());
        Assert.InRange(air.Decider.RocketSelfDamage(0f), 53.9f, 54.1f);
        Assert.Equal(90f, swim.Decider.RocketSelfDamage(0f), 0.01f);
    }

    // ------------------------------------------------------------------ the user's ruling of 2026-12-05: survival

    /// <summary>
    /// Whether the rule lets a blast go that is expected to cost <paramref name="cost"/> at <paramref name="health"/>: the stock
    /// launcher's in the air, whose blast costs from 27 at the edge to 54 at his feet (a launcher's <c>mult_dmg</c> no longer
    /// scales it: review r5-sol2 finding 3, the game's own pass takes the script's damage), at the distance that costs it.
    /// </summary>
    private static (bool Pays, float Cost) Survives(int health, float cost)
    {
        var stock = new SourceSharp.Ai.TF2.Senses.TFKitItem(global::TF2.Shared.TFLoadoutSlot.Primary, 18, "tf_weapon_rocketlauncher", TFField.Launcher, []);
        var f = new TFField { Hud = new SourceSharp.Ai.TF2.Senses.TFHud([stock], [], []) };
        f.Step(new SelfState(Mid, default, default, health, 0, TFField.Launcher, 4, 20, SelfFlags.Alive, Team: TFField.Red,
                             Class: (int)global::TF2.Shared.TFClass.Soldier), TFField.Ctf());
        float lo = 0f, hi = 120f;
        for (int k = 0; k < 40; k++)
        {
            float mid = (lo + hi) / 2f;
            if (f.Decider.RocketSelfDamageAt(Mid + new AiVector(mid, 0f, 0f)) > cost)
                lo = mid;
            else
                hi = mid;
        }

        AiVector at = Mid + new AiVector(hi, 0f, 0f);
        return (f.Decider.CloseRocketPays(at, 0f), f.Decider.RocketSelfDamageAt(at));
    }

    /// <summary>At 35 health a blast expected to cost about 28 leaves him 7: he fires (the user's ruling of 2026-12-05).</summary>
    [Fact]
    public void At35HealthAShotCosting28IsFired()
    {
        (bool pays, float cost) = Survives(35, 28f);
        Assert.InRange(cost, 27.5f, 28.5f);
        Assert.True(pays);
    }

    /// <summary>At 30 health a blast expected to cost 35 would kill him: he does not fire.</summary>
    [Fact]
    public void At30HealthAShotCosting35IsNotFired()
    {
        (bool pays, float cost) = Survives(30, 35f);
        Assert.InRange(cost, 34.5f, 35.5f);
        Assert.False(pays);
    }

    /// <summary>The old floor's case: at 60 health a blast expected to cost 30 left him 30, under the 50 floor; now he fires.</summary>
    [Fact]
    public void At60HealthAShotCosting30IsFiredWhereTheOldFloorHeldIt()
    {
        (bool pays, float cost) = Survives(60, 30f);
        Assert.InRange(cost, 29.5f, 30.5f);
        Assert.True(pays);
    }
}
