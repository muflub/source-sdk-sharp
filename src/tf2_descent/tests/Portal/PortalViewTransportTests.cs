extern alias client;

using SourceSharp.Abi;

using Xunit;

using Capture = client::TF2.Descent.Client.Portal.PortalViewCapture;
using Cube = client::TF2.Descent.Client.Portal.PortalViewCubemap;
using ClientEngine = client::SourceSharp.Abi.RecordingEngine;
using IPortalViewCapture = client::TF2.Descent.Client.Portal.IPortalViewCapture;
using IPortalViews = client::TF2.Descent.Client.Portal.IPortalViews;
using IViewTargets = client::SourceSharp.Client.Interop.IViewTargets;
using PortalViewCaptured = client::TF2.Descent.Client.Portal.PortalViewCaptured;
using PortalViewPart = client::TF2.Descent.Shared.PortalViewPart;
using PortalViewTransport = client::TF2.Descent.Client.Portal.PortalViewTransport;
using PortalViewWire = client::TF2.Descent.Shared.PortalViewWire;
using ViewTargetInfo = client::SourceSharp.Client.Interop.ViewTargetInfo;

namespace TF2.Descent.Tests.Portal;

/// <summary>
/// The client's side of a portal view's trip (the death plan's M5, P6c): the server's ask starts
/// a capture, the faces go up packed one chunk a frame, and the town's parts go on the pad.
/// </summary>
public sealed class PortalViewTransportTests
{
    private sealed class NullLog : ILog
    {
        public void Msg(string message) { }
        public void Warning(string message) { }
    }

    private sealed class StubCapture : IPortalViewCapture
    {
        public PortalViewCaptured? Done { get; private set; }
        public (int Portal, int Serial, Vector At)? Begun { get; private set; }
        public bool Busy => Done is not null;
        public void Begin(int portal, int serial, Vector origin, PortalViewCaptured done) { Begun = (portal, serial, origin); Done = done; }
    }

    /// <summary>The client's net channel: the recording engine, answering <paramref name="sends"/> to every send.</summary>
    private static ClientEngine Net(bool sends = true) => new ClientEngine().Returns("Networking.SendServerMessage", sends);

    /// <summary>Every send asked of the channel, answered or refused.</summary>
    private static List<(string Key, byte[] Payload)> Sent(ClientEngine net) =>
        [.. net.AllOf("Networking.SendServerMessage").Select(c => ((string)c.Arg(0)!, (byte[])c.Arg(1)!))];

    private sealed class Views : IPortalViews
    {
        public List<(int Portal, byte[] Faces)> Shown { get; } = [];
        public int MaterialOf(int portal) => 0;
        public bool Show(int portal, ReadOnlySpan<byte> faces) { Shown.Add((portal, faces.ToArray())); return true; }
        public IReadOnlyDictionary<int, string> Names { get; } = new Dictionary<int, string>();
    }

    /// <summary>Faces that pack to several chunks: a quarter of their bytes noise.</summary>
    private static byte[] Faces()
    {
        var faces = new byte[PortalViewWire.FacesBytes];
        new Random(7).NextBytes(faces.AsSpan(0, faces.Length / 4));
        return faces;
    }

    [Fact]
    public void The_servers_ask_starts_a_capture_there()
    {
        var capture = new StubCapture();
        var transport = new PortalViewTransport(capture, new Views(), Net(), new NullLog());

        transport.OnPortalCapture(5, 3, new Vector(1, 2, 3));

        Assert.Equal((5, 3, new Vector(1, 2, 3)), capture.Begun);
    }

    [Fact]
    public void A_captured_view_goes_up_packed_one_chunk_a_frame()
    {
        var capture = new StubCapture();
        var net = Net();
        var transport = new PortalViewTransport(capture, new Views(), net, new NullLog());
        transport.OnPortalCapture(5, 3, default);
        byte[] faces = Faces();
        byte[] packed = PortalViewWire.Pack(faces);
        int count = PortalViewWire.PartCount(packed.Length, PortalViewWire.ChunkBytes);
        Assert.True(count > 1, $"the view packs to {count} chunk(s); the fact needs several");

        capture.Done!(5, 3, faces);
        transport.ClientThink(0.016f);
        Assert.Single(Sent(net));
        for (int i = 1; i < count + 3; i++)
            transport.ClientThink(0.016f);

        Assert.Equal(count, Sent(net).Count);
        Assert.All(Sent(net), s => Assert.Equal(PortalViewWire.Key, s.Key));
        for (int i = 0; i < count; i++)
            Assert.Equal(PortalViewWire.Chunk(5, 3, packed, i), Sent(net)[i].Payload);
    }

    [Fact]
    public void A_chunk_the_channel_refuses_is_sent_again()
    {
        var capture = new StubCapture();
        var net = Net(sends: false);
        var transport = new PortalViewTransport(capture, new Views(), net, new NullLog());
        transport.OnPortalCapture(5, 3, default);
        capture.Done!(5, 3, Faces());
        int waiting = transport.Waiting;

        transport.ClientThink(0.016f);
        net.Returns("Networking.SendServerMessage", true);
        transport.ClientThink(0.016f);

        Assert.Equal(waiting - 1, transport.Waiting);
        var tries = Sent(net);
        Assert.Equal(2, tries.Count);
        Assert.Equal(tries[0].Payload, tries[1].Payload);
    }

    [Fact]
    public void No_view_sends_nothing()
    {
        var capture = new StubCapture();
        var net = Net();
        var transport = new PortalViewTransport(capture, new Views(), net, new NullLog());
        transport.OnPortalCapture(5, 3, default);

        capture.Done!(5, 3, null);
        transport.ClientThink(0.016f);

        Assert.Empty(Sent(net));
    }

    [Fact]
    public void The_towns_parts_put_the_view_on_its_pad()
    {
        var views = new Views();
        var transport = new PortalViewTransport(new StubCapture(), views, Net(), new NullLog());
        byte[] faces = Faces();
        byte[] packed = PortalViewWire.Pack(faces);
        int count = PortalViewWire.PartCount(packed.Length, PortalViewPart.MaxBytes);

        for (int i = count - 1; i >= 0; i--)
        {
            int at = i * PortalViewPart.MaxBytes;
            transport.OnPortalViewPart(9, 4, i, count, packed[at..Math.Min(packed.Length, at + PortalViewPart.MaxBytes)]);
        }

        var shown = Assert.Single(views.Shown);
        Assert.Equal(9, shown.Portal);
        Assert.True(PortalViewWire.TryUnpack(packed, out byte[] expected));
        Assert.Equal(expected, shown.Faces);
    }
}
