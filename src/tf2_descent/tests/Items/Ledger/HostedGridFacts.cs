using SourceSharp.Abi;
using SourceSharp.Host.Contracts;
using SourceSharp.Host.Sdk;
using TF2.Descent.Rules;
using TF2.Descent.Rules.Inventory;
using TF2.Descent.Rules.Items;
using TF2.Descent.Server.Items;
using Xunit;

namespace TF2.Descent.Tests.Items.Ledger;

/// <summary>
/// The hosted ledger with items of many cells (plan_descent_logic E17 to E20, 2026-12-06), against
/// a host that keeps one item a slot and knows no sizes (<see cref="FakeHostItems"/>, as
/// DescentLedger does): a place the host chose under another item is moved to the rules' first
/// fit, a move onto one item swaps on the host, a deposit names the rules' stash cell, and a save
/// keyed one item a slot is re-packed on load and written back. After each, the ledger and the
/// host hold the same items at the same keys.
/// </summary>
public sealed class HostedGridFacts
{
    private static readonly TF2DescentRules R = ItemFixtures.NewRules();
    private const string A = "76561190000000001";

    private readonly FakeHostItems _host = new(R);
    private readonly HostedItemLedger _ledger;
    private uint _kills;

    public HostedGridFacts()
    {
        _host.AddCharacter(A, R.Heroes.New("soldier", "a"), australium: 100_000);
        _ledger = new HostedItemLedger(R, new NoHooks(), _host, new NoLog()) { InHub = () => true };
    }

    private sealed class NoHooks : IHooks<IItemLedgerHook>
    {
        public IReadOnlyList<IItemLedgerHook> All => [];
        public void Each(string what, Action<IItemLedgerHook> call) { }
    }

    private sealed class NoLog : ILog
    {
        public void Msg(string message) { }
        public void Warning(string message) { }
    }

    private LedgerHero Held => _ledger.Find(A)!;

    private static int Key(int row, int col) => row * R.Inventory.BackpackColumns + col;

    private static ItemInstance Roll(string baseId, ulong seed = 1) =>
        R.ItemRules.Roller.Roll(new ItemRollContext("soldier", 1, 0, 1, 0, "base:" + baseId, "craft"), seed);

    private async Task<long> Put(ItemInstance item)
    {
        _host.Reserve(A, 0, item);
        var drop = await _ledger.KillDrop(new KillDrop(A, 0, ++_kills, "soldier", 1, default));
        var floor = Assert.Single(drop.Items);
        var claim = await _ledger.Claim(A, floor.Id);
        Assert.True(claim.Ok, claim.Refusal);
        return floor.Id;
    }

    private int SlotOf(long id) => Held.Inventory.Backpack.Single(p => p.Value.Id == id).Key;

    private HostItem OnHost(long id) => _host.Items[_ledger.HostIdOf(id)!];

    /// <summary>The ledger's backpack and stash keys by host id, and the host's: they must be equal.</summary>
    private void AssertMirrored()
    {
        var mine = Held.Inventory.Backpack.Select(p => $"b:{p.Key}:{_ledger.HostIdOf(p.Value.Id)}")
            .Concat(Held.Stash.Slots.Select(p => $"s:{p.Key}:{_ledger.HostIdOf(p.Value.Id)}")).Order(StringComparer.Ordinal).ToList();
        var hosts = _host.Owned(HostOwnerKind.Character, A).Where(i => i.Container == HostContainer.Backpack).Select(i => $"b:{i.Slot}:{i.Id}")
            .Concat(_host.Owned(HostOwnerKind.Stash, "stash:" + A).Select(i => $"s:{i.Slot}:{i.Id}")).Order(StringComparer.Ordinal).ToList();
        Assert.NotEmpty(hosts);
        Assert.Equal(hosts, mine);
    }

    [Fact]
    public async Task A_pickup_the_host_puts_under_another_item_is_moved_to_the_rules_first_fit_on_the_host_too()
    {
        await _ledger.Load(A);
        long launcher = await Put(Roll("rocket_launcher"));
        _host.Calls.Clear();

        long shotgun = await Put(Roll("shotgun", 2));

        // The host's first free slot is 1, under the launcher's second column; the rules' first fit is beside it.
        Assert.Equal(Key(0, 0), SlotOf(launcher));
        Assert.Equal(Key(0, 2), SlotOf(shotgun));
        Assert.Equal(Key(0, 2), OnHost(shotgun).Slot);
        Assert.Contains("move " + A, _host.Calls);
        AssertMirrored();
    }

    [Fact]
    public async Task A_buy_lands_at_the_rules_first_fit_on_the_host()
    {
        await _ledger.Load(A);
        long launcher = await Put(Roll("rocket_launcher"));
        var offer = (await _ledger.Stock(A, "saxton")).Items.First(o => R.Inventory.SizeOf(o.Item).W == 2);
        int fit = R.Inventory.FreeSlot(Held.Inventory, Held.Sheet, offer.Item);

        var buy = await _ledger.Buy(A, "saxton", offer.Id);

        Assert.True(buy.Ok, buy.Refusal);
        Assert.Equal(Key(0, 0), SlotOf(launcher));
        Assert.Equal(fit, SlotOf(offer.Id));
        Assert.NotEqual(1, fit);   // the stimulus: the host's own first free slot would have been 1
        AssertMirrored();
    }

    [Fact]
    public async Task A_move_onto_an_items_key_swaps_them_with_one_host_swap()
    {
        await _ledger.Load(A);
        long launcher = await Put(Roll("rocket_launcher"));
        long shotgun = await Put(Roll("shotgun", 2));
        _host.Calls.Clear();

        var move = await _ledger.Move(A, Key(0, 0), Key(0, 2));

        Assert.True(move.Ok, move.Refusal);
        Assert.Equal((Key(0, 2), Key(0, 0)), (SlotOf(launcher), SlotOf(shotgun)));
        Assert.Equal(["swap " + A], _host.Calls);
        AssertMirrored();
    }

    [Fact]
    public async Task A_move_onto_an_item_keyed_elsewhere_swaps_them_with_two_host_moves()
    {
        await _ledger.Load(A);
        long launcher = await Put(Roll("rocket_launcher"));
        long shotgun = await Put(Roll("shotgun", 2));
        _host.Calls.Clear();

        var move = await _ledger.Move(A, Key(0, 0), Key(1, 2));   // over the shotgun's lower rows

        Assert.True(move.Ok, move.Refusal);
        Assert.Equal((Key(1, 2), Key(0, 0)), (SlotOf(launcher), SlotOf(shotgun)));
        Assert.Equal(["move " + A, "move " + A], _host.Calls);
        AssertMirrored();
    }

    [Fact]
    public async Task A_move_onto_two_items_is_refused_by_the_rules_and_nothing_is_sent()
    {
        _host.Carry(A, Roll("rocket_launcher"), HostContainer.Backpack, Key(0, 0));
        _host.Carry(A, Roll("dog_tags", 2), HostContainer.Backpack, Key(0, 2));
        _host.Carry(A, Roll("lucky_coin", 3), HostContainer.Backpack, Key(1, 2));
        await _ledger.Load(A);
        Assert.Equal([Key(0, 0), Key(0, 2), Key(1, 2)], Held.Inventory.Backpack.Keys);
        _host.Calls.Clear();

        var move = await _ledger.Move(A, Key(0, 0), Key(0, 2));

        Assert.Equal(InventoryRefusals.Occupied, move.Refusal);
        Assert.Empty(_host.Calls);
        AssertMirrored();
    }

    [Fact]
    public async Task A_deposit_names_the_rules_stash_cell_and_a_withdrawal_comes_back_to_the_first_fit()
    {
        await _ledger.Load(A);
        long shotgun = await Put(Roll("shotgun", 2));
        long launcher = await Put(Roll("rocket_launcher"));

        Assert.True((await _ledger.Deposit(A, SlotOf(shotgun))).Ok);
        var deposit = await _ledger.Deposit(A, SlotOf(launcher));

        // Under the shotgun's three rows, not the host's first free slot (1).
        Assert.True(deposit.Ok, deposit.Refusal);
        Assert.Equal(Key(3, 0), Held.Stash.Slots.Single(p => p.Value.Id == launcher).Key);
        Assert.Equal(Key(3, 0), OnHost(launcher).Slot);
        AssertMirrored();

        long tag = await Put(Roll("dog_tags", 4));   // the backpack's first cell taken: the withdrawal goes under it
        var back = await _ledger.Withdraw(A, Key(3, 0));
        Assert.True(back.Ok, back.Refusal);
        Assert.Equal(Key(1, 0), SlotOf(launcher));
        Assert.Equal(Key(0, 0), SlotOf(tag));
        AssertMirrored();
    }

    [Fact]
    public async Task A_save_keyed_one_item_a_slot_is_repacked_on_load_and_the_host_holds_the_new_keys()
    {
        // As a save from before sizes: a launcher, a shotgun and a shovel at slots 0, 1 and 2.
        var launcher = _host.Carry(A, Roll("rocket_launcher"), HostContainer.Backpack, 0);
        var shotgun = _host.Carry(A, Roll("shotgun", 2), HostContainer.Backpack, 1);
        var shovel = _host.Carry(A, Roll("shovel", 3), HostContainer.Backpack, 2);

        await _ledger.Load(A);

        Assert.Equal([Key(0, 0), Key(0, 2), Key(3, 2)],
            [SlotOf(_ledger.IdOf(launcher.Id)), SlotOf(_ledger.IdOf(shovel.Id)), SlotOf(_ledger.IdOf(shotgun.Id))]);
        Assert.Equal(Key(3, 2), _host.Items[shotgun.Id].Slot);
        Assert.Empty(R.Inventory.Overflow(Held.Inventory, Held.Sheet));
        AssertMirrored();
    }

    [Fact]
    public async Task A_stash_keyed_one_item_a_slot_is_repacked_on_load_through_the_backpack()
    {
        _host.Carry(A, Roll("rocket_launcher"), HostContainer.Backpack, 0);
        var stashed = await StashAt(Roll("plate_carrier", 2), 1);
        await StashAt(Roll("rocket_launcher", 3), 0);

        await _ledger.Load(A);

        Assert.Equal([0, Key(4, 0)], Held.Stash.Slots.Keys);
        Assert.Equal(Key(4, 0), _host.Items[stashed.Id].Slot);
        Assert.Equal(HostOwnerKind.Stash, _host.Items[stashed.Id].Owner);
        AssertMirrored();
    }

    /// <summary>An item put in the account's stash at <paramref name="slot"/>, as an old save holds it.</summary>
    private async Task<HostItem> StashAt(ItemInstance item, int slot)
    {
        var carried = _host.Carry(A, item, HostContainer.Backpack, 50 + slot);
        var r = await _host.StashMove(A, carried.Id, true, slot);
        Assert.True(r.Ok);
        return r.Value;
    }
}
