using System.Collections.Immutable;
using System.Globalization;

using SourceSharp.Abi;
using SourceSharp.Host.Contracts;

using TF2.Descent.Rules.Economy;
using TF2.Descent.Rules.Inventory;

namespace TF2.Descent.Server.Items;

public abstract partial class ItemLedgerBase
{
    //-------------------------------------------------------------------------
    // A hot reload (plan_descent_logic L35): the ledger is the session's item
    // truth, every id included. A reloaded build that loaded each hero again
    // from his save would name every item anew, and the floor's drops, the
    // corpse and the HUD would name items no hero holds.
    //-------------------------------------------------------------------------

    /// <summary>Every hero's sheet and items with their ids, the floor, its piles and breakables, the vendors' offers and stock, what was sold for what, and the next id.</summary>
    public void SaveImage(ISaveWriter writer)
    {
        writer.Write("nextId", ItemRows.Text(_nextId));
        foreach (var (key, hero) in _heroes)
        {
            var sheet = Rules.SheetCodec.Write(hero.Sheet);
            var inv = hero.Inventory;
            writer.AddRow().Set("kind", "hero").Set("hero", key).Set("sheet", Convert.ToBase64String(sheet.Data)).Set("schema", sheet.SchemaVersion)
                  .Set("australium", ItemRows.Text(inv.Australium)).Set("buyPct", ItemRows.Text(hero.Prices.BuyPct))
                  .Set("sellPct", ItemRows.Text(hero.Prices.SellPct));
            foreach (var (slot, held) in inv.Backpack)
                ItemRows.Held(writer.AddRow().Set("kind", "backpack").Set("hero", key).Set("slot", slot), held);
            foreach (var (slot, held) in inv.Equipped)
                ItemRows.Held(writer.AddRow().Set("kind", "equipped").Set("hero", key).Set("slot", slot), held);
            foreach (var (slot, held) in inv.Belt)
                ItemRows.Held(writer.AddRow().Set("kind", "belt").Set("hero", key).Set("slot", slot), held);
            foreach (var held in inv.BuyBack)
                ItemRows.Held(writer.AddRow().Set("kind", "buyback").Set("hero", key), held);
            foreach (var (slot, held) in hero.Stash.Slots)
                ItemRows.Held(writer.AddRow().Set("kind", "stash").Set("hero", key).Set("slot", slot), held);
        }

        foreach (var floor in _floor.Values)
            ItemRows.Floor(writer.AddRow().Set("kind", "floor"), floor);
        foreach (var pile in _piles.Values)
            ItemRows.Pile(writer.AddRow().Set("kind", "pile"), pile);
        foreach (var (seq, hero) in _broken)
            writer.AddRow().Set("kind", "broken").Set("seq", ItemRows.Text(seq)).Set("hero", hero);
        foreach (var (id, (vendor, item)) in _offered)
            Vendor(writer.AddRow().Set("kind", "offer").Set("key", ItemRows.Text(id)).Set("vendor", vendor), item);
        foreach (var ((hero, vendor), (restock, items)) in _stock)
            foreach (var item in items)
                Vendor(writer.AddRow().Set("kind", "stock").Set("hero", hero).Set("vendor", vendor).Set("restock", ItemRows.Text(restock)), item);
        foreach (var (id, price) in _soldFor)
            writer.AddRow().Set("kind", "sold").Set("id", ItemRows.Text(id)).Set("price", ItemRows.Text(price));
        SaveMore(writer);
    }

    /// <summary>Reads what <see cref="SaveImage"/> wrote, in place of everything this ledger held. A reader with nothing carried changes nothing.</summary>
    public void LoadImage(ISaveReader reader)
    {
        if (!reader.Has("nextId"))
            return;

        _heroes.Clear();
        _floor.Clear();
        _piles.Clear();
        _broken.Clear();
        _offered.Clear();
        _stock.Clear();
        _soldFor.Clear();
        _nextId = ItemRows.Long(reader.ReadString("nextId"));

        var heroes = new Dictionary<string, (LedgerHero Hero, HeroInventory Inv, StashState Stash)>(StringComparer.Ordinal);
        foreach (var row in reader.Rows)
        {
            string kind = row.GetString("kind");
            if (kind == "hero")
            {
                var sheet = Rules.SheetCodec.Read(new CharacterSheet(Convert.FromBase64String(row.GetString("sheet")), row.GetInt("schema")));
                var inv = new HeroInventory { Australium = ItemRows.Long(row.GetString("australium")) };
                var hero = new LedgerHero(row.GetString("hero"), sheet, inv, new StashState())
                {
                    Prices = new BuyerPrices(ItemRows.Double(row.GetString("buyPct")), ItemRows.Double(row.GetString("sellPct"))),
                };
                heroes[hero.Hero] = (hero, inv, new StashState());
                continue;
            }

            switch (kind)
            {
                case "backpack" or "equipped" or "belt" or "buyback" or "stash":
                {
                    string key = row.GetString("hero");
                    var (hero, inv, stash) = heroes[key];
                    var held = ItemRows.Held(row);
                    if (kind == "backpack")
                        inv = inv with { Backpack = inv.Backpack.Add(row.GetInt("slot"), held) };
                    else if (kind == "equipped")
                        inv = inv with { Equipped = inv.Equipped.Add(row.GetString("slot"), held) };
                    else if (kind == "belt")
                        inv = inv with { Belt = inv.Belt.Add(row.GetInt("slot"), held) };
                    else if (kind == "buyback")
                        inv = inv with { BuyBack = inv.BuyBack.Add(held) };
                    else
                        stash = stash with { Slots = stash.Slots.Add(row.GetInt("slot"), held) };
                    heroes[key] = (hero, inv, stash);
                    break;
                }
                case "floor":
                    var floor = ItemRows.Floor(row);
                    _floor[floor.Id] = floor;
                    break;
                case "pile":
                    var pile = ItemRows.Pile(row);
                    _piles[pile.Id] = pile;
                    break;
                case "broken":
                    _broken.Add((uint.Parse(row.GetString("seq"), CultureInfo.InvariantCulture), row.GetString("hero")));
                    break;
                case "offer":
                    _offered[ItemRows.Long(row.GetString("key"))] = (row.GetString("vendor"), Vendor(row));
                    break;
                case "stock":
                {
                    var at = (row.GetString("hero"), row.GetString("vendor"));
                    if (!_stock.TryGetValue(at, out var stock))
                        _stock[at] = stock = (ItemRows.Long(row.GetString("restock")), []);
                    stock.Items.Add(Vendor(row));
                    break;
                }
                case "sold":
                    _soldFor[ItemRows.Long(row.GetString("id"))] = ItemRows.Long(row.GetString("price"));
                    break;
            }
        }

        foreach (var (key, (hero, inv, stash)) in heroes)
            _heroes[key] = hero with { Inventory = inv, Stash = stash };
        LoadMore(reader);
    }

    /// <summary>What a ledger of its own kind carries beside the base's (the in-memory ledger's corpses and Lost &amp; Found).</summary>
    protected virtual void SaveMore(ISaveWriter writer) { }

    /// <inheritdoc cref="SaveMore"/>
    protected virtual void LoadMore(ISaveReader reader) { }

    private static ReloadRow Vendor(ReloadRow row, VendorItem item) =>
        row.Set("id", ItemRows.Text(item.Id)).Set("item", ItemRows.Text(item.Item)).Set("price", ItemRows.Text(item.Price));

    private static VendorItem Vendor(ReloadRow row) =>
        new(ItemRows.Long(row.GetString("id")), ItemRows.Item(row.GetString("item")), ItemRows.Long(row.GetString("price")));
}
