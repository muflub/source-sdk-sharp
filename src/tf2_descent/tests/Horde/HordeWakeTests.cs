using SourceSharp.Ai;
using TF2.Descent.Ai.Brains;
using TF2.Descent.Ai.Far;
using TF2.Descent.Ai.Level;
using TF2.Descent.Ai.Roster;
using TF2.Descent.Ai.Senses;
using TF2.Descent.Rules.Content;
using TF2.Descent.Rules.Horde;
using TF2.Descent.Tests.Robots;
using Xunit;
using static TF2.Descent.Tests.Horde.HordeFixtures;

namespace TF2.Descent.Tests.Horde;

/// <summary>
/// A robot notices a hero a room or two away (plan_descent_logic L27, 2026-12-06: "enemies should
/// activate if they can see or hear you even from a room or two away"), on rooms the size a
/// generated level's are (one 1024-unit cell, a doorway in the middle of each shared wall): it sees
/// him two rooms off down a clear line through open doors, never three; it hears his gunfire two
/// rooms off, never three, and never his footstep from two rooms. Measured before the ruling, at
/// 87da5e9965 (sight 900, hearing 1 room, gunfire 1000), every two-room arm here failed: no robot saw
/// past 900 units times its Alertness (540 to 684 on depth 1) and no sound crossed a second door.
/// </summary>
public sealed class HordeWakeTests
{
    private static HordeSenses Senses => TheRules.Content.Horde.Senses;

    /// <summary>The curve's value at Alertness <paramref name="level"/> for a key the senses read.</summary>
    private static float AtAlertness(BrainRig rig, string key, int level) =>
        HordeSkillMap.Extra(rig.Brains.Curves, rig.Brains.SkillMap.Profile(Levels.Descent(4, ("alertness", level))), key);

    // ------------------------------------------------------------------ the numbers

    [Fact]
    public void The_dullest_robot_sees_from_the_middle_of_a_room_to_the_middle_of_the_room_two_doors_on()
    {
        var rig = new BrainRig(Typical(3));
        float dullest = (float)Senses.Sight.Range * AtAlertness(rig, "sightRangeScale", 0);
        Assert.True(dullest >= Mid(0).DistanceTo(Mid(2)), $"the dullest robot sees {dullest:0} units, short of two rooms' {Mid(0).DistanceTo(Mid(2)):0}");
    }

    [Fact]
    public void The_dullest_robot_hears_gunfire_from_the_middle_of_a_room_two_doors_on()
    {
        var rig = new BrainRig(Typical(3));
        float dullest = (float)Senses.Hearing.Gunfire * AtAlertness(rig, "hearingScale", 0);
        float walk = rig.Level.PathDistance(0, Mid(0), 2, Mid(2));
        Assert.True(dullest >= walk, $"the dullest robot hears gunfire {dullest:0} units, short of two rooms' walk {walk:0}");
    }

    [Fact]
    public void The_keenest_robot_hears_no_footstep_from_the_next_room()
    {
        var rig = new BrainRig(Typical(3));
        float keenest = (float)Senses.Hearing.Footstep * AtAlertness(rig, "hearingScale", 10);
        Assert.True(keenest < rig.Level.PathDistance(0, Mid(0), 1, Mid(1)), $"the keenest robot hears a step {keenest:0} units");
    }

    [Fact]
    public void A_robot_drawn_from_the_farthest_room_a_sense_reaches_is_inside_its_leash()
    {
        var h = TheRules.Content.Horde;
        Assert.True(h.LeashDoors > Math.Max(h.Senses.Sight.Rooms, h.Senses.Hearing.Rooms),
                    $"leash {h.LeashDoors} doors, senses {h.Senses.Sight.Rooms} and {h.Senses.Hearing.Rooms} rooms");
    }

    [Fact]
    public void A_leash_no_longer_than_the_senses_reach_is_refused()
    {
        var errors = RobotContentTests.Errors(ContentTables.Horde, n => n["leashDoors"] = 2);

        Assert.Contains(errors, e => e.Table == ContentTables.Horde && e.Rule == ContentRule.OutOfRange && e.Message.Contains("'leashDoors'"));
    }

    [Fact]
    public void A_missing_sight_room_cap_is_refused()
    {
        var errors = RobotContentTests.Errors(ContentTables.Horde, n => n["senses"]!["sight"]!.AsObject().Remove("rooms"));

        Assert.Contains(errors, e => e.Table == ContentTables.Horde && e.Message.Contains("rooms"));
    }

    // ------------------------------------------------------------------ sight

    /// <summary>A robot in the middle of room <paramref name="room"/> facing west (towards room 0), lent a body; the rig, its body.</summary>
    private static (BrainRig Rig, int Body) Facing(int rooms, AiVector at, ulong seed = 42)
    {
        var rig = new BrainRig(Typical(rooms));
        int body = rig.Lend(rig.Robot(at, seed: seed), yaw: 180f);
        rig.Slide = false;
        rig.Tick();
        return (rig, body);
    }

    [Fact]
    public void A_robot_sees_a_hero_two_rooms_away_down_a_clear_line_through_open_doors()
    {
        var (rig, body) = Facing(3, Mid(2));
        rig.Hero(1, Mid(0));
        rig.Tick(60);

        Assert.True(rig.Brains.Vision.Holds(body, 0));
        Assert.True(rig.Brains.Vision.Gains > 0);
    }

    [Fact]
    public void A_robot_two_rooms_away_does_not_see_a_hero_behind_a_wall()
    {
        var (rig, body) = Facing(3, Mid(2));
        rig.Lines.Clear = (_, _) => false;
        rig.Hero(1, Mid(0));
        rig.Tick(60);

        Assert.False(rig.Brains.Vision.Holds(body, 0));
    }

    [Fact]
    public void A_robot_whose_range_reaches_three_rooms_still_does_not_see_a_hero_three_rooms_away()
    {
        // The keenest of a few rolls, so the range is not what stops it: the room cap is.
        var hero = Mid(0) + At(400, 0);
        var robot = At(3 * Cell + 64, Cell / 2);
        var (rig, body) = Enumerable.Range(1, 40).Select(seed => Facing(4, robot, (ulong)seed))
            .MaxBy(r => r.Rig.Brains.SenseOf(r.Body).Range);
        Assert.True(rig.Brains.SenseOf(body).Range > hero.DistanceTo(robot), $"the control: its range {rig.Brains.SenseOf(body).Range:0} reaches him");
        Assert.Equal(3, rig.Level.Distance(rig.Level.RoomAt(hero), rig.Level.RoomAt(robot)));
        rig.Hero(1, hero);
        rig.Tick(60);

        Assert.False(rig.Brains.Vision.Holds(body, 0));
    }

    [Fact]
    public void The_same_robot_sees_him_once_he_is_two_rooms_away()
    {
        var robot = At(3 * Cell + 64, Cell / 2);
        var (rig, body) = Facing(4, robot);
        rig.Hero(1, Mid(1) + At(400, 0));
        rig.Tick(60);

        Assert.Equal(2, rig.Level.Distance(1, 3));
        Assert.True(rig.Brains.Vision.Holds(body, 0));
    }

    // ------------------------------------------------------------------ hearing, bodied

    private static int HeardFrom(int rooms, AiVector robot, AiVector sound, SoundKind kind)
    {
        var rig = new BrainRig(Typical(rooms));
        rig.Lend(rig.Robot(robot));
        rig.Tick();
        rig.Sounds.Add(new HordeSound(kind, sound, HordeSoundKinds.Reach(Senses.Hearing, kind), 1, rig.Level.RoomAt(sound)));
        rig.Tick();
        return (int)rig.Brains.SoundsHeard;
    }

    [Fact]
    public void A_robot_hears_a_heros_gunfire_two_rooms_away() =>
        Assert.Equal(1, HeardFrom(3, Mid(2), Mid(0), SoundKind.Gunfire));

    [Fact]
    public void A_robot_does_not_hear_a_heros_gunfire_three_rooms_away() =>
        Assert.Equal(0, HeardFrom(4, At(3 * Cell + 64, Cell / 2), Mid(0) + At(400, 0), SoundKind.Gunfire));

    [Fact]
    public void A_robot_does_not_hear_a_heros_footstep_two_rooms_away() =>
        Assert.Equal(0, HeardFrom(3, Mid(2), Mid(0), SoundKind.Footstep));

    [Fact]
    public void A_robot_hears_a_heros_footstep_close_by_in_its_own_room() =>
        Assert.Equal(1, HeardFrom(3, Mid(2), Mid(2) + At(60, 0), SoundKind.Footstep));

    // ------------------------------------------------------------------ hearing, far

    private static AlertLevel FarHears(int rooms, int robotRoom, SoundKind kind, params int[] closed)
    {
        var level = Typical(rooms);
        foreach (int door in closed)
            level.SetDoorClosed(door, (float)Senses.Hearing.ClosedDoor);
        var roster = RobotRoster.Create(TheRules, BrainRig.Tps);
        roster.Load(level, 1);
        var id = roster.Add("soldier", 1.0, robotRoom, new PackMarker(Mid(robotRoom), 0f), 42);
        var far = FarSimulation.For(TheRules.Content.Horde, level, BrainRig.Tps);
        far.Tick(roster, new BlindHeroes(), [new SoundEvent(0, Mid(0), HordeSoundKinds.Reach(Senses.Hearing, kind), 1, kind)], 100);
        return roster.PackAlert(roster.Pack(id.Index));
    }

    [Fact]
    public void A_far_robot_hears_a_heros_gunfire_two_rooms_away() =>
        Assert.Equal(AlertLevel.Alerted, FarHears(3, 2, SoundKind.Gunfire));

    [Fact]
    public void A_far_robot_does_not_hear_a_heros_gunfire_three_rooms_away() =>
        Assert.Equal(AlertLevel.Calm, FarHears(4, 3, SoundKind.Gunfire));

    [Fact]
    public void A_far_robot_does_not_hear_a_heros_footstep_two_rooms_away() =>
        Assert.Equal(AlertLevel.Calm, FarHears(3, 2, SoundKind.Footstep));

    // ------------------------------------------------------------------ a closed door

    [Fact]
    public void A_closed_door_adds_its_muffle_to_a_sounds_walk_and_opening_it_takes_it_off()
    {
        var level = Typical(3);
        float open = level.PathDistance(0, Mid(0), 2, Mid(2));

        level.SetDoorClosed(1, 2048f);
        float closed = level.PathDistance(0, Mid(0), 2, Mid(2));
        level.SetDoorClosed(1, 0f);

        Assert.Equal(2048f, open, 0.01f);
        Assert.Equal(open + 2048f, closed, 0.01f);
        Assert.Equal(open, level.PathDistance(0, Mid(0), 2, Mid(2)), 0.01f);
        Assert.False(level.DoorClosed(1));
    }

    [Fact]
    public void Each_closed_door_on_the_walk_adds_its_own_muffle()
    {
        var level = Typical(3);
        level.SetDoorClosed(0, 100f);
        level.SetDoorClosed(1, 2048f);

        Assert.Equal(2048f + 100f + 2048f, level.PathDistance(0, Mid(0), 2, Mid(2)), 0.01f);
        Assert.Equal(1024f + 100f, level.PathDistance(0, Mid(0), 1, Mid(1)), 0.01f);
        Assert.Equal(1024f + 2048f, level.PathDistance(2, Mid(2), 1, Mid(1)), 0.01f);
    }

    [Fact]
    public void A_sound_takes_the_open_way_round_a_closed_door_when_that_is_shorter()
    {
        // Rooms 0 and 1 side by side, joined directly and also round through room 2 above both.
        var level = HordeLevel.Create(3, 1,
            [
                new HordeRoom(0, At(0, 0), At(1024, 1024, 256), []),
                new HordeRoom(1, At(1024, 0), At(2048, 1024, 256), []),
                new HordeRoom(2, At(0, 1024), At(2048, 2048, 256), []),
            ],
            [
                new HordeDoor(0, 1, At(1024, 512), At(1, 0, 0), 208),
                new HordeDoor(0, 2, At(900, 1024), At(0, 1, 0), 208),
                new HordeDoor(1, 2, At(1148, 1024), At(0, 1, 0), 208),
            ]);
        AiVector a = At(1000, 512), b = At(1048, 512);
        float round = a.DistanceTo(At(900, 1024)) + 248f + At(1148, 1024).DistanceTo(b);
        Assert.Equal(48f, level.PathDistance(0, a, 1, b), 0.01f);   // the control: open, the door between is the way

        level.SetDoorClosed(0, 4096f);

        Assert.Equal(round, level.PathDistance(0, a, 1, b), 0.01f);
    }

    [Fact]
    public void A_far_robot_hears_gunfire_two_rooms_away_through_one_closed_door_but_not_through_two() =>
        Assert.Equal((AlertLevel.Alerted, AlertLevel.Calm), (FarHears(3, 2, SoundKind.Gunfire, 1), FarHears(3, 2, SoundKind.Gunfire, 0, 1)));

    [Fact]
    public void A_closed_door_muffles_a_shot_two_rooms_away_that_a_robot_hears_through_open_doors()
    {
        // An ordinary robot (its hearing reaches the open walk, not the walk plus one closed door's muffle).
        float open = Mid(0).DistanceTo(Mid(2)), muffled = open + (float)Senses.Hearing.ClosedDoor;
        ulong seed = Enumerable.Range(1, 60).Select(k => (ulong)k).First(k => Hearing(k) * Senses.Hearing.Gunfire is var r && r >= open && r < muffled);

        Assert.Equal(1, Heard(seed, closed: false));
        Assert.Equal(0, Heard(seed, closed: true));

        static float Hearing(ulong seed)
        {
            var rig = new BrainRig(Typical(3));
            int body = rig.Lend(rig.Robot(Mid(2), seed: seed));
            rig.Tick();
            return rig.Brains.SenseOf(body).Hearing;
        }

        static long Heard(ulong seed, bool closed)
        {
            var rig = new BrainRig(Typical(3));
            if (closed)
                rig.Level.SetDoorClosed(1, (float)Senses.Hearing.ClosedDoor);
            rig.Lend(rig.Robot(Mid(2), seed: seed));
            rig.Tick();
            rig.Sounds.Add(new HordeSound(SoundKind.Gunfire, Mid(0), HordeSoundKinds.Reach(Senses.Hearing, SoundKind.Gunfire), 1, 0));
            rig.Tick();
            return rig.Brains.SoundsHeard;
        }
    }

    private sealed class BlindHeroes : IHeroSight
    {
        public bool CanSee(AiVector point) => false;

        public bool CanSeeInto(int room) => false;

        public bool LooksAt(AiVector point) => false;
    }
}
