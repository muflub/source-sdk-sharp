using System.Globalization;

using SourceSharp.Abi;
using SourceSharp.Client;
using SourceSharp.Client.Interop;
using TF2.Descent.Shared;

namespace TF2.Descent.Client.Ui;

/// <summary>
/// A pointer held on one row for a while, as if the mouse rested there (a live check of a hover
/// with no mouse to move): a cell of the hero's windows (<see cref="ItemPointer"/>, the owner
/// screen's keying) or a vendor's ware row (<see cref="WarePointer"/>), reported every frame
/// until <see cref="Until"/>. Released by a hold of nothing, the level's end, or the time.
/// </summary>
[HotReload(HotReload.Transient, "the screen's own state, built again from the caches as it draws; a reload closes nothing the core's windows keep")]
[SideService(Side.Client)]
public sealed class PointerHold(ItemPointer cells, WarePointer wares, IGameClock clock) : IClientFrameThink, IClientLevelHook, IOrderedHook
{
    /// <summary>After the portal captures (1310) in the client's frame.</summary>
    public int HookOrder => 1312;

    private PointerReport? _held;
    private int _row;

    public float Until { get; private set; } = float.NegativeInfinity;

    public bool Holding => _held is not null && clock.Now <= Until;

    /// <summary>Holds the cells' pointer (<paramref name="ware"/> false) or the wares' on <paramref name="row"/> for <paramref name="seconds"/>.</summary>
    public void Hold(bool ware, int row, float seconds)
    {
        _held = ware ? wares : cells;
        _row = row;
        Until = clock.Now + seconds;
        _held.Report(row);
    }

    public void Release()
    {
        _held = null;
        Until = float.NegativeInfinity;
    }

    public void ClientThink(float frameTime)
    {
        if (_held is null)
            return;
        if (clock.Now > Until)
        {
            Release();
            return;
        }
        _held.Report(_row);
    }

    public void OnLevelShutdown() => Release();
}

/// <summary><c>tf2_descent_ui_hover &lt;grid|ware|off&gt; [row] [seconds]</c>: holds the pointer on a row (cheats).</summary>
[ConCommand("tf2_descent_ui_hover",
            Help = "tf2_descent_ui_hover <grid|ware|off> [row] [seconds]: hold the pointer on a cell of the hero's windows (a backpack cell, a stash cell past the backpack's span, an equipped slot as -1-slot) or a vendor's ware row, as if the mouse rested there.",
            Flags = ConVarFlags.Cheat)]
public sealed class UiHoverCommand(PointerHold hold, ILog log)
{
    public void Execute(string what, int row = 0, float seconds = 10f)
    {
        switch (what)
        {
            case "grid":
            case "ware":
                hold.Hold(what == "ware", row, seconds);
                log.Msg(string.Create(CultureInfo.InvariantCulture, $"[TF2Descent/Ui] holding the {what} pointer on {row} for {seconds:0.#} s\n"));
                break;
            default:
                hold.Release();
                break;
        }
    }
}

/// <summary><c>tf2_descent_itemview_stats</c>: what the item views' draws have cost (the engine's count and main-thread times).</summary>
[ConCommand("tf2_descent_itemview_stats", Help = "tf2_descent_itemview_stats: the item views' draws since load, the last and slowest one's main-thread microseconds, and draws refused.")]
public sealed class ItemViewStatsCommand(IItemViewTargets items, ILog log)
{
    public void Execute()
    {
        var s = items.Stats();
        log.Msg(string.Create(CultureInfo.InvariantCulture,
            $"[TF2Descent/ItemView] draws {s.Draws}, last {s.LastMicros} us, slowest {s.MaxMicros} us, refused {s.Refused}\n"));
    }
}
