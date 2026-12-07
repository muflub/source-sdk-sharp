using SourceSharp.Abi;

using TF2.Descent.Server.Items;

namespace TF2.Descent.Server.Loot;

/// <summary>
/// Kept floor drops as a hot reload carries them (plan_descent_logic L35): a row a drop (where
/// it lies, its shared pile) and a row a seat (its hero, Australium and item), each kind
/// prefixed so other rows can share the record.
/// </summary>
public static class KeptDropRows
{
    /// <summary>Writes <paramref name="drops"/> under <paramref name="kind"/>; <paramref name="tag"/> adds keys of the caller's to each row (a level's name).</summary>
    public static void Write(ISaveWriter writer, string kind, IEnumerable<KeptDrop> drops, Func<ReloadRow, ReloadRow>? tag = null)
    {
        tag ??= r => r;
        int d = 0;
        foreach (var drop in drops)
        {
            var row = tag(writer.AddRow().Set("kind", kind + ".drop").Set("drop", d).Set("at", drop.At).Set("pileSet", drop.Pile is not null));
            if (drop.Pile is { } pile)
                ItemRows.Pile(row, pile);
            foreach (var share in drop.Shares)
            {
                var seat = tag(writer.AddRow().Set("kind", kind + ".seat").Set("drop", d).Set("hero", share.Hero)
                                      .Set("share", ItemRows.Text(share.Australium)).Set("itemSet", share.Item is not null));
                if (share.Item is { } item)
                    ItemRows.Floor(seat, item);
            }
            d++;
        }
    }

    /// <summary>
    /// The drops <see cref="Write"/> wrote under <paramref name="kind"/>, of the rows
    /// <paramref name="keep"/> takes, in order; each seat's player is none (his client takes it up).
    /// </summary>
    public static List<KeptDrop> Read(IEnumerable<ReloadRow> rows, string kind, Func<ReloadRow, bool>? keep = null)
    {
        keep ??= _ => true;
        var at = new SortedDictionary<int, (Vector At, AustraliumPile? Pile)>();
        var shares = new Dictionary<int, List<LootShare>>();
        foreach (var row in rows)
        {
            if (!keep(row))
                continue;
            string k = row.GetString("kind");
            int d = row.GetInt("drop");
            if (k == kind + ".drop")
            {
                at[d] = (row.GetVector("at"), row.GetBool("pileSet") ? ItemRows.Pile(row) : null);
            }
            else if (k == kind + ".seat")
            {
                if (!shares.TryGetValue(d, out var list))
                    shares[d] = list = [];
                list.Add(new LootShare(row.GetString("hero"), 0, row.GetBool("itemSet") ? ItemRows.Floor(row) : null,
                                       ItemRows.Long(row.GetString("share"))));
            }
        }

        return [.. at.Select(p => new KeptDrop(p.Value.At, shares.GetValueOrDefault(p.Key) ?? [], p.Value.Pile))];
    }
}
