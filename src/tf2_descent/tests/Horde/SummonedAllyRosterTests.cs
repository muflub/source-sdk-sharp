using TF2.Descent.Ai.Level;
using TF2.Descent.Ai.Roster;

using Xunit;

using static TF2.Descent.Tests.Horde.HordeFixtures;

namespace TF2.Descent.Tests.Horde;

/// <summary>
/// A summoned ally on the roster (plan_descent_logic 8.6, the coordinator's ruling of 2026-12-05): a row on the
/// heroes' side, its summoner's seat, its lifetime's end, its home following its summoner.
/// </summary>
public sealed class SummonedAllyRosterTests
{
    private static RobotRoster Empty(int rooms = 3)
    {
        var roster = RobotRoster.Create(TheRules, 66);
        roster.Load(Row(rooms, markers: 0), 1);
        return roster;
    }

    [Fact]
    public void A_summoned_robot_is_on_the_heroes_side_with_its_summoner_and_lifetime()
    {
        var roster = Empty();

        var id = roster.Summon("spy", 1.0, 0, new PackMarker(Centre(0), 0f), 9, 1, summoner: 3, expires: 500);

        Assert.True(id.IsValid);
        Assert.Equal(RobotSide.Heroes, roster.Side(id.Index));
        Assert.True(roster.IsAlly(id.Index));
        Assert.Equal(3, roster.Summoner(id.Index));
        Assert.Equal(500, roster.Expires(id.Index));
        Assert.Equal(RobotState.Far, roster.State(id.Index));
    }

    [Fact]
    public void A_robot_put_down_by_hand_is_the_hordes_with_no_lifetime()
    {
        var roster = Empty();

        var id = roster.Add("spy", 1.0, 0, new PackMarker(Centre(0), 0f), 9);

        Assert.Equal((RobotSide.Horde, false, 0, long.MaxValue), (roster.Side(id.Index), roster.IsAlly(id.Index), roster.Summoner(id.Index), roster.Expires(id.Index)));
    }

    [Fact]
    public void A_casts_later_allies_join_its_first_allys_pack()
    {
        var roster = Empty();

        var a = roster.Summon("spy", 1.0, 0, new PackMarker(Centre(0), 0f), 9, 1, 3, 500);
        var b = roster.Summon("spy", 1.0, 0, new PackMarker(Centre(0), 0f), 10, 1, 3, 500, joinLastPack: true);

        Assert.Equal(roster.Pack(a.Index), roster.Pack(b.Index));
        Assert.Equal(2, roster.PackSize(roster.Pack(a.Index)));
    }

    [Fact]
    public void An_allys_home_follows_its_summoner()
    {
        var roster = Empty();
        var ally = roster.Summon("spy", 1.0, 0, new PackMarker(Centre(0), 0f), 9, 1, summoner: 3, expires: 500);

        int moved = roster.Follow([new HeroPlace(2, 1, Centre(1)), new HeroPlace(3, 2, Centre(2))]);

        Assert.Equal(1, moved);
        Assert.Equal((2, Centre(2)), (roster.HomeRoom(ally.Index), roster.Post(ally.Index)));
    }

    [Fact]
    public void A_robot_of_the_horde_does_not_follow_a_hero()
    {
        var roster = Empty();
        var robot = roster.Add("spy", 1.0, 0, new PackMarker(Centre(0), 0f), 9);

        roster.Follow([new HeroPlace(0, 2, Centre(2))]);

        Assert.Equal((0, Centre(0)), (roster.HomeRoom(robot.Index), roster.Post(robot.Index)));
    }

    [Fact]
    public void An_ally_whose_summoner_is_gone_keeps_his_last_place()
    {
        var roster = Empty();
        var ally = roster.Summon("spy", 1.0, 0, new PackMarker(Centre(0), 0f), 9, 1, summoner: 3, expires: 500);
        roster.Follow([new HeroPlace(3, 1, Centre(1))]);

        roster.Follow([new HeroPlace(2, 2, Centre(2))]);

        Assert.Equal((1, Centre(1)), (roster.HomeRoom(ally.Index), roster.Post(ally.Index)));
    }

    [Fact]
    public void An_ally_dies_at_the_end_of_its_lifetime()
    {
        var roster = Empty();
        var ally = roster.Summon("spy", 1.0, 0, new PackMarker(Centre(0), 0f), 9, 1, summoner: 3, expires: 500);

        Assert.Equal(0, roster.Expire(499));
        Assert.Equal(RobotState.Far, roster.State(ally.Index));
        Assert.Equal(1, roster.Expire(500));
        Assert.Equal((RobotState.Dead, 0.0), (roster.State(ally.Index), roster.Life(ally.Index)));
    }

    [Fact]
    public void Expiry_kills_no_robot_of_the_horde()
    {
        var roster = Empty();
        var robot = roster.Add("spy", 1.0, 0, new PackMarker(Centre(0), 0f), 9);

        Assert.Equal(0, roster.Expire(long.MaxValue - 1));
        Assert.Equal(RobotState.Far, roster.State(robot.Index));
    }
}
