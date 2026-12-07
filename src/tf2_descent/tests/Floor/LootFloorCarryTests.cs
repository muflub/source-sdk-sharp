using TF2.Descent.Server.Loot;
using TF2.Descent.Tests.Reload;
using Xunit;

namespace TF2.Descent.Tests.Floor;

/// <summary>
/// A hot reload carries the floor (plan_descent_logic L35): the reloaded build joins the loot
/// pool the build before made and lays each drop where it lay, its seats its heroes', so the
/// loot is still takeable; before it the floor came back empty with no pool.
/// </summary>
public sealed class LootFloorCarryTests
{
    private const string Map = "tf2_descent-1-s1";

    private static (LootRig Rig, LootFloor After) Reloaded(Action<LootRig>? play = null)
    {
        var rig = new LootRig();
        play?.Invoke(rig);
        var after = rig.NewFloor();
        CarryRig.Carry(rig.Floor, after, rig.Engine);
        after.OnLevelCarried(Map);
        return (rig, after);
    }

    [Fact]
    public void A_drop_lies_where_it_lay_with_its_seats_after_a_hot_reload_on_the_pool_the_build_before_made()
    {
        FloorDrop? drop = null;
        var (rig, after) = Reloaded(r => drop = r.Drop(LootRig.InRoom(1), australiumA: 7));

        var again = Assert.Single(after.Drops);
        Assert.Equal(drop!.Position, again.Position);
        Assert.Equal(drop.Seats.Select(s => (s.Hero, s.Item!.Id, s.Australium)), again.Seats.Select(s => (s.Hero, s.Item!.Id, s.Australium)));
        Assert.True(again.OnEntity);
        Assert.Equal(LootFloor.PoolSize, after.Made);
        Assert.Equal(LootFloor.PoolSize, rig.Spawner.Made);   // no entity made again
        Assert.True(after.Ready);
    }

    [Fact]
    public async Task An_item_on_the_floor_is_taken_after_a_hot_reload()
    {
        FloorDrop? drop = null;
        var (rig, after) = Reloaded(r => drop = r.Drop(LootRig.InRoom(1)));
        long item = drop!.Seats[0].Item!.Id;
        await rig.Memory.Load(LootRig.A);

        after.Resync(LootRig.SlotA);

        Assert.Equal(TakeOutcome.Taken, await after.Take(after.Drops.Single(), LootRig.SlotA, touch: false));
        Assert.Contains(rig.Memory.Find(LootRig.A)!.Inventory.Backpack, b => b.Value.Id == item);
    }

    [Fact]
    public void A_reloaded_floor_with_nothing_carried_stays_empty_and_not_ready()
    {
        // The negative control: the reload before the carry.
        var rig = new LootRig();
        rig.Drop(LootRig.InRoom(1));
        var after = rig.NewFloor();

        after.OnLevelCarried(Map);

        Assert.Empty(after.Drops);
        Assert.False(after.Ready);
    }
}
