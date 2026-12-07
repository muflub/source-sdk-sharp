using System.Collections.Immutable;
using SourceSharp.Host.Contracts;
using TF2.Descent.Rules.Content;
using TF2.Descent.Rules.Hero;
using TF2.Descent.Rules.Items;

namespace TF2.Descent.Rules.Inventory;

/// <summary>An item someone holds, under the id the ledger knows it by.</summary>
public sealed record Held(long Id, ItemInstance Item);

/// <summary>
/// What one hero carries: the backpack by the top-left cell each item covers (an item takes its
/// size's cells, <see cref="InventoryRules.SizeOf(string)"/>), the equipment by equipment slot id,
/// the potion belt by index, Australium, and what vendors keep for buy-back (oldest first).
/// Capacity and which cells are taken are not stored: they are derived from the sheet and the
/// sizes each time (<see cref="InventoryRules.BackpackCells(HeroSheet)"/>, <see cref="InventoryGrid"/>).
/// </summary>
public sealed record HeroInventory
{
    public ImmutableSortedDictionary<int, Held> Backpack { get; init; } = ImmutableSortedDictionary<int, Held>.Empty;
    public ImmutableSortedDictionary<string, Held> Equipped { get; init; } = ImmutableSortedDictionary<string, Held>.Empty.WithComparers(StringComparer.Ordinal);
    public ImmutableSortedDictionary<int, Held> Belt { get; init; } = ImmutableSortedDictionary<int, Held>.Empty;
    public ImmutableList<Held> BuyBack { get; init; } = ImmutableList<Held>.Empty;
    public long Australium { get; init; }

    /// <summary>Every item the hero holds: backpack, equipment and belt (not buy-back, which the vendor holds).</summary>
    public IEnumerable<Held> Items => Backpack.Values.Concat(Equipped.Values).Concat(Belt.Values);
}

/// <summary>The account's stash by each item's top-left cell (D4: shared by the account's characters; hardcore has its own).</summary>
public sealed record StashState
{
    public ImmutableSortedDictionary<int, Held> Slots { get; init; } = ImmutableSortedDictionary<int, Held>.Empty;
}

/// <summary>Why an inventory operation was refused. A refused operation changes nothing.</summary>
public static class InventoryRefusals
{
    public const string BackpackFull = "backpack_full";
    public const string StashFull = "stash_full";
    public const string WithdrawOnly = "withdraw_only";
    public const string NoItem = "no_item";
    public const string NoSuchSlot = "no_such_slot";
    public const string WrongSlot = "wrong_slot";
    public const string WrongClass = "wrong_class";
    public const string Level = "level";
    public const string Requirement = "requirement";
    public const string Unidentified = "unidentified";
    public const string Unusable = "unusable";
    public const string NotAPotion = "not_a_potion";
    public const string Occupied = "occupied";
    public const string NotStackable = "not_stackable";
    public const string NotEnoughAustralium = "not_enough_australium";
    public const string Refused = "refused";

    /// <summary>A count to use up outside 1..the stack (the host's word for it).</summary>
    public const string BadCount = "bad_count";

    /// <summary>Only a potion or a consumable is used up.</summary>
    public const string NotConsumable = "not_consumable";
}

/// <summary>
/// An operation's result: the hero's inventory and the stash after it, the items that left
/// both (dropped, consumed, gone from buy-back, or a stack merged whole into another, whose
/// units stay), or why it was refused.
/// </summary>
public sealed record InventoryResult(HeroInventory Hero, StashState Stash, IReadOnlyList<Held> Left, string? Refusal)
{
    public bool Ok => Refusal is null;
}

/// <summary>
/// An item on a corpse and where the hero carried it when he died: the equipment slot it was
/// worn in, the belt slot it hung on, or neither (the backpack).
/// </summary>
public sealed record CorpseItem(Held Item, string? Equipped = null, int? Belt = null);

/// <summary>
/// A corpse recovered (<see cref="InventoryRules.Recover"/>): the hero's inventory after it, the
/// items that did not fit and stay on the corpse (their places kept), and how many went back on
/// to their old equipment slot, their old belt slot and the backpack.
/// </summary>
public sealed record CorpseRecovery(HeroInventory Hero, IReadOnlyList<CorpseItem> Left, int Equipped, int Belted, int Packed)
{
    public int Recovered => Equipped + Belted + Packed;
}

/// <summary>
/// The inventory's rules (plan_descent_logic RU5; plan_tf2_rpg 2d; R4, R8, R13, D4), pure
/// functions over an immutable state, so the host can replay them.
/// <list type="bullet">
/// <item><b>The backpack and the stash are grids</b> of a fixed width (plan_descent_logic,
/// 2026-12-06): an item takes its size's cells and is keyed by its top-left cell; which cells are
/// taken is derived, never stored (<see cref="InventoryGrid"/>).</item>
/// <item><b>Capacity is derived, never stored.</b> The backpack's rows from the hero's
/// <c>deep_pockets</c> rank, the stash's from the highest <c>storage_plan</c> rank among the
/// account's living characters. Capacity can shrink (a respec); shrinking never destroys an
/// item: an item keyed at or beyond the grid, or reaching past its last row, is
/// <b>withdraw-only</b>: it can be taken out (moved, equipped, dropped, sold, deposited) and
/// nothing can be put in its place, until the overflow is cleared.</item>
/// <item>Picking up, buying, buying back, unequipping, taking from the belt or the stash and
/// receiving a craft's output all go to the first fit (the columns left to right, each top to
/// bottom), and are refused when nothing fits.</item>
/// <item>Equip: the base's slot fits the equipment slot, the class may use it, the hero's level
/// is at least the base's, it is identified, it is not unusable, and its attribute requirements
/// are met by Now with what else is equipped. The item it replaces goes where it came from.</item>
/// <item>The belt holds potions only. Stacks merge up to the base's stack size.</item>
/// </list>
/// </summary>
public sealed class InventoryRules
{
    private readonly DescentContent _content;
    private readonly ItemRules _items;

    public InventoryRules(DescentContent content, ItemRules items)
    {
        _content = content;
        _items = items;
    }

    private InventorySettings S => _content.InventorySettings;

    private static InventoryResult Refuse(HeroInventory hero, StashState stash, string why) => new(hero, stash, [], why);

    private static InventoryResult Done(HeroInventory hero, StashState stash, params Held[] left) => new(hero, stash, left, null);

    //-------------------------------------------------------------------------
    // Capacity (R13, D4)
    //-------------------------------------------------------------------------

    /// <summary>The backpack grid's cells: its width times its rows, base + per rank · the sheet's <c>deep_pockets</c> rank (80 to 220 as shipped).</summary>
    public int BackpackCells(HeroSheet sheet) => S.Backpack.At(Rank(sheet, S.Backpack.Skill));

    /// <summary>The stash grid's cells, by the highest <c>storage_plan</c> rank among the living (not fallen) characters given (120 to 570 as shipped).</summary>
    public int StashCells(IEnumerable<HeroSheet> living) =>
        S.Stash.At(living.Where(s => !s.Fallen).Select(s => Rank(s, S.Stash.Skill)).DefaultIfEmpty(0).Max());

    /// <summary>
    /// The backpack keys an item may sit on: the grid's cells and the withdraw-only keys past it
    /// (<c>overflowSlots</c>), where a re-pack puts what no longer fits. The host's slot range
    /// (<c>IGameRules.BackpackSlots</c>).
    /// </summary>
    public int BackpackKeys(HeroSheet sheet) => BackpackCells(sheet) + S.OverflowSlots;

    /// <summary>The stash keys an item may sit on: the grid's cells and the withdraw-only keys past it (the host's <c>StashSlots</c>).</summary>
    public int StashKeys(IEnumerable<HeroSheet> living) => StashCells(living) + S.OverflowSlots;

    /// <summary>The backpack grid's width.</summary>
    public int BackpackColumns => S.Backpack.Columns;

    /// <summary>The stash grid's width.</summary>
    public int StashColumns => S.Stash.Columns;

    /// <summary>A vendor's stock grid's width.</summary>
    public int VendorColumns => S.VendorColumns;

    private static int Rank(HeroSheet sheet, string skill) => sheet.SkillRanks.TryGetValue(skill, out var rank) ? rank : 0;

    /// <summary>
    /// The cells an item of <paramref name="baseId"/> takes (decision 1 of 2026-12-06): its base's
    /// <c>size</c>, else its family's, else its kind's (inventory.json). An unknown base takes one cell.
    /// </summary>
    public ItemSize SizeOf(string baseId)
    {
        if (!_content.ItemBases.TryGet(baseId, out var b))
            return ItemSize.One;
        if (b.Size is { } own)
            return own;
        if (b.Family is { } family && _content.Families.TryGet(family, out var f) && f.Size is { } bySize)
            return bySize;
        return S.KindSizes.TryGetValue(b.Kind, out var byKind) ? byKind : ItemSize.One;
    }

    /// <summary>The cells <paramref name="item"/> takes.</summary>
    public ItemSize SizeOf(ItemInstance item) => SizeOf(item.BaseId);

    private ItemSize Size(Held held) => SizeOf(held.Item.BaseId);

    /// <summary>The backpack's occupancy for the hero's sheet.</summary>
    public InventoryGrid BackpackGrid(HeroInventory hero, HeroSheet sheet) =>
        InventoryGrid.Of(S.Backpack.Columns, BackpackCells(sheet), hero.Backpack, Size);

    /// <summary>The stash's occupancy at <paramref name="stashCells"/> cells.</summary>
    public InventoryGrid StashGrid(StashState stash, int stashCells) =>
        InventoryGrid.Of(S.Stash.Columns, stashCells, stash.Slots, Size);

    /// <summary>The keys of <paramref name="slots"/> whose item is withdraw-only in <paramref name="grid"/>: keyed off it, or reaching past it.</summary>
    private IReadOnlyList<int> OffGrid(InventoryGrid grid, ImmutableSortedDictionary<int, Held> slots) =>
        [.. slots.Where(p => !grid.Inside(p.Key, Size(p.Value))).Select(p => p.Key)];

    /// <summary>The backpack's items that are withdraw-only: keyed at or beyond the grid, or reaching past its last row.</summary>
    public IReadOnlyList<int> Overflow(HeroInventory hero, HeroSheet sheet) => OffGrid(BackpackGrid(hero, sheet), hero.Backpack);

    /// <summary>The stash's withdraw-only items at <paramref name="stashCells"/> cells.</summary>
    public IReadOnlyList<int> StashOverflow(StashState stash, int stashCells) => OffGrid(StashGrid(stash, stashCells), stash.Slots);

    /// <summary>Where <paramref name="item"/> would go in the backpack (the first fit); -1 when nothing fits.</summary>
    public int FreeSlot(HeroInventory hero, HeroSheet sheet, ItemInstance item) => BackpackGrid(hero, sheet).FirstFit(SizeOf(item));

    /// <summary>
    /// <paramref name="items"/> put in the backpack one after another, each at the first fit; null
    /// when one of them does not fit (nothing is put in).
    /// </summary>
    public HeroInventory? Packed(HeroInventory hero, HeroSheet sheet, IEnumerable<Held> items)
    {
        var grid = BackpackGrid(hero, sheet);
        var backpack = hero.Backpack;
        foreach (var item in items)
        {
            var size = Size(item);
            int at = grid.FirstFit(size);
            if (at < 0)
                return null;
            grid.Add(at, size, item.Id);
            backpack = backpack.Add(at, item);
        }
        return hero with { Backpack = backpack };
    }

    /// <summary>
    /// A vendor's wares (its stock, or what it keeps for buy-back) laid out in its grid of
    /// <see cref="VendorColumns"/> (decision 2 of 2026-12-06): each at the first fit, in order, in
    /// the shortest grid that holds them all (from the tallest ware's height down, a row at a time).
    /// Each ware's top-left cell, in the order given.
    /// </summary>
    public IReadOnlyList<int> VendorCells(IReadOnlyList<ItemInstance> wares)
    {
        if (wares.Count == 0)
            return [];
        var sizes = wares.Select(SizeOf).ToList();
        for (int rows = sizes.Max(z => z.H); ; rows++)
        {
            var grid = new InventoryGrid(S.VendorColumns, rows * S.VendorColumns);
            var cells = new List<int>(sizes.Count);
            foreach (var (size, k) in sizes.Select((z, k) => (z, k)))
            {
                int at = grid.FirstFit(size);
                if (at < 0)
                    break;
                grid.Add(at, size, k);
                cells.Add(at);
            }
            if (cells.Count == sizes.Count)
                return cells;
        }
    }

    /// <summary>
    /// The backpack and the stash re-packed (decision 5 of 2026-12-06): what a save keyed one item a
    /// slot, or a place the host chose, overlaps under sizes moves to the first fit in key order,
    /// and what fits nowhere goes to the withdraw-only keys past the grid. A backpack with no
    /// overlap comes back as it was.
    /// </summary>
    public HeroInventory Repack(HeroInventory hero, HeroSheet sheet) =>
        hero with { Backpack = InventoryGrid.Repack(S.Backpack.Columns, BackpackCells(sheet), BackpackKeys(sheet), hero.Backpack, Size) };

    /// <summary>The stash re-packed as <see cref="Repack(HeroInventory, HeroSheet)"/> re-packs the backpack.</summary>
    public StashState RepackStash(StashState stash, int stashCells) =>
        stash with { Slots = InventoryGrid.Repack(S.Stash.Columns, stashCells, stashCells + S.OverflowSlots, stash.Slots, Size) };

    //-------------------------------------------------------------------------
    // The backpack
    //-------------------------------------------------------------------------

    /// <summary>
    /// The hero's own corpse back onto him (WO5's walk back; the plans say "one use-key takes
    /// all that fits" and are silent on where: this lane's rule). What he wore goes back on to
    /// its old equipment slot when that slot is free and the equip rules still take it (the
    /// level, the requirements with what is already back on, in the inventory's slot order);
    /// what hung on the belt goes back to its old belt slot when that is free; everything else,
    /// and whatever could not go back where it was, is picked up into the backpack. What does
    /// not fit stays on the corpse, its place kept. Last, since a death gives the starting kit
    /// (plan L26), an item picked up because a starting kit item holds its old equipment or belt
    /// slot takes that slot back when the equip rules take it, and the kit item goes into the
    /// backpack slot the corpse's item had (a swap: the backpack never fills by it).
    /// </summary>
    public CorpseRecovery Recover(HeroInventory hero, HeroSheet sheet, IReadOnlyList<CorpseItem> corpse)
    {
        int equipped = 0, belted = 0, packed = 0;
        var placed = new HashSet<CorpseItem>();

        // Worn items first, slot by slot in the inventory's order, so a requirement reads what is already back on.
        foreach (var slot in S.Equipment)
        {
            foreach (var c in corpse)
            {
                if (c.Equipped != slot.Id || placed.Contains(c) || hero.Equipped.ContainsKey(slot.Id))
                    continue;
                var others = hero.Equipped.Select(e => new EquippedItem(e.Key, e.Value.Item)).ToList();
                if (EquipRefusal(sheet, slot.Id, c.Item.Item, others) is not null)
                    continue;
                hero = hero with { Equipped = hero.Equipped.Add(slot.Id, c.Item) };
                placed.Add(c);
                equipped++;
            }
        }

        foreach (var c in corpse)
        {
            if (c.Belt is not { } index || placed.Contains(c) || index < 0 || index >= S.BeltSlots || hero.Belt.ContainsKey(index)
                || _content.ItemBases[c.Item.Item.BaseId].Slot != S.BeltAccepts)
                continue;
            hero = hero with { Belt = hero.Belt.Add(index, c.Item) };
            placed.Add(c);
            belted++;
        }

        var left = new List<CorpseItem>();
        var packedAt = new List<(CorpseItem Item, int Slot)>();
        foreach (var c in corpse)
        {
            if (placed.Contains(c))
                continue;
            int slot = FreeSlot(hero, sheet, c.Item.Item);
            if (slot < 0)
            {
                left.Add(c);
                continue;
            }
            hero = hero with { Backpack = hero.Backpack.Add(slot, c.Item) };
            packedAt.Add((c, slot));
            packed++;
        }

        // The kit a death gave gives its places back (plan L26): the kit item takes the corpse item's
        // cell when it fits there, else the first fit; with neither, the swap is not made.
        foreach (var (c, at) in packedAt)
        {
            if (c.Equipped is { } worn && hero.Equipped.TryGetValue(worn, out var kitWorn) && StartingKitRow.IsKit(kitWorn.Item))
            {
                var others = hero.Equipped.Where(e => e.Key != worn).Select(e => new EquippedItem(e.Key, e.Value.Item)).ToList();
                if (EquipRefusal(sheet, worn, c.Item.Item, others) is not null
                    || Into(hero with { Backpack = hero.Backpack.Remove(at) }, sheet, kitWorn, at) is not { } kitIn)
                    continue;
                hero = kitIn with { Equipped = hero.Equipped.SetItem(worn, c.Item) };
                equipped++;
                packed--;
            }
            else if (c.Belt is { } index && hero.Belt.TryGetValue(index, out var kitPotion) && StartingKitRow.IsKit(kitPotion.Item)
                     && _content.ItemBases[c.Item.Item.BaseId].Slot == S.BeltAccepts
                     && Into(hero with { Backpack = hero.Backpack.Remove(at) }, sheet, kitPotion, at) is { } potionIn)
            {
                hero = potionIn with { Belt = hero.Belt.SetItem(index, c.Item) };
                belted++;
                packed--;
            }
        }
        return new CorpseRecovery(hero, left, equipped, belted, packed);
    }

    /// <summary>
    /// <paramref name="item"/> into the backpack at <paramref name="preferred"/> when it fits there,
    /// else at the first fit; null when it fits nowhere.
    /// </summary>
    private HeroInventory? Into(HeroInventory hero, HeroSheet sheet, Held item, int preferred = -1)
    {
        var grid = BackpackGrid(hero, sheet);
        var size = Size(item);
        int at = preferred >= 0 && grid.Fits(preferred, size) ? preferred : grid.FirstFit(size);
        return at < 0 ? null : hero with { Backpack = hero.Backpack.Add(at, item) };
    }

    /// <summary>Picks an item up into the first fit; refused when nothing fits (R4: loot is the picker's alone).</summary>
    public InventoryResult Pickup(HeroInventory hero, StashState stash, HeroSheet sheet, Held item) =>
        Into(hero, sheet, item) is { } after ? Done(after, stash) : Refuse(hero, stash, InventoryRefusals.BackpackFull);

    /// <summary>Drops the item in a backpack slot (withdraw-only slots included); it leaves.</summary>
    public InventoryResult Drop(HeroInventory hero, StashState stash, int slot) =>
        hero.Backpack.TryGetValue(slot, out var item)
            ? Done(hero with { Backpack = hero.Backpack.Remove(slot) }, stash, item)
            : Refuse(hero, stash, InventoryRefusals.NoItem);

    /// <summary>
    /// Moves an item so its top-left cell is <paramref name="to"/> (decision 4 of 2026-12-06). Onto
    /// free cells it is placed. Onto exactly one item the two swap, the other taking the moved one's
    /// key, when it fits there; onto more than one, or a swap that does not fit, it is refused
    /// (<see cref="InventoryRefusals.Occupied"/>). Refused off the grid's right edge
    /// (<see cref="InventoryRefusals.NoSuchSlot"/>), and past its last row or key
    /// (<see cref="InventoryRefusals.WithdrawOnly"/>); a swap never puts an item into a withdraw-only place.
    /// </summary>
    public InventoryResult Move(HeroInventory hero, StashState stash, HeroSheet sheet, int from, int to)
    {
        if (!hero.Backpack.TryGetValue(from, out var item)) return Refuse(hero, stash, InventoryRefusals.NoItem);
        if (to < 0) return Refuse(hero, stash, InventoryRefusals.NoSuchSlot);
        var grid = BackpackGrid(hero, sheet);
        if (to >= grid.Cells) return Refuse(hero, stash, InventoryRefusals.WithdrawOnly);
        if (from == to) return Done(hero, stash);
        var size = Size(item);
        if (to % grid.Columns + size.W > grid.Columns) return Refuse(hero, stash, InventoryRefusals.NoSuchSlot);
        if (!grid.Inside(to, size)) return Refuse(hero, stash, InventoryRefusals.WithdrawOnly);
        var under = grid.Under(to, size, item.Id);
        if (under.Count == 0)
            return grid.Fits(to, size, item.Id)
                ? Done(hero with { Backpack = hero.Backpack.Remove(from).Add(to, item) }, stash)
                : Refuse(hero, stash, InventoryRefusals.Occupied);
        if (under.Count > 1) return Refuse(hero, stash, InventoryRefusals.Occupied);
        var (otherKey, other) = hero.Backpack.First(p => p.Value.Id == under.First());
        if (!grid.Inside(from, size)) return Refuse(hero, stash, InventoryRefusals.WithdrawOnly);   // a swap would put the other into a withdraw-only place
        var backpack = hero.Backpack.Remove(from).Remove(otherKey).Add(to, item);
        var after = InventoryGrid.Of(grid.Columns, grid.Cells, backpack, Size);
        if (!after.Fits(from, Size(other))) return Refuse(hero, stash, InventoryRefusals.Occupied);
        return Done(hero with { Backpack = backpack.Add(from, other) }, stash);
    }

    /// <summary>Merges the stack in <paramref name="from"/> into the stack in <paramref name="to"/> (below capacity), up to the base's stack size; what does not fit stays.</summary>
    public InventoryResult Stack(HeroInventory hero, StashState stash, HeroSheet sheet, int from, int to)
    {
        if (!hero.Backpack.TryGetValue(from, out var a) || !hero.Backpack.TryGetValue(to, out var b) || from == to)
            return Refuse(hero, stash, InventoryRefusals.NoItem);
        if (Overflow(hero, sheet).Contains(to)) return Refuse(hero, stash, InventoryRefusals.WithdrawOnly);
        int limit = _content.ItemBases[b.Item.BaseId].Stack;
        if (a.Item.BaseId != b.Item.BaseId || limit <= 1) return Refuse(hero, stash, InventoryRefusals.NotStackable);
        int moved = Math.Min(a.Item.Count, limit - b.Item.Count);
        if (moved <= 0) return Refuse(hero, stash, InventoryRefusals.NotStackable);
        var backpack = hero.Backpack.SetItem(to, b with { Item = b.Item with { Count = b.Item.Count + moved } });
        if (moved < a.Item.Count)
            return Done(hero with { Backpack = backpack.SetItem(from, a with { Item = a.Item with { Count = a.Item.Count - moved } }) }, stash);
        return Done(hero with { Backpack = backpack.Remove(from) }, stash, a);   // merged whole: its id leaves, its units stay in 'to'
    }

    /// <summary>
    /// The contract's <c>Merge</c> (Host.Contracts 1.2): <paramref name="source"/>'s count into
    /// <paramref name="target"/>'s, up to the base's stack size, as <see cref="Stack"/> and
    /// <see cref="ToBelt"/> merge. Inputs are [source, target]: <c>Produced[0]</c> is the target
    /// with its new count; used up, the source is <c>Consumed = [0]</c>, else <c>Produced[1]</c>
    /// holds what did not fit. Both re-encoded, in place; nothing costs. Refused
    /// (<see cref="InventoryRefusals.NotStackable"/>) for two bases, a base that does not stack, or
    /// a target with no room.
    /// </summary>
    public ItemChange Merge(ItemInstance source, ItemInstance target)
    {
        int limit = _content.ItemBases.TryGet(target.BaseId, out var b) ? b.Stack : 1;
        if (source.BaseId != target.BaseId || limit <= 1)
            return new([], [], 0, InventoryRefusals.NotStackable);
        int moved = Math.Min(source.Count, limit - target.Count);
        if (moved <= 0)
            return new([], [], 0, InventoryRefusals.NotStackable);
        var into = _items.Codec.ToRolled(target with { Count = target.Count + moved });
        return moved == source.Count
            ? new([0], [into], 0)
            : new([], [into, _items.Codec.ToRolled(source with { Count = source.Count - moved })], 0);
    }

    /// <summary>Replaces the item in a slot with its changed self, same id (the Spy's identify, the Engineer's repair: the host changes those in place).</summary>
    public InventoryResult Replace(HeroInventory hero, StashState stash, int slot, ItemInstance changed) =>
        hero.Backpack.TryGetValue(slot, out var held)
            ? Done(hero with { Backpack = hero.Backpack.SetItem(slot, held with { Item = changed }) }, stash)
            : Refuse(hero, stash, InventoryRefusals.NoItem);

    //-------------------------------------------------------------------------
    // Equipment and belt
    //-------------------------------------------------------------------------

    /// <summary>Why the item cannot be equipped in <paramref name="slot"/> with <paramref name="others"/> equipped; null when it can.</summary>
    public string? EquipRefusal(HeroSheet sheet, string slot, ItemInstance item, IReadOnlyList<EquippedItem> others)
    {
        if (SlotRefusal(sheet, slot, item) is { } why) return why;
        var resolved = _items.Equipment.Resolve(sheet, [.. others, new EquippedItem(slot, item)]);
        return resolved.State(slot).Reason == InactiveReason.Requirement ? InventoryRefusals.Requirement : null;
    }

    /// <summary>
    /// What <see cref="EquipRefusal"/> asks of the item and the slot alone, with no other item
    /// worn: the slot, its base, identified, usable, the class and the level. The attribute
    /// requirements read what else is worn, so they are not asked here.
    /// </summary>
    private string? SlotRefusal(HeroSheet sheet, string slot, ItemInstance item)
    {
        if (S.Slot(slot) is not { } equipment) return InventoryRefusals.NoSuchSlot;
        var b = _content.ItemBases[item.BaseId];
        if (!b.IsGear || b.Slot != equipment.Accepts) return InventoryRefusals.WrongSlot;
        if (!item.Identified) return InventoryRefusals.Unidentified;
        if (_items.Equipment.IsUnusable(item)) return InventoryRefusals.Unusable;
        if (!b.AllowsClass(sheet.ClassId)) return InventoryRefusals.WrongClass;
        if (sheet.Level < b.Level) return InventoryRefusals.Level;
        return null;
    }

    //-------------------------------------------------------------------------
    // The host's three containers (Host.Contracts 1.1)
    //-------------------------------------------------------------------------

    /// <summary>The equipment slots in inventory.json's order: an equipped item's slot number is its index here (the contract's <c>EquipSlots</c>).</summary>
    public IReadOnlyList<string> EquipSlotIds => [.. S.Equipment.Select(e => e.Id)];

    /// <summary>How many potions the belt holds.</summary>
    public int BeltSlots => S.BeltSlots;

    /// <summary>
    /// Why the item may not sit in <paramref name="slot"/> of <paramref name="container"/> (the
    /// contract's <c>PlaceRefusal</c>; the host has checked the slot is in range and free), or
    /// null when it may. The backpack takes anything; the belt takes potions only
    /// (<see cref="InventoryRefusals.NotAPotion"/>); an equipment slot, by its index in
    /// <see cref="EquipSlotIds"/>, asks <see cref="EquipRefusal"/> of the item alone: the host
    /// sees one item, so the attribute requirements, which read what else is worn, are the
    /// game's to ask before it moves anything.
    /// </summary>
    public string? PlaceRefusal(HeroSheet sheet, ItemInstance item, ItemContainer container, int slot)
    {
        switch (container)
        {
            case ItemContainer.Backpack:
                return null;
            case ItemContainer.Belt:
                return _content.ItemBases[item.BaseId].Slot == S.BeltAccepts ? null : InventoryRefusals.NotAPotion;
            case ItemContainer.Equipped:
                return slot >= 0 && slot < S.Equipment.Count ? SlotRefusal(sheet, S.Equipment[slot].Id, item) : InventoryRefusals.NoSuchSlot;
            default:
                return InventoryRefusals.NoSuchSlot;
        }
    }

    /// <summary>Whether an item of this base may be used up: a potion or a consumable (a scroll, a tome, a kit).</summary>
    public bool IsConsumable(ItemInstance item) =>
        _content.ItemBases[item.BaseId].Kind is ItemKinds.Potion or ItemKinds.Consumable;

    /// <summary>
    /// The contract's <c>Consume</c>: <paramref name="count"/> of the stack used up, as
    /// <see cref="Drink"/> and <see cref="Consume(HeroInventory, StashState, int)"/> use one: the
    /// last of a stack ends the item (<c>Consumed = [0]</c>), else the stack comes back with its
    /// count lowered, re-encoded (<c>Produced = [it]</c>). Refused for a count outside 1..the
    /// stack (<c>bad_count</c>) and for anything that is no potion or consumable.
    /// </summary>
    public ItemChange UseUp(ItemInstance item, int count)
    {
        if (count < 1 || count > item.Count) return new([], [], 0, InventoryRefusals.BadCount);
        if (!IsConsumable(item)) return new([], [], 0, InventoryRefusals.NotConsumable);
        return count == item.Count ? new([0], [], 0) : new([], [_items.Codec.ToRolled(item with { Count = item.Count - count })], 0);
    }

    /// <summary>
    /// Equips the item in a backpack cell; the item it replaces takes its place when it fits there
    /// (sizes differ), else the first fit; refused when it fits nowhere.
    /// </summary>
    public InventoryResult Equip(HeroInventory hero, StashState stash, HeroSheet sheet, int from, string slot)
    {
        if (!hero.Backpack.TryGetValue(from, out var item)) return Refuse(hero, stash, InventoryRefusals.NoItem);
        var others = hero.Equipped.Where(e => e.Key != slot).Select(e => new EquippedItem(e.Key, e.Value.Item)).ToList();
        if (EquipRefusal(sheet, slot, item.Item, others) is { } why) return Refuse(hero, stash, why);
        var after = hero with { Backpack = hero.Backpack.Remove(from) };
        if (hero.Equipped.TryGetValue(slot, out var old))
        {
            if (Into(after, sheet, old, from) is not { } placed) return Refuse(hero, stash, InventoryRefusals.BackpackFull);
            after = placed;
        }
        return Done(after with { Equipped = hero.Equipped.SetItem(slot, item) }, stash);
    }

    /// <summary>Takes off what is in an equipment slot, into the backpack's first fit.</summary>
    public InventoryResult Unequip(HeroInventory hero, StashState stash, HeroSheet sheet, string slot)
    {
        if (!hero.Equipped.TryGetValue(slot, out var item)) return Refuse(hero, stash, InventoryRefusals.NoItem);
        if (Into(hero, sheet, item) is not { } after) return Refuse(hero, stash, InventoryRefusals.BackpackFull);
        return Done(after with { Equipped = hero.Equipped.Remove(slot) }, stash);
    }

    /// <summary>
    /// Puts a potion from the backpack on a belt slot: an empty one, or one holding the same
    /// potion with room, where it merges up to the base's stack size (what does not fit stays
    /// in the backpack; merged whole, its id leaves and its units stay on the belt).
    /// </summary>
    public InventoryResult ToBelt(HeroInventory hero, StashState stash, int from, int index)
    {
        if (!hero.Backpack.TryGetValue(from, out var item)) return Refuse(hero, stash, InventoryRefusals.NoItem);
        if (index < 0 || index >= S.BeltSlots) return Refuse(hero, stash, InventoryRefusals.NoSuchSlot);
        if (_content.ItemBases[item.Item.BaseId].Slot != S.BeltAccepts) return Refuse(hero, stash, InventoryRefusals.NotAPotion);
        if (!hero.Belt.TryGetValue(index, out var there))
            return Done(hero with { Backpack = hero.Backpack.Remove(from), Belt = hero.Belt.Add(index, item) }, stash);
        int room = _content.ItemBases[there.Item.BaseId].Stack - there.Item.Count;
        if (there.Item.BaseId != item.Item.BaseId || room <= 0) return Refuse(hero, stash, InventoryRefusals.Occupied);
        int moved = Math.Min(room, item.Item.Count);
        var belt = hero.Belt.SetItem(index, there with { Item = there.Item with { Count = there.Item.Count + moved } });
        if (moved < item.Item.Count)
            return Done(hero with { Backpack = hero.Backpack.SetItem(from, item with { Item = item.Item with { Count = item.Item.Count - moved } }), Belt = belt }, stash);
        return Done(hero with { Backpack = hero.Backpack.Remove(from), Belt = belt }, stash, item);
    }

    /// <summary>
    /// A potion just gained, in backpack slot <paramref name="from"/>, goes onto the belt (Diablo's
    /// rule; the whole run's F20): onto a slot holding the same potion with room, then the first
    /// empty slot, as many as fit (<see cref="ToBelt"/> each time); what does not fit stays in the
    /// backpack. Anything but a potion, or a full belt, changes nothing; this never refuses.
    /// </summary>
    public InventoryResult Stow(HeroInventory hero, StashState stash, int from)
    {
        var left = new List<Held>();
        while (hero.Backpack.TryGetValue(from, out var item) && _content.ItemBases[item.Item.BaseId].Slot == S.BeltAccepts
               && BeltRoom(hero.Belt, item.Item) is var to && to >= 0)
        {
            var r = ToBelt(hero, stash, from, to);
            if (!r.Ok) break;
            hero = r.Hero;
            left.AddRange(r.Left);
        }
        return new InventoryResult(hero, stash, left, null);
    }

    /// <summary>
    /// <paramref name="result"/> with every potion it brought into the backpack (an id
    /// <paramref name="before"/> did not hold) put on the belt by <see cref="Stow"/>, lowest
    /// backpack slot first; a refusal is answered as it is.
    /// </summary>
    public InventoryResult StowGained(HeroInventory before, InventoryResult result)
    {
        if (!result.Ok) return result;
        var held = before.Items.Select(i => i.Id).ToHashSet();
        var hero = result.Hero;
        var left = new List<Held>(result.Left);
        foreach (int slot in result.Hero.Backpack.Where(p => !held.Contains(p.Value.Id)).Select(p => p.Key).ToList())
        {
            var r = Stow(hero, result.Stash, slot);
            hero = r.Hero;
            left.AddRange(r.Left);
        }
        return new InventoryResult(hero, result.Stash, left, null);
    }

    /// <summary>Where a potion goes on the belt: a slot of the same potion with room, else the first empty one; -1 for none.</summary>
    private int BeltRoom(ImmutableSortedDictionary<int, Held> belt, ItemInstance potion)
    {
        int stack = _content.ItemBases[potion.BaseId].Stack;
        for (int i = 0; i < S.BeltSlots; i++)
            if (belt.TryGetValue(i, out var there) && there.Item.BaseId == potion.BaseId && there.Item.Count < stack)
                return i;
        for (int i = 0; i < S.BeltSlots; i++)
            if (!belt.ContainsKey(i))
                return i;
        return -1;
    }

    /// <summary>Takes a potion off the belt into the backpack's first fit.</summary>
    public InventoryResult FromBelt(HeroInventory hero, StashState stash, HeroSheet sheet, int index)
    {
        if (!hero.Belt.TryGetValue(index, out var item)) return Refuse(hero, stash, InventoryRefusals.NoItem);
        if (Into(hero, sheet, item) is not { } after) return Refuse(hero, stash, InventoryRefusals.BackpackFull);
        return Done(after with { Belt = hero.Belt.Remove(index) }, stash);
    }

    /// <summary>
    /// Drinks one potion from a belt slot's stack (HE8 applies what it restores): the stack
    /// loses one, and the last one leaves. A slot the drink empties refills, with the
    /// consumables' <c>refill</c>, from the lowest backpack slot holding the same potion,
    /// below capacity or not.
    /// </summary>
    public InventoryResult Drink(HeroInventory hero, StashState stash, int index)
    {
        if (!hero.Belt.TryGetValue(index, out var item)) return Refuse(hero, stash, InventoryRefusals.NoItem);
        if (item.Item.Count > 1)
            return Done(hero with { Belt = hero.Belt.SetItem(index, item with { Item = item.Item with { Count = item.Item.Count - 1 } }) }, stash);
        var after = hero with { Belt = hero.Belt.Remove(index) };
        if (_content.Consumables.Refill
            && hero.Backpack.FirstOrDefault(p => p.Value.Item.BaseId == item.Item.BaseId) is { Value: { } refill } at)
            after = after with { Backpack = after.Backpack.Remove(at.Key), Belt = after.Belt.Add(index, refill) };
        return Done(after, stash, item);
    }

    /// <summary>Uses one of the stack in a backpack slot (a scroll read, a tome learnt): the stack loses one, and the last one leaves.</summary>
    public InventoryResult Consume(HeroInventory hero, StashState stash, int slot)
    {
        if (!hero.Backpack.TryGetValue(slot, out var item)) return Refuse(hero, stash, InventoryRefusals.NoItem);
        if (item.Item.Count > 1)
            return Done(hero with { Backpack = hero.Backpack.SetItem(slot, item with { Item = item.Item with { Count = item.Item.Count - 1 } }) }, stash);
        return Done(hero with { Backpack = hero.Backpack.Remove(slot) }, stash, item);
    }

    /// <summary>
    /// Replaces the item in an equipment slot with its changed self, same id (wear, a repair
    /// of what is worn): only the mutable half may change (durability, maximum, wear progress).
    /// </summary>
    public InventoryResult ReplaceEquipped(HeroInventory hero, StashState stash, string slot, ItemInstance changed)
    {
        if (!hero.Equipped.TryGetValue(slot, out var held)) return Refuse(hero, stash, InventoryRefusals.NoItem);
        if (changed with { Durability = held.Item.Durability, MaxDurability = held.Item.MaxDurability, WearUses = held.Item.WearUses } != held.Item)
            return Refuse(hero, stash, InventoryRefusals.Refused);
        return Done(hero with { Equipped = hero.Equipped.SetItem(slot, held with { Item = changed }) }, stash);
    }

    //-------------------------------------------------------------------------
    // The stash
    //-------------------------------------------------------------------------

    /// <summary>Moves an item from the backpack (any cell) into the stash grid's first fit at <paramref name="stashCells"/> cells.</summary>
    public InventoryResult Deposit(HeroInventory hero, StashState stash, int stashCells, int from)
    {
        if (!hero.Backpack.TryGetValue(from, out var item)) return Refuse(hero, stash, InventoryRefusals.NoItem);
        int to = StashGrid(stash, stashCells).FirstFit(Size(item));
        if (to < 0) return Refuse(hero, stash, InventoryRefusals.StashFull);
        return Done(hero with { Backpack = hero.Backpack.Remove(from) }, stash with { Slots = stash.Slots.Add(to, item) });
    }

    /// <summary>Moves an item from the stash (any cell, withdraw-only ones included) into the backpack's first fit.</summary>
    public InventoryResult Withdraw(HeroInventory hero, StashState stash, HeroSheet sheet, int from)
    {
        if (!stash.Slots.TryGetValue(from, out var item)) return Refuse(hero, stash, InventoryRefusals.NoItem);
        if (Into(hero, sheet, item) is not { } after) return Refuse(hero, stash, InventoryRefusals.BackpackFull);
        return Done(after, stash with { Slots = stash.Slots.Remove(from) });
    }

    //-------------------------------------------------------------------------
    // Vendors (buy, sell, buy-back)
    //-------------------------------------------------------------------------

    /// <summary>Buys a vendor's item at its buy price (<see cref="PriceKind.Buy"/>): needs the Australium and room (the first fit).</summary>
    public InventoryResult Buy(HeroInventory hero, StashState stash, HeroSheet sheet, Held item, long price)
    {
        if (hero.Australium < price) return Refuse(hero, stash, InventoryRefusals.NotEnoughAustralium);
        if (Into(hero, sheet, item) is not { } after) return Refuse(hero, stash, InventoryRefusals.BackpackFull);
        return Done(after with { Australium = hero.Australium - price }, stash);
    }

    /// <summary>
    /// Sells the item in a backpack slot (withdraw-only included) at its sell price; the vendor
    /// keeps it for buy-back, and the oldest beyond the buy-back count leaves for good.
    /// </summary>
    public InventoryResult Sell(HeroInventory hero, StashState stash, int slot, long price)
    {
        if (!hero.Backpack.TryGetValue(slot, out var item)) return Refuse(hero, stash, InventoryRefusals.NoItem);
        var buyBack = hero.BuyBack.Add(item);
        var gone = buyBack.Take(Math.Max(0, buyBack.Count - S.BuyBack)).ToArray();
        return Done(hero with
        {
            Backpack = hero.Backpack.Remove(slot),
            Australium = hero.Australium + price,
            BuyBack = buyBack.RemoveRange(0, gone.Length),
        }, stash, gone);
    }

    /// <summary>Buys back a sold item at the price it sold for: needs the Australium and room (the first fit).</summary>
    public InventoryResult BuyBack(HeroInventory hero, StashState stash, HeroSheet sheet, int index, long price)
    {
        if (index < 0 || index >= hero.BuyBack.Count) return Refuse(hero, stash, InventoryRefusals.NoItem);
        if (hero.Australium < price) return Refuse(hero, stash, InventoryRefusals.NotEnoughAustralium);
        if (Into(hero, sheet, hero.BuyBack[index]) is not { } after) return Refuse(hero, stash, InventoryRefusals.BackpackFull);
        return Done(after with { BuyBack = hero.BuyBack.RemoveAt(index), Australium = hero.Australium - price }, stash);
    }

    //-------------------------------------------------------------------------
    // Crafting, salvage, crates (RU9) applied to the backpack
    //-------------------------------------------------------------------------

    /// <summary>
    /// Applies an item operation's result to the backpack, all at once or not at all: the
    /// inputs (backpack cells, in the order the operation was given them) it consumed leave, its
    /// outputs (under <paramref name="ids"/>, one per output) go to the first fit one after
    /// another, and its cost is paid. Refused when the outputs do not fit or the Australium
    /// does not cover the cost.
    /// </summary>
    public InventoryResult Apply(HeroInventory hero, StashState stash, HeroSheet sheet, IReadOnlyList<int> inputs, ItemChange change,
        IReadOnlyList<long> ids)
    {
        if (!change.Ok) return Refuse(hero, stash, change.Refusal!);
        if (ids.Count != change.Produced.Count) throw new ArgumentException("one id an output", nameof(ids));
        if (inputs.Any(s => !hero.Backpack.ContainsKey(s)) || inputs.Distinct().Count() != inputs.Count)
            return Refuse(hero, stash, InventoryRefusals.NoItem);
        if (hero.Australium < change.Cost) return Refuse(hero, stash, InventoryRefusals.NotEnoughAustralium);
        var left = change.Consumed.Select(i => hero.Backpack[inputs[i]]).ToArray();
        var rest = hero with { Backpack = hero.Backpack.RemoveRange(change.Consumed.Select(i => inputs[i])) };
        var outputs = change.Produced.Select((p, k) => new Held(ids[k], _items.Codec.Instance(p)));
        if (Packed(rest, sheet, outputs) is not { } after) return Refuse(hero, stash, InventoryRefusals.BackpackFull);
        return Done(after with { Australium = hero.Australium - change.Cost }, stash, left);
    }
}
