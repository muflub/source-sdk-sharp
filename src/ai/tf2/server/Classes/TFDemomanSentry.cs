//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Ai.TF2.Jump;
using TF2.Server.Projectiles;

namespace SourceSharp.Ai.TF2.Trees;

/// <summary>
/// The Demoman's sentry kill as stock's TFBot plays it (<c>CTFBotDestroyEnemySentry</c>, tf_bot_destroy_enemy_sentry.cpp;
/// <c>CTFBotStickybombSentrygun</c>, tf_bot_stickybomb_sentrygun.cpp), on honest inputs: the stand, the aim, the hold and
/// the detonation. Pure functions the play calls; its state is the play's.
/// </summary>
public static class TFDemomanSentryKill
{
    /// <summary>
    /// An aim lands a sticky on the sentry when its simulated impact is this near the sentry's middle
    /// (<c>IsAimOnTarget</c>'s and <c>FindStickybombAim</c>'s <c>explosionRadius</c> 75, tf_bot_stickybomb_sentrygun.cpp:91,
    /// tf_bot_destroy_enemy_sentry.cpp:118).
    /// </summary>
    public const float AimRadius = 75f;

    /// <summary>The sentry's middle over its origin: its hull's, <c>SENTRYGUN_MINS</c> (-20, -20, 0) to <c>SENTRYGUN_MAXS</c> (20, 20, 66) (tf_obj_sentrygun.cpp:48-49).</summary>
    public const float MiddleUp = 33f;

    /// <summary>The opportunistic sticky shot reaches no further than this from the eye to the sentry's middle (<c>tf_bot_max_sticky_launch_at_sentry_range</c> 1,500, tf_bot_destroy_enemy_sentry.cpp:25, :86).</summary>
    public const float OpportunisticRange = 1500f;

    /// <summary>The kill begins with the sentry in a clear line of fire within this (tf_bot_destroy_enemy_sentry.cpp:674).</summary>
    public const float LineOfFireRange = 1000f;

    /// <summary>The kill begins at the stand within this of it, and this flat (tf_bot_destroy_enemy_sentry.cpp:672-673).</summary>
    public const float StandArrive = 50f, StandArriveFlat = 25f;

    /// <summary>An aim found is kept while the bot stands within this of where it was found ("if we've moved, we need to re-search", tf_bot_stickybomb_sentrygun.cpp:204-213).</summary>
    public const float AimMoveTolerance = 1f;

    /// <summary>With no aim found in this long the kill is given up ("Can't find aim": the search timer, tf_bot_stickybomb_sentrygun.cpp:53, :129-132).</summary>
    public const float SearchSeconds = 3f;

    /// <summary>
    /// The laying's own end past stock's (whose Done arms are the sentry destroyed, out of ammo and no aim): a laying that has
    /// launched nothing in this long. The sentry destroyed is stock's, told by the kill feed's building line
    /// (<see cref="AiEventKind.BuildingDestroyed"/>, the <c>object_destroyed</c> every client's feed shows).
    /// </summary>
    public const float IdleSeconds = 10f;

    /// <summary>
    /// <see cref="IdleSeconds"/>' companion, the feed's fallback (the coordinator's ruling on review r5-dem's finding 3): a laying
    /// at a sentry it has not seen since the laying began ends after this many sets detonated, as a sentry gone with no feed line
    /// (its Engineer's own, one removed with him, one hauled away) would be laid at until the launcher was dry.
    /// </summary>
    public const int UnseenSets = 2;

    /// <summary>After a hit ends a laying, the next may begin this soon (the tactical monitor's own look, 0.3 to 0.5 s).</summary>
    public const float LayAgainMin = 0.3f, LayAgainMax = 0.5f;

    /// <summary>The stickies laid before the detonation (stock's 3; 5 in Mann vs. Machine, tf_bot_stickybomb_sentrygun.cpp:151-157).</summary>
    public const int Required = 3;

    /// <summary>
    /// The aim search's grid: charges from none to full in these steps (stock keeps the least it finds: "we need to be fast in
    /// combat", :241-243), and at each the elevations from <see cref="LowestDeg"/> up in <see cref="ElevationStepDeg"/>
    /// steps, the first that lands kept: the flattest, which meets a ceiling or a ledge least. Stock draws 100 random pitches
    /// and yaws (:227-240); a grid in order finds the same least charge every time and the flattest arc at it.
    /// </summary>
    public const float ChargeStep = 0.05f, ElevationStepDeg = 1f, LowestDeg = -30f, HighestDeg = 85f;

    /// <summary>
    /// Where a sticky launched from <paramref name="eye"/> along yaw <paramref name="yawDeg"/> and elevation
    /// <paramref name="elevationDeg"/> (up positive) at <paramref name="speed"/> comes down through <paramref name="atZ"/>, flown
    /// as the game flies it (the pipes' up-kick, the fall, the air's drag: <see cref="AimLead.LandsAt"/>); stock's own estimate
    /// is <c>EstimateStickybombProjectileImpactPosition</c> (tf_player.cpp:2151-2215). Null when it never does.
    /// </summary>
    public static AiVector? Impact(AiVector eye, float yawDeg, float elevationDeg, float speed, in WeaponFacts own, float drag, float atZ)
        => AimLead.LandsAt(eye, eye + Direction(yawDeg, elevationDeg) * 100f, speed, own.ProjectileGravity, own.LaunchUp, drag, atZ);

    /// <summary>The unit way along yaw <paramref name="yawDeg"/> and elevation <paramref name="elevationDeg"/> (up positive).</summary>
    public static AiVector Direction(float yawDeg, float elevationDeg)
    {
        float y = yawDeg * MathF.PI / 180f, e = elevationDeg * MathF.PI / 180f;
        return new AiVector(MathF.Cos(e) * MathF.Cos(y), MathF.Cos(e) * MathF.Sin(y), MathF.Sin(e));
    }

    /// <summary>The launch speed of a charge <paramref name="charge"/> (0 to 1 of the launcher's window): stock's remap, 900 to 2,400 u/s (tf_player.cpp:2154).</summary>
    public static float SpeedAt(float charge)
        => TFProjectileDefs.StickyMinChargeSpeed + (Math.Clamp(charge, 0f, 1f) * (TFProjectileDefs.StickyMaxChargeSpeed - TFProjectileDefs.StickyMinChargeSpeed));

    /// <summary>
    /// The aim onto a sentry whose middle is <paramref name="middle"/>, from <paramref name="eye"/>: the least charge (only an
    /// uncharged one when <paramref name="uncharged"/>: the opportunistic shot's, tf_bot_destroy_enemy_sentry.cpp:111-117),
    /// then the flattest elevation, whose simulated impact lands within <see cref="AimRadius"/> of the middle and whose line
    /// from the middle to the impact is clear (<paramref name="traced"/>: stock's brush trace, :95-98). Null for none.
    /// </summary>
    public static (float Charge, AiVector Look)? Aim(AiVector eye, AiVector middle, in WeaponFacts own, float drag, bool uncharged, Func<AiVector, bool> traced)
    {
        AiVector to = middle - eye;
        float yaw = MathF.Atan2(to.Y, to.X) * 180f / MathF.PI;
        for (float c = 0f; c <= 1f + 1e-4f; c += ChargeStep)
        {
            float speed = SpeedAt(c);
            for (float e = LowestDeg; e <= HighestDeg; e += ElevationStepDeg)
            {
                if (Impact(eye, yaw, e, speed, in own, drag, middle.Z) is { } hit && hit.DistanceTo(middle) <= AimRadius && traced(hit))
                    return (c, eye + Direction(yaw, e) * 500f);
            }

            if (uncharged)
                break;
        }

        return null;
    }

    /// <summary>
    /// Stock's yaw spread about the line to the sentry (<c>RandomFloat(-30, 30)</c>, tf_bot_stickybomb_sentrygun.cpp:230,
    /// tf_bot_destroy_enemy_sentry.cpp:146), searched in order from the direct line out, <see cref="YawStepDeg"/> a step: how an
    /// arc is found past a corner's edge.
    /// </summary>
    public const float YawSpreadDeg = 30f, YawStepDeg = 5f, FlightStepSeconds = 0.01f, FlightSeconds = 5f;

    /// <summary>Whether <paramref name="p"/> is in the level's free space: some span of its column holds it (outside the grid is solid).</summary>
    public static bool Free(VoxelColumns columns, AiVector p)
    {
        foreach (FreeSpan s in columns.Spans(columns.ColumnX(p.X), columns.ColumnY(p.Y)))
        {
            if (p.Z >= s.Bottom && p.Z < s.Top)
                return true;
        }

        return false;
    }

    /// <summary>The half width of stock's estimate's hull, a 16 u box (<c>UTIL_TraceHull</c>'s ±8, tf_player.cpp:2204).</summary>
    public const float HullHalf = 8f;

    /// <summary>Whether stock's 16 u box about <paramref name="p"/> is in the level's free space: every column it overlaps holds all its height.</summary>
    public static bool FreeBox(VoxelColumns columns, AiVector p)
    {
        int x0 = columns.ColumnX(p.X - HullHalf), x1 = columns.ColumnX(p.X + HullHalf), y0 = columns.ColumnY(p.Y - HullHalf), y1 = columns.ColumnY(p.Y + HullHalf);
        for (int x = x0; x <= x1; x++)
        {
            for (int y = y0; y <= y1; y++)
            {
                bool holds = false;
                foreach (FreeSpan s in columns.Spans(x, y))
                    holds |= p.Z - HullHalf >= s.Bottom && p.Z + HullHalf <= s.Top;
                if (!holds)
                    return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Where the sticky leaves the launcher for a view along <paramref name="forward"/>: 16 forward, 8 right, 6 down of the
    /// eye (<c>FirePipeBomb</c>'s <c>vecSrc</c>, which stock's estimate copies, tf_player.cpp:2171-2173).
    /// </summary>
    public static AiVector Muzzle(AiVector eye, AiVector forward)
    {
        AiVector right = new AiVector(forward.Y, -forward.X, 0f).Normalised();
        AiVector up = new(right.Y * forward.Z, -right.X * forward.Z, (right.X * forward.Y) - (right.Y * forward.X));
        return eye + (forward * TFProjectileDefs.PipeMuzzleForward) + (right * TFProjectileDefs.PipeMuzzleRight) + (up * TFProjectileDefs.PipeMuzzleUp);
    }

    /// <summary>
    /// Where a sticky launched along <paramref name="look"/> from the eye at <paramref name="eye"/> first meets the level's
    /// solid: stock's estimate (tf_player.cpp:2163-2212), from the muzzle, its 16 u hull every <see cref="FlightStepSeconds"/>
    /// through <paramref name="columns"/>' floors and walls, flown as the game flies a sticky (the up-kick, the fall, the
    /// drag). The last free place of the hull's middle (the muzzle itself when the hull starts in a solid: his own cover);
    /// null when it meets none in <see cref="FlightSeconds"/>, or, given <paramref name="within"/>, once it can no longer
    /// end within <see cref="AimRadius"/> of it (the search's prune: falling below it by more, or past it along the throw by
    /// more; neither comes back, as the fall and the drag never turn the flight round).
    /// </summary>
    public static AiVector? Flown(VoxelColumns columns, AiVector eye, AiVector look, float speed, in WeaponFacts own, float drag, AiVector? within = null)
    {
        AiVector forward = (look - eye).Normalised();
        AiVector upAxis = (new AiVector(0f, 0f, 1f) - forward * forward.Z).Normalised();
        AiVector v = forward * speed + upAxis * own.LaunchUp;
        AiVector p = Muzzle(eye, forward), start = p;
        if (!FreeBox(columns, p))
            return p;
        AiVector along = new AiVector(forward.X, forward.Y, 0f).Normalised();
        float reach = 0f;
        if (within is { } w)
        {
            // The flight keeps to the upright plane of its throw (the drag only slows it): a middle farther from that plane,
            // or ahead of a flight going back, is out of reach before it starts.
            AiVector to = new(w.X - start.X, w.Y - start.Y, 0f);
            if (MathF.Abs((along.X * to.Y) - (along.Y * to.X)) > AimRadius || (along.Dot(v) <= 0f && along.Dot(to) > AimRadius))
                return null;
            reach = to.Length + AimRadius;
        }

        int steps = (int)(FlightSeconds / FlightStepSeconds);
        for (int i = 0; i < steps; i++)
        {
            if (within is { } m && ((v.Z <= 0f && m.Z - p.Z > AimRadius) || along.Dot(p - start) > reach))
                return null;
            AiVector next = p + v * FlightStepSeconds;
            if (!FreeBox(columns, next))
                return p;
            v += new AiVector(0f, 0f, -own.ProjectileGravity * FlightStepSeconds) - v * (drag * v.Length * FlightStepSeconds);
            p = next;
        }

        return null;
    }

    /// <summary>Stock's trace from the sentry's middle to the impact (MASK_SOLID_BRUSHONLY, :95-98): every point along it free, the last 8 u (against the surface met) aside.</summary>
    public static bool LineFree(VoxelColumns columns, AiVector from, AiVector to)
    {
        float length = from.DistanceTo(to);
        const float step = 8f;
        for (float d = 0f; d < length - step; d += step)
        {
            if (!Free(columns, from + (to - from) * (d / length)))
                return false;
        }

        return true;
    }

    /// <summary>
    /// The aim through the level's solids (<paramref name="columns"/>): over stock's yaw spread and the elevations, the
    /// least charge (uncharged only when <paramref name="uncharged"/>), then the impact nearest the sentry's middle (the
    /// review's: the near edge of the 75 u disc is the riskiest), then the flattest; an impact counts within
    /// <see cref="AimRadius"/> of the middle with a free line from the middle to it. Null for none.
    /// </summary>
    public static (float Charge, AiVector Look)? AimThrough(VoxelColumns columns, AiVector eye, AiVector middle, in WeaponFacts own, float drag, bool uncharged)
    {
        AiVector to = middle - eye;
        float direct = MathF.Atan2(to.Y, to.X) * 180f / MathF.PI;
        for (float c = 0f; c <= 1f + 1e-4f; c += ChargeStep * 2f)
        {
            float speed = SpeedAt(c), best = float.MaxValue;
            AiVector bestLook = default;
            for (int k = 0; k <= (int)(2f * YawSpreadDeg / YawStepDeg); k++)
            {
                // 0, +5, -5, +10, -10, ...
                float yaw = direct + ((k + 1) / 2 * YawStepDeg * (k % 2 == 1 ? 1f : -1f));
                for (float e = LowestDeg; e <= HighestDeg; e += ElevationStepDeg * 2f)
                {
                    AiVector look = eye + Direction(yaw, e) * 500f;
                    if (Flown(columns, eye, look, speed, in own, drag, middle) is not { } hit)
                        continue;
                    float off = hit.DistanceTo(middle);
                    if (off <= AimRadius && off < best - 1e-3f && LineFree(columns, middle, hit))
                        (best, bestLook) = (off, look);
                }
            }

            if (best < float.MaxValue)
                return (c, bestLook);
            if (uncharged)
                break;
        }

        return null;
    }

    /// <summary>
    /// Stock's corner stand (<c>ComputeCornerAttackSpot</c>, tf_bot_destroy_enemy_sentry.cpp:451-523), on the map's sight
    /// table: the cells the sentry's cell sees within its range are its fire; the search walks without entering that fire (or,
    /// starting in it, out of it) and takes a cell beside it: a corner one step out of the sentry's sight. -1 for none; stock
    /// then walks at the sentry itself.
    /// </summary>
    public static int CornerStand(NavGraph graph, ICellSight sight, int from, int sentryCell, AiVector sentryAt, float range)
        => CornerStand(graph, sight, from, sentryCell, sentryAt, range, out _);

    /// <summary>
    /// The corner stand, and <paramref name="peek"/>: the cell beside it in the sentry's fire, the step into its sight (-1 with none).
    /// <para>
    /// As stock: the fire is marked first, over the cells within the range alone (:475-485), and the search runs from his own cell
    /// with no reach (<c>SearchSurroundingAreas( me->GetLastKnownArea(), scan )</c>, :497), never past the fire's edge. Starting in
    /// the fire, the stand is the first cell out of it (stock's escape, :384-391). Otherwise each fire cell the search steps into
    /// adds the cell it stepped from as an approach, once a fire cell (stock adds the prior area of each marked area its search
    /// visits, :398-401), and one is drawn (<paramref name="draw"/>: given the count, the index; stock's <c>RandomInt</c>, :506; the
    /// first found without one), in the search's own order. Stock then tries 25 random points of the area for one out of range or
    /// out of the gun's line (:510-518); a cell here is one point, its middle. The step from a stand to its peek is a walk (a drop or
    /// a ladder is no peek, there being no way back).
    /// </para>
    /// A cell <paramref name="refused"/> is no stand; out of the fire the search still walks through it. A peek onto the gun's own cell
    /// is none with <paramref name="peekNotGun"/>. <paramref name="walkOnly"/> leaves out the double jumps and links
    /// (<see cref="TFSniperSpots.Walkable"/>'s edges). <paramref name="route"/>, when given, is filled with the cells from his to the
    /// stand. With a <paramref name="target"/> the search is for the way to that cell alone (a walk repathed, stock's every second,
    /// :645-650): it answers the target when the way reaches it, else -1.
    /// </summary>
    public static int CornerStand(NavGraph graph, ICellSight sight, int from, int sentryCell, AiVector sentryAt, float range, out int peek,
                                  Func<int, bool>? refused = null, bool walkOnly = false, List<int>? route = null, Func<int, int>? draw = null,
                                  int target = -1, bool peekNotGun = false)
    {
        peek = -1;
        var near = new List<int>();
        graph.CellsNear(sentryAt.X - range, sentryAt.Y - range, sentryAt.X + range, sentryAt.Y + range, near);
        var fire = new HashSet<int>();
        foreach (int c in near)
        {
            if (InFire(graph, sight, sentryCell, sentryAt, range, c))
                fire.Add(c);
        }

        bool Walks(NavEdge e) => !walkOnly || e.Type is not (NavEdgeType.DoubleJump or NavEdgeType.Link);

        // The step from a stand to its peek is a walk, as in the stepping arm below.
        bool WalksBack(int stand, int to)
        {
            foreach (NavEdge e in graph.EdgesFrom(stand))
            {
                if (e.To == to && e.Type is (NavEdgeType.Walk or NavEdgeType.Door))
                    return true;
            }

            return false;
        }
        var parent = new Dictionary<int, int> { [from] = from };
        var queue = new Queue<int>();
        queue.Enqueue(from);
        bool escaping = fire.Contains(from);
        var approaches = new List<(int Stand, int Peek)>();
        while (queue.Count > 0)
        {
            int c = queue.Dequeue();
            bool inFire = fire.Contains(c);
            if (c == target)
            {
                approaches.Add((c, -1));
                break;
            }

            if (escaping && !inFire && refused?.Invoke(c) != true && target < 0 && WalksBack(c, parent[c]) && !(peekNotGun && parent[c] == sentryCell))
            {
                approaches.Add((c, parent[c]));
                break;
            }

            // Escaping, only the fire is walked; else never past its edge.
            if (inFire != escaping)
                continue;
            bool stands = !inFire && target < 0 && refused?.Invoke(c) != true;
            foreach (NavEdge e in graph.EdgesFrom(c))
            {
                if (!Walks(e) || parent.ContainsKey(e.To))
                    continue;
                if (!escaping && fire.Contains(e.To))
                {
                    // A step into the fire: the cell stepped from is its approach (a walk only, and not onto the gun with peekNotGun).
                    // The fire cell is claimed by its first approach, as stock's search visits an area once; refused, it waits for another.
                    if (!stands || e.Type is not (NavEdgeType.Walk or NavEdgeType.Door) || (peekNotGun && e.To == sentryCell))
                        continue;
                    parent[e.To] = c;
                    approaches.Add((c, e.To));
                    continue;
                }

                parent[e.To] = c;
                queue.Enqueue(e.To);
            }
        }

        if (approaches.Count == 0 || (target >= 0 && approaches[0].Stand != target))
            return -1;
        (int stand, peek) = approaches[draw is null ? 0 : Math.Clamp(draw(approaches.Count), 0, approaches.Count - 1)];
        if (route is not null)
        {
            route.Clear();
            for (int at = stand; ; at = parent[at])
            {
                route.Add(at);
                if (parent[at] == at)
                    break;
            }

            route.Reverse();
        }

        return stand;
    }

    /// <summary>
    /// Where to walk to stand on <paramref name="cell"/> coming toward it from <paramref name="beside"/>, the path follower stopping
    /// <see cref="Server.Nav.NavFollower.ArriveRadius"/> short of a goal: that far past the cell's middle, when the floor there is the
    /// cell's or one a walk joins to it at its height; else the middle (a ledge, a drop, a wall).
    /// </summary>
    public static AiVector OverAim(NavGraph graph, int cell, AiVector beside)
    {
        AiVector mid = graph.Cell(cell).Centre;
        AiVector step = new AiVector(mid.X - beside.X, mid.Y - beside.Y, 0f).Normalised() * Server.Nav.NavFollower.ArriveRadius;
        AiVector aim = mid + step;
        // FindCell answers the floor at or below its point: probed a step's rise up, it sees a floor that rises as one that falls.
        CellId under = graph.FindCell(aim + new AiVector(0f, 0f, OverAimRise));
        if (under.Index == cell)
            return aim;
        if (under.Index >= 0 && MathF.Abs(graph.Cell(under.Index).Centre.Z - mid.Z) <= OverAimRise)
        {
            foreach (NavEdge e in graph.EdgesFrom(cell))
            {
                if (e.To == under.Index && e.Type is (NavEdgeType.Walk or NavEdgeType.Door))
                    return aim;
            }
        }

        return mid;
    }

    /// <summary>How far the floor under an over-aim may lie from the cell's own and still be its floor (a step's rise).</summary>
    public const float OverAimRise = 18f;

    /// <summary>
    /// The next goal of a walk along <paramref name="route"/>: <paramref name="lead"/> on from its cell nearest <paramref name="at"/>,
    /// <paramref name="end"/> at its end (or with no way).
    /// </summary>
    public static AiVector RouteGoal(NavGraph graph, List<int> route, AiVector at, float lead, AiVector end)
    {
        if (route.Count == 0)
            return end;
        int nearest = 0;
        float best = float.MaxValue;
        for (int i = 0; i < route.Count; i++)
        {
            float d = graph.Cell(route[i]).Centre.DistanceTo(at);
            if (d < best)
                (best, nearest) = (d, i);
        }

        float along = 0f;
        int to = nearest;
        while (to + 1 < route.Count && along < lead)
        {
            along += graph.Cell(route[to]).Centre.DistanceTo(graph.Cell(route[to + 1]).Centre);
            to++;
        }

        return to == route.Count - 1 ? end : graph.Cell(route[to]).Centre;
    }

    /// <summary>
    /// Whether <paramref name="cell"/> is in the sentry's fire: within its range and seen from its cell, by the long-line pass past the
    /// near table's 1,024 u where the table has one (the range is 1,100 u).
    /// </summary>
    public static bool InFire(NavGraph graph, ICellSight sight, int sentryCell, AiVector sentryAt, float range, int cell)
        => graph.Cell(cell).Centre.DistanceTo(sentryAt) < range
           && (cell == sentryCell || ((sight as Server.Nav.ILongSight)?.VisibleFar(sentryCell, cell) ?? sight.Visible(sentryCell, cell)));
}

public sealed partial class TFDecider
{
    /// <summary>
    /// The Demoman's sentry kill, stock's two behaviours in one: the walk to a corner out of the sentry's sight
    /// (<c>CTFBotDestroyEnemySentry</c>, its opportunistic sticky shot and its line-of-fire start, tf_bot_destroy_enemy_sentry.cpp:640-680),
    /// then the laying where he stands (<c>CTFBotStickybombSentrygun</c>: the old set detonated, a full reload, an aim searched for
    /// <see cref="TFDemomanSentryKill.SearchSeconds"/>, each sticky charged on the launcher's own bar and let go, and the
    /// detonation once <see cref="TFDemomanSentryKill.Required"/> are out and all have come to rest). Leftovers are detonated
    /// when the kill ends (OnEnd, OnSuspend).
    /// </summary>
    private sealed partial class DemomanPlay
    {
        private bool _laying, _reloadFirst, _charging, _hasAim, _seenSinceLaying;
        private int _unseenSets;

        // The old set: the stickies out when a laying began, or still out when it ended, by their own ids. They are
        // detonated first, whatever their number (stock's OnStart and OnEnd press the second trigger), and never count
        // toward a laying's own three.
        private readonly List<int> _oldIds = new();
        private long _oldSetDetonations, _sentryDryEnds, _sentrySelfBlastEnds, _sentryIdleEnds, _sentryFedEnds, _sentryUnseenEnds, _sentryPipeEnds;
        private Tick _lastLaunchAt, _layAgainAt;
        private Tick _searchSince;
        private float _aimCharge;
        private AiVector _aimLook, _aimFrom;
        private int _standFor = int.MinValue;
        private AiRandom? _standRng;
        private Tick _standAsked = new(-1_000_000), _standRouteAt;
        private readonly List<int> _standRoute = new();
        private int _standCell = -1, _standGun = -1;

        /// <summary>The stand's draw (stock's <c>RandomInt</c>), a stream of its own so the other draws keep theirs.</summary>
        private AiRandom StandRng => _standRng ??= new AiRandom(D._seed ^ 0x4443_4F52UL);

        // The stands worked out (lane r5sol6): at a corner, or none (he walks at the sentry itself).
        private long _sentryCorners, _sentryNoCorners;
        private AiVector? _standSpot;

        /// <summary>The Demoman keeps out of a sentry's range only while he is killing none: stock's walks to a corner in it.</summary>
        public override bool AvoidsSentries => _sentryId == int.MinValue || StickyKind < 0 || SentryWeapon() != StickyKind;

        private AiVector SentryMiddle => _sentryAt + new AiVector(0f, 0f, TFDemomanSentryKill.MiddleUp);

        /// <summary>
        /// The walk and the laying: laying, he holds where he stands; walking, he begins the kill where an uncharged aim
        /// lands on the sentry as he knows it, seen or remembered, within <see cref="TFDemomanSentryKill.OpportunisticRange"/>
        /// (the opportunistic shot, stock's with no sight asked, tf_bot_destroy_enemy_sentry.cpp:660-664), at
        /// the stand, or with the sentry in sight within <see cref="TFDemomanSentryKill.LineOfFireRange"/>; else he goes to the
        /// stand (the corner, or the sentry itself with none).
        /// </summary>
        private bool GoSentry()
        {
            AiVector self = D._self.Origin;
            if (!_laying && (StickyKind < 0 || SentryWeapon() != StickyKind))
            {
                // The pipes (the Loch's, or the stickies dry): they need the sentry in sight from past its range, so there is
                // no corner and no laying: walk at it, and hold where it is seen past its range (PipeAtSentry fires).
                bool inSight = SentryInSight(out _);
                if (inSight && Flat(self - _sentryAt) > Knowledge.TFKnowledge.SentryRange)
                {
                    D._move = MoveIntent.Hold;
                    D._verdict = "pipes at a sentry";
                }
                else
                {
                    D.GoTo(_sentryAt, MoveSpeed.Run);
                    D._verdict = "to a sentry's stand";
                    _sentryWalks++;
                }

                return true;
            }

            if (!_laying && D._now < _layAgainAt)
            {
                D.GoTo(StandGoal(), MoveSpeed.Run);
                D._verdict = "to a sentry's stand";
                _sentryWalks++;
                return true;
            }

            if (!_laying)
            {
                AiVector spot = Stand();
                bool seen = SentryInSight(out _);
                if (HoldingStickies && D.HeldFacts(out WeaponFacts own) && own.ProjectileSpeed > 0f
                    && D.OwnEye.DistanceTo(SentryMiddle) <= TFDemomanSentryKill.OpportunisticRange && OpportunisticLook()
                    && AimFrom(D.OwnEye, in own, uncharged: true) is { } aim)
                {
                    BeginLaying(aim);
                    _sentryOpportunistic++;
                }
                else if ((self.DistanceTo(spot) < TFDemomanSentryKill.StandArrive && Flat(self - spot) < TFDemomanSentryKill.StandArriveFlat)
                         || (seen && self.DistanceTo(_sentryAt) < TFDemomanSentryKill.LineOfFireRange))
                    BeginLaying(null);
                else
                {
                    D.GoTo(StandGoal(), MoveSpeed.Run);
                    D._verdict = "to a sentry's stand";
                    _sentryWalks++;
                    return true;
                }
            }

            D._move = MoveIntent.Hold;
            D._verdict = "stickies at a sentry";
            if (_standSince.Value < 0)
                _standSince = D._now;
            _standAt = D._now;
            _sentryStands++;
            return true;
        }

        /// <summary>Begins the laying: the old set to be detonated (stock's OnStart), a full reload, the given aim or a search.</summary>
        private void BeginLaying((float Charge, AiVector Look)? aim)
        {
            (_laying, _reloadFirst, _charging, _searchSince, _lastLaunchAt, _seenSinceLaying, _unseenSets) = (true, true, false, D._now, D._now, false, 0);
            MarkOldSet();
            _hasAim = aim is not null;
            if (aim is { } a)
                (_aimCharge, _aimLook, _aimFrom) = (a.Charge, a.Look, D._self.Origin);
        }

        /// <summary>Ends the laying; what it left out is detonated (stock's OnEnd and OnSuspend).</summary>
        private void EndLaying()
        {
            if (_laying)
                MarkOldSet();
            (_laying, _charging, _hasAim, _standFor) = (false, false, false, int.MinValue);
        }

        /// <summary>Takes every sticky out now into the old set.</summary>
        private void MarkOldSet()
        {
            for (int i = 0; i < _outCount; i++)
            {
                if (!_oldIds.Contains(_out[i].Thing))
                    _oldIds.Add(_out[i].Thing);
            }
        }

        private bool IsOld(in DemomanSticky s) => _oldIds.Contains(s.Thing);

        /// <summary>The kill's stand: the corner (<see cref="TFDemomanSentryKill.CornerStand"/>), worked out once a pick; with no sight table or none found, the sentry itself.</summary>
        private AiVector Stand()
        {
            // A return to the walk after a decide away keeps the stand while a way to it stands; else, or with none, it is worked
            // out again from where he stands, as stock's OnResume does (:805-808).
            bool resumed = D._now - _standAsked > DecideSchedule.Period;
            _standAsked = D._now;
            if (_standFor == _sentryId && resumed && (_standSpot is null || !StandRouteAgain()))
                _standFor = int.MinValue;
            if (_standFor != _sentryId)
            {
                (_standFor, _standSpot, _standCell, _standGun) = (_sentryId, null, -1, -1);
                if (D._graph is { } graph && D._memory.World.Sight is { } sight)
                {
                    CellId from = graph.FindCell(D._self.Origin), there = graph.FindCell(_sentryAt);
                    if (from.IsValid && there.IsValid
                        && TFDemomanSentryKill.CornerStand(graph, sight, from.Index, there.Index, _sentryAt, Knowledge.TFKnowledge.SentryRange, out _,
                                                           walkOnly: true, route: _standRoute, draw: StandRng.NextInt) is >= 0 and var c)
                        (_standSpot, _standCell, _standGun, _standRouteAt) = (graph.Cell(c).Centre, c, there.Index, D._now);
                    _sentryCorners += _standSpot is null ? 0 : 1;
                    _sentryNoCorners += _standSpot is null ? 1 : 0;
                }
            }

            return _standSpot ?? _sentryAt;
        }

        /// <summary>
        /// The walk's next goal: with a stand, the search's way to it a leg at a time, worked out again from where he stands every
        /// second (stock walks its safest route, repathed every second, :645-650); with none, the sentry itself.
        /// </summary>
        private AiVector StandGoal()
        {
            AiVector stand = Stand();
            if (_standSpot is null || D._graph is not { } graph)
                return stand;
            if ((D._now - _standRouteAt) * D._tick >= TFDecider.CornerRepathSeconds)
                StandRouteAgain();
            return TFDemomanSentryKill.RouteGoal(graph, _standRoute, D._self.Origin, TFDecider.CornerRouteLead, stand);
        }

        /// <summary>The way to the stand worked out again from where he stands; false (the way kept) when none reaches it.</summary>
        private bool StandRouteAgain()
        {
            _standRouteAt = D._now;
            if (D._graph is not { } graph || D._memory.World.Sight is not { } sight || _standCell < 0 || _standGun < 0)
                return false;
            CellId from = graph.FindCell(D._self.Origin);
            if (!from.IsValid)
                return false;
            var way = new List<int>();
            if (TFDemomanSentryKill.CornerStand(graph, sight, from.Index, _standGun, _sentryAt, Knowledge.TFKnowledge.SentryRange, out _, walkOnly: true,
                                                route: way, target: _standCell) < 0)
                return false;
            _standRoute.Clear();
            _standRoute.AddRange(way);
            return true;
        }

        private Tick _opportunisticAt;

        /// <summary>The opportunistic search is a look every 0.27 s (three decides), not every decide: a search flies hundreds of arcs.</summary>
        private bool OpportunisticLook()
        {
            if (D._now < _opportunisticAt)
                return false;
            _opportunisticAt = D._now + (DecideSchedule.Period * 3);
            return true;
        }

        /// <summary>
        /// The aim from <paramref name="eye"/>: flown through the level's floors and ceilings with stock's yaw spread when the
        /// level's free space is known (<see cref="IJumpAdvisor.Columns"/>, <see cref="TFDemomanSentryKill.AimThrough"/>), else on
        /// the plane of the sentry's middle with the sight table's check (<see cref="TFDemomanSentryKill.Aim"/>, a replay or a fact
        /// with no level).
        /// </summary>
        private (float Charge, AiVector Look)? AimFrom(AiVector eye, in WeaponFacts own, bool uncharged)
            => D.Jumps?.Columns is { } columns
                ? TFDemomanSentryKill.AimThrough(columns, eye, SentryMiddle, in own, Knowledge.TFKnowledge.GrenadeDrag, uncharged)
                : TFDemomanSentryKill.Aim(eye, SentryMiddle, in own, Knowledge.TFKnowledge.GrenadeDrag, uncharged, Traced);

        /// <summary>
        /// Stock's trace from the sentry's middle to the impact (MASK_SOLID_BRUSHONLY, tf_bot_stickybomb_sentrygun.cpp:95-98), on
        /// the map's sight table, which is what a decide may read of the world: the impact's place and the sentry's see each other.
        /// With no table, nothing is known to be in the way.
        /// </summary>
        private bool Traced(AiVector hit)
        {
            if (D._graph is not { } graph || D._memory.World.Sight is not { } sight)
                return true;
            CellId at = graph.FindCell(new AiVector(hit.X, hit.Y, _sentryAt.Z)), there = graph.FindCell(_sentryAt);
            return at.IsValid && there.IsValid && (at.Index == there.Index || sight.Visible(there.Index, at.Index));
        }

        /// <summary>
        /// One decide of the laying, the launcher in hand: the full reload first; with the stickies out waiting for them to
        /// rest; charging, the trigger held until the HUD's charge bar (<see cref="TFDemomanMeters.LauncherCharge"/>) reaches the
        /// aim's charge, then let go; else the aim (searched for, given up after its time), the view settled on it, and the
        /// trigger pressed. The bar, not a clock: the launcher begins a charge only when it may fire.
        /// </summary>
        private void StickyAtSentry()
        {
            if (!D.HeldFacts(out WeaponFacts own) || own.ProjectileSpeed <= 0f)
                return;
            AiVector eye = D.OwnEye;
            var atMiddle = new LookIntent(LookKind.Point, SentryMiddle, ActorId.None, AimPoint.Body, 0f, 0);
            if (_reloadFirst)
            {
                D._look = atMiddle;
                if ((D._self.Flags & SelfFlags.Reloading) != 0 || ReloadHeld())
                    return;
                _reloadFirst = false;
            }

            if (_outCount >= TFDemomanSentryKill.Required || (D._self.Clip <= 0 && D._self.Reserve <= 0))
            {
                D._look = atMiddle;
                D._verdict = "stickies laid at a sentry";
                return;
            }

            if (_charging)
            {
                D._look = new LookIntent(LookKind.Point, _aimLook, ActorId.None, AimPoint.Body, 0f, 0);
                float held = D.Kit?.Meter(TFDemomanMeters.LauncherCharge, 0f) ?? 0f;
                float want = _aimCharge * Kit.StickyChargeSeconds, half = DecideSchedule.Period * D._tick * 0.5f;
                if (held <= 0f || held < want - half)
                {
                    D._action = new ActionIntent(ActionKind.Fire, FireStyle.Spray, 0, 0);
                    D._verdict = "charging a sticky at a sentry";
                    return;
                }

                // Let go: no fire this decide throws it.
                _charging = false;
                D.Shots++;
                _sentryThrows++;
                _lastLaunchAt = D._now;
                return;
            }

            // Moved since the aim was found (the stop after a running decide's aim, a dodge): search again (stock :204-213, 1 u).
            if (_hasAim && D._self.Origin.DistanceTo(_aimFrom) > TFDemomanSentryKill.AimMoveTolerance)
                (_hasAim, _searchSince) = (false, D._now);

            if (!_hasAim)
            {
                if (AimFrom(eye, in own, uncharged: false) is { } aim)
                {
                    (_hasAim, _aimCharge, _aimLook, _aimFrom) = (true, aim.Charge, aim.Look, D._self.Origin);
                    _sentryAims++;
                }
                else
                {
                    D._look = atMiddle;
                    D._verdict = "searching for an aim at a sentry";
                    if ((D._now - _searchSince) * D._tick > TFDemomanSentryKill.SearchSeconds)
                    {
                        _sentryNoAim++;
                        GiveUpSentry();
                    }

                    return;
                }
            }

            D._look = new LookIntent(LookKind.Point, _aimLook, ActorId.None, AimPoint.Body, 0f, 0);
            if (D._self.Clip <= 0 || !LobSettled(_aimLook))
                return;
            D._action = new ActionIntent(ActionKind.Fire, FireStyle.Spray, 0, 0);
            D._verdict = "charging a sticky at a sentry";
            _charging = true;
        }

        /// <summary>
        /// The kill's detonation (stock's, tf_bot_stickybomb_sentrygun.cpp:159-177): laying, once <see cref="TFDemomanSentryKill.Required"/>
        /// are out (or the launcher has none left) and every one is armed and at rest, wherever they lie; and the leftovers of a
        /// kill that began or ended. The sticky to detonate on, or -1.
        /// </summary>
        private int SentryStickyDue()
        {
            // The old set goes first, whatever its size: an armed one of it, else nothing until one is.
            _oldIds.RemoveAll(id => !Out(id));
            if (_oldIds.Count > 0)
                return LeftoverDue();
            if (!OwnSetComplete())
                return -1;
            _sentryDue = true;
            return _outCount - 1;
        }

        /// <summary>Laying, the set is complete: three out (or the launcher dry), every one armed and at rest (stock :159-177).</summary>
        private bool OwnSetComplete()
        {
            if (!_laying || _outCount == 0)
                return false;
            for (int i = 0; i < _outCount; i++)
            {
                if (!_out[i].Resting || !Armed(in _out[i]) || IsOld(in _out[i]))
                    return false;
            }

            return _outCount >= TFDemomanSentryKill.Required || StickyKind < 0 || !HasAmmo(StickyKind);
        }

        /// <summary>Gives the sentry up for its shy time (stock's Done, the kill's parent then gives up too), the laying ended.</summary>
        private void GiveUpSentry()
        {
            if (_sentryId != int.MinValue)
                _sentryGiveUps.Add((_sentryId, D._now + (int)(SentryShySeconds / D._tick)));
            ForgetSentry();
        }

        /// <summary>
        /// The laying's own ends, each decide before the fire (none ends what stock's ends by a hit or the branch): the launcher
        /// dry with nothing of the laying's out (stock's "Out of ammo", :178-181); the pipes now the sentry's weapon (they need the
        /// sentry in sight, and a corner is out of it); nothing launched in <see cref="TFDemomanSentryKill.IdleSeconds"/>; and
        /// <see cref="TFDemomanSentryKill.UnseenSets"/> sets detonated at a sentry not seen on any decide since the laying began.
        /// The sentry destroyed (stock's "Sentry destroyed", :125-128) is <see cref="SentryFedDestroyed"/>'s.
        /// </summary>
        private void LayingEnds(bool sentrySeen)
        {
            if (!_laying)
                return;
            _seenSinceLaying |= sentrySeen;
            bool ownOut = false;
            for (int i = 0; i < _outCount; i++)
                ownOut |= !IsOld(in _out[i]);
            if (StickyKind < 0 || (!HasAmmo(StickyKind) && !ownOut))
            {
                _sentryDryEnds++;
                GiveUpSentry();
            }
            else if (SentryWeapon() != StickyKind)
            {
                _sentryPipeEnds++;
                GiveUpSentry();
            }
            else if ((D._now - _lastLaunchAt) * D._tick > TFDemomanSentryKill.IdleSeconds)
            {
                _sentryIdleEnds++;
                GiveUpSentry();
            }
            else if (!_seenSinceLaying && _unseenSets >= TFDemomanSentryKill.UnseenSets)
            {
                _sentryUnseenEnds++;
                GiveUpSentry();
            }
        }

        /// <summary>
        /// A sentry the kill feed names destroyed (<see cref="AiEventKind.BuildingDestroyed"/>, every client's feed) at or after
        /// he last saw it leaves his memory, and the kill of it ends (stock's "Sentry destroyed", tf_bot_stickybomb_sentrygun.cpp:125-128,
        /// and the destroy-sentry behaviour's lost target, tf_bot_destroy_enemy_sentry.cpp:572-580); what the laying left out is
        /// detonated, as stock's OnEnd. A line older than his last sight of a sentry with that id is another building's.
        /// </summary>
        private void SentryFedDestroyed()
        {
            foreach ((int thing, Tick when) in D._memory.BuildingsFed)
            {
                if (when.Value <= 0)
                    continue;
                foreach (SeenSentry s in D.Sentries)
                {
                    if (s.Id != thing || when < s.Last)
                        continue;
                    D.DemomanForgetSentry(s.Id);
                    if (s.Id == _sentryId)
                    {
                        if (_laying)
                            _sentryFedEnds++;
                        ForgetSentry();
                    }

                    break;
                }
            }
        }

        /// <summary>A set the self-blast guard holds back ends the laying: he cannot detonate it where he stands.</summary>
        private void SelfBlastHoldsTheSet()
        {
            if (OwnSetComplete())
            {
                _sentrySelfBlastEnds++;
                GiveUpSentry();
            }
        }

        private bool Out(int id)
        {
            for (int i = 0; i < _outCount; i++)
            {
                if (_out[i].Thing == id)
                    return true;
            }

            return false;
        }

        /// <summary>The old set (stock's OnStart and OnEnd detonate it): an armed one of it, or -1.</summary>
        private int LeftoverDue()
        {
            for (int i = 0; i < _outCount; i++)
            {
                if (IsOld(in _out[i]) && Armed(in _out[i]))
                {
                    _leftoverDue = true;
                    return i;
                }
            }

            return -1;
        }
    }
}
