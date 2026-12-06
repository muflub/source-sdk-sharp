namespace SourceSharp.Ai;

/// <summary>A point on a smoothed path, and how it is reached from the one before.</summary>
public readonly record struct PathCorner(AiVector Point, NavEdgeType Arrive);

/// <summary>
/// What a follower's smoothing has already worked out of its graph for one body, kept while the graph and the body's class
/// stay (one per follower: never shared between threads): each portal's ends moved off its walls
/// (<see cref="PathSmoother.Funnel"/>) and each shortcut's wall margin between two corners the bot is not standing on
/// (<see cref="PathSmoother.Shortcut"/>, <see cref="PathSmoother.SquareHops"/>); and each shortcut's margin from where the
/// bot stands to a corner, taken as the same from anywhere in the bot's cell (the second review of r5nav: the shortcut from
/// the bot's own place was the drive's cost left, asked every tick). All read the graph's floor only, never the
/// obstacles, so an answer holds until the graph or the class changes; the corridor is smoothed again every tick from where the bot stands, and these answers
/// were most of what made that dear (the review of r3s14: the margin took dm_lockdown's drive from 91.0 to 135.9 us).
/// Every <see cref="Limit"/> answers of a kind it forgets them all, so a long game holds no more than the corridors near.
/// </summary>
public sealed class PathSmootherMemo(int limit = PathSmootherMemo.DefaultLimit)
{
    /// <summary>A follower's <see cref="Limit"/>.</summary>
    public const int DefaultLimit = 4096;

    private readonly Dictionary<(int, int), (AiVector, AiVector)> _portals = new();
    private readonly Dictionary<(AiVector, AiVector), bool> _clear = new();
    private readonly Dictionary<(int, AiVector), bool> _fromHere = new();
    private NavGraph? _graph;
    private ClearanceClass _cls;

    /// <summary>How many answers of a kind are kept before all of that kind are forgotten.</summary>
    public int Limit { get; } = Math.Max(1, limit);

    /// <summary>How many answers it holds, of every kind.</summary>
    public int Count => _portals.Count + _clear.Count + _fromHere.Count;

    /// <summary>How many questions it was asked, of both kinds, since it was made.</summary>
    public long Asks { get; private set; }

    /// <summary>How many of <see cref="Asks"/> it answered from memory.</summary>
    public long Hits { get; private set; }

    /// <summary>Forgets every answer unless they were for <paramref name="graph"/> and <paramref name="cls"/>.</summary>
    internal void Bind(NavGraph graph, ClearanceClass cls)
    {
        if (ReferenceEquals(graph, _graph) && cls == _cls)
            return;
        _portals.Clear();
        _clear.Clear();
        _fromHere.Clear();
        _graph = graph;
        _cls = cls;
    }

    internal bool TryPortal(int from, int to, out (AiVector, AiVector) ends) => Answered(_portals.TryGetValue((from, to), out ends));

    private bool Answered(bool known)
    {
        Asks++;
        if (known)
            Hits++;
        return known;
    }

    internal void Portal(int from, int to, (AiVector, AiVector) ends)
    {
        if (_portals.Count >= Limit)
            _portals.Clear();
        _portals[(from, to)] = ends;
    }

    internal bool TryClear(AiVector a, AiVector b, out bool clear) => Answered(_clear.TryGetValue((a, b), out clear));

    internal void Clear(AiVector a, AiVector b, bool clear)
    {
        if (_clear.Count >= Limit)
            _clear.Clear();
        _clear[(a, b)] = clear;
    }

    /// <summary>The margin from a place in <paramref name="cell"/> to <paramref name="b"/>, as first asked from anywhere in that cell.</summary>
    internal bool TryFromHere(CellId cell, AiVector b, out bool clear) => Answered(_fromHere.TryGetValue((cell.Index, b), out clear));

    internal void FromHere(CellId cell, AiVector b, bool clear)
    {
        if (_fromHere.Count >= Limit)
            _fromHere.Clear();
        _fromHere[(cell.Index, b)] = clear;
    }
}

/// <summary>
/// Turns a cell corridor into the corners a body walks (plan_hl2mp_ai §2.3,
/// §3.4.3): the funnel ("string pulling") over the portals between adjacent
/// cells, so a path is the taut line through the corridor and never a grid
/// zigzag; and a Catmull-Rom pass that samples it at an even spacing, so a
/// turn is a curve. An edge that is not a walk across a shared side (a jump,
/// a drop, a ladder, cells that do not touch) is a forced corner: the funnel
/// ends at its take-off and starts again at its landing.
/// </summary>
public static class PathSmoother
{
    private const float Touch = 0.01f;

    /// <summary>
    /// The corners from <paramref name="start"/> to <paramref name="end"/> along <paramref name="corridor"/>, for a body of
    /// <paramref name="cls"/>: a cell that does not admit it is no place beyond a portal's end (a wide hull's floor edge has
    /// cells beyond it that admit only smaller bodies). Crouch, the default, takes every place.
    /// </summary>
    public static void Funnel(NavGraph graph, IReadOnlyList<CellId> corridor, AiVector start, AiVector end, List<PathCorner> corners,
                              ClearanceClass cls = ClearanceClass.Crouch, PathSmootherMemo? memo = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(corridor);
        ArgumentNullException.ThrowIfNull(corners);
        memo?.Bind(graph, cls);
        corners.Clear();
        corners.Add(new PathCorner(start, NavEdgeType.Walk));
        if (corridor.Count == 0)
            return;

        var portals = new List<(AiVector Left, AiVector Right)> { (start, start) };
        for (int i = 0; i + 1 < corridor.Count; i++)
        {
            NavCell a = graph.Cell(corridor[i]), b = graph.Cell(corridor[i + 1]);
            graph.TryEdge(corridor[i].Index, corridor[i + 1].Index, out NavEdge edge);
            if ((edge.Type is NavEdgeType.Walk or NavEdgeType.Door) && SharedSide(a, b, out AiVector p, out AiVector q))
            {
                if (memo is null)
                    (p, q) = OffTheWall(graph, p, q, cls);
                else if (memo.TryPortal(corridor[i].Index, corridor[i + 1].Index, out (AiVector, AiVector) known))
                    (p, q) = known;
                else
                {
                    (p, q) = OffTheWall(graph, p, q, cls);
                    memo.Portal(corridor[i].Index, corridor[i + 1].Index, (p, q));
                }

                portals.Add(Orient(a.Centre, b.Centre, p, q));
                continue;
            }

            // A forced corner: walk the funnel to the take-off, then the link.
            AiVector takeOff = a.Centre, landing = b.Centre;
            portals.Add((takeOff, takeOff));
            Pull(portals, corners);
            corners.Add(new PathCorner(landing, edge.Type));
            portals.Clear();
            portals.Add((landing, landing));
        }

        portals.Add((end, end));
        Pull(portals, corners);
    }

    /// <summary>
    /// Drops every walked corner the body can cut: from each kept corner, the
    /// next kept one is the furthest whose straight line is walkable
    /// (<see cref="NavGraph.WalkableLine"/>) and passes no forced corner (a
    /// jump, drop, ladder or link is kept). The funnel is taut only inside the
    /// cell corridor; on a grid that corridor is one of many equally cheap
    /// staircases, and this is what makes a path across open ground straight.
    /// </summary>
    public static void Shortcut(NavGraph graph, ClearanceClass cls, NavObstacleState obstacles, List<PathCorner> corners, PathSmootherMemo? memo = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(corners);
        if (corners.Count < 3)
            return;
        memo?.Bind(graph, cls);
        var kept = new List<PathCorner> { corners[0] };
        int anchor = 0;
        while (anchor < corners.Count - 1)
        {
            int best = anchor + 1;
            CellId from = graph.FindCell(corners[anchor].Point + new AiVector(0, 0, 1f));
            // The walked corners in reach (a forced corner ends them), then the furthest of them the body walks to straight,
            // tried furthest first: the first that holds is the answer, and the dearer margin test runs only on a walk.
            int last = anchor + 1;
            while (from.IsValid && last + 1 < corners.Count && corners[last].Arrive == NavEdgeType.Walk && corners[last + 1].Arrive == NavEdgeType.Walk)
                last++;
            for (int j = last; j >= anchor + 2; j--)
            {
                // Corners already on the line go whatever the margin says: the body walks that line either way.
                // The margin is remembered while the graph holds: from the first corner (where the bot stands), as asked from
                // anywhere in its cell.
                if (graph.WalkableLine(from.Index, corners[anchor].Point, corners[j].Point, cls, obstacles)
                    && (OnTheLine(corners, anchor, j)
                        || (anchor == 0 ? ClearFromHere(graph, from, corners[0].Point, corners[j].Point, cls, memo) : Clear(graph, corners[anchor].Point, corners[j].Point, cls, memo))))
                {
                    best = j;
                    break;
                }
            }

            kept.Add(corners[best]);
            anchor = best;
        }

        corners.Clear();
        corners.AddRange(kept);
    }

    /// <summary>How far before a forced hop's take-off the path comes onto the hop's own line (Descent's horde squares a door so: <c>HordePaths.DoorApproach</c>).</summary>
    public const float HopApproach = 48f;

    /// <summary>
    /// Brings the path onto each forced door hop's own line before its take-off: a corner on that line, up to
    /// <see cref="HopApproach"/> short of the take-off. The hop's two cells do not touch (a door's two-column hop), so the
    /// body crosses the gap the way it faces; arriving on a long shortcut with a drift across the hop it met the door's
    /// jamb (ctf_2fort's red up door, 24 u off the hop's line: 20 of 52 approaches from north of the line stopped 2 u
    /// south of it, at main). The corner before the new one is the last walked corner at least
    /// <see cref="HopApproachLeast"/> behind the take-off along the line; the funnel's corners nearer than that (beside a
    /// jamb the portal ends round the take-off) go, as the new corner is walked past them. It is half the way back when
    /// that corner is nearer than twice the approach. Nothing changes when that corner is already on the line, when there
    /// is none, when a straight walk from it to the new corner and on to the take-off does not hold
    /// (<see cref="NavGraph.WalkableLine"/>), or when the leg to the new corner does not keep the wall margin as a shortcut must.
    /// </summary>
    public static void SquareHops(NavGraph graph, ClearanceClass cls, NavObstacleState obstacles, List<PathCorner> corners, PathSmootherMemo? memo = null)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(corners);
        memo?.Bind(graph, cls);
        for (int i = corners.Count - 2; i >= 1; i--)
        {
            if (corners[i + 1].Arrive != NavEdgeType.Door || corners[i].Arrive != NavEdgeType.Walk)
                continue;
            AiVector takeOff = corners[i].Point, landing = corners[i + 1].Point;
            var line = new AiVector(landing.X - takeOff.X, landing.Y - takeOff.Y, 0f);
            float length = line.Length;
            if (length < Touch)
                continue;
            AiVector dir = line * (1f / length);
            float Behind(AiVector p) => ((takeOff.X - p.X) * dir.X) + ((takeOff.Y - p.Y) * dir.Y);

            // The corner the approach leg starts from: back over the walked corners near the take-off.
            int k = i - 1;
            while (k >= 1 && corners[k].Arrive == NavEdgeType.Walk && Behind(corners[k].Point) < HopApproachLeast)
                k--;
            AiVector before = corners[k].Point;
            float behind = Behind(before);
            float off = MathF.Abs(((before.X - takeOff.X) * dir.Y) - ((before.Y - takeOff.Y) * dir.X));
            if (off <= 1f || behind < HopApproachLeast)
                continue;
            AiVector approach = takeOff - (dir * MathF.Min(HopApproach, behind * 0.5f));
            CellId at = graph.FindCell(approach + new AiVector(0f, 0f, StepReach));
            CellId from = graph.FindCell(before + new AiVector(0f, 0f, 1f));
            if (!at.IsValid || !from.IsValid)
                continue;
            approach = approach with { Z = graph.Cell(at).FloorZ };
            // Walked the way the body goes, and the new leg keeps the wall margin as a shortcut does: the corners it drops
            // were the funnel's, kept off a wall or a post beside it (the review of r5nav: 246 of 1,440 squared paths
            // passed under 10 u from a post, one 0.5 u).
            // The new corner itself is no nearer a wall on one side than the margin (a post beside the hop's line), as the
            // leg's ends are forgiven by the margin's test.
            if (!graph.WalkableLine(from.Index, before, approach, cls, obstacles) || !graph.WalkableLine(at.Index, approach, takeOff, cls, obstacles)
                || !Clear(graph, before, approach, cls, k == 0 ? null : memo) || Beside(graph, approach, new AiVector(-dir.Y, dir.X, 0f), cls) != 0)
                continue;
            corners.RemoveRange(k + 1, i - k - 1);
            corners.Insert(k + 1, new PathCorner(approach, NavEdgeType.Walk));
            i = k + 1;
        }
    }

    /// <summary>How far behind a forced hop's take-off along its line the corner before must be for the path to be squared: a cell.</summary>
    private const float HopApproachLeast = 16f;

    /// <summary>
    /// <paramref name="corners"/> resampled along a centripetal-free (uniform)
    /// Catmull-Rom spline through them, a point every <paramref name="spacing"/>
    /// units; each sample keeps the arrival type of the corner it leads to.
    /// </summary>
    public static void CatmullRom(IReadOnlyList<PathCorner> corners, float spacing, List<PathCorner> samples)
    {
        ArgumentNullException.ThrowIfNull(corners);
        ArgumentNullException.ThrowIfNull(samples);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(spacing);
        samples.Clear();
        if (corners.Count == 0)
            return;
        samples.Add(corners[0]);
        for (int i = 0; i + 1 < corners.Count; i++)
        {
            AiVector p0 = corners[Math.Max(i - 1, 0)].Point, p1 = corners[i].Point, p2 = corners[i + 1].Point;
            AiVector p3 = corners[Math.Min(i + 2, corners.Count - 1)].Point;
            int steps = Math.Max(1, (int)MathF.Ceiling(p1.DistanceTo(p2) / spacing));
            for (int s = 1; s <= steps; s++)
            {
                float t = (float)s / steps;
                samples.Add(new PathCorner(s == steps ? p2 : Spline(p0, p1, p2, p3, t), corners[i + 1].Arrive));
            }
        }
    }

    private static AiVector Spline(AiVector p0, AiVector p1, AiVector p2, AiVector p3, float t)
    {
        float t2 = t * t, t3 = t2 * t;
        return (p1 * 2f + (p2 - p0) * t + (p0 * 2f - p1 * 5f + p2 * 4f - p3) * t2 + (p1 * 3f - p0 - p2 * 3f + p3) * t3) * 0.5f;
    }

    /// <summary>
    /// How far a path keeps off the end of a portal that a wall closes (no place beyond it): a cell holds a body at its
    /// centre, so the wall beyond an edge cell may stand only a half hull from that centre, half a voxel past the cell's
    /// side; a line along the side caught a body on it, and one along the centre caught a body a unit off (r3s14, live on
    /// ctf_2fort: the spawn exits' jambs, the block by the red bridge end, the clip in blue's upper hall, each 24 u from
    /// the line). An end a wall closes moves in by this. When the portal's other end is open the whole margin is kept: on
    /// the derivation's 16 u cells the line runs 12 u off the cells' side, 4 u past the edge cells' centres, away from the
    /// wall. When a wall closes both ends (a strip one cell wide) each end stops at the portal's middle: on 16 u cells the
    /// line runs on the strip's centre line, 8 u off each side, and keeps no more than the cells do.
    /// </summary>
    public const float WallMargin = 12f;

    /// <summary>The portal <paramref name="p"/>..<paramref name="q"/> with each end a wall closes moved in by <see cref="WallMargin"/> (at most to its middle).</summary>
    private static (AiVector, AiVector) OffTheWall(NavGraph graph, AiVector p, AiVector q, ClearanceClass cls)
    {
        var along = new AiVector(q.X - p.X, q.Y - p.Y, 0f);
        float length = along.Length;
        if (length < Touch)
            return (p, q);
        AiVector dir = along * (1f / length);
        var across = new AiVector(-dir.Y, dir.X, 0f);
        bool atP = Walled(graph, p - dir, across, cls), atQ = Walled(graph, q + dir, across, cls);
        // Walled at one end only, the end moves the whole margin (on a 16 u portal, 4 u short of the open end); at both, each
        // stops at the middle.
        float room = atP && atQ ? MathF.Min(WallMargin, length * 0.5f) : MathF.Min(WallMargin, length - Touch);
        return (atP ? p + (dir * room) : p, atQ ? q - (dir * room) : q);
    }

    /// <summary>
    /// Whether a wall closes a portal's end at <paramref name="beyond"/>, just past it: either of the two cells beside the
    /// end there (a unit to each side of the portal's line, <paramref name="across"/>) is no place. A point on the line
    /// itself belongs to one of them only (a cell's footprint is half-open), so a wall's corner counted on one side of a
    /// corner and not the other (the review of r3s14: three corner orientations of four went uninset).
    /// </summary>
    private static bool Walled(NavGraph graph, AiVector beyond, AiVector across, ClearanceClass cls)
        => NoPlace(graph, beyond + across, cls) || NoPlace(graph, beyond - across, cls);

    /// <summary>Whether no place holds <paramref name="at"/> within a step of its floor: a wall, a drop or a ledge beyond.</summary>
    private static bool NoPlace(NavGraph graph, AiVector at, ClearanceClass cls)
    {
        CellId c = graph.FindCell(at + new AiVector(0f, 0f, StepReach));
        return !c.IsValid || at.Z - graph.Cell(c).FloorZ > 2f * StepReach || !graph.Cell(c).Admits(cls);
    }

    /// <summary>Half a step: how far above a portal's floor a place beyond it is looked for, and twice it how far below.</summary>
    private const float StepReach = 9f;

    /// <summary>
    /// Whether a body walking the line <paramref name="a"/>..<paramref name="b"/> keeps <see cref="WallMargin"/> off a wall
    /// between its ends: every <see cref="SideStep"/> along it, from <see cref="WallMargin"/> past one end to as far short of
    /// the other, the points a hair past <see cref="WallMargin"/> to each side are both places for <paramref name="cls"/> (within
    /// a step of the floor the line walks there), or neither is. One and not the other is a wall beside the line, which the
    /// funnel's corners keep off; neither is a strip narrower than the margin each way, where no line keeps it and the plain
    /// line is the walk. A wall the line is leaving is forgiven: from each end, the samples beside a wall on one side whose
    /// distance from it grows (a line leaving an edge cell's centre at a shallow angle, or coming to one). The line
    /// itself the caller has walked (<see cref="NavGraph.WalkableLine"/>); these points are asked for floor only, not for a walk
    /// between them, which a line along a 16 u grid's corners did not always have. The review of r3s14 (round 4) found the
    /// three things this does: the points took their height from the straight line between the ends, which over a flat and
    /// then a stair is off the floor, so a post beside the flat read as a strip; a line leaving a wall at under about 14
    /// degrees failed its first sample; and points exactly 12 u out, 8 u apart, passed a line exactly 12 u off a south or west
    /// wall and failed it beside a north or east one (a footprint is half-open), and let a post's corner slip between them.
    /// </summary>
    private static bool ClearFromHere(NavGraph graph, CellId here, AiVector a, AiVector b, ClearanceClass cls, PathSmootherMemo? memo)
    {
        if (memo is null || !here.IsValid)
            return Clear(graph, a, b, cls);
        if (memo.TryFromHere(here, b, out bool known))
            return known;
        bool clear = Clear(graph, a, b, cls);
        memo.FromHere(here, b, clear);
        return clear;
    }

    private static bool Clear(NavGraph graph, AiVector a, AiVector b, ClearanceClass cls, PathSmootherMemo? memo)
    {
        if (memo is null)
            return Clear(graph, a, b, cls);
        if (memo.TryClear(a, b, out bool known))
            return known;
        bool clear = Clear(graph, a, b, cls);
        memo.Clear(a, b, clear);
        return clear;
    }

    private static bool Clear(NavGraph graph, AiVector a, AiVector b, ClearanceClass cls)
    {
        var along = new AiVector(b.X - a.X, b.Y - a.Y, 0f);
        float length = along.Length;
        if (length <= 2f * WallMargin)
            return true;
        AiVector dir = along * (1f / length);
        var left = new AiVector(-dir.Y, dir.X, 0f);
        int steps = (int)MathF.Ceiling((length - (2f * WallMargin)) / SideStep);
        int count = steps + 1;
        Span<sbyte> wall = count <= 256 ? stackalloc sbyte[count] : new sbyte[count];
        Span<AiVector> at = count <= 256 ? stackalloc AiVector[count] : new AiVector[count];
        var line = new MarginLine(graph, cls, a, b, length, dir, left, steps, wall, at);

        // Forgiven from the front while the wall stays on one side and the line does not come nearer it, read from the front
        // only as far as the answer needs (most lines asked are refused).
        int first = Leaving(graph, cls, a, ref line, left, forward: true);
        sbyte side = first + 1 < count ? line.Side(first) : (sbyte)0;
        if (side != 0)
        {
            // A wall the front does not forgive refuses the line unless the run the back forgives reaches it: every sample from
            // it to the back a wall on one side, each nearer the wall than the one before. The sample after it settles a line
            // along a wall without reading the rest.
            AiVector towards = left * side;
            if (line.Side(first + 1) != side
                || Room(graph, cls, line.At(first), towards, Probe) < Room(graph, cls, line.At(first + 1), towards, Probe) + RoomGrowth)
                return false;
        }

        // Past the front's run: the first wall, after which every sample to the back must be a wall on that one side, the only
        // run the back end can forgive.
        int next = first;
        while (next < count && line.Side(next) == 0)
            next++;
        if (next == count)
            return true;
        sbyte back = line.Side(next);
        for (int s = next; s < count; s++)
        {
            if (line.Side(s) != back)
                return false;
        }

        int last = Leaving(graph, cls, b, ref line, left, forward: false);
        for (int s = first; s <= last; s++)
        {
            if (line.Side(s) != 0)
                return false;
        }

        return true;
    }

    /// <summary>
    /// A shortcut's margin samples (<see cref="Clear"/>), read from the front only as far as asked: each sample's point on the
    /// floor the line walks there, its wall side (0 none, +1 left, -1 right), and the sliver rule, which settles a sample from
    /// the one before (as settled) and the one after.
    /// </summary>
    private ref struct MarginLine
    {
        private readonly NavGraph _graph;
        private readonly ClearanceClass _cls;
        private readonly AiVector _a, _b, _dir, _left;
        private readonly float _length;
        private readonly int _steps;
        private readonly Span<sbyte> _wall;
        private readonly Span<AiVector> _at;
        private CellId _walked;
        private int _read, _settled;

        public MarginLine(NavGraph graph, ClearanceClass cls, AiVector a, AiVector b, float length, AiVector dir, AiVector left, int steps, Span<sbyte> wall, Span<AiVector> at)
        {
            (_graph, _cls, _a, _b, _length, _dir, _left, _steps) = (graph, cls, a, b, length, dir, left, steps);
            _wall = wall;
            _at = at;
            _walked = graph.FindCell(a + new AiVector(0f, 0f, 1f));
        }

        public readonly int Count => _wall.Length;

        /// <summary>Sample <paramref name="s"/>'s point, on the floor the line walks there.</summary>
        public AiVector At(int s)
        {
            Read(s);
            return _at[s];
        }

        /// <summary>Sample <paramref name="s"/>'s wall side once the sliver rule has settled it.</summary>
        public sbyte Side(int s)
        {
            Read(s + 1);
            int count = _wall.Length;
            for (; _settled <= s; _settled++)
            {
                // A wall met by one sample, and by neither point half a step either side of it, is a corner's sliver the side
                // points cross at a strip's mouth (a line into a strip narrower than the margin passes within it of the mouth's
                // corners). A corner 2 u or more inside the margin is met over 4 u of the line or more, so one of those points
                // meets it too.
                int k = _settled;
                sbyte w = _wall[k];
                if (w != 0 && (k == 0 || _wall[k - 1] != w) && (k == count - 1 || _wall[k + 1] != w)
                    && Beside(_graph, _at[k] - (_dir * (SideStep * 0.5f)), _left, _cls) != w && Beside(_graph, _at[k] + (_dir * (SideStep * 0.5f)), _left, _cls) != w)
                    _wall[k] = 0;
            }

            return _wall[s];
        }

        private void Read(int upTo)
        {
            for (; _read <= upTo && _read < _wall.Length; _read++)
            {
                float t = (WallMargin + ((_length - (2f * WallMargin)) * _read / Math.Max(1, _steps))) / _length;
                AiVector p = _a + ((_b - _a) * t);
                _walked = Walked(_graph, _walked, p.X, p.Y);
                if (_walked.IsValid)
                    p = p with { Z = _graph.Cell(_walked).FloorZ };
                _at[_read] = p;
                _wall[_read] = Beside(_graph, p, _left, _cls);
            }
        }
    }

    /// <summary>Which side of the line through <paramref name="p"/> a wall is on within the margin: +1 the left (<paramref name="left"/>), -1 the right, 0 neither or both.</summary>
    private static sbyte Beside(NavGraph graph, AiVector p, AiVector left, ClearanceClass cls)
    {
        bool l = Place(graph, p + (left * Probe), cls), r = Place(graph, p - (left * Probe), cls);
        return (sbyte)(l == r ? 0 : l ? -1 : 1);
    }

    /// <summary>
    /// The first sample from one end (the last, going back from <paramref name="end"/> when not <paramref name="forward"/>) that
    /// is not part of a run leaving a wall: samples with the wall on the same side as the first, each further from the wall
    /// than the one before, starting from the end itself.
    /// </summary>
    private static int Leaving(NavGraph graph, ClearanceClass cls, AiVector end, ref MarginLine line, AiVector left, bool forward)
    {
        int n = line.Count, step = forward ? 1 : -1, s = forward ? 0 : n - 1;
        sbyte side = line.Side(s);
        if (side == 0)
            return s;
        end = end with { Z = line.At(s).Z };
        AiVector towards = left * side;
        // A wall that starts beside the first sample, the floor going on beside the end itself twice the margin (a door's
        // mouth: the jamb begins a little along), and no more than half a step inside the margin there, is left when the
        // samples after the first recede from it or clear it (the ai-world golden's door hop landing: its jamb 11.07 u from
        // the first sample). A funnel's corner, the margin off a wall, has no more than the margin beside it, and a line cut
        // round an L's inner corner meets it far inside the margin (2 u).
        float first = Room(graph, cls, line.At(s), towards, Probe);
        if (!(first >= WallMargin - (SideStep * 0.5f) && Room(graph, cls, end, towards, 2f * WallMargin) >= 2f * WallMargin)
            && first < Room(graph, cls, end, towards, Probe) + RoomGrowth)
            return s;
        float before = first;
        s += step;

        for (; s >= 0 && s < n && line.Side(s) == side; s += step)
        {
            float room = Room(graph, cls, line.At(s), towards, Probe);
            if (room < before + RoomGrowth)
                break;
            before = room;
        }

        return s;
    }

    /// <summary>
    /// How much further from the wall each sample of a run leaving it must be than the one before: a line along a wall, its
    /// ends as near it as the rest, is not leaving it. The search resolves a quarter unit; a line leaving at 2 degrees
    /// gains 0.14 u a sample.
    /// </summary>
    private const float RoomGrowth = 0.1f;

    /// <summary>
    /// How far from <paramref name="p"/> the floor goes on towards <paramref name="towards"/> before the first no place, up to
    /// <paramref name="most"/>, to a quarter unit: walked out from <paramref name="p"/> (by <see cref="RoomStride"/>, then back
    /// over the last stride by <see cref="RoomStep"/>), as floor seen past a wall's corner (the other arm of an L) is not room
    /// beside the line.
    /// </summary>
    private static float Room(NavGraph graph, ClearanceClass cls, AiVector p, AiVector towards, float most)
    {
        // Out by RoomStride to the first no place, then back over that stride by RoomStep (a no place narrower than the
        // stride along the way out is stepped over).
        float floor = 0f;
        while (floor + RoomStride <= most && Place(graph, p + (towards * (floor + RoomStride)), cls))
            floor += RoomStride;
        float top = MathF.Min(floor + RoomStride, most);
        for (float d = floor + RoomStep; d <= top; d += RoomStep)
        {
            if (!Place(graph, p + (towards * d), cls))
                return d - RoomStep;
        }

        return most;
    }

    /// <summary>The stride <see cref="Room"/> walks out by before it steps back.</summary>
    private const float RoomStride = 2f;

    /// <summary>The step <see cref="Room"/> walks out by.</summary>
    private const float RoomStep = 0.25f;

    /// <summary>The cell the line walks at (<paramref name="x"/>, <paramref name="y"/>): <paramref name="from"/> if it holds it, else a neighbour across a walk or a door that does, else the cell there within a step of <paramref name="from"/>'s floor, else none.</summary>
    private static CellId Walked(NavGraph graph, CellId from, float x, float y)
    {
        if (!from.IsValid)
            return from;
        if (Holds(graph.Cell(from), x, y))
            return from;
        foreach (NavEdge e in graph.EdgesFrom(from.Index))
        {
            if ((e.Type is NavEdgeType.Walk or NavEdgeType.Door) && Holds(graph.Cell(e.To), x, y))
                return new CellId(e.To);
        }

        // Across a corner between two samples (the first is 12 u on, the rest 4 u apart): the cell under the point on the
        // floor walked last, within a step of it (the review of r5nav: one line in seven up a stair lost the walked floor here).
        float floor = graph.Cell(from).FloorZ;
        CellId near = graph.FindCell(new AiVector(x, y, floor + StepReach));
        return near.IsValid && MathF.Abs(graph.Cell(near).FloorZ - floor) <= 2f * StepReach ? near : CellId.None;
    }

    private static bool Holds(in NavCell c, float x, float y) => x >= c.MinX && x < c.MaxX && y >= c.MinY && y < c.MaxY;

    /// <summary>
    /// How far to each side of a shortcut its margin's points are asked: a hair past the margin, so a point never falls on a
    /// footprint's side, which belongs to one cell of the two (a line exactly the margin off a wall is refused beside a wall
    /// on any side, as one a hair nearer is; the funnel's own corners on such a line are kept as being on it).
    /// </summary>
    private const float Probe = WallMargin + 0.01f;

    /// <summary>How far apart along a shortcut the margin's side points are asked: a post's corner is met within 2 u of its nearest.</summary>
    private const float SideStep = 4f;

    private static bool Place(NavGraph graph, AiVector at, ClearanceClass cls)
        => PlaceNear(graph, at) is { IsValid: true } c && graph.Cell(c).Admits(cls);

    /// <summary>Whether every corner of <paramref name="corners"/> strictly between <paramref name="from"/> and <paramref name="to"/> lies on the line between those two, within a unit.</summary>
    private static bool OnTheLine(List<PathCorner> corners, int from, int to)
    {
        AiVector a = corners[from].Point, b = corners[to].Point;
        float dx = b.X - a.X, dy = b.Y - a.Y, length = MathF.Sqrt((dx * dx) + (dy * dy));
        if (length < Touch)
            return false;
        for (int k = from + 1; k < to; k++)
        {
            AiVector p = corners[k].Point;
            if (MathF.Abs((((p.X - a.X) * dy) - ((p.Y - a.Y) * dx)) / length) > 1f)
                return false;
        }

        return true;
    }

    /// <summary>
    /// The place holding <paramref name="at"/> whose floor is within a step of its height, up or down: a side line starts
    /// a little along the way, where a stair or a ramp has already risen or fallen (the review of r3s14: with only a floor
    /// below found, no shortcut was taken going uphill).
    /// </summary>
    private static CellId PlaceNear(NavGraph graph, AiVector at)
    {
        CellId c = graph.FindCell(at + new AiVector(0f, 0f, 2f * StepReach));
        return c.IsValid && at.Z - graph.Cell(c).FloorZ <= 2f * StepReach ? c : CellId.None;
    }

    /// <summary>The side two touching footprints share, at the higher floor, if they share one.</summary>
    private static bool SharedSide(in NavCell a, in NavCell b, out AiVector p, out AiVector q)
    {
        float z = MathF.Max(a.FloorZ, b.FloorZ);
        float lo, hi;
        if (MathF.Abs(a.MaxX - b.MinX) < Touch || MathF.Abs(b.MaxX - a.MinX) < Touch)
        {
            float x = MathF.Abs(a.MaxX - b.MinX) < Touch ? a.MaxX : a.MinX;
            lo = MathF.Max(a.MinY, b.MinY);
            hi = MathF.Min(a.MaxY, b.MaxY);
            p = new AiVector(x, lo, z);
            q = new AiVector(x, hi, z);
            return hi - lo > Touch;
        }

        if (MathF.Abs(a.MaxY - b.MinY) < Touch || MathF.Abs(b.MaxY - a.MinY) < Touch)
        {
            float y = MathF.Abs(a.MaxY - b.MinY) < Touch ? a.MaxY : a.MinY;
            lo = MathF.Max(a.MinX, b.MinX);
            hi = MathF.Min(a.MaxX, b.MaxX);
            p = new AiVector(lo, y, z);
            q = new AiVector(hi, y, z);
            return hi - lo > Touch;
        }

        p = q = default;
        return false;
    }

    /// <summary>Twice the signed area of the triangle a, b, c in the ground plane (positive: c is left of a→b).</summary>
    private static float Area2(AiVector a, AiVector b, AiVector c) => (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);

    /// <summary>
    /// The portal's ends as (left, right) for travel from <paramref name="from"/> to <paramref name="to"/>: the one further
    /// left of that line is left. Ordered against each other, not by which side of the cells' centre line one end lies:
    /// an end moved the whole margin across a 16 u portal lies past that line with the other, and was named the wrong way
    /// round beside a wall on the -x or -y side, so the funnel zigzagged a corner a cell (the review of r3s14, round 4).
    /// </summary>
    private static (AiVector, AiVector) Orient(AiVector from, AiVector to, AiVector p, AiVector q)
        => Area2(from, to, p) > Area2(from, to, q) ? (p, q) : (q, p);

    private static bool Same(AiVector a, AiVector b) => MathF.Abs(a.X - b.X) < Touch && MathF.Abs(a.Y - b.Y) < Touch;

    /// <summary>The simple stupid funnel over <paramref name="portals"/>, whose first and last are points; appends all but the first.</summary>
    private static void Pull(List<(AiVector Left, AiVector Right)> portals, List<PathCorner> corners)
    {
        AiVector apex = portals[0].Left, left = portals[0].Left, right = portals[0].Right;
        int apexIndex = 0, leftIndex = 0, rightIndex = 0;
        for (int i = 1; i < portals.Count; i++)
        {
            (AiVector pl, AiVector pr) = portals[i];

            // Tighten the right side.
            if (Area2(apex, right, pr) >= 0f)
            {
                if (Same(apex, right) || Area2(apex, left, pr) < 0f)
                {
                    right = pr;
                    rightIndex = i;
                }
                else
                {
                    Emit(corners, left);
                    apex = left;
                    apexIndex = leftIndex;
                    right = left = apex;
                    rightIndex = leftIndex = apexIndex;
                    i = apexIndex;
                    continue;
                }
            }

            // Tighten the left side.
            if (Area2(apex, left, pl) <= 0f)
            {
                if (Same(apex, left) || Area2(apex, right, pl) > 0f)
                {
                    left = pl;
                    leftIndex = i;
                }
                else
                {
                    Emit(corners, right);
                    apex = right;
                    apexIndex = rightIndex;
                    right = left = apex;
                    rightIndex = leftIndex = apexIndex;
                    i = apexIndex;
                }
            }
        }

        Emit(corners, portals[^1].Left);
    }

    private static void Emit(List<PathCorner> corners, AiVector p)
    {
        if (corners.Count == 0 || !Same(corners[^1].Point, p) || MathF.Abs(corners[^1].Point.Z - p.Z) > Touch)
            corners.Add(new PathCorner(p, NavEdgeType.Walk));
    }
}
