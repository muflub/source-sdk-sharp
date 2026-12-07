using SourceSharp.Client.Ui;
using SourceSharp.Client.Ui.Toolkit;

using Xunit;

using static SourceSharp.Tests.Ui.UiTestKit;

namespace SourceSharp.Tests.Ui;

/// <summary>
/// A flipping overlay (<see cref="UiBox.AnchorTo"/> with flip, a tooltip's): placed below and
/// right of its target where it fits; mirrored to the target's other side on an axis it would
/// leave the screen on; slid onto the screen only where the mirror does not fit either. A
/// plain overlay keeps sliding (a dropdown's).
/// </summary>
public class UiOverlayFlipTests
{
    private static readonly ScreenInfo Screen1080 = Screen(1920, 1080);

    /// <summary>A 40 du cell at <paramref name="corner"/> (inset 40 du), a 300 x <paramref name="tipH"/> du tip hung from its bottom right.</summary>
    private static UiContext Scene(UiAnchor corner, bool flip, float tipH = 400)
    {
        TestScreen.Describer d = (ref UiFrame ui) =>
        {
            var cell = ui.Rect(Tone.SurfaceRaised, Size.Du(40), Size.Du(40)).At(corner).Inset(Space.XL).Name("cell");
            using (ui.Overlay("tip").AnchorTo(cell, UiAnchor.BottomRight, UiAnchor.TopLeft, flip).Inset(Space.None, Space.XS))
                ui.Rect(Tone.Surface, Size.Du(300), Size.Du(tipH)).Name("panel");
        };
        return Frame(Context(), Screen1080, d);
    }

    private static bool Overlap(UiRect a, UiRect b) =>
        a.X < b.X + b.W && b.X < a.X + a.W && a.Y < b.Y + b.H && b.Y < a.Y + a.H;

    private static bool OnScreen(UiRect r) =>
        r.X >= -0.5f && r.Y >= -0.5f && r.X + r.W <= Screen1080.W + 0.5f && r.Y + r.H <= Screen1080.H + 0.5f;

    [Fact]
    public void Where_it_fits_a_flipping_overlay_hangs_below_and_right_of_its_target()
    {
        var ctx = Scene(UiAnchor.TopLeft, flip: true);
        var cell = Named(ctx, "cell").Rect;
        var tip = Named(ctx, "panel").Rect;

        Assert.Equal(cell.X + cell.W, tip.X, 1f);
        Assert.True(tip.Y >= cell.Y + cell.H, $"tip {tip} under cell {cell}");
    }

    [Fact]
    public void At_the_bottom_right_corner_a_flipping_overlay_opens_above_and_left_of_its_target()
    {
        var ctx = Scene(UiAnchor.BottomRight, flip: true);
        var cell = Named(ctx, "cell").Rect;
        var tip = Named(ctx, "panel").Rect;

        Assert.True(OnScreen(tip), $"tip {tip} on screen");
        Assert.False(Overlap(tip, cell), $"tip {tip} clear of cell {cell}");
        Assert.Equal(cell.X, tip.X + tip.W, 1f);              // its right edge on the cell's left
        Assert.True(tip.Y + tip.H <= cell.Y, $"tip {tip} above cell {cell}");
    }

    [Fact]
    public void A_plain_overlay_at_the_corner_slides_onto_the_screen_over_its_target()
    {
        var ctx = Scene(UiAnchor.BottomRight, flip: false);
        var cell = Named(ctx, "cell").Rect;
        var tip = Named(ctx, "panel").Rect;

        Assert.True(OnScreen(tip), $"tip {tip} on screen");
        Assert.True(Overlap(tip, cell), "the control: unflipped, the slide covers the cell");
    }

    [Fact]
    public void A_flipping_overlay_too_tall_for_either_side_slides_onto_the_screen_beside_its_target()
    {
        var ctx = Scene(UiAnchor.BottomRight, flip: true, tipH: 1000);   // 1000 du: fits neither above nor below the cell
        var cell = Named(ctx, "cell").Rect;
        var tip = Named(ctx, "panel").Rect;

        Assert.True(OnScreen(tip), $"tip {tip} on screen");
        Assert.False(Overlap(tip, cell), $"tip {tip} beside cell {cell}: the horizontal flip still holds");
    }
}
