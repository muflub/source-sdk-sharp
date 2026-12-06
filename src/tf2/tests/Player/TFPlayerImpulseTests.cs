using SourceSharp.Abi;

using TF2.Server.Player;
using TF2.Shared;
using TF2.Shared.Conditions;
using TF2.Shared.Econ;
using TF2.Shared.Player;
using TF2.Tests.Combat;

using Xunit;

namespace TF2.Tests.Player;

/// <summary>
/// <c>CTFPlayer::ApplyAbsVelocityImpulse</c> (tf_player.cpp:3339-3363) as the core's player impulse rule
/// (<see cref="TFPlayerImpulse"/>): the aiming Sniper's brace, the tiny player's double push, the parachute's
/// wider push; one fact an arm.
/// </summary>
public sealed class TFPlayerImpulseTests
{
    private static readonly Vector Push = new(300f, -100f, 400f);

    private static (TFPlayerImpulse Rule, CombatRig Rig) Make()
    {
        var rig = new CombatRig();
        return (new TFPlayerImpulse(rig.Players, rig.Conditions, new AttributeHooks(), rig.Owners), rig);
    }

    /// <summary>One worn item's word on the player's own manager, where stock's player hooks walk.</summary>
    private static AttributeContainer Worn(int defindex, string attributeClass, AttributeDescriptionFormat format, float value)
    {
        var manager = new AttributeContainer(null, AttributeProviderType.Generic);
        manager.Set(AttributeValue.OfFloat(new AttributeDefinition(
            defindex, attributeClass, attributeClass, format,
            AttributeEffectType.Neutral, false, false, AttributeValueType.Default, MergedKeys.Block("w")), value));
        return manager;
    }

    private static void Near(Vector expected, Vector actual)
    {
        Assert.Equal(expected.X, actual.X, 3f);
        Assert.Equal(expected.Y, actual.Y, 3f);
        Assert.Equal(expected.Z, actual.Z, 3f);
    }

    [Fact]
    public void A_plain_players_impulse_lands_whole()
    {
        var (rule, _) = Make();

        Near(Push, rule.Impulse(CombatRig.Victim, Push));
    }

    [Fact]
    public void A_tiny_player_takes_twice_the_impulse()
    {
        // :3348-3351: TF_COND_HALLOWEEN_TINY, not in a kart, doubles the scale.
        var (rule, rig) = Make();
        rig.VictimState.SetConditions(TFCondMask.Of(TFCond.HalloweenTiny));

        Near(Push * 2f, rule.Impulse(CombatRig.Victim, Push));
    }

    [Fact]
    public void A_tiny_player_in_a_kart_takes_it_whole()
    {
        var (rule, rig) = Make();
        rig.VictimState.SetConditions(TFCondMask.Of([TFCond.HalloweenTiny, TFCond.HalloweenKart]));

        Near(Push, rule.Impulse(CombatRig.Victim, Push));
    }

    [Fact]
    public void An_aiming_sniper_takes_it_through_his_worn_scale()
    {
        // :3344-3346: a Sniper in TF_COND_AIMING, through the player's own mult_aiming_knockback_resistance.
        var (rule, rig) = Make();
        rig.VictimState.PlayerClass = (int)TFClass.Sniper;
        rig.VictimState.SetConditions(TFCondMask.Of(TFCond.Aiming));
        rig.Owners.Managers[CombatRig.Victim.EntryIndex] = Worn(9103, "mult_aiming_knockback_resistance", AttributeDescriptionFormat.Percentage, 0.5f);

        Near(Push * 0.5f, rule.Impulse(CombatRig.Victim, Push));
    }

    [Fact]
    public void The_brace_needs_the_class_and_the_aim()
    {
        var (rule, rig) = Make();
        rig.VictimState.SetConditions(TFCondMask.Of(TFCond.Aiming));
        rig.Owners.Managers[CombatRig.Victim.EntryIndex] = Worn(9103, "mult_aiming_knockback_resistance", AttributeDescriptionFormat.Percentage, 0.5f);
        Near(Push, rule.Impulse(CombatRig.Victim, Push));

        rig.VictimState.PlayerClass = (int)TFClass.Sniper;
        rig.VictimState.SetConditions(default);
        Near(Push, rule.Impulse(CombatRig.Victim, Push));
    }

    [Fact]
    public void An_open_parachute_widens_the_horizontal_push_by_half()
    {
        // :3354-3360: x and y by 1.5, z whole.
        var (rule, rig) = Make();
        rig.VictimState.SetConditions(TFCondMask.Of(TFCond.ParachuteActive));

        Near(new Vector(450f, -150f, 400f), rule.Impulse(CombatRig.Victim, Push));
    }

    [Fact]
    public void Something_that_is_no_tf_player_is_left_alone()
    {
        var (rule, _) = Make();

        Near(Push, rule.Impulse(new EntityHandle(0x0001_0040u), Push));
    }
}
