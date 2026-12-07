using System.Text.Json;
using TF2.Descent.Rules.Content;

namespace TF2.Descent.Rules.Inventory;

/// <summary>
/// How many grid cells an item takes in the backpack, the stash and a vendor's stock: <see cref="W"/>
/// columns by <see cref="H"/> rows (plan_descent_logic, decisions of 2026-12-06). Content writes it
/// as <c>"size": [w, h]</c> on an item base, a family or a kind (inventory.json's <c>sizes</c>).
/// </summary>
public readonly record struct ItemSize(int W, int H)
{
    /// <summary>One cell.</summary>
    public static ItemSize One => new(1, 1);

    /// <summary>How many cells it covers.</summary>
    public int Area => W * H;

    public override string ToString() => $"{W}x{H}";

    /// <summary>
    /// The optional <c>size</c> field of a row: <c>[w, h]</c>, two whole numbers. Absent, null; any
    /// other shape is malformed (and null).
    /// </summary>
    internal static ItemSize? Read(JsonFields f, string field = "size")
    {
        if (f.Element(field, required: false) is not { } e)
            return null;
        return Of(e, f.Errors, f.Table, f.Row, field);
    }

    /// <summary><c>[w, h]</c> as a size; any other shape is malformed (and null).</summary>
    internal static ItemSize? Of(JsonElement e, ContentErrors errors, string table, string? row, string field)
    {
        if (e.ValueKind == JsonValueKind.Array && e.GetArrayLength() == 2
            && e[0].ValueKind == JsonValueKind.Number && e[1].ValueKind == JsonValueKind.Number
            && e[0].TryGetInt32(out int w) && e[1].TryGetInt32(out int h))
            return new ItemSize(w, h);
        errors.Add(table, row, ContentRule.Malformed, $"'{field}' must be [w, h], two whole numbers");
        return null;
    }
}
