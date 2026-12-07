using System;
using SourceSharp.Client.Ui;
using SourceSharp.Client.Ui.Toolkit;
using TF2.Descent.Client.Ui.Parts;

namespace TF2.Descent.Client.Ui.Screens;

/// <summary>
/// The stash screen (docs/plans/descent_ui.md §2.9): the account's shared
/// locker (D4) beside the backpack. Two <see cref="ItemGrid"/>s — one panel
/// instance, two <c>ui.Sub</c> keys — each under a capacity caption; the
/// stash's caption carries the highest Storage Plan rank note (D4). Each item
/// covers its size's cells (Diablo's stash); rows past the rolled capacity are
/// the 2d withdraw-only tail (the grid draws them dimmed, the items with the
/// lock chip). A click on a backpack item deposits it into the stash's first
/// fit; a click on a stash item withdraws it into the backpack's first fit;
/// both through <see cref="IDescentItemActions.Move"/>, and the server finds
/// the place (a full locker is its refusal, on the status line).
/// Move's indices are the owner-screen keying: backpack keys are
/// [0, bpSpan) and stash keys [bpSpan, ...), bpSpan the backpack grid's
/// <see cref="IDescentItemGridSource.KeySpan"/>, so an item's key here is its
/// key there.
/// </summary>
public sealed class Stash : UiScreen, IUiWindowed
{
    private readonly UiWindows _windows;
    private readonly IDescentItemGridSource _backpack;
    private readonly IDescentStash _stash;
    private readonly IDescentItemActions _actions;
    private readonly IDescentItemHover? _hover;
    private readonly ItemTooltip? _tooltip;
    private readonly Action<int> _useBackpack;
    private readonly Action<int> _useStash;
    private readonly Action<int> _hoverBackpack;
    private readonly Action<int> _hoverStash;

    // The tooltip's anchors: the last grid the pointer reported from (the
    // hover keys are the same owner-screen keying as Move's indices, so the
    // host knows which locker the cell lives in), and each side's grid box.
    private UiBox _bpAnchor;
    private UiBox _spAnchor;
    private int _lastHoverSide = 1;
    // The inspect modal (the Inventory's pattern): the cell key the grid's
    // button reports is the owner-screen keying Move uses - backpack cells
    // [0, BpSpan), stash cells from there on - so the host hands the button
    // the raw cell and shifts it per side.
    private readonly IDescentInspect? _inspect;
    private readonly IDescentInspectActions? _inspectActions;
    private readonly InspectModal? _inspectModal;
    private readonly IDescentInspectActions? _inspectBackpack, _inspectStash;

    private readonly IDescentTownStatus? _status;
    private readonly IDescentTownClose? _close;
    private readonly TownStatusLine _statusLine = new();

    public Stash(UiWindows windows, IDescentItemGridSource backpack, IDescentStash stash,
                 IDescentItemActions actions, ItemGrid grid,
                 IDescentItemHover? hover = null, ItemTooltip? tooltip = null,
                 IDescentInspect? inspect = null, IDescentInspectActions? inspectActions = null,
                 IDescentTownStatus? status = null, IDescentTownClose? close = null)
    {
        _close = close;
        _status = status;
        _windows = windows;
        _backpack = backpack;
        _stash = stash;
        _actions = actions;
        _hover = hover;
        _tooltip = tooltip;
        _inspect = inspect;
        _inspectActions = inspectActions;
        _inspectModal = inspect is null ? null : new InspectModal(inspect, inspectActions);
        Grid = grid;
        // The grid's click and hover callbacks, built once: Describe hands
        // out cached delegates, so the per-frame path allocates nothing
        // (SSUI001). The hover keys extend Move's owner-screen keying: a
        // backpack cell reports [0, bpSpan), a stash cell [bpSpan, …).
        _useBackpack = DepositFromBackpack;
        _useStash = WithdrawFromStash;
        _dropSizeBackpack = (kind, key) => kind == DragStash && Find(_stash, key) is { } it ? new GridDropSize(it.Width, it.Height, true, it.Item) : default;
        _dropSizeStash = (kind, key) => kind == DragBackpack && Find(_backpack, key) is { } it ? new GridDropSize(it.Width, it.Height, true, it.Item) : default;
        _dropBackpack = DropOnBackpack;
        _dropStash = DropOnStash;
        _hoverBackpack = cell => { _lastHoverSide = 0; _actions.Hover(cell); };
        _hoverStash = cell => { _lastHoverSide = 1; _actions.Hover(BpSpan + cell); };
        // The slot's button hands the interface its own grid's cell; each
        // side's adapter shifts stash cells onto the Move keying (BpSpan on).
        _inspectBackpack = _inspectActions is null ? null : new SideActions(this, false);
        _inspectStash = _inspectActions is null ? null : new SideActions(this, true);
    }

    /// <summary>One side's inspect sink: the grid hands its raw cell; the
    /// stash side's cells join the Move keying the host's view-model
    /// expects. Close and the view switch pass straight through.</summary>
    private sealed class SideActions(Stash owner, bool stashSide) : IDescentInspectActions
    {
        public void OpenInspect(int slotOrCell) => owner._inspectActions?.OpenInspect(stashSide ? owner.BpSpan + slotOrCell : slotOrCell);
        public void Close() => owner._inspectActions?.Close();
        public void ShowMounted(bool mounted) => owner._inspectActions?.ShowMounted(mounted);
    }

    public ItemGrid Grid { get; }

    /// <summary>The drags' kinds: an item of the backpack's locker, an item of the stash's.</summary>
    public const int DragBackpack = 1, DragStash = 2;

    private readonly Func<int, int, GridDropSize> _dropSizeBackpack;
    private readonly Func<int, int, GridDropSize> _dropSizeStash;
    private readonly Action<int, int, int> _dropBackpack;
    private readonly Action<int, int, int> _dropStash;

    /// <summary>The item keyed <paramref name="key"/> in a locker; null for none.</summary>
    private static DescentGridItem? Find(IDescentItemGridSource source, int key)
    {
        for (int i = 0; i < source.ItemCount; i++)
            if (source.Item(i).Key == key)
                return source.Item(i);
        return null;
    }

    /// <summary>A drag dropped on the backpack's locker: a backpack item moved there, a stash item withdrawn (the server puts it at the first fit).</summary>
    public void DropOnBackpack(int kind, int key, int cell)
    {
        if (kind == DragBackpack && key != cell)
            _actions.Move(key, cell);
        else if (kind == DragStash)
            WithdrawFromStash(key);
    }

    /// <summary>A drag dropped on the stash's locker: a backpack item deposited (the server puts it at the first fit; the stash has no moves of its own).</summary>
    public void DropOnStash(int kind, int key, int cell)
    {
        if (kind == DragBackpack)
            DepositFromBackpack(key);
    }

    public override string Name => "stash";

    /// <summary>Closed on the client (Esc, its x): the server ends the window's session (the whole run's F27).</summary>
    public override void Closed() => _close?.Closed(Name);

    /// <summary>The viewport panel the server opens this screen with (VGUIMenu): <c>descent_&lt;screen&gt;</c> (plan_descent_logic UI1).</summary>

    public override string? Panel => "descent_stash";

    public string WindowId => "stash";

    /// <summary>A locker's cell side: two ten-column grids and their panels side by side in the default window.</summary>
    public const float CellDu = 44;

    /// <summary>Below this window width (du) the two lockers stack instead of standing side by side.</summary>
    public const float StackBelowDu = 980;

    /// <summary>
    /// Wide by default (1120 x 560 du, clamped to the screen): the side-by-side
    /// pair is two grids of 44 du cells plus their panels. The minimum keeps one grid
    /// and its panel honest; below 980 du the pair stacks and the default
    /// height grows to keep both grids (captions included) inside the body.
    /// </summary>
    public static UiWindowSpec Spec(float screenW, float screenH)
    {
        float w = MathF.Min(1120f, MathF.Round(screenW * 0.92f));
        float h = MathF.Min(w < StackBelowDu ? 780f : 720f, MathF.Round(screenH * 0.92f));
        return new UiWindowSpec(w, h, 560, 430, screenW, screenH, StackBelowDu);
    }

    public override void Describe(ref UiFrame ui)
    {
        // Esc closes the modal first (the core dialogs' order).
        if (_inspect is { Showing: true } && ui.ConsumeKey((int)UiKey.Escape))
            _inspectActions?.Close();
        using (ui.Window(_windows, WindowId, "#Descent_Stash_Title", Spec(ui.DesignWidth, ui.DesignHeight)))
        {
            if (ui.Narrow)
            {
                // Narrow, the two grids stack taller than the window: the status line goes first, where it is seen.
                if (_status is { } top)
                    ui.Sub("status", _statusLine, new TownStatusProps(top.StatusToken, top.StatusData, top.StatusError));
                Side(ref ui, "#Descent_Stash_Backpack", _backpack, _useBackpack, _hoverBackpack, 0);
                Side(ref ui, "#Descent_Stash_Stash", _stash, _useStash, _hoverStash, 1, _stash.StoragePlanRankShown);
            }
            else
            {
                using (ui.Row(Space.L, Align.Start).Height(Size.Fill))
                {
                    Side(ref ui, "#Descent_Stash_Backpack", _backpack, _useBackpack, _hoverBackpack, 0);
                    Side(ref ui, "#Descent_Stash_Stash", _stash, _useStash, _hoverStash, 1, _stash.StoragePlanRankShown);
                }
            }

            // The tooltip last (the Inventory's pattern): the ItemGrid part
            // owns its cells, so the popup hangs from the side the pointer
            // last reported from — while a sample that forces Hovering with
            // no pointer falls back to the stash side, the screen's subject.
            // UI4: the server's word on the last deposit or withdrawal.
            if (!ui.Narrow && _status is { } st)
                ui.Sub("status", _statusLine, new TownStatusProps(st.StatusToken, st.StatusData, st.StatusError));

            if (!ui.Dragging && _hover is { Hovering: true } && _tooltip is not null)   // none while a drag is in flight
            {
                // At the pointer (the user's ruling of 2026-12-06); with none, hung from
                // the item under it when one is, else from the side last hovered.
                var (target, at, self) = Grid.TryHovered(ref ui, out var item)
                    ? (item, UiAnchor.BottomRight, UiAnchor.TopLeft)
                    : (_lastHoverSide == 0 ? _bpAnchor : _spAnchor, UiAnchor.BottomRight, UiAnchor.TopRight);
                using (ui.Overlay("tip").AnchorToPointer(target, at, self).Inset(Space.None, Space.XS))
                    ui.Sub("itemtip", _tooltip);
            }

            // The inspect modal last and modal (the Inventory's pattern).
            // Only while showing: a modal overlay takes every click even when empty (the Inventory's UI3 fix).
            if (_inspect is { Showing: true } && _inspectModal is { } modal)
                using (ui.Overlay("inspect", modal: true))
                    ui.Sub("inspect", modal);
        }
    }

    /// <summary>
    /// One locker: a raised panel with a caption row — the side's name, its
    /// used/capacity numbers (amber when the backpack runs past capacity, 2d)
    /// and, on the stash side, the Storage Plan rank note (D4) — then the grid,
    /// or the empty state when the locker holds nothing.
    /// </summary>
    private void Side(ref UiFrame ui, string nameToken, IDescentItemGridSource source,
                      Action<int> onUse, Action<int> onHover, int which, int planRank = -1)
    {
        var sideInspect = which == 0 ? _inspectBackpack : _inspectStash;
        float gridDu = ItemGrid.WidthOf(source.Columns, CellDu);
        using (ui.Panel(Space.M, Space.S).Height(ui.Narrow ? Size.Auto : Size.Fill))
        {
            using (ui.Row(Space.S).Width(Size.Du(gridDu)))
            {
                ui.Text(nameToken, Text.Caption).Width(Size.Fill).Elide();
                if (planRank >= 0)
                {
                    ui.Text("#Descent_Stash_PlanRank", Text.Caption, Tone.TextMuted);
                    ui.Number(planRank, Text.Caption, Tone.TextMuted);
                }
                ui.Text($"{source.UsedCells} / {source.Capacity}", Text.Number,
                        source.Overflow ? Tone.Warning : Tone.TextMuted);
            }
            if (source.ItemCount == 0)
                ui.EmptyState(UiShape.Lock, which == 0 ? "#Descent_Stash_BackpackEmpty" : "#Descent_Stash_Empty",
                              which == 0 ? "#Descent_Stash_BackpackEmptyBody" : "#Descent_Stash_EmptyBody")
                    .Width(Size.Du(gridDu));
            else
            {
                // The grid box is this side's tooltip anchor. A grid taller than the
                // window (the stash's 12 rows and up) scrolls inside its panel;
                // stacked narrow, each side shows six rows at a time.
                UiBox gridBox;
                using (ui.Scroll(which == 0 ? "bp-scroll" : "sp-scroll", Space.None)
                         .Width(Size.Du(gridDu + (float)Space.M))
                         .Height(ui.Narrow ? Size.Du(6 * (CellDu + ItemGrid.GapDu)) : Size.Fill))
                    gridBox = ui.Sub(which, Grid, new ItemGridProps(source, onHover, onUse, sideInspect, CellDu: CellDu,
                                                                    DragKind: which == 0 ? DragBackpack : DragStash,
                                                                    DropSize: which == 0 ? _dropSizeBackpack : _dropSizeStash,
                                                                    OnDrop: which == 0 ? _dropBackpack : _dropStash,
                                                                    MoveByDrag: which == 0));
                if (which == 0) _bpAnchor = gridBox; else _spAnchor = gridBox;
            }
        }
    }

    // ---- the moves (owner-screen keying; see the type's doc) -----------------

    /// <summary>A click on a backpack item: deposit it (the server puts it at the stash's first fit).</summary>
    private void DepositFromBackpack(int key)
    {
        if (_backpack.Cell(key) is null)
            return;
        _actions.Move(key, BpSpan);
    }

    /// <summary>A click on a stash item: withdraw it (the server puts it at the backpack's first fit).</summary>
    private void WithdrawFromStash(int key)
    {
        if (_stash.Cell(key) is null)
            return;
        _actions.Move(BpSpan + key, 0);
    }

    private int BpSpan => _backpack.KeySpan;
}
