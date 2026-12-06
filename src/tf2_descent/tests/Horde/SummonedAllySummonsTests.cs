using SourceSharp.Abi;
using SourceSharp.Tests;

using TF2.Descent.Ai.Level;
using TF2.Descent.Ai.Roster;
using TF2.Descent.Server.Horde;
using TF2.Descent.Tests.Bosses;

using Xunit;

using static TF2.Descent.Tests.Horde.HordeFixtures;

namespace TF2.Descent.Tests.Horde;

/// <summary>
/// The horde's summons (<see cref="HordeSummons"/>, plan_descent_logic 8.6): a spell's allies on the roster on the heroes'
/// side, one pack, lent bodies at once; at their lifetime's end they leave and their bodies go back to the pool; their home
/// follows their summoner through the controller's decisions.
/// </summary>
public sealed class SummonedAllySummonsTests
{
    private sealed class RigCurrent(ServerHordeRig rig) : IHordeCurrent
    {
        public HordeController? Current => rig.Controller;
    }

    private sealed class Clock(ServerHordeRig rig) : IHordeClock
    {
        public long Tick => rig.Now;
        public double TicksPerSecond => ServerHordeRig.Tps;
    }

    private static (ServerHordeRig Rig, HordeSummons Summons, FakeBossWorld World) Make()
    {
        var rig = new ServerHordeRig();
        var world = new FakeBossWorld();
        return (rig, new HordeSummons(new RigCurrent(rig), new Clock(rig), new RigRules(), world, rig.Log), world);
    }

    private static Vector Spot => HordeVectors.ToEngine(Centre(0));

    private static int[] Allies(RobotRoster roster) => [.. Enumerable.Range(0, roster.Count).Where(roster.IsAlly)];

    [Fact]
    public void A_summon_puts_its_allies_on_the_heroes_side_in_one_pack_with_bodies()
    {
        var (rig, summons, _) = Make();

        int put = summons.Summon(2, "skeleton", 3, 30, null, Spot, 9);

        int[] allies = Allies(rig.Roster);
        Assert.Equal(3, put);
        Assert.Equal(3, allies.Length);
        Assert.All(allies, i => Assert.Equal((RobotSide.Heroes, 2, "skeleton", RobotState.Embodied), (rig.Roster.Side(i), rig.Roster.Summoner(i), rig.Roster.Template(i), rig.Roster.State(i))));
        Assert.Single(allies.Select(rig.Roster.Pack).Distinct());
    }

    [Fact]
    public void An_allys_lifetime_is_the_summons_seconds()
    {
        var (rig, summons, _) = Make();

        summons.Summon(2, "monoculus", 1, 8, null, Spot, 9);

        Assert.Equal(rig.Now + (long)Math.Ceiling(8 * ServerHordeRig.Tps), rig.Roster.Expires(Assert.Single(Allies(rig.Roster))));
    }

    [Fact]
    public void One_casts_allies_stand_apart()
    {
        var (rig, summons, _) = Make();

        summons.Summon(2, "skeleton", 3, 30, null, Spot, 9);

        var at = Allies(rig.Roster).Select(rig.Roster.Post).ToArray();
        Assert.Equal(3, at.Distinct().Count());
        Assert.All(at.Skip(1), p => Assert.Equal(HordeSummons.Spacing, p.DistanceTo(at[0]), 2));
    }

    [Fact]
    public void A_template_that_is_no_robot_summons_nothing()
    {
        var (rig, summons, _) = Make();

        Assert.Equal(0, summons.Summon(2, "zombie", 3, 30, null, Spot, 9));
        Assert.Empty(Allies(rig.Roster));
    }

    [Fact]
    public void At_its_lifetimes_end_an_ally_leaves_and_its_body_goes_back()
    {
        var (rig, summons, world) = Make();
        summons.Summon(2, "skeleton", 1, 1, null, Spot, 9);
        int ally = Assert.Single(Allies(rig.Roster));
        int body = rig.Roster.Body(ally);
        Assert.True(body > 0);

        rig.Tick((int)Math.Ceiling(ServerHordeRig.Tps) - 2);
        Assert.Equal(0, summons.Expire());
        rig.Tick(2);
        Assert.Equal(1, summons.Expire());
        rig.Tick((int)rig.Controller.DecideInterval + 1);

        Assert.Equal((RobotState.Dead, 0), (rig.Roster.State(ally), rig.Roster.Body(ally)));
        Assert.True(rig.Controller.Pool!.IsFree(body));
        Assert.Contains(world.Particles, p => p.Name == TF2.Descent.Server.Horde.Champions.ChampionTeleports.Out);
    }

    [Fact]
    public void The_controllers_decision_brings_an_allys_home_to_its_summoner()
    {
        var (rig, summons, _) = Make();
        summons.Summon(2, "skeleton", 1, 30, null, Spot, 9);
        int ally = Assert.Single(Allies(rig.Roster));
        rig.Heroes.Heroes.Clear();
        rig.Heroes.Put(rig.Level, Centre(1));
        int seat = rig.Heroes.Heroes[0].Place.Seat;
        rig.Roster.Summon("skeleton", 1.0, 0, new PackMarker(Centre(0), 0f), 3, 1, seat, long.MaxValue - 1);
        int follower = rig.Roster.Count - 1;

        rig.Tick((int)rig.Controller.DecideInterval + 1);

        Assert.Equal((1, Centre(1)), (rig.Roster.HomeRoom(follower), rig.Roster.Post(follower)));
        Assert.NotEqual(Centre(1), rig.Roster.Post(ally));   // summoner 2 is not among the heroes: it keeps its place
    }
}
