using SourceSharp.Client.Ui;
using SourceSharp.Client.Ui.Toolkit;

using TF2.Descent.Client.Ui;
using TF2.Descent.Client.Ui.Parts;
using TF2.Descent.Client.Ui.Screens;

using Xunit;

using static SourceSharp.Tests.Ui.UiTestKit;

namespace SourceSharp.Tests.Ui;

/// <summary>
/// Dragging in the hero's windows (user 2026-12-06): in the inventory a bag item dragged within
/// the bag moves, onto a doll slot is equipped, onto a belt slot is belted; a worn item dragged onto
/// the bag comes off, a belt potion dragged onto the bag comes off into it. At the stash a backpack
/// item dragged onto the stash's locker is deposited and a stash item dragged onto the backpack's
/// is withdrawn. The moves are the existing verbs; the clicks still work beside them.
/// </summary>
public class DescentInventoryDragTests
{
    private static readonly ScreenInfo Screen1080 = Screen(1920, 1080);

    private sealed record Rig(UiContext Ctx, TestScreen.Describer Scene, FakeInvActions Actions, IDescentItemGridSource Bag);

    private static Rig Inventory(bool hovering = false)
    {
        var s = new UiSampleServices();
        var bag = new FakeInvBackpack();
        var actions = new FakeInvActions();
        var screen = InventorySamples.Build(s, new FakeInvEquip(), bag, new FakeInvHover { Hovering = hovering }, new FakeInvPurse(), new FakeInvBelt(), actions);
        TestScreen.Describer scene = (ref UiFrame ui) => screen.Describe(ref ui);
        var ctx = Frame(Frame(Context(), Screen1080, scene), Screen1080, scene);
        return new Rig(ctx, scene, actions, bag);
    }

    private static int KeyOf(IDescentItemGridSource grid, string name)
    {
        for (int i = 0; i < grid.ItemCount; i++)
            if (grid.Item(i).Item.BaseName == name)
                return grid.Item(i).Key;
        throw new InvalidOperationException($"no {name} in the grid");
    }

    /// <summary>The centre of the text element that reads <paramref name="text"/>, the <paramref name="nth"/> such.</summary>
    private static (float X, float Y) TextCentre(UiContext ctx, string text, int nth = 0)
    {
        var elements = Elements(ctx);
        for (int i = 0; i < elements.Length; i++)
            if (elements[i].Kind == UiElementKind.Text && RunText(ctx, i) == text && nth-- == 0)
                return (elements[i].Rect.X + elements[i].Rect.W / 2, elements[i].Rect.Y + elements[i].Rect.H / 2);
        throw new InvalidOperationException($"no text reads {text}");
    }

    /// <summary>The centre of the paper doll's first cell (the primary's: the doll's first column,
    /// top), found by its size: a doll cell draws the item's picture, not its name.</summary>
    private static (float X, float Y) DollPrimary(UiContext ctx)
    {
        float w = TF2.Descent.Client.Ui.Screens.Inventory.DollCellDu * Screen1080.Scale, h = ItemSlot.SizeDu * Screen1080.Scale;
        var cell = Elements(ctx).First(e => e.Kind == UiElementKind.Box && (e.Flags & UiElementFlags.Interactive) != 0
                                            && Math.Abs(e.Rect.W - w) < 1 && Math.Abs(e.Rect.H - h) < 1);
        return (cell.Rect.X + cell.Rect.W / 2, cell.Rect.Y + cell.Rect.H / 2);
    }

    private static (float X, float Y) CellCentre(UiContext ctx, int cell, string gridName = "grid", int nth = 0)
    {
        var grids = Elements(ctx).Where(e => NameOf(ctx, e) == gridName).ToArray();
        var grid = grids[nth].Rect;
        float pitch = (grid.W + ItemGrid.GapDu * Screen1080.Scale) / 10;
        return (grid.X + (cell % 10 + 0.5f) * pitch, grid.Y + (cell / 10 + 0.5f) * pitch);
    }

    private static void Send(UiContext ctx, TestScreen.Describer scene, UiInputKind kind, (float X, float Y) at)
    {
        int code = kind is UiInputKind.MouseDown or UiInputKind.MouseUp ? (int)UiKey.MouseLeft : 0;
        ctx.Input(new UiInputEvent(kind, at.X, at.Y, code, '\0', 0));
        Frame(ctx, Screen1080, scene);
    }

    private static void Drag(UiContext ctx, TestScreen.Describer scene, (float X, float Y) from, (float X, float Y) to)
    {
        Send(ctx, scene, UiInputKind.MouseMove, from);
        Send(ctx, scene, UiInputKind.MouseDown, from);
        Send(ctx, scene, UiInputKind.MouseMove, ((from.X + to.X) / 2, (from.Y + to.Y) / 2));
        Send(ctx, scene, UiInputKind.MouseMove, to);
        Send(ctx, scene, UiInputKind.MouseUp, to);
    }

    [Fact]
    public void A_bag_item_dragged_within_the_bag_moves()
    {
        var r = Inventory();
        int wrench = KeyOf(r.Bag, "Wrench");

        Drag(r.Ctx, r.Scene, CellCentre(r.Ctx, wrench), CellCentre(r.Ctx, 9));   // the top-right cell

        Assert.Equal((wrench, 9), (r.Actions.LastFrom, r.Actions.LastTo));
    }

    [Fact]
    public void A_bag_item_dragged_onto_a_doll_slot_is_equipped()
    {
        var r = Inventory();
        int revolver = KeyOf(r.Bag, "Revolver");

        Drag(r.Ctx, r.Scene, CellCentre(r.Ctx, revolver), DollPrimary(r.Ctx));

        Assert.Equal(revolver, r.Actions.LastUse);
        Assert.Equal(-1, r.Actions.LastFrom);
    }

    [Fact]
    public void A_worn_item_dragged_onto_the_bag_comes_off()
    {
        var r = Inventory();

        Drag(r.Ctx, r.Scene, DollPrimary(r.Ctx), CellCentre(r.Ctx, 9));

        Assert.Equal(-1 - (int)DescentEquipSlot.Primary, r.Actions.LastUse);
    }

    [Fact]
    public void A_bag_item_dragged_onto_a_belt_slot_is_belted()
    {
        var r = Inventory();
        int bottle = KeyOf(r.Bag, "Bottle");

        Drag(r.Ctx, r.Scene, CellCentre(r.Ctx, bottle), TextCentre(r.Ctx, "Vitality"));

        Assert.Equal((bottle, 1), (r.Actions.LastFrom, r.Actions.LastToBelt));
    }

    [Fact]
    public void A_belt_potion_dragged_onto_the_bag_comes_off_into_the_cell()
    {
        var r = Inventory();

        Drag(r.Ctx, r.Scene, TextCentre(r.Ctx, "Vitality"), CellCentre(r.Ctx, 9));

        Assert.Equal((1, 9), (r.Actions.LastOffBelt, r.Actions.LastTo));
    }

    [Fact]
    public void No_item_tooltip_shows_while_a_drag_is_in_flight()
    {
        var r = Inventory(hovering: true);
        Assert.Contains(Elements(r.Ctx), e => NameOf(r.Ctx, e) == "tip");   // the tooltip shows without a drag
        int wrench = KeyOf(r.Bag, "Wrench");

        var from = CellCentre(r.Ctx, wrench);
        Send(r.Ctx, r.Scene, UiInputKind.MouseMove, from);
        Send(r.Ctx, r.Scene, UiInputKind.MouseDown, from);
        Send(r.Ctx, r.Scene, UiInputKind.MouseMove, CellCentre(r.Ctx, 9));

        Assert.True(r.Ctx.Dragging);
        Assert.DoesNotContain(Elements(r.Ctx), e => NameOf(r.Ctx, e) == "tip");
    }

    [Fact]
    public void A_click_in_the_equip_mode_still_equips()
    {
        var r = Inventory();
        int wrench = KeyOf(r.Bag, "Wrench");
        var at = CellCentre(r.Ctx, wrench);

        Send(r.Ctx, r.Scene, UiInputKind.MouseMove, at);
        Send(r.Ctx, r.Scene, UiInputKind.MouseDown, at);
        Send(r.Ctx, r.Scene, UiInputKind.MouseUp, at);

        Assert.Equal(wrench, r.Actions.LastUse);
        Assert.Equal(-1, r.Actions.LastFrom);
    }

    //-------------------------------------------------------------------------
    // The stash
    //-------------------------------------------------------------------------

    private sealed record StashRig(UiContext Ctx, TestScreen.Describer Scene, FakeStashActions Actions, FakeStashBag Backpack, FakeStashLocker Locker);

    private static StashRig Stash()
    {
        var s = new UiSampleServices();
        var backpack = new FakeStashBag();
        var locker = new FakeStashLocker();
        var actions = new FakeStashActions();
        var screen = StashSamples.Build(s, backpack, locker, actions);
        TestScreen.Describer scene = (ref UiFrame ui) => screen.Describe(ref ui);
        var ctx = Frame(Frame(Context(), Screen1080, scene), Screen1080, scene);
        return new StashRig(ctx, scene, actions, backpack, locker);
    }

    [Fact]
    public void A_backpack_item_dragged_onto_the_stash_is_deposited()
    {
        var r = Stash();
        int nature = KeyOf(r.Backpack, "Force-A-Nature");

        Drag(r.Ctx, r.Scene, CellCentre(r.Ctx, nature, nth: 0), CellCentre(r.Ctx, 9, nth: 1));

        Assert.Equal([(nature, r.Backpack.KeySpan)], r.Actions.Moves);
    }

    [Fact]
    public void A_stash_item_dragged_onto_the_backpack_is_withdrawn()
    {
        var r = Stash();
        int targardite = KeyOf(r.Locker, "Targardite");

        Drag(r.Ctx, r.Scene, CellCentre(r.Ctx, targardite, nth: 1), CellCentre(r.Ctx, 9, nth: 0));

        Assert.Equal([(r.Backpack.KeySpan + targardite, 0)], r.Actions.Moves);
    }
}
