using SourceSharp.Abi;

using SourceSharp.Shared;

using TF2.Shared;

using Xunit;

namespace TF2.Tests.Weapons;

/// <summary>
/// The jars at the machine (<c>CTFJar::PrimaryAttack</c>,
/// <c>tf_weapon_jar.cpp:114-128</c>, the milk its second face): the count
/// gate that is the effect bar, the pool the throw spends and the regen the
/// frame tail runs — over the shipped scripts' clipless purse.
/// </summary>
public sealed class TFJarAttackFacts
{
    private const int Attack = (int)InputButtons.Attack;

    /// <summary>A seed whose gun roll draws no crit: the jars' shot is the plain one here.</summary>
    private static int NoCrit => TFWeaponWorld.GunSeed(200, 10000);

    private static TFWeaponScript JarScript(string name)
    {
        var files = WeaponFixtures.WithExtras(WeaponFixtures.ShippedWithClasses());
        return new TFWeaponScripts(new RecordingLog(), files).Get(name)
            ?? throw new InvalidOperationException($"no script {name}");
    }

    [Fact]
    public void The_jars_run_the_projectile_behaviour()
    {
        Assert.Equal(TFWeaponKind.Projectile, TFWeaponKinds.Of(JarScript("tf_weapon_jar")));
        Assert.Equal(TFWeaponKind.Projectile, TFWeaponKinds.Of(JarScript("tf_weapon_jar_milk")));

        // And the rows the machine reads carry it: the world's catalogue has
        // both, the behaviour key answering the projectile shell.
        var world = new TFWeaponWorld(extras: true);
        Assert.Equal(TFWeaponKinds.Key(TFWeaponKind.Projectile), world.Row("tf_weapon_jar").Behaviour);
        Assert.Equal(TFWeaponKinds.Key(TFWeaponKind.Projectile), world.Row("tf_weapon_jar_milk").Behaviour);
        Assert.NotNull(world.Behaviour("tf_weapon_jar"));
        Assert.NotNull(world.Behaviour("tf_weapon_jar_milk"));
    }

    [Fact]
    public void An_unfinished_regen_refuses_the_throw()
    {
        var world = new TFWeaponWorld(extras: true);
        var (w, vm) = world.Armed("tf_weapon_jar", clip: 0, reserve: 0);
        w.ItemMeter = 0.5f;

        world.Run(w, vm, Attack, 10f, NoCrit);

        // The count is still zero — stock's grant lands at the regen's end,
        // not at the bar's first float — so the machine's empty answer, and
        // the purse the head-of-command restock derives stays empty with it.
        Assert.Empty(world.Effects.Projectiles);
        Assert.Equal(0, w.Reserve);
        Assert.Equal(0, w.Clip);
    }

    [Fact]
    public void A_finished_regen_throws_and_spends_the_pool()
    {
        var world = new TFWeaponWorld(extras: true);
        var (w, vm) = world.Armed("tf_weapon_jar", clip: 0, reserve: 0);
        w.ItemMeter = 1f;

        world.Run(w, vm, Attack, 10f, NoCrit);
        Assert.Equal(0f, w.ItemMeter);
        world.Run(w, vm, 0, 10.1f, NoCrit);

        // The jar's lob, asked of the effects under its own name; the pool
        // spent to empty and the bar with it at the press (FireJar's
        // StartEffectBarRegen), the toss 0.1 s behind it.
        var launch = Assert.Single(world.Effects.Projectiles);
        Assert.Equal("tf_weapon_jar", launch.Weapon);
        Assert.Equal(0, w.Reserve);
        Assert.Equal(10.8f, w.NextPrimaryAttack, 2);
        Assert.Empty(world.Arms.Bullets);
    }

    [Fact]
    public void The_milk_throws_under_its_own_name()
    {
        var world = new TFWeaponWorld(extras: true);
        var (w, vm) = world.Armed("tf_weapon_jar_milk", clip: 0, reserve: 0);
        w.ItemMeter = 1f;

        world.Run(w, vm, Attack, 10f, NoCrit);
        world.Run(w, vm, 0, 10.1f, NoCrit);

        Assert.Equal("tf_weapon_jar_milk", Assert.Single(world.Effects.Projectiles).Weapon);
        Assert.Equal(0, w.Reserve);
    }

    [Fact]
    public void The_bar_refills_over_the_jars_twenty_seconds_and_throws_again()
    {
        var world = new TFWeaponWorld(extras: true);
        var (w, vm) = world.Armed("tf_weapon_jar", clip: 0, reserve: 0);

        // The frame tail's regen at InternalGetEffectBarRechargeTime's 20.1 s
        // (tf_weapon_jar.h:59): idle commands a second apart walk the bar up —
        // the first command stamps and pays nothing, a longer span than the
        // tick's command interval pays nothing either — and the full bar is
        // the count's one again, the next throw waiting on nothing.
        world.Run(w, vm, buttons: 0, now: 10f, seed: NoCrit);
        for (int k = 1; k <= 21; k++)
            world.Run(w, vm, buttons: 0, now: 10f + k, seed: NoCrit);

        Assert.Equal(1f, w.ItemMeter);

        world.Run(w, vm, Attack, 33f, NoCrit);
        world.Run(w, vm, 0, 33.1f, NoCrit);
        Assert.Equal("tf_weapon_jar", Assert.Single(world.Effects.Projectiles).Weapon);
    }

    /// <summary>
    /// The Flying Guillotine is a jar (<c>CTFCleaver : CTFJar</c>): its press
    /// spends the bar to empty with the round, FireJar's StartEffectBarRegen;
    /// and a bar short of its regen gives no round to throw.
    /// </summary>
    [Fact]
    public void The_cleavers_press_spends_its_bar_and_a_short_bar_refuses()
    {
        var world = new TFWeaponWorld(extras: true);
        var (w, vm) = world.Armed("tf_weapon_cleaver", clip: 0, reserve: 1);
        w.ItemMeter = 1f;
        world.Run(w, vm, Attack, 10f, NoCrit);
        Assert.Equal((0f, 0), (w.ItemMeter, w.Reserve));

        var (s, svm) = world.Armed("tf_weapon_cleaver", clip: 0, reserve: 1);
        s.ItemMeter = 0.5f;
        world.Run(s, svm, Attack, 10f, NoCrit);
        world.Run(s, svm, 0, 10.2f, NoCrit);
        Assert.Empty(world.Effects.Projectiles);
    }

    /// <summary>
    /// FireJar's toss think (<c>tf_weapon_jar.cpp:133-137</c>, :163-196): the
    /// press spends the bar and the toss waits 0.1 s — nothing thrown at the
    /// press nor at 10.05, the projectile asked on the command at 10.1 (the
    /// eye the server's launch reads is that command's), and once. The jars
    /// and the cleaver alike.
    /// </summary>
    [Theory]
    [InlineData("tf_weapon_jar")]
    [InlineData("tf_weapon_jar_milk")]
    [InlineData("tf_weapon_cleaver")]
    public void The_toss_leaves_a_tenth_after_the_press(string weapon)
    {
        var world = new TFWeaponWorld(extras: true);
        var (w, vm) = world.Armed(weapon, clip: 0, reserve: 1);
        w.ItemMeter = 1f;

        world.Run(w, vm, Attack, 10f, NoCrit);
        Assert.Empty(world.Effects.Projectiles);
        world.Run(w, vm, 0, 10.05f, NoCrit);
        Assert.Empty(world.Effects.Projectiles);

        world.Run(w, vm, 0, 10.1f, NoCrit);
        Assert.Equal(weapon, Assert.Single(world.Effects.Projectiles).Weapon);
        Assert.Equal(10.1f, Assert.Single(world.Effects.ProjectileTimes), 3);

        world.Run(w, vm, 0, 10.5f, NoCrit);
        Assert.Single(world.Effects.Projectiles);
    }

    /// <summary>
    /// A switch or the death's strip inside the 0.1 s (the arsenal's holster,
    /// which runs on no command) does not swallow the toss nor throw it early:
    /// stock's think outlives the holster, so the toss is handed to the
    /// server's clock for the press's 10.1, owned by the weapon's carrier,
    /// and the shell throws nothing of it after (its latch went with it). A
    /// holster after the toss hands nothing.
    /// </summary>
    [Fact]
    public void A_holster_inside_the_tenth_hands_the_toss_to_the_clock()
    {
        var world = new TFWeaponWorld(extras: true);
        var (w, vm) = world.Armed("tf_weapon_jar", clip: 0, reserve: 1);
        w.ItemMeter = 1f;

        world.Run(w, vm, Attack, 10f, NoCrit);
        world.Behaviour("tf_weapon_jar").Holster(world.Attack(w, vm, 10.05f) with { Command = default });

        Assert.Empty(world.Effects.Projectiles);
        var (weapon, at, owner, _) = Assert.Single(world.Effects.LateTosses);
        Assert.Equal(("tf_weapon_jar", TFWeaponWorld.Owner), (weapon, owner));
        Assert.Equal(10.1f, at, 3);
        world.Run(w, vm, 0, 10.1f, NoCrit);
        world.Run(w, vm, 0, 10.2f, NoCrit);
        Assert.Empty(world.Effects.Projectiles);

        var (late, lvm) = world.Armed("tf_weapon_jar", clip: 0, reserve: 1);
        late.ItemMeter = 1f;
        world.Run(late, lvm, Attack, 20f, NoCrit);
        world.Run(late, lvm, 0, 20.1f, NoCrit);
        world.Behaviour("tf_weapon_jar").Holster(world.Attack(late, lvm, 20.2f) with { Command = default });
        Assert.Single(world.Effects.LateTosses);
    }

    /// <summary>
    /// A handed-off toss plays its sound at the clock's launch, not at the
    /// hand-off: a critting press (the jar's scripted "burst") holstered
    /// inside the tenth leaves the hands silent, and the toss handed carries
    /// the press's crit.
    /// </summary>
    [Fact]
    public void A_handed_toss_plays_no_sound_at_the_hand_off()
    {
        var world = new TFWeaponWorld(extras: true);
        var (w, vm) = world.Armed("tf_weapon_jar", clip: 0, reserve: 1);
        w.ItemMeter = 1f;

        world.Run(w, vm, Attack, 10f, TFWeaponWorld.GunSeed(0, 1));
        world.Behaviour("tf_weapon_jar").Holster(world.Attack(w, vm, 10.05f) with { Command = default });

        Assert.True(Assert.Single(world.Effects.LateTosses).Shot.Critical);
        Assert.DoesNotContain("Weapon_Machete.MissCrit", world.Arms.Sounds);
    }

    /// <summary>
    /// The crit is rolled at the press and carried to the toss: a critting
    /// press throws a critical jar, with no second roll; its sound (the
    /// jar's scripted "burst") plays at the toss, not at the press
    /// (PlayWeaponShootSound in TossJarThink, tf_weapon_jar.cpp:172).
    /// </summary>
    [Fact]
    public void The_presss_crit_is_the_tosss()
    {
        var world = new TFWeaponWorld(extras: true);
        var (w, vm) = world.Armed("tf_weapon_jar", clip: 0, reserve: 1);
        w.ItemMeter = 1f;

        world.Run(w, vm, Attack, 10f, TFWeaponWorld.GunSeed(0, 1));
        Assert.DoesNotContain("Weapon_Machete.MissCrit", world.Arms.Sounds);
        world.Run(w, vm, 0, 10.1f, NoCrit);

        Assert.True(Assert.Single(world.Effects.Projectiles).Shot.Critical);
        Assert.Contains("Weapon_Machete.MissCrit", world.Arms.Sounds);
    }
}
