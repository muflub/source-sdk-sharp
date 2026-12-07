using SourceSharp.Client.Ui;
using SourceSharp.Client.Ui.Toolkit;

using TF2.Descent.Client.Ui;
using TF2.Descent.Client.Ui.Parts;
using TF2.Descent.Client.Ui.Screens;

using Xunit;

namespace SourceSharp.Tests.Ui;

/// <summary>
/// The item pictures in the cells (plan_descent_logic L31): an item draws TF2's backpack icon
/// fitted into its well with its aspect kept; a cell two wide and two tall names it above the
/// picture, a smaller one shows the picture alone, and a picture that binds nothing leaves the
/// name. The belt draws each potion's picture.
/// </summary>
public class DescentItemPictureTests
{
    private static readonly UiFontLibrary Fonts = new();

    private const int Handle = 77;
    private const float Cell = ItemSlot.SizeDu, Two = 2 * ItemSlot.SizeDu + ItemGrid.GapDu, Three = 3 * ItemSlot.SizeDu + 2 * ItemGrid.GapDu;

    private static DescentItemView Item(string name, string icon = "backpack/weapons/w_models/w_shotgun_large", bool identified = true)
        => new(name, DescentRarity.Stock, 5, identified, 10, 20, 0, false, false, false, false, icon);

    private static (UiTexturedQuad[] Quads, string[] Texts) Draw(UiScreen screen)
    {
        var ctx = UiSamples.PreviewContext(SourceSharpTheme.Create(), Fonts, UiSamplesTests.Language());
        UiSamples.Render(ctx, screen, UiSamples.Screen(1920, 1080), 1.0);
        var texts = Enumerable.Range(0, UiTestKit.Elements(ctx).Length).Select(i => UiTestKit.RunText(ctx, i)).ToArray();
        return (ctx.List.AsDrawList().TexturedQuads.ToArray(), texts);
    }

    private static (UiTexturedQuad[] Quads, string[] Texts) DrawSlot(IUiTextureLibrary art, ItemSlotProps props)
        => Draw(new SlotProbe(new ItemSlot(art), props));

    [Fact]
    public void A_cell_draws_its_items_picture_with_the_pictures_aspect_kept()
    {
        var wide = DrawSlot(new Art(512, 256), new ItemSlotProps(Item("Shotgun"), false, false, false, false, WidthDu: Two, HeightDu: Three));
        var square = DrawSlot(new Art(512, 512), new ItemSlotProps(Item("Shotgun"), false, false, false, false, WidthDu: Two, HeightDu: Three));

        var w = Assert.Single(wide.Quads, q => q.Texture == Handle);
        Assert.Equal(2f, w.Rect.W / w.Rect.H, 2);
        var s = Assert.Single(square.Quads, q => q.Texture == Handle);
        Assert.Equal(1f, s.Rect.W / s.Rect.H, 2);
        Assert.Equal(w.Rect.W, s.Rect.W, 1);   // both fill the well's width: the width bounds a 2x3 well
    }

    [Fact]
    public void A_picture_sits_centred_across_its_well()
    {
        var (quads, _) = DrawSlot(new Art(512, 512), new ItemSlotProps(Item("Shotgun"), false, false, false, false, WidthDu: Two, HeightDu: Three));
        var (wider, _) = DrawSlot(new Art(512, 512), new ItemSlotProps(Item("Shotgun"), false, false, false, false, WidthDu: Two, HeightDu: Two));

        // The same well width, so the same picture side bounded by its height in the 2x2 and by
        // its width in the 2x3; the 2x2's picture is narrower and so sits further in from the left.
        var tall = Assert.Single(quads, q => q.Texture == Handle);
        var shorter = Assert.Single(wider, q => q.Texture == Handle);
        Assert.True(shorter.Rect.W < tall.Rect.W, $"{shorter.Rect.W} vs {tall.Rect.W}");
        Assert.Equal(tall.Rect.X + tall.Rect.W / 2, shorter.Rect.X + shorter.Rect.W / 2, 0);
    }

    [Fact]
    public void A_cell_two_wide_and_two_tall_names_its_item_above_the_picture()
    {
        var (quads, texts) = DrawSlot(new Art(512, 512), new ItemSlotProps(Item("Plate Carrier"), false, false, false, false, WidthDu: Two, HeightDu: Two));

        Assert.Contains(quads, q => q.Texture == Handle);
        Assert.Contains("Plate Carrier", texts);
    }

    [Theory]
    [InlineData(Cell, Cell)]               // a one-cell item
    [InlineData(Cell, Two)]                // a tome, one wide
    [InlineData(BeltStrip.SlotDu, Cell)]   // the doll's short wide cell
    public void A_smaller_cell_shows_the_picture_alone(float width, float height)
    {
        var (quads, texts) = DrawSlot(new Art(512, 512), new ItemSlotProps(Item("Rocket Launcher"), false, false, false, false, WidthDu: width, HeightDu: height));

        Assert.Contains(quads, q => q.Texture == Handle);
        Assert.DoesNotContain(texts, t => t.StartsWith("Rocket", StringComparison.Ordinal));
    }

    [Fact]
    public void A_picture_that_binds_nothing_leaves_the_items_name()
    {
        var (quads, texts) = DrawSlot(new TF2.Client.Ui.FakeTextureLibrary(), new ItemSlotProps(Item("Plate Carrier"), false, false, false, false, WidthDu: Two, HeightDu: Two));

        Assert.DoesNotContain(quads, q => q.Texture == Handle);
        Assert.Contains("Plate Carrier", texts);
    }

    [Fact]
    public void An_item_with_no_picture_named_draws_its_name_and_asks_for_no_art()
    {
        var art = new Art(512, 512);
        var (quads, texts) = DrawSlot(art, new ItemSlotProps(Item("Plate Carrier", icon: ""), false, false, false, false, WidthDu: Two, HeightDu: Two));

        Assert.Empty(quads);
        Assert.Contains("Plate Carrier", texts);
        Assert.Equal(0, art.Asked);
    }

    [Fact]
    public void An_unidentified_item_keeps_its_picture_and_shows_the_question_mark_not_its_name()
    {
        var (quads, texts) = DrawSlot(new Art(512, 512), new ItemSlotProps(Item("Plate Carrier", identified: false), false, false, false, false, WidthDu: Two, HeightDu: Two));

        Assert.Contains(quads, q => q.Texture == Handle);
        Assert.Contains("?", texts);
        Assert.DoesNotContain("Plate Carrier", texts);
    }

    [Fact]
    public void The_belt_draws_each_potions_picture_and_none_for_an_empty_slot()
    {
        var belt = new FakeBelt { Names = ["Sandvich Bite", "", "Bonk! Shot", ""], Counts = [3, 0, 1, 0], Icons = ["a", "b", "c", ""] };
        var (quads, texts) = Draw(new UiPanelPreview<BeltStripProps>("BeltStrip", new BeltStrip(belt, new Art(512, 512)), default));

        Assert.Equal(2, quads.Count(q => q.Texture == Handle));   // slots 1 and 3: slot 2 is empty though it names a picture
        Assert.Contains("Sandvich Bite", texts);
        Assert.Contains(texts, t => t.StartsWith("Bonk!", StringComparison.Ordinal));
    }

    /// <summary>Art that binds every name to one handle of the given size, counting the asks.</summary>
    private sealed class Art(int wide, int tall) : IUiTextureLibrary
    {
        public int Asked { get; private set; }

        public int Find(string name)
        {
            Asked++;
            return Handle;
        }

        public int Material(string name) => Find(name);

        public UiTextureInfo? About(string name)
        {
            Asked++;
            return new UiTextureInfo(Handle, wide, tall, "DXT5");
        }

        public UiTextureIcon? Icon(string name) => null;
    }

    /// <summary>One ItemSlot drawn with fixed props.</summary>
    private sealed class SlotProbe(ItemSlot slot, ItemSlotProps props) : UiScreen
    {
        public override string Name => "ItemSlotProbe";
        public override UiLayerKind Layer => UiLayerKind.Menu;

        public override void Describe(ref UiFrame ui)
        {
            using (ui.Panel().Fill(Tone.Surface).Pad(Space.S, Space.S))
                ui.Sub("slot", slot, props);
        }
    }
}
