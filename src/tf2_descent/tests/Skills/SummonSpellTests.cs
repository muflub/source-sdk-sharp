using SourceSharp.Abi;

using TF2.Descent.Rules;
using TF2.Descent.Rules.Content;
using TF2.Descent.Rules.Robots;
using TF2.Descent.Rules.Skills;
using TF2.Descent.Server.Skills;

using Xunit;

using static TF2.Descent.Tests.Skills.SkillContent;

namespace TF2.Descent.Tests.Skills;

/// <summary>
/// The <c>summon</c> primitive and the stock spellbook's two summons (plan_descent_logic 8.6, the coordinator's ruling of
/// 2026-12-05): a summon's data (its robot template, count, lifetime, scale, range) in spells.json, the binder raising
/// it through the horde at the aim's mark, and Skeleton Horde's and Summon Monoculus' stock numbers
/// (tf_weapon_spellbook.cpp, zombie.cpp, eyeball_boss.cpp and its behaviours in the Valve clone).
/// </summary>
public sealed class SummonSpellTests
{
    private static readonly TF2DescentRules Rules = new();

    /// <summary>A level 2 Soldier with Smarts 10, one tome of <paramref name="spell"/> read, slotted in 1, mana full, at the origin.</summary>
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

    //-------------------------------------------------------------------------
    // The primitive's data
    //-------------------------------------------------------------------------

    [Fact]
    public void A_summon_carries_its_robot_template_and_numbers_from_spells_json()
    {
        var e = Assert.Single(Rules.Content.Spells["skeleton_horde"].Effect);

        Assert.Equal((Primitive.Summon, "skeleton"), (e.Primitive, e.Template));
        Assert.Equal((3.0, 30.0, 0.0, 1000.0), (e.At("count", 1), e.At("duration", 1), e.At("scale", 1), e.At("range", 1)));
    }

    [Fact]
    public void A_summon_without_a_template_is_a_load_error()
    {
        var errors = Errors(Planted(ContentTables.Spells, t => Row(t, "skeleton_horde")["effect"]![0]!.AsObject().Remove("template")));

        var e = Assert.Single(errors);
        Assert.Equal((ContentTables.Spells, "skeleton_horde", ContentRule.Malformed), (e.Table, e.Row, e.Rule));
    }

    [Fact]
    public void A_summons_template_must_be_a_robot()
    {
        var errors = Errors(Planted(ContentTables.Spells, t => Row(t, "skeleton_horde")["effect"]![0]!["template"] = "zombie"));

        var e = Assert.Single(errors);
        Assert.Equal((ContentTables.Spells, "skeleton_horde", ContentRule.DanglingReference), (e.Table, e.Row, e.Rule));
    }

    [Fact]
    public void A_template_on_another_primitive_is_a_load_error()
    {
        var errors = Errors(Planted(ContentTables.Spells, t => Row(t, "teleport")["effect"]![1]!["template"] = "skeleton"));

        var e = Assert.Single(errors);
        Assert.Equal((ContentTables.Spells, "teleport", ContentRule.Malformed), (e.Table, e.Row, e.Rule));
    }

    //-------------------------------------------------------------------------
    // The binder
    //-------------------------------------------------------------------------

    [Fact]
    public void Skeleton_horde_raises_stocks_three_skeletons_for_thirty_seconds_for_its_caster()
    {
        var rig = Caster("skeleton_horde");

        Cast(rig);

        var call = Assert.Single(rig.Summoned.Calls);
        // Three skeleton grenades from the burst (:2149-2154), each raising a skeleton living 30 s (:2061).
        Assert.Equal((SkillRig.Index, "skeleton", 3, 30.0, (double?)null), (call.Summoner, call.Template, call.Count, call.Seconds, call.Scale));
    }

    [Fact]
    public void Summon_monoculus_raises_one_monoculus_for_stocks_eight_seconds()
    {
        var rig = Caster("summon_monoculus");

        Cast(rig);

        var call = Assert.Single(rig.Summoned.Calls);
        // One boss at the contact point (:2351), a spell's living tf_eyeball_boss_lifetime_spell, 8 s (eyeball_boss.cpp:34,
        // eyeball_boss_idle.cpp:25).
        Assert.Equal(("monoculus", 1, 8.0), (call.Template, call.Count, call.Seconds));
    }

    [Fact]
    public void A_summon_rises_at_the_aims_mark_pulled_out_of_the_wall()
    {
        var rig = Caster("skeleton_horde");
        rig.World.NextTrace = new TraceResult(true, 0.5f, new Vector(500f, 0f, 64f), new Vector(-1f, 0f, 0f), EntityHandle.None);

        Cast(rig);

        Assert.Equal(new Vector(500f - TeleportBinder.PullOut, 0f, 64f), Assert.Single(rig.Summoned.Calls).At);
    }

    [Fact]
    public void A_summon_with_no_range_rises_a_few_steps_ahead()
    {
        var world = new SkillRig.FakeWorld();
        var hero = new EntityHandle(0x0001_0003u);
        world.Origins[hero] = new Vector(10f, 20f, 0f);

        Assert.Equal(new Vector(10f + SummonBinder.Ahead, 20f, 0f), SummonBinder.Where(world, hero, 0));
    }

    [Fact]
    public void A_mark_no_hull_fits_steps_aside()
    {
        var world = new SkillRig.FakeWorld();
        var hero = new EntityHandle(0x0001_0003u);
        world.NextTrace = new TraceResult(true, 0.5f, new Vector(500f, 0f, 64f), new Vector(-1f, 0f, 0f), EntityHandle.None);
        world.Solid.Add(new Vector(450f, 0f, 64f));

        Assert.Equal(new Vector(450f, -SummonBinder.AsideStep, 64f), SummonBinder.Where(world, hero, 1000));   // the aim's right is -y
    }

    [Fact]
    public void A_mark_hemmed_in_on_three_sides_steps_back_along_the_aim()
    {
        var world = new SkillRig.FakeWorld();
        var hero = new EntityHandle(0x0001_0003u);
        world.NextTrace = new TraceResult(true, 0.5f, new Vector(500f, 0f, 64f), new Vector(-1f, 0f, 0f), EntityHandle.None);
        world.Solid.UnionWith([new Vector(450f, 0f, 64f), new Vector(450f, -SummonBinder.AsideStep, 64f), new Vector(450f, SummonBinder.AsideStep, 64f)]);

        Assert.Equal(new Vector(450f - TeleportBinder.BackStep, 0f, 64f), SummonBinder.Where(world, hero, 1000));
    }

    /// <summary>A mark at (450, 0, 64) with <paramref name="who"/> standing on it.</summary>
    private static Vector LandingBeside(EntityHandle who, bool hero)
    {
        var world = new SkillRig.FakeWorld();
        var caster = new EntityHandle(0x0001_0003u);
        world.NextTrace = new TraceResult(true, 0.5f, new Vector(500f, 0f, 64f), new Vector(-1f, 0f, 0f), EntityHandle.None);
        world.Origins[who] = new Vector(440f, 10f, 64f);
        world.Hurtable.Add(who);
        if (hero)
            world.Team[who] = 2;
        Vector at = SummonBinder.Where(world, caster, 1000);
        Assert.True((at - world.Origins[who]).Length > SummonBinder.ClearRadius, $"rose at {at}, inside {world.Origins[who]}'s reach");
        return at;
    }

    [Fact]
    public void A_summons_does_not_rise_inside_a_robot_standing_on_the_mark() => LandingBeside(new EntityHandle(0x0004_0000u | 77), hero: false);

    [Fact]
    public void A_summons_does_not_rise_inside_a_hero_standing_on_the_mark() => LandingBeside(new EntityHandle(0x0001_0005u), hero: true);

    //-------------------------------------------------------------------------
    // The creatures' stock numbers on their robot templates
    //-------------------------------------------------------------------------

    [Fact]
    public void A_skeleton_is_stocks_skeleton_on_a_melee_robot()
    {
        var t = Rules.Robots.Template("skeleton");
        var a = Rules.Attacks.Of(t);

        // zombie.cpp: health 50 (:160-162), attack damage 30 and range 50 (:62-63), run speed 300 (:619-622); its swing
        // every 0.8 to 1.2 s (zombie_attack.cpp:236), here their middle; the skeleton_sniper model's class.
        Assert.Equal(("sniper", "melee", 50.0, 30.0, 300.0, 50.0, 0.0), (t.Class, t.Family, t.Life, t.Damage, t.Speed, t.Reach, t.Xp));
        Assert.Equal((1.0, 1.0), (t.ScaleMin, t.ScaleMax));
        Assert.Equal((RobotAttackKind.Melee, 1.0, "bullet"), (a.Kind, a.IntervalSeconds, a.DamageType));
    }

    [Fact]
    public void A_monoculus_is_stocks_rockets_on_a_giant_soldier()
    {
        var t = Rules.Robots.Template("monoculus");
        var a = Rules.Attacks.Of(t);

        // A spell's Monoculus is always enraged (eyeball_boss.h:302-305): three rockets (eyeball_boss_launch_rockets.cpp:28-30),
        // 0.3 s apart (:105), of 50 (:109) at full speed 1100 (:112-113); the next volley after the notice's 0.25 s
        // (eyeball_boss_notice.cpp:16) and the launch's 0.25 s delay (:30); it flies at 250 (eyeball_boss.cpp:36).
        Assert.Equal(("soldier", "giant", 50.0, 250.0, 0.0), (t.Class, t.Size, t.Damage, t.Speed, t.Xp));
        Assert.Equal((RobotAttackKind.Projectile, "tf_projectile_rocket", 1100.0, 3, 0.3, 0.5), (a.Kind, a.Projectile, a.Speed, a.Clip, a.IntervalSeconds, a.ReloadSeconds));
    }

    [Fact]
    public void Each_summon_has_a_tome()
    {
        Assert.Equal("skeleton_horde", Rules.Content.Consumables.Tome("tome_skeleton_horde")?.Spell);
        Assert.Equal("summon_monoculus", Rules.Content.Consumables.Tome("tome_summon_monoculus")?.Spell);
    }
}
