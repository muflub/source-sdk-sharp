using SourceSharp.Client.Ui;
using SourceSharp.Client.Ui.Toolkit;

using Xunit;

using static SourceSharp.Tests.Ui.UiTestKit;

namespace SourceSharp.Tests.Ui;

/// <summary>
/// Drag and drop in the toolkit: a press on a drag source that moves past the threshold is a
/// drag carrying what the source registered; released on a target it is that target's drop and
/// no click; a press released sooner stays a click; losing focus cancels.
/// </summary>
public class UiDragTests
{
    private const int Kind = 7;

    /// <summary>What a frame saw: the source's click and drag, the target's drop state.</summary>
    private sealed class Seen
    {
        public bool Clicked, SourceDragging, Dragging;
        public UiDropState Drop;
        public int Drops;
        public UiDropState LastDrop;
    }

    /// <summary>A source box at the top-left and a target box to its right, 100 x 100 du each.</summary>
    private static TestScreen.Describer Scene(Seen seen, bool source = true, UiRect? held = null) => (ref UiFrame ui) =>
    {
        using (ui.Row(Space.None, Align.Start).At(UiAnchor.TopLeft))
        {
            var src = ui.Box().Size(Size.Du(100), Size.Du(100)).Name("source");
            seen.SourceDragging = source && (held is { } h ? ui.DragSource(src, Kind, 42, h) : ui.DragSource(src, Kind, 42));
            seen.Clicked |= ui.Interact(src).Clicked;
            using (src) { }
            var dst = ui.Box().Size(Size.Du(100), Size.Du(100)).Name("target");
            seen.Drop = ui.DropTarget(dst);
            if (seen.Drop.Dropped)
            {
                seen.Drops++;
                seen.LastDrop = seen.Drop;
            }
            using (dst) { }
        }
        seen.Dragging = ui.Dragging;
    };

    private static readonly ScreenInfo Screen1080 = Screen(1920, 1080);

    private static (UiContext Ctx, Seen Seen, TestScreen.Describer Scene) Rig(bool source = true, UiRect? held = null)
    {
        var seen = new Seen();
        var scene = Scene(seen, source, held);
        var ctx = Frame(Frame(Context(), Screen1080, scene), Screen1080, scene);
        return (ctx, seen, scene);
    }

    private static (float X, float Y) Centre(UiContext ctx, string name)
    {
        var r = Named(ctx, name).Rect;
        return (r.X + r.W / 2, r.Y + r.H / 2);
    }

    private static void Send(UiContext ctx, UiInputKind kind, float x, float y, TestScreen.Describer scene)
    {
        int code = kind is UiInputKind.MouseDown or UiInputKind.MouseUp ? (int)UiKey.MouseLeft : 0;
        ctx.Input(new UiInputEvent(kind, x, y, code, '\0', 0));
        Frame(ctx, Screen1080, scene);
    }

    [Fact]
    public void A_press_moved_past_the_threshold_drags_what_the_source_registered()
    {
        var (ctx, seen, scene) = Rig();
        var (sx, sy) = Centre(ctx, "source");

        Send(ctx, UiInputKind.MouseDown, sx, sy, scene);
        Assert.False(seen.Dragging);
        Send(ctx, UiInputKind.MouseMove, sx + UiContext.DragThresholdPx + 2, sy, scene);

        Assert.True(seen.Dragging);
        Assert.True(seen.SourceDragging);
        Assert.Equal(new UiDragPayload(Kind, 42), ctx.DragPayload);
    }

    [Fact]
    public void Released_on_a_target_the_drag_is_its_drop_and_no_click()
    {
        var (ctx, seen, scene) = Rig();
        var (sx, sy) = Centre(ctx, "source");
        var (tx, ty) = Centre(ctx, "target");

        Send(ctx, UiInputKind.MouseDown, sx, sy, scene);
        Send(ctx, UiInputKind.MouseMove, tx, ty, scene);
        Assert.True(seen.Drop.Over);
        Send(ctx, UiInputKind.MouseUp, tx, ty, scene);

        Assert.Equal(1, seen.Drops);
        Assert.Equal(new UiDragPayload(Kind, 42), seen.LastDrop.Payload);
        Assert.Equal((tx, ty), (seen.LastDrop.X, seen.LastDrop.Y));
        Assert.False(seen.Clicked);
        Assert.False(seen.Dragging);
    }

    [Fact]
    public void A_drag_released_off_every_target_drops_nowhere()
    {
        var (ctx, seen, scene) = Rig();
        var (sx, sy) = Centre(ctx, "source");

        Send(ctx, UiInputKind.MouseDown, sx, sy, scene);
        Send(ctx, UiInputKind.MouseMove, sx, sy + 600, scene);
        Send(ctx, UiInputKind.MouseUp, sx, sy + 600, scene);

        Assert.Equal(0, seen.Drops);
        Assert.False(seen.Clicked);
        Assert.False(seen.Dragging);
    }

    [Fact]
    public void A_press_released_within_the_threshold_stays_a_click()
    {
        var (ctx, seen, scene) = Rig();
        var (sx, sy) = Centre(ctx, "source");

        Send(ctx, UiInputKind.MouseDown, sx, sy, scene);
        Send(ctx, UiInputKind.MouseMove, sx + UiContext.DragThresholdPx / 2, sy, scene);
        Send(ctx, UiInputKind.MouseUp, sx + UiContext.DragThresholdPx / 2, sy, scene);

        Assert.True(seen.Clicked);
        Assert.False(seen.Dragging);
        Assert.Equal(0, seen.Drops);
    }

    [Fact]
    public void A_box_that_is_no_source_never_drags()
    {
        var (ctx, seen, scene) = Rig(source: false);
        var (sx, sy) = Centre(ctx, "source");
        var (tx, ty) = Centre(ctx, "target");

        Send(ctx, UiInputKind.MouseDown, sx, sy, scene);
        Send(ctx, UiInputKind.MouseMove, tx, ty, scene);
        Send(ctx, UiInputKind.MouseUp, tx, ty, scene);

        Assert.False(seen.Dragging);
        Assert.Equal(0, seen.Drops);
    }

    [Fact]
    public void Losing_focus_cancels_the_drag()
    {
        var (ctx, seen, scene) = Rig();
        var (sx, sy) = Centre(ctx, "source");
        var (tx, ty) = Centre(ctx, "target");
        Send(ctx, UiInputKind.MouseDown, sx, sy, scene);
        Send(ctx, UiInputKind.MouseMove, tx, ty, scene);
        Assert.True(seen.Dragging);

        Send(ctx, UiInputKind.FocusLost, tx, ty, scene);
        Send(ctx, UiInputKind.MouseUp, tx, ty, scene);

        Assert.False(seen.Dragging);
        Assert.Equal(0, seen.Drops);
    }

    [Fact]
    public void A_source_naming_what_it_holds_drags_with_the_grab_from_its_top_left()
    {
        var held = new UiRect(10, 20, 30, 40);   // px: what the source holds under the press
        var (ctx, seen, scene) = Rig(held: held);
        var (sx, sy) = Centre(ctx, "source");

        Send(ctx, UiInputKind.MouseDown, sx, sy, scene);
        Send(ctx, UiInputKind.MouseMove, sx + 40, sy + 30, scene);

        Assert.True(ctx.DragPayload.Grabbed);
        Assert.Equal((sx - 10, sy - 20), (ctx.DragPayload.GrabX, ctx.DragPayload.GrabY));   // from the press, not where the pointer went
        Send(ctx, UiInputKind.MouseUp, sx + 40, sy + 30, scene);
    }

    [Fact]
    public void A_source_naming_nothing_drags_with_no_grab()
    {
        var (ctx, seen, scene) = Rig();
        var (sx, sy) = Centre(ctx, "source");

        Send(ctx, UiInputKind.MouseDown, sx, sy, scene);
        Send(ctx, UiInputKind.MouseMove, sx + 40, sy, scene);

        Assert.True(ctx.Dragging);
        Assert.False(ctx.DragPayload.Grabbed);
    }
}
