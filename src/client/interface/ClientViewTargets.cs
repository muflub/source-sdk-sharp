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
