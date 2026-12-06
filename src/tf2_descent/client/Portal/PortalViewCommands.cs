using SourceSharp.Abi;
using SourceSharp.Client;

namespace TF2.Descent.Client.Portal;

/// <summary>
/// <c>tf2_descent_portalview_test &lt;portal&gt;</c>: shows a made-up cube on portal
/// <c>portal</c>'s pad, each face its own colour, a grid on it, lighter at its top (dev; the
/// death plan's P6a spike, and the face layout's live check).
/// </summary>
[ConCommand("tf2_descent_portalview_test", Flags = ConVarFlags.Cheat,
            Help = "tf2_descent_portalview_test <portal>: show a test cube on the portal's exit pad: +x red, -x cyan, +y green, -y magenta, +z blue, -z yellow; each in four bands, bright at the face's top")]
public sealed class PortalViewTestCommand(IPortalViews views, ILog log)
{
    public void Execute([ArgRange(1, ushort.MaxValue)] int portal)
    {
        bool shown = views.Show(portal, TestFaces());
        log.Msg(shown
            ? $"[TF2Descent/PortalView] tf2_descent_portalview_test: portal {portal} shows {views.Names[portal]}\n"
            : $"[TF2Descent/PortalView] tf2_descent_portalview_test: portal {portal}: refused\n");
    }

    /// <summary>The faces' colours: +x red, -x cyan, +y green, -y magenta, +z blue, -z yellow.</summary>
    public static ReadOnlySpan<byte> FaceColours => [
        220, 40, 40,   40, 220, 220,   40, 200, 40,   220, 40, 220,   50, 90, 230,   230, 210, 40];

    /// <summary>Six test faces: the face's colour, a white line every 16 pixels, in four bands from full light at the top to a quarter at the bottom.</summary>
    public static byte[] TestFaces()
    {
        const int side = PortalViewCubemap.Side;
        var faces = new byte[PortalViewCubemap.Faces * PortalViewCubemap.FaceBytes];
        for (int f = 0; f < PortalViewCubemap.Faces; f++)
        {
            for (int y = 0; y < side; y++)
            {
                float shade = 1f - 0.25f * (y * 4 / side);
                for (int x = 0; x < side; x++)
                {
                    int o = f * PortalViewCubemap.FaceBytes + (y * side + x) * 3;
                    bool line = x % 16 == 0 || y % 16 == 0;
                    for (int c = 0; c < 3; c++)
                        faces[o + c] = line ? (byte)255 : (byte)(FaceColours[f * 3 + c] * shade);
                }
            }
        }
        return faces;
    }
}

/// <summary>
/// <c>tf2_descent_portalview_capture &lt;portal&gt;</c>: captures a view at this client's eye and
/// shows it on portal <c>portal</c>'s pad (dev; the capture's live check without the trip).
/// </summary>
[ConCommand("tf2_descent_portalview_capture", Flags = ConVarFlags.Cheat,
            Help = "tf2_descent_portalview_capture <portal>: render a portal view at your eye and show it on the portal's exit pad")]
public sealed class PortalViewCaptureCommand(IPortalViewCapture capture, IPortalViews views, SourceSharp.Client.Interop.IFxRender fx, ILog log)
{
    public void Execute([ArgRange(1, ushort.MaxValue)] int portal)
        => capture.Begin(portal, 0, fx.MainViewOrigin(), (p, _, faces) =>
            log.Msg(faces is not null && views.Show(p, faces)
                ? $"[TF2Descent/PortalView] tf2_descent_portalview_capture: portal {p} shows {views.Names[p]}\n"
                : $"[TF2Descent/PortalView] tf2_descent_portalview_capture: portal {p}: no view\n"));
}
