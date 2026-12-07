using TF2.Descent.Rules.Content;
using TF2.Descent.Rules.Items;

namespace TF2.Descent.Rules.Inventory;

/// <summary>
/// A grid bought with a skill (R13, D4; plan_descent_logic, 2026-12-06): <see cref="Columns"/> wide and
/// <see cref="Rows"/> + <see cref="RowsPerRank"/> · rank rows tall, the rank capped at <see cref="MaxRank"/>.
/// </summary>
public sealed record SkillCapacity(int Columns, int Rows, int RowsPerRank, string Skill, int MaxRank)
{
    /// <summary>The rows at a rank.</summary>
    public int RowsAt(int rank) => Rows + RowsPerRank * Math.Clamp(rank, 0, MaxRank);

    /// <summary>The cells at a rank: the columns times the rows.</summary>
    public int At(int rank) => Columns * RowsAt(rank);
}

/// <summary>An equipment slot and the base slot it accepts (a trinket base fits either trinket slot).</summary>
public sealed record EquipmentSlot(string Id, string Accepts);

/// <summary>
/// inventory.json (plan_tf2_rpg 2d; R13, R29, D4): the backpack's and the stash's grids by skill
/// rank (the skills are the skills lane's, named here by id), the vendor's stock grid's width, how
/// many withdraw-only keys past a grid an item may sit on, the cells each item kind takes when
/// neither its base nor its family says, the fixed equipment slots and potion belt, and how many
/// sold items a vendor keeps for buy-back.
/// </summary>
public sealed record InventorySettings(
    SkillCapacity Backpack,
    SkillCapacity Stash,
    int VendorColumns,
    int OverflowSlots,
    IReadOnlyDictionary<string, ItemSize> KindSizes,
    IReadOnlyList<EquipmentSlot> Equipment,
    int BeltSlots,
    string BeltAccepts,
    int BuyBack)
{
    public EquipmentSlot? Slot(string id) => Equipment.FirstOrDefault(e => e.Id == id);

    /// <summary>The widest an item may be: the narrowest grid's width.</summary>
    public int MaxItemWidth => Math.Min(Math.Min(Backpack.Columns, Stash.Columns), VendorColumns);

    /// <summary>The tallest an item may be: the shortest grid's height at rank 0.</summary>
    public int MaxItemHeight => Math.Min(Backpack.Rows, Stash.Rows);
}

public sealed class InventoryTable : SingleTable<InventorySettings>
{
    public const string TableName = "inventory";

    public override string Name => TableName;

    private static SkillCapacity Capacity(JsonFields f)
    {
        var c = new SkillCapacity(f.Int("columns"), f.Int("rows"), f.Int("rowsPerRank"), f.Str("skill"), f.Int("maxRank"));
        f.End();
        return c;
    }

    protected override InventorySettings Read(JsonFields f)
    {
        var slots = new List<EquipmentSlot>();
        foreach (var e in f.Array("equipment"))
        {
            var s = new JsonFields(e, f.Table, f.Row, f.Errors);
            slots.Add(new EquipmentSlot(s.Str("id"), s.Str("accepts")));
            s.End();
        }
        var sizes = new Dictionary<string, ItemSize>(StringComparer.Ordinal);
        foreach (var (kind, value) in f.Map("sizes"))
            if (ItemSize.Of(value, f.Errors, f.Table, f.Row, "sizes." + kind) is { } size)
                sizes[kind] = size;
        var belt = f.Obj("belt");
        var vendor = f.Obj("vendor");
        var settings = new InventorySettings(Capacity(f.Obj("backpack")), Capacity(f.Obj("stash")), vendor.Int("columns"),
            f.Int("overflowSlots"), sizes, slots, belt.Int("slots"), belt.Str("accepts"), f.Int("buyBack"));
        belt.End();
        vendor.End();
        return settings;
    }

    protected override void Validate(DescentContent content, InventorySettings s, ContentErrors errors)
    {
        string t = Name;
        foreach (var (field, c) in new[] { ("backpack", s.Backpack), ("stash", s.Stash) })
        {
            ContentChecks.Range(errors, t, null, field + ".columns", c.Columns, 1, 64);
            ContentChecks.Range(errors, t, null, field + ".rows", c.Rows, 1, 1000);
            ContentChecks.Range(errors, t, null, field + ".rowsPerRank", c.RowsPerRank, 0, 1000);
            ContentChecks.Range(errors, t, null, field + ".maxRank", c.MaxRank, 0, 100);
            if (c.Skill.Length == 0)
                errors.Add(t, null, ContentRule.Malformed, $"'{field}.skill' is empty");
        }
        ContentChecks.Range(errors, t, null, "vendor.columns", s.VendorColumns, 1, 64);
        ContentChecks.Range(errors, t, null, "overflowSlots", s.OverflowSlots, 0, 10_000);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in s.Equipment)
        {
            if (!ids.Add(e.Id))
                errors.Add(t, e.Id, ContentRule.DuplicateId, $"equipment slot '{e.Id}' appears twice");
            ItemTables.OneOf(errors, t, e.Id, "accepts", e.Accepts, ItemTables.GearSlots);
        }
        foreach (var gear in ItemTables.GearSlots.Where(g => s.Equipment.All(e => e.Accepts != g)))
            errors.Add(t, null, ContentRule.DanglingReference, $"no equipment slot accepts '{gear}'");
        ContentChecks.Range(errors, t, null, "belt.slots", s.BeltSlots, 1, 100);
        ItemTables.OneOf(errors, t, null, "belt.accepts", s.BeltAccepts, [ItemTables.BeltSlot]);
        ContentChecks.Range(errors, t, null, "buyBack", s.BuyBack, 0, 1000);
        ValidateSizes(content, s, errors);
    }

    /// <summary>
    /// Every item has a size that fits every grid (plan_descent_logic, 2026-12-06): each kind has
    /// one, and each size written on a kind, a family or a base is 1 to the narrowest grid's width
    /// wide and 1 to the shortest grid's rank-0 height tall (<see cref="ContentChecks.Size"/>).
    /// </summary>
    private void ValidateSizes(DescentContent content, InventorySettings s, ContentErrors errors)
    {
        foreach (var (kind, size) in s.KindSizes)
        {
            if (ItemTables.OneOf(errors, Name, null, "sizes", kind, ItemTables.Kinds))
                ContentChecks.Size(errors, Name, null, "sizes." + kind, size, s.MaxItemWidth, s.MaxItemHeight);
        }
        foreach (var kind in ItemTables.Kinds.Where(k => !s.KindSizes.ContainsKey(k)))
            errors.Add(Name, null, ContentRule.Malformed, $"'sizes' has no size for the kind '{kind}'");
        if (content.TryGet<Table<FamilyRow>>(ContentTables.Families, out var families))
            foreach (var f in families.Rows)
                if (f.Size is { } size)
                    ContentChecks.Size(errors, ContentTables.Families, f.Id, "size", size, s.MaxItemWidth, s.MaxItemHeight);
        if (content.TryGet<Table<ItemBaseRow>>(ItemTables.Bases, out var bases))
            foreach (var b in bases.Rows)
                if (b.Size is { } size)
                    ContentChecks.Size(errors, ItemTables.Bases, b.Id, "size", size, s.MaxItemWidth, s.MaxItemHeight);
    }
}
