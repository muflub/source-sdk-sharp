using SourceSharp.Client.Ui;
using SourceSharp.Client.Ui.Toolkit;

using TF2.Descent.Client.Ui;
using TF2.Descent.Client.Ui.Parts;
using TF2.Descent.Client.Ui.Screens;

using Xunit;

using static SourceSharp.Tests.Ui.UiTestKit;

namespace SourceSharp.Tests.Ui;

/// <summary>
/// The vendor trades by drag (user 2026-12-06): a ware row dragged onto the player's grid is
/// bought into the cell it is dropped on; an item of the grid dragged onto the wares list is sold;
/// one dragged within the grid moves; a click on a row still chooses it for the footer's button.
/// </summary>
public class DescentVendorDragTests
{
    private static readonly ScreenInfo Screen1080 = Screen(1920, 1080);

    private sealed record Rig(UiContext Ctx, TestScreen.Describer Scene, FakeWareActions Actions, FakeInvActions Moves, FakeWareHover Hover);

    private static Rig NewRig()
    {
        var s = new UiSampleServices();
        s.Add<IUiWindowStore>(new MemoryWindowStore());
        s.Add<IDescentVendor>(new FakeWareVendor
        {
            Kind = DescentVendorKind.Weapons,
            VendorNameToken = "#Descent_Vendor_Hale",
            StanceToken = "#Descent_Vendor_Stance_Weapons",
            PlayerAustralium = 1200,
            SellTab = true,
            BuyWares = [new DescentWare(Item("Rocket Launcher"), 90, true, 2, 4), new DescentWare(Item("Knife"), 9, true, 1, 3)],
            SellWares = [],
        });
        // The player's grid: a scattergun (2x3) at the top-left.
        s.Add<IDescentItemGridSource>(new FakeWareGrid { Capacity = 40, Items = [Item("Scattergun")] });
        var actions = new FakeWareActions();
        s.Add<IDescentVendorActions>(actions);
        var moves = new FakeInvActions();
        s.Add<IDescentItemActions>(moves);
        var hover = new FakeWareHover();
        s.Add<IDescentVendorHover>(hover);
        s.Add<IDescentItemHover>(new FakeVendorItemHover());
        var vendor = s.Create<Vendor>();
        TestScreen.Describer scene = (ref UiFrame ui) => vendor.Describe(ref ui);
        var ctx = Frame(Frame(Context(), Screen1080, scene), Screen1080, scene);
        return new Rig(ctx, scene, actions, moves, hover);
    }

    private static DescentItemView Item(string name) =>
        new(name, DescentRarity.Stock, 10, true, 10, 10, 0, false, false, false, false);

    /// <summary>The centre of the text element that reads <paramref name="text"/>.</summary>
    private static (float X, float Y) TextCentre(UiContext ctx, string text)
    {
        var elements = Elements(ctx);
        for (int i = 0; i < elements.Length; i++)
            if (elements[i].Kind == UiElementKind.Text && RunText(ctx, i) == text)
                return (elements[i].Rect.X + elements[i].Rect.W / 2, elements[i].Rect.Y + elements[i].Rect.H / 2);
        throw new InvalidOperationException($"no text reads {text}");
    }

    private static (float X, float Y) CellCentre(UiContext ctx, int cell)
    {
        var grid = Named(ctx, "grid").Rect;
        float pitch = (grid.W + ItemGrid.GapDu * Screen1080.Scale) / 10;
        return (grid.X + (cell % 10 + 0.5f) * pitch, grid.Y + (cell / 10 + 0.5f) * pitch);
    }

    private static void Send(Rig r, UiInputKind kind, (float X, float Y) at)
    {
        int code = kind is UiInputKind.MouseDown or UiInputKind.MouseUp ? (int)UiKey.MouseLeft : 0;
        r.Ctx.Input(new UiInputEvent(kind, at.X, at.Y, code, '\0', 0));
        Frame(r.Ctx, Screen1080, r.Scene);
    }

    private static void Drag(Rig r, (float X, float Y) from, (float X, float Y) to)
    {
        Hold(r, from, to);
        Send(r, UiInputKind.MouseUp, to);
    }

    /// <summary>A drag carried to <paramref name="to"/> and not released: in flight.</summary>
    private static void Hold(Rig r, (float X, float Y) from, (float X, float Y) to)
    {
        Send(r, UiInputKind.MouseMove, from);
        Send(r, UiInputKind.MouseDown, from);
        Send(r, UiInputKind.MouseMove, ((from.X + to.X) / 2, (from.Y + to.Y) / 2));
        Send(r, UiInputKind.MouseMove, to);
    }

    private static bool HasNamed(UiContext ctx, string name) => Elements(ctx).Any(e => NameOf(ctx, e) == name);

    [Fact]
    public void A_ware_dragged_onto_the_grid_is_bought_into_the_cell_it_is_dropped_on()
    {
        var r = NewRig();

        Drag(r, TextCentre(r.Ctx, "Knife"), CellCentre(r.Ctx, 15));   // row 1, column 5: free for a 1x3

        Assert.Equal(("buy-at", 1, 15), (r.Actions.Last, r.Actions.LastIndex, r.Actions.LastCell));
    }

    [Fact]
    public void An_item_of_the_grid_dragged_onto_the_wares_is_sold()
    {
        var r = NewRig();

        Drag(r, CellCentre(r.Ctx, 11), TextCentre(r.Ctx, "Rocket Launcher"));   // the scattergun, onto the list

        Assert.Equal(("sell", 0), (r.Actions.Last, r.Actions.LastIndex));
        Assert.Equal(-1, r.Moves.LastFrom);
    }

    [Fact]
    public void An_item_dragged_within_the_grid_moves()
    {
        var r = NewRig();

        Drag(r, CellCentre(r.Ctx, 11), CellCentre(r.Ctx, 16));   // the scattergun taken by its cell 11, one right and down of its corner

        Assert.Equal((0, 5), (r.Moves.LastFrom, r.Moves.LastTo));   // its corner goes where the ghost's was: 16 less (1, 1)
        Assert.NotEqual("sell", r.Actions.Last);       // a move, no trade
        Assert.NotEqual("buy-at", r.Actions.Last);
    }

    [Fact]
    public void A_click_on_a_ware_row_still_chooses_it_for_the_button()
    {
        var r = NewRig();
        var at = TextCentre(r.Ctx, "Knife");
        Send(r, UiInputKind.MouseMove, at);
        Send(r, UiInputKind.MouseDown, at);
        Send(r, UiInputKind.MouseUp, at);

        var buy = Named(r.Ctx, "act");
        var button = (buy.Rect.X + buy.Rect.W / 2, buy.Rect.Y + buy.Rect.H / 2);
        Send(r, UiInputKind.MouseMove, button);
        Send(r, UiInputKind.MouseDown, button);
        Send(r, UiInputKind.MouseUp, button);

        Assert.Equal(("buy", 1), (r.Actions.Last, r.Actions.LastIndex));
    }

    [Fact]
    public void No_ware_tooltip_shows_while_a_drag_is_in_flight()
    {
        var r = NewRig();
        r.Hover.WareIndex = 0;                      // the host reports a ware hovered
        Frame(r.Ctx, Screen1080, r.Scene);
        Assert.True(HasNamed(r.Ctx, "waretip"));       // the popup shows without a drag

        Hold(r, CellCentre(r.Ctx, 11), TextCentre(r.Ctx, "Rocket Launcher"));   // the scattergun carried over the list

        Assert.True(r.Ctx.Dragging);
        Assert.False(HasNamed(r.Ctx, "waretip"));
    }
}
