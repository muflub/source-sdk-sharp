using System.Globalization;

using SourceSharp.Abi;

using TF2.Descent.Rules.Inventory;
using TF2.Descent.Rules.Items;

namespace TF2.Descent.Server.Items;

/// <summary>
/// Items and the floor's things as a hot reload carries them (plan_descent_logic L35): each in
/// a row of its own, the item in the rules' own codec (schema <see cref="ItemCodec.Schema"/>),
/// so what the reloaded build reads back is the item, its id and its place, never a new roll.
/// </summary>
public static class ItemRows
{
    public static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);

    public static long Long(string text) => long.Parse(text, NumberStyles.Integer, CultureInfo.InvariantCulture);

    public static string Text(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    public static double Double(string text) => double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);

    public static string Text(ItemInstance item) => Convert.ToBase64String(ItemCodec.Encode(item));

    public static ItemInstance Item(string text) => ItemCodec.DecodeInstance(Convert.FromBase64String(text));

    /// <summary>A held item: its id and the item.</summary>
    public static ReloadRow Held(ReloadRow row, Held held) => row.Set("id", Text(held.Id)).Set("item", Text(held.Item));

    public static Held Held(ReloadRow row) => new(Long(row.GetString("id")), Item(row.GetString("item")));

    public static ReloadRow Floor(ReloadRow row, FloorItem floor) =>
        row.Set("id", Text(floor.Id)).Set("item", Text(floor.Item)).Set("for", floor.ForHero).Set("forSet", floor.ForHero is not null)
           .Set("at", floor.Position);

    public static FloorItem Floor(ReloadRow row) =>
        new(Long(row.GetString("id")), Item(row.GetString("item")), row.GetBool("forSet") ? row.GetString("for") : null, row.GetVector("at"));

    public static ReloadRow Pile(ReloadRow row, AustraliumPile pile) =>
        row.Set("id", Text(pile.Id)).Set("australium", Text(pile.Australium)).Set("killer", pile.Killer);

    public static AustraliumPile Pile(ReloadRow row) =>
        new(Long(row.GetString("id")), Long(row.GetString("australium")), row.GetString("killer"));

    public static ReloadRow Corpse(ReloadRow row, CorpseItem item) =>
        Held(row, item.Item).Set("equipped", item.Equipped).Set("equippedSet", item.Equipped is not null)
                            .Set("belt", item.Belt ?? -1).Set("beltSet", item.Belt is not null);

    public static CorpseItem Corpse(ReloadRow row) =>
        new(Held(row), row.GetBool("equippedSet") ? row.GetString("equipped") : null, row.GetBool("beltSet") ? row.GetInt("belt") : null);
}
