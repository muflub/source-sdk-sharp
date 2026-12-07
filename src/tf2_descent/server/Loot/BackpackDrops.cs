using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;

using TF2.Descent.Server.Items;

namespace TF2.Descent.Server.Loot;

/// <summary>A hero drops a backpack item onto the floor (<see cref="BackpackDrops"/>).</summary>
public interface IBackpackDrops
{
    /// <summary>
    /// The hero <paramref name="hero"/> in client slot <paramref name="player"/> drops backpack
    /// <paramref name="slot"/> at <paramref name="at"/>: the ledger's answer, the item lying
    /// there as a floor drop when it was taken out.
    /// </summary>
    Task<LedgerResult> Drop(string hero, int player, int slot, Vector at);
}

/// <summary>
/// A backpack item dropped (the inventory's Drop, <c>tf2_descent_item_drop</c>, and the dev
/// <c>tf2_descent_drop</c>; plan_descent_logic L33): the item ledger takes it out onto its
/// floor, then it lies where the hero stands as a floor drop, the gift loot drops are, with
/// one seat, his. He takes it back as any loot (<see cref="LootFloor.Take"/>, its pickup
/// sound with it), and the level memory keeps it as it keeps every drop on the floor (L27).
/// A level that ends while the ledger answers leaves the item on the ledger's floor only,
/// where a hosted join recovers it (<see cref="LootFloor.Recover"/>).
/// </summary>
[SideService(Side.Server, As = [typeof(IBackpackDrops)])]
public sealed class BackpackDrops(IItemLedger ledger, LootFloor floor, ILog log) : IBackpackDrops
{
    public async Task<LedgerResult> Drop(string hero, int player, int slot, Vector at)
    {
        int level = floor.Level;
        var r = await ledger.Drop(hero, slot, at);
        if (!r.Ok || level != floor.Level)
            return r;

        foreach (var item in r.Change?.Removed ?? [])
        {
            if (floor.Place(at, [new LootShare(hero, player, new FloorItem(item.Id, item.Item, null, at), 0)]) is { } drop)
                log.Msg($"[TF2Descent/Loot] player {player} dropped {item.Item.BaseId} (#{item.Id}) as drop {drop.Number}\n");
        }
        return r;
    }
}
