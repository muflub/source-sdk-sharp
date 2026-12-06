using System.Text.Json.Nodes;

using SourceSharp.Abi;
using SourceSharp.Shared;

using TF2.Descent.Rules.Content;
using TF2.Descent.Rules.Skills;
using TF2.Descent.Server.Skills;
using TF2.Shared;

using Xunit;

using static TF2.Descent.Tests.Skills.SkillContent;

namespace TF2.Descent.Tests.Skills;

/// <summary>
/// What the stock spellbook's spells needed of the primitives (plan_descent_logic §8.6, R5
/// 2026-12-05): <c>teleport</c> (the transpose teleport's landing), <c>push</c> (the overheal's
/// knockback), an <c>area_burst</c> spread over a <c>duration</c> (the meteor shower), the
/// player words <c>stealth</c>, <c>speed_boost</c> and <c>air_dash</c>, and an effect's
/// particle and sound shown where it goes off; each binder against the fake world.
/// </summary>
public sealed class SpellPrimitiveTests
{
    private static readonly EntityHandle Robot = new(0x0004_0000u | 77);
    private static readonly EntityHandle FarRobot = new(0x0004_0000u | 78);

    private static ResolvedEffect Effect(Primitive primitive, string? target, IReadOnlyDictionary<string, double> numbers,
                                         IReadOnlyList<string>? conditions = null)
    {
        var spec = Primitives.Of(primitive);
        var ps = spec.Optional.ToDictionary(kv => kv.Key, kv => kv.Value);
        foreach (var r in spec.Required)
            ps[r] = 0;
        foreach (var (k, v) in numbers)
            ps[k] = v;
        return new ResolvedEffect(primitive, null, target, null, ps, [], conditions ?? [], null);
    }

    private static SkillCast Cast(SkillRig rig, IReadOnlyList<ResolvedEffect> effects)
    {
        var def = rig.Heroes.Rules.Spells.AsSkill("fireball");
        var skill = new ResolvedSkill("fireball", 1, 1, 0, 0, 0, effects);
        return new SkillCast(SkillRig.Index, rig.Hero().Player, def, skill, 0, rig.World.Tick, []);
    }

    private static void Fire(SkillRig rig, ResolvedEffect effect) =>
        rig.Binders.Of(effect.Primitive)!.Fire(rig.Casters.Of(SkillRig.Index)!, Cast(rig, [effect]), effect);

    private static SkillRig Rig()
    {
        var rig = new SkillRig();
        rig.Join(level: 2);
        return rig;
    }

    private static ResolvedEffect Teleport(double range = 1500) =>
        Effect(Primitive.Teleport, "point", new Dictionary<string, double> { ["range"] = range });

    //-------------------------------------------------------------------------
    // teleport
    //-------------------------------------------------------------------------

    [Fact]
    public void A_teleport_lands_the_hero_at_the_mark_pulled_out_of_the_surface()
    {
        var rig = Rig();
        // The aim (eyes at 0,0,64, looking +x) strikes a wall at x 400 facing back down the aim.
        rig.World.NextTrace = new TraceResult(true, 0.3f, new Vector(400, 0, 64), new Vector(-1, 0, 0), EntityHandle.None);

        Fire(rig, Teleport());

        // stock's landing: endpos + plane.normal * 50 (tf_weapon_spellbook.cpp:2684)
        Assert.Equal([(rig.Hero().Player, new Vector(350, 0, 64))], rig.World.Teleports);
    }

    [Fact]
    public void A_teleport_with_no_room_at_the_mark_steps_back_along_the_aim()
    {
        var rig = Rig();
        rig.World.NextTrace = new TraceResult(true, 0.3f, new Vector(400, 0, 64), new Vector(-1, 0, 0), EntityHandle.None);
        rig.World.Solid.Add(new Vector(350, 0, 64));

        Fire(rig, Teleport());

        Assert.Equal([(rig.Hero().Player, new Vector(350 - TeleportBinder.BackStep, 0, 64))], rig.World.Teleports);
    }

    [Fact]
    public void A_teleport_with_no_room_anywhere_leaves_the_hero_where_he_is()
    {
        var rig = Rig();
        rig.World.NextTrace = new TraceResult(true, 0.3f, new Vector(400, 0, 64), new Vector(-1, 0, 0), EntityHandle.None);
        for (int k = 0; k <= TeleportBinder.BackSteps; k++)
            rig.World.Solid.Add(new Vector(350 - TeleportBinder.BackStep * k, 0, 64));

        Fire(rig, Teleport());

        Assert.Empty(rig.World.Teleports);
        Assert.Equal(TeleportBinder.BackSteps + 1, rig.World.HullAsks.Count);
    }

    [Fact]
    public void A_teleport_that_strikes_nothing_lands_at_the_end_of_its_range()
    {
        var rig = Rig();

        Fire(rig, Teleport(range: 1000));

        Assert.Equal([(rig.Hero().Player, new Vector(1000, 0, 64))], rig.World.Teleports);
    }

    [Fact]
    public void A_teleports_particle_goes_off_where_the_hero_left()
    {
        var rig = Rig();
        rig.World.Origins[rig.Hero().Player] = new Vector(10, 20, 0);
        var effect = Teleport() with { Particle = "eyeboss_tp_player", Sound = "Halloween.spell_teleport" };

        Fire(rig, effect);

        Assert.Equal([("eyeboss_tp_player", "Halloween.spell_teleport", new Vector(10, 20, 0), EntityHandle.None)], rig.World.Shown);
    }

    //-------------------------------------------------------------------------
    // push
    //-------------------------------------------------------------------------

    [Fact]
    public void A_push_shoves_each_robot_within_its_radius_away_from_the_hero()
    {
        var rig = Rig();
        rig.World.Hurtable.AddRange([Robot, FarRobot]);
        rig.World.Origins[Robot] = new Vector(100, 0, 0);
        rig.World.Origins[FarRobot] = new Vector(400, 0, 0);

        Fire(rig, Effect(Primitive.Push, "enemies", new Dictionary<string, double> { ["radius"] = 250, ["impulse"] = 300 }));

        var shove = Assert.Single(rig.Robots.Shoves);
        Assert.Equal((Robot, new Vector(300, 0, 0), "fireball"), shove);
    }

    [Fact]
    public void A_pushed_enemy_player_is_launched_away_and_lifted()
    {
        var rig = Rig();
        var enemy = SkillRig.PlayerOf(5);
        rig.World.Team[enemy] = (int)TFTeam.Blue;
        rig.World.Hurtable.Add(enemy);
        rig.World.Origins[enemy] = new Vector(0, 100, 0);

        Fire(rig, Effect(Primitive.Push, "enemies", new Dictionary<string, double> { ["radius"] = 250, ["impulse"] = 300, ["lift"] = 50 }));

        Assert.Equal([(enemy, new Vector(0, 300, 50))], rig.World.Pushes);
        Assert.Empty(rig.Robots.Shoves);
    }

    //-------------------------------------------------------------------------
    // a shower
    //-------------------------------------------------------------------------

    [Fact]
    public void A_burst_with_a_duration_lands_its_shells_one_after_another_across_it()
    {
        var rig = Rig();
        int start = rig.World.Tick;

        Fire(rig, Effect(Primitive.AreaBurst, "enemies",
            new Dictionary<string, double> { ["damage"] = 50, ["radius"] = 200, ["count"] = 4, ["area"] = 400, ["duration"] = 2 }));
        rig.RunSeconds(2);

        // shell i of 4 at 2 x i / 4 seconds: 0, 0.5, 1 and 1.5 s, in ticks of 0.015 s
        Assert.Equal([start, start + rig.Binders.Ticks(0.5), start + rig.Binders.Ticks(1), start + rig.Binders.Ticks(1.5)],
            rig.World.Blasts.Select(b => b.Tick));
    }

    [Fact]
    public void A_showers_shells_scatter_over_the_area_inside_its_disc()
    {
        var points = Enumerable.Range(0, 30).Select(i => AreaBurstBinder.Disc(i, 30, 400)).ToList();

        Assert.All(points, p => Assert.InRange(p.Length, 0f, 200f));
        Assert.Equal(30, points.Distinct().Count());
        Assert.Contains(points, p => p.Length < 100f);   // not a ring: some fall near the middle
        Assert.Contains(points, p => p.Length > 180f);
    }

    [Fact]
    public void A_burst_with_no_duration_keeps_its_shells_on_the_ring_at_once()
    {
        var rig = Rig();
        rig.World.Origins[rig.Hero().Player] = default;

        Fire(rig, Effect(Primitive.AreaBurst, "enemies",
            new Dictionary<string, double> { ["damage"] = 50, ["radius"] = 120, ["count"] = 6, ["area"] = 300 }));

        Assert.Equal(6, rig.World.Blasts.Count);
        Assert.All(rig.World.Blasts, b => Assert.Equal(150f, b.At.Length, 2));
    }

    //-------------------------------------------------------------------------
    // the player words, the show
    //-------------------------------------------------------------------------

    [Theory]
    [InlineData("stealth", TFCond.StealthedUserBuff)]   // CastSelfStealth, tf_weapon_spellbook.cpp:1451
    [InlineData("speed_boost", TFCond.SpeedBoost)]      // OnAddHalloweenSpeedBoost, tf_player_shared.cpp:5211
    [InlineData("air_dash", TFCond.HalloweenSpeedBoost)] // CanAirDash, tf_player_shared.cpp:12845
    [InlineData("tiny", TFCond.HalloweenTiny)]          // CastSelfSpeedBoost, tf_weapon_spellbook.cpp:1439
    public void A_buffs_spell_word_puts_its_TF_condition_on_the_hero_for_its_duration(string word, TFCond cond)
    {
        var rig = Rig();

        Fire(rig, Effect(Primitive.Buff, "self", new Dictionary<string, double> { ["duration"] = 8 }, [word]));

        Assert.Contains((rig.Hero().Player, cond, 8f), rig.World.Added);
    }

    [Fact]
    public void An_effects_particle_names_the_casters_team_and_rides_him()
    {
        var rig = Rig();
        var effect = Effect(Primitive.Heal, "self", new Dictionary<string, double> { ["amount"] = 40 }) with
        {
            Particle = "spell_overheal_{team}",
            Sound = "Halloween.spell_overheal",
        };

        Fire(rig, effect);

        var shown = Assert.Single(rig.World.Shown);
        Assert.Equal(("spell_overheal_red", "Halloween.spell_overheal", rig.Hero().Player), (shown.Particle, shown.Sound, shown.Follow));
        Assert.Equal("blue", SkillBinders.TeamWord((int)TFTeam.Blue));
    }

    [Fact]
    public void A_projectiles_particle_rides_the_projectile_and_its_sound_plays_on_the_hero()
    {
        var rig = Rig();
        var effect = Effect(Primitive.Projectile, "enemies", new Dictionary<string, double> { ["damage"] = 50 }) with
        {
            Particle = "spell_batball_throw_{team}",
            Sound = "Halloween.spell_bat_cast",
        };

        Fire(rig, effect);

        var fired = new EntityHandle(0x0003_0000u | 101);   // the fake spawner's first handle
        Assert.Equal([(null, "Halloween.spell_bat_cast", rig.Hero().Player), ("spell_batball_throw_red", null, fired)],
            rig.World.Shown.Select(s => (s.Particle, s.Sound, s.Follow)));
    }

    [Fact]
    public void An_effect_with_no_particle_or_sound_shows_nothing()
    {
        var rig = Rig();

        Fire(rig, Effect(Primitive.Heal, "self", new Dictionary<string, double> { ["amount"] = 40 }));

        Assert.Empty(rig.World.Shown);
    }

    [Fact]
    public void The_precache_holds_every_effects_sound_and_both_teams_particles()
    {
        var (sounds, particles) = SkillPrecache.Assets(new TF2.Descent.Rules.TF2DescentRules());

        Assert.Contains("Halloween.spell_fireball_cast", sounds);
        Assert.Contains("heavy_ring_of_fire", particles);
        Assert.Contains("spell_overheal_red", particles);    // spells.json's spell_overheal_{team}, both teams
        Assert.Contains("spell_overheal_blue", particles);
        Assert.DoesNotContain(particles, p => p.Contains('{', StringComparison.Ordinal));
    }

    [Fact]
    public void An_effect_with_an_empty_particle_is_a_load_error()
    {
        var errors = Errors(Planted(ContentTables.Spells, t => Row(t, "fireball")["effect"]![0]!.AsObject()["particle"] = " "));

        var e = Assert.Single(errors);
        Assert.Equal((ContentRule.Malformed, "fireball"), (e.Rule, e.Row));
        Assert.Contains("'particle' is empty", e.Message);
    }
}
