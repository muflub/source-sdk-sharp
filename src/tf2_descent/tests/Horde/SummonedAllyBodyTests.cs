using TF2.Descent.Ai.Bodies;
using TF2.Descent.Ai.Far;
using TF2.Descent.Ai.Level;
using TF2.Descent.Ai.Roster;

using Xunit;

using static TF2.Descent.Tests.Horde.HordeFixtures;

namespace TF2.Descent.Tests.Horde;

/// <summary>
/// A summoned ally's body and its walk without one (plan_descent_logic 8.6, the coordinator's ruling of 2026-12-05):
/// it ranks just after a live boss arena's own robots, takes its body in a hero's view, is never demoted, hears
/// none of the horde's sounds, and walks after its summoner.
/// </summary>
public sealed class SummonedAllyBodyTests
{
    private const long Second = 66;

    /// <summary>A hero (seat 0) in room 0 of four empty rooms, and an ally of his standing in room 1.</summary>
    private static (HordeRig Rig, int Ally) AllyBeside(BodyPool? pool = null)
    {
        var rig = new HordeRig(Row(4, markers: 0), pool: pool);
        rig.HeroIn(0);
        int ally = rig.Roster.Summon("spy", 1.0, 1, new PackMarker(Centre(1), 0f), 9, 1, summoner: 0, expires: long.MaxValue - 1).Index;
        return (rig, ally);
    }

    [Fact]
    public void An_ally_ranks_after_a_live_arenas_robots_and_before_a_robot_in_the_heros_room()
    {
        var (rig, ally) = AllyBeside();
        int robot = rig.Roster.Add("spy", 1.0, 0, new PackMarker(Centre(0), 0f), 10).Index;
        rig.Decide();

        long a = rig.Rules.Rank(rig.Roster, ally), r = rig.Rules.Rank(rig.Roster, robot);

        Assert.Equal(1L, a >> 48);
        Assert.Equal(2L, r >> 48);
        Assert.True(a < r);
    }

    [Fact]
    public void An_ally_in_a_heros_view_takes_a_body()
    {
        var (rig, ally) = AllyBeside();
        rig.Sight.Points.Add(rig.Roster.Position(ally));

        rig.Decide();

        Assert.Contains(ally, rig.Promoted());
    }

    [Fact]
    public void A_robot_of_the_horde_in_the_same_view_does_not()
    {
        var (rig, _) = AllyBeside();
        int robot = rig.Roster.Add("spy", 1.0, 1, new PackMarker(Centre(1) + At(40, 0), 0f), 10).Index;
        rig.Sight.Points.Add(rig.Roster.Position(robot));

        rig.Decide();

        Assert.DoesNotContain(robot, rig.Promoted());
    }

    [Fact]
    public void An_ally_out_of_every_heros_reach_keeps_its_body()
    {
        var (rig, ally) = AllyBeside();
        rig.Embody(ally, 1);
        rig.Heroes[0] = new HeroPlace(0, 3, Centre(3));
        rig.Roster.SetPose(ally, 0, Centre(0), 0);

        rig.Step(30 * Second);

        Assert.DoesNotContain(ally, rig.Demoted());
        Assert.Equal(RobotState.Embodied, rig.Roster.State(ally));
    }

    [Fact]
    public void A_robot_of_the_horde_out_of_reach_as_long_gives_its_body_up()
    {
        var (rig, _) = AllyBeside();
        int robot = rig.Roster.Add("spy", 1.0, 0, new PackMarker(Centre(0), 0f), 10).Index;
        rig.Embody(robot, 2);
        rig.Heroes[0] = new HeroPlace(0, 3, Centre(3));
        rig.Roster.SetPose(robot, 0, Centre(0), 0);

        rig.Step(30 * Second);

        Assert.Contains(robot, rig.Demoted());
    }

    [Fact]
    public void A_bodiless_ally_takes_an_unseen_robots_body_under_pressure()
    {
        var (rig, ally) = AllyBeside(new BodyPool(1, 1));
        int robot = rig.Roster.Add("spy", 1.0, 0, new PackMarker(Centre(0), 0f), 10).Index;
        rig.Embody(robot, 1);

        rig.Decide();

        Assert.Equal([robot], rig.Demoted());
        Assert.Equal([ally], rig.Promoted());
    }

    private static (FarSimulation Sim, RobotRoster Roster, FakeSight Sight, HordeLevel Level) Far()
    {
        var level = Row(4, markers: 0);
        var roster = RosterTests.Rolled(level);
        return (FarSimulation.For(TheRules.Content.Horde, level, RosterTests.TicksPerSecond), roster, new FakeSight(level), level);
    }

    [Fact]
    public void A_bodiless_ally_walks_after_its_summoner_through_a_room_the_heroes_see_into()
    {
        var (sim, roster, sight, level) = Far();
        int ally = roster.Summon("spy", 1.0, 0, new PackMarker(Centre(0), 0f), 9, 1, summoner: 2, expires: long.MaxValue - 1).Index;
        roster.Follow([new HeroPlace(2, 3, Centre(3))]);
        sight.SeeInto[1] = sight.SeeInto[2] = sight.SeeInto[3] = true;
        long interval = FarSimulation.Interval(TheRules.Content.Horde, RosterTests.TicksPerSecond);

        for (long now = 1000; now < 1000 + 40 * interval; now += interval)
            sim.Tick(roster, sight, [], now);

        Assert.Equal(3, roster.Room(ally));
        Assert.True(roster.Position(ally).DistanceTo(Centre(3)) <= TheRules.Content.Horde.ArriveRadius + 1f, $"{roster.Position(ally)}");
    }

    [Fact]
    public void A_bodiless_ally_hears_no_heros_sound()
    {
        var (sim, roster, sight, _) = Far();
        int ally = roster.Summon("spy", 1.0, 1, new PackMarker(Centre(1), 0f), 9, 1, summoner: 2, expires: long.MaxValue - 1).Index;
        roster.Follow([new HeroPlace(2, 1, Centre(1))]);

        sim.Tick(roster, sight, [new SoundEvent(1, Centre(1) + At(30, 0), 2000, 4)], 1000);

        Assert.Equal(AlertLevel.Calm, roster.Carried(ally).Alert);
        Assert.Equal(AlertLevel.Calm, roster.PackAlert(roster.Pack(ally)));
    }

    [Fact]
    public void A_bodiless_robot_of_the_horde_hears_the_same_sound()
    {
        var (sim, roster, sight, _) = Far();
        int robot = roster.Add("spy", 1.0, 1, new PackMarker(Centre(1), 0f), 9).Index;

        sim.Tick(roster, sight, [new SoundEvent(1, Centre(1) + At(30, 0), 2000, 4)], 1000);

        Assert.Equal(AlertLevel.Alerted, roster.Carried(robot).Alert);
    }
}
