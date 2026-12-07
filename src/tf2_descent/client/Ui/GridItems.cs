using TF2.Descent.Client.Content;
using TF2.Descent.Client.Items;
using TF2.Descent.Shared;

namespace TF2.Descent.Client.Ui;

/// <summary>
/// One owner container (the backpack, the stash) as the item grid reads it (plan_descent_logic,
/// 2026-12-06): each item at its key (the top-left cell the server keyed it by) with its size
/// from the content the client embeds, and whether it is withdraw-only (keyed off the grid, or
/// reaching past its last row). Rebuilt only when the item cache or the capacity changes, so
/// the screens' per-frame reads allocate nothing.
/// </summary>
public sealed class GridItems(IItemViews items, ItemViewNames names, DescentCatalog catalog, ItemContainer container)
{
    private readonly List<DescentGridItem> _items = [];
    private (int Version, int Capacity, int Columns) _built = (-1, -1, -1);
    private int _used, _span;
    private bool _overflow;

    /// <summary>The container's items as grid items, for a grid <paramref name="columns"/> wide of <paramref name="capacity"/> cells.</summary>
    public IReadOnlyList<DescentGridItem> Of(int capacity, int columns)
    {
        Build(capacity, columns);
        return _items;
    }

    /// <summary>The cells the items on the grid cover.</summary>
    public int Used(int capacity, int columns)
    {
        Build(capacity, columns);
        return _used;
    }

    /// <summary>max(capacity, the highest key + 1).</summary>
    public int Span(int capacity, int columns)
    {
        Build(capacity, columns);
        return _span;
    }

    /// <summary>Whether an item is withdraw-only.</summary>
    public bool Overflow(int capacity, int columns)
    {
        Build(capacity, columns);
        return _overflow;
    }

    private void Build(int capacity, int columns)
    {
        var key = (items.Version, capacity, columns);
        if (key == _built)
            return;
        _built = key;
        _items.Clear();
        _used = 0;
        _span = capacity;
        _overflow = false;
        if (items.ContentMismatch)
            return;
        int cols = Math.Max(1, columns), rows = capacity / cols;
        foreach (var item in items.Items)
        {
            if (item.Container != container)
                continue;
            var size = catalog.SizeOf(item.Base);
            int row = item.Slot / cols, col = item.Slot % cols;
            bool inside = item.Slot >= 0 && item.Slot < rows * cols && col + size.W <= cols && row + size.H <= rows;
            _items.Add(new DescentGridItem(item.Slot, size.W, size.H, names.View(item), !inside));
            _span = Math.Max(_span, item.Slot + 1);
            _overflow |= !inside;
            if (inside)
                _used += size.W * size.H;
        }
    }
}
