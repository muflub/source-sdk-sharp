using SourceSharp.Client.Ui;
using SourceSharp.Client.Ui.Toolkit;

using Xunit;

using static SourceSharp.Tests.Ui.UiTestKit;

namespace SourceSharp.Tests.Ui;

/// <summary>
/// A pointer tooltip (<see cref="UiBox.AnchorToPointer"/>, the user's ruling of 2026-12-06: "move
/// the popup dialog to under the mouse (top left corner is where the mouse is or a few pixels
/// off)"): its top-left at the pointer plus the offset, following it; flipped to the pointer's
/// left and/or above where it would leave the screen; at its fallback target with no pointer.
/// </summary>
public class UiPointerTooltipTests
{
    private static readonly ScreenInfo Screen1080 = Screen(1920, 1080);
    private const float Off = UiBox.PointerOffsetPx;

    private static readonly TestScreen.Describer Scene = (ref UiFrame ui) =>
    {
        var cell = ui.Rect(Tone.SurfaceRaised, Size.Du(40), Size.Du(40)).At(UiAnchor.TopLeft).Inset(Space.XL).Name("cell");
        using (ui.Overlay("tip").AnchorToPointer(cell, UiAnchor.BottomRight, UiAnchor.TopLeft))
            ui.Rect(Tone.Surface, Size.Du(300), Size.Du(400)).Name("panel");
    };

    private static UiRect TipAt(float x, float y)
    {
        var ctx = Context();
        ctx.Input(new UiInputEvent(UiInputKind.MouseMove, x, y, 0, '\0', 0));
        Frame(ctx, Screen1080, Scene);
        return Named(ctx, "panel").Rect;
    }

    [Fact]
    public void The_tooltips_top_left_is_the_pointer_plus_the_offset()
    {
        var tip = TipAt(500, 300);

        Assert.Equal((500 + Off, 300 + Off), (tip.X, tip.Y));
    }

    [Fact]
    public void The_tooltip_follows_the_pointer()
    {
        var ctx = Context();
        ctx.Input(new UiInputEvent(UiInputKind.MouseMove, 500, 300, 0, '\0', 0));
        Frame(ctx, Screen1080, Scene);
        ctx.Input(new UiInputEvent(UiInputKind.MouseMove, 700, 350, 0, '\0', 0));
        Frame(ctx, Screen1080, Scene);

        var tip = Named(ctx, "panel").Rect;
        Assert.Equal((700 + Off, 350 + Off), (tip.X, tip.Y));
    }

    [Fact]
    public void Near_the_right_edge_it_flips_to_the_pointers_left()
    {
        var tip = TipAt(1800, 300);

        Assert.Equal(1800 - Off, tip.X + tip.W, 0.5f);
        Assert.Equal(300 + Off, tip.Y);
    }

    [Fact]
    public void Near_the_bottom_edge_it_flips_above_the_pointer()
    {
        var tip = TipAt(500, 1000);

        Assert.Equal(500 + Off, tip.X);
        Assert.Equal(1000 - Off, tip.Y + tip.H, 0.5f);
    }

    [Fact]
    public void At_the_bottom_right_corner_it_opens_above_and_left_of_the_pointer()
    {
        var tip = TipAt(1900, 1070);

        Assert.Equal((1900 - Off, 1070 - Off), (tip.X + tip.W, tip.Y + tip.H));
    }

    [Theory]
    [InlineData(4, 4)]
    [InlineData(1916, 4)]
    [InlineData(4, 1076)]
    [InlineData(1916, 1076)]
    [InlineData(960, 540)]
    public void Wherever_the_pointer_is_the_tooltip_is_whole_on_the_screen_and_off_the_pointer(float x, float y)
    {
        var tip = TipAt(x, y);

        Assert.True(tip.X >= 0 && tip.X + tip.W <= 1920 && tip.Y >= 0 && tip.Y + tip.H <= 1080, $"{tip} on screen");
        Assert.False(x >= tip.X && x < tip.X + tip.W && y >= tip.Y && y < tip.Y + tip.H, $"{tip} clear of the pointer");
    }

    [Fact]
    public void With_no_pointer_it_hangs_from_its_fallback_target()
    {
        var ctx = Frame(Context(), Screen1080, Scene);   // no mouse event: no pointer
        var cell = Named(ctx, "cell").Rect;
        var tip = Named(ctx, "panel").Rect;

        Assert.Equal((cell.X + cell.W, cell.Y + cell.H), (tip.X, tip.Y));
    }

    [Fact]
    public void A_preview_holding_the_pointer_moves_it_there_before_each_frame()
    {
        var ctx = Context();
        var screen = UiPointerPreview.At(new DescribedScreen(Scene), 0.25f, 0.5f);

        UiSamples.Render(ctx, screen, Screen1080, 0, settle: 2);

        var tip = Named(ctx, "panel").Rect;
        Assert.Equal((480 + Off, 540 + Off), (tip.X, tip.Y));
    }

    private sealed class DescribedScreen(TestScreen.Describer describe) : UiScreen
    {
        public override string Name => "described";

        public override void Describe(ref UiFrame ui) => describe(ref ui);
    }
}
