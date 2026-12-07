using SourceSharp.Abi;
using SourceSharp.Shared;

using TF2.Descent.Server.Automap;
using TF2.Descent.Server.Hero;
using TF2.Descent.Server.Level;
using TF2.Descent.Shared;
using TF2.Descent.Tests.Hero;
using TF2.Descent.Tests.Level;

using Xunit;

using AutomapRoomWire = TF2.Descent.Shared.AutomapRoom;

namespace TF2.Descent.Tests.Automap;

/// <summary>
/// The automap revealed room by room by the server (plan_descent_logic UI5; plan_tf2_rpg 2m):
/// a room reaches the hero's client when he stands in it and never before, with its outline,
/// door stubs and markers; a spawn resyncs; a level starts every map empty. Over the committed
/// depth 1 seed 1 level.
/// </summary>
public sealed class AutomapServiceTests
{
    private static readonly LevelData Level = LevelFixture.Committed().Read();

    private sealed class Levels : ILevelData
    {
        public LevelData? Current { get; set; } = Level;
        public TF2.Descent.Ai.Level.HordeLevel? Horde => null;
    }

    private sealed class Kit
    {
        public readonly HeroRig Hero = new();
        public readonly RecordingEngine Wire = new();
        public readonly Levels Levels = new();
        public readonly LevelMemory Memory;
        public readonly AutomapService Automap;
        public readonly HeroComponent Component;
        public Vector At = new(-99_999, -99_999, -99_999);

        /// <summary>A hot reload's new build's automap over <paramref name="before"/>'s world (plan_descent_logic L35).</summary>
        public Kit(Kit before)
        {
            Hero = before.Hero;
            Wire = before.Wire;
            Levels = before.Levels;
            Memory = before.Memory;
            Wire.ReturnsEachCall("Entities.GetOrigin", () => At);
            Automap = new AutomapService(Levels, Hero.Heroes, Hero.Sheets, Wire, Wire, new Party.OneParty(),
                                         new Server.Party.InMemoryParties(Hero.Rules, new Party.PartyChanges().Hooks),
                                         new Server.Party.EnginePartySlots(Hero.Heroes, Hero.Keys()), Memory, Hero.Log);
            Component = before.Component;
        }

        public Kit()
        {
            Wire.ReturnsEachCall("Entities.GetOrigin", () => At);
            Memory = new LevelMemory(Hero.Log);
            Automap = new AutomapService(Levels, Hero.Heroes, Hero.Sheets, Wire, Wire, new Party.OneParty(),
                                         new Server.Party.InMemoryParties(Hero.Rules, new Party.PartyChanges().Hooks),
                                         new Server.Party.EnginePartySlots(Hero.Heroes, Hero.Keys()), Memory, Hero.Log);
            Component = Hero.Join()!;
        }

        /// <summary>The hero on the floor of room <paramref name="room"/>, in its middle, and one look.</summary>
        public void StandIn(int room)
        {
            var r = Level.Rooms[room];
            At = new Vector(r.Centre.X, r.Centre.Y, r.Min.Z + 16);
            Assert.Equal(room, Level.RoomAt(At));       // the stimulus is where it means to be
            Automap.Poll();
        }

        public IReadOnlyList<(string Key, int Player, byte[] Bytes)> Sent =>
            [.. Wire.Calls.Where(c => c.Member == "UserMessages.Send").Select(c => (c.ArgAs<string>(0), c.ArgAs<int>(2), c.ArgAs<byte[]>(4)))];

        public IReadOnlyList<AutomapRoomView> Rooms(int from = 0) =>
            [.. Sent.Skip(from).Where(s => s.Key == KeyOf<AutomapRoomWire>()).Select(s =>
            {
                var reader = new UserMessageReader(s.Bytes);
                return AutomapRoomWire.Read(ref reader).View();
            })];

        /// <summary>The explored rooms sent (entered, or revealed): not the discovered ones beside them.</summary>
        public IReadOnlyList<AutomapRoomView> Explored(int from = 0) => [.. Rooms(from).Where(r => !r.Discovered)];

        /// <summary>The discovered rooms sent: outlines through a door of an explored room.</summary>
        public IReadOnlyList<AutomapRoomView> Discovered(int from = 0) => [.. Rooms(from).Where(r => r.Discovered)];
    }

    private static string KeyOf<T>() where T : IUserMessagePayload<T> => T.Key;

    private static int Arrival => Level.Rooms.Single(r => r.Role == LevelRoomRole.Arrival).Id;

    private static int Exit => Level.Exit!.Room;

    private static int Neighbour(int room) => Level.Neighbours(room).First();

    [Fact]
    public void A_hot_reload_carries_each_heros_map_of_the_level()
    {
        var k = new Kit();
        k.StandIn(Arrival);
        int seen = k.Automap.MapOf(Hero.HeroRig.Index).RoomsSeen.Count;
        var after = new Kit(k);

        TF2.Descent.Tests.Reload.CarryRig.Carry(k.Automap, after.Automap);
        after.Automap.OnLevelCarried(Level.Map);

        Assert.True(seen > 0);
        Assert.Equal(k.Automap.MapOf(Hero.HeroRig.Index).RoomsSeen, after.Automap.MapOf(Hero.HeroRig.Index).RoomsSeen);
        Assert.Empty(new Kit(k).Automap.MapOf(Hero.HeroRig.Index).RoomsSeen);   // the negative control: no carry, no map
    }

    [Fact]
    public void Standing_in_no_room_sends_nothing()
    {
        var k = new Kit();

        k.Automap.Poll();

        Assert.Empty(k.Sent);
    }

    [Fact]
    public void Standing_in_the_arrival_room_sends_it_with_its_outline()
    {
        var k = new Kit();

        k.StandIn(Arrival);

        var room = Assert.Single(k.Explored());
        var r = Level.Rooms[Arrival];
        Assert.Equal((Arrival, (int)r.Min.X, (int)r.Min.Y, (int)r.Max.X, (int)r.Max.Y), (room.Room, room.MinX, room.MinY, room.MaxX, room.MaxY));
        Assert.Equal(r.Label, room.Label);
    }

    [Fact]
    public void An_unentered_room_is_absent_from_every_byte_sent()
    {
        var k = new Kit();
        string exitLabel = Level.Rooms[Exit].Label;
        Assert.NotEmpty(exitLabel);                      // "Way down": a needle the exit room alone would carry
        Assert.NotEqual(Arrival, Exit);

        k.StandIn(Arrival);
        k.StandIn(Neighbour(Arrival));

        Assert.DoesNotContain(Exit, k.Explored().Select(r => r.Room));
        var needle = System.Text.Encoding.UTF8.GetBytes(exitLabel);
        Assert.All(k.Sent, s => Assert.True(s.Bytes.AsSpan().IndexOf(needle) < 0, $"{s.Key} carries the exit room's label"));
    }

    [Fact]
    public void The_exit_room_is_sent_once_entered_and_carries_its_label()
    {
        var k = new Kit();

        k.StandIn(Exit);

        var room = Assert.Single(k.Explored());
        Assert.Equal((Exit, Level.Rooms[Exit].Label), (room.Room, room.Label));
    }

    [Fact]
    public void Each_room_entered_is_sent_once_and_only_it()
    {
        var k = new Kit();
        int next = Neighbour(Arrival);

        k.StandIn(Arrival);
        k.StandIn(next);
        k.StandIn(Arrival);
        k.StandIn(next);

        Assert.Equal([Arrival, next], k.Explored().Select(r => r.Room));
    }

    [Fact]
    public void A_room_carries_a_stub_for_every_door_it_has()
    {
        var k = new Kit();

        k.StandIn(Arrival);

        var room = Assert.Single(k.Explored());
        var doors = Level.Doors.Where(d => d.RoomA == Arrival || d.RoomB == Arrival).ToList();
        Assert.NotEmpty(doors);
        Assert.Equal(doors.Select(d => ((int)d.Position.X, (int)d.Position.Y)).Order(),
                     room.Doors.Select(d => (d.X, d.Y)).Order());
    }

    [Fact]
    public void The_way_down_is_marked_only_once_its_room_is_revealed()
    {
        var k = new Kit();
        k.StandIn(Arrival);
        Assert.DoesNotContain(k.Explored(), r => r.Room == Exit);
        int from = k.Sent.Count;

        k.StandIn(Exit);

        var room = Assert.Single(k.Explored(from));
        var exit = Level.Exit!.Position;
        Assert.Contains(new AutomapMark(AutomapMarkKind.Stairs, (int)MathF.Round(exit.X), (int)MathF.Round(exit.Y)), room.Marks);
    }

    [Fact]
    public void The_way_in_is_marked_in_the_arrival_room()
    {
        var k = new Kit();

        k.StandIn(Arrival);

        var room = Assert.Single(k.Explored());
        var arrival = Level.Markers.Single(m => m.Kind == TF2.Descent.Server.Level.LevelMarkerKind.Arrival && m.Room == Arrival).Position;
        Assert.Contains(new AutomapMark(AutomapMarkKind.Stairs, (int)MathF.Round(arrival.X), (int)MathF.Round(arrival.Y)), room.Marks);
    }

    [Fact]
    public void The_wire_of_a_room_the_map_has_not_revealed_is_refused()
    {
        var k = new Kit();
        k.StandIn(Arrival);
        var map = k.Automap.MapOf(HeroRig.Index);

        Assert.NotNull(k.Automap.Wire(map, LevelAdapters.RoomKey(Arrival), "viewer"));      // the positive arm
        Assert.Null(k.Automap.Wire(map, LevelAdapters.RoomKey(Exit), "viewer"));
    }

    [Fact]
    public void Rooms_go_to_the_hero_alone()
    {
        var k = new Kit();

        k.StandIn(Arrival);

        Assert.NotEmpty(k.Sent);
        Assert.All(k.Sent, s => Assert.Equal(HeroRig.Index, s.Player));
    }

    [Fact]
    public void A_spawn_resyncs_the_whole_map_behind_a_sync()
    {
        var k = new Kit();
        k.StandIn(Arrival);
        k.StandIn(Neighbour(Arrival));
        int from = k.Sent.Count;

        k.Automap.OnSpawned(k.Component.Player, 0f);

        var sent = k.Sent.Skip(from).ToList();
        Assert.Equal(KeyOf<AutomapSync>(), sent[0].Key);
        Assert.Equal(new[] { Arrival, Neighbour(Arrival) }.Order(), k.Explored(from).Select(r => r.Room).Order());
    }

    [Fact]
    public void A_new_level_starts_the_map_empty()
    {
        var k = new Kit();
        k.StandIn(Arrival);
        k.StandIn(Neighbour(Arrival));

        k.Automap.OnLevelShutdown();
        int from = k.Sent.Count;
        k.Automap.OnSpawned(k.Component.Player, 0f);
        k.StandIn(Arrival);

        var sync = k.Sent.Skip(from).First();
        var reader = new UserMessageReader(sync.Bytes);
        Assert.Equal(0, AutomapSync.Read(ref reader).Rooms);
        Assert.Equal([Arrival], k.Explored(from).Select(r => r.Room));
    }

    /// <summary>Leaves the level the kit stands on for <paramref name="next"/> and comes back, as the lifecycle runs it.</summary>
    private static void LeaveAndComeBack(Kit k, string next)
    {
        k.Automap.OnLevelShutdown();
        var home = k.Levels.Current!;
        k.Memory.Enter(next, hosted: false);
        k.Levels.Current = home with { Map = next };
        k.Automap.Poll();
        k.Automap.OnLevelShutdown();
        k.Memory.Enter(home.Map, hosted: false);
        k.Levels.Current = home;
    }

    [Fact]
    public void A_level_left_and_entered_again_keeps_the_rooms_explored()
    {
        var k = new Kit();
        k.Memory.Enter(Level.Map, hosted: false);
        k.StandIn(Arrival);
        k.StandIn(Neighbour(Arrival));

        LeaveAndComeBack(k, "tf2_descent-2-s1");
        int from = k.Sent.Count;
        k.Automap.OnSpawned(k.Component.Player, 0f);

        var reader = new UserMessageReader(k.Sent.Skip(from).First().Bytes);
        Assert.True(AutomapSync.Read(ref reader).Rooms >= 2);
        Assert.Equal(new[] { Arrival, Neighbour(Arrival) }.Order(), k.Explored(from).Select(r => r.Room).Order());
        Assert.Equal(2, k.Automap.MapOf(k.Component.Player.EntryIndex).RoomsSeen.Count);
    }

    [Fact]
    public void A_room_explored_before_is_not_sent_again_on_entering_it()
    {
        var k = new Kit();
        k.Memory.Enter(Level.Map, hosted: false);
        k.StandIn(Arrival);

        LeaveAndComeBack(k, "tf2_descent-2-s1");
        int from = k.Sent.Count;
        k.StandIn(Arrival);

        Assert.Empty(k.Explored(from));
    }

    [Fact]
    public void A_new_seed_at_the_depth_starts_the_map_empty()
    {
        var k = new Kit();
        k.Memory.Enter(Level.Map, hosted: false);
        k.StandIn(Arrival);

        LeaveAndComeBack(k, "tf2_descent-1-s2");
        int from = k.Sent.Count;
        k.Automap.OnSpawned(k.Component.Player, 0f);

        var reader = new UserMessageReader(k.Sent.Skip(from).First().Bytes);
        Assert.Equal(0, AutomapSync.Read(ref reader).Rooms);
        Assert.Empty(k.Explored(from));
    }

    [Fact]
    public void A_hosted_level_keeps_no_map()
    {
        var k = new Kit();
        k.Memory.Enter(Level.Map, hosted: true);
        k.StandIn(Arrival);

        k.Automap.OnLevelShutdown();
        k.Memory.Enter(Level.Map, hosted: true);
        int from = k.Sent.Count;
        k.Automap.OnSpawned(k.Component.Player, 0f);

        var reader = new UserMessageReader(k.Sent.Skip(from).First().Bytes);
        Assert.Equal(0, AutomapSync.Read(ref reader).Rooms);
    }

    [Fact]
    public void Off_a_level_nothing_is_revealed()
    {
        var k = new Kit();
        k.Levels.Current = null;

        k.At = Level.Rooms[Arrival].Centre;
        k.Automap.Poll();

        Assert.Empty(k.Sent);
    }

    [Fact]
    public void Reveal_all_sends_every_room_once()
    {
        var k = new Kit();
        k.StandIn(Arrival);
        int from = k.Sent.Count;

        k.Automap.RevealAll(HeroRig.Index);

        Assert.Equal(Level.Rooms.Select(r => r.Id).Where(r => r != Arrival).Order(), k.Explored(from).Select(r => r.Room).Order());
    }

    [Fact]
    public void A_used_shrine_shows_used_on_the_map_of_a_hero_who_has_its_room()
    {
        var k = new Kit();
        var shrine = Level.Markers.First(m => m.Kind == TF2.Descent.Server.Level.LevelMarkerKind.Shrine);
        k.StandIn(shrine.Room);
        Assert.Contains(k.Explored().Single().Marks, m => m.Kind == AutomapMarkKind.ShrineUnused);
        int from = k.Sent.Count;

        k.Automap.ShrineUsed(LevelAdapters.MarkerKey(shrine.Id));

        var room = Assert.Single(k.Rooms(from));
        Assert.Contains(room.Marks, m => m.Kind == AutomapMarkKind.ShrineUsed);
    }

    // ---- discovered rooms (user 2026-11-15) ----

    /// <summary>The rooms through a door of <paramref name="room"/>, not it.</summary>
    private static int[] Beyond(int room) => [.. Level.Neighbours(room).Distinct().Order()];

    [Fact]
    public void Entering_a_room_sends_its_neighbours_as_discovered_outlines()
    {
        var k = new Kit();

        k.StandIn(Arrival);

        var discovered = k.Discovered();
        Assert.Equal(Beyond(Arrival), discovered.Select(r => r.Room).Order());
        foreach (var room in discovered)
        {
            var r = Level.Rooms[room.Room];
            Assert.Equal(((int)r.Min.X, (int)r.Min.Y, (int)r.Max.X, (int)r.Max.Y), (room.MinX, room.MinY, room.MaxX, room.MaxY));
            Assert.Equal("", room.Label);
            Assert.Empty(room.Marks);
            Assert.NotEmpty(room.Doors);
        }
    }

    [Fact]
    public void A_discovered_room_is_sent_explored_once_entered()
    {
        var k = new Kit();
        int next = Neighbour(Arrival);
        k.StandIn(Arrival);
        Assert.Contains(k.Discovered(), r => r.Room == next);
        int from = k.Sent.Count;

        k.StandIn(next);

        var room = Assert.Single(k.Explored(from));
        Assert.Equal((next, Level.Rooms[next].Label), (room.Room, room.Label));
        Assert.DoesNotContain(k.Discovered(from), r => r.Room == next || r.Room == Arrival);
    }

    [Fact]
    public void A_room_two_doors_from_every_room_entered_is_never_sent()
    {
        var k = new Kit();

        k.StandIn(Arrival);

        int[] known = [Arrival, .. Beyond(Arrival)];
        var far = Level.Rooms.Select(r => r.Id).Where(r => !known.Contains(r)).ToList();
        Assert.NotEmpty(far);                                       // the level has rooms two doors on
        Assert.DoesNotContain(k.Rooms(), r => far.Contains(r.Room));
    }

    [Fact]
    public void A_spawn_resends_the_discovered_rooms_behind_the_explored_ones()
    {
        var k = new Kit();
        k.StandIn(Arrival);
        int from = k.Sent.Count;

        k.Automap.OnSpawned(k.Component.Player, 0f);

        var reader = new UserMessageReader(k.Sent[from].Bytes);
        Assert.Equal(1 + Beyond(Arrival).Length, AutomapSync.Read(ref reader).Rooms);
        Assert.Equal(Beyond(Arrival), k.Discovered(from).Select(r => r.Room).Order());
    }

    [Fact]
    public void The_discovered_wire_of_an_entered_room_or_a_far_one_is_refused()
    {
        var k = new Kit();
        k.StandIn(Arrival);
        var map = k.Automap.MapOf(HeroRig.Index);
        int far = Level.Rooms.Select(r => r.Id).First(r => r != Arrival && !Beyond(Arrival).Contains(r));

        Assert.NotNull(k.Automap.DiscoveredWire(map, LevelAdapters.RoomKey(Neighbour(Arrival))));   // the positive arm
        Assert.Null(k.Automap.DiscoveredWire(map, LevelAdapters.RoomKey(Arrival)));
        Assert.Null(k.Automap.DiscoveredWire(map, LevelAdapters.RoomKey(far)));
    }

    [Fact]
    public void Every_room_of_the_level_fits_one_user_message()
    {
        var k = new Kit();
        k.Automap.RevealAll(HeroRig.Index);
        var map = k.Automap.MapOf(HeroRig.Index);
        Assert.Equal(Level.Rooms.Length, map.RoomsSeen.Count);

        Span<byte> buffer = stackalloc byte[UserMessageSender.MaxPayloadBytes];
        foreach (var room in map.RoomsSeen)
        {
            var wire = k.Automap.Wire(map, room, "viewer")!.Value;
            Assert.True(wire.Write(buffer) > 0, $"room {room} does not fit");
        }
    }

    [Fact]
    public void A_room_at_the_most_doors_and_marks_and_the_longest_label_fits_one_user_message()
    {
        var wire = new AutomapRoomWire
        {
            Room = 254, Storey = 3, MinX = short.MinValue, MinY = short.MinValue, MaxX = short.MaxValue, MaxY = short.MaxValue,
            Label = new string('x', AutomapRoomWire.MaxLabel),
            DoorX = new short[AutomapRoomWire.MaxDoors], DoorY = new short[AutomapRoomWire.MaxDoors],
            DoorWidth = new short[AutomapRoomWire.MaxDoors], DoorAlongY = new byte[AutomapRoomWire.MaxDoors],
            MarkKind = new byte[AutomapRoomWire.MaxMarks], MarkX = new short[AutomapRoomWire.MaxMarks], MarkY = new short[AutomapRoomWire.MaxMarks],
            Discovered = 1,
        };

        Span<byte> buffer = stackalloc byte[UserMessageSender.MaxPayloadBytes];
        Assert.True(wire.Write(buffer) > 0);
    }
}
