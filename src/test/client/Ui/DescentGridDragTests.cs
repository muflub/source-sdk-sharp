using SourceSharp.Client.Ui;
using SourceSharp.Client.Ui.Toolkit;

using TF2.Descent.Client.Ui;
using TF2.Descent.Client.Ui.Parts;
using TF2.Descent.Client.Ui.Screens;

using Xunit;

using static SourceSharp.Tests.Ui.UiTestKit;

namespace SourceSharp.Tests.Ui;

/// <summary>
/// Dragging on the item grid (the vendor's buy and sell by drag, 2026-12-06): an item dragged
/// within its grid drops as a move to where its footprint goes; a drag of another kind the owner
/// sizes drops at the cell under the pointer (moved in to stay on the grid), previewed there when
/// it fits, at the first fit when it does not, and in danger when the owner refuses it; an item
/// dragged off the grid is the other target's, and a drag never clicks.
/// </summary>
public class DescentGridDragTests
{
    private const int Own = 1, Ware = 9;

    /// <summary>A rank-0 bag (10 x 6): a 2x4 launcher at the top-left, a 1x3 shovel at column 4.</summary>
    private static FakeItemGrid Bag() => new()
    {
        Items =
        [
            new DescentItemView("Rocket Launcher", DescentRarity.Stock, 1, true, 10, 10, 0, false, false, false, false),
            new DescentItemView("Shovel", DescentRarity.Stock, 1, true, 10, 10, 0, false, false, false, false),
        ],
        Sizes = [(2, 4), (1, 3)],
        Keys = [0, 4],
    };

    private sealed class Got
    {
        public readonly List<(int Kind, int Value, int Cell)> Drops = [];
        public readonly List<int> Used = [];
        public bool Allowed = true;
    }

    private static readonly ScreenInfo Screen1080 = Screen(1920, 1080);

    /// <summary>A ware row (a drag source of another kind, a 2x3 ware) above the grid, and a box to drag off to.</summary>
    private static TestScreen.Describer Scene(ItemGrid part, Got got) => (ref UiFrame ui) =>
    {
        using (ui.Column(Space.L, Align.Start).At(UiAnchor.TopLeft))
        {
            var row = ui.Box().Size(Size.Du(200), Size.Du(40)).Name("ware");
            ui.DragSource(row, Ware, 3);
            using (row) { }
            var props = new ItemGridProps(Bag(), null, got.Used.Add, UseEmpty: true, CellDu: 48, DragKind: Own,
                                          DropSize: (kind, value) => kind == Ware ? new GridDropSize(2, 3, got.Allowed) : default,
                                          OnDrop: (kind, value, cell) => got.Drops.Add((kind, value, cell)));
            ui.Sub("bag", part, props);
            using (ui.Box().Size(Size.Du(200), Size.Du(40)).Name("away")) { }
        }
    };

    private static (UiContext Ctx, TestScreen.Describer Scene, Got Got) Rig()
    {
        var got = new Got();
        var scene = Scene(new ItemGrid(new ItemSlot(new SampleItemArt())), got);
        var ctx = Frame(Frame(Context(), Screen1080, scene), Screen1080, scene);
        return (ctx, scene, got);
    }

    private static (float X, float Y) CellCentre(UiContext ctx, int cell)
    {
        var grid = Named(ctx, "grid").Rect;
        float pitch = (grid.W + ItemGrid.GapDu * Screen1080.Scale) / 10;
        return (grid.X + (cell % 10 + 0.5f) * pitch, grid.Y + (cell / 10 + 0.5f) * pitch);
    }

    private static (float X, float Y) Centre(UiContext ctx, string name)
    {
        var r = Named(ctx, name).Rect;
        return (r.X + r.W / 2, r.Y + r.H / 2);
    }

    private static void Send(UiContext ctx, TestScreen.Describer scene, UiInputKind kind, (float X, float Y) at)
    {
        int code = kind is UiInputKind.MouseDown or UiInputKind.MouseUp ? (int)UiKey.MouseLeft : 0;
        ctx.Input(new UiInputEvent(kind, at.X, at.Y, code, '\0', 0));
        Frame(ctx, Screen1080, scene);
    }

    /// <summary>The pointer moved onto <paramref name="from"/> (as a hand reaches for it), pressed, dragged to <paramref name="to"/>.</summary>
    private static void DragTo(UiContext ctx, TestScreen.Describer scene, (float X, float Y) from, (float X, float Y) to, bool release = true)
    {
        Send(ctx, scene, UiInputKind.MouseMove, from);
        Send(ctx, scene, UiInputKind.MouseDown, from);
        Send(ctx, scene, UiInputKind.MouseMove, ((from.X + to.X) / 2, (from.Y + to.Y) / 2));
        Send(ctx, scene, UiInputKind.MouseMove, to);
        if (release)
            Send(ctx, scene, UiInputKind.MouseUp, to);
    }

    private static UiElementInfo? Preview(UiContext ctx, string name) =>
        Elements(ctx).Where(e => NameOf(ctx, e) == name).Cast<UiElementInfo?>().FirstOrDefault();

    [Fact]
    public void An_item_dragged_within_its_grid_drops_as_a_move_to_where_its_footprint_goes()
    {
        var (ctx, scene, got) = Rig();

        // The launcher by its bottom-right cell, to the grid's bottom-right corner: a 2x4 goes in at row 2, column 8.
        DragTo(ctx, scene, CellCentre(ctx, 31), CellCentre(ctx, 59));

        Assert.Equal([(Own, 0, 28)], got.Drops);
        Assert.Empty(got.Used);
    }

    [Fact]
    public void A_ware_dragged_onto_a_free_cell_drops_there()
    {
        var (ctx, scene, got) = Rig();

        DragTo(ctx, scene, Centre(ctx, "ware"), CellCentre(ctx, 16));   // row 1, column 6: free for a 2x3

        Assert.Equal([(Ware, 3, 16)], got.Drops);
    }

    [Fact]
    public void A_ware_dropped_by_the_grids_edge_is_moved_in_to_stay_on_it()
    {
        var (ctx, scene, got) = Rig();

        DragTo(ctx, scene, Centre(ctx, "ware"), CellCentre(ctx, 59));   // the bottom-right cell

        Assert.Equal([(Ware, 3, 38)], got.Drops);                        // a 2x3 goes in at row 3, column 8
    }

    [Fact]
    public void A_ware_over_an_occupied_cell_is_previewed_where_the_first_fit_puts_it()
    {
        var (ctx, scene, _) = Rig();
        DragTo(ctx, scene, Centre(ctx, "ware"), CellCentre(ctx, 0), release: false);   // on the launcher

        var preview = Preview(ctx, "drop-in");
        Assert.NotNull(preview);
        var (fx, fy) = CellCentre(ctx, 2);                              // the first fit: column 2, row 0
        Assert.True(preview!.Value.Rect.X < fx && fx < preview.Value.Rect.X + preview.Value.Rect.W
                    && preview.Value.Rect.Y < fy && fy < preview.Value.Rect.Y + preview.Value.Rect.H,
                    $"the preview at {preview.Value.Rect} covers the first fit's cell");
    }

    [Fact]
    public void A_ware_the_owner_refuses_is_previewed_in_danger_where_the_pointer_is()
    {
        var (ctx, scene, got) = Rig();
        got.Allowed = false;
        DragTo(ctx, scene, Centre(ctx, "ware"), CellCentre(ctx, 16), release: false);

        var refused = Preview(ctx, "drop-in-refused");
        Assert.NotNull(refused);                                         // drawn in the danger tone
        var (x, y) = CellCentre(ctx, 16);
        Assert.True(refused!.Value.Rect.X < x && refused.Value.Rect.Y < y, "at the pointer's cell");
        Assert.Null(Preview(ctx, "drop-in"));

        got.Allowed = true;
        Send(ctx, scene, UiInputKind.MouseMove, CellCentre(ctx, 17));
        Assert.NotNull(Preview(ctx, "drop-in"));                         // the control: an allowed ware in the accent
        Assert.Null(Preview(ctx, "drop-in-refused"));
    }

    [Fact]
    public void An_item_dragged_off_the_grid_is_not_its_drop()
    {
        var (ctx, scene, got) = Rig();

        DragTo(ctx, scene, CellCentre(ctx, 31), Centre(ctx, "away"));

        Assert.Empty(got.Drops);
        Assert.Empty(got.Used);
    }

    [Fact]
    public void A_click_on_an_item_still_picks_it()
    {
        var (ctx, scene, got) = Rig();
        var at = CellCentre(ctx, 31);

        Send(ctx, scene, UiInputKind.MouseMove, at);
        Send(ctx, scene, UiInputKind.MouseDown, at);
        Send(ctx, scene, UiInputKind.MouseUp, at);

        Assert.Equal([0], got.Used);
        Assert.Empty(got.Drops);
    }

    //-------------------------------------------------------------------------
    // The grab (the user's ruling of 2026-12-06: "dragging on this screen should keep the item
    // in the same spot where the drag started from not center on mouse")
    //-------------------------------------------------------------------------

    [Fact]
    public void A_dragged_item_drops_where_its_ghost_is_not_at_the_cell_under_the_pointer()
    {
        var (ctx, scene, got) = Rig();

        // The 2x4 launcher (top-left cell 0) taken by its bottom-left cell (30) and carried 7 cells
        // right: its ghost's top-left is over cell 7, so it goes in at 7 (the pointer is over 37,
        // which as a top-left would be moved in to 27).
        DragTo(ctx, scene, CellCentre(ctx, 30), CellCentre(ctx, 37));

        Assert.Equal([(Own, 0, 7)], got.Drops);
    }

    [Fact]
    public void The_ghost_moves_with_the_hand_as_the_item_was_taken()
    {
        var (ctx, scene, _) = Rig();
        var grab = CellCentre(ctx, 30);
        var to = CellCentre(ctx, 37);
        var cell0 = CellCentre(ctx, 0);
        float half = (CellCentre(ctx, 1).X - cell0.X) / 2;

        DragTo(ctx, scene, grab, to, release: false);

        var ghost = Named(ctx, "ghost").Rect;
        // The item's top-left was half a cell up and left of cell 0's centre; the pointer moved by (to - grab).
        Assert.Equal(cell0.X - half + (to.X - grab.X), ghost.X, 1f);
        Assert.Equal(cell0.Y - half + (to.Y - grab.Y), ghost.Y, 1f);
    }

    [Fact]
    public void A_ware_with_no_grab_has_the_pointer_on_its_top_left_cell()
    {
        var (ctx, scene, got) = Rig();

        DragTo(ctx, scene, Centre(ctx, "ware"), CellCentre(ctx, 26));   // free for a 2x3 at 26

        Assert.Equal([(Ware, 3, 26)], got.Drops);
    }
}
