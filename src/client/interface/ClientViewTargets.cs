using SourceSharp.Abi;

namespace SourceSharp.Client.Interop;

/// <summary>A render target's facts: its size, the vgui texture id that samples it, and the views drawn into it since load.</summary>
public readonly record struct ViewTargetInfo(int Width, int Height, int Texture, int Renders);

/// <summary>
/// The second cameras' render targets (lane camproto): IShimViewClient's
/// <c>RenderViewToTarget</c> and <c>ViewTargetInfo</c>. What to draw and when
/// is the caller's; native carries a queued view out at the frame's render
/// (shell_view_targets.cpp).
/// </summary>
public interface IViewTargets
{
    /// <summary>Queues <paramref name="setup"/> for this frame's render into <paramref name="target"/>; false when refused.</summary>
    bool Render(int target, in ViewTargetSetup setup);

    /// <summary>The target's facts, or false when there is no such target.</summary>
    bool Info(int target, out ViewTargetInfo info);

    /// <summary>
    /// The target's top left <paramref name="width"/> x <paramref name="height"/> as RGB888, rows
    /// top first, into <paramref name="rgb"/>: what the last view drawn into it shows. False when
    /// refused (no such target, a size outside it, too small a span, or a draw under way).
    /// </summary>
    bool Read(int target, int width, int height, Span<byte> rgb);
}

/// <summary>The item views' draw counts: draws since load, the last one's and the slowest one's main-thread time (microseconds), and draws refused at the render.</summary>
public readonly record struct ItemViewStats(int Draws, int LastMicros, int MaxMicros, int Refused);

/// <summary>
/// One model drawn alone into a view target (IShimViewClient's <c>ItemViewQueue</c>,
/// <c>ItemViewBounds</c>, <c>ItemViewStats</c>): what to draw, where it stands, the camera, the
/// light and the size are the caller's; native draws the model at rest at the frame's render
/// (shell_view_targets.cpp). The target's texture id is <see cref="IViewTargets.Info"/>'s.
/// </summary>
public interface IItemViewTargets
{
    /// <summary>Queues <paramref name="model"/> for this frame's render into <paramref name="target"/>; false when refused.</summary>
    bool Draw(int target, string model, in ItemViewSetup setup);

    /// <summary>The model's render bounds, loading it; false for a model that does not load.</summary>
    bool Bounds(string model, out Float3 mins, out Float3 maxs);

    /// <summary>What the draws have cost.</summary>
    ItemViewStats Stats();
}

/// <summary>
/// Several models drawn together into a view target (IShimViewClient's <c>CharacterViewQueue</c>
/// and <c>CharacterViewStats</c>): a hero, his weapon and his cosmetics, each posed by the
/// bone-to-world matrices the caller built (12 floats a bone). The camera, the light and the size
/// are the setup's; its model origin and angles place nothing, the bones do. Native draws the
/// parts at the frame's render (shell_view_targets.cpp). The target's texture id is
/// <see cref="IViewTargets.Info"/>'s.
/// </summary>
public interface ICharacterViewTargets
{
    /// <summary>
    /// Queues the parts for this frame's render into <paramref name="target"/>: each part's name
    /// is the NUL-terminated UTF-8 at its offset in <paramref name="names"/>, its bones its run of
    /// <paramref name="bones"/>. False when refused.
    /// </summary>
    bool Draw(int target, in ItemViewSetup setup, ReadOnlySpan<CharacterViewPart> parts, ReadOnlySpan<byte> names,
              ReadOnlySpan<float> bones);

    /// <summary>What the character draws have cost (<see cref="ItemViewStats.Refused"/> counts parts refused at the render).</summary>
    ItemViewStats Stats();
}
