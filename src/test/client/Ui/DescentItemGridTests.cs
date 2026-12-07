using SourceSharp.Client.Ui;
using SourceSharp.Client.Ui.Toolkit;

using TF2.Descent.Client.Ui;
using TF2.Descent.Client.Ui.Parts;
using TF2.Descent.Client.Ui.Screens;

using Xunit;

using static SourceSharp.Tests.Ui.UiTestKit;

namespace SourceSharp.Tests.Ui;

/// <summary>
/// The item grid part with items of many cells (plan_descent_logic E17 to E19, 2026-12-06): each
/// item drawn once over its footprint, a click anywhere on that footprint reporting the item's
/// key, a click with an item picked up reporting where its top-left goes (moved in so it stays on
/// the grid), and a free cell reported only where the owner asks for one.
/// </summary>
public class DescentItemGridTests
{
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

    private sealed class Clicks
    {
        public readonly List<int> Used = [];
        public readonly List<int> Hovered = [];
    }

    private static readonly ScreenInfo Screen1080 = UiTestKit.Screen(1920, 1080);

    private static UiContext Draw(UiContext ctx, ItemGrid part, ItemGridProps props) =>
        Frame(ctx, Screen1080, (ref UiFrame ui) => ui.Sub("bag", part, props));

    /// <summary>A press and release at the centre of grid cell <paramref name="cell"/>, then the frame that reads it.</summary>
    private static void ClickCell(UiContext ctx, ItemGrid part, ItemGridProps props, int cell)
    {
        var grid = Named(ctx, "grid").Rect;
        float pitch = (grid.W + ItemGrid.GapDu * Screen1080.Scale) / 10;
        float x = grid.X + (cell % 10 + 0.5f) * pitch, y = grid.Y + (cell / 10 + 0.5f) * pitch;
        ctx.Input(new UiInputEvent(UiInputKind.MouseMove, x, y, 0, '\0', 0));
        Draw(ctx, part, props);
        ctx.Input(new UiInputEvent(UiInputKind.MouseDown, x, y, (int)UiKey.MouseLeft, '\0', 0));
        ctx.Input(new UiInputEvent(UiInputKind.MouseUp, x, y, (int)UiKey.MouseLeft, '\0', 0));
        Draw(ctx, part, props);
    }

    private static (UiContext Ctx, ItemGrid Part, ItemGridProps Props, Clicks Got) Rig(int picked = -1, bool useEmpty = false)
    {
        var got = new Clicks();
        var part = new ItemGrid(new ItemSlot(new SampleItemArt()));
        var props = new ItemGridProps(Bag(), got.Hovered.Add, got.Used.Add, Picked: picked, UseEmpty: useEmpty);
        var ctx = Draw(Context(), part, props);
        return (ctx, part, props, got);
    }

    [Fact]
    public void A_click_on_any_cell_of_an_items_footprint_reports_the_items_key()
    {
        var (ctx, part, props, got) = Rig();

        ClickCell(ctx, part, props, 31);   // the launcher's bottom-right cell

        Assert.Equal([0], got.Used);
        Assert.Contains(0, got.Hovered);
    }

    [Fact]
    public void Resting_on_any_cell_of_an_items_footprint_reports_the_items_key_for_its_tooltip()
    {
        var (ctx, part, props, got) = Rig();
        var grid = Named(ctx, "grid").Rect;
        float pitch = (grid.W + ItemGrid.GapDu * Screen1080.Scale) / 10;

        // The launcher's cell at row 2, column 1 (cell 21): not its top-left (0).
        ctx.Input(new UiInputEvent(UiInputKind.MouseMove, grid.X + 1.5f * pitch, grid.Y + 2.5f * pitch, 0, '\0', 0));
        Draw(ctx, part, props);
        Draw(ctx, part, props);

        Assert.NotEmpty(got.Hovered);
        Assert.All(got.Hovered, key => Assert.Equal(0, key));
        Assert.Empty(got.Used);
    }

    [Fact]
    public void A_click_on_a_free_cell_reports_it_only_where_the_owner_takes_free_cells()
    {
        var plain = Rig();
        ClickCell(plain.Ctx, plain.Part, plain.Props, 7);
        Assert.Empty(plain.Got.Used);

        var moving = Rig(useEmpty: true);
        ClickCell(moving.Ctx, moving.Part, moving.Props, 7);
        Assert.Equal([7], moving.Got.Used);
    }

    [Fact]
    public void With_an_item_picked_up_a_click_reports_where_its_top_left_goes_kept_on_the_grid()
    {
        var (ctx, part, props, got) = Rig(picked: 0, useEmpty: true);

        ClickCell(ctx, part, props, 59);   // the bottom-right cell: a 2x4 goes in at row 2, column 8

        Assert.Equal([28], got.Used);
    }

    [Fact]
    public void Each_item_is_drawn_once_over_its_size_in_cells()
    {
        var (ctx, _, _, _) = Rig();
        var grid = Named(ctx, "grid").Rect;
        float pitch = (grid.W + ItemGrid.GapDu * Screen1080.Scale) / 10;

        float gap = ItemGrid.GapDu * Screen1080.Scale;
        bool Well(UiRect r, int w, int h, int col, int row) =>
            Math.Abs(r.W - (w * pitch - gap)) < 1 && Math.Abs(r.H - (h * pitch - gap)) < 1
            && Math.Abs(r.X - (grid.X + col * pitch)) < 1 && Math.Abs(r.Y - (grid.Y + row * pitch)) < 1;

        // The grid is ten cells wide and six tall; the launcher's well is two by four of them at
        // the top-left, the shovel's one by three at column 4, and no cell well sits under either.
        Assert.Equal(6 * pitch - gap, grid.H, 1);
        Assert.Contains(Elements(ctx), e => Well(e.Rect, 2, 4, 0, 0));
        Assert.Contains(Elements(ctx), e => Well(e.Rect, 1, 3, 4, 0));
        Assert.DoesNotContain(Elements(ctx), e => Well(e.Rect, 1, 1, 1, 3));   // a free well inside the launcher's footprint
        Assert.Contains(Elements(ctx), e => Well(e.Rect, 1, 1, 1, 4));         // the control: the free well just under it
    }
}
