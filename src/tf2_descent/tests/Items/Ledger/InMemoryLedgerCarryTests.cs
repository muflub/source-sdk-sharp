using SourceSharp.Abi;
using SourceSharp.Host.Contracts;
using TF2.Descent.Rules;
using TF2.Descent.Server.Items;
using TF2.Descent.Tests.Reload;
using Xunit;

namespace TF2.Descent.Tests.Items.Ledger;

/// <summary>
/// A hot reload carries the in-memory ledger whole (plan_descent_logic L35): each hero's items
/// with their ids and places, the floor, the corpses and the ids to come, so the reloaded
/// build's belt, backpack, floor drops and corpse name the same items as the build before.
/// </summary>
public sealed class InMemoryLedgerCarryTests
{
    private static readonly TF2DescentRules R = new();
    private const string A = "slot1";

    private sealed class Carrier(ItemLedgerBase ledger) : ISaveCustom
    {
        public void OnSave(ISaveWriter writer) => ledger.SaveImage(writer);
        public void OnRestore(ISaveReader reader) => ledger.LoadImage(reader);
    }

    private sealed class NoHooks : IHooks<IItemLedgerHook>
    {
        public IReadOnlyList<IItemLedgerHook> All => [];
        public void Each(string what, Action<IItemLedgerHook> call) { }
    }

    private static InMemoryItemLedger Ledger() => new(R, new NoHooks(), new StartingKit(R));

    private static IEnumerable<(long Id, string Base, ItemPlace Place, int Slot, string? Equip)> ItemsOf(ItemLedgerBase ledger, string hero) =>
        ledger.Find(hero)!.Items.Select(i => (i.Id, i.Item.BaseId, i.Place, i.Slot, i.EquipSlot)).OrderBy(i => i.Id);

    private static async Task<InMemoryItemLedger> Played()
    {
        var ledger = Ledger();
        await ledger.Load(A);
        Assert.True((await ledger.Equip(A, 0, "primary")).Ok);
        ledger.PlaceOnFloor(R.ItemRules.Roller.Roll(new ItemRollContext("soldier", 10, 3, 12, 1, "kill", "standard"), 41), A,
                            new Vector(10, 20, 30));
        return ledger;
    }

    [Fact]
    public async Task A_reloaded_ledger_holds_every_item_with_its_id_and_place()
    {
        var before = await Played();

        var after = Ledger();
        CarryRig.Carry(new Carrier(before), new Carrier(after));

        Assert.Equal(ItemsOf(before, A), ItemsOf(after, A));
        Assert.Equal(R.SheetCodec.Write(before.Find(A)!.Sheet).Data, R.SheetCodec.Write(after.Find(A)!.Sheet).Data);
        Assert.Equal(before.Find(A)!.Inventory.Items.Select(i => ItemRows.Text(i.Item)), after.Find(A)!.Inventory.Items.Select(i => ItemRows.Text(i.Item)));
        Assert.Equal(before.Floor.Select(f => (f.Id, ItemRows.Text(f.Item), f.ForHero, f.Position)),
                     after.Floor.Select(f => (f.Id, ItemRows.Text(f.Item), f.ForHero, f.Position)));
    }

    [Fact]
    public async Task A_reloaded_ledger_names_its_next_item_after_the_last_it_named()
    {
        var before = await Played();
        long last = before.Find(A)!.Items.Max(i => i.Id);

        var after = Ledger();
        CarryRig.Carry(new Carrier(before), new Carrier(after));
        var dropped = after.PlaceOnFloor(R.ItemRules.Roller.Roll(new ItemRollContext("soldier", 10, 3, 12, 1, "kill", "standard"), 42), A, default);

        Assert.True(dropped.Id > last);
        Assert.True(dropped.Id > before.Floor.Max(f => f.Id));
    }

    [Fact]
    public async Task A_corpse_the_ledger_held_is_held_after_the_reload()
    {
        var before = await Played();
        Assert.True(await before.RecordDeath(A, new Vector(1, 2, 3)));

        var after = Ledger();
        CarryRig.Carry(new Carrier(before), new Carrier(after));

        var save = after.SaveOf(A, after.Find(A)!.Sheet)!;
        Assert.Equal(before.SaveOf(A, before.Find(A)!.Sheet)!.LostAndFound.Count, save.LostAndFound.Count);
        Assert.NotEmpty(save.LostAndFound);
    }

    [Fact]
    public async Task A_ledger_with_nothing_carried_keeps_what_it_has()
    {
        // The negative control: a reload with no record (a first run) changes nothing.
        var ledger = await Played();
        var items = ItemsOf(ledger, A).ToList();

        CarryRig.Restore(new Carrier(ledger), new ReloadRecord("empty"));

        Assert.Equal(items, ItemsOf(ledger, A));
    }
}
