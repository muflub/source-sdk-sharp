using SourceSharp.Ai.TF2.Trees;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// A Soldier's rocket close by (the user's ruling, 2026-11-27: "The soldier should fire close even if taking a small amount
/// of damage"; lane r4hit) on the synthetic field (<see cref="TFField"/>): fired at an enemy in sight when what its blast is
/// expected to take off him leaves him <see cref="TFDecider.CloseRocketHealthFloor"/>, refused when it would kill him or
/// leave him lower; the prefire's place may be as near as stock lets a rocket burst on the world (146).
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
                                                                       rocketSelfDamageMax: c).Decider(setup));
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

    /// <summary>The same 100 u shot at 90 health would leave him about 40, under the floor: not fired.</summary>
    [Fact]
    public void AtLowHealthTheSameCloseShotIsNotFired()
    {
        Assert.True(Fires(400f, 90), "the control: at 90 health he fires at range");
        Assert.False(Fires(100f, 90));
    }

    /// <summary>
    /// The blast is scored from the nearer of his origin and his body's middle, as the game scores it (review r4-hit finding
    /// 1): a burst on the floor 118 u off is 118 u from his feet, inside the 121 u radius, though 123 u from his middle.
    /// </summary>
    [Fact]
    public void AFloorBurstIsMeasuredFromHisFeet()
    {
        var f = new TFField();
        f.Step(TFField.Self(Mid), TFField.Ctf());
        AiVector floor = Mid + new AiVector(118f, 0f, 0f);
        Assert.True(f.Decider.RocketSelfDamage(123f) == 0f, "the control: from his middle it would be past the radius");
        Assert.InRange(f.Decider.RocketSelfDamageAt(floor), 45f, 47f);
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

    /// <summary>A blast past the Soldier's own radius (121) takes nothing; in the air a blast takes stock's 0.6 of it.</summary>
    [Fact]
    public void TheSelfDamageFollowsStocksRadiusFalloffAndAirScale()
    {
        var f = new TFField();
        f.Step(TFField.Self(Mid), TFField.Ctf());
        float near = f.Decider.RocketSelfDamage(0f), edge = f.Decider.RocketSelfDamage(120f), past = f.Decider.RocketSelfDamage(121f);
        var air = new TFField();
        air.Step(new SelfState(Mid, default, default, 200, 0, TFField.Launcher, 4, 20, SelfFlags.Alive, Team: TFField.Red, Class: (int)global::TF2.Shared.TFClass.Soldier), TFField.Ctf());
        Assert.Equal((90f, 0f), (near, past));
        Assert.InRange(air.Decider.RocketSelfDamage(0f), 53.9f, 54.1f);
        Assert.InRange(edge, 45f, 46f);
    }
}
