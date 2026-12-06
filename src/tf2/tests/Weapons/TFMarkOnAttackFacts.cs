using SourceSharp.Abi;
using SourceSharp.Shared;

using TF2.Server.Weapons;
using TF2.Shared;
using TF2.Shared.Conditions;
using TF2.Shared.Econ;

using Xunit;

namespace TF2.Tests.Weapons;

/// <summary>
/// Crit-a-Cola's drawback (<c>CTFPlayerShared::OnAttack</c>, tf_player_shared.cpp:4644-4655): an attack under the
/// energy buff marks the attacker for death, silently, for the player's <c>mod_mark_attacker_for_death</c> seconds.
/// </summary>
public sealed class TFMarkOnAttackFacts
{
    private const int Attack = (int)InputButtons.Attack;
    private const string Scattergun = "tf_weapon_scattergun";

    /// <summary>The drink's attribute as the schema defines it (814, value_is_percentage: the walk multiplies its base 1).</summary>
    private static AttributeContainer Cola(float seconds)
    {
        var item = new AttributeContainer();
        item.Set(AttributeValue.OfFloat(new AttributeDefinition(9163, "attr 9163", TFMarkOnAttackHook.Attribute, AttributeDescriptionFormat.Percentage,
                                                                AttributeEffectType.Negative, false, false, AttributeValueType.Default,
                                                                MergedKeys.Block("x")), seconds));
        return item;
    }

    /// <summary>The owner's conditions, energy buffed or not, and its manager carrying the drink's <paramref name="seconds"/> (none: no drink).</summary>
    private static (TFWeaponWorld World, TFConditions Conds) Owner(bool buffed, float? seconds)
    {
        var world = new TFWeaponWorld(new TFMarkOnAttackHook(new AttributeHooks()));
        var conds = new TFConditions(authoritative: true, new TFCondHolder());
        world.Owners.Conditions[TFWeaponWorld.Owner] = conds;
        if (seconds is { } s)
            world.Owners.Managers[TFWeaponWorld.Owner] = Cola(s);
        if (buffed)
            conds.Add(TFCond.EnergyBuff);
        return (world, conds);
    }

    private static void Fire(TFWeaponWorld world)
    {
        var (w, vm) = world.Armed(Scattergun, clip: 6, reserve: 32);
        world.Run(w, vm, Attack, now: 10f, seed: TFWeaponWorld.GunSeed(200, 10000));
    }

    /// <summary>A shot under Crit-a-Cola's buff marks the shooter for death, silently, for the drink's 5 s.</summary>
    [Fact]
    public void AShotUnderTheColasBuffMarksTheShooterForFiveSeconds()
    {
        var (world, conds) = Owner(buffed: true, seconds: 5f);
        Fire(world);
        Assert.True(conds.Has(TFCond.MarkedfordeathSilent), "not marked");
        Assert.Equal(5f, conds.Duration(TFCond.MarkedfordeathSilent), 3);
    }

    /// <summary>The same shot with no energy buff marks nothing: the drawback is the buff's.</summary>
    [Fact]
    public void AShotWithNoBuffMarksNobody()
    {
        var (world, conds) = Owner(buffed: false, seconds: 5f);
        Fire(world);
        Assert.False(conds.Has(TFCond.MarkedfordeathSilent));
    }

    /// <summary>Buffed with no drink's attribute on the player (the Steak's, the Carbine's buff): the walk answers its base 1, no mark.</summary>
    [Fact]
    public void ABuffWithNoColaMarksNobody()
    {
        var (world, conds) = Owner(buffed: true, seconds: null);
        Fire(world);
        Assert.False(conds.Has(TFCond.MarkedfordeathSilent));
    }
}
