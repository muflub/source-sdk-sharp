using System.Collections.Immutable;

using TF2.Descent.Rules;
using TF2.Descent.Rules.Hero;
using TF2.Descent.Rules.Inventory;
using TF2.Descent.Rules.Items;
using TF2.Descent.Rules.Skills;
using Xunit;
using static TF2.Descent.Tests.Items.ItemFixtures;

namespace TF2.Descent.Tests.Hero;

/// <summary>
/// The sheet with a change applied (<see cref="SheetPreviews"/>): the stats an equip or staged
/// points would give, by the rules that compute the real sheet; a change the rules refuse
/// previews as none, the refusal named.
/// </summary>
public sealed class SheetPreviewTests
{
    private static readonly TF2DescentRules R = NewRules();
    private static readonly RolledAffix Brawn8 = new("of_brawn", 10000);       // +8 Brawn
    private static readonly Contribution[] NoOthers = [];

    private static ImmutableSortedDictionary<string, Held> Worn(params (string Slot, ItemInstance Item)[] items)
    {
        var d = ImmutableSortedDictionary<string, Held>.Empty.WithComparers(StringComparer.Ordinal);
        long id = 1;
        foreach (var (slot, item) in items)
            d = d.Add(slot, new Held(id++, item));
        return d;
    }

    [Fact]
    public void An_item_into_an_empty_slot_raises_what_it_grants_and_replaces_nothing()
    {
        var sheet = Soldier(R, brawn: 30);
        var p = R.Previews.Preview(sheet, Worn(), NoOthers, SheetChange.Equipping(Item("helmet", 1, 20, Brawn8)));

        Assert.Null(p.Refusal);
        Assert.Equal("hat", p.Slot);
        Assert.Null(p.Replaced);
        Assert.Equal(p.Before.Now("brawn") + 8, p.After.Now("brawn"), 6);
        Assert.Equal(p.Before.Armour + 14, p.After.Armour, 6);
    }

    [Fact]
    public void A_weaker_item_over_a_stronger_one_lowers_the_stats_and_names_the_one_replaced()
    {
        var sheet = Soldier(R, brawn: 30);
        var strong = Item("helmet", 1, 20, Brawn8);
        var p = R.Previews.Preview(sheet, Worn(("hat", strong)), NoOthers, SheetChange.Equipping(Item("cap", 0, 5)));

        Assert.Null(p.Refusal);
        Assert.Equal("hat", p.Slot);
        Assert.Same(strong, p.Replaced);
        Assert.Equal(p.Before.Now("brawn") - 8, p.After.Now("brawn"), 6);
        Assert.Equal(p.Before.Armour - 8, p.After.Armour, 6);        // 14 off, 6 on
    }

    [Fact]
    public void An_unmet_requirement_is_the_rules_refusal_and_changes_nothing()
    {
        var sheet = Soldier(R, brawn: 34);
        var p = R.Previews.Preview(sheet, Worn(), NoOthers, SheetChange.Equipping(Item("black_box", 2, 20)));

        Assert.Equal(InventoryRefusals.Requirement, p.Refusal);
        Assert.Equal("primary", p.Slot);
        Assert.Same(p.Before, p.After);
    }

    [Fact]
    public void Every_slot_refusal_of_the_inventory_is_previewed_as_refused()
    {
        var sheet = Soldier(R, level: 5, brawn: 40);
        var p = R.Previews.Preview(sheet, Worn(), NoOthers, SheetChange.Equipping(Item("war_helm", 1, 20)));   // level 20

        Assert.Equal(InventoryRefusals.Level, p.Refusal);
        Assert.Same(p.Before, p.After);
    }

    [Fact]
    public void A_broken_item_equips_counting_for_nothing_so_the_replaced_items_stats_go()
    {
        var sheet = Soldier(R, brawn: 30);
        var broken = Item("helmet", 1, 20, Brawn8) with { Durability = 0 };
        var p = R.Previews.Preview(sheet, Worn(("hat", Item("cap", 0, 5))), NoOthers, SheetChange.Equipping(broken));

        Assert.Null(p.Refusal);
        Assert.Equal(SourceState.Broken, p.Placed!.State);
        Assert.Equal(p.Before.Armour - 6, p.After.Armour, 6);
        Assert.Equal(p.Before.Now("brawn"), p.After.Now("brawn"), 6);
    }

    [Fact]
    public void A_trinket_takes_the_first_free_trinket_slot()
    {
        var sheet = Soldier(R, brawn: 30);
        var tags = Item("dog_tags", 0, 5);
        var p = R.Previews.Preview(sheet, Worn(("trinket1", tags)), NoOthers, SheetChange.Equipping(Item("dog_tags", 0, 5)));

        Assert.Equal("trinket2", p.Slot);
        Assert.Null(p.Replaced);
        Assert.Equal(p.Before.MaxLife + 5, p.After.MaxLife, 6);
    }

    [Fact]
    public void Before_is_the_live_sheets_stats_from_the_same_contributions()
    {
        var sheet = Soldier(R, brawn: 30);
        var worn = Worn(("hat", Item("helmet", 1, 20, Brawn8)));
        var skill = new Contribution("armour", 5, new ContributionSource(SourceKind.Skill, "tough"));
        var live = R.Heroes.Stats(sheet, [skill, .. R.ItemRules.Equipment.Resolve(sheet, [new EquippedItem("hat", worn["hat"].Item)]).Contributions]);

        var p = R.Previews.Preview(sheet, worn, [skill], new SheetChange());

        Assert.Equal(live.Armour, p.Before.Armour, 6);
        Assert.Equal(live.Now("brawn"), p.Before.Now("brawn"), 6);
        Assert.Equal(p.Before.Armour, p.After.Armour, 6);
    }

    [Fact]
    public void Staged_points_raise_the_attribute_and_what_it_buys_as_spending_them_would()
    {
        var sheet = Soldier(R, aim: 20) with { AttributePoints = 10 };
        var p = R.Previews.Preview(sheet, Worn(), NoOthers, SheetChange.Spend(new Dictionary<string, int> { ["aim"] = 10 }));
        var spent = R.Heroes.Stats(R.Heroes.Spend(sheet, "aim", 10).Sheet);

        Assert.Null(p.Refusal);
        Assert.Equal(p.Before.Now("aim") + 10, p.After.Now("aim"), 6);
        Assert.Equal(p.Before.Armour + 2, p.After.Armour, 6);                 // aim: +0.2 armour a point
        Assert.Equal(spent.CritChance, p.After.CritChance, 9);
        Assert.Equal(spent.MaxLife, p.After.MaxLife, 6);
    }

    [Fact]
    public void Staging_more_points_than_held_spends_what_the_rules_spend()
    {
        var sheet = Soldier(R, aim: 20) with { AttributePoints = 2 };
        var p = R.Previews.Preview(sheet, Worn(), NoOthers, SheetChange.Spend(new Dictionary<string, int> { ["aim"] = 5 }));

        Assert.Null(p.Refusal);
        Assert.Equal(p.Before.Now("aim") + 2, p.After.Now("aim"), 6);
    }

    [Fact]
    public void Staging_with_no_points_is_the_spends_refusal_and_changes_nothing()
    {
        var sheet = Soldier(R) with { AttributePoints = 0 };
        var p = R.Previews.Preview(sheet, Worn(), NoOthers, SheetChange.Spend(new Dictionary<string, int> { ["aim"] = 5 }));

        Assert.Equal(nameof(SpendRefusal.NoPoints), p.Refusal);
        Assert.Same(p.Before, p.After);
    }

    [Fact]
    public void Staged_points_can_meet_the_requirement_an_equip_previews_against()
    {
        var sheet = Soldier(R, brawn: 30) with { AttributePoints = 5 };
        var change = new SheetChange { Staged = new Dictionary<string, int> { ["brawn"] = 5 }, Equip = Item("black_box", 2, 20) };

        var p = R.Previews.Preview(sheet, Worn(), NoOthers, change);

        Assert.Null(p.Refusal);
        Assert.Equal(SourceState.Active, p.Placed!.State);
    }

    //-------------------------------------------------------------------------
    // Taking a worn item off (the worn item tooltip's "if removed", 2026-12-06)
    //-------------------------------------------------------------------------

    [Fact]
    public void Taking_a_worn_item_off_loses_what_it_grants()
    {
        var sheet = Soldier(R, brawn: 30);
        var helmet = Item("helmet", 1, 20, Brawn8);
        var p = R.Previews.Preview(sheet, Worn(("hat", helmet)), NoOthers, SheetChange.Removing("hat"));

        Assert.Null(p.Refusal);
        Assert.Equal("hat", p.Slot);
        Assert.Same(helmet, p.Replaced);
        Assert.Equal(p.Before.Now("brawn") - 8, p.After.Now("brawn"), 6);
        Assert.Equal(p.Before.Armour - 14, p.After.Armour, 6);
    }

    [Fact]
    public void Taking_off_an_empty_slot_is_refused_as_no_item()
    {
        var p = R.Previews.Preview(Soldier(R), Worn(), NoOthers, SheetChange.Removing("hat"));

        Assert.Equal(InventoryRefusals.NoItem, p.Refusal);
        Assert.Same(p.Before, p.After);
    }

    //-------------------------------------------------------------------------
    // One more rank of a skill (the skill tooltip's "next rank", 2026-12-06)
    //-------------------------------------------------------------------------

    private static IReadOnlyList<Contribution> SkillsOf(HeroSheet sheet) => R.Skills.Contributions(sheet, SkillBonuses.None);

    [Fact]
    public void A_skill_rank_spends_a_point_as_buying_it_would_and_its_passives_count_after()
    {
        var sheet = Soldier(R) with { SkillPoints = 1 };
        var p = R.Previews.Preview(sheet, Worn(), SkillsOf(sheet), SheetChange.Learning("marksmanship"), SkillsOf);

        Assert.Null(p.Refusal);
        Assert.Equal(1, p.SheetAfter.SkillRanks["marksmanship"]);
        Assert.Equal(0, p.SheetAfter.SkillPoints);
        Assert.Equal(p.Before.Total("damage_weapon_pct") + 5, p.After.Total("damage_weapon_pct"), 6);   // marksmanship: +5 a rank
    }

    [Fact]
    public void With_no_point_to_spend_the_next_rank_still_previews()
    {
        var sheet = Soldier(R) with { SkillPoints = 0 };
        var p = R.Previews.Preview(sheet, Worn(), SkillsOf(sheet), SheetChange.Learning("marksmanship"), SkillsOf);

        Assert.Null(p.Refusal);
        Assert.Equal(p.Before.Total("damage_weapon_pct") + 5, p.After.Total("damage_weapon_pct"), 6);
    }

    [Fact]
    public void A_skill_rank_the_rules_refuse_for_the_level_changes_nothing()
    {
        var sheet = Soldier(R, level: 1) with { SkillPoints = 1 };
        var p = R.Previews.Preview(sheet, Worn(), NoOthers, SheetChange.Learning("rain_of_freedom"), SkillsOf);   // tier 4

        Assert.Equal(nameof(BuyRefusal.BelowLevel), p.Refusal);
        Assert.Same(p.Before, p.After);
    }

    [Fact]
    public void A_skills_numbers_at_a_rank_are_its_effects_at_that_rank_and_zero_at_rank_0()
    {
        var sheet = Soldier(R);
        var stats = R.Heroes.Stats(sheet, NoOthers);

        Assert.Equal(["damage_weapon_pct", "spread_pct", "projectile_speed_pct"], SkillRules.StatsOf(R.Skills.Skill("marksmanship")));
        Assert.Equal([0.0, 0.0, 0.0], R.Skills.NumbersAt(sheet, stats, "marksmanship", 0).Stats);
        Assert.Equal([5.0, -4.0, 3.0], R.Skills.NumbersAt(sheet, stats, "marksmanship", 1).Stats);
        Assert.Equal([10.0, -8.0, 6.0], R.Skills.NumbersAt(sheet, stats, "marksmanship", 2).Stats);
    }

    [Fact]
    public void An_action_skills_numbers_are_its_cost_cooldown_and_damage_as_a_cast_resolves_them()
    {
        var sheet = Soldier(R) with { SkillRanks = Soldier(R).SkillRanks.SetItem("rain_of_freedom", 2) };
        var stats = R.Heroes.Stats(sheet, NoOthers);
        var cast = R.Skills.Resolve(sheet, stats, SkillBonuses.None, "rain_of_freedom");

        var n = R.Skills.NumbersAt(sheet, stats, "rain_of_freedom", 2);

        Assert.Equal((cast.ManaCost, cast.Cooldown, cast.Damaging!["damage"]), (n.ManaCost, n.Cooldown, n.Damage));
        Assert.True(n.Damage > 0);
    }
}
