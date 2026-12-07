using SourceSharp.Client.Ui;
using SourceSharp.Client.Ui.Toolkit;

using TF2.Descent.Client.Ui;
using TF2.Descent.Client.Ui.Parts;
using TF2.Descent.Client.Ui.Screens;

using Xunit;

using static SourceSharp.Tests.Ui.UiTestKit;

namespace SourceSharp.Tests.Ui;

/// <summary>
/// The item tooltip reads as one compact panel (2026-12-06: the affix values and the price drew
/// in Text.Number, a plate's figure): no line of it is taller than the item's name, an affix line
/// reads "+8%" then the stat it moves, and a vendor's ware closes with its price.
/// </summary>
public class DescentItemTooltipTests
{
    private static readonly ScreenInfo Screen1080 = Screen(1920, 1080);

    private static UiContext WareHovered()
    {
        var s = new UiSampleServices();
        var screen = VendorSamples.Build(s,
            new FakeWareVendor
            {
                Kind = DescentVendorKind.Weapons,
                VendorNameToken = "#Descent_Vendor_Hale",
                StanceToken = "#Descent_Vendor_Stance_Weapons",
                PlayerAustralium = 1200,
                SellTab = true,
                BuyWares = [new DescentWare(new("Rocket Launcher", DescentRarity.Strange, 42, true, 60, 60, 3, false, false, false, false), 90, true, 2, 4)],
                SellWares = [],
            },
            new FakeWareGrid { Capacity = 40, Items = [] },
            wareHover: new FakeWareHover { WareIndex = 0 });
        TestScreen.Describer scene = (ref UiFrame ui) => screen.Describe(ref ui);
        return Frame(Frame(Context(), Screen1080, scene), Screen1080, scene);
    }

    /// <summary>The text elements inside the overlay named <paramref name="panel"/>, with their runs.</summary>
    private static (string Text, UiRect Rect)[] Texts(UiContext ctx, string panel)
    {
        var box = Named(ctx, panel).Rect;
        var elements = Elements(ctx);
        return Enumerable.Range(0, elements.Length)
            .Where(i => elements[i].Kind == UiElementKind.Text)
            .Where(i => elements[i].Rect.X >= box.X && elements[i].Rect.Y >= box.Y
                        && elements[i].Rect.X + elements[i].Rect.W <= box.X + box.W + 0.5f
                        && elements[i].Rect.Y + elements[i].Rect.H <= box.Y + box.H + 0.5f)
            .Select(i => (RunText(ctx, i), elements[i].Rect))
            .ToArray();
    }

    [Fact]
    public void No_line_of_the_ware_tooltip_is_taller_than_the_items_name()
    {
        var texts = Texts(WareHovered(), "waretip");
        var name = texts.Single(t => t.Text == "Rocket Launcher");

        Assert.Contains(texts, t => t.Text == "+8%");                // the lines are there
        Assert.Contains(texts, t => t.Text == "90");                 // and the price
        Assert.All(texts, t => Assert.True(t.Rect.H <= name.Rect.H, $"\"{t.Text}\" is {t.Rect.H} px tall, the name {name.Rect.H}"));
    }

    [Fact]
    public void An_affix_line_reads_its_value_then_the_stat_it_moves_on_one_row()
    {
        var texts = Texts(WareHovered(), "waretip");
        var value = texts.Single(t => t.Text == "+8%");
        var stat = texts.Single(t => t.Text.StartsWith("#Descent_AffixStat_mult_", StringComparison.Ordinal));   // the tests' localiser draws tokens

        Assert.True(value.Rect.X < stat.Rect.X, "the value comes first");
        Assert.True(Math.Abs(value.Rect.Y + value.Rect.H / 2 - (stat.Rect.Y + stat.Rect.H / 2)) < 2, "on one row");
    }

    [Fact]
    public void A_wares_tooltip_closes_with_its_price_below_every_other_line()
    {
        var texts = Texts(WareHovered(), "waretip");
        var price = texts.Single(t => t.Text == "90");

        Assert.Contains(texts, t => t.Text.StartsWith("#Descent_Tip_Australium", StringComparison.Ordinal) && Math.Abs(t.Rect.Y - price.Rect.Y) < 4);
        Assert.All(texts.Where(t => t.Text != "90" && !t.Text.StartsWith("#Descent_Tip_Australium", StringComparison.Ordinal)),
                   t => Assert.True(t.Rect.Y < price.Rect.Y, $"\"{t.Text}\" is above the price"));
    }

    /// <summary>The model's view at a screen's size: on one shorter than 640 du (a large UI scale) the
    /// view shrinks to 64 du, the last resort that keeps the longest tooltip whole on screen.</summary>
    private static float ViewSideDu(ScreenInfo screen)
    {
        var tip = new ItemTooltip(new FakeInvHover { Hovering = true }, new FakeItemPreview { ViewTexture = 31 });
        TestScreen.Describer scene = (ref UiFrame ui) =>
        {
            using (ui.Box().At(UiAnchor.TopLeft))
                ui.Sub("tip", tip);
        };
        var ctx = Frame(Context(), screen, scene);
        return Named(ctx, "item view").Rect.H / screen.Scale;
    }

    [Fact]
    public void On_a_short_screen_the_models_view_shrinks()
    {
        Assert.Equal(ItemModelViewport.SideDu, ViewSideDu(Screen1080), 0.5f);
        Assert.Equal(ItemModelViewport.CompactSideDu, ViewSideDu(UiScale.Screen(1280, 720, 2f)), 0.5f);   // 540 du tall
    }
}
