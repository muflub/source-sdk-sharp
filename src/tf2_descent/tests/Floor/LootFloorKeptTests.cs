using SourceSharp.Abi;

using TF2.Descent.Rules.Items;
using TF2.Descent.Server.Items;
using TF2.Descent.Server.Level;
using TF2.Descent.Server.Loot;
using TF2.Descent.Tests.Hero;
using TF2.Descent.Tests.Items.Ledger;

using Xunit;

namespace TF2.Descent.Tests.Floor;

/// <summary>
/// The loot left on a level's floor stays when the level is left and entered again (plan_descent_logic
/// L27): the floor's drops and seats, and the item ledger's items and piles they name.
/// </summary>
public sealed class LootFloorKeptTests
{
    private const string Map = "tf2_descent-1-s1";

    private static LootRig Entered()
    {
        var rig = new LootRig(ready: false);
        rig.Kept.Enter(Map, hosted: false);
        rig.Floor.OnLevelReady(Map);
        return rig;
    }

    /// <summary>Leaves for <paramref name="next"/> and enters the level again, the ledger's floor kept and given back as the item ledger does it.</summary>
    private static void LeaveAndComeBack(LootRig rig, string next = "tf2_descent-2-s1")
    {
        rig.Floor.OnLevelShutdownPreEntity();
        if (rig.Kept.Leaving() is { } kept)
            kept.LedgerFloor = rig.Memory.KeepFloor();
        rig.Spawner.NewLevel();
        rig.Memory.NewLevel();
        rig.Kept.Enter(next, hosted: false);
        rig.Kept.Enter(Map, hosted: false);
        if (rig.Kept.Kept(Map)?.LedgerFloor is { } floor)
            rig.Memory.RestoreFloor(floor);
        rig.Floor.OnLevelReady(Map);
    }

    [Fact]
    public void A_drop_left_lies_where_it_was_with_its_seats_when_the_level_is_entered_again()
    {
        var rig = Entered();
        var at = LootRig.InRoom(1);
        var drop = rig.Drop(at, australiumA: 7);
        var items = drop.Seats.Select(s => s.Item!.Id).ToList();

        LeaveAndComeBack(rig);

        var again = Assert.Single(rig.Floor.Drops);
        Assert.Equal(at, again.Position);
        Assert.Equal([LootRig.A, LootRig.B], again.Seats.Select(s => s.Hero));
        Assert.Equal(items, again.Seats.Select(s => s.Item!.Id));
        Assert.Equal(7, again.Seats[0].Australium);
        Assert.Equal(items.Order(), rig.Memory.Floor.Select(i => i.Id).Order());
    }

    [Fact]
    public async Task An_item_left_on_the_floor_can_be_taken_when_the_level_is_entered_again()
    {
        var rig = Entered();
        var drop = rig.Drop(LootRig.InRoom(1));
        long item = drop.Seats[0].Item!.Id;
        await rig.Memory.Load(LootRig.A);

        LeaveAndComeBack(rig);
        var again = rig.Floor.Drops.Single();
        rig.Floor.OnClientActive(LootRig.SlotA);

        Assert.Equal(TakeOutcome.Taken, await rig.Floor.Take(again, LootRig.SlotA, touch: false));
        Assert.Contains(rig.Memory.Find(LootRig.A)!.Inventory.Backpack, b => b.Value.Id == item);
        Assert.DoesNotContain(rig.Memory.Floor, f => f.Id == item);
    }

    [Fact]
    public async Task A_seat_taken_before_leaving_is_not_back()
    {
        var rig = Entered();
        var drop = rig.Drop(LootRig.InRoom(1));
        await rig.Memory.Load(LootRig.A);
        Assert.Equal(TakeOutcome.Taken, await rig.Floor.Take(drop, LootRig.SlotA, touch: false));

        LeaveAndComeBack(rig);

        var again = rig.Floor.Drops.Single();
        Assert.Equal([LootRig.B], again.Seats.Select(s => s.Hero));
    }

    [Fact]
    public void A_floor_left_says_how_many_drops_it_keeps()
    {
        var rig = Entered();
        rig.Drop(LootRig.InRoom(1));
        rig.Drop(LootRig.InRoom(2));

        LeaveAndComeBack(rig);

        Assert.Contains(rig.Log.Lines, l => l.Text.Contains($"[TF2Descent/Loot] {Map} left: 2 drops kept on its floor for re-entry"));
        Assert.Contains(rig.Log.Lines, l => l.Text.Contains($"[TF2Descent/Loot] {Map}: kept from the last visit: 2 of 2 drops lie where they were left"));
    }

    [Fact]
    public void A_new_seed_at_the_depth_starts_the_floor_empty()
    {
        var rig = Entered();
        rig.Drop(LootRig.InRoom(1));

        LeaveAndComeBack(rig, next: "tf2_descent-1-s2");

        Assert.Empty(rig.Floor.Drops);
        Assert.Empty(rig.Memory.Floor);
    }

    [Fact]
    public void A_level_not_kept_loses_its_floor_as_before()
    {
        var rig = new LootRig(ready: false);
        rig.Kept.Enter(Map, hosted: true);
        rig.Floor.OnLevelReady(Map);
        rig.Drop(LootRig.InRoom(1));

        rig.Floor.OnLevelShutdownPreEntity();

        Assert.Contains(rig.Log.Lines, l => l.Text.Contains("drops left on the floor are lost"));
        Assert.Empty(rig.Kept.Levels);
    }

    [Fact]
    public void The_item_ledger_keeps_a_level_lefts_floor_and_gives_it_back_on_entering_it_again()
    {
        var hero = new HeroRig();
        var rules = hero.Rules;
        var levels = new LevelMemory(hero.Log);
        var memory = new InMemoryItemLedger(rules, new HeroRig.ListHooks<IItemLedgerHook>([]), new StartingKit(rules));
        var hosted = new HostedItemLedger(rules, new HeroRig.ListHooks<IItemLedgerHook>([]), new FakeHostItems(rules), hero.Log);
        var ledger = new ItemLedger(hero.Host, memory, hosted, hero.Keys(), hero.Log, levels);
        levels.Enter(Map, hosted: false);
        ledger.OnLevelInit(Map);
        var item = memory.PlaceOnFloor(LootRig.Roll("shovel"), LootRig.A, new Vector(1, 2, 3));

        ledger.OnLevelShutdown();
        levels.Enter("tf2_descent-2-s1", hosted: false);
        ledger.OnLevelInit("tf2_descent-2-s1");
        var below = ledger.Floor.ToList();
        ledger.OnLevelShutdown();
        levels.Enter(Map, hosted: false);
        ledger.OnLevelInit(Map);

        Assert.Empty(below);
        Assert.Equal([item], ledger.Floor);
    }
}
