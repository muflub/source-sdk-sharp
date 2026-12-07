using SourceSharp.Abi;

using TF2.Descent.Client.Content;
using TF2.Shared.Econ;
using TF2.Descent.Shared;

namespace TF2.Descent.Client.Items;

/// <summary>
/// The picture an item's cell draws (plan_descent_logic L31): TF2's own backpack icon, the base's
/// <c>icon</c> when its row names one, else its TF item's <c>image_inventory</c> from the client's
/// item schema, as the material the backpack's big panels bind (<c>&lt;name&gt;_large</c>,
/// stock's <c>CItemModelPanel</c> large image). "" for a base the client does not have or whose
/// TF item names no picture: the cell draws its name instead. Resolved once per base.
/// </summary>
[HotReload(HotReload.Transient, "a constant table or a cache filled again on first ask")]
[SideService(Side.Client)]
public sealed class ItemIcons(DescentCatalog catalog, ItemSchema schema)
{
    /// <summary>What stock appends to an <c>image_inventory</c> for its large panels.</summary>
    public const string LargeSuffix = "_large";

    private string[]? _byBase;
    private Dictionary<string, int>? _indexById;

    /// <summary>The picture of the base at <paramref name="baseIndex"/>; "" for none.</summary>
    public string Of(int baseIndex)
    {
        var bases = catalog.Bases;
        if (baseIndex < 0 || baseIndex >= bases.Count)
            return "";
        _byBase ??= new string[bases.Count];
        return _byBase[baseIndex] ??= Resolve(bases[baseIndex]);
    }

    /// <summary>The picture of the base with id <paramref name="baseId"/>; "" for none.</summary>
    public string Of(string baseId)
    {
        _indexById ??= catalog.Bases.Select((b, i) => (b.Id, i)).ToDictionary(p => p.Id, p => p.i, StringComparer.Ordinal);
        return _indexById.TryGetValue(baseId, out int index) ? Of(index) : "";
    }

    private string Resolve(CatalogBase b)
    {
        string image = b.Icon is { Length: > 0 } own ? own
            : b.TFItem is { Length: > 0 } row ? schema.Item(row)?.InventoryImage ?? ""
            : "";
        return image.Length > 0 ? image + LargeSuffix : "";
    }
}
