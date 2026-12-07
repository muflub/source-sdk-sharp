using System.Buffers.Binary;
using System.Text;

namespace SourceSharp.Ai;

/// <summary>
/// The record types of an <c>.airec</c> file (plan_hl2mp_ai §2.6). Each record
/// is <c>u8 type, u32 payload length, payload</c>, little-endian (memory
/// length-prefixed-buffers), after the file's magic and format version.
/// </summary>
public enum AiRecordType : byte
{
    Header = 1,
    BotAdded = 2,
    BotRemoved = 3,
    Event = 4,
    Snapshot = 5,
    Intent = 6,
    UserCmd = 7,
    World = 8,

    /// <summary>Where a living actor stood and moved at a tick, humans and bots alike (format 3, §3.4.4's metrics).</summary>
    Frame = 9,

    /// <summary>An event about an actor no brain plays, a human's sight computed by the bots' vision pass (format 3): for the metrics, never fed to a brain.</summary>
    Observed = 10,

    /// <summary>The tree the intents' node ids are of (format 4), written with each bot: the jank score names leaves and branches by it.</summary>
    DecisionTree = 11,

    /// <summary>
    /// The level's navigation changed under the brains (format 9, plan_bots_teams_tf2_part_g R.2 item 8: a map in rooms
    /// follows its bots from room to room): the new graph's hash and the navigation's name. A replay asks for that graph
    /// and builds the brains' world over it from here on; the bots the game made again over it follow as BotRemoved and
    /// BotAdded records.
    /// </summary>
    NavChange = 12,
}

/// <summary>A NavChange record (format 9): the graph the brains' world is over from here on, by hash, and the navigation's name (a room's file, or the level's).</summary>
public readonly record struct AiRecordedNavChange(ulong NavGraphHash, string Nav);

/// <summary>
/// A decision tree's shape as a recording holds it: each node's name by id, and
/// each node's branch (the id of the root's child it lies under).
/// </summary>
public sealed record AiDecisionTree(string[] Names, int[] Branches)
{
    /// <summary>A node's name; an id outside the tree (no leaf ran) says so.</summary>
    public string Name(int node) => (uint)node < (uint)Names.Length ? Names[node] : "(none)";

    /// <summary>The node's branch's id, or -1 outside the tree.</summary>
    public int BranchOf(int node) => (uint)node < (uint)Branches.Length ? Branches[node] : -1;
}

/// <summary>
/// What the brains of a recording knew of the world (format 2's World record):
/// the map's knowledge (§5.0), the tick, the skill curves' text (§10) and the
/// nav graph's hash. A replay rebuilds the brains' world from it and the
/// graph the hash names, so a live recording replays as the game decided.
/// </summary>
public sealed record AiRecordedWorld(MapKnowledge Map, float TickSeconds, string CurvesJson, ulong NavGraphHash)
{
    /// <summary>
    /// The navigation a replay asks for by name: null for the level's own (what the World record names), a room's
    /// (<see cref="AiRecordedNavChange.Nav"/>) once a NavChange record has moved the world to it. Not written.
    /// </summary>
    public string? Nav { get; init; }
}

/// <summary>
/// What a recording was made under: the match seed, the map, the nav graph's
/// hash, the skill parameters' hash, the session's sizes, and how the session
/// ran (<see cref="Flags"/>, format 8: 0 in an older file).
/// </summary>
public readonly record struct AiRecordingHeader(
    ulong MatchSeed,
    string Map,
    ulong NavGraphHash,
    ulong SkillParamsHash,
    int Slots,
    int SightedCapacity,
    byte Flags = 0)
{
    /// <summary>The session ran without its team layer (<see cref="AiSession.TeamCallouts"/> false): a replay runs without it too.</summary>
    public const byte TeamLayerOff = 1;

    /// <summary>Whether the session that made the recording ran its team layer.</summary>
    public bool TeamCallouts => (Flags & TeamLayerOff) == 0;
}

/// <summary>The file's framing and every payload's encoding. Pure functions; the stream is the caller's.</summary>
public static class AiRecordFormat
{
    /// <summary>The first eight bytes of every <c>.airec</c> file.</summary>
    public static ReadOnlySpan<byte> Magic => "SSAIREC\0"u8;

    /// <summary>
    /// The format this build writes. It reads this one, 4, 3, 2 and 1 (format 2
    /// added the World record, format 3 the Frame and Observed records, format
    /// 4 the DecisionTree record, format 5 a tail on the World and Snapshot
    /// records: the weapons' second triggers and each view's pool for one and its frags. A
    /// record with no tail, an older one, has none of either; format 6 a second tail on the
    /// Snapshot record, each view's own team and its sighted actors' (plan_bots_teams_tf2 B.2),
    /// and an optional tail on the Intent record, its say slot (B.4), written only when it says something);
    /// format 7 a second tail on the World record, the map's team spawns (B.5); format 8 a tail on the
    /// Header record, its flags (<see cref="AiRecordingHeader.TeamLayerOff"/>), and one on the BotAdded
    /// record, the bot's home point when it has one (cf's Descent proposals 4 and 6); format 9 the
    /// NavChange record (<see cref="AiRecordType.NavChange"/>): a map in rooms changing the room in play
    /// (plan_bots_teams_tf2_part_g R.2 item 8); format 10 a third tail on the Snapshot record (plan_bots_teams_tf2 P7,
    /// review-p7f F1): each view's own class, conditions and metal, each sighted actor's class, conditions, borrowed name
    /// and facing, and the game's HUD (<see cref="GameHud.Recorded"/>: TF2's kit, meters and mates) when it changed
    /// since the bot's last snapshot; format 11 (round 2's S9 and S11) the Intent record's action style byte's top bit,
    /// <see cref="HoldsAtFriendBit"/> (<see cref="IntentCommand.HoldsAtFriend"/>, set only when it holds), and in TF2's
    /// recorded HUD a mate's why byte's <c>TFMateSeen.Glowing</c> bit (4): both leave every older encoding byte for byte,
    /// and the number is there so a format-10 build refuses a file whose style byte reads 0x82, not misreads it; format 12
    /// (round 2's S4) a fourth tail on the Snapshot record, written only when some view in it holds a condition past
    /// format 10's byte (<see cref="PerceivedView.LowConditions"/>: Jarated, milked, wet, marked for death, blast-airborne, scoped):
    /// each view's own high byte, then each sighted actor's, in format 10's order. A snapshot with none encodes as
    /// format 11's did, byte for byte (every HL2MP snapshot: its binding draws no conditions); the number makes a
    /// format-11 build refuse a file with the tail rather than read its conditions short; format 13 (round 2 wave 3) three
    /// event kinds: lane r3spy's 63 (a disguise seen put on) and 64 (a building destroyed), and lane r3hit's 65,
    /// <see cref="AiEventKind.HitSeen"/>, what the bot's client showed of its own hit, in the place of
    /// <see cref="AiEventKind.DealtDamage"/>'s health left: every record encodes as format 12's did, and a format-12 file's
    /// DealtDamage replays as it was made; the number makes a format-12 build refuse a file whose hits it would not read;
    /// format 14 (lane r5evt) eighteen event kinds, 66 to 83: the round's, its timer's and the objectives' events a team
    /// game sends every client (<see cref="AiEventKind.RoundStarted"/> to <see cref="AiEventKind.FlagCaptured"/>, TF2's
    /// teamplay events). Every record encodes as format 13's did, and a file of formats 1 to 13 replays as it was made: it
    /// holds none of the kinds. The number makes a format-13 build refuse a file whose events it would not know.
    /// </summary>
    public const ushort Version = 14;

    /// <summary>The largest payload a reader accepts; anything bigger is a corrupt length.</summary>
    public const int MaxPayload = 1 << 24;

    public static void WriteFileHeader(Stream s)
    {
        s.Write(Magic);
        Span<byte> v = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(v, Version);
        s.Write(v);
    }

    /// <summary>Reads and checks the magic and version; throws naming what is wrong.</summary>
    public static void ReadFileHeader(Stream s)
    {
        Span<byte> head = stackalloc byte[10];
        if (s.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) != head.Length)
            throw new InvalidDataException("not an .airec file: shorter than its header");
        if (!head[..8].SequenceEqual(Magic))
            throw new InvalidDataException("not an .airec file: the magic is wrong");
        ushort version = BinaryPrimitives.ReadUInt16LittleEndian(head[8..]);
        if (version is < 1 or > Version)
            throw new InvalidDataException($".airec format {version} is not one this build reads (1..{Version})");
    }

    /// <summary>Writes one record: its type, its length, its payload.</summary>
    public static void WriteRecord(Stream s, AiRecordType type, ReadOnlySpan<byte> payload)
    {
        Span<byte> head = stackalloc byte[5];
        head[0] = (byte)type;
        BinaryPrimitives.WriteUInt32LittleEndian(head[1..], (uint)payload.Length);
        s.Write(head);
        s.Write(payload);
    }

    /// <summary>The next record, or false at a clean end; a torn or unknown record throws.</summary>
    public static bool TryReadRecord(Stream s, out AiRecordType type, out byte[] payload)
    {
        Span<byte> head = stackalloc byte[5];
        int got = s.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        if (got == 0)
        {
            type = default;
            payload = [];
            return false;
        }

        if (got != head.Length)
            throw new InvalidDataException("a record's header is cut short");

        type = (AiRecordType)head[0];
        if (!Enum.IsDefined(type))
            throw new InvalidDataException($"record type {head[0]} is not one format {Version} has");

        uint length = BinaryPrimitives.ReadUInt32LittleEndian(head[1..]);
        if (length > MaxPayload)
            throw new InvalidDataException($"a {type} record claims {length} bytes, more than {MaxPayload}");

        payload = new byte[length];
        if (s.ReadAtLeast(payload, payload.Length, throwOnEndOfStream: false) != payload.Length)
            throw new InvalidDataException($"a {type} record is cut short");
        return true;
    }

    // ---- payloads ----------------------------------------------------------

    public static void Write(BinaryWriter w, in AiRecordingHeader h)
    {
        w.Write(h.MatchSeed);
        byte[] map = Encoding.UTF8.GetBytes(h.Map);
        w.Write((ushort)map.Length);
        w.Write(map);
        w.Write(h.NavGraphHash);
        w.Write(h.SkillParamsHash);
        w.Write(h.Slots);
        w.Write(h.SightedCapacity);
        // Format 8's tail: how the session ran.
        w.Write(h.Flags);
    }

    public static void Write(BinaryWriter w, in AiRecordedNavChange change)
    {
        w.Write(change.NavGraphHash);
        WriteString(w, change.Nav);
    }

    public static AiRecordedNavChange ReadNavChange(BinaryReader r) => new(r.ReadUInt64(), ReadString(r));

    public static void Write(BinaryWriter w, AiRecordedWorld world)
    {
        WriteString(w, world.Map.Map);
        w.Write(world.TickSeconds);
        w.Write(world.NavGraphHash);
        w.Write(world.Map.Items.Length);
        foreach (ItemSpawn i in world.Map.Items)
        {
            w.Write(i.Index);
            WriteString(w, i.ClassName);
            w.Write((byte)i.Kind);
            Write(w, i.Position);
            w.Write(i.RespawnSeconds);
            w.Write(i.WeaponKind);
        }

        w.Write(world.Map.Spawns.Length);
        foreach (AiVector s in world.Map.Spawns)
            Write(w, s);
        w.Write(world.Map.Weapons.All.Length);
        foreach (WeaponFacts f in world.Map.Weapons.All)
        {
            w.Write(f.Kind);
            WriteString(w, f.Name);
            w.Write(f.ClipSize);
            w.Write(f.CadenceSeconds);
            w.Write(f.ReloadSeconds);
            w.Write(f.ReloadAudible);
            w.Write(f.ShellByShell);
            w.Write(f.ProjectileSpeed);
        }

        byte[] curves = Encoding.UTF8.GetBytes(world.CurvesJson);
        w.Write(curves.Length);
        w.Write(curves);

        // Format 5's tail: each weapon's second trigger, in the table's order.
        foreach (WeaponFacts f in world.Map.Weapons.All)
        {
            w.Write((byte)f.Alt.Kind);
            w.Write(f.Alt.Speed);
            w.Write(f.Alt.Gravity);
            w.Write(f.Alt.BlastRadius);
            w.Write(f.Alt.Damage);
            w.Write(f.Alt.AmmoCost);
            w.Write(f.Alt.FromClip);
        }

        // Format 7's tail: the teams' own spawns.
        w.Write(world.Map.TeamSpawns.Length);
        foreach (TeamSpawn t in world.Map.TeamSpawns)
        {
            w.Write((byte)t.Team);
            Write(w, t.Position);
        }
    }

    public static void Write(BinaryWriter w, AiDecisionTree tree)
    {
        w.Write(tree.Names.Length);
        foreach (string name in tree.Names)
            WriteString(w, name);
        foreach (int branch in tree.Branches)
            w.Write(branch);
    }

    public static AiDecisionTree ReadDecisionTree(BinaryReader r)
    {
        var names = new string[Count(r)];
        for (int i = 0; i < names.Length; i++)
            names[i] = ReadString(r);
        int[] branches = new int[names.Length];
        for (int i = 0; i < branches.Length; i++)
            branches[i] = r.ReadInt32();
        return new AiDecisionTree(names, branches);
    }

    public static AiRecordedWorld ReadWorld(BinaryReader r)
    {
        string map = ReadString(r);
        float tick = r.ReadSingle();
        ulong nav = r.ReadUInt64();
        var items = new ItemSpawn[Count(r)];
        for (int i = 0; i < items.Length; i++)
            items[i] = new ItemSpawn(r.ReadInt32(), ReadString(r), (ItemKind)r.ReadByte(), ReadVector(r), r.ReadSingle(), r.ReadInt32());
        var spawns = new AiVector[Count(r)];
        for (int i = 0; i < spawns.Length; i++)
            spawns[i] = ReadVector(r);
        var weapons = new WeaponFacts[Count(r)];
        for (int i = 0; i < weapons.Length; i++)
            weapons[i] = new WeaponFacts(r.ReadInt32(), ReadString(r), r.ReadInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadBoolean(), r.ReadBoolean(), r.ReadSingle());
        string curves = Encoding.UTF8.GetString(r.ReadBytes(Count(r)));
        if (More(r))
        {
            for (int i = 0; i < weapons.Length; i++)
            {
                weapons[i] = weapons[i] with
                {
                    Alt = new AltFireFacts((AltFireKind)r.ReadByte(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadInt32(), r.ReadBoolean()),
                };
            }
        }

        var teamSpawns = new TeamSpawn[More(r) ? Count(r) : 0];
        for (int i = 0; i < teamSpawns.Length; i++)
            teamSpawns[i] = new TeamSpawn(r.ReadByte(), ReadVector(r));
        return new AiRecordedWorld(new MapKnowledge(map, [.. items], [.. spawns], new WeaponKnowledge(weapons), [.. teamSpawns]), tick, curves, nav);
    }

    /// <summary>Whether the record has a tail: a payload is read from a stream of its own.</summary>
    private static bool More(BinaryReader r) => r.BaseStream.Position < r.BaseStream.Length;

    private static int Count(BinaryReader r)
    {
        int n = r.ReadInt32();
        if (n < 0 || n > MaxPayload)
            throw new InvalidDataException($"a count of {n} is no count");
        return n;
    }

    private static void WriteString(BinaryWriter w, string s)
    {
        byte[] b = Encoding.UTF8.GetBytes(s);
        w.Write((ushort)b.Length);
        w.Write(b);
    }

    private static string ReadString(BinaryReader r) => Encoding.UTF8.GetString(r.ReadBytes(r.ReadUInt16()));

    public static AiRecordingHeader ReadHeader(BinaryReader r)
    {
        ulong seed = r.ReadUInt64();
        string map = Encoding.UTF8.GetString(r.ReadBytes(r.ReadUInt16()));
        var header = new AiRecordingHeader(seed, map, r.ReadUInt64(), r.ReadUInt64(), r.ReadInt32(), r.ReadInt32());
        return More(r) ? header with { Flags = r.ReadByte() } : header;
    }

    /// <summary>A BotAdded record's payload: the bot, its seed, its skill levels and (format 8's tail) its home point.</summary>
    public static void WriteBotAdded(BinaryWriter w, ActorId bot, ulong seed, ReadOnlySpan<byte> skillLevels, AiVector? home)
    {
        Write(w, bot);
        w.Write(seed);
        w.Write((ushort)skillLevels.Length);
        w.Write(skillLevels);
        w.Write(home.HasValue);
        if (home is { } at)
            Write(w, at);
    }

    /// <summary>Reads a BotAdded record's payload; an older record (no tail) has no home point.</summary>
    public static (ActorId Bot, ulong Seed, byte[] Skills, AiVector? Home) ReadBotAdded(BinaryReader r)
    {
        ActorId bot = ReadActor(r);
        ulong seed = r.ReadUInt64();
        byte[] skills = r.ReadBytes(r.ReadUInt16());
        AiVector? home = More(r) && r.ReadBoolean() ? ReadVector(r) : null;
        return (bot, seed, skills, home);
    }

    public static void Write(BinaryWriter w, ActorId a)
    {
        w.Write(a.Slot);
        w.Write(a.Serial);
    }

    public static ActorId ReadActor(BinaryReader r) => new(r.ReadInt32(), r.ReadInt32());

    public static void Write(BinaryWriter w, AiVector v)
    {
        w.Write(v.X);
        w.Write(v.Y);
        w.Write(v.Z);
    }

    public static AiVector ReadVector(BinaryReader r) => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

    public static void Write(BinaryWriter w, AiAngles a)
    {
        w.Write(a.Pitch);
        w.Write(a.Yaw);
        w.Write(a.Roll);
    }

    public static AiAngles ReadAngles(BinaryReader r) => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());

    public static void Write(BinaryWriter w, in AiEvent e)
    {
        w.Write((byte)e.Kind);
        Write(w, e.Bot);
        w.Write(e.Tick.Value);
        Write(w, e.Other);
        Write(w, e.Position);
        Write(w, e.Velocity);
        w.Write(e.Amount);
        w.Write(e.Code);
        w.Write(e.Code2);
    }

    public static AiEvent ReadEvent(BinaryReader r)
        => new((AiEventKind)r.ReadByte(), ReadActor(r), new Tick(r.ReadInt32()), ReadActor(r),
               ReadVector(r), ReadVector(r), r.ReadSingle(), r.ReadInt32(), r.ReadInt32());

    public static void Write(BinaryWriter w, in SelfState s)
    {
        Write(w, s.Origin);
        Write(w, s.Velocity);
        Write(w, s.Eye);
        w.Write(s.Health);
        w.Write(s.Armour);
        w.Write(s.ActiveWeapon);
        w.Write(s.Clip);
        w.Write(s.Reserve);
        w.Write((byte)s.Flags);
    }

    public static SelfState ReadSelf(BinaryReader r)
        => new(ReadVector(r), ReadVector(r), ReadAngles(r), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(),
               r.ReadInt32(), r.ReadInt32(), (SelfFlags)r.ReadByte());

    public static void Write(BinaryWriter w, in ActorFacts f)
    {
        Write(w, f.Id);
        Write(w, f.Origin);
        Write(w, f.Velocity);
        w.Write(f.WeaponSeen);
        w.Write((byte)f.Activity);
        w.Write(f.VisibleFraction);
    }

    public static ActorFacts ReadFacts(BinaryReader r)
        => new(ReadActor(r), ReadVector(r), ReadVector(r), r.ReadInt32(), (ActorActivity)r.ReadByte(), r.ReadSingle());

    /// <summary>
    /// A snapshot: its tick, then each present view in slot order; each
    /// sighted actor named through <paramref name="actors"/> when given (the
    /// recorder's anonymiser, §3.4.4).
    /// </summary>
    public static void Write(BinaryWriter w, AiSnapshot s, Func<ActorId, ActorId>? actors = null, AiHudMemo? huds = null)
    {
        w.Write(s.Tick.Value);
        int present = 0;
        for (int slot = 0; slot < s.Slots; slot++)
            if (s.ViewFor(slot) is not null)
                present++;
        w.Write((ushort)present);
        for (int slot = 0; slot < s.Slots; slot++)
        {
            if (s.ViewFor(slot) is not { } view)
                continue;
            Write(w, view.Bot);
            Write(w, view.Self);
            w.Write((ushort)view.SightedCount);
            foreach (ref readonly ActorFacts f in view.Sighted)
                Write(w, actors is null ? f : f with { Id = actors(f.Id) });
        }

        // Format 5's tail: each view's second-trigger pool and frags, in the same order.
        for (int slot = 0; slot < s.Slots; slot++)
        {
            if (s.ViewFor(slot) is { } view)
            {
                w.Write(view.Self.AltAmmo);
                w.Write(view.Self.Grenades);
            }
        }

        // Format 6's tail: each view's own team, then each sighted actor's, in the same order.
        for (int slot = 0; slot < s.Slots; slot++)
        {
            if (s.ViewFor(slot) is not { } view)
                continue;
            w.Write((byte)view.Self.Team);
            foreach (ref readonly ActorFacts f in view.Sighted)
                w.Write((byte)f.Team);
        }

        // Format 10's tail: what a class-based game draws (each view's class, conditions, metal; each sighted actor's class,
        // conditions, borrowed name, facing), and the game's HUD: 0 none, 1 the bot's last one again, 2 new bytes.
        for (int slot = 0; slot < s.Slots; slot++)
        {
            if (s.ViewFor(slot) is not { } view)
                continue;
            w.Write((byte)view.Self.Class);
            w.Write((byte)((int)view.Self.Conditions & PerceivedView.LowConditions));
            w.Write(view.Self.Metal);
            foreach (ref readonly ActorFacts f in view.Sighted)
            {
                w.Write((byte)f.Class);
                w.Write((byte)((int)f.Conditions & PerceivedView.LowConditions));
                w.Write((byte)f.NameSlot);
                w.Write(f.Facing.Pitch);
                w.Write(f.Facing.Yaw);
            }

            if (view.GameHud is not { } hud)
                w.Write((byte)0);
            else if (huds is not null && huds.WroteLast(view.Bot.Slot, hud))
                w.Write((byte)1);
            else
            {
                byte[] bytes = hud.Recorded();
                w.Write((byte)2);
                w.Write(bytes.Length);
                w.Write(bytes);
                huds?.Wrote(view.Bot.Slot, hud);
            }
        }

        // Format 12's tail, only when a view holds a condition past format 10's byte: each view's own high byte, then each
        // sighted actor's. With none the record ends where format 11's did.
        if (!HasHighConditions(s))
            return;
        for (int slot = 0; slot < s.Slots; slot++)
        {
            if (s.ViewFor(slot) is not { } view)
                continue;
            w.Write(HighConditions(view.Self.Conditions));
            foreach (ref readonly ActorFacts f in view.Sighted)
                w.Write(HighConditions(f.Conditions));
        }
    }

    private static byte HighConditions(ActorConditions c) => (byte)((int)c >> 8);

    /// <summary>Whether any view in <paramref name="s"/> holds a condition format 10's byte cannot: the test for format 12's tail.</summary>
    public static bool HasHighConditions(AiSnapshot s)
    {
        ArgumentNullException.ThrowIfNull(s);
        for (int slot = 0; slot < s.Slots; slot++)
        {
            if (s.ViewFor(slot) is not { } view)
                continue;
            if (HighConditions(view.Self.Conditions) != 0)
                return true;
            foreach (ref readonly ActorFacts f in view.Sighted)
            {
                if (HighConditions(f.Conditions) != 0)
                    return true;
            }
        }

        return false;
    }

    /// <summary>Reads a snapshot payload into <paramref name="ring"/>'s slot for its tick (not yet published).</summary>
    public static AiSnapshot ReadSnapshot(BinaryReader r, SnapshotRing ring, AiHudMemo? huds = null)
    {
        AiSnapshot s = ring.BeginWrite(new Tick(r.ReadInt32()));
        int views = r.ReadUInt16();
        for (int i = 0; i < views; i++)
        {
            ActorId bot = ReadActor(r);
            PerceivedView view = s.Add(bot, ReadSelf(r));
            int sighted = r.ReadUInt16();
            for (int j = 0; j < sighted; j++)
                view.AddSighted(ReadFacts(r));
        }

        if (More(r))
        {
            for (int slot = 0; slot < s.Slots; slot++)
            {
                if (s.ViewFor(slot) is { } view)
                {
                    int alt = r.ReadInt32();
                    view.SetAltAmmo(alt, r.ReadInt32());
                }
            }
        }

        if (More(r))
        {
            for (int slot = 0; slot < s.Slots; slot++)
            {
                if (s.ViewFor(slot) is not { } view)
                    continue;
                int self = r.ReadByte();
                int[] teams = new int[view.SightedCount];
                for (int i = 0; i < teams.Length; i++)
                    teams[i] = r.ReadByte();
                view.SetTeams(self, teams);
            }
        }

        if (More(r))
        {
            for (int slot = 0; slot < s.Slots; slot++)
            {
                if (s.ViewFor(slot) is not { } view)
                    continue;
                int cls = r.ReadByte();
                var conditions = (ActorConditions)r.ReadByte();
                int metal = r.ReadInt32();
                var drawn = new (int, ActorConditions, int, AiAngles)[view.SightedCount];
                for (int i = 0; i < drawn.Length; i++)
                {
                    int c = r.ReadByte();
                    var cond = (ActorConditions)r.ReadByte();
                    int name = r.ReadByte();
                    float pitch = r.ReadSingle();
                    drawn[i] = (c, cond, name, new AiAngles(pitch, r.ReadSingle(), 0f));
                }

                view.SetDrawn(cls, conditions, metal, drawn);
                switch (r.ReadByte())
                {
                    case 1:
                        view.SetGameHud(huds?.ReadLast(view.Bot.Slot)
                                        ?? throw new InvalidDataException($"a snapshot names bot {view.Bot}'s last HUD and the reader kept none"));
                        break;
                    case 2:
                        var hud = new RecordedGameHud(r.ReadBytes(r.ReadInt32()));
                        huds?.Read(view.Bot.Slot, hud);
                        view.SetGameHud(hud);
                        break;
                }
            }
        }

        if (More(r))
        {
            for (int slot = 0; slot < s.Slots; slot++)
            {
                if (s.ViewFor(slot) is not { } view)
                    continue;
                int self = r.ReadByte();
                int[] high = new int[view.SightedCount];
                for (int i = 0; i < high.Length; i++)
                    high[i] = r.ReadByte();
                view.SetHighConditions(self, high);
            }
        }

        return s;
    }

    public static void Write(BinaryWriter w, in IntentCommand i)
    {
        Write(w, i.Bot);
        w.Write(i.FromTick.Value);
        w.Write(i.Seq);
        w.Write(i.ExpiresTick.Value);

        MoveIntent m = i.Move;
        w.Write((byte)m.Kind);
        w.Write((byte)m.Speed);
        w.Write(m.CornerCount);
        Write(w, m.Corner0);
        Write(w, m.Corner1);
        Write(w, m.Corner2);
        Write(w, m.Corner3);
        Write(w, m.Direction);
        w.Write(m.CrouchOn);
        w.Write(m.Ticks);

        LookIntent l = i.Look;
        w.Write((byte)l.Kind);
        Write(w, l.Point);
        Write(w, l.Actor);
        w.Write((byte)l.Aim);
        w.Write(l.LeadSeconds);
        w.Write(l.Ticks);

        ActionIntent a = i.Action;
        w.Write((byte)a.Kind);
        w.Write((byte)((byte)a.Style | (i.HoldsAtFriend ? HoldsAtFriendBit : 0)));
        w.Write(a.WeaponSlot);
        w.Write(a.OneShotSeq);

        DecisionReason d = i.Reason;
        w.Write(d.NodeId);
        w.Write(d.Utility);
        w.Write(d.ScoreboardTerm);
        w.Write(d.AmmoTerm);

        // Format 6's tail, only when the intent says something: an intent that does not
        // encodes as format 5's did, so a recording made before callouts compares byte for byte.
        SayIntent say = i.Say;
        if (say.Says)
        {
            w.Write((byte)say.Kind);
            Write(w, say.Place);
            w.Write(say.Count);
            w.Write(say.Subject);
            w.Write(say.DelayTicks);
            w.Write((byte)say.Team);
            w.Write(say.Text);
        }
    }

    public static IntentCommand ReadIntent(BinaryReader r)
    {
        ActorId bot = ReadActor(r);
        var from = new Tick(r.ReadInt32());
        int seq = r.ReadInt32();
        var expires = new Tick(r.ReadInt32());
        var move = new MoveIntent((MoveKind)r.ReadByte(), (MoveSpeed)r.ReadByte(), r.ReadByte(), ReadVector(r),
                                  ReadVector(r), ReadVector(r), ReadVector(r), ReadVector(r), r.ReadBoolean(), r.ReadInt32());
        var look = new LookIntent((LookKind)r.ReadByte(), ReadVector(r), ReadActor(r), (AimPoint)r.ReadByte(),
                                  r.ReadSingle(), r.ReadInt32());
        var kind = (ActionKind)r.ReadByte();
        byte style = r.ReadByte();
        var action = new ActionIntent(kind, (FireStyle)(style & ~HoldsAtFriendBit), r.ReadInt32(), r.ReadInt32());
        var reason = new DecisionReason(r.ReadInt32(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        SayIntent say = More(r)
            ? new SayIntent((CalloutKind)r.ReadByte(), ReadVector(r), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadByte(), r.ReadBoolean())
            : default;
        return new IntentCommand(bot, from, seq, expires, move, look, action, reason, say, (style & HoldsAtFriendBit) != 0);
    }

    /// <summary>
    /// The Intent record's action style byte's top bit (format 11): <see cref="IntentCommand.HoldsAtFriend"/> (round 2's
    /// S9). No <see cref="FireStyle"/> comes near it, and an intent that does not hold at a friend (every HL2MP one, every
    /// one recorded before) writes the byte as before; an older file never has it set.
    /// </summary>
    public const byte HoldsAtFriendBit = 0x80;

    public static void Write(BinaryWriter w, in AiUserCmd c)
    {
        Write(w, c.Actor);
        w.Write(c.Tick.Value);
        w.Write(c.CommandNumber);
        w.Write(c.TickCount);
        Write(w, c.View);
        w.Write(c.ForwardMove);
        w.Write(c.SideMove);
        w.Write(c.UpMove);
        w.Write(c.Buttons);
        w.Write(c.Impulse);
        w.Write(c.WeaponSelect);
        w.Write(c.WeaponSubtype);
        w.Write(c.RandomSeed);
        w.Write(c.MouseDx);
        w.Write(c.MouseDy);
    }

    public static void Write(BinaryWriter w, in AiActorFrame f)
    {
        Write(w, f.Actor);
        w.Write(f.Tick.Value);
        Write(w, f.Origin);
        Write(w, f.Eye);
        Write(w, f.Velocity);
    }

    public static AiActorFrame ReadFrame(BinaryReader r)
        => new(ReadActor(r), new Tick(r.ReadInt32()), ReadVector(r), ReadVector(r), ReadVector(r));

    public static AiUserCmd ReadUserCmd(BinaryReader r)
        => new(ReadActor(r), new Tick(r.ReadInt32()), r.ReadInt32(), r.ReadInt32(), ReadAngles(r), r.ReadSingle(),
               r.ReadSingle(), r.ReadSingle(), r.ReadInt32(), r.ReadByte(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(),
               r.ReadInt16(), r.ReadInt16());
}

/// <summary>
/// Each bot's last game HUD a recording wrote or a reader read (format 10): a snapshot whose HUD is the bot's last one
/// says so in a byte rather than write it again. A recorder and each reader of one file keep one each.
/// </summary>
public sealed class AiHudMemo
{
    private readonly Dictionary<int, GameHud> _written = new();
    private readonly Dictionary<int, GameHud> _read = new();

    /// <summary>Whether <paramref name="hud"/> is the one last written for the bot in <paramref name="slot"/>.</summary>
    public bool WroteLast(int slot, GameHud hud) => _written.TryGetValue(slot, out GameHud? last) && ReferenceEquals(last, hud);

    public void Wrote(int slot, GameHud hud) => _written[slot] = hud;

    /// <summary>The HUD last read for the bot in <paramref name="slot"/>, or null.</summary>
    public GameHud? ReadLast(int slot) => _read.GetValueOrDefault(slot);

    public void Read(int slot, GameHud hud) => _read[slot] = hud;
}
