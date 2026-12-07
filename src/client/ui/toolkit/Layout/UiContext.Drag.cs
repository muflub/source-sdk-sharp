namespace SourceSharp.Client.Ui.Toolkit;

/// <summary>
/// What a drag carries: a kind the screen names (which list or grid it came from) and a value
/// in that kind's terms (an item's key, a row's index). The toolkit never reads either. Where
/// the source named what it holds (<see cref="UiFrame.DragSource(UiBox, int, int, UiRect)"/>),
/// the grab: the pointer's offset, px, from that thing's top-left when the drag began, so the
/// dragged thing moves with the hand as it was taken (the user's ruling of 2026-12-06); NaN
/// when none was named.
/// </summary>
public readonly record struct UiDragPayload(int Kind, int Value, float GrabX = float.NaN, float GrabY = float.NaN)
{
    /// <summary>The source named what it holds, so the grab is known.</summary>
    public bool Grabbed => !float.IsNaN(GrabX) && !float.IsNaN(GrabY);
}

/// <summary>
/// A drop target's view of the drag this frame: whether one is over it (by where it was laid
/// out last frame), and whether one was released on it this frame, with what it carried and
/// where, in pixels.
/// </summary>
public readonly record struct UiDropState(bool Over, bool Dropped, UiDragPayload Payload, float X, float Y);

// DRAG AND DROP (the Descent vendor's buy and sell by drag, 2026-12-06): a press on a drag
// source that moves past DragThresholdPx becomes a drag, carrying what the source last
// registered; while it lasts every frame knows what is dragged and where; a release ends it
// as a drop, which a target takes by its last-frame rect (so a child under the pointer
// cannot steal it), and which is no click. A press released before the threshold stays a
// click: click-to-pick keeps working beside dragging. Losing focus cancels a drag.
public sealed partial class UiContext
{
    /// <summary>How far, in pixels, the pointer moves with a button held before a press becomes a drag.</summary>
    public const float DragThresholdPx = 6f;

    private struct DragSource
    {
        public uint Id;
        public UiDragPayload Payload;
        public UiRect Held;       // what the source holds, px, as last laid out (the grab's origin)
        public bool HasHeld;
    }

    // This frame's registrations become next frame's sources: input is resolved against what
    // the last frame drew, as every other target is.
    private DragSource[] _dragSources = new DragSource[16];
    private int _dragSourceCount;
    private DragSource[] _dragSourcesNext = new DragSource[16];
    private int _dragSourceNextCount;

    private uint _dragId;

    /// <summary>A drag is under way (begun, not yet released).</summary>
    public bool Dragging { get; private set; }

    /// <summary>What the drag under way carries; default when none.</summary>
    public UiDragPayload DragPayload { get; private set; }

    /// <summary>A drag was released this frame.</summary>
    public bool Dropped { get; private set; }

    /// <summary>What the drag released this frame carried, and where it was released (pixels).</summary>
    public UiDragPayload DroppedPayload { get; private set; }

    public float DropX { get; private set; }

    public float DropY { get; private set; }

    /// <summary>Whether <paramref name="id"/> is the source of the drag under way.</summary>
    internal bool IsDragSource(uint id) => Dragging && _dragId == id && id != 0;

    /// <summary>
    /// Registers <paramref name="id"/> as a drag source carrying <paramref name="payload"/> for the
    /// next frame's input; with <paramref name="held"/>, what it holds (px), whose top-left the grab is measured from.
    /// </summary>
    internal void RegisterDragSource(uint id, UiDragPayload payload, UiRect? held = null)
    {
        var source = new DragSource { Id = id, Payload = payload, Held = held ?? default, HasHeld = held is not null };
        for (int i = 0; i < _dragSourceNextCount; i++)
        {
            if (_dragSourcesNext[i].Id == id)
            {
                _dragSourcesNext[i] = source;
                return;
            }
        }
        if (_dragSourceNextCount == _dragSourcesNext.Length)
            Array.Resize(ref _dragSourcesNext, _dragSourcesNext.Length * 2);
        _dragSourcesNext[_dragSourceNextCount++] = source;
    }

    /// <summary>The start of a frame's input: last frame's registrations become the sources, and last frame's drop is over.</summary>
    private void BeginDragInput()
    {
        (_dragSources, _dragSourcesNext) = (_dragSourcesNext, _dragSources);
        _dragSourceCount = _dragSourceNextCount;
        _dragSourceNextCount = 0;
        Dropped = false;
        DroppedPayload = default;
    }

    /// <summary>The pointer moved to (x, y): a held press on a source past the threshold begins its drag.</summary>
    private void DragMoved(float x, float y)
    {
        if (Dragging || _active == 0)
            return;
        float dx = x - DownX, dy = y - DownY;
        if (dx * dx + dy * dy < DragThresholdPx * DragThresholdPx)
            return;
        for (int i = 0; i < _dragSourceCount; i++)
        {
            if (_dragSources[i].Id != _active)
                continue;
            Dragging = true;
            _dragId = _active;
            ref var s = ref _dragSources[i];
            DragPayload = s.HasHeld ? s.Payload with { GrabX = DownX - s.Held.X, GrabY = DownY - s.Held.Y } : s.Payload;
            return;
        }
    }

    /// <summary>The button came up at (x, y): a drag under way ends as a drop there. True when it did (the release is no click).</summary>
    private bool DragReleased(float x, float y)
    {
        if (!Dragging)
            return false;
        Dropped = true;
        DroppedPayload = DragPayload;
        DropX = x;
        DropY = y;
        CancelDrag();
        return true;
    }

    private void CancelDrag()
    {
        Dragging = false;
        DragPayload = default;
        _dragId = 0;
    }
}
