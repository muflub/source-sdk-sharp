using SourceSharp.Host.Contracts;
using TF2.Descent.Rules.Layout;
using TF2.Descent.Tests.Level;
using Xunit;

namespace TF2.Descent.Tests.Layout;

/// <summary>
/// A room's doors from the host (plan_descent_logic X2, Host.Contracts 1.4): the layout takes a
/// room's doors, footprint and sockets from <see cref="RoomInfo.Sockets"/> when the library gave
/// them and from the room's name when it did not, and the shipped library lays out the same either way.
/// </summary>
public sealed class RoomSocketTests
{
    private static RoomInfo Room(string name, int cells = 1, params DoorSocket[] sockets) =>
        new(name, [], 1, 1, 15) { CellsX = cells, CellsY = cells, Sockets = sockets };

    private static RoomShape Shape(RoomInfo info)
    {
        Assert.True(LevelLayout.TryShape(info, out var shape, out var error), error);
        return shape!;
    }

    private static string Say(LayoutResult r) =>
        r.Plan is not { } p ? "error: " + r.Error
        : $"{p.Rows}x{p.Columns} up {p.UpRoom} down {p.DownRoom}: " + string.Join("; ", p.Placements.Select(x => $"{x.Room}@{x.Row},{x.Column}r{x.Rotation}:{x.Role}"));

    [Fact]
    public void The_shipped_library_lays_out_the_same_from_its_sockets_as_from_its_names()
    {
        var fixture = LevelFixture.Committed();
        var byName = fixture.LibraryRooms();
        var bySocket = fixture.LibraryRoomsWithSockets();
        Assert.All(bySocket, r => Assert.NotEmpty(r.Sockets!));
        var layout = new LevelLayout();
        int plans = 0;
        for (int depth = 1; depth <= DepthTable.Depths; depth++)
            for (ulong seed = 1; seed <= 6; seed++)
            {
                var named = layout.Generate(depth, seed, byName);
                Assert.Equal(Say(named), Say(layout.Generate(depth, seed, bySocket)));
                plans += named.Plan is null ? 0 : 1;
            }
        Assert.True(plans > 0, "the stimulus: the library makes at least one level");
    }

    [Fact]
    public void Sockets_stand_in_for_the_doors_the_name_spells()
    {
        var shape = Shape(Room("drift_a-ew-l", 1, new DoorSocket(RoomSide.North, 0)));

        Assert.Equal((Doors.North, HeightClass.Low), (shape.Doors, shape.Height));
    }

    [Fact]
    public void A_room_with_no_sockets_given_is_its_names()
    {
        Assert.Equal(RoomName.Parse("drift_a-ew-l"), Shape(new RoomInfo("drift_a-ew-l", [], 1, 1, 15)));
    }

    [Fact]
    public void A_larger_rooms_chosen_sockets_are_the_codecs_mask()
    {
        var shape = Shape(Room("arena_b-nesw-s-3x3-j.b2", 3, new DoorSocket(RoomSide.East, 1), new DoorSocket(RoomSide.West, 1)));

        Assert.Equal(RoomName.Parse("arena_b-e1w1-s-3x3-j.b2"), shape);
    }

    [Fact]
    public void A_larger_room_open_on_every_edge_of_its_door_sides_has_no_mask()
    {
        var shape = Shape(Room("hall2_a-n-h-2x2", 2, new DoorSocket(RoomSide.East, 0), new DoorSocket(RoomSide.East, 1)));

        Assert.Equal(RoomName.Parse("hall2_a-e-h-2x2"), shape);
    }

    [Fact]
    public void A_socket_past_the_footprint_is_refused_naming_the_room()
    {
        Assert.True(LevelLayout.TryShape(Room("hall2_a-e-h-2x2", 2, new DoorSocket(RoomSide.East, 1)), out _, out _));
        Assert.False(LevelLayout.TryShape(Room("hall2_a-e-h-2x2", 2, new DoorSocket(RoomSide.East, 2)), out _, out var error));
        Assert.Contains("hall2_a-e-h-2x2", error);
    }

    [Fact]
    public void A_socket_given_twice_is_refused()
    {
        Assert.False(LevelLayout.TryShape(Room("drift_a-ew-l", 1, new DoorSocket(RoomSide.East, 0), new DoorSocket(RoomSide.East, 0)), out _, out _));
    }

    [Fact]
    public void A_room_given_no_socket_at_all_is_refused()
    {
        Assert.False(LevelLayout.TryShape(Room("drift_a-ew-l", 1), out _, out _));
    }
}
