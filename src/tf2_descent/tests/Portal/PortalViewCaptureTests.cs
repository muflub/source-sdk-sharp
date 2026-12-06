extern alias client;

using SourceSharp.Abi;

using Xunit;

using Capture = client::TF2.Descent.Client.Portal.PortalViewCapture;
using Cube = client::TF2.Descent.Client.Portal.PortalViewCubemap;
using IViewTargets = client::SourceSharp.Client.Interop.IViewTargets;
using PortalViewCaptured = client::TF2.Descent.Client.Portal.PortalViewCaptured;
using ViewTargetInfo = client::SourceSharp.Client.Interop.ViewTargetInfo;

namespace TF2.Descent.Tests.Portal;

/// <summary>
/// The client's half of a portal's view (the death plan's M5, P6b-c): the six faces rendered one
/// a frame into the second view target at stock buildcubemaps' angles and read back once drawn,
/// the faces sent up in chunks, and the parts from the town put on the pad.
/// </summary>
public sealed class PortalViewCaptureTests
{
    /// <summary>A view target that draws a queued view at the next frame's render (when <see cref="Draws"/>), and reads back the face's number.</summary>
    private sealed class Targets : IViewTargets
    {
        public List<(int Target, ViewTargetSetup Setup)> Queued { get; } = [];
        public int Renders { get; private set; }
        public bool Draws { get; set; } = true;
        public bool Refuse { get; set; }
        public bool RefuseRead { get; set; }
        private bool _pending;

        public bool Render(int target, in ViewTargetSetup setup)
        {
            if (Refuse)
                return false;
            Queued.Add((target, setup));
            _pending = true;
            return true;
        }

        public bool Info(int target, out ViewTargetInfo info)
        {
            info = new ViewTargetInfo(512, 512, 7, Renders);
            return true;
        }

        public bool Read(int target, int width, int height, Span<byte> rgb)
        {
            if (RefuseRead)
                return false;
            rgb.Fill((byte)(Queued.Count * 10));
            return true;
        }

        /// <summary>The frame's render: the queued view drawn.</summary>
        public void Frame()
        {
            if (_pending && Draws)
                Renders++;
            _pending = false;
        }
    }

    private sealed class NullLog : ILog
    {
        public void Msg(string message) { }
        public void Warning(string message) { }
    }

    private static (Capture Capture, Targets Targets, List<byte[]?> Done) Rig()
    {
        var targets = new Targets();
        var done = new List<byte[]?>();
        var capture = new Capture(targets, new NullLog());
        return (capture, targets, done);
    }

    private static void Run(Capture capture, Targets targets, int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            capture.ClientThink(0.016f);
            targets.Frame();
        }
    }

    [Fact]
    public void Each_face_is_rendered_into_the_second_target_at_stocks_angles_square_and_without_the_viewer()
    {
        var (capture, targets, done) = Rig();
        var at = new Vector(10, 20, 30);

        capture.Begin(5, 1, at, (_, _, f) => done.Add(f));
        Run(capture, targets, 7);

        Assert.Equal(6, targets.Queued.Count);
        for (int f = 0; f < 6; f++)
        {
            var (target, s) = targets.Queued[f];
            Assert.Equal(Capture.Target, target);
            Assert.Equal(Cube.FaceAngles(f), new QAngle(s.Pitch, s.Yaw, s.Roll));
            Assert.Equal(at, new Vector(s.OriginX, s.OriginY, s.OriginZ));
            Assert.Equal((90f, Cube.Side, Cube.Side), (s.Fov, s.Width, s.Height));
            Assert.Equal(ViewTargetFlags.None, s.Flags);
        }
        Assert.Equal(1, Capture.Target);
    }

    [Fact]
    public void The_faces_are_read_back_in_order_once_each_is_drawn()
    {
        var (capture, targets, done) = Rig();

        capture.Begin(5, 1, default, (_, _, f) => done.Add(f));
        Run(capture, targets, 7);

        byte[] faces = Assert.Single(done)!;
        for (int f = 0; f < 6; f++)
            Assert.Equal((f + 1) * 10, faces[f * Cube.FaceBytes]);
        Assert.False(capture.Busy);
    }

    [Fact]
    public void A_face_not_yet_drawn_is_not_read()
    {
        var (capture, targets, done) = Rig();
        targets.Draws = false;

        capture.Begin(5, 1, default, (_, _, f) => done.Add(f));
        Run(capture, targets, 10);

        Assert.Single(targets.Queued);
        Assert.Empty(done);
        Assert.True(capture.Busy);
    }

    [Fact]
    public void A_face_never_drawn_ends_the_capture_with_no_view()
    {
        var (capture, targets, done) = Rig();
        targets.Draws = false;

        capture.Begin(5, 1, default, (_, _, f) => done.Add(f));
        Run(capture, targets, Capture.WaitFrames + 3);

        Assert.Equal([null], done);
    }

    [Fact]
    public void A_refused_view_or_read_ends_the_capture_with_no_view()
    {
        var (capture, targets, done) = Rig();
        targets.Refuse = true;
        capture.Begin(5, 1, default, (_, _, f) => done.Add(f));
        Run(capture, targets, 1);

        var (capture2, targets2, done2) = Rig();
        targets2.RefuseRead = true;
        capture2.Begin(5, 1, default, (_, _, f) => done2.Add(f));
        Run(capture2, targets2, 3);

        Assert.Equal([null], done);
        Assert.Equal([null], done2);
    }

    [Fact]
    public void A_new_capture_or_the_maps_end_ends_the_one_under_way_unanswered()
    {
        var (capture, targets, done) = Rig();
        var ended = new List<int>();

        capture.Begin(5, 1, default, (p, _, f) => { ended.Add(p); done.Add(f); });
        capture.Begin(6, 2, default, (p, _, f) => { ended.Add(p); done.Add(f); });
        capture.OnLevelShutdown();

        Assert.Equal([5, 6], ended);
        Assert.Equal([null, null], done);
    }
}
