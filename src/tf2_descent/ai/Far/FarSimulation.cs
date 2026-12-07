using System.Collections.Immutable;
using SourceSharp.Ai;
using TF2.Descent.Ai.Brains;
using TF2.Descent.Ai.Level;
using TF2.Descent.Ai.Roster;
using TF2.Descent.Ai.Senses;
using TF2.Descent.Rules.Horde;

namespace TF2.Descent.Ai.Far;

/// <summary>
/// A sound the far simulation hears (plan_descent_logic 3.5, RPG plan B.3): where it was made,
/// how far it carries (world units, walked through doors), and the hero seat that made it (-1
/// for none: a barrel, a door), and what it was.
/// </summary>
public readonly record struct SoundEvent(int Room, AiVector Position, float Loudness, int Seat, SoundKind Kind = SoundKind.Unknown);

/// <summary>
/// The far simulation (plan_descent_logic 3.5): one tick at horde.json's rate, a pure function
/// of the roster's state, the sounds, what the heroes can see into, and the tick. No combat
/// happens far.
///
/// <list type="number">
/// <item><b>Sound</b> reaches a sleeping or far robot when the walk from the sound to it through
/// doors (<see cref="HordeLevel.PathDistance"/>) is within its loudness and its room is within
/// <see cref="HearingSenses.RoomsFor"/> doors of the sound's. A robot that hears
/// remembers where and when; its pack is alerted to the sound, and the pack's sleepers wake.
/// Bodied robots hear through the server's senses, not here.</item>
/// <item><b>Sight</b> (L28, 2026-12-06): a far robot whose pack is not yet alerted to a hero sees one who
/// is not veiled (<see cref="HeroPose.Veil"/>: his respawn's grace), stands no more than
/// <see cref="SightSenses.Rooms"/> doors from its room, within horde.json's sight range times his
/// <see cref="HeroPose.SightScale"/> and his room's light (<see cref="SightSenses.LightScale"/>), or his lit
/// lamp's reach up to that range, as the brains' sight reads them (the far simulation reads no
/// Alertness), in its cone or within the around radius, and whose own line reaches its spot
/// (<see cref="IHeroSight.LooksAt"/>: the heroes' sight, so it costs the server's trace budget and never
/// guesses). It remembers him, and its pack is alerted to where he stands, as a sound would.</item>
/// <item>A pack whose contact is older than <see cref="HordeSettings.AlertMemorySeconds"/> calms; so
/// does one whose contact is past its leash (<see cref="HordeLeash"/>: more than
/// <see cref="HordeSettings.LeashDoors"/> doors from the room the pack was placed in, or in a live
/// boss's arena that is not its home: <see cref="RobotRoster.SealedArena"/>), the boss's pack aside.</item>
/// <item>Each far robot, in row order: its statuses tick (the rules, through the roster); a
/// stunned robot, the boss, and a robot in a room a hero can see into hold. An alerted pack's
/// robots walk to its contact, until the room the walk enters next is past the leash: then the pack
/// calms, as a lapse does, and the robot turns for home; a calm robot walks home and patrols its room's markers (waiting
/// <see cref="HordeSettings.PatrolDwellSeconds"/> at each), or holds at its only marker.</item>
/// <item>A summoned ally (8.6) hears nothing here and walks after its summoner instead (<see cref="Follow"/>).</item>
/// <item>A robot walks the room graph a door at a time at its stats' speed times its status
/// slow. It never enters a room a hero can see into: it queues at that door in its own room,
/// the first <see cref="DoorQueueSettings.Backoff"/> short of it and each after it
/// <see cref="DoorQueueSettings.Spacing"/> further back.</item>
/// </list>
/// </summary>
public sealed class FarSimulation
{
    private readonly HordeSettings _settings;
    private readonly HordeLevel _level;
    private readonly float _dt;
    private readonly long _dwellTicks;
    private readonly long _memoryTicks;
    private readonly int[] _queued;   // per door and side, this tick
    private readonly HordeAlerts? _alerts;
    private readonly HordeLeash _leash;
    private readonly float[] _roomSight;   // per room: how far a far robot sees a hero standing in it (the range times its light)
    private readonly float _cosHalfCone;
    private HordeLeash _tickLeash;   // _leash sealing this tick's live boss arena

    public FarSimulation(HordeSettings settings, HordeLevel level, float dt, long dwellTicks, long memoryTicks, int[] queued, float[] roomSight,
                         HordeAlerts? alerts = null)
    {
        _alerts = alerts;
        _roomSight = roomSight;
        _cosHalfCone = MathF.Cos((float)settings.Senses.Sight.HalfConeDeg * (MathF.PI / 180f));
        _settings = settings;
        _leash = new HordeLeash(settings.LeashDoors);
        _level = level;
        _dt = dt;
        _dwellTicks = dwellTicks;
        _memoryTicks = memoryTicks;
        _queued = queued;
    }

    /// <summary>The far simulation for one level, on a server ticking at <paramref name="ticksPerSecond"/>.</summary>
    public static FarSimulation For(HordeSettings settings, HordeLevel level, double ticksPerSecond, HordeAlerts? alerts = null) =>
        new(settings, level, (float)(1 / settings.FarTickHz),
            (long)Math.Ceiling(settings.PatrolDwellSeconds * ticksPerSecond),
            (long)Math.Ceiling(settings.AlertMemorySeconds * ticksPerSecond),
            new int[2 * level.Doors.Length],
            [.. level.Rooms.Select(r => (float)(settings.Senses.Sight.Range * settings.Senses.Sight.LightScale(r.Light, r.DarkByDesign)))], alerts);

    /// <summary>Server ticks between far ticks, for the caller's schedule.</summary>
    public static long Interval(HordeSettings settings, double ticksPerSecond) =>
        Math.Max(1, (long)Math.Round(ticksPerSecond / settings.FarTickHz));

    /// <summary>One far tick: the <paramref name="sounds"/> since the last, what far robots see of <paramref name="heroes"/>, the packs' memory, each far robot's step.</summary>
    public void Tick(RobotRoster roster, IHeroSight sight, ReadOnlySpan<SoundEvent> sounds, long now, ReadOnlySpan<HeroPose> heroes = default)
    {
        foreach (ref readonly var s in sounds)
            Hear(roster, s, now);
        if (!heroes.IsEmpty)
            See(roster, sight, heroes, now);

        _tickLeash = _leash.Sealing(roster.SealedArena());

        for (int p = 0; p < roster.PackCount; p++)
            if (roster.PackAlert(p) != AlertLevel.Calm && (roster.ContactTick(p) < now - _memoryTicks || Leashed(roster, p)))
                roster.CalmPack(p);

        Array.Clear(_queued);
        for (int i = 0; i < roster.Count; i++)
        {
            if (roster.StateAt(i) != RobotState.Far) continue;
            roster.TickStatuses(i, now);
            if (roster.StateAt(i) != RobotState.Far) continue;   // the statuses killed it
            Move(roster, sight, i, now);
        }
    }

    /// <summary>Whether pack <paramref name="p"/>'s contact is past its leash from the room it was placed in (never the boss's pack: it holds its arena).</summary>
    private bool Leashed(RobotRoster roster, int p) =>
        roster.PackSize(p) > 0 && !roster.IsBoss(roster.PackFirst(p)) && _tickLeash.Past(_level, roster.PackRoom(p), -1, roster.ContactRoom(p));

    private void Hear(RobotRoster roster, in SoundEvent s, long now)
    {
        for (int i = 0; i < roster.Count; i++)
        {
            var state = roster.StateAt(i);
            if (state is not (RobotState.Asleep or RobotState.Far) || roster.AllyAt(i)) continue;   // a sound is the horde's lead to a hero
            if (_level.Distance(s.Room, roster.RoomRef(i)) > _settings.Senses.Hearing.RoomsFor(s.Seat)) continue;
            if (_level.PathDistance(s.Room, s.Position, roster.RoomRef(i), roster.PositionRef(i)) > s.Loudness) continue;
            roster.Hear(i, s.Position, now, s.Seat);
            roster.AlertPack(roster.PackAt(i), s.Room, s.Position, now, s.Seat);
            if (_alerts is not null)
                Logged(roster, i, s, now);
        }
    }

    /// <summary>The dev log's view of a far hearing: the hearer, then the rest of its pack, called.</summary>
    private void Logged(RobotRoster roster, int i, in SoundEvent s, long now) =>
        Logged(roster, i, AlertCause.FarSound, s.Kind, s.Position, s.Room, s.Seat, now);

    /// <summary>The dev log's view of a far alert by <paramref name="cause"/>: the robot, then the rest of its pack, called.</summary>
    private void Logged(RobotRoster roster, int i, AlertCause cause, SoundKind kind, AiVector from, int fromRoom, int seat, long now)
    {
        int pack = roster.PackAt(i);
        for (int k = roster.PackFirst(pack), end = k + roster.PackSize(pack); k < end; k++)
            if (roster.StateAt(k) != RobotState.Dead)
                _alerts!.Add(new AlertRecord(now, k, pack, k == i ? cause : AlertCause.PackCall, kind, roster.PositionRef(k),
                                             roster.RoomRef(k), from, fromRoom, seat, roster.Body(k) != 0));
    }

    /// <summary>The far robots' sight (see the class remarks): each far robot not yet drawn to a hero looks at each hero.</summary>
    private void See(RobotRoster roster, IHeroSight sight, ReadOnlySpan<HeroPose> heroes, long now)
    {
        var senses = _settings.Senses.Sight;
        for (int i = 0; i < roster.Count; i++)
        {
            if (roster.StateAt(i) != RobotState.Far || roster.AllyAt(i) || roster.Stunned(i) || roster.PackAlertedToHero(roster.PackAt(i)))
                continue;
            int room = roster.RoomRef(i);
            AiVector at = roster.PositionRef(i);
            foreach (ref readonly var hero in heroes)
            {
                if (hero.Veil != HeroVeil.None || (uint)hero.Room >= (uint)_roomSight.Length || _level.Distance(room, hero.Room) > senses.Rooms)
                    continue;
                AiVector to = hero.Feet - at;
                float d = to.Length;
                float range = _roomSight[hero.Room] * hero.SightScale;
                if (hero.LampReach > 0f)
                    range = MathF.Max(range, MathF.Min((float)senses.Range, (float)senses.LampReach(hero.LampReach, hero.Beacon)));
                if (d > range || (d > senses.AroundRadius && !Faces(roster.YawRef(i), to)) || !sight.LooksAt(at))
                    continue;
                roster.Hear(i, hero.Feet, now, hero.Seat);
                roster.AlertPack(roster.PackAt(i), hero.Room, hero.Feet, now, hero.Seat);
                if (_alerts is not null)
                    Logged(roster, i, AlertCause.FarSight, SoundKind.Unknown, hero.Feet, hero.Room, hero.Seat, now);
                break;
            }
        }
    }

    /// <summary>Whether a robot facing <paramref name="yaw"/> degrees has <paramref name="to"/> inside its cone.</summary>
    private bool Faces(float yaw, AiVector to)
    {
        float flat = to.Length2D;
        if (flat <= 1f) return true;
        float r = yaw * (MathF.PI / 180f);
        return (MathF.Cos(r) * to.X + MathF.Sin(r) * to.Y) / flat >= _cosHalfCone;
    }

    private void Move(RobotRoster roster, IHeroSight sight, int i, long now)
    {
        int room = roster.RoomRef(i);
        if (roster.AllyAt(i))
        {
            Follow(roster, i);
            return;
        }
        if (roster.Stunned(i) || roster.BossAt(i) || sight.CanSeeInto(room))
        {
            roster.SetActivity(i, FarActivity.Hold);
            return;
        }

        // The goal: the pack's contact, or home.
        int pack = roster.PackAt(i);
        int goalRoom;
        AiVector goal;
        FarActivity activity;
        var markers = _level.Rooms[roster.HomeRoom(i)].Markers;
        ref int patrol = ref roster.PatrolMarkerRef(i);
        if (roster.PackAlert(pack) != AlertLevel.Calm && roster.ContactRoom(pack) >= 0
            && _tickLeash.Past(_level, roster.HomeRoom(i), HordeLeash.NextOf(_level, room, roster.ContactRoom(pack)), roster.ContactRoom(pack)))
        {
            // The walk to the contact would take it past its leash: the pack gives up, as a lapse does, and it turns for home.
            roster.CalmPack(pack);
        }

        if (roster.PackAlert(pack) != AlertLevel.Calm && roster.ContactRoom(pack) >= 0)
        {
            goalRoom = roster.ContactRoom(pack);
            goal = roster.Contact(pack);
            activity = FarActivity.Converge;
        }
        else
        {
            goalRoom = roster.HomeRoom(i);
            goal = markers.IsEmpty ? roster.PositionRef(i) : PatrolGoal(roster, i, markers, patrol);
            activity = room != goalRoom ? FarActivity.Return : markers.Length > 1 ? FarActivity.Patrol : FarActivity.Hold;
        }

        float step = (float)(roster.SpeedAt(i) * roster.SpeedFactor(i) * _dt);
        ref AiVector at = ref roster.PositionRef(i);
        if (room != goalRoom)
        {
            int next = _level.NextRoom(room, goalRoom);
            if (next < 0)
            {
                roster.SetActivity(i, FarActivity.Hold);
                return;
            }
            int d = _level.DoorBetween(room, next);
            var door = _level.Doors[d];
            if (sight.CanSeeInto(next))
            {
                int slot = _queued[2 * d + (room == door.RoomA ? 0 : 1)]++;
                var spot = door.Position - door.Into(room) * (float)(_settings.DoorQueue.Backoff + slot * _settings.DoorQueue.Spacing);
                Walk(roster, i, ref at, spot, step);
                roster.SetActivity(i, FarActivity.Queue);
                return;
            }
            if (Walk(roster, i, ref at, door.Position, step))
                roster.RoomRef(i) = next;
            roster.SetActivity(i, activity);
            return;
        }

        bool arrived = Walk(roster, i, ref at, goal, step) || at.DistanceTo(goal) <= _settings.ArriveRadius;
        roster.SetActivity(i, activity);
        if (activity != FarActivity.Patrol || !arrived) return;
        ref long dwell = ref roster.DwellUntilRef(i);
        if (dwell == 0) dwell = now + _dwellTicks;
        else if (now >= dwell)
        {
            patrol = (patrol + 1) % markers.Length;
            dwell = 0;
        }
    }

    /// <summary>
    /// A summoned ally without a body (8.6) walks after its summoner: to its home, which is where he stands
    /// (<see cref="RobotRoster.Follow"/>), a door at a time, into rooms the heroes see into too (it is theirs);
    /// stunned, it holds.
    /// </summary>
    private void Follow(RobotRoster roster, int i)
    {
        int room = roster.RoomRef(i), goalRoom = roster.HomeRoom(i);
        float step = (float)(roster.SpeedAt(i) * roster.SpeedFactor(i) * _dt);
        ref AiVector at = ref roster.PositionRef(i);
        int next = room == goalRoom ? room : _level.NextRoom(room, goalRoom);
        if (roster.Stunned(i) || next < 0)
        {
            roster.SetActivity(i, FarActivity.Hold);
            return;
        }

        if (next != room)
        {
            if (Walk(roster, i, ref at, _level.Doors[_level.DoorBetween(room, next)].Position, step))
                roster.RoomRef(i) = next;
            roster.SetActivity(i, FarActivity.Return);
            return;
        }

        bool there = at.DistanceTo(roster.Post(i)) <= _settings.ArriveRadius || Walk(roster, i, ref at, roster.Post(i), step);
        roster.SetActivity(i, there ? FarActivity.Hold : FarActivity.Return);
    }

    /// <summary>
    /// Where a robot patrolling its home room stands at marker <paramref name="patrol"/>: its
    /// post (HO9) carried from its home marker to that one, so the pack keeps the places the
    /// director gave it at every marker and stands at its posts at home. A robot with no home
    /// marker (a dev command's) goes to the marker itself.
    /// </summary>
    private static AiVector PatrolGoal(RobotRoster roster, int i, ImmutableArray<PackMarker> markers, int patrol)
    {
        var marker = markers[patrol % markers.Length].Position;
        int home = roster.HomeMarker(i);
        return home < 0 || home >= markers.Length ? marker : roster.Post(i) + (marker - markers[home].Position);
    }

    /// <summary>Walks <paramref name="at"/> up to <paramref name="step"/> towards <paramref name="to"/>, facing the way it goes. Returns whether it got there.</summary>
    private static bool Walk(RobotRoster roster, int i, ref AiVector at, AiVector to, float step)
    {
        var delta = to - at;
        float length = delta.Length;
        if (length <= step)
        {
            if (length > 0) roster.YawRef(i) = MathF.Atan2(delta.Y, delta.X) * (180f / MathF.PI);
            at = to;
            return true;
        }
        if (step <= 0) return false;
        at += delta * (step / length);
        roster.YawRef(i) = MathF.Atan2(delta.Y, delta.X) * (180f / MathF.PI);
        return false;
    }
}
