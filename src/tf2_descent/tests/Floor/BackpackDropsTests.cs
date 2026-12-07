using SourceSharp.Abi;
using SourceSharp.Host.Sdk;

using TF2.Descent.Rules.Items;
using TF2.Descent.Server.Items;
using TF2.Descent.Server.Loot;
using TF2.Descent.Tests.Hero;
using TF2.Descent.Tests.Items.Ledger;

using Xunit;

using static TF2.Descent.Tests.Floor.LootRig;

namespace TF2.Descent.Tests.Floor;

/// <summary>
/// A backpack item dropped (the inventory's Drop, plan_descent_logic L33) lies where the hero
/// stands as a floor drop with his seat: he takes it back as any loot, its pickup sound with it,
/// and the level memory keeps it over a level change (L27); hosted, through the hosted ledger.
/// </summary>
public sealed class BackpackDropsTests
{
    private const string Map = "tf2_descent-1-s1";

    private static readonly Vector Feet = InRoom(0);

    private static BackpackDrops Drops(LootRig r) => new(r.Ledger, r.Floor, r.Log);

    /// <summary>A shovel minted into hero A's backpack in the rig's in-memory ledger: its cell and id.</summary>
    private static async Task<(int Cell, long Id)> Shovel(LootRig r)
    {
        await r.Memory.Load(A);
        var given = await r.Memory.Give(A, "shovel", 0, 1);
        var added = Assert.Single(given.Change!.Added);
        return (added.Slot, added.Id);
    }

    [Fact]
    public async Task A_dropped_item_lies_where_the_hero_stands_as_his_floor_drop()
    {
        var r = new LootRig();
        var (cell, id) = await Shovel(r);

        var answer = await Drops(r).Drop(A, SlotA, cell, Feet);

        Assert.True(answer.Ok);
        var drop = Assert.Single(r.Floor.Drops);
        Assert.Equal(Feet, drop.Position);
        var seat = Assert.Single(drop.Seats);
        Assert.Equal((A, SlotA, id), (seat.Hero, seat.Player, seat.Item!.Id));
        Assert.True(drop.OnEntity);
        Assert.Contains(r.Memory.Floor, f => f.Id == id);
        Assert.DoesNotContain(r.Memory.Find(A)!.Inventory.Backpack.Values, h => h.Id == id);
    }

    [Fact]
    public async Task A_dropped_item_is_taken_back_with_its_pickup_sound()
    {
        var r = new LootRig();
        var (cell, id) = await Shovel(r);
        await Drops(r).Drop(A, SlotA, cell, Feet);

        Assert.Equal(TakeOutcome.Taken, await r.Floor.Take(r.Floor.Drops.Single(), SlotA, touch: false));

        Assert.Contains(r.Memory.Find(A)!.Inventory.Backpack.Values, h => h.Id == id);
        Assert.Empty(r.Floor.Drops);
        var played = Assert.Single(r.Engine.Calls, c => c.Member == "Sound.EmitAmbientSound");
        Assert.Equal(PickupSoundFixtures.ShovelSound, played.ArgAs<string>(2));
    }

    [Fact]
    public async Task A_refused_drop_lays_nothing_on_the_floor()
    {
        var r = new LootRig();
        await r.Memory.Load(A);

        var answer = await Drops(r).Drop(A, SlotA, 37, Feet);

        Assert.False(answer.Ok);
        Assert.Empty(r.Floor.Drops);
    }

    /// <summary>The item stays on the ledger's floor only (a hosted join recovers it); the new level's floor gets nothing.</summary>
    [Fact]
    public async Task A_drop_answered_after_the_level_ended_lays_nothing_on_the_new_level_s_floor()
    {
        var ledger = new HeldLedger();
        var r = new LootRig(ledger: ledger.Proxy);
        var item = new LedgerItem(77, Roll("shovel"), ItemPlace.Backpack, 3);

        var dropping = Drops(r).Drop(A, SlotA, 3, Feet);
        r.NextLevel();
        ledger.BackpackDrops.Single().SetResult(new LedgerResult(true, null, null,
            new ItemsChanged(A, "drop", [], [item], [], [], 0, 0)));

        Assert.True((await dropping).Ok);
        Assert.Empty(r.Floor.Drops);
    }

    [Fact]
    public async Task A_drop_answered_in_the_same_level_lays_the_item_the_ledger_took_out()
    {
        var ledger = new HeldLedger();
        var r = new LootRig(ledger: ledger.Proxy);
        var item = new LedgerItem(77, Roll("shovel"), ItemPlace.Backpack, 3);

        var dropping = Drops(r).Drop(A, SlotA, 3, Feet);
        ledger.BackpackDrops.Single().SetResult(new LedgerResult(true, null, null,
            new ItemsChanged(A, "drop", [], [item], [], [], 0, 0)));
        await dropping;

        Assert.Equal(77, Assert.Single(r.Floor.Drops).SeatOf(SlotA)!.Item!.Id);
    }

    [Fact]
    public async Task A_dropped_item_is_kept_by_the_level_memory_over_a_level_change()
    {
        var r = new LootRig(ready: false);
        r.Kept.Enter(Map, hosted: false);
        r.Floor.OnLevelReady(Map);
        var (cell, id) = await Shovel(r);
        await Drops(r).Drop(A, SlotA, cell, Feet);

        r.Floor.OnLevelShutdownPreEntity();
        if (r.Kept.Leaving() is { } kept)
            kept.LedgerFloor = r.Memory.KeepFloor();
        r.Spawner.NewLevel();
        r.Memory.NewLevel();
        r.Kept.Enter("tf2_descent-2-s1", hosted: false);
        r.Kept.Enter(Map, hosted: false);
        r.Memory.RestoreFloor(Assert.IsType<LedgerFloor>(r.Kept.Kept(Map)?.LedgerFloor));
        r.Floor.OnLevelReady(Map);
        r.Floor.OnClientActive(SlotA);

        var again = Assert.Single(r.Floor.Drops);
        Assert.Equal(Feet, again.Position);
        Assert.Equal(id, again.SeatOf(SlotA)!.Item!.Id);
        Assert.Equal(TakeOutcome.Taken, await r.Floor.Take(again, SlotA, touch: false));
        Assert.Contains(r.Memory.Find(A)!.Inventory.Backpack.Values, h => h.Id == id);
    }

    [Fact]
    public async Task A_hosted_drop_lies_on_the_floor_and_is_taken_back_through_the_hosted_ledger()
    {
        var host = new FakeHostItems(LootRig.Rules);
        host.AddCharacter(A, LootRig.Rules.Heroes.New("soldier", "a"));
        var hosted = new HostedItemLedger(LootRig.Rules, new HeroRig.ListHooks<IItemLedgerHook>([]), host, new RecordingLog());
        var r = new LootRig(ledger: hosted);
        host.Reserve(A, 0, Roll("shovel"));
        var floor = Assert.Single((await hosted.KillDrop(new KillDrop(A, 0, 1, "soldier", 1, default))).Items);
        Assert.True((await hosted.Claim(A, floor.Id)).Ok);
        int cell = hosted.Find(A)!.Inventory.Backpack.Single(p => p.Value.Id == floor.Id).Key;

        Assert.True((await Drops(r).Drop(A, SlotA, cell, Feet)).Ok);
        Assert.Equal(TakeOutcome.Taken, await r.Floor.Take(Assert.Single(r.Floor.Drops), SlotA, touch: false));

        Assert.Contains(hosted.Find(A)!.Inventory.Backpack.Values, h => h.Id == floor.Id);
        Assert.Equal(HostOwnerKind.Character, host.Items[hosted.HostIdOf(floor.Id)!].Owner);
    }
}
