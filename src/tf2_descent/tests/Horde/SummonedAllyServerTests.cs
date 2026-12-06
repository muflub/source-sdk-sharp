using SourceSharp.Abi;
using SourceSharp.Server;

using TF2.Descent.Ai.Level;
using TF2.Descent.Ai.Roster;
using TF2.Descent.Server.Hero;
using TF2.Descent.Server.Horde;
using TF2.Descent.Server.Horde.Attacks;
using TF2.Descent.Server.Horde.Motion;
using TF2.Descent.Server.Mode;
using TF2.Descent.Server.Skills;
using TF2.Shared;

using Xunit;

using static TF2.Descent.Tests.Horde.HordeFixtures;

namespace TF2.Descent.Tests.Horde;

/// <summary>
/// A summoned ally in the server's horde (plan_descent_logic 8.6, the coordinator's ruling of 2026-12-05): it hurts
/// and is hurt by the horde's robots only, never a hero, the robots of one side still do not hurt one another (L26);
/// its traces meet the horde's bodies, its rockets fly for the heroes' team; a hero's skill does not land on it; its
/// death is no kill.
/// </summary>
public sealed class SummonedAllyServerTests
{
    private static readonly EntityHandle Hero = new(0x0001_0000u | 2);

    /// <summary>An ally of <paramref name="template"/> summoned by seat 2 in room 0, lent a body by hand, facing +x.</summary>
    private static (RobotId Id, RobotBody Body) Ally(ServerHordeRig rig, string template = "soldier", ulong seed = 77)
    {
        var id = rig.Roster.Summon(template, 1.0, 0, new PackMarker(Centre(0), 0f), seed, 1, summoner: 2, expires: long.MaxValue - 1);
        Assert.True(rig.Controller.LendByHand(id.Index, rig.Now, out string why), why);
        var body = rig.Bodies.Body(rig.Roster.Body(id.Index));
        body.MoveTo(Centre(0), 0f);
        return (id, body);
    }

    private static double Took(ServerHordeRig rig, RobotId id, RobotBody body, EntityHandle attacker)
    {
        double before = rig.Roster.Life(id.Index);
        body.OnDamagedAt(attacker, 40f, DamageType.Bullet, default, default, HitGroup.Chest);
        return before - rig.Roster.Life(id.Index);
    }

    //-------------------------------------------------------------------------
    // Damage
    //-------------------------------------------------------------------------

    [Fact]
    public void An_allys_hit_hurts_a_robot_of_the_horde()
    {
        var rig = new ServerHordeRig();
        var (robot, robotBody) = rig.Lent("soldier");
        var (_, ally) = Ally(rig);

        Assert.True(Took(rig, robot, robotBody, ally.Handle) > 0);
    }

    [Fact]
    public void A_robot_of_the_hordes_hit_hurts_an_ally()
    {
        var rig = new ServerHordeRig();
        var (_, robotBody) = rig.Lent("soldier");
        var (ally, allyBody) = Ally(rig);

        Assert.True(Took(rig, ally, allyBody, robotBody.Handle) > 0);
    }

    [Fact]
    public void A_heros_hit_takes_nothing_from_an_ally()
    {
        var rig = new ServerHordeRig();
        var (ally, allyBody) = Ally(rig);

        Assert.Equal(0, Took(rig, ally, allyBody, Hero));
        Assert.Empty(rig.Hits.Hits);
    }

    [Fact]
    public void An_allys_hit_takes_nothing_from_another_ally()
    {
        var rig = new ServerHordeRig();
        var (a, aBody) = Ally(rig, seed: 1);
        var (_, bBody) = Ally(rig, seed: 2);

        Assert.Equal(0, Took(rig, a, aBody, bBody.Handle));
    }

    [Fact]
    public void A_robot_of_the_hordes_hit_still_takes_nothing_from_its_own_side()
    {
        var rig = new ServerHordeRig();
        var (a, aBody) = rig.Lent("soldier");
        var (_, bBody) = rig.Lent("soldier");

        Assert.Equal(0, Took(rig, a, aBody, bBody.Handle));
    }

    [Fact]
    public void An_ally_is_drawn_in_the_heroes_red()
    {
        var rig = new ServerHordeRig();
        var (_, robot) = rig.Lent("soldier");
        var (_, ally) = Ally(rig);

        Assert.Equal((RobotLooks.BluSkin, RobotLooks.RedSkin), (robot.Skin, ally.Skin));
    }

    private sealed class ModeOn : IDescentModeState
    {
        public bool Active => true;
    }

    private static SummonedAllyFire Fire(ServerHordeRig rig)
    {
        rig.Engine.ReturnsEachCall("Entities.IsPlayer", () => rig.Engine.Calls[^1].ArgAs<EntityHandle>(0) == Hero);
        return new SummonedAllyFire(new ModeOn(), rig.Registry, rig.Engine);
    }

    [Fact]
    public void An_allys_hit_on_a_hero_is_refused()
    {
        var rig = new ServerHordeRig();
        var (_, ally) = Ally(rig);

        Assert.Equal(Decision.No, Fire(rig).Decide(new DamageContext(Hero, ally.Handle, 50f, 0)));
    }

    [Fact]
    public void A_robot_of_the_hordes_hit_on_a_hero_is_left_to_the_rules()
    {
        var rig = new ServerHordeRig();
        var (_, robot) = rig.Lent("soldier");

        Assert.Equal(Decision.UseStockRule, Fire(rig).Decide(new DamageContext(Hero, robot.Handle, 50f, 0)));
    }

    //-------------------------------------------------------------------------
    // Traces and projectiles
    //-------------------------------------------------------------------------

    [Fact]
    public void An_allys_trace_meets_a_robot_of_the_horde()
    {
        var rig = new MotionRig(bodies: 4);
        rig.Bodies.Lend(1, Centre(0));
        rig.Bodies.Lend(2, Centre(0) + At(100, 0));
        rig.Bodies.Side(1, RobotSide.Heroes);
        rig.Tick();

        var rule = new RobotsPassRobots(rig.Motion);

        Assert.True(rule.ShouldCollide(rig.Bodies.Handle(1), rig.Bodies.Handle(2), CollisionGroup.None, 0));
        Assert.True(rule.ShouldCollide(rig.Bodies.Handle(2), rig.Bodies.Handle(1), CollisionGroup.None, 0));
    }

    [Fact]
    public void An_allys_trace_passes_another_ally()
    {
        var rig = new MotionRig(bodies: 4);
        rig.Bodies.Lend(1, Centre(0));
        rig.Bodies.Lend(2, Centre(0) + At(100, 0));
        rig.Bodies.Side(1, RobotSide.Heroes);
        rig.Bodies.Side(2, RobotSide.Heroes);
        rig.Tick();

        Assert.False(new RobotsPassRobots(rig.Motion).ShouldCollide(rig.Bodies.Handle(1), rig.Bodies.Handle(2), CollisionGroup.None, 0));
    }

    private static (RobotId Id, RobotBody Body) Ally(AttackRig rig, string template)
    {
        var (id, body) = Ally(rig.Horde, template);
        return (id, body);
    }

    [Fact]
    public void An_allys_rocket_flies_for_the_heroes_team()
    {
        var rig = new AttackRig();
        var (_, body) = Ally(rig, "soldier");

        rig.Fire(body);

        Assert.Equal((int)TFTeam.Red, Assert.Single(rig.World.Launches).Team);
    }

    [Fact]
    public void An_ally_pyros_flame_burns_no_hero()
    {
        var rig = new AttackRig();
        var (_, body) = Ally(rig, "pyro");
        rig.Horde.Heroes.Put(rig.Horde.Level, Centre(0) + At(200, 0));

        rig.Fire(body);

        Assert.Empty(rig.World.Hurts);
        Assert.Empty(rig.World.Ignites);
    }

    [Fact]
    public void An_allys_blast_hurts_no_hero()
    {
        var rig = new AttackRig();
        var (_, ally) = Ally(rig, "soldier");
        var (_, robot) = rig.Robot("soldier");
        rig.Horde.Heroes.Put(rig.Horde.Level, Centre(0) + At(100, 0));
        var places = new HeroPlace[4];
        var eyes = new HeroEye[4];

        Assert.Equal(0, RobotBlast.Hit(rig.World, rig.Horde.Heroes, rig.Horde.Level, ally, 300f, 50f, places, eyes));
        Assert.Equal(1, RobotBlast.Hit(rig.World, rig.Horde.Heroes, rig.Horde.Level, robot, 300f, 50f, places, eyes));
    }

    //-------------------------------------------------------------------------
    // A hero's skills and the kill seam
    //-------------------------------------------------------------------------

    private sealed class RigCurrent(ServerHordeRig rig) : IHordeCurrent
    {
        public HordeController? Current => rig.Controller;
    }

    private sealed class Clock(ServerHordeRig rig) : IHordeClock
    {
        public long Tick => rig.Now;
        public double TicksPerSecond => ServerHordeRig.Tps;
    }

    private sealed class NoDamage : IRobotStatusDamage
    {
        public void Deal(RobotBodies bodies, RobotBody body, int applier, double amount, string type, string status) { }
    }

    private sealed class NoTaunts : TF2.Descent.Server.Horde.Session.IRobotTaunts
    {
        public void Taunted(RobotId robot, int body, int seat) { }
    }

    private static RobotStatusEffects Sink(ServerHordeRig rig)
    {
        rig.Engine.Returns("Entities.IsValid", true);
        rig.Engine.ReturnsEachCall("Entities.IsPlayer", () => rig.Engine.Calls[^1].ArgAs<EntityHandle>(0) == Hero);
        return new RobotStatusEffects(new RigCurrent(rig), rig.Registry, rig.Engine, new Clock(rig), new RigRules(), rig.Motion, new NoDamage(), new NoTaunts());
    }

    [Fact]
    public void A_heros_skill_does_not_land_on_an_ally()
    {
        var rig = new ServerHordeRig();
        var (ally, body) = Ally(rig);
        var sink = Sink(rig);

        Assert.Equal(RobotStatusAnswer.NotARobot, sink.Apply(body.Handle, "slowed", 2, Hero, "emp_charge", "enemies"));
        Assert.Equal(RobotStatusAnswer.NotARobot, sink.Shove(body.Handle, new Vector(300, 0, 100), Hero, "overheal"));
        Assert.Equal(1f, rig.Roster.SpeedFactor(ally.Index));
    }

    [Fact]
    public void The_same_skill_lands_on_a_robot_of_the_horde()
    {
        var rig = new ServerHordeRig();
        var (_, body) = rig.Lent("soldier");

        Assert.Equal(RobotStatusAnswer.Applied, Sink(rig).Apply(body.Handle, "slowed", 2, Hero, "emp_charge", "enemies"));
    }

    private sealed class Rosters(ServerHordeRig rig) : IKillRoster
    {
        public RobotRoster? Roster => rig.Roster;
    }

    private sealed class Told : IRobotKillHook
    {
        public List<RobotKill> Kills { get; } = [];
        public void OnRobotKilled(in RobotKill kill) => Kills.Add(kill);
    }

    private sealed class OneHook(IRobotKillHook hook) : IHooks<IRobotKillHook>
    {
        public IReadOnlyList<IRobotKillHook> All => [hook];
        public void Each(string what, Action<IRobotKillHook> call) => call(hook);
    }

    [Fact]
    public void An_allys_death_is_no_kill()
    {
        var rig = new ServerHordeRig();
        var told = new Told();
        rig.Engine.Returns("Entities.IsValid", true);
        rig.Engine.ReturnsEachCall("Entities.IsPlayer", () => rig.Engine.Calls[^1].ArgAs<EntityHandle>(0) == Hero);
        var kills = new RobotKills(new Rosters(rig), rig.Registry, rig.Engine, new OneHook(told), rig.Log);
        var (ally, allyBody) = Ally(rig);
        var (robot, robotBody) = rig.Lent("soldier");

        allyBody.OnDamagedAt(robotBody.Handle, 1_000_000f, DamageType.Blast, default, default, HitGroup.Chest);
        kills.OnEntityDied(new EntityDeath(allyBody.Handle, robotBody.Handle, default));
        kills.Sweep();

        Assert.Equal(RobotState.Dead, rig.Roster.State(ally.Index));
        Assert.Empty(told.Kills);
        Assert.Equal(0u, kills.Told);
    }

    [Fact]
    public void A_robot_killed_by_an_ally_is_a_kill_by_no_player()
    {
        var rig = new ServerHordeRig();
        var told = new Told();
        rig.Engine.Returns("Entities.IsValid", true);
        rig.Engine.ReturnsEachCall("Entities.IsPlayer", () => rig.Engine.Calls[^1].ArgAs<EntityHandle>(0) == Hero);
        var kills = new RobotKills(new Rosters(rig), rig.Registry, rig.Engine, new OneHook(told), rig.Log);
        var (_, allyBody) = Ally(rig);
        var (robot, robotBody) = rig.Lent("soldier");

        robotBody.OnDamagedAt(allyBody.Handle, 1_000_000f, DamageType.Blast, default, default, HitGroup.Chest);
        kills.OnEntityDied(new EntityDeath(robotBody.Handle, allyBody.Handle, default));

        var kill = Assert.Single(told.Kills);
        Assert.Equal((robot, 0), (kill.Robot, kill.Killer));
    }
}
