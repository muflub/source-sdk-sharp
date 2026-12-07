using System.Text.Json.Nodes;
using TF2.Descent.Rules.Content;
using TF2.Descent.Rules.Items;
using Xunit;
using static TF2.Descent.Tests.Items.ItemFixtures;

namespace TF2.Descent.Tests.Items;

/// <summary>
/// Which class a drop is for (plan_descent_logic L34, the user's ruling of 2026-12-06: "Shouldnt
/// be limited to only the current class but weighted more towards it"): items.json's
/// <c>otherClassSharePct</c> (20) of drops, bases and uniques alike, are picked from what only
/// other classes may use, the rest from the class's own and the classless; a side with nothing
/// at the item level gives way to the other. Distribution facts roll a fixed seed set (0..N-1).
/// </summary>
public sealed class ItemDropClassTests
{
    private const int Stock = 0, Australium = 4;
    private const int Seeds = 4000;

    private static ItemRoller RollerWith(double share, Action<JsonNode>? uniques = null)
    {
        var source = Planted(ItemTables.Items, t => t["otherClassSharePct"] = share);
        if (uniques is not null)
        {
            Assert.True(source.TryRead(ItemTables.Uniques, out var bytes));
            var node = JsonNode.Parse(bytes)!;
            uniques(node);
            source = source.Set(ItemTables.Uniques, System.Text.Encoding.UTF8.GetBytes(node.ToJsonString()));
        }
        var load = new ContentLoader().Load(source);
        Assert.Empty(load.Errors);
        return new ItemRoller(load.Content);
    }

    /// <summary>The share of <paramref name="seeds"/> rolls a soldier cannot use.</summary>
    private static double OtherShare(ItemRoller roller, int tier, int seeds, out int rolled)
    {
        int other = 0;
        rolled = 0;
        for (ulong s = 0; s < (ulong)seeds; s++)
        {
            var item = roller.Roll(Ctx(tier, itemLevel: 20), s);
            rolled++;
            if (!Rules.Content.ItemBases[item.BaseId].AllowsClass("soldier")) other++;
        }
        return (double)other / rolled;
    }

    private static readonly TF2.Descent.Rules.TF2DescentRules Rules = NewRules();

    /// <summary>A scout unique (a scattergun at level 20) beside the shipped two, which are the soldier's.</summary>
    private static void AddScoutUnique(JsonNode uniques) =>
        uniques.AsArray().Add(new JsonObject
        {
            ["id"] = "test_scout_unique", ["name"] = "Test Scout Unique", ["base"] = "scattergun", ["level"] = 20, ["weight"] = 2,
            ["affixes"] = new JsonArray(new JsonObject { ["affix"] = "devastating", ["roll"] = 1 }),
        });

    [Fact]
    public void The_shipped_share_of_drops_for_other_classes_is_20_percent()
    {
        Assert.Equal(20, Rules.Content.ItemSettings.OtherClassSharePct);
    }

    [Fact]
    public void About_a_fifth_of_a_soldiers_drops_are_for_other_classes_over_4000_seeds()
    {
        // 4000 Bernoulli(0.2) draws: sd 0.63 points; ±2.5 points is 3.9 sd.
        double share = OtherShare(Rules.ItemRules.Roller, Stock, Seeds, out int rolled);

        Assert.Equal(Seeds, rolled);
        Assert.InRange(share, 0.175, 0.225);
    }

    [Fact]
    public void A_share_of_0_drops_only_what_the_class_may_use()
    {
        Assert.Equal(0, OtherShare(RollerWith(0), Stock, 1000, out _));
    }

    [Fact]
    public void A_share_of_100_drops_only_what_other_classes_use()
    {
        Assert.Equal(1, OtherShare(RollerWith(100), Stock, 1000, out _));
    }

    [Fact]
    public void A_drop_is_at_or_below_its_item_level_on_either_side()
    {
        foreach (double share in new[] { 0.0, 100.0 })
        {
            var roller = RollerWith(share);
            for (ulong s = 0; s < 500; s++)
                Assert.True(Rules.Content.ItemBases[roller.Roll(Ctx(Stock, itemLevel: 4), s).BaseId].Level <= 4);
        }
    }

    [Fact]
    public void A_side_with_nothing_gives_way_to_the_other()
    {
        var own = RollerWith(100).ClassSide([1, 2, 3], _ => true, SeededRandom.For(1, "t"));
        var other = RollerWith(0).ClassSide([1, 2, 3], _ => false, SeededRandom.For(1, "t"));

        Assert.Equal([1, 2, 3], own);
        Assert.Equal([1, 2, 3], other);
    }

    [Fact]
    public void A_side_with_rows_is_the_side_the_share_picks()
    {
        Assert.Equal([1, 3], RollerWith(0).ClassSide([1, 2, 3], x => x != 2, SeededRandom.For(1, "t")));
        Assert.Equal([2], RollerWith(100).ClassSide([1, 2, 3], x => x != 2, SeededRandom.For(1, "t")));
    }

    /// <summary>A soldier unique at level 10 beside the shipped two (level 20, the soldier's), so the item level's pool differs from the lowest level's.</summary>
    private static void AddLowSoldierUnique(JsonNode uniques) =>
        uniques.AsArray().Add(new JsonObject
        {
            ["id"] = "test_low_soldier_unique", ["name"] = "Test Low Soldier Unique", ["base"] = "rocket_launcher", ["level"] = 10, ["weight"] = 1,
            ["affixes"] = new JsonArray(new JsonObject { ["affix"] = "rapid", ["roll"] = 1 }),
        });

    [Fact]
    public void A_share_of_100_still_gives_a_soldier_every_unique_at_its_level_when_only_soldiers_have_one()
    {
        // Every unique is the soldier's: the other side is empty, so each roll falls back to the
        // soldier's side at the item level (all three), not to the lowest level's alone.
        var roller = RollerWith(100, AddLowSoldierUnique);
        var seen = new HashSet<string>();
        for (ulong s = 0; s < 300; s++)
        {
            var item = roller.Roll(Ctx(Australium, itemLevel: 25), s);
            Assert.NotNull(item.Unique);
            Assert.True(Rules.Content.ItemBases[item.BaseId].AllowsClass("soldier"), item.BaseId);
            seen.Add(item.Unique!);
        }

        Assert.Equal(["gray_manns_spade", "saxtons_launcher", "test_low_soldier_unique"], seen.Order());
    }

    [Fact]
    public void About_a_fifth_of_a_soldiers_uniques_are_for_other_classes_over_4000_seeds()
    {
        var roller = RollerWith(20, AddScoutUnique);
        int scout = 0;
        for (ulong s = 0; s < Seeds; s++)
        {
            var item = roller.Roll(Ctx(Australium, itemLevel: 25), s);
            Assert.NotNull(item.Unique);
            if (item.Unique == "test_scout_unique") scout++;
        }

        Assert.InRange((double)scout / Seeds, 0.175, 0.225);
    }

    [Fact]
    public void Uniques_follow_0_and_100_as_pure_own_class_and_pure_other_class()
    {
        var own = RollerWith(0, AddScoutUnique);
        var other = RollerWith(100, AddScoutUnique);
        for (ulong s = 0; s < 500; s++)
        {
            Assert.NotEqual("test_scout_unique", own.Roll(Ctx(Australium, itemLevel: 25), s).Unique);
            Assert.Equal("test_scout_unique", other.Roll(Ctx(Australium, itemLevel: 25), s).Unique);
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(100.5)]
    public void A_share_outside_0_to_100_is_out_of_range(double share)
    {
        var errors = Errors(Planted(ItemTables.Items, t => t["otherClassSharePct"] = share));

        var error = Assert.Single(errors);
        Assert.Equal(ContentRule.OutOfRange, error.Rule);
        Assert.Contains("otherClassSharePct", error.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void A_share_of_0_or_100_loads(double share)
    {
        Assert.Empty(Errors(Planted(ItemTables.Items, t => t["otherClassSharePct"] = share)));
    }

    [Fact]
    public void A_missing_share_is_refused()
    {
        Assert.NotEmpty(Errors(Planted(ItemTables.Items, t => t.AsObject().Remove("otherClassSharePct"))));
    }
}
