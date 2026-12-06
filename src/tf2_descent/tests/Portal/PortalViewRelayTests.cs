using SourceSharp.Abi;

using TF2.Descent.Server.Portal;
using TF2.Descent.Shared;

using Xunit;

namespace TF2.Descent.Tests.Portal;

/// <summary>
/// A portal's view between processes (the death plan's M5, P6c): the opener's client is asked
/// for it, only its answer is kept, the store keeps a large view in parts, and a town sends each
/// exit pad's view to every client there, a few parts a tick.
/// </summary>
public sealed class PortalViewRelayTests
{
    private const int Opener = PortalRig.Slot, Other = PortalRig.Other;

    private sealed class MemoryStore : IPortalViewStore
    {
        public Dictionary<string, byte[]> Kept { get; } = [];
        public int Gets { get; private set; }

        public Task<byte[]?> Get(string key)
        {
            Gets++;
            return Task.FromResult(Kept.TryGetValue(key, out byte[]? b) ? b : null);
        }

        public Task<bool> Set(string key, byte[] blob)
        {
            Kept[key] = blob;
            return Task.FromResult(true);
        }
    }

    private sealed class Rig
    {
        public readonly RecordingEngine Engine = new();
        public readonly MemoryStore Store = new();
        public readonly PortalRig.FakeWorld World = new();
        public readonly PortalViewRelay Relay;

        public Rig()
        {
            World.Heroes[Opener] = new PortalRig.FakeHero(PortalRig.Hero);
            Relay = new PortalViewRelay(Store, World, Engine, new RecordingLog());
        }

        public List<object?[]> Sent(string name) =>
            [.. Engine.AllOf("UserMessages.Send").Where(c => (string)c.Arg(0)! == "TF2.Descent:" + name).Select(c => c.Args)];
    }

    private static PortalRecord Portal(int id = 5, string character = "") => new()
    {
        Id = id, Owner = PortalRig.Hero, Character = character, Map = PortalRig.Level, Depth = 1,
        Position = new Vector(100, 200, 16), Yaw = 0,
    };

    private static T Read<T>(object?[] send, Func<UserMessageReader, T> read) => read(new UserMessageReader((byte[])send[4]!));

    private static byte[] Blob(int seed)
    {
        var faces = new byte[PortalViewWire.FacesBytes];
        new Random(seed).NextBytes(faces.AsSpan(0, 4000));
        return PortalViewWire.Pack(faces);
    }

    private static void Upload(PortalViewRelay relay, int player, int portal, int serial, byte[] blob)
    {
        int count = PortalViewWire.PartCount(blob.Length, PortalViewWire.ChunkBytes);
        for (int i = 0; i < count; i++)
            Assert.True(relay.OnClientMessage(player, PortalViewWire.Key, PortalViewWire.Chunk(portal, serial, blob, i)));
    }

    [Fact]
    public void Opening_asks_the_opener_for_the_view_at_a_heros_eye_over_the_entrance()
    {
        var rig = new Rig();

        rig.Relay.Opened(Portal(), Opener);

        var ask = Assert.Single(rig.Sent(PortalCaptureMessage.Name));
        Assert.Equal(Opener, ask[2]);
        var capture = Read(ask, r => PortalCapture.Read(ref r));
        Assert.Equal(5, capture.Portal);
        Assert.Equal(new Vector(100, 200, 16 + PortalViewRelay.EyeHeight), new Vector(capture.X, capture.Y, capture.Z));
        Assert.Equal(13f + 64f, PortalViewRelay.EyeHeight);
    }

    [Fact]
    public void The_asked_clients_view_is_kept_under_its_owner()
    {
        var rig = new Rig();
        rig.Relay.Opened(Portal(), Opener);
        int serial = Read(rig.Sent(PortalCaptureMessage.Name)[0], r => PortalCapture.Read(ref r)).Serial;
        byte[] blob = Blob(1);

        Upload(rig.Relay, Opener, 5, serial, blob);

        Assert.Equal(blob, rig.Store.Kept["portalview/" + PortalRig.Hero]);
        Assert.Equal(0, rig.Relay.Asked);
    }

    [Fact]
    public void A_hosted_portal_is_kept_under_its_character()
    {
        Assert.Equal("portalview/c-42", PortalViewRelay.KeyOf(Portal(character: "c-42")));
        Assert.Equal("portalview/" + PortalRig.Hero, PortalViewRelay.KeyOf(Portal()));
    }

    [Fact]
    public void A_view_from_a_client_not_asked_or_of_another_serial_is_not_kept()
    {
        var rig = new Rig();
        rig.Relay.Opened(Portal(), Opener);
        int serial = Read(rig.Sent(PortalCaptureMessage.Name)[0], r => PortalCapture.Read(ref r)).Serial;

        Upload(rig.Relay, Other, 5, serial, Blob(1));
        Upload(rig.Relay, Opener, 5, serial + 1, Blob(1));
        Upload(rig.Relay, Opener, 6, serial, Blob(1));

        Assert.Empty(rig.Store.Kept);
        Assert.Equal(1, rig.Relay.Asked);
    }

    [Fact]
    public void A_blob_that_is_not_six_faces_is_not_kept()
    {
        var rig = new Rig();
        rig.Relay.Opened(Portal(), Opener);
        int serial = Read(rig.Sent(PortalCaptureMessage.Name)[0], r => PortalCapture.Read(ref r)).Serial;

        Upload(rig.Relay, Opener, 5, serial, [1, 2, 3, 4]);

        Assert.Empty(rig.Store.Kept);
    }

    [Fact]
    public void Other_keys_are_left_to_other_participants()
    {
        var rig = new Rig();

        Assert.False(rig.Relay.OnClientMessage(Opener, "tf2_descent:ticket", [1, 2]));
    }

    [Fact]
    public void A_town_sends_an_exit_pads_view_to_each_client_a_few_parts_a_tick()
    {
        var rig = new Rig();
        byte[] blob = Blob(2);
        rig.Store.Kept[PortalViewRelay.KeyOf(Portal())] = blob;
        rig.Relay.ExitStands(Portal(id: 9));
        int count = PortalViewWire.PartCount(blob.Length, PortalViewPart.MaxBytes);

        rig.Relay.OnThink(0.015f);
        Assert.Equal(PortalViewRelay.PartsPerTick, rig.Sent(PortalViewPartMessage.Name).Count);
        while (rig.Relay.Queued > 0)
            rig.Relay.OnThink(0.015f);

        var parts = rig.Sent(PortalViewPartMessage.Name).Select(s => (Send: s, Part: Read(s, r => PortalViewPart.Read(ref r)))).ToList();
        Assert.Equal(count, parts.Count);
        Assert.All(parts, p => Assert.Equal(Opener, p.Send[2]));
        Assert.All(parts, p => Assert.Equal(9, p.Part.Portal));
        var whole = new PortalViewParts();
        byte[]? back = null;
        foreach (var p in parts)
            back = whole.Add(0, p.Part.Portal, p.Part.Serial, p.Part.Index, p.Part.Count, p.Part.Bytes, PortalViewPart.MaxBytes) ?? back;
        Assert.Equal(blob, back);
    }

    [Fact]
    public void A_client_that_joins_later_is_sent_the_view_once()
    {
        var rig = new Rig();
        byte[] blob = Blob(3);
        rig.Store.Kept[PortalViewRelay.KeyOf(Portal())] = blob;
        rig.Relay.ExitStands(Portal(id: 9));
        while (true) { rig.Relay.OnThink(0.015f); if (rig.Relay.Queued == 0) break; }
        int count = PortalViewWire.PartCount(blob.Length, PortalViewPart.MaxBytes);

        rig.World.Heroes[Other] = new PortalRig.FakeHero(PortalRig.OtherHero);
        for (int i = 0; i < count * 2; i++)
            rig.Relay.OnThink(0.015f);

        var sent = rig.Sent(PortalViewPartMessage.Name);
        Assert.Equal(count, sent.Count(s => (int)s[2]! == Other));
        Assert.Equal(count, sent.Count(s => (int)s[2]! == Opener));
    }

    [Fact]
    public void A_pad_whose_view_is_not_kept_yet_asks_again_and_shows_it_once_it_is()
    {
        var rig = new Rig();
        rig.Relay.ExitStands(Portal(id: 9));
        Assert.Equal(1, rig.Store.Gets);

        rig.Relay.OnThink(PortalViewRelay.RetrySeconds / 2);
        Assert.Equal(1, rig.Store.Gets);
        rig.Store.Kept[PortalViewRelay.KeyOf(Portal())] = Blob(4);
        rig.Relay.OnThink(PortalViewRelay.RetrySeconds);
        Assert.Equal(2, rig.Store.Gets);
        rig.Relay.OnThink(0.015f);

        Assert.NotEmpty(rig.Sent(PortalViewPartMessage.Name));
    }

    [Fact]
    public void The_maps_end_stops_the_sending()
    {
        var rig = new Rig();
        rig.Store.Kept[PortalViewRelay.KeyOf(Portal())] = Blob(5);
        rig.Relay.ExitStands(Portal(id: 9));
        rig.Relay.OnThink(0.015f);

        rig.Relay.OnLevelShutdown();
        int before = rig.Sent(PortalViewPartMessage.Name).Count;
        rig.Relay.OnThink(0.015f);

        Assert.Equal(0, rig.Relay.Queued);
        Assert.Equal(before, rig.Sent(PortalViewPartMessage.Name).Count);
    }

    //-------------------------------------------------------------------------
    // What the town portals tell the views
    //-------------------------------------------------------------------------

    [Fact]
    public void An_opened_portal_is_told_with_its_opener_and_a_refused_one_is_not()
    {
        var rig = new PortalRig();
        rig.Load(PortalRig.Town);
        rig.Portals.Open(PortalRig.Slot);
        Assert.Empty(rig.Viewer.Opened);

        PortalRecord portal = rig.Opened();

        Assert.Equal([(portal.Id, PortalRig.Slot)], rig.Viewer.Opened);
    }

    [Fact]
    public void A_towns_exit_pad_is_told_and_a_levels_entrance_is_not()
    {
        var rig = new PortalRig();
        PortalRecord portal = rig.Opened();
        Assert.Empty(rig.Viewer.Exits);

        rig.Load(PortalRig.Town);

        Assert.Equal([portal.Id], rig.Viewer.Exits);
    }

    //-------------------------------------------------------------------------
    // The store
    //-------------------------------------------------------------------------

    private sealed class HostStore : TF2.Descent.Server.IHostTownStore
    {
        public Dictionary<string, byte[]> Values { get; } = [];
        public Task<byte[]?> Get(string key) => Task.FromResult(Values.TryGetValue(key, out byte[]? v) ? v : null);
        public Task<bool> Set(string key, byte[] value)
        {
            Assert.True(value.Length <= 64 * 1024, $"{key} is {value.Length} bytes, over the host's limit");
            Values[key] = value;
            return Task.FromResult(true);
        }
    }

    [Fact]
    public async Task Hosted_a_view_larger_than_a_value_is_kept_in_parts_and_read_back_whole()
    {
        var host = new HostStore();
        var store = new PortalViewStore(new PortalRig.FakeRoute { Hosted = true }, host, new RecordingLog());
        var blob = new byte[PortalViewStore.PartBytes * 2 + 7];
        new Random(6).NextBytes(blob);

        Assert.True(await store.Set("portalview/c", blob));

        Assert.Equal(3, host.Values["portalview/c"][0]);
        Assert.Equal(blob, await store.Get("portalview/c"));
    }

    [Fact]
    public async Task Hosted_a_missing_part_reads_as_no_view()
    {
        var host = new HostStore();
        var store = new PortalViewStore(new PortalRig.FakeRoute { Hosted = true }, host, new RecordingLog());
        await store.Set("portalview/c", new byte[PortalViewStore.PartBytes + 1]);

        host.Values.Remove(PortalViewStore.PartKey("portalview/c", 1));

        Assert.Null(await store.Get("portalview/c"));
    }

    [Fact]
    public async Task Unhosted_the_view_is_kept_in_the_process_and_the_host_is_not_asked()
    {
        var host = new HostStore();
        var store = new PortalViewStore(new PortalRig.FakeRoute { Hosted = false }, host, new RecordingLog());

        await store.Set("portalview/h", [1, 2, 3]);

        Assert.Empty(host.Values);
        Assert.Equal([1, 2, 3], await store.Get("portalview/h"));
    }
}
