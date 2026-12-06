namespace SourceSharp.Ai;

/// <summary>A point on a smoothed path, and how it is reached from the one before.</summary>
public readonly record struct PathCorner(AiVector Point, NavEdgeType Arrive);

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
                              ClearanceClass cls = ClearanceClass.Crouch)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(corridor);
        ArgumentNullException.ThrowIfNull(corners);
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
                (p, q) = OffTheWall(graph, p, q, cls);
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
    public static void Shortcut(NavGraph graph, ClearanceClass cls, NavObstacleState obstacles, List<PathCorner> corners)
    {
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(corners);
        if (corners.Count < 3)
            return;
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
                if (graph.WalkableLine(from.Index, corners[anchor].Point, corners[j].Point, cls, obstacles)
                    && (OnTheLine(corners, anchor, j) || Clear(graph, corners[anchor].Point, corners[j].Point, cls)))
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
    /// the other, the points <see cref="WallMargin"/> to each side are both places for <paramref name="cls"/> (within a step of
    /// the line's height there), or neither is. One and not the other is a wall beside the line, which the funnel's corners
    /// keep off; neither is a strip narrower than the margin each way, where no line keeps it and the plain line is the
    /// walk. The line itself the caller has walked (<see cref="NavGraph.WalkableLine"/>); these points are asked for floor
    /// only, not for a walk between them, which a line along a 16 u grid's corners did not always have.
    /// </summary>
    private static bool Clear(NavGraph graph, AiVector a, AiVector b, ClearanceClass cls)
    {
        var along = new AiVector(b.X - a.X, b.Y - a.Y, 0f);
        float length = along.Length;
        if (length <= 2f * WallMargin)
            return true;
        AiVector dir = along * (1f / length);
        var side = new AiVector(-dir.Y * WallMargin, dir.X * WallMargin, 0f);
        int steps = (int)MathF.Ceiling((length - (2f * WallMargin)) / SideStep);
        for (int s = 0; s <= steps; s++)
        {
            float t = (WallMargin + ((length - (2f * WallMargin)) * s / Math.Max(1, steps))) / length;
            AiVector p = a + ((b - a) * t);
            if (Place(graph, p + side, cls) != Place(graph, p - side, cls))
                return false;
        }

        return true;
    }

    /// <summary>How far apart along a shortcut the margin's side points are asked.</summary>
    private const float SideStep = 8f;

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
