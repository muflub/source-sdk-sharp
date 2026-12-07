using System.Collections.Immutable;

namespace TF2.Descent.Rules.Inventory;

/// <summary>
/// The occupancy of one grid (the backpack, the stash, a vendor's stock), derived from where its
/// items sit and their sizes and never stored (plan_descent_logic, 2026-12-06). An item is keyed by
/// its top-left cell (row · columns + column). Cells are numbered below <see cref="Cells"/>; a key at
/// or past it is a withdraw-only key, off the grid. An item keyed on the grid takes the cells of its
/// footprint that lie on the grid; an item whose footprint does not lie wholly on the grid (past the
/// last row after the grid shrank) is withdraw-only but still holds the cells it covers, so nothing
/// is put under it and it fits again when the grid grows back.
/// </summary>
public sealed class InventoryGrid
{
    private readonly long?[] _owner;
    private readonly HashSet<int> _keys = [];

    public InventoryGrid(int columns, int cells)
    {
        if (columns < 1) throw new ArgumentOutOfRangeException(nameof(columns));
        Columns = columns;
        Cells = Math.Max(0, cells - cells % columns);
        _owner = new long?[Cells];
    }

    /// <summary>The grid's width.</summary>
    public int Columns { get; }

    /// <summary>The grid's cells: the rows times the columns.</summary>
    public int Cells { get; }

    /// <summary>The grid's height.</summary>
    public int Rows => Cells / Columns;

    /// <summary>A grid over <paramref name="items"/>, keyed by top-left cell, each sized by <paramref name="sizeOf"/>.</summary>
    public static InventoryGrid Of(int columns, int cells, IEnumerable<KeyValuePair<int, Held>> items, Func<Held, ItemSize> sizeOf)
    {
        var grid = new InventoryGrid(columns, cells);
        foreach (var (key, held) in items)
            grid.Add(key, sizeOf(held), held.Id);
        return grid;
    }

    /// <summary>Whether a footprint at <paramref name="key"/> lies wholly on the grid.</summary>
    public bool Inside(int key, ItemSize size)
    {
        if (key < 0 || key >= Cells) return false;
        int row = key / Columns, col = key % Columns;
        return col + size.W <= Columns && row + size.H <= Rows;
    }

    /// <summary>The cells a footprint at <paramref name="key"/> covers on the grid (all of them when <see cref="Inside"/>).</summary>
    public IEnumerable<int> Footprint(int key, ItemSize size)
    {
        if (key < 0 || key >= Cells) yield break;
        int row = key / Columns, col = key % Columns;
        for (int r = row; r < Math.Min(Rows, row + size.H); r++)
            for (int c = col; c < Math.Min(Columns, col + size.W); c++)
                yield return r * Columns + c;
    }

    /// <summary>Marks the item <paramref name="id"/> at <paramref name="key"/>: it holds the cells it covers that are free.</summary>
    public void Add(int key, ItemSize size, long id)
    {
        _keys.Add(key);
        foreach (int cell in Footprint(key, size))
            _owner[cell] ??= id;
    }

    /// <summary>Takes the item <paramref name="id"/> off the grid (the cells it held, and its key).</summary>
    public void Remove(int key, long id)
    {
        _keys.Remove(key);
        for (int i = 0; i < _owner.Length; i++)
            if (_owner[i] == id)
                _owner[i] = null;
    }

    /// <summary>The item holding <paramref name="cell"/>; null when it is free or off the grid.</summary>
    public long? OwnerOf(int cell) => cell >= 0 && cell < Cells ? _owner[cell] : null;

    /// <summary>The items whose cells a footprint at <paramref name="key"/> covers, but <paramref name="except"/>.</summary>
    public IReadOnlySet<long> Under(int key, ItemSize size, long? except = null)
    {
        var ids = new HashSet<long>();
        foreach (int cell in Footprint(key, size))
            if (_owner[cell] is { } id && id != except)
                ids.Add(id);
        return ids;
    }

    /// <summary>
    /// Whether an item of <paramref name="size"/> may be put at <paramref name="key"/>: its footprint
    /// lies wholly on the grid, every cell is free (or <paramref name="except"/>'s, the item being
    /// moved), and no other item is keyed there.
    /// </summary>
    public bool Fits(int key, ItemSize size, long? except = null)
    {
        if (!Inside(key, size)) return false;
        if (_keys.Contains(key) && _owner[key] != except) return false;
        foreach (int cell in Footprint(key, size))
            if (_owner[cell] is { } id && id != except)
                return false;
        return true;
    }

    /// <summary>
    /// The first place an item of <paramref name="size"/> fits (decision 3 of 2026-12-06): the
    /// columns left to right, each column top to bottom; -1 when none does ("full").
    /// </summary>
    public int FirstFit(ItemSize size)
    {
        for (int col = 0; col + size.W <= Columns; col++)
            for (int row = 0; row + size.H <= Rows; row++)
                if (Fits(row * Columns + col, size))
                    return row * Columns + col;
        return -1;
    }

    /// <summary>The first key at or past <see cref="Cells"/>, below <paramref name="limit"/>, that no item has; -1 for none.</summary>
    public int FreeOverflowKey(int limit)
    {
        for (int k = Cells; k < limit; k++)
            if (!_keys.Contains(k))
                return k;
        return -1;
    }

    /// <summary>How many cells are held.</summary>
    public int Used => _owner.Count(o => o is not null);

    /// <summary>
    /// <paramref name="slots"/> re-packed (decision 5 of 2026-12-06): in key order, an item on the
    /// grid whose footprint meets an item before it (a save from before sizes, or a place the host
    /// chose) moves to the first fit; when nothing fits it goes to the first free withdraw-only key
    /// below <paramref name="keyLimit"/>, or, with none, stays where it is. Every other item keeps its
    /// key, so a re-pack of a grid with no overlap changes nothing. Deterministic: the same items give
    /// the same keys.
    /// </summary>
    public static ImmutableSortedDictionary<int, Held> Repack(int columns, int cells, int keyLimit,
        ImmutableSortedDictionary<int, Held> slots, Func<Held, ItemSize> sizeOf)
    {
        var grid = new InventoryGrid(columns, cells);
        var clashing = new List<(int Key, Held Item)>();
        foreach (var (key, held) in slots)
        {
            var size = sizeOf(held);
            if (key >= 0 && key < grid.Cells && grid.Under(key, size).Count > 0)
                clashing.Add((key, held));
            else
                grid.Add(key, size, held.Id);
        }
        if (clashing.Count == 0)
            return slots;
        // A clashing item keeps its key reserved until it moves, so no other item lands on it.
        foreach (var (key, _) in clashing)
            grid._keys.Add(key);
        var packed = slots;
        foreach (var (key, held) in clashing)
        {
            var size = sizeOf(held);
            grid._keys.Remove(key);
            int to = grid.FirstFit(size);
            if (to < 0)
                to = grid.FreeOverflowKey(keyLimit);
            if (to < 0)
            {
                grid._keys.Add(key);
                continue;
            }
            packed = packed.Remove(key).Add(to, held);
            grid.Add(to, size, held.Id);
        }
        return packed;
    }
}
