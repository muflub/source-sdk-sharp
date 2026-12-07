using System.Collections.Immutable;
using SourceSharp.Host.Contracts;
using TF2.Descent.Rules;
using TF2.Descent.Rules.Hero;
using TF2.Descent.Rules.Inventory;
using TF2.Descent.Rules.Items;
using Xunit;
using static TF2.Descent.Tests.Items.ItemFixtures;

namespace TF2.Descent.Tests.Inventory;

/// <summary>
/// The inventory (plan_descent_logic RU5; plan_tf2_rpg 2d; R13, D4): capacity derived from skill
/// ranks and never stored, overflow that is withdraw-only and never lost, the equip rules, the
/// belt, stacks, the stash, and vendors' buy, sell and buy-back.
/// </summary>
public sealed class InventoryTests
{
    private static readonly TF2DescentRules R = NewRules();
    private static InventoryRules Inv => R.Inventory;
    private static readonly StashState NoStash = new();

    private static HeroSheet Sheet(int pockets = 0, int storage = 0, int level = 30, int brawn = 20, int aim = 20)
    {
        var s = Soldier(R, level, brawn, aim);
        return s with { SkillRanks = s.SkillRanks.SetItem("deep_pockets", pockets).SetItem("storage_plan", storage) };
    }

    private static long _ids;
    private static Held New(ItemInstance item) => new(Interlocked.Increment(ref _ids), item);
    private static Held Gear(string baseId = "shovel", int tier = 0, int level = 20) =>
        New(R.ItemRules.Roller.Roll(Ctx(tier, level, table: "base:" + baseId, source: "craft"), (ulong)Interlocked.Increment(ref _ids)));
    private static Held Stack(string baseId, int count) => New(R.ItemRules.Roller.Roll(Ctx(0, 1, table: "base:" + baseId, source: "craft"), 1) with { Count = count });
    private static Held Kit(string baseId) => New(R.ItemRules.Roller.Roll(Ctx(0, 1, table: "base:" + baseId, source: StartingKitRow.Source), 1));

    /// <summary>Shovels (1x3) picked up until the next is refused: no shovel fits any more.</summary>
    private static HeroInventory FillFull(HeroInventory hero, HeroSheet sheet)
    {
        int n = 0;
        while (Inv.Pickup(hero, NoStash, sheet, Gear()) is { Ok: true } r)
        {
            hero = r.Hero;
            n++;
        }
        Assert.True(n > 0 || hero.Backpack.Count > 0, "the stimulus: the backpack holds shovels");
        return hero;
    }

    private static HeroInventory Holds(params (int Key, Held Item)[] items) =>
        new() { Backpack = ImmutableSortedDictionary.CreateRange(items.Select(i => new KeyValuePair<int, Held>(i.Key, i.Item))) };

    private static HeroInventory Fill(HeroInventory hero, HeroSheet sheet, int count)
    {
        for (int i = 0; i < count; i++)
        {
            var r = Inv.Pickup(hero, NoStash, sheet, Gear());
            Assert.True(r.Ok, r.Refusal);
            hero = r.Hero;
        }
        return hero;
    }

    //-------------------------------------------------------------------------
    // Capacity (R13, D4)
    //-------------------------------------------------------------------------

    [Fact]
    public void The_backpack_is_10_wide_and_6_rows_at_rank_0_and_20_rows_at_rank_7()
    {
        Assert.Equal(10, Inv.BackpackColumns);
        Assert.Equal(60, Inv.BackpackCells(Sheet(pockets: 0)));
        Assert.Equal(200, Inv.BackpackCells(Sheet(pockets: 7)));
    }

    [Fact]
    public void Each_deep_pockets_rank_adds_exactly_two_rows_and_ranks_past_the_last_add_nothing()
    {
        for (int rank = 0; rank < 7; rank++)
            Assert.Equal(20, Inv.BackpackCells(Sheet(pockets: rank + 1)) - Inv.BackpackCells(Sheet(pockets: rank)));
        Assert.Equal(200, Inv.BackpackCells(Sheet(pockets: 9)));
    }

    [Fact]
    public void The_stash_is_10_wide_and_12_rows_at_rank_0_and_57_at_rank_5_each_rank_adding_9()
    {
        Assert.Equal(10, Inv.StashColumns);
        Assert.Equal(120, Inv.StashCells([Sheet(storage: 0)]));
        Assert.Equal(570, Inv.StashCells([Sheet(storage: 5)]));
        for (int rank = 0; rank < 5; rank++)
            Assert.Equal(90, Inv.StashCells([Sheet(storage: rank + 1)]) - Inv.StashCells([Sheet(storage: rank)]));
    }

    [Fact]
    public void The_stash_holds_what_the_highest_storage_plan_rank_among_living_characters_buys()
    {
        Assert.Equal(120 + 90 * 4, Inv.StashCells([Sheet(storage: 2), Sheet(storage: 4), Sheet(storage: 1)]));
        Assert.Equal(120 + 90 * 2, Inv.StashCells([Sheet(storage: 2), Sheet(storage: 4) with { Fallen = true }]));
        Assert.Equal(120, Inv.StashCells([]));
    }

    /// <summary>
    /// How many items of the gear a hero finds (drawn by drop weight) a grid holds, packed at the
    /// first fit until twenty in a row find no place: the mean over <paramref name="trials"/> seeded fills.
    /// </summary>
    private static double Holds(int cells, int columns, int trials)
    {
        var gear = R.Content.ItemBases.Rows.Where(b => b.IsGear && b.DropWeight > 0).ToList();
        int total = gear.Sum(b => b.DropWeight);
        var rng = SeededRandom.For((ulong)cells, "grid capacity");
        long held = 0;
        for (int t = 0; t < trials; t++)
        {
            var grid = new InventoryGrid(columns, cells);
            for (int misses = 0, id = 0; misses < 20; )
            {
                int roll = rng.Below(total);
                var b = gear.First(g => (roll -= g.DropWeight) < 0);
                var size = Inv.SizeOf(b.Id);
                int at = grid.FirstFit(size);
                if (at < 0)
                {
                    misses++;
                    continue;
                }
                grid.Add(at, size, ++id);
                held++;
            }
        }
        return held / (double)trials;
    }

    /// <summary>
    /// Each rank's grid holds at least the slots it held before sizes (12 + 4 a rank; 20 + 16 a
    /// rank) of the gear a hero finds (decision 2 of 2026-12-06), and the backpack's rank 0 not
    /// much more (the economy model's gates were measured at 12).
    /// </summary>
    [Fact]
    public void Each_ranks_grid_holds_at_least_the_slots_it_held_before_sizes()
    {
        for (int rank = 0; rank <= 7; rank++)
        {
            double held = Holds(Inv.BackpackCells(Sheet(pockets: rank)), Inv.BackpackColumns, 100);
            Assert.True(held >= 12 + 4 * rank, $"backpack rank {rank}: {held:F1}");
        }
        for (int rank = 0; rank <= 5; rank++)
        {
            double held = Holds(Inv.StashCells([Sheet(storage: rank)]), Inv.StashColumns, 30);
            Assert.True(held >= 20 + 16 * rank, $"stash rank {rank}: {held:F1}");
        }
        Assert.InRange(Holds(Inv.BackpackCells(Sheet()), Inv.BackpackColumns, 100), 12, 15);
    }

    [Fact]
    public void The_host_members_are_the_grids_cells_and_the_withdraw_only_keys_past_them()
    {
        var sheet = R.SheetCodec.Write(Sheet(pockets: 3, storage: 2));
        var other = R.SheetCodec.Write(Sheet(storage: 4));

        Assert.Equal(120 + 100, R.BackpackSlots(sheet));
        Assert.Equal(480 + 100, R.StashSlots([sheet, other]));
    }

    //-------------------------------------------------------------------------
    // Shrinking never destroys (withdraw-only overflow)
    //-------------------------------------------------------------------------

    [Fact]
    public void A_respec_that_shrinks_the_backpack_leaves_its_overflow_withdraw_only_and_loses_nothing()
    {
        var big = Sheet(pockets: 7);
        var hero = FillFull(new HeroInventory(), big);                           // 6 shovels a column, 60
        var small = R.Heroes.Respec(big).Sheet;

        Assert.Equal(60, Inv.BackpackCells(small));
        Assert.Equal(60, hero.Backpack.Count);                                    // nothing lost
        Assert.Equal(40, Inv.Overflow(hero, small).Count);                         // two a column stay on the grid
        Assert.Equal(InventoryRefusals.BackpackFull, Inv.Pickup(hero, NoStash, small, Gear()).Refusal);
        Assert.Equal(InventoryRefusals.WithdrawOnly, Inv.Move(hero, NoStash, small, 0, 80).Refusal);
    }

    [Fact]
    public void An_item_in_a_withdraw_only_place_can_be_dropped_sold_deposited_or_moved_onto_the_grid()
    {
        var small = Sheet(pockets: 0);                   // 60 cells: key 90 is off the grid
        var hero = Holds((0, Gear()), (90, Gear()));

        Assert.Equal([90], Inv.Overflow(hero, small));
        Assert.True(Inv.Drop(hero, NoStash, 90).Ok);
        Assert.True(Inv.Sell(hero, NoStash, 90, 5).Ok);
        Assert.True(Inv.Deposit(hero, NoStash, 120, 90).Ok);
        var moved = Inv.Move(hero, NoStash, small, 90, 1);
        Assert.True(moved.Ok, moved.Refusal);
        Assert.Empty(Inv.Overflow(moved.Hero, small));
    }

    [Fact]
    public void An_item_reaching_past_the_last_row_is_withdraw_only_and_keeps_its_cells_taken()
    {
        var small = Sheet(pockets: 0);                   // 6 rows: a shovel at row 4 reaches row 6
        var hero = Holds((40, Gear()));

        Assert.Equal([40], Inv.Overflow(hero, small));
        Assert.Equal(hero.Backpack[40].Id, Inv.BackpackGrid(hero, small).OwnerOf(50));
        Assert.Null(Inv.BackpackGrid(hero, small).OwnerOf(51));   // the control: the cell beside it is free
        Assert.Empty(Inv.Overflow(hero, Sheet(pockets: 1)));   // the grid grown back: it fits again
    }

    [Fact]
    public void A_swap_never_puts_an_item_into_a_withdraw_only_place()
    {
        var hero = Holds((0, Gear()), (90, Gear()));

        Assert.Equal(InventoryRefusals.WithdrawOnly, Inv.Move(hero, NoStash, Sheet(pockets: 0), 90, 0).Refusal);
        Assert.True(Inv.Move(hero, NoStash, Sheet(pockets: 3), 90, 0).Ok);   // the control: on a grid that holds a shovel at key 90, they swap
    }

    [Fact]
    public void A_shrunk_stash_keeps_its_overflow_withdraw_only()
    {
        var stash = new StashState();
        int bigCap = Inv.StashCells([Sheet(storage: 1)]);              // 21 rows: 7 shovels a column, 70
        while (stash.Slots.Count < 70)
        {
            var hero = FillFull(new HeroInventory(), Sheet(pockets: 7));
            foreach (int key in hero.Backpack.Keys.ToList())
            {
                var r = Inv.Deposit(hero, stash, bigCap, key);
                if (!r.Ok)
                    break;
                (hero, stash) = (r.Hero, r.Stash);
            }
        }
        int smallCap = Inv.StashCells([Sheet(storage: 1) with { Fallen = true }]);   // the only planner fell: 12 rows

        Assert.Equal(70, stash.Slots.Count);
        Assert.Equal(30, Inv.StashOverflow(stash, smallCap).Count);   // four a column stay on the grid
        var full = FillFull(new HeroInventory(), Sheet());
        int any = full.Backpack.Keys.First();
        Assert.Equal(InventoryRefusals.StashFull, Inv.Deposit(full, stash, smallCap, any).Refusal);
        Assert.True(Inv.Withdraw(Inv.Drop(full, stash, any).Hero, stash, Sheet(), Inv.StashOverflow(stash, smallCap)[0]).Ok);
    }

    //-------------------------------------------------------------------------
    // Equip
    //-------------------------------------------------------------------------

    private static (HeroInventory Hero, int Slot) Holding(ItemInstance item)
    {
        var r = Inv.Pickup(new HeroInventory(), NoStash, Sheet(), New(item));
        return (r.Hero, 0);
    }

    private static string? Equip(ItemInstance item, string slot, HeroSheet? sheet = null)
    {
        var (hero, from) = Holding(item);
        return Inv.Equip(hero, NoStash, sheet ?? Sheet(), from, slot).Refusal;
    }

    [Fact]
    public void Equip_puts_the_item_on_and_the_replaced_one_where_it_came_from()
    {
        var hero = Fill(new HeroInventory(), Sheet(), 2);   // keys 0 and 30: a shovel is three rows tall
        hero = Inv.Equip(hero, NoStash, Sheet(), 0, "melee").Hero;
        long second = hero.Backpack[30].Id;

        var r = Inv.Equip(hero, NoStash, Sheet(), 30, "melee");

        Assert.True(r.Ok);
        Assert.Equal(second, r.Hero.Equipped["melee"].Id);
        Assert.True(r.Hero.Backpack.ContainsKey(30));
        Assert.Equal(2, r.Hero.Items.Count());
    }

    [Fact]
    public void Equip_refuses_a_base_that_does_not_fit_the_slot()
    {
        Assert.Equal(InventoryRefusals.WrongSlot, Equip(Gear("shovel").Item, "primary"));
        Assert.Equal(InventoryRefusals.WrongSlot, Equip(Stack("scrap", 3).Item, "primary"));
        Assert.Null(Equip(Gear("dog_tags").Item, "trinket2"));
    }

    [Fact]
    public void Equip_refuses_another_classes_item()
    {
        Assert.Equal(InventoryRefusals.WrongClass, Equip(Gear("bat").Item, "melee"));
    }

    [Fact]
    public void Equip_refuses_a_base_above_the_heros_level()
    {
        Assert.Equal(InventoryRefusals.Level, Equip(Gear("black_box").Item, "primary", Sheet(level: 8, brawn: 50)));
    }

    [Fact]
    public void Equip_refuses_an_unidentified_item()
    {
        var hidden = R.ItemRules.Roller.Roll(Ctx(2, 20, table: "base:shovel"), 4);

        Assert.False(hidden.Identified);
        Assert.Equal(InventoryRefusals.Unidentified, Equip(hidden, "melee"));
    }

    [Fact]
    public void Equip_refuses_an_unusable_item()
    {
        Assert.Equal(InventoryRefusals.Unusable, Equip(Gear("shovel").Item with { Durability = 0, MaxDurability = 0 }, "melee"));
    }

    [Fact]
    public void Equip_refuses_an_unmet_requirement_and_takes_it_once_met()
    {
        Assert.Equal(InventoryRefusals.Requirement, Equip(Gear("black_box").Item, "primary", Sheet(brawn: 34)));
        Assert.Null(Equip(Gear("black_box").Item, "primary", Sheet(brawn: 35)));
    }

    //-------------------------------------------------------------------------
    // A corpse recovered (WO5's walk back)
    //-------------------------------------------------------------------------

    [Fact]
    public void A_recovered_item_whose_requirement_no_longer_holds_goes_to_the_backpack()
    {
        var box = Gear("black_box");
        var corpse = new[] { new CorpseItem(box, Equipped: "primary") };

        var short_ = Inv.Recover(new HeroInventory(), Sheet(brawn: 34), corpse);
        var met = Inv.Recover(new HeroInventory(), Sheet(brawn: 35), corpse);

        Assert.Equal(box.Id, met.Hero.Equipped["primary"].Id);   // the control: met, it goes back on
        Assert.Empty(short_.Hero.Equipped);
        Assert.Equal(box.Id, Assert.Single(short_.Hero.Backpack).Value.Id);
    }

    [Fact]
    public void A_recovered_potion_whose_belt_slot_is_taken_goes_to_the_backpack()
    {
        var mine = Stack("health_small", 1);
        var taken = new HeroInventory { Belt = ImmutableSortedDictionary<int, Held>.Empty.Add(0, Stack("mana_small", 1)) };

        var r = Inv.Recover(taken, Sheet(), [new CorpseItem(mine, Belt: 0)]);

        Assert.Equal(mine.Id, Assert.Single(r.Hero.Backpack).Value.Id);
        Assert.Equal((0, 1), (r.Belted, r.Packed));
    }

    /// <summary>
    /// A death gives the starting kit (plan L26), so the slots a corpse's items come back to hold
    /// kit items: the corpse's worn item takes its slot back and the kit item goes to the backpack,
    /// in the slot the corpse's item would have taken (this lane's rule).
    /// </summary>
    [Fact]
    public void A_recovered_worn_item_takes_its_slot_back_from_a_starting_kit_item()
    {
        var kit = Kit("shovel");
        var hero = new HeroInventory { Equipped = ImmutableSortedDictionary<string, Held>.Empty.WithComparers(StringComparer.Ordinal).Add("melee", kit) };
        var mine = Gear("shovel");

        var r = Inv.Recover(hero, Sheet(), [new CorpseItem(mine, Equipped: "melee")]);

        Assert.Equal(mine.Id, r.Hero.Equipped["melee"].Id);
        Assert.Equal(kit.Id, Assert.Single(r.Hero.Backpack).Value.Id);
        Assert.Equal((1, 0), (r.Equipped, r.Packed));
    }

    [Fact]
    public void A_recovered_potion_takes_its_belt_slot_back_from_a_starting_kit_potion()
    {
        var kit = Kit("mana_small");
        var hero = new HeroInventory { Belt = ImmutableSortedDictionary<int, Held>.Empty.Add(0, kit) };
        var mine = Stack("health_small", 1);

        var r = Inv.Recover(hero, Sheet(), [new CorpseItem(mine, Belt: 0)]);

        Assert.Equal(mine.Id, r.Hero.Belt[0].Id);
        Assert.Equal(kit.Id, Assert.Single(r.Hero.Backpack).Value.Id);
        Assert.Equal((1, 0), (r.Belted, r.Packed));
    }

    [Fact]
    public void A_worn_item_whose_requirement_no_longer_holds_leaves_the_kit_item_in_its_slot()
    {
        var kit = Kit("rocket_launcher");
        var hero = new HeroInventory { Equipped = ImmutableSortedDictionary<string, Held>.Empty.WithComparers(StringComparer.Ordinal).Add("primary", kit) };
        var box = Gear("black_box");

        var r = Inv.Recover(hero, Sheet(brawn: 34), [new CorpseItem(box, Equipped: "primary")]);

        Assert.Equal(kit.Id, r.Hero.Equipped["primary"].Id);
        Assert.Equal(box.Id, Assert.Single(r.Hero.Backpack).Value.Id);
    }

    [Fact]
    public void A_worn_item_a_full_backpack_cannot_take_leaves_the_kit_item_in_its_slot()
    {
        var kit = Kit("shovel");
        var full = FillFull(new HeroInventory(), Sheet());
        var hero = full with { Equipped = full.Equipped.Add("melee", kit) };
        var worn = new CorpseItem(Gear("shovel"), Equipped: "melee");

        var r = Inv.Recover(hero, Sheet(), [worn]);

        Assert.Equal(kit.Id, r.Hero.Equipped["melee"].Id);
        Assert.Equal([worn], r.Left);
    }

    [Fact]
    public void What_a_full_backpack_cannot_take_stays_on_the_corpse_with_its_place()
    {
        var hero = FillFull(new HeroInventory(), Sheet());
        var worn = new CorpseItem(Gear("shovel"), Equipped: "melee");
        var loose = new CorpseItem(Gear("shovel"));

        var r = Inv.Recover(hero, Sheet(), [worn, loose]);

        Assert.Equal(worn.Item.Id, r.Hero.Equipped["melee"].Id);
        Assert.Equal([loose], r.Left);
    }

    [Fact]
    public void A_broken_item_can_be_equipped_and_stays_broken()
    {
        Assert.Null(Equip(Gear("shovel").Item with { Durability = 0 }, "melee"));
    }

    [Fact]
    public void Unequip_needs_a_free_slot()
    {
        var hero = Fill(new HeroInventory(), Sheet(), 1);
        hero = Inv.Equip(hero, NoStash, Sheet(), 0, "melee").Hero;
        hero = FillFull(hero, Sheet());

        Assert.Equal(InventoryRefusals.BackpackFull, Inv.Unequip(hero, NoStash, Sheet(), "melee").Refusal);
        Assert.True(Inv.Unequip(Inv.Drop(hero, NoStash, hero.Backpack.Keys.Last()).Hero, NoStash, Sheet(), "melee").Ok);
    }

    //-------------------------------------------------------------------------
    // Belt, stacks
    //-------------------------------------------------------------------------

    [Fact]
    public void The_belt_holds_four_potions_and_nothing_else()
    {
        var hero = new HeroInventory();
        for (int i = 0; i < 5; i++)
            hero = Inv.Pickup(hero, NoStash, Sheet(), Stack("health_small", 1)).Hero;
        var potions = hero.Backpack.Keys.ToList();
        hero = Inv.Pickup(hero, NoStash, Sheet(), Gear()).Hero;
        int gear = hero.Backpack.Keys.Except(potions).Single();

        for (int i = 0; i < 4; i++)
            hero = Inv.ToBelt(hero, NoStash, potions[i], i).Hero;

        Assert.Equal(4, hero.Belt.Count);
        Assert.Equal(InventoryRefusals.NoSuchSlot, Inv.ToBelt(hero, NoStash, potions[4], 4).Refusal);
        // The same potion on an occupied slot merges into its stack (HE8); another kind is refused (BeltRulesTests).
        Assert.Equal(2, Inv.ToBelt(hero, NoStash, potions[4], 0).Hero.Belt[0].Item.Count);
        Assert.Equal(InventoryRefusals.NotAPotion, Inv.ToBelt(Inv.FromBelt(hero, NoStash, Sheet(), 0).Hero, NoStash, gear, 0).Refusal);
    }

    [Fact]
    public void Stacks_merge_up_to_100_and_the_rest_stays()
    {
        var hero = Inv.Pickup(new HeroInventory(), NoStash, Sheet(), Stack("scrap", 70)).Hero;
        hero = Inv.Pickup(hero, NoStash, Sheet(), Stack("scrap", 50)).Hero;

        var r = Inv.Stack(hero, NoStash, Sheet(), 10, 0);   // one cell each: keys 0 and 10, down the first column

        Assert.True(r.Ok);
        Assert.Equal((100, 20), (r.Hero.Backpack[0].Item.Count, r.Hero.Backpack[10].Item.Count));
        Assert.Equal(InventoryRefusals.NotStackable, Inv.Stack(r.Hero, NoStash, Sheet(), 10, 0).Refusal);
    }

    [Fact]
    public void Gear_and_different_metals_do_not_stack()
    {
        var hero = Inv.Pickup(new HeroInventory(), NoStash, Sheet(), Stack("scrap", 1)).Hero;
        hero = Inv.Pickup(hero, NoStash, Sheet(), Stack("reclaimed", 1)).Hero;
        hero = Fill(hero, Sheet(), 2);   // under the metals (key 20), then the next column (key 1)

        Assert.Equal(InventoryRefusals.NotStackable, Inv.Stack(hero, NoStash, Sheet(), 10, 0).Refusal);
        Assert.Equal(InventoryRefusals.NotStackable, Inv.Stack(hero, NoStash, Sheet(), 1, 20).Refusal);
    }

    //-------------------------------------------------------------------------
    // Vendors
    //-------------------------------------------------------------------------

    [Fact]
    public void Buying_needs_the_australium_and_a_free_slot()
    {
        var item = Gear();
        long price = R.Pricing.Price(item.Item, PriceKind.Buy);
        var rich = new HeroInventory { Australium = price };

        var bought = Inv.Buy(rich, NoStash, Sheet(), item, price);

        Assert.True(bought.Ok);
        Assert.Equal(0, bought.Hero.Australium);
        Assert.Equal(InventoryRefusals.NotEnoughAustralium, Inv.Buy(rich with { Australium = price - 1 }, NoStash, Sheet(), item, price).Refusal);
        Assert.Equal(InventoryRefusals.BackpackFull, Inv.Buy(FillFull(rich, Sheet()), NoStash, Sheet(), item, price).Refusal);
    }

    [Fact]
    public void A_sale_pays_the_sell_price_and_the_vendor_keeps_the_item_for_buy_back_at_that_price()
    {
        var hero = Fill(new HeroInventory(), Sheet(), 1);
        var item = hero.Backpack[0];
        long sell = R.Pricing.Price(item.Item, PriceKind.Sell);

        var sold = Inv.Sell(hero, NoStash, 0, sell);
        var back = Inv.BuyBack(sold.Hero, NoStash, Sheet(), 0, sell);

        Assert.Equal(sell, sold.Hero.Australium);
        Assert.Equal(item.Id, Assert.Single(sold.Hero.BuyBack).Id);
        Assert.True(back.Ok);
        Assert.Equal((0L, item.Id), (back.Hero.Australium, back.Hero.Backpack.Values.Single().Id));
    }

    [Fact]
    public void Buy_back_keeps_the_last_six_sales_and_the_oldest_leaves()
    {
        var hero = Fill(new HeroInventory(), Sheet(), 8);
        var keys = hero.Backpack.OrderBy(p => p.Value.Id).Select(p => p.Key).ToList();
        var ids = hero.Backpack.Values.Select(h => h.Id).Order().ToList();
        var left = new List<Held>();
        foreach (int slot in keys)
        {
            var r = Inv.Sell(hero, NoStash, slot, 1);
            hero = r.Hero;
            left.AddRange(r.Left);
        }

        Assert.Equal(ids.Skip(2), hero.BuyBack.Select(h => h.Id));
        Assert.Equal(ids.Take(2), left.Select(h => h.Id));
    }

    [Fact]
    public void A_buy_costs_at_least_what_a_sale_pays()
    {
        foreach (var tier in new[] { 0, 1, 2, 3 })
        {
            var item = R.ItemRules.Roller.Roll(Ctx(tier, 20), 5) with { Identified = true };
            Assert.True(R.Pricing.Price(item, PriceKind.Buy) >= R.Pricing.Price(item, PriceKind.Sell));
            Assert.True(R.Pricing.Price(item, PriceKind.Sell) > 0);
        }
    }

    [Fact]
    public void An_unidentified_item_sells_at_the_stock_price()
    {
        var hidden = R.ItemRules.Roller.Roll(Ctx(3, 25, table: "base:shovel"), 2);
        var stock = hidden with { Rarity = 0, Affixes = [], UnusualEffect = null, Identified = true };

        Assert.False(hidden.Identified);
        Assert.Equal(R.Pricing.Price(stock, PriceKind.Sell), R.Pricing.Price(hidden, PriceKind.Sell));
        Assert.True(R.Pricing.Price(hidden with { Identified = true }, PriceKind.Sell) > R.Pricing.Price(hidden, PriceKind.Sell));
    }

    //-------------------------------------------------------------------------
    // Crafting applied to the backpack
    //-------------------------------------------------------------------------

    [Fact]
    public void A_salvage_applied_to_the_backpack_swaps_the_item_for_its_metal_at_once()
    {
        var hero = Fill(new HeroInventory(), Sheet(), 1);
        var change = R.Salvage(R.ItemRules.Codec.ToRolled(hero.Backpack[0].Item), Ctx(0), 1);

        var r = Inv.Apply(hero, NoStash, Sheet(), [0], change, [.. change.Produced.Select((_, k) => 1000L + k)]);

        Assert.True(r.Ok);
        Assert.Equal(hero.Backpack[0].Id, Assert.Single(r.Left).Id);
        Assert.All(r.Hero.Backpack.Values, h => Assert.Equal(ItemKinds.Metal, R.Content.ItemBases[h.Item.BaseId].Kind));
    }

    [Fact]
    public void A_craft_whose_outputs_do_not_fit_is_refused_and_changes_nothing()
    {
        var hero = FillFull(new HeroInventory(), Sheet());
        hero = Inv.Drop(hero, NoStash, hero.Backpack.Keys.Last()).Hero;          // three cells free in one column
        hero = Inv.Pickup(hero, NoStash, Sheet(), Stack("refined", 4)).Hero;   // 36 units in one of them
        hero = Inv.Pickup(hero, NoStash, Sheet(), Stack("scrap", 1)).Hero;
        hero = Inv.Pickup(hero, NoStash, Sheet(), Stack("reclaimed", 1)).Hero;   // full: no shovel fits once the refined goes
        int refined = hero.Backpack.Single(p => p.Value.Item.BaseId == "refined").Key;
        var change = R.Craft("craft_item:shovel", [R.ItemRules.Codec.ToRolled(hero.Backpack[refined].Item)], Ctx(0, 20), 1);
        Assert.True(change.Produced.Count >= 2);   // the item and its change

        var r = Inv.Apply(hero, NoStash, Sheet(), [refined], change, [.. change.Produced.Select((_, k) => 2000L + k)]);

        Assert.Equal(InventoryRefusals.BackpackFull, r.Refusal);
        Assert.Same(hero, r.Hero);
    }
}
