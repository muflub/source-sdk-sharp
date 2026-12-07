using Xunit;

namespace SourceSharp.Ai.Tests.Record;

public class FormatTests
{
    private static byte[] Encode(Action<BinaryWriter> write)
    {
        var m = new MemoryStream();
        var w = new BinaryWriter(m);
        write(w);
        w.Flush();
        return m.ToArray();
    }

    private static BinaryReader Reader(byte[] b) => new(new MemoryStream(b));

    private static readonly AiEvent AnEvent =
        AiEvent.SoundHeard(new ActorId(2, 5), new Tick(77), SoundKind.Reload, new AiVector(1.5f, -2, 3), 0.25f, new ActorId(9, 1), 4);

    private static readonly IntentCommand AnIntent = new(
        new ActorId(3, 2), new Tick(30), 9, new Tick(46),
        new MoveIntent(MoveKind.Follow, MoveSpeed.Walk, 2, new AiVector(1, 2, 3), new AiVector(4, 5, 6), default, default, default, false, 0),
        new LookIntent(LookKind.Actor, default, new ActorId(5, 1), AimPoint.Head, 0.25f, 0),
        new ActionIntent(ActionKind.Fire, FireStyle.Burst, 0, 3),
        new DecisionReason(17, 0.75f, 0.1f, 0.2f));

    private static readonly AiUserCmd AUserCmd = new(new ActorId(1, 1), new Tick(5), 100, 105, new AiAngles(10, 20, 0),
                                                      450, -450, 0, 0x21, 100, 7, 0, 12345, -3, 4);

    [Fact]
    public void AnEventRoundTrips()
        => Assert.Equal(AnEvent, AiRecordFormat.ReadEvent(Reader(Encode(w => AiRecordFormat.Write(w, AnEvent)))));

    [Fact]
    public void AnIntentRoundTrips()
        => Assert.Equal(AnIntent, AiRecordFormat.ReadIntent(Reader(Encode(w => AiRecordFormat.Write(w, AnIntent)))));

    /// <summary>
    /// An intent holding Fire at a friend (round 2's S9) round-trips, with or without a say tail; one that does not encodes
    /// byte for byte as before (the style byte's top bit is clear), so recordings made before compare.
    /// </summary>
    [Fact]
    public void AnIntentHoldingAtAFriendRoundTripsAndOneThatDoesNotEncodesAsBefore()
    {
        IntentCommand beam = AnIntent with { Action = new ActionIntent(ActionKind.Fire, FireStyle.Spray, 0, 0), HoldsAtFriend = true };
        Assert.Equal(beam, AiRecordFormat.ReadIntent(Reader(Encode(w => AiRecordFormat.Write(w, beam)))));
        IntentCommand said = beam with { Say = new SayIntent(CalloutKind.Help, new AiVector(1, 2, 3), 1, 0, 4, 2, false) };
        Assert.Equal(said, AiRecordFormat.ReadIntent(Reader(Encode(w => AiRecordFormat.Write(w, said)))));

        byte[] held = Encode(w => AiRecordFormat.Write(w, beam)), plain = Encode(w => AiRecordFormat.Write(w, beam with { HoldsAtFriend = false }));
        int[] differ = [.. Enumerable.Range(0, held.Length).Where(i => held[i] != plain[i])];
        Assert.Equal(held.Length, plain.Length);
        int at = Assert.Single(differ);
        Assert.Equal(((byte)FireStyle.Spray, (byte)((byte)FireStyle.Spray | AiRecordFormat.HoldsAtFriendBit)), (plain[at], held[at]));
    }

    [Fact]
    public void AUserCmdRoundTrips()
        => Assert.Equal(AUserCmd, AiRecordFormat.ReadUserCmd(Reader(Encode(w => AiRecordFormat.Write(w, AUserCmd)))));

    [Fact]
    public void AHeaderRoundTrips()
        => Assert.Equal(Recordings.Header, AiRecordFormat.ReadHeader(Reader(Encode(w => AiRecordFormat.Write(w, Recordings.Header)))));

    [Fact]
    public void ASnapshotRoundTripsByteForByte()
    {
        var ring = new SnapshotRing(8, 8, 4);
        AiSnapshot s = ring.BeginWrite(new Tick(3));
        s.Add(new ActorId(2, 1), new SelfState(new AiVector(1, 2, 3), default, new AiAngles(0, 90, 0), 80, 10, 1, 5, 40, SelfFlags.Alive | SelfFlags.Ducking))
         .AddSighted(new ActorFacts(new ActorId(5, 2), new AiVector(9, 9, 9), default, 3, ActorActivity.Firing, 0.4f));
        s.Add(new ActorId(6, 1), default);
        ring.Publish(s);
        byte[] first = Encode(w => AiRecordFormat.Write(w, s));

        var ring2 = new SnapshotRing(8, 8, 4);
        AiSnapshot back = AiRecordFormat.ReadSnapshot(Reader(first), ring2);
        ring2.Publish(back);
        Assert.Equal(first, Encode(w => AiRecordFormat.Write(w, back)));
    }

    [Fact]
    public void AWrongMagicIsRefused()
    {
        byte[] rec = Recordings.Make(_ => { });
        rec[0] = (byte)'X';
        var e = Assert.Throws<InvalidDataException>(() => Recordings.Replay(rec));
        Assert.Contains("magic", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnotherFormatVersionIsRefusedByNumber()
    {
        byte[] rec = Recordings.Make(_ => { });
        rec[8] = 15;
        var e = Assert.Throws<InvalidDataException>(() => Recordings.Replay(rec));
        Assert.Contains("format 15", e.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Format 2 added the World record, format 3 the Frame and Observed
    /// records; a format 1 file (the scenario recordings) and a format 2 file
    /// (the live recording) still read.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    public void AnOlderFormatFileStillReads(byte version)
    {
        byte[] rec = Recordings.Make(s => s.AddBot(new ActorId(2, 1), 1, []));
        Assert.Equal(14, rec[8]);
        rec[8] = version;
        Assert.Equal(0, Recordings.Replay(rec).RecordedIntentCount);
    }

    /// <summary>Format 5's tails: a view's second-trigger pool, and each weapon's second trigger.</summary>
    [Fact]
    public void TheSecondTriggersRoundTrip()
    {
        var ring = new SnapshotRing(8, 8, 4);
        AiSnapshot s = ring.BeginWrite(new Tick(3));
        s.Add(new ActorId(2, 1), default(SelfState) with { AltAmmo = 3, Grenades = 2 });
        s.Add(new ActorId(6, 1), default(SelfState) with { AltAmmo = 7 });
        ring.Publish(s);
        var ring2 = new SnapshotRing(8, 8, 4);
        AiSnapshot back = AiRecordFormat.ReadSnapshot(Reader(Encode(w => AiRecordFormat.Write(w, s))), ring2);
        Assert.Equal((3, 2, 7), (back.ViewFor(2)!.Self.AltAmmo, back.ViewFor(2)!.Self.Grenades, back.ViewFor(6)!.Self.AltAmmo));

        var alt = new AltFireFacts(AltFireKind.Lob, 1000f, 400f, 250f, 100f, 1, false);
        var map = new MapKnowledge("m", [], [], new WeaponKnowledge([new WeaponFacts(3, "weapon_smg1", 45, 0.075f, 1.5f, true, false, 0f, alt)]));
        byte[] bytes = Encode(w => AiRecordFormat.Write(w, new AiRecordedWorld(map, 0.015f, "{}", 1UL)));
        Assert.Equal(alt, AiRecordFormat.ReadWorld(new BinaryReader(new MemoryStream(bytes))).Map.Weapons.All[0].Alt);
    }

    /// <summary>A record from before format 5 ends at its views: no pool, and reading it does not run off its end.</summary>
    [Fact]
    public void ASnapshotWithNoTailHasNoPool()
    {
        var ring = new SnapshotRing(8, 8, 4);
        AiSnapshot s = ring.BeginWrite(new Tick(3));
        s.Add(new ActorId(2, 1), default(SelfState) with { AltAmmo = 3 });
        ring.Publish(s);
        byte[] whole = Encode(w => AiRecordFormat.Write(w, s));
        var ring2 = new SnapshotRing(8, 8, 4);
        // Format 5's pool and frags (8 bytes), format 6's team (1 byte, no one sighted) and format 10's class, conditions,
        // metal and HUD byte (7 bytes): cut all three.
        AiSnapshot back = AiRecordFormat.ReadSnapshot(Reader(whole[..^16]), ring2);
        Assert.Equal(0, back.ViewFor(2)!.Self.AltAmmo);
    }

    /// <summary>The World record round-trips: the map's knowledge, the tick, the curves' text and the graph's hash.</summary>
    [Fact]
    public void TheWorldRecordRoundTrips()
    {
        var map = new MapKnowledge("dm_x", [new ItemSpawn(3, "weapon_smg1", ItemKind.Weapon, new AiVector(1, 2, 3), 20f, 3)], [new AiVector(4, 5, 6)],
                                   new WeaponKnowledge([new WeaponFacts(3, "weapon_smg1", 45, 0.075f, 1.5f, true, false, 0f)]));
        var world = new AiRecordedWorld(map, 0.015f, "{\"format\":1}", 0xABCDUL);
        byte[] bytes = Encode(w => AiRecordFormat.Write(w, world));
        AiRecordedWorld back = AiRecordFormat.ReadWorld(new BinaryReader(new MemoryStream(bytes)));
        Assert.Equal(bytes, Encode(w => AiRecordFormat.Write(w, back)));
        Assert.Equal(("dm_x", 0.015f, 0xABCDUL, 45), (back.Map.Map, back.TickSeconds, back.NavGraphHash, back.Map.Weapons.All[0].ClipSize));
    }

    [Fact]
    public void ACutRecordIsRefused()
    {
        byte[] rec = Recordings.Make(s => s.AddBot(new ActorId(1, 1), 1, []));
        Assert.Throws<InvalidDataException>(() => Recordings.Replay(rec[..^3]));
    }

    [Fact]
    public void AnUnknownRecordTypeIsRefused()
    {
        var records = Recordings.Records(Recordings.Make(_ => { }));
        records.Add(((AiRecordType)99, []));
        Assert.Throws<InvalidDataException>(() => Recordings.Replay(Recordings.Build(records)));
    }

    [Fact]
    public void ARecordLongerThanItsTypeIsRefused()
    {
        var records = Recordings.Records(Recordings.Make(s => s.AddBot(new ActorId(1, 1), 1, [])));
        int i = records.FindIndex(x => x.Type == AiRecordType.BotAdded);
        records[i] = (AiRecordType.BotAdded, [.. records[i].Payload, 0]);
        Assert.Throws<InvalidDataException>(() => Recordings.Replay(Recordings.Build(records)));
    }

    [Fact]
    public void ARecordingWithoutAHeaderIsRefused()
    {
        var records = Recordings.Records(Recordings.Make(s => s.AddBot(new ActorId(1, 1), 1, [])));
        records.RemoveAt(0);
        Assert.Throws<InvalidDataException>(() => Recordings.Replay(Recordings.Build(records)));
    }

    [Fact]
    public void EveryRecordIsLengthPrefixed()
    {
        byte[] rec = Recordings.Make(s => s.AddBot(new ActorId(1, 1), 1, [9]));
        // magic (8) + version (2), then the header record's type byte and its length.
        uint length = BitConverter.ToUInt32(rec, 11);
        Assert.Equal((byte)AiRecordType.BotAdded, rec[11 + 4 + (int)length]);
    }
}
