extern alias client;

using SourceSharp.Tests;

using Xunit;

using static TF2.Descent.Tests.Ui.ItemIconFixtures;

using BeltState = client::TF2.Descent.Client.Belt.BeltState;
using BeltView = client::TF2.Descent.Shared.BeltView;
using Catalog = client::TF2.Descent.Client.Content.DescentCatalog;
using IClientTicks = client::TF2.Descent.Client.Ui.IClientTicks;
using ItemContainer = client::TF2.Descent.Shared.ItemContainer;
using ItemViewFlags = client::TF2.Descent.Shared.ItemViewFlags;
using OwnerItemView = client::TF2.Descent.Shared.OwnerItemView;
using Src = client::TF2.Descent.Client.Ui;
using TFItems = TF2.Descent.Tests.Items.ItemFixtures;

namespace TF2.Descent.Tests.Ui;

/// <summary>
/// The item pictures (plan_descent_logic L31): every cell draws TF2's own backpack icon at its
/// large size, the base's own <c>icon</c> first, else its TF item's <c>image_inventory</c>;
/// the views and the belt carry it to the screens.
/// </summary>
public sealed class ItemIconsTests
{
    private static readonly Catalog Content = new();

    private static int Base(string id) => Content.Bases.ToList().FindIndex(b => b.Id == id);

    [Fact]
    public void A_base_with_its_own_icon_draws_that_icon_large()
    {
        Assert.Equal("backpack/player/items/soldier/grenadier_softcap_large", Icons(Content).Of(Base("cap")));
    }

    [Fact]
    public void A_base_with_a_tf_item_draws_the_schemas_image_inventory_large()
    {
        Assert.Null(Content.Bases[Base("rocket_launcher")].Icon);   // the schema is the only picture it has

        Assert.Equal("backpack/weapons/w_models/w_rocketlauncher_large", Icons(Content).Of(Base("rocket_launcher")));
    }

    [Fact]
    public void A_tf_item_the_schema_does_not_hold_draws_no_picture()
    {
        Assert.Equal("", Icons(Content).Of(Base("direct_hit")));
        Assert.NotEqual("", Icons(Content).Of(Base("rocket_launcher")));   // the same schema answers the stock launcher
    }

    [Fact]
    public void A_base_the_client_does_not_have_draws_no_picture()
    {
        var icons = Icons(Content);

        Assert.Equal("", icons.Of(-1));
        Assert.Equal("", icons.Of(Content.Bases.Count));
        Assert.Equal("", icons.Of("no_such_base"));
    }

    [Fact]
    public void A_base_reads_the_same_picture_by_id_as_by_index()
    {
        var icons = Icons(Content);

        Assert.Equal(icons.Of(Base("health_small")), icons.Of("health_small"));
        Assert.Equal("backpack/weapons/c_models/c_sandwich/c_sandwich_large", icons.Of("health_small"));
    }

    [Fact]
    public void An_items_view_carries_its_bases_picture()
    {
        var names = new Src.ItemViewNames(Content, Icons(Content));
        var item = new OwnerItemView(7, ItemContainer.Backpack, 0, Base("war_helm"), 0, 20, ItemViewFlags.Identified, 60, 60, 1, -1, -1, 0, []);

        Assert.Equal("backpack/player/items/soldier/soldier_viking_large", names.View(item).Icon);
    }

    [Fact]
    public void The_belt_shows_each_slots_potion_picture_and_none_for_an_empty_slot()
    {
        var state = new BeltState();
        state.OnBelt(new BeltView(["health_small", "", "mana_small", ""], ["Sandvich Bite", "", "Bonk! Shot", ""], [3, 0, 1, 0], 0, 0));
        var belt = new Src.BeltSource(state, new Ticks(), Icons(Content));

        Assert.Equal("backpack/weapons/c_models/c_sandwich/c_sandwich_large", belt.SlotIcon(0));
        Assert.Equal("", belt.SlotIcon(1));
        Assert.Equal("", belt.SlotIcon(2));   // Bonk! is not in the small schema
        Assert.Equal("", belt.SlotIcon(9));
    }

    [NotOnCiFact("reads the shipped TF2 schema and packs: the Steam install under bin/<config>/content, which a runner has not")]
    public void Every_shipped_base_draws_a_backpack_material_tf2s_packs_hold()
    {
        var icons = Icons(Content, TFItems.ItemsGameText());
        var packed = PackedFiles(ContentDir());
        Assert.True(packed.Count > 10_000, $"only {packed.Count} packed files read");

        Assert.True(Content.Bases.Count > 40, $"{Content.Bases.Count} bases");
        Assert.All(Enumerable.Range(0, Content.Bases.Count), i =>
        {
            string icon = icons.Of(i);
            Assert.True(icon.Length > 0, $"{Content.Bases[i].Id} draws no picture");
            Assert.True(packed.Contains("materials/" + icon + ".vmt"), $"{Content.Bases[i].Id}: materials/{icon}.vmt is in no TF2 pack");
        });
    }

    private sealed class Ticks : IClientTicks
    {
        public int Now => 0;
    }
}
