using SourceSharp.Abi;
using SourceSharp.Shared;

using TF2.Shared;
using TF2.Shared.Econ;

using Xunit;

namespace TF2.Tests.Weapons;

/// <summary>
/// The Sandman's alt-fire (<c>CTFBat_Wood::SecondaryAttack</c> and <c>CanCreateBall</c>, tf_weapon_bat.cpp:255-287,
/// 422-454): a charged bar throws the ball, the item's weapon mode is the door, eyes under water refuse it, and the bar
/// charges in 10 s (<c>InternalGetEffectBarRechargeTime</c>, tf_weapon_bat.h:91).
/// </summary>
public sealed class TFSandmanFacts
{
    private const int Attack2 = (int)InputButtons.Attack2;
    private const string Sandman = "tf_weapon_bat_wood";
    private static int NoCrit => TFWeaponWorld.MeleeSeed(1500, 10000);

    /// <summary>The Sandman's item as its weapon mode names it (44: set_weapon_mode 1).</summary>
    private static AttributeContainer Mode(float mode)
    {
        var item = new AttributeContainer();
        item.Set(AttributeValue.OfFloat(new AttributeDefinition(9144, "attr 9144", TFMeleeBehaviour.BallModeAttribute, AttributeDescriptionFormat.Additive,
                                                                AttributeEffectType.Neutral, false, false, AttributeValueType.Default,
                                                                MergedKeys.Block("x")), mode));
        return item;
    }

    private static (TFWeaponWorld World, WeaponNetState Bat, ViewModelNetState Vm) Armed(float? mode, float meter = 1f)
    {
        var world = new TFWeaponWorld(extras: true);
        if (mode is { } m)
            world.Owners.Items[TFWeaponWorld.Owner] = Mode(m);
        var (w, vm) = world.Armed(Sandman, clip: -1, reserve: 0);
        w.ItemMeter = meter;
        return (world, w, vm);
    }

    /// <summary>A charged bar and the item's mode 1: the alt-fire throws the ball and spends the bar.</summary>
    [Fact]
    public void AChargedSandmanThrowsTheBall()
    {
        var (world, w, vm) = Armed(1f);
        world.Run(w, vm, Attack2, now: 10f, seed: NoCrit);

        Assert.Equal(Sandman, Assert.Single(world.Effects.Projectiles).Weapon);
        Assert.Equal(0f, w.ItemMeter, 4);
    }

    /// <summary>A bat_wood whose item names no weapon mode throws nothing (CanCreateBall's door, :426-429).</summary>
    [Fact]
    public void ABatWoodWithNoModeThrowsNothing()
    {
        var (world, w, vm) = Armed(null);
        world.Run(w, vm, Attack2, now: 10f, seed: NoCrit);

        Assert.Empty(world.Effects.Projectiles);
        Assert.Equal(1f, w.ItemMeter, 4);
    }

    /// <summary>With the thrower's eyes under water no ball goes (:431-432).</summary>
    [Fact]
    public void NoBallWithTheEyesUnderWater()
    {
        var (world, w, vm) = Armed(1f);
        world.Owners.Underwater = true;
        world.Run(w, vm, Attack2, now: 10f, seed: NoCrit);

        Assert.Empty(world.Effects.Projectiles);
    }

    /// <summary>A hook that counts the chain's after-fire calls, as Crit-a-Cola's mark reads them.</summary>
    private sealed class AfterFires : ITFWeaponHook
    {
        public int Calls;

        public int HookOrder => 1_000_000 - 1_000 + 990;

        public void AfterFire(in TFWeaponHookContext weapon, in WeaponAttackContext attack) => Calls++;
    }

    /// <summary>The ball's throw is an attack's tail (stock's OnAttack, :285): the chain's after-fire runs once for it, so Crit-a-Cola's mark lands on a thrown ball.</summary>
    [Fact]
    public void TheBallsThrowRunsTheAfterFire()
    {
        var hook = new AfterFires();
        var world = new TFWeaponWorld(files: WeaponFixtures.WithExtras(WeaponFixtures.ShippedWithClasses()), hooks: [hook]);
        world.Owners.Items[TFWeaponWorld.Owner] = Mode(1f);
        var (w, vm) = world.Armed(Sandman, clip: -1, reserve: 0);
        w.ItemMeter = 1f;
        world.Run(w, vm, Attack2, now: 10f, seed: NoCrit);

        Assert.Single(world.Effects.Projectiles);
        Assert.Equal(1, hook.Calls);
    }

    /// <summary>No room for the ball (the server's trace strikes a wall or a door): no ball, and the bar stays full (CreateBall's NULL, :497-498).</summary>
    [Fact]
    public void NoBallWithNoRoomForIt()
    {
        var (world, w, vm) = Armed(1f);
        world.Effects.BallRoomAnswer = false;
        world.Run(w, vm, Attack2, now: 10f, seed: NoCrit);

        Assert.Empty(world.Effects.Projectiles);
        Assert.Equal(1f, w.ItemMeter, 4);
    }

    /// <summary>The bar's recharge is the bat's 10 s, which the Wrap Assassin's inherits.</summary>
    [Fact]
    public void TheSandmansBarChargesInTenSeconds()
        => Assert.Equal(10f, TFItemMeter.EffectBarSeconds(TFWeaponId.BatWood));
}
