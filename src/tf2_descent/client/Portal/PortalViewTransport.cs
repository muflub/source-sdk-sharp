using SourceSharp.Abi;
using SourceSharp.Client;

using TF2.Descent.Shared;

namespace TF2.Descent.Client.Portal;

/// <summary>
/// A town portal's view on this client's side of the wire (the death plan's M5, P6c). On a
/// level, the server's ask (<see cref="IPortalCaptureHook"/>) starts a capture
/// (<see cref="IPortalViewCapture"/>); the faces are packed (<see cref="PortalViewWire.Pack"/>)
/// and sent up, one chunk a frame (<see cref="PortalViewWire.Key"/>). In town, the server's parts
/// (<see cref="IPortalViewPartHook"/>) are put back together and the view goes on the exit pad
/// (<see cref="IPortalViews"/>).
/// </summary>
[HotReload(HotReload.Transient, "chunks in flight are dropped; the next portal asks again")]
[SideService(Side.Client)]
public sealed class PortalViewTransport(IPortalViewCapture capture, IPortalViews views, IEngineNetworking network, ILog log)
    : IPortalCaptureHook, IPortalViewPartHook, IClientFrameThink, IClientLevelHook, IOrderedHook
{
    /// <summary>After the capture's frame think (1310).</summary>
    public int HookOrder => 1320;

    /// <summary>Frames a chunk the channel refuses is tried again before the upload is dropped.</summary>
    public const int SendTries = 300;

    private readonly Queue<byte[]> _chunks = new();
    private readonly PortalViewParts _parts = new();
    private int _refused;

    /// <summary>Chunks waiting to go up.</summary>
    public int Waiting => _chunks.Count;

    public void OnPortalCapture(int portal, int serial, Vector origin) => capture.Begin(portal, serial, origin, Captured);

    private void Captured(int portal, int serial, byte[]? faces)
    {
        if (faces is null)
            return;
        byte[] packed = PortalViewWire.Pack(faces);
        int count = PortalViewWire.PartCount(packed.Length, PortalViewWire.ChunkBytes);
        _chunks.Clear();
        for (int i = 0; i < count; i++)
            _chunks.Enqueue(PortalViewWire.Chunk(portal, serial, packed, i));
        _refused = 0;
        log.Msg($"[TF2Descent/PortalView] portal {portal}'s view goes up: {packed.Length} bytes in {count} chunks\n");
    }

    public void ClientThink(float frameTime)
    {
        if (!_chunks.TryPeek(out byte[]? chunk))
            return;
        if (network.SendServerMessage(PortalViewWire.Key, chunk))
        {
            _chunks.Dequeue();
            _refused = 0;
            return;
        }
        if (++_refused > SendTries)
        {
            log.Warning($"[TF2Descent/PortalView] the channel refused a view chunk {SendTries} times; the view is dropped\n");
            _chunks.Clear();
        }
    }

    public void OnPortalViewPart(int portal, int serial, int index, int count, byte[] bytes)
    {
        byte[]? blob = _parts.Add(0, portal, serial, index, count, bytes, PortalViewPart.MaxBytes);
        if (blob is null)
            return;
        if (!PortalViewWire.TryUnpack(blob, out byte[] faces))
        {
            log.Warning($"[TF2Descent/PortalView] portal {portal}: the view sent is not six faces; not shown\n");
            return;
        }
        views.Show(portal, faces);
    }

    /// <summary>
    /// A map's end drops the parts coming down (the server's pad numbers belong to the map); a
    /// view going up keeps going, as an unhosted level change keeps the server that asked.
    /// </summary>
    public void OnLevelShutdown() => _parts.Clear();
}
