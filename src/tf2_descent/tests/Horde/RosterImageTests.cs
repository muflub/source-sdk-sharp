using SourceSharp.Ai;
using TF2.Descent.Ai.Bodies;
using TF2.Descent.Ai.Level;
using TF2.Descent.Ai.Roster;
using Xunit;
using static TF2.Descent.Tests.Horde.HordeFixtures;

namespace TF2.Descent.Tests.Horde;

/// <summary>
/// What a hot reload carries of the horde's data (plan_descent_logic L35): the roster's image
/// and the pool's, read back into a roster and a pool the reloaded build made, so the robots go
/// on from where they stood rather than from a new roll.
/// </summary>
public sealed class RosterImageTests
{
    private static byte[] Image(RobotRoster roster)
    {
        using var bytes = new MemoryStream();
        using (var w = new BinaryWriter(bytes, System.Text.Encoding.UTF8, leaveOpen: true))
            roster.SaveImage(w);
        return bytes.ToArray();
    }

    private static RobotRoster Loaded(byte[] image, HordeLevel level)
    {
        var roster = RobotRoster.Create(TheRules, RosterTests.TicksPerSecond);
        using var r = new BinaryReader(new MemoryStream(image));
        roster.LoadImage(r, level);
        return roster;
    }

    /// <summary>A rolled roster a fight has moved on: a robot embodied, hurt, burning, alerted; a room awake; one added by hand.</summary>
    private static RobotRoster Fought(HordeLevel level)
    {
        var roster = RosterTests.Rolled(level, 2);
        var pool = new BodyPool(4, 1);
        roster.WakeRoom(roster.Room(0));
        var lease = pool.Lend(1, roster.Id(0));
        roster.Promote(0, lease, 100);
        roster.Hurt(0, 7.5);
        roster.ApplyStatus(0, "burn", 120);
        roster.SetCarried(0, new CarriedMemory(3, new AiVector(10, 20, 30), 130, AlertLevel.Alerted, 3, 12.5f));
        roster.Hurt(1, roster.Stats(1).Life + 1);   // killed
        roster.Add(roster.Template(2), null, roster.Room(2), new PackMarker(new AiVector(1, 2, 3), 90f), 77, affixes: ["extra_fast"]);
        return roster;
    }

    [Fact]
    public void A_roster_read_from_its_image_holds_every_field_it_held()
    {
        var level = Row(6, seed: 9, depth: 4);
        var fought = Fought(level);

        var loaded = Loaded(Image(fought), level);

        Assert.Equal(RosterTests.Digest(fought), RosterTests.Digest(loaded));
        Assert.Equal(Image(fought), Image(loaded));
        Assert.Equal(RobotState.Embodied, loaded.State(0));
        Assert.True(loaded.IsLive(fought.Id(0)));          // the serials came too: an id from before the reload still names its robot
        Assert.Equal(fought.Carried(0), loaded.Carried(0));
        Assert.Equal(fought.Statuses(0).Active.Length, loaded.Statuses(0).Active.Length);
    }

    [Fact]
    public void A_fresh_roll_is_not_what_the_image_reads_back()
    {
        // The negative control: the reloaded build rolling the level again is NOT the fought roster.
        var level = Row(6, seed: 9, depth: 4);

        Assert.NotEqual(RosterTests.Digest(Fought(level)), RosterTests.Digest(RosterTests.Rolled(level, 2)));
    }

    [Fact]
    public void An_image_over_a_level_of_other_rooms_is_refused()
    {
        var image = Image(Fought(Row(6, seed: 9, depth: 4)));

        Assert.Throws<InvalidDataException>(() => Loaded(image, Row(4, seed: 9, depth: 4)));
    }

    [Fact]
    public void A_pool_read_from_its_image_lends_and_holds_as_it_did()
    {
        var pool = new BodyPool(4, 1);
        var robot = new RobotId(3, 2);
        pool.Lend(2, robot);
        var lease = pool.Lend(5, new RobotId(0, 1));
        pool.Return(lease);
        using var bytes = new MemoryStream();
        using (var w = new BinaryWriter(bytes, System.Text.Encoding.UTF8, leaveOpen: true))
            pool.SaveImage(w);

        var loaded = new BodyPool(4, 1);
        loaded.LoadImage(new BinaryReader(new MemoryStream(bytes.ToArray())));

        Assert.Equal(robot, loaded.Holder(2));
        Assert.True(loaded.IsFree(5));
        Assert.Equal(pool.Serial(5), loaded.Serial(5));
        Assert.Equal(lease.Serial + 1, loaded.Lend(5, robot with { Index = 4 }).Serial);   // the next lend's serial goes on
        Assert.Throws<InvalidDataException>(() => new BodyPool(3, 1).LoadImage(new BinaryReader(new MemoryStream(bytes.ToArray()))));
    }
}
