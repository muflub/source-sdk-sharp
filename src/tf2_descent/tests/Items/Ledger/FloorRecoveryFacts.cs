using System.Collections.Immutable;

using SourceSharp.Abi;
using SourceSharp.Host.Contracts;
using SourceSharp.Host.Sdk;
using TF2.Descent.Rules;
using TF2.Descent.Rules.Items;
using TF2.Descent.Server.Items;
using TF2.Descent.Server.Level;
using TF2.Descent.Tests.Floor;
using Xunit;

namespace TF2.Descent.Tests.Items.Ledger;

/// <summary>
/// The floor after a restart on the same instance (plan_descent_logic X6, SDK <c>Items.ListWorldItems</c>):
/// a joining hero's items the host still holds on the floor (his, or nobody's) come back onto the
/// ledger's floor and the loot floor, claimable; another hero's, a pile, and an item already on the
/// floor do not; a list the host refuses recovers nothing; unhosted there is nothing to recover.
/// </summary>
public sealed class FloorRecoveryFacts
{
    private static readonly TF2DescentRules R = ItemFixtures.NewRules();
    private const string A = "76561190000000001";
    private const string B = "76561190000000002";

    private readonly FakeHostItems _host = new(R);
    private readonly HostedItemLedger _ledger;

    public FloorRecoveryFacts()
    {
        _host.AddCharacter(A, R.Heroes.New("soldier", "a"));
        _host.AddCharacter(B, R.Heroes.New("soldier", "b"));
        _ledger = new HostedItemLedger(R, new NoLedgerHooks(), _host, new RecordingLog());
    }

    private static ItemInstance Shovel(ulong seed) => LootRig.Roll("shovel", seed);

    private static readonly Vector Here = new(64, 32, 8);

    [Fact]
    public async Task A_heros_floor_items_and_nobodys_come_back_and_anothers_do_not()
    {
        var mine = _host.OnFloor(Shovel(1), A);
        var nobodys = _host.OnFloor(Shovel(2));
        _host.OnFloor(Shovel(3), B);

        var recovered = await _ledger.RecoverFloor(A, Here);

        Assert.Equal(new[] { mine.Id, nobodys.Id }.Order(), recovered.Select(f => _ledger.HostIdOf(f.Id)!).Order());
        Assert.All(recovered, f => Assert.Equal((A, Here), (f.ForHero, f.Position)));
        Assert.Equal(recovered.Select(f => f.Id).Order(), _ledger.Floor.Select(f => f.Id).Order());
    }

    [Fact]
    public async Task A_recovered_item_is_claimed_into_the_backpack()
    {
        var mine = _host.OnFloor(Shovel(1), A);
        Assert.True((await _ledger.Load(A)).Ok);
        var item = Assert.Single(await _ledger.RecoverFloor(A, Here));

        var claimed = await _ledger.Claim(A, item.Id);

        Assert.True(claimed.Ok, claimed.Refusal);
        Assert.Equal(HostOwnerKind.Character, _host.Items[mine.Id].Owner);
        Assert.Empty(_ledger.Floor);
    }

    [Fact]
    public async Task An_item_already_on_the_floor_is_not_recovered_twice()
    {
        _host.OnFloor(Shovel(1), A);
        Assert.Single(await _ledger.RecoverFloor(A, Here));

        Assert.Empty(await _ledger.RecoverFloor(A, Here));
        Assert.Single(_ledger.Floor);
    }

    [Fact]
    public async Task A_pile_stays_with_the_host()
    {
        var pile = _host.OnFloor(Shovel(1), A);
        _host.Items[pile.Id] = pile with { BaseType = HostItem.AustraliumPileType, Count = 40 };
        Assert.True(_host.Items[pile.Id].IsAustraliumPile);

        Assert.Empty(await _ledger.RecoverFloor(A, Here));
    }

    [Fact]
    public async Task A_list_the_host_refuses_recovers_nothing()
    {
        _host.OnFloor(Shovel(1), A);
        _host.Failing.Add("list");

        Assert.Empty(await _ledger.RecoverFloor(A, Here));
        Assert.Contains("list", _host.Calls);
    }

    [Fact]
    public async Task Unhosted_there_is_nothing_to_recover()
    {
        var memory = new InMemoryItemLedger(R, new NoLedgerHooks(), new StartingKit(R));

        Assert.Empty(await memory.RecoverFloor(A, Here));
    }

    //-------------------------------------------------------------------------
    // The loot floor
    //-------------------------------------------------------------------------

    private static LevelData WithArrival(LevelData level, Vector at) =>
        level with { Arrivals = [new ArrivalPoint(at, 0f, -1, PieceSource.Shipped)] };

    [Fact]
    public async Task A_joining_heros_items_are_laid_one_drop_each_from_the_arrival()
    {
        var rig = new LootRig(ledger: _ledger);
        rig.Level.Current = WithArrival(rig.Level.Current!, new Vector(100, 200, 0));
        _host.OnFloor(Shovel(1), A);
        _host.OnFloor(Shovel(2), A);

        int placed = await rig.Floor.Recover(A, LootRig.SlotA);

        Assert.Equal(2, placed);
        Assert.Equal([new Vector(100, 200, 0), new Vector(100 + LootFloorSpacing, 200, 0)], rig.Floor.Drops.Select(d => d.Position));
        Assert.All(rig.Floor.Drops, d => Assert.Equal((A, LootRig.SlotA), (d.Seats.Single().Hero, d.Seats.Single().Player)));
        Assert.All(rig.Floor.Drops, d => Assert.NotNull(d.Seats.Single().Item));
    }

    private const float LootFloorSpacing = TF2.Descent.Server.Loot.LootFloor.RecoveredSpacing;

    [Fact]
    public async Task With_no_arrival_the_items_lie_where_the_hero_stands()
    {
        var rig = new LootRig(ledger: _ledger);
        rig.Party.Members.Clear();
        rig.Party.Members.Add(new TF2.Descent.Server.Loot.LootMember(LootRig.SlotA, A, new Vector(7, 8, 9)));
        _host.OnFloor(Shovel(1), A);

        Assert.Equal(1, await rig.Floor.Recover(A, LootRig.SlotA));

        Assert.Equal(new Vector(7, 8, 9), Assert.Single(rig.Floor.Drops).Position);
    }

    [Fact]
    public async Task A_join_recovers_through_the_hook()
    {
        var rig = new LootRig(ledger: _ledger);
        rig.Level.Current = WithArrival(rig.Level.Current!, new Vector(1, 2, 3));
        _host.OnFloor(Shovel(1), A);

        rig.Floor.OnHeroJoined(LootRig.SlotA, A);
        for (int i = 0; i < 100 && rig.Floor.Drops.Count == 0; i++)
            await Task.Yield();

        Assert.Single(rig.Floor.Drops);
    }
}
