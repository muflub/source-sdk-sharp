using SourceSharp.Abi;
using SourceSharp.Client.Interop;
using SourceSharp.Client.Standalone;

using TF2.Descent.Shared;

namespace TF2.Descent.Client.Portal;

/// <summary>
/// The client's <c>tf2_descent_teleporter</c> (plan_descent_logic WO4): a town portal's pad,
/// TF2's teleporter in look. The model, place and team skin arrive on the entity's own block;
/// this spins the arms: it plays the server's <see cref="PortalNetState.Sequence"/> (stock's
/// charged teleporter's <c>ACT_OBJ_RUNNING</c>) from the moment the pad arrives.
/// <para>
/// An exit pad in town also shows where it goes (the death plan's M5): over its deck stands a
/// portal face drawn with the portal's view (<see cref="IPortalViews"/>, stock's
/// <c>WindowImposter</c> over a cube of the teleporter's place). The face turns about the
/// vertical to the eye, and the shader samples the cube along the eye's ray through each pixel,
/// so the picture shifts with the eye as a window's would. The pad draws in the translucent pass
/// (the face writes no depth), its model after the face.
/// </para>
/// </summary>
[ClientStandaloneEntity(PortalNetState.ClassName)]
public sealed class ClientPortalPad(IEngineEntityRender render, IFxRender fx, IPortalViews views) : ClientStandaloneEntity(render)
{
    /// <summary>The portal face: its width, its height, and how far above the deck (<c>PortalPlacement.Height</c>) its foot is.</summary>
    public const float FaceWidth = 40f, FaceHeight = 64f, FaceFoot = 12f + 4f;

    /// <summary>The draw's cull box: the pad's (TF2's 48 x 48 x 12) and the face over it.</summary>
    public static Vector CullMins => new(-24f, -24f, 0f);

    public static Vector CullMaxs => new(24f, 24f, FaceFoot + FaceHeight + 4f);

    public override string ClassName => PortalNetState.ClassName;

    [NetState] public PortalNetState State = new();

    private int _playing = -1;

    /// <summary>The sequence this client plays on the pad; -1 before any.</summary>
    public int Playing => _playing;

    public PortalEnd End => (PortalEnd)State.End;

    private bool _drawsFace;

    public override void OnSpawn()
    {
        _playing = -1;
        _drawsFace = false;
    }

    public override void OnDataChanged(ReadOnlySpan<byte> blob, DataUpdateType updateType)
    {
        if (End == PortalEnd.Exit && !_drawsFace)
        {
            _drawsFace = true;
            Render.SetCustomDraw(Handle, CullMins, CullMaxs);
            Render.SetBlending(Handle, translucent: true, ignoreZ: false, alpha: 255);
        }

        if (State.Sequence == _playing || State.Sequence < 0)
            return;
        _playing = State.Sequence;
        Render.PlaySequence(Handle, _playing, 1f, true);
    }

    /// <summary>The portal face with the view, when the portal has one; then the model.</summary>
    public override int OnDraw()
    {
        int material = views.MaterialOf(State.Portal);
        if (material != 0)
        {
            Span<FxVertex> quad = stackalloc FxVertex[4];
            FaceQuad(quad, Entities.GetOrigin(Handle), fx.View().Origin);
            fx.DrawQuads(material, quad, byteColor: true);
        }
        return DrawsModel;
    }

    /// <summary>
    /// The portal face over a pad standing at <paramref name="pad"/>: <see cref="FaceWidth"/> by
    /// <see cref="FaceHeight"/>, its foot <see cref="FaceFoot"/> above the pad's floor, upright
    /// and turned about the vertical to face <paramref name="eye"/> (east-facing for an eye
    /// straight above). Bottom left, top left, top right, bottom right, as the eye sees it.
    /// </summary>
    public static void FaceQuad(Span<FxVertex> quad, Vector pad, Vector eye)
    {
        float dx = eye.X - pad.X, dy = eye.Y - pad.Y;
        float len = MathF.Sqrt(dx * dx + dy * dy);
        // The face's right as the eye sees it: up crossed with the way to the eye.
        Vector right = len < 1e-3f ? new Vector(0f, 1f, 0f) : new Vector(-dy / len, dx / len, 0f);
        Vector half = right * (FaceWidth * 0.5f);
        Vector foot = new(pad.X, pad.Y, pad.Z + FaceFoot);
        Vector head = new(pad.X, pad.Y, pad.Z + FaceFoot + FaceHeight);
        Vector n = len < 1e-3f ? new Vector(1f, 0f, 0f) : new Vector(dx / len, dy / len, 0f);
        quad[0] = new FxVertex(foot - half, 0f, 1f, 255f, 255f, 255f, 255f, n);
        quad[1] = new FxVertex(head - half, 0f, 0f, 255f, 255f, 255f, 255f, n);
        quad[2] = new FxVertex(head + half, 1f, 0f, 255f, 255f, 255f, 255f, n);
        quad[3] = new FxVertex(foot + half, 1f, 1f, 255f, 255f, 255f, 255f, n);
    }
}
