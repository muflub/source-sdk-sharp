using System.Globalization;

using SourceSharp.Abi;
using SourceSharp.Server;

using TF2.Descent.Shared;

namespace TF2.Descent.Server.Portal;

/// <summary>What the town portals tell the views (the death plan's M5): a portal opened, an exit pad stands.</summary>
public interface IPortalViewer
{
    /// <summary>On a level: <paramref name="player"/> opened <paramref name="portal"/>; his client is asked for the view at its entrance.</summary>
    void Opened(PortalRecord portal, int player);

    /// <summary>In town: <paramref name="portal"/>'s exit pad stands on this map; its view goes to the clients here.</summary>
    void ExitStands(PortalRecord portal);
}

/// <summary>
/// A town portal's view between processes (the death plan's M5, P6c). On a level, the opener's
/// client is asked to capture the cube at the entrance (<see cref="PortalCapture"/>, at
/// <see cref="EyeHeight"/> over the pad's floor), sends it up in chunks
/// (<see cref="PortalViewWire.Key"/>), and the level keeps it in the store under the portal's
/// owner (<see cref="KeyOf"/>). In town, each exit pad's view is read from the store and sent to
/// every client here in user messages (<see cref="PortalViewPart"/>), <see cref="PartsPerTick"/>
/// a tick; a client that joins later is sent the views it has not had.
/// <para>
/// Only an asked client's chunks, for the portal and serial it was asked, are taken; a blob that
/// is not six faces deflated is dropped. An ask outlives the level change (an unhosted trip up
/// keeps this process, and the view may still be on its way). Hosted, the store is the host's (TOWN scope, which every
/// hub and level shares); unhosted, this process's, which the town reads after the level change.
/// </para>
/// </summary>
[HotReload(HotReload.Transient, "a portal's picture in flight is dropped and asked again")]
[SideService(Side.Server, As = [typeof(IPortalViewer)])]
public sealed class PortalViewRelay(IPortalViewStore store, IPortalWorld world, IUserMessageSender messages, ILog log)
    : IPortalViewer, IClientLifecycle, IGameLifecycle, IFrameLifecycle
{
    /// <summary>With the town portals (their stage, +1400), after them.</summary>
    public const int Order = ModStages.First + 1410;

    public int LifecycleOrder => Order;

    public int FrameOrder => Order;

    public int ClientLifecycleOrder => Order;

    /// <summary>How high over an entrance's floor the view is taken: a hero's eye on the deck (the deck, 13, and TF2's eye, 64).</summary>
    public const float EyeHeight = TownPortals.DeckHeight + 64f;

    /// <summary>The view parts sent a tick, to every client a view goes to (each about 210 bytes).</summary>
    public const int PartsPerTick = 4;

    /// <summary>How often a town pad whose view the store does not have yet asks again, and how many times.</summary>
    public const float RetrySeconds = 5f;

    public const int Retries = 6;

    private readonly PortalViewParts _parts = new();
    private readonly Dictionary<int, (int Portal, int Serial, string Key)> _asked = [];
    private readonly Dictionary<int, Exit> _exits = [];
    private readonly List<Part> _queue = [];
    private int _serial;
    private int _mapSerial;

    private sealed class Exit(PortalRecord portal)
    {
        public PortalRecord Portal { get; } = portal;
        public byte[]? Blob { get; set; }
        public int Serial { get; set; }
        public HashSet<int> Sent { get; } = [];
        public float Retry { get; set; } = RetrySeconds;
        public int Tries { get; set; }
        public bool Asking { get; set; }
    }

    private readonly record struct Part(int Player, int Portal, int Serial, int Index, int Count, byte[] Bytes);

    /// <summary>The store key of a portal's view: its owner's (the host's character id, or the hero unhosted), one portal each.</summary>
    public static string KeyOf(PortalRecord portal) => "portalview/" + (portal.Character.Length > 0 ? portal.Character : portal.Owner);

    /// <summary>The clients asked for a view and not yet answered.</summary>
    public int Asked => _asked.Count;

    /// <summary>Parts waiting to be sent.</summary>
    public int Queued => _queue.Count;

    //-------------------------------------------------------------------------
    // On a level: ask, take, keep
    //-------------------------------------------------------------------------

    public void Opened(PortalRecord portal, int player)
    {
        _serial = _serial % ushort.MaxValue + 1;
        Vector at = portal.Position + new Vector(0f, 0f, EyeHeight);
        if (!messages.Send(new PortalCapture { Portal = (ushort)portal.Id, Serial = (ushort)_serial, X = at.X, Y = at.Y, Z = at.Z }, player))
        {
            log.Warning($"[TF2Descent/PortalView] portal {portal.Id}: the capture ask did not go to {player}\n");
            return;
        }
        _asked[player] = (portal.Id, _serial, KeyOf(portal));
        _parts.Forget(player);
        log.Msg(string.Create(CultureInfo.InvariantCulture,
            $"[TF2Descent/PortalView] portal {portal.Id}: asked {player} for its view at ({at.X:0} {at.Y:0} {at.Z:0}), serial {_serial}\n"));
    }

    public bool OnClientMessage(int entIndex, string key, ReadOnlySpan<byte> payload)
    {
        if (key != PortalViewWire.Key)
            return false;
        if (!PortalViewWire.TryReadChunk(payload, out int portal, out int serial, out int index, out int count, out var body)
            || !_asked.TryGetValue(entIndex, out var asked) || asked.Portal != portal || asked.Serial != serial)
            return true;

        byte[]? blob = _parts.Add(entIndex, portal, serial, index, count, body, PortalViewWire.ChunkBytes);
        if (blob is null)
            return true;

        _asked.Remove(entIndex);
        if (!PortalViewWire.TryUnpack(blob, out _))
        {
            log.Warning($"[TF2Descent/PortalView] portal {portal}: {entIndex} sent a view that is not six faces ({blob.Length} bytes); dropped\n");
            return true;
        }
        log.Msg($"[TF2Descent/PortalView] portal {portal}: {entIndex}'s view is in ({blob.Length} bytes in {count} chunks); kept as {asked.Key}\n");
        _ = Keep(asked.Key, blob);
        return true;
    }

    private async Task Keep(string key, byte[] blob)
    {
        try
        {
            if (!await store.Set(key, blob))
            {
                log.Warning($"[TF2Descent/PortalView] the store refused {key}\n");
                return;
            }
            // A town pad of the same portal already standing here (unhosted, a quick trip up) reads it now.
            foreach (var exit in _exits.Values.Where(e => e.Blob is null && !e.Asking && KeyOf(e.Portal) == key).ToList())
                _ = Fetch(exit, _mapSerial);
        }
        catch (Exception e)
        {
            log.Warning($"[TF2Descent/PortalView] keeping {key} threw: {e.Message}\n");
        }
    }

    public void OnClientDisconnected(int entIndex)
    {
        _asked.Remove(entIndex);
        _parts.Forget(entIndex);
        foreach (var exit in _exits.Values)
            exit.Sent.Remove(entIndex);
        _queue.RemoveAll(p => p.Player == entIndex);
    }

    //-------------------------------------------------------------------------
    // In town: read, send
    //-------------------------------------------------------------------------

    public void ExitStands(PortalRecord portal)
    {
        var exit = new Exit(portal);
        _exits[portal.Id] = exit;
        _ = Fetch(exit, _mapSerial);
    }

    private async Task Fetch(Exit exit, int mapSerial)
    {
        exit.Asking = true;
        exit.Tries++;
        byte[]? blob = null;
        try
        {
            blob = await store.Get(KeyOf(exit.Portal));
        }
        catch (Exception e)
        {
            log.Warning($"[TF2Descent/PortalView] reading {KeyOf(exit.Portal)} threw: {e.Message}\n");
        }
        exit.Asking = false;
        if (mapSerial != _mapSerial || !_exits.TryGetValue(exit.Portal.Id, out var still) || still != exit || blob is null)
            return;
        if (!PortalViewWire.TryUnpack(blob, out _))
        {
            log.Warning($"[TF2Descent/PortalView] portal {exit.Portal.Id}: the stored view is not six faces; not shown\n");
            exit.Tries = Retries;
            return;
        }
        _serial = _serial % ushort.MaxValue + 1;
        exit.Blob = blob;
        exit.Serial = _serial;
        log.Msg($"[TF2Descent/PortalView] portal {exit.Portal.Id}: its view ({blob.Length} bytes) goes to this map's clients\n");
    }

    public void OnThink(float frameTime)
    {
        foreach (var exit in _exits.Values)
        {
            if (exit.Blob is null)
            {
                if (exit.Asking || exit.Tries >= Retries)
                    continue;
                exit.Retry -= frameTime;
                if (exit.Retry > 0f)
                    continue;
                exit.Retry = RetrySeconds;
                _ = Fetch(exit, _mapSerial);
                continue;
            }
            foreach (int player in world.Heroes())
                if (exit.Sent.Add(player))
                    Enqueue(player, exit);
        }

        for (int i = 0; i < PartsPerTick && _queue.Count > 0; i++)
        {
            Part p = _queue[0];
            _queue.RemoveAt(0);
            messages.Send(new PortalViewPart
            {
                Portal = (ushort)p.Portal, Serial = (ushort)p.Serial, Index = (ushort)p.Index, Count = (ushort)p.Count, Bytes = p.Bytes,
            }, p.Player);
        }
    }

    private void Enqueue(int player, Exit exit)
    {
        byte[] blob = exit.Blob!;
        int count = PortalViewWire.PartCount(blob.Length, PortalViewPart.MaxBytes);
        for (int i = 0; i < count; i++)
        {
            int at = i * PortalViewPart.MaxBytes;
            _queue.Add(new Part(player, exit.Portal.Id, exit.Serial, i, count, blob.AsSpan(at, Math.Min(PortalViewPart.MaxBytes, blob.Length - at)).ToArray()));
        }
    }

    public void OnLevelShutdown()
    {
        _mapSerial++;
        _exits.Clear();
        _queue.Clear();
    }
}
