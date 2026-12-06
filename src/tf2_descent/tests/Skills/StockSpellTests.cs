using SourceSharp.Abi;
using SourceSharp.Shared;

using TF2.Descent.Rules.Skills;
using TF2.Descent.Server.Skills;
using TF2.Server.Projectiles;
using TF2.Shared;

using Xunit;

namespace TF2.Descent.Tests.Skills;

/// <summary>
/// The stock spellbook's spells as Descent tomes (plan_descent_logic §8.6, R5 2026-12-05):
/// each read, slotted and cast at rank 1 through the runtime over the fake world, and what its
/// primitives are asked to do, against the stock numbers it ports (tf_weapon_spellbook.cpp
/// unless named). Skeleton Horde and Monoculus summon creatures the port has no allied form
/// of, and are left out (§8.6).
/// </summary>
public sealed class StockSpellTests
{
    private static readonly EntityHandle Robot = new(0x0004_0000u | 77);
    private static readonly EntityHandle FarRobot = new(0x0004_0000u | 78);

    /// <summary>A level 2 Soldier with Smarts 10 (rank 1's requirement), one tome of <paramref name="spell"/> read, slotted in 1, mana full.</summary>
    private static SkillRig Caster(string spell)
    {
        var rig = new SkillRig();
        var hero = rig.Join(level: 2);
        Assert.True(hero.Apply(s => rig.Heroes.Rules.Heroes.Spend(s, "smarts", 5).Sheet).Ok);
        Assert.True(hero.Apply(s => rig.Heroes.Rules.Spells.ReadTome(s, spell).Sheet).Ok);
        rig.Slot(1, spell);
        hero.SetMana(1000);
        rig.World.Origins[hero.Player] = default;
        return rig;
    }

    private static void Cast(SkillRig rig)
    {
        var use = rig.Runtime.Press(SkillRig.Index, 1);
        Assert.True(use.Kind == SkillUseKind.Cast, $"{use.Kind} {use.Refusal}");
    }

    private static ResolvedEffect Resolved(SkillRig rig, string spell, int effect) =>
        rig.Heroes.Rules.Spells.Resolve(rig.Hero().Sheet!, rig.Hero().Stats!, spell, 1).Effects[effect];

    [Fact]
    public void Bats_flies_a_rocket_worth_stocks_40_burn_and_10_blast()
    {
        var rig = Caster("bats");

        Cast(rig);

        var shot = Assert.Single(rig.World.Spawned);
        Assert.Equal(TFProjectileEntityNames.Rocket, shot.ClassName);   // blast: its burst reaches the swarm's radius
        Assert.Equal(50, rig.Heroes.Rules.Content.Spells["bats"].Effect[0].At("damage", 1));   // 40 (:1966-1969) + 10 (:1907)
        Assert.Equal((float)Resolved(rig, "bats", 0)["damage"], shot.Damage, 3);
    }

    [Fact]
    public void Bats_hits_stun_and_throw_up_for_half_a_second_and_bleed_for_three()
    {
        var rig = Caster("bats");

        Cast(rig);

        // StunPlayer( 0.5 ) (:1937) beside the push up (:1945); MakeBleed( 3 ) (:1952): both ride the rocket's hits.
        var onHit = rig.Casters.Of(SkillRig.Index)!.LastCast["bats"].OnHit;
        Assert.Equal([(0.5, "stun,knock_up"), (3.0, "bleed")], onHit.Select(e => (e["duration"], string.Join(',', e.Conditions))));
    }

    [Fact]
    public void Overheal_heals_50_at_once_then_30_a_second_for_3_seconds_and_shields_for_a_second()
    {
        var rig = Caster("overheal");

        Cast(rig);
        rig.RunSeconds(2.5);

        // TakeHealth( 50 ) (:1318); TF_COND_HALLOWEEN_QUICK_HEAL for 3 s (:1323) heals 30 a second
        // (tf_player_shared.cpp:5238); TF_COND_INVULNERABLE_USER_BUFF for 1 s (:1322).
        Assert.Equal([50f, 30f, 30f, 30f], rig.World.Heals.Select(h => h.Amount));
        Assert.Contains((rig.Hero().Player, TFCond.InvulnerableUserBuff, 1f), rig.World.Added);
    }

    [Fact]
    public void Overheal_shoves_robots_within_250_away_by_300()
    {
        var rig = Caster("overheal");
        rig.World.Hurtable.AddRange([Robot, FarRobot]);
        rig.World.Origins[Robot] = new Vector(0, 200, 0);
        rig.World.Origins[FarRobot] = new Vector(0, 300, 0);

        Cast(rig);

        // UTIL_EntitiesInSphere( origin, 250 ) (:1291); ApplyAbsVelocityImpulse( vecDir * 300 ) (:1334).
        Assert.Equal([(Robot, new Vector(0, 300, 0), "overheal")], rig.Robots.Shoves);
    }

    [Fact]
    public void Stealth_heals_40_and_stealths_the_hero_for_8_seconds()
    {
        var rig = Caster("stealth");

        Cast(rig);

        // TakeHealth( 40 ) (:1449); TF_COND_STEALTHED_USER_BUFF for 8 s (:1451).
        Assert.Equal([40f], rig.World.Heals.Select(h => h.Amount));
        Assert.Contains((rig.Hero().Player, TFCond.StealthedUserBuff, 8f), rig.World.Added);
    }

    [Fact]
    public void Shadow_leap_heals_30_and_moves_the_hero_to_the_aims_mark()
    {
        var rig = Caster("teleport");
        rig.World.NextTrace = new TraceResult(true, 0.2f, new Vector(600, 0, 64), new Vector(-1, 0, 0), EntityHandle.None);

        Cast(rig);

        // TakeHealth( 30 ) (:2677); the landing pulled out of the wall by 50 (:2684).
        Assert.Equal([30f], rig.World.Heals.Select(h => h.Amount));
        Assert.Equal([(rig.Hero().Player, new Vector(550, 0, 64))], rig.World.Teleports);
        Assert.Contains(rig.World.Shown, s => s.Particle == "eyeboss_tp_player");   // :2741
    }

    [Fact]
    public void Minify_heals_100_and_speeds_the_hero_with_an_air_jump_for_20_seconds()
    {
        var rig = Caster("athletic");

        Cast(rig);

        // TakeHealth( 100 ) (:1436); TF_COND_HALLOWEEN_SPEED_BOOST for 20 s (:1440), which adds
        // TF_COND_SPEED_BOOST (tf_player_shared.cpp:5211) and lets the hero air dash (:12845).
        Assert.Equal([100f], rig.World.Heals.Select(h => h.Amount));
        Assert.Contains((rig.Hero().Player, TFCond.SpeedBoost, 20f), rig.World.Added);
        Assert.Contains((rig.Hero().Player, TFCond.HalloweenSpeedBoost, 20f), rig.World.Added);
    }

    [Fact]
    public void Meteor_shower_drops_30_fireballs_of_50_over_4_seconds_within_200_of_the_mark()
    {
        var rig = Caster("meteor_shower");
        var mark = new Vector(800, 0, 0);
        rig.World.NextTrace = new TraceResult(true, 0.2f, mark, new Vector(0, 0, 1), EntityHandle.None);
        int start = rig.World.Tick;

        Cast(rig);
        rig.RunSeconds(5);

        // 4 s (:2455) of a think each 0.2 s (:2502) dropping 1 or 2 (:2479): 30 on average; each a
        // fireball of 50 (:2527) bursting over 200 (:1557), within 200 of the impact (:2475).
        var effect = rig.Heroes.Rules.Content.Spells["meteor_shower"].Effect[0];
        Assert.Equal(50, effect.At("damage", 1));
        Assert.Equal(30, rig.World.Blasts.Count);
        Assert.All(rig.World.Blasts, b =>
        {
            Assert.Equal(200f, b.Radius);
            Assert.InRange((b.At - mark).Length, 0f, 200f);
        });
        Assert.InRange(rig.World.Blasts.Max(b => b.Tick) - rig.World.Blasts.Min(b => b.Tick), rig.Binders.Ticks(3.8), rig.Binders.Ticks(4));
        Assert.True(rig.World.Blasts.Min(b => b.Tick) > start);   // the first falls after its drop, not at the cast
    }
}
