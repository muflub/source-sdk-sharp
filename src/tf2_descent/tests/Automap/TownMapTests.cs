using SourceSharp.Abi;

using TF2.Descent.Rules.Town;
using TF2.Descent.Server.Automap;
using TF2.Descent.Server.Town;
using TF2.Descent.Shared;
using TF2.Descent.Tests.Town;

using Xunit;

namespace TF2.Descent.Tests.Automap;

/// <summary>
/// The town's map (the user, 2026-12-06: "can town also have a map showing the vendors and way
/// down?"): the town's plan as automap rooms, each building named for its stall and holding the
/// marks of the stalls at its door, the way down at the mine head, sent to a hero in town.
/// </summary>
public sealed class TownMapTests
{
    /// <summary>Every stall placed where the rig's town has its marker (the generator's places).</summary>
    private static IReadOnlyList<(int Stall, Vector At)> Placed()
    {
        var markers = new TownRig.FakeWorld().Markers;
        return [.. TownStalls.All.Select((s, i) => (i, markers[s.Marker]))];
    }

    private static readonly Vector Portal = new(-1136f, 0f, 0f);

    [Fact]
    public void The_town_is_its_valley_its_street_its_six_buildings_and_its_mine_head()
    {
        var rooms = TownMap.Rooms(Placed(), Portal);

        Assert.Equal(Enumerable.Range(0, 9).Select(i => (byte)i), rooms.Select(r => r.Room));
        var valley = TownLayout.Valley;
        Assert.Equal((-1536, -1024, 1536, 1024), (rooms[0].MinX, rooms[0].MinY, rooms[0].MaxX, rooms[0].MaxY));
        Assert.Equal(((short)valley.MinX, (short)valley.MaxY), (rooms[0].MinX, rooms[0].MaxY));
        Assert.Equal("", rooms[TownMap.Valley].Label);
        Assert.Equal("", rooms[TownMap.Street].Label);
        Assert.Equal(TownMap.MineToken, rooms[8].Label);
        Assert.All(rooms, r => Assert.Equal(0, r.Storey));
    }

    [Fact]
    public void Each_building_is_named_for_the_stall_at_its_door()
    {
        var rooms = TownMap.Rooms(Placed(), null);

        Assert.Equal(["#Descent_Vendor_Hale", "#Descent_Vendor_Spy", "#Descent_Vendor_Medic", "#Descent_Vendor_Scout",
                      "#Descent_Stash_Title", "#Descent_Vendor_Engineer"],
                     rooms.Skip(TownMap.FirstBuilding).Take(6).Select(r => r.Label));
        var store = rooms[TownMap.FirstBuilding];
        Assert.Equal((-1024, 288, -576, 672), (store.MinX, store.MinY, store.MaxX, store.MaxY));
        var smithy = rooms[TownMap.FirstBuilding + 5];
        Assert.Equal((276, -672, 724, -288), (smithy.MinX, smithy.MinY, smithy.MaxX, smithy.MaxY));
    }

    [Fact]
    public void Every_stall_is_marked_with_its_own_kind_where_it_stands_in_its_buildings_room()
    {
        var rooms = TownMap.Rooms(Placed(), null);
        var markers = new TownRig.FakeWorld().Markers;

        var marks = rooms.SelectMany(r => r.View().Marks.Select(m => (r.Room, m.Kind, m.X, m.Y))).Where(m => m.Kind != AutomapMarkKind.Stairs).ToList();

        Assert.Equal(TownStalls.All.Count, marks.Count);
        Assert.Equal(TownStalls.All.Count, marks.Select(m => m.Kind).Distinct().Count());
        foreach (var (stall, i) in TownStalls.All.Select((s, i) => (s, i)))
        {
            var mark = Assert.Single(marks, m => m.Kind == TownMap.KindOf(stall));
            var at = markers[stall.Marker];
            Assert.Equal(((short)at.X, (short)at.Y), ((short)mark.X, (short)mark.Y));
        }
        // The Engineer's two and his bench stand at the smithy: its room holds all three.
        Assert.Equal([AutomapMarkKind.Repair, AutomapMarkKind.Armourer, AutomapMarkKind.Bench],
                     marks.Where(m => m.Room == TownMap.FirstBuilding + 5).Select(m => m.Kind));
    }

    [Fact]
    public void The_way_down_is_the_stairs_at_the_shaft()
    {
        var mine = TownMap.Rooms(Placed(), null)[8].View();

        var stairs = Assert.Single(mine.Marks);
        Assert.Equal((AutomapMarkKind.Stairs, (int)TownLayout.ShaftX, 0), (stairs.Kind, stairs.X, stairs.Y));
        Assert.InRange(stairs.X, mine.MinX, mine.MaxX);
        Assert.InRange(stairs.Y, mine.MinY, mine.MaxY);
    }

    [Fact]
    public void The_portal_pads_are_marked_in_the_valley_when_the_town_has_them()
    {
        var with = TownMap.Rooms(Placed(), Portal)[TownMap.Valley].View();
        var without = TownMap.Rooms(Placed(), null)[TownMap.Valley].View();

        Assert.Equal([(AutomapMarkKind.Portal, -1136, 0)], with.Marks.Select(m => (m.Kind, m.X, m.Y)));
        Assert.Empty(without.Marks);
    }

    [Fact]
    public void A_stall_the_town_did_not_stand_has_no_mark()
    {
        var some = Placed().Where(p => TownStalls.All[p.Stall].Id != "bench").ToList();

        var marks = TownMap.Rooms(some, null).SelectMany(r => r.View().Marks).Select(m => m.Kind).ToList();

        Assert.DoesNotContain(AutomapMarkKind.Bench, marks);
        Assert.Contains(AutomapMarkKind.Repair, marks);
    }

    [Fact]
    public void A_hero_in_town_is_sent_the_whole_map_behind_a_sync()
    {
        var rig = new TownRig();
        var map = new TownMap(rig.Service, rig.World, rig.Owner.Gear.Hero.Heroes, rig.Owner.Wire, rig.Owner.Gear.Log);
        int from = rig.Mark;

        Assert.True(map.Send(TownRig.Index));

        var sync = Assert.Single(rig.Of<AutomapSync>(from));
        var rooms = rig.Of<AutomapRoom>(from);
        Assert.Equal(9, sync.Rooms);
        Assert.Equal(9, rooms.Count);
        Assert.All(rig.Sent(from), s => Assert.Equal(TownRig.Index, s.Player));
        Assert.All(rig.Sent(from), s => Assert.InRange(s.Bytes.Length, 1, 255));   // each fits one user message
        Assert.Equal(TownStalls.All.Count + 1, rooms.Sum(r => r.View().Marks.Count));
    }

    [Fact]
    public void Off_the_town_nothing_is_sent()
    {
        var rig = new TownRig(place: false);
        var map = new TownMap(rig.Service, rig.World, rig.Owner.Gear.Hero.Heroes, rig.Owner.Wire, rig.Owner.Gear.Log);
        int from = rig.Mark;

        Assert.False(map.Send(TownRig.Index));
        Assert.Empty(rig.Sent(from));
    }
}
