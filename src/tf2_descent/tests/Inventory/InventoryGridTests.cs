using System.Collections.Immutable;
using System.Text;
using System.Text.Json.Nodes;
using TF2.Descent.Rules;
using TF2.Descent.Rules.Content;
using TF2.Descent.Rules.Hero;
using TF2.Descent.Rules.Inventory;
using TF2.Descent.Rules.Items;
using Xunit;
using static TF2.Descent.Tests.Items.ItemFixtures;

namespace TF2.Descent.Tests.Inventory;

/// <summary>
/// Items that take many cells (plan_descent_logic, decisions of 2026-12-06): each item's size
/// from its base, family or kind; the backpack and stash as grids of a fixed width keyed by an
/// item's top-left cell; the first fit down the columns; a move that places, swaps with one
/// item or is refused; the re-pack of a save keyed one item a slot; a vendor's wares laid out.
/// </summary>
public sealed class InventoryGridTests
{
    private static readonly TF2DescentRules R = NewRules();
    private static InventoryRules Inv => R.Inventory;
    private static readonly StashState NoStash = new();
    private static long _ids;

    private static HeroSheet Sheet(int pockets = 0)
    {
        var s = Soldier(R, 30, 60, 60);
        return s with { SkillRanks = s.SkillRanks.SetItem("deep_pockets", pockets) };
    }

    private static Held Of(string baseId) =>
        new(Interlocked.Increment(ref _ids), R.ItemRules.Roller.Roll(Ctx(0, 20, table: "base:" + baseId, source: "craft"), (ulong)Interlocked.Increment(ref _ids)));

    private static HeroInventory Holds(params (int Key, string Base)[] items) => new()
    {
        Backpack = ImmutableSortedDictionary.CreateRange(items.Select(i => new KeyValuePair<int, Held>(i.Key, Of(i.Base)))),
    };

    private static int Key(int row, int col) => row * Inv.BackpackColumns + col;

    //-------------------------------------------------------------------------
    // Sizes (decision 1)
    //-------------------------------------------------------------------------

    [Fact]
    public void A_size_comes_from_the_base_then_the_family_then_the_kind()
    {
        Assert.Equal(new ItemSize(2, 3), Inv.SizeOf("fire_axe"));          // its own: a melee weapon the family makes 1x3
        Assert.Equal(new ItemSize(1, 3), Inv.SizeOf("shovel"));            // the melee family's
        Assert.Equal(new ItemSize(2, 4), Inv.SizeOf("rocket_launcher"));   // the launchers' family
        Assert.Equal(new ItemSize(1, 1), Inv.SizeOf("health_small"));      // the potion kind's
        Assert.Equal(new ItemSize(2, 2), Inv.SizeOf("crate_shotgun"));     // the crate kind's
        Assert.Equal(new ItemSize(1, 2), Inv.SizeOf("tome_fireball"));     // a tome's own
    }

    [Fact]
    public void The_shipped_sizes_follow_the_decision()
    {
        foreach (var big in new[] { "rocket_launcher", "minigun", "flamethrower", "sniper_rifle" })
            Assert.Equal(new ItemSize(2, 4), Inv.SizeOf(big));
        foreach (var b in R.Content.ItemBases.Rows)
        {
            var size = Inv.SizeOf(b.Id);
            switch (b.Slot)
            {
                case "primary" or "secondary" when !new[] { "rocket_launcher", "minigun", "flamethrower", "sniper_rifle" }.Contains(b.Family):
                    Assert.True(size == new ItemSize(2, 3) || size == new ItemSize(2, 2), $"{b.Id} {size}");
                    break;
                case "melee":
                    Assert.True(size == new ItemSize(1, 3) || size == new ItemSize(2, 3), $"{b.Id} {size}");
                    break;
                case "hat" or "feet":
                    Assert.Equal(new ItemSize(2, 2), size);
                    break;
                case "body":
                    Assert.Equal(new ItemSize(2, 3), size);
                    break;
                case "trinket" or "amulet" or "belt":
                    Assert.Equal(ItemSize.One, size);
                    break;
            }
            if (b.Id.StartsWith("tome_", StringComparison.Ordinal))
                Assert.Equal(new ItemSize(1, 2), size);
            else if (b.Kind == ItemKinds.Consumable)
                Assert.Equal(ItemSize.One, size);
        }
    }

    private static MemoryContentSource Planted(string table, Action<JsonNode> mutate)
    {
        var source = new MemoryContentSource(new EmbeddedContentSource(typeof(TF2DescentRules).Assembly), ContentTables.Names());
        Assert.True(source.TryRead(table, out var bytes), $"no table {table}");
        var node = JsonNode.Parse(bytes)!;
        mutate(node);
        return source.Set(table, Encoding.UTF8.GetBytes(node.ToJsonString()));
    }

    private static IReadOnlyList<ContentError> Errors(IContentSource source) => new ContentLoader().Load(source).Errors;

    [Fact]
    public void The_shipped_content_loads_without_a_size_error()
    {
        Assert.DoesNotContain(Errors(Planted(InventoryTable.TableName, _ => { })), e => e.Message.Contains("size", StringComparison.Ordinal));
    }

    [Fact]
    public void A_kind_with_no_size_is_refused()
    {
        var errors = Errors(Planted(InventoryTable.TableName, n => n["sizes"]!.AsObject().Remove("crate")));

        var e = Assert.Single(errors);
        Assert.Equal(ContentRule.Malformed, e.Rule);
        Assert.Contains("'crate'", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_size_wider_than_a_grid_or_taller_than_a_rank_0_grid_is_refused()
    {
        var wide = Errors(Planted(ItemTables.Bases, n => n.AsArray().Select(r => r!.AsObject()).Single(o => (string?)o["id"] == "shovel")["size"] = new JsonArray(11, 1)));
        var tall = Errors(Planted(ContentTables.Families, n => n.AsArray().Select(r => r!.AsObject()).Single(o => (string?)o["id"] == "melee")["size"] = new JsonArray(1, 9)));
        var none = Errors(Planted(InventoryTable.TableName, n => n["sizes"]!["potion"] = new JsonArray(0, 1)));

        Assert.Equal((ContentRule.OutOfRange, "shovel"), (Assert.Single(wide).Rule, Assert.Single(wide).Row));
        Assert.Equal((ContentRule.OutOfRange, "melee"), (Assert.Single(tall).Rule, Assert.Single(tall).Row));
        Assert.Equal(ContentRule.OutOfRange, Assert.Single(none).Rule);
    }

    [Fact]
    public void A_size_that_is_not_two_whole_numbers_is_malformed()
    {
        var errors = Errors(Planted(ItemTables.Bases, n => n.AsArray().Select(r => r!.AsObject()).Single(o => (string?)o["id"] == "shovel")["size"] = "1x3"));

        Assert.Equal(ContentRule.Malformed, Assert.Single(errors).Rule);
    }

    //-------------------------------------------------------------------------
    // Placement and the first fit (decisions 2, 3)
    //-------------------------------------------------------------------------

    [Fact]
    public void The_first_fit_runs_down_each_column_then_to_the_next()
    {
        var hero = new HeroInventory();
        var keys = new List<int>();
        for (int i = 0; i < 4; i++)
        {
            var r = Inv.Pickup(hero, NoStash, Sheet(), Of("shovel"));
            Assert.True(r.Ok, r.Refusal);
            keys.Add(r.Hero.Backpack.Keys.Except(hero.Backpack.Keys).Single());
            hero = r.Hero;
        }

        // A shovel is three rows: two down the first column of six rows, then the next column.
        Assert.Equal([Key(0, 0), Key(3, 0), Key(0, 1), Key(3, 1)], keys);
    }

    [Fact]
    public void A_big_item_skips_to_the_first_place_its_whole_footprint_is_free()
    {
        var hero = Holds((Key(0, 0), "shovel"), (Key(0, 1), "dog_tags"));

        var r = Inv.Pickup(hero, NoStash, Sheet(), Of("rocket_launcher"));

        // Column 0 below the shovel has three rows, not four; column 1 has four from under the tags.
        Assert.True(r.Ok, r.Refusal);
        Assert.Equal(Key(1, 1), r.Hero.Backpack.Keys.Except(hero.Backpack.Keys).Single());
    }

    [Fact]
    public void Full_means_nothing_of_that_size_fits_while_a_smaller_item_still_may()
    {
        var hero = new HeroInventory();
        while (Inv.Pickup(hero, NoStash, Sheet(), Of("rocket_launcher")) is { Ok: true } r)
            hero = r.Hero;

        Assert.Equal(5, hero.Backpack.Count);   // five pairs of columns, a launcher down each, two rows under it
        Assert.Equal(InventoryRefusals.BackpackFull, Inv.Pickup(hero, NoStash, Sheet(), Of("minigun")).Refusal);
        Assert.True(Inv.Pickup(hero, NoStash, Sheet(), Of("cap")).Ok);                // a 2x2 still fits under a launcher
        Assert.True(Inv.Pickup(hero, NoStash, Sheet(pockets: 1), Of("minigun")).Ok);   // the control: two rows more, it fits
    }

    [Fact]
    public void Occupancy_is_derived_from_the_keys_and_sizes()
    {
        var hero = Holds((Key(1, 2), "rocket_launcher"));
        var grid = Inv.BackpackGrid(hero, Sheet());
        long id = hero.Backpack.Values.Single().Id;

        Assert.Equal(8, grid.Used);
        Assert.Equal(id, grid.OwnerOf(Key(4, 3)));      // the footprint's far corner
        Assert.Null(grid.OwnerOf(Key(5, 3)));           // one below it
        Assert.Null(grid.OwnerOf(Key(1, 4)));           // one right of it
    }

    //-------------------------------------------------------------------------
    // Moving: place, swap or refuse (decision 4)
    //-------------------------------------------------------------------------

    [Fact]
    public void A_ware_bought_at_a_cell_it_fits_lands_there()
    {
        var hero = Holds((Key(0, 0), "shotgun")) with { Australium = 1000 };

        var r = Inv.Buy(hero, NoStash, Sheet(), Of("rocket_launcher"), 10, Key(1, 6));

        Assert.True(r.Ok, r.Refusal);
        Assert.Contains(Key(1, 6), r.Hero.Backpack.Keys);
    }

    [Fact]
    public void A_ware_bought_at_a_cell_it_does_not_fit_takes_the_first_fit()
    {
        var hero = Holds((Key(0, 0), "shotgun")) with { Australium = 1000 };
        var bought = Of("rocket_launcher");
        int first = Inv.FreeSlot(hero, Sheet(), bought.Item);

        // On the shotgun's own cells: no room there.
        var r = Inv.Buy(hero, NoStash, Sheet(), bought, 10, Key(0, 0));

        Assert.True(r.Ok, r.Refusal);
        Assert.Equal(first, r.Hero.Backpack.Single(p => p.Value.Id == bought.Id).Key);
        Assert.NotEqual(Key(0, 0), first);
    }

    [Fact]
    public void A_ware_bought_at_a_cell_with_no_room_anywhere_is_refused_as_full()
    {
        var full = Holds() with { Australium = 1000 };
        while (Inv.FreeSlot(full, Sheet(), Of("rocket_launcher").Item) is int at and >= 0)
            full = full with { Backpack = full.Backpack.Add(at, Of("rocket_launcher")) };

        var r = Inv.Buy(full, NoStash, Sheet(), Of("rocket_launcher"), 10, Key(0, 0));

        Assert.Equal(InventoryRefusals.BackpackFull, r.Refusal);
    }

    [Fact]
    public void A_move_onto_free_cells_places_the_item_with_its_top_left_there()
    {
        var hero = Holds((Key(0, 0), "rocket_launcher"));

        var r = Inv.Move(hero, NoStash, Sheet(), Key(0, 0), Key(2, 8));

        Assert.True(r.Ok, r.Refusal);
        Assert.Equal([Key(2, 8)], r.Hero.Backpack.Keys);
    }

    [Fact]
    public void A_move_that_covers_part_of_its_own_place_is_a_move()
    {
        var hero = Holds((Key(0, 0), "rocket_launcher"));

        Assert.Equal([Key(2, 1)], Inv.Move(hero, NoStash, Sheet(), Key(0, 0), Key(2, 1)).Hero.Backpack.Keys);
    }

    [Fact]
    public void A_move_past_the_right_edge_is_no_such_slot_and_past_the_last_row_withdraw_only()
    {
        var hero = Holds((Key(0, 0), "rocket_launcher"));

        Assert.Equal(InventoryRefusals.NoSuchSlot, Inv.Move(hero, NoStash, Sheet(), Key(0, 0), Key(0, 9)).Refusal);
        Assert.Equal(InventoryRefusals.WithdrawOnly, Inv.Move(hero, NoStash, Sheet(), Key(0, 0), Key(3, 0)).Refusal);
        Assert.True(Inv.Move(hero, NoStash, Sheet(), Key(0, 0), Key(2, 8)).Ok);   // the control: the bottom-right corner itself fits
    }

    [Fact]
    public void A_move_onto_one_item_swaps_them_when_it_fits_where_the_moved_one_was()
    {
        var hero = Holds((Key(0, 0), "rocket_launcher"), (Key(0, 4), "shotgun"));
        long launcher = hero.Backpack[Key(0, 0)].Id, shotgun = hero.Backpack[Key(0, 4)].Id;

        // The launcher's top-left onto the shotgun's second row: the shotgun goes to the launcher's key.
        var r = Inv.Move(hero, NoStash, Sheet(), Key(0, 0), Key(1, 4));

        Assert.True(r.Ok, r.Refusal);
        Assert.Equal(launcher, r.Hero.Backpack[Key(1, 4)].Id);
        Assert.Equal(shotgun, r.Hero.Backpack[Key(0, 0)].Id);
        Assert.Equal(2, r.Hero.Backpack.Count);
    }

    [Fact]
    public void A_swap_whose_displaced_item_does_not_fit_back_is_refused_and_changes_nothing()
    {
        // A 1x1 onto a launcher: the launcher cannot take the tag's one cell (column 9 leaves no room for two wide).
        var hero = Holds((Key(0, 9), "dog_tags"), (Key(0, 0), "rocket_launcher"));

        var r = Inv.Move(hero, NoStash, Sheet(), Key(0, 9), Key(0, 0));

        Assert.Equal(InventoryRefusals.Occupied, r.Refusal);
        Assert.Same(hero, r.Hero);
        Assert.True(Inv.Move(Holds((Key(0, 8), "dog_tags"), (Key(0, 0), "rocket_launcher")), NoStash, Sheet(), Key(0, 8), Key(0, 0)).Ok);   // the control: room for it at 8
    }

    [Fact]
    public void A_move_onto_two_items_is_refused()
    {
        var hero = Holds((Key(0, 0), "rocket_launcher"), (Key(0, 4), "dog_tags"), (Key(1, 4), "lucky_coin"));

        Assert.Equal(InventoryRefusals.Occupied, Inv.Move(hero, NoStash, Sheet(), Key(0, 0), Key(0, 4)).Refusal);
        Assert.True(Inv.Move(hero, NoStash, Sheet(), Key(0, 0), Key(1, 4)).Ok);   // the control: over the coin alone, a swap
    }

    [Fact]
    public void An_equip_puts_the_replaced_item_where_the_new_one_was_or_at_the_first_fit()
    {
        // A tall equalizer (2x3) replaced by a shovel (1x3) from column 9: the equalizer is two wide, so not there.
        var hero = Holds((Key(0, 9), "shovel"));
        hero = hero with { Equipped = hero.Equipped.Add("melee", Of("equalizer")) };

        var r = Inv.Equip(hero, NoStash, Sheet(), Key(0, 9), "melee");

        Assert.True(r.Ok, r.Refusal);
        Assert.Equal([Key(0, 0)], r.Hero.Backpack.Keys);
        var same = Inv.Equip(Holds((Key(0, 0), "shovel")) with { Equipped = hero.Equipped }, NoStash, Sheet(), Key(0, 0), "melee");
        Assert.Equal([Key(0, 0)], same.Hero.Backpack.Keys);   // where it fits, its own place
    }

    //-------------------------------------------------------------------------
    // A save keyed one item a slot (decision 5)
    //-------------------------------------------------------------------------

    [Fact]
    public void An_old_backpack_whose_keys_overlap_is_repacked_by_first_fit_in_key_order()
    {
        // Keyed 0, 1, 2 one a slot, as before sizes: a launcher, a shotgun and a shovel over each other.
        var hero = Holds((0, "rocket_launcher"), (1, "shotgun"), (2, "shovel"));
        long launcher = hero.Backpack[0].Id, shotgun = hero.Backpack[1].Id, shovel = hero.Backpack[2].Id;

        var packed = Inv.Repack(hero, Sheet());

        // The launcher keeps key 0 and the shovel, clear of it, key 2; the shotgun (under the launcher) goes to the first fit.
        Assert.Equal(launcher, packed.Backpack[0].Id);
        Assert.Equal(shotgun, packed.Backpack[Key(3, 2)].Id);
        Assert.Equal(shovel, packed.Backpack[Key(0, 2)].Id);
        Assert.Equal(3, packed.Backpack.Count);
        Assert.Equal(Inv.Repack(hero, Sheet()).Backpack.Keys, packed.Backpack.Keys);   // deterministic
    }

    [Fact]
    public void A_backpack_with_no_overlap_is_not_repacked()
    {
        var hero = Holds((Key(0, 0), "rocket_launcher"), (Key(0, 2), "shotgun"), (95, "shovel"));

        Assert.Same(hero.Backpack, Inv.Repack(hero, Sheet()).Backpack);
    }

    [Fact]
    public void What_a_repack_cannot_fit_goes_to_the_withdraw_only_keys_and_nothing_is_lost()
    {
        // Thirty launchers keyed 0..29 as an old save would: five fit a rank-0 grid.
        var hero = new HeroInventory
        {
            Backpack = ImmutableSortedDictionary.CreateRange(Enumerable.Range(0, 30).Select(k => new KeyValuePair<int, Held>(k, Of("rocket_launcher")))),
        };

        var packed = Inv.Repack(hero, Sheet());

        Assert.Equal(hero.Backpack.Values.Select(h => h.Id).Order(), packed.Backpack.Values.Select(h => h.Id).Order());
        Assert.Equal(25, Inv.Overflow(packed, Sheet()).Count);
        Assert.All(Inv.Overflow(packed, Sheet()), k => Assert.InRange(k, 60, 60 + 100 - 1));
        Assert.Equal(40, Inv.BackpackGrid(packed, Sheet()).Used);
    }

    [Fact]
    public void An_old_stash_is_repacked_the_same_way()
    {
        var stash = new StashState { Slots = Holds((0, "rocket_launcher"), (1, "plate_carrier")).Backpack };

        var packed = Inv.RepackStash(stash, Inv.StashCells([Sheet()]));

        Assert.Equal([0, Key(4, 0)], packed.Slots.Keys);
    }
}
