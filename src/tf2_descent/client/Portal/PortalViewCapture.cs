using SourceSharp.Abi;
using SourceSharp.Client;
using SourceSharp.Client.Interop;
using TF2.Descent.Shared;

namespace TF2.Descent.Client.Portal;

/// <summary>What a capture came to: the six faces, or nothing (refused or timed out).</summary>
public delegate void PortalViewCaptured(int portal, int serial, byte[]? faces);

/// <summary>
/// Renders a town portal's view (the death plan's M5): the six faces of a cube at a point, one a
/// frame, into the client's second view target (<see cref="Target"/>), each read back once the
/// target says it was drawn (its draw count moved past the one seen when it was queued). The
/// faces are stock buildcubemaps' views (<see cref="PortalViewCubemap.FaceAngles"/>, 90 degrees,
/// square, no viewer, no viewmodel or HUD): a frame's render draws the queued view before the
/// main one (the client mode's PreRender, shell_view_targets.cpp). One capture at a time; a new
/// one replaces one under way, which ends unanswered.
/// </summary>
public interface IPortalViewCapture
{
    /// <summary>Starts capturing portal <paramref name="portal"/>'s view at <paramref name="origin"/>; <paramref name="done"/> hears how it ended.</summary>
    void Begin(int portal, int serial, Vector origin, PortalViewCaptured done);

    /// <summary>Whether a capture is under way.</summary>
    bool Busy { get; }
}

[HotReload(HotReload.Transient, "a capture in flight is dropped; the next portal asks again")]
[SideService(Side.Client, As = [typeof(IPortalViewCapture)])]
public sealed class PortalViewCapture(IViewTargets targets, ILog log) : IPortalViewCapture, IClientFrameThink, IClientLevelHook, IOrderedHook
{
    /// <summary>The view target the captures draw into: target 0 is the second camera's.</summary>
    public const int Target = 1;

    /// <summary>The planes stock's snapshot uses (TakeCubemapSnapshot: 8 and 28400).</summary>
    public const float ZNear = 8f, ZFar = 28400f;

    /// <summary>Frames a face may wait for its draw before the capture gives up.</summary>
    public const int WaitFrames = 60;

    /// <summary>With the lamp lights' frame order (1300) and after: its own place in the client's chains.</summary>
    public int HookOrder => 1310;

    private sealed class Job(int portal, int serial, Vector origin, PortalViewCaptured done)
    {
        public int Portal { get; } = portal;
        public int Serial { get; } = serial;
        public Vector Origin { get; } = origin;
        public PortalViewCaptured Done { get; } = done;
        public byte[] Faces { get; } = new byte[PortalViewCubemap.Faces * PortalViewCubemap.FaceBytes];
        public int Face { get; set; }
        public bool Queued { get; set; }
        public int DrawnBefore { get; set; }
        public int Waited { get; set; }
    }

    private Job? _job;

    public bool Busy => _job is not null;

    /// <summary>The view face <paramref name="face"/> is rendered with, at <paramref name="origin"/>.</summary>
    public static ViewTargetSetup FaceSetup(int face, Vector origin)
    {
        QAngle a = PortalViewCubemap.FaceAngles(face);
        return new ViewTargetSetup
        {
            OriginX = origin.X, OriginY = origin.Y, OriginZ = origin.Z,
            Pitch = a.Pitch, Yaw = a.Yaw, Roll = a.Roll,
            Fov = PortalViewCubemap.Fov, ZNear = ZNear, ZFar = ZFar,
            Width = PortalViewCubemap.Side, Height = PortalViewCubemap.Side,
            Flags = ViewTargetFlags.None,
        };
    }

    public void Begin(int portal, int serial, Vector origin, PortalViewCaptured done)
    {
        End(null);
        _job = new Job(portal, serial, origin, done);
        log.Msg(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"[TF2Descent/PortalView] capturing portal {portal}'s view (serial {serial}) at ({origin.X:0} {origin.Y:0} {origin.Z:0})\n"));
    }

    public void ClientThink(float frameTime)
    {
        if (_job is not { } job)
            return;

        if (job.Queued)
        {
            if (!targets.Info(Target, out var info) || info.Renders <= job.DrawnBefore)
            {
                if (++job.Waited > WaitFrames)
                {
                    log.Warning($"[TF2Descent/PortalView] portal {job.Portal}: face {job.Face} was never drawn; no view\n");
                    End(null);
                }
                return;
            }

            Span<byte> face = job.Faces.AsSpan(job.Face * PortalViewCubemap.FaceBytes, PortalViewCubemap.FaceBytes);
            if (!targets.Read(Target, PortalViewCubemap.Side, PortalViewCubemap.Side, face))
            {
                log.Warning($"[TF2Descent/PortalView] portal {job.Portal}: face {job.Face} could not be read back; no view\n");
                End(null);
                return;
            }
            job.Face++;
            job.Queued = false;
            if (job.Face == PortalViewCubemap.Faces)
            {
                log.Msg($"[TF2Descent/PortalView] portal {job.Portal}'s view captured\n");
                End(job.Faces);
                return;
            }
        }

        if (!targets.Info(Target, out var before) || !targets.Render(Target, FaceSetup(job.Face, job.Origin)))
        {
            log.Warning($"[TF2Descent/PortalView] portal {job.Portal}: view target {Target} refused face {job.Face}; no view\n");
            End(null);
            return;
        }
        job.DrawnBefore = before.Renders;
        job.Queued = true;
        job.Waited = 0;
    }

    /// <summary>A map's end ends a capture under way: its point belongs to the map.</summary>
    public void OnLevelShutdown() => End(null);

    private void End(byte[]? faces)
    {
        if (_job is not { } job)
            return;
        _job = null;
        job.Done(job.Portal, job.Serial, faces);
    }
}
