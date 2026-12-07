namespace TF2.Descent.Rules.Content;

/// <summary>The validation rules every table shares, so each table states only which fields they apply to.</summary>
public static class ContentChecks
{
    /// <summary><paramref name="value"/> must lie in [min, max]; else <see cref="ContentRule.OutOfRange"/>.</summary>
    public static bool Range(ContentErrors errors, string table, string? row, string field, double value, double min, double max)
    {
        if (value >= min && value <= max) return true;
        errors.Add(table, row, ContentRule.OutOfRange, $"'{field}' is {value}, outside [{min}, {max}]");
        return false;
    }

    /// <summary>
    /// An item's grid size (plan_descent_logic, 2026-12-06): 1 to <paramref name="maxW"/> cells wide
    /// and 1 to <paramref name="maxH"/> tall, so it fits every grid; else <see cref="ContentRule.OutOfRange"/>.
    /// </summary>
    public static bool Size(ContentErrors errors, string table, string? row, string field, Inventory.ItemSize size, int maxW, int maxH)
    {
        if (size.W >= 1 && size.W <= maxW && size.H >= 1 && size.H <= maxH) return true;
        errors.Add(table, row, ContentRule.OutOfRange, $"'{field}' is {size}, outside 1x1 to {maxW}x{maxH}");
        return false;
    }

    /// <summary>The folder every TF2 backpack picture sits under (<c>image_inventory</c>'s values).</summary>
    public const string BackpackFolder = "backpack/";

    /// <summary>
    /// An item's picture (plan_descent_logic L31): every item shows one, its own <c>icon</c> or
    /// its TF item's <c>image_inventory</c>, so a row with neither is <see cref="ContentRule.Malformed"/>;
    /// so is an icon not in <c>image_inventory</c>'s form (a material under <c>backpack/</c>, no
    /// extension, forward slashes): the client draws its <c>_large</c> size.
    /// </summary>
    public static bool Icon(ContentErrors errors, string table, string? row, string? tfItem, string? icon)
    {
        if (icon is null)
        {
            if (tfItem is { Length: > 0 }) return true;
            errors.Add(table, row, ContentRule.Malformed, "an item shows a picture: name its TF item in 'tfItem' or a backpack material in 'icon'");
            return false;
        }
        if (icon.Length > BackpackFolder.Length && icon.StartsWith(BackpackFolder, StringComparison.Ordinal)
            && !icon.Contains('\\') && !icon.Contains('.') && !icon.EndsWith('/') && !icon.Contains(' '))
            return true;
        errors.Add(table, row, ContentRule.Malformed, $"'icon' is '{icon}': a material under '{BackpackFolder}' in image_inventory's form, no extension");
        return false;
    }

    /// <summary>A roll range: low must not exceed high; else <see cref="ContentRule.OutOfRange"/>.</summary>
    public static bool Roll(ContentErrors errors, string table, string? row, string field, double low, double high)
    {
        if (low <= high) return true;
        errors.Add(table, row, ContentRule.OutOfRange, $"'{field}' rolls from {low} to {high}: the low end is above the high end");
        return false;
    }

    /// <summary>
    /// <paramref name="stat"/> must be a row of the stat table (<see cref="ContentRule.UnknownStat"/>),
    /// and an amount given to it must lie inside that stat's bounds (<see cref="ContentRule.OutOfRange"/>).
    /// </summary>
    public static bool Stat(DescentContent content, ContentErrors errors, string table, string? row, string stat, double? amount = null)
    {
        if (!content.TryGet<Table<StatRow>>(ContentTables.Stats, out var stats)) return true; // the stat table's own error stands
        if (!stats.TryGet(stat, out var s))
        {
            errors.Add(table, row, ContentRule.UnknownStat, $"'{stat}' is not a stat");
            return false;
        }
        if (s.Min > s.Max) return true;   // the stat's own range error stands; no cascade
        return amount is not { } a || Range(errors, table, row, stat, a, s.Min, s.Max);
    }

    /// <summary><paramref name="id"/> must be a row of <paramref name="target"/>'s table; else <see cref="ContentRule.DanglingReference"/>.</summary>
    public static bool Reference<TRow>(DescentContent content, ContentErrors errors, string table, string? row, string field, string id, string target)
        where TRow : IContentRow
    {
        if (!content.TryGet<Table<TRow>>(target, out var t)) return true; // the target's own error stands
        if (t.Contains(id)) return true;
        errors.Add(table, row, ContentRule.DanglingReference, $"'{field}' names '{id}', which is not a row of '{target}'");
        return false;
    }
}
