using SourceSharp.Ai;
using TF2.Descent.Ai.Brains;
using TF2.Descent.Ai.Embodiment;
using TF2.Descent.Ai.Far;
using TF2.Descent.Ai.Level;
using TF2.Descent.Ai.Roster;
using TF2.Descent.Ai.Senses;
using Xunit;
using static TF2.Descent.Tests.Horde.HordeFixtures;

namespace TF2.Descent.Tests.Horde;

/// <summary>
/// The robots a hero meets a room or two off that hold no body (plan_descent_logic L27, 2026-12-06):
/// a far robot sees a hero who could see it, within two rooms, in its cone, in his light; a far robot
/// drawn to a hero takes its body where it stands even in view, unless he stands in its room; a room
/// wakes three rooms from a hero, one before the senses reach it. Live at 87da5e9965 on
/// tf2_descent-1-s1, two robots stood bodiless in rooms the hero could see two rooms off (rows 22 and
/// 27, "Far"), seeing and hearing nothing, and held there.
/// </summary>
public sealed class FarWakeTests
{
    private const int Seat = 1;

    /// <summary>A far robot in the middle of room <paramref name="room"/> of one-cell rooms, facing <paramref name="yaw"/>; its sim, roster, id and sight.</summary>
    private static (FarSimulation Far, RobotRoster Roster, RobotId Id, FakeSight Sight) FarRobot(int rooms, int room, float yaw = 180f, float? light = null)
    {
        var level = light is { } l
            ? HordeLevel.Create(11, 1, Typical(rooms).Rooms.Select(r => r.Id == 0 ? r with { Light = l } : r), Typical(rooms).Doors)
            : Typical(rooms);
        var roster = RobotRoster.Create(TheRules, BrainRig.Tps);
        roster.Load(level, 1);
        var id = roster.Add("soldier", 1.0, room, new PackMarker(Mid(room), yaw), 42);
        roster.WakeRoom(room);
        Assert.Equal(RobotState.Far, roster.State(id.Index));
        var sight = new FakeSight(level);
        sight.SeePointsIn[room] = true;
        return (FarSimulation.For(TheRules.Content.Horde, level, BrainRig.Tps), roster, id, sight);
    }

    private static HeroPose HeroAt(AiVector feet, int room, HeroVeil veil = HeroVeil.None) =>
        new(Seat, feet, feet + At(0, 0, 64), room, 0f, 1f, veil);

    private static bool Drawn(RobotRoster roster, RobotId id) => roster.PackAlertedToHero(roster.Pack(id.Index));

    // ------------------------------------------------------------------ the far robots' sight

    [Fact]
    public void A_far_robot_a_hero_can_see_two_rooms_away_sees_him_and_its_pack_is_drawn_to_where_he_stands()
    {
        var (far, roster, id, sight) = FarRobot(3, 2);

        far.Tick(roster, sight, [], 100, [HeroAt(Mid(0), 0)]);

        Assert.True(Drawn(roster, id));
        Assert.Equal(0, roster.ContactRoom(roster.Pack(id.Index)));
        Assert.Equal(Mid(0), roster.Contact(roster.Pack(id.Index)));
        Assert.Equal(Seat, roster.ContactSeat(roster.Pack(id.Index)));
    }

    [Fact]
    public void A_far_robot_sees_nothing_when_the_far_tick_is_told_of_no_hero()
    {
        var (far, roster, id, sight) = FarRobot(3, 2);

        far.Tick(roster, sight, [], 100);

        Assert.False(Drawn(roster, id));
    }

    [Fact]
    public void A_far_robot_whose_spot_no_heros_line_reaches_does_not_see_him()
    {
        var (far, roster, id, sight) = FarRobot(3, 2);
        sight.Clear();

        far.Tick(roster, sight, [], 100, [HeroAt(Mid(0), 0)]);

        Assert.False(Drawn(roster, id));
    }

    [Fact]
    public void A_far_robot_three_rooms_away_does_not_see_him_inside_its_range()
    {
        var (far, roster, id, sight) = FarRobot(4, 3);
        Assert.True(Mid(0).DistanceTo(Mid(3)) < TheRules.Content.Horde.Senses.Sight.Range, "the control: the range reaches him");

        far.Tick(roster, sight, [], 100, [HeroAt(Mid(0), 0)]);

        Assert.False(Drawn(roster, id));
    }

    [Fact]
    public void A_far_robot_facing_away_does_not_see_him()
    {
        var (far, roster, id, sight) = FarRobot(3, 2, yaw: 0f);

        far.Tick(roster, sight, [], 100, [HeroAt(Mid(0), 0)]);

        Assert.False(Drawn(roster, id));
    }

    [Fact]
    public void A_far_robot_does_not_see_a_hero_in_his_respawns_grace()
    {
        var (far, roster, id, sight) = FarRobot(3, 2);

        far.Tick(roster, sight, [], 100, [HeroAt(Mid(0), 0, HeroVeil.Hidden)]);

        Assert.False(Drawn(roster, id));
    }

    [Fact]
    public void A_far_robot_does_not_see_a_hero_two_rooms_off_in_a_black_room()
    {
        var (far, roster, id, sight) = FarRobot(3, 2, light: 0f);
        Assert.True(TheRules.Content.Horde.Senses.Sight.Range * TheRules.Content.Horde.Senses.Sight.DarkScale < Mid(0).DistanceTo(Mid(2)),
                    "the control: the dark range falls short of two rooms");

        far.Tick(roster, sight, [], 100, [HeroAt(Mid(0), 0)]);

        Assert.False(Drawn(roster, id));
    }

    // ------------------------------------------------------------------ a drawn robot's body

    /// <summary>One-cell rooms with two pack markers each, a hero in the middle of room 0, the robots of room 2 in his sight.</summary>
    private static (HordeRig Rig, int[] Room2) InSight()
    {
        var rig = new HordeRig(Typical(6, markers: 2));
        rig.Heroes.Add(new HeroPlace(Seat, 0, Mid(0)));
        rig.Sight.SeePointsIn[2] = true;
        rig.Step();   // the rooms wake; room 2's robots stay bodiless in view
        int[] room2 = rig.In(2);
        Assert.NotEmpty(room2);
        Assert.All(room2, i => Assert.Equal(RobotState.Far, rig.Roster.State(i)));
        return (rig, room2);
    }

    [Fact]
    public void A_far_robot_drawn_to_a_hero_two_rooms_off_takes_its_body_where_he_can_see_it()
    {
        var (rig, room2) = InSight();
        rig.Roster.AlertPack(rig.Roster.Pack(room2[0]), 0, Mid(0), rig.Now, Seat);

        rig.Step();

        Assert.Contains(room2[0], rig.Promoted());
        Assert.Equal(RobotState.Embodied, rig.Roster.State(room2[0]));
    }

    [Fact]
    public void A_far_robot_not_drawn_stays_bodiless_where_he_can_see_it()
    {
        var (rig, room2) = InSight();

        rig.Step();

        Assert.DoesNotContain(rig.Promoted(), i => room2.Contains(i));
    }

    [Fact]
    public void A_drawn_far_robot_in_the_heros_own_room_takes_no_body_in_view()
    {
        var (rig, room2) = InSight();
        rig.Heroes[0] = new HeroPlace(Seat, 2, Mid(2) + At(300, 0));
        rig.Roster.AlertPack(rig.Roster.Pack(room2[0]), 2, Mid(2), rig.Now, Seat);

        rig.Step();

        Assert.DoesNotContain(room2[0], rig.Promoted());
    }

    // ------------------------------------------------------------------ the wake distance

    [Fact]
    public void A_room_wakes_three_rooms_from_a_hero_one_room_before_his_senses_reach_it()
    {
        var h = TheRules.Content.Horde;
        var rig = new HordeRig(Typical(6, markers: 2));
        rig.Heroes.Add(new HeroPlace(Seat, 0, Mid(0)));

        rig.Step();

        Assert.Equal(Math.Max(h.Senses.Sight.Rooms, h.Senses.Hearing.Rooms) + 1, h.WakeRooms);
        Assert.True(rig.Roster.RoomAwake(3));
        Assert.All(rig.In(3), i => Assert.Equal(RobotState.Embodied, rig.Roster.State(i)));
        Assert.False(rig.Roster.RoomAwake(4));
    }

    [Fact]
    public void A_robot_far_sight_draws_takes_its_body_at_the_next_decision()
    {
        // The two together, as the controller runs them: the far tick sees and alerts, the next decision embodies in view.
        var (rig, room2) = InSight();
        var far = FarSimulation.For(TheRules.Content.Horde, rig.Level, BrainRig.Tps);
        foreach (int i in room2)
            rig.Roster.SetPose(i, 2, rig.Roster.Position(i), 180f);

        far.Tick(rig.Roster, rig.Sight, [], rig.Now, [HeroAt(Mid(0), 0)]);
        rig.Step();

        Assert.All(room2, i => Assert.Equal(RobotState.Embodied, rig.Roster.State(i)));
    }
}
