using Xunit;

namespace SourceSharp.Ai.Tests.Nav;

/// <summary>
/// The shortcut's wall margin (<see cref="PathSmoother.WallMargin"/>): the side points' height, a wall the line leaves, and
/// the margin's exact edge (the review of r3s14, round 4: "The wall margin's side points").
/// </summary>
public sealed class PathSmootherMarginTests
{
    /// <summary>A grid of 16 u cells <paramref name="w"/> by <paramref name="h"/> (column x, row y from y 0 up), each a place unless in <paramref name="holes"/>, its floor <paramref name="floor"/>(x), each joined to its four neighbours.</summary>
    internal static (NavGraph Graph, Dictionary<(int, int), CellId> Ids) Grid(int w, int h, Func<int, float> floor, params (int X, int Y)[] holes)
    {
        var b = new NavGraphBuilder();
        var ids = new Dictionary<(int, int), CellId>();
        for (int x = 0; x < w; x++)
        {
            for (int y = 0; y < h; y++)
            {
                if (!holes.Contains((x, y)))
                    ids[(x, y)] = b.AddCell(new NavCell(x * 16f, y * 16f, (x + 1) * 16f, (y + 1) * 16f, floor(x), ClearanceClasses.Stand | ClearanceClasses.Crouch, NavCellFlags.None, 1f));
            }
        }

        foreach (((int x, int y), CellId id) in ids)
        {
            if (ids.TryGetValue((x + 1, y), out CellId e))
                b.AddBoth(id, e, NavEdgeType.Walk);
            if (ids.TryGetValue((x, y + 1), out CellId n))
                b.AddBoth(id, n, NavEdgeType.Walk);
        }

        return (b.Build(), ids);
    }

    /// <summary>Whether the shortcut takes the straight line <paramref name="a"/>..<paramref name="b"/> past a corner set off it at <paramref name="aside"/>.</summary>
    private static bool Taken(NavGraph g, AiVector a, AiVector aside, AiVector b)
    {
        var corners = new List<PathCorner> { new(a, NavEdgeType.Walk), new(aside, NavEdgeType.Walk), new(b, NavEdgeType.Walk) };
        Assert.True(g.WalkableLine(g.FindCell(a + new AiVector(0f, 0f, 1f)).Index, a, b, ClearanceClass.Stand, new NavObstacleState(0)), "the line is walkable");
        PathSmoother.Shortcut(g, ClearanceClass.Stand, new NavObstacleState(0), corners);
        return corners.Count == 2;
    }

    private static float StairFloor(int x) => x < 12 ? 0f : (x - 11) * 8f;

    /// <summary>
    /// A line 6 u from a post on a flat floor is refused, and so is the same line run on up a stair 224 u high beyond the post:
    /// the side points stand on the floor the line walks, not on the straight line between its ends, which by the post was
    /// 34 u over the floor, where neither side read a place and the post passed as a strip.
    /// </summary>
    [Fact]
    public void APostBesideTheFlatIsAWallWhereverTheLineEnds()
    {
        var (g, _) = Grid(40, 8, StairFloor, (6, 3));
        Assert.False(Taken(g, new AiVector(8f, 70f, 0f), new AiVector(160f, 110f, 0f), new AiVector(184f, 70f, 0f)), "the line ending on the flat");
        Assert.False(Taken(g, new AiVector(8f, 70f, 0f), new AiVector(320f, 110f, StairFloor(20)), new AiVector(632f, 70f, StairFloor(39))), "the line ending up the stair");
    }

    /// <summary>The same stair with no post: the line up it is taken, so the refusal above is the post's.</summary>
    [Fact]
    public void TheLineUpTheStairWithNoPostIsTaken()
    {
        var (g, _) = Grid(40, 8, StairFloor);
        Assert.True(Taken(g, new AiVector(8f, 70f, 0f), new AiVector(320f, 110f, StairFloor(20)), new AiVector(632f, 70f, StairFloor(39))));
    }

    /// <summary>
    /// A line leaving a point 8 u off the wall (as an edge cell's centre is), at 10 degrees is taken: its distance from the wall grows from
    /// there, so the samples within the margin are forgiven.
    /// </summary>
    [Fact]
    public void ALineLeavingAWallAtAShallowAngleIsTaken()
    {
        var (g, _) = Grid(30, 10, _ => 0f);
        var a = new AiVector(27f, 8f, 0f);
        AiVector b = a + new AiVector(400f * MathF.Cos(10f * MathF.PI / 180f), 400f * MathF.Sin(10f * MathF.PI / 180f), 0f);
        Assert.True(Taken(g, a, new AiVector(200f, 100f, 0f), b));
        Assert.True(Taken(g, b, new AiVector(200f, 100f, 0f), a), "and coming to it");
    }

    /// <summary>
    /// A line closing on a wall from inside the margin, 11.5 u off it to 2 u over 120 u, is taken: its front end does not leave
    /// the wall, but every sample from there to the back is nearer it than the one before, so the back end forgives them all.
    /// </summary>
    [Fact]
    public void ALineClosingOnAWallFromInsideTheMarginIsTaken()
    {
        var (g, _) = Grid(30, 10, _ => 0f);
        Assert.True(Taken(g, new AiVector(24f, 11.5f, 0f), new AiVector(80f, 100f, 0f), new AiVector(144f, 2f, 0f)));
    }

    /// <summary>
    /// A line from a door's mouth along the wall beside it is taken: at its end the floor goes on through the door, and the jamb
    /// starts beside its first sample and recedes (the ai-world golden took (648 248) (648 56) (700 40) for (648 248) (700 40),
    /// its first sample 0.94 u inside the margin).
    /// </summary>
    [Fact]
    public void ALineFromADoorsMouthAlongItsJambIsTaken()
    {
        // A wall at x 160..176 from y 0 to 160, the door above it (y 160..192); the line leaves the mouth's east side southward.
        var (g, _) = Grid(30, 12, _ => 0f, [.. Enumerable.Range(0, 10).Select(y => (10, y))]);
        Assert.True(Taken(g, new AiVector(184f, 168f, 0f), new AiVector(300f, 100f, 0f), new AiVector(230f, 8f, 0f)));
    }

    /// <summary>
    /// A line whose first sample passes a post 11 u off, the post as near the end, is no door's mouth: the floor beside the end
    /// does not go on twice the margin, so the first sample is not forgiven and the line is refused (the second review of
    /// r5nav: the door rule's room at the end had no fact).
    /// </summary>
    [Fact]
    public void APostBesideTheEndAsNearAsTheFirstSampleIsNoDoorsMouth()
    {
        var (g, _) = Grid(30, 12, _ => 0f, (3, 0));
        Assert.False(Taken(g, new AiVector(50f, 27f, 0f), new AiVector(170f, 120f, 0f), new AiVector(290f, 27f, 0f)));
    }

    /// <summary>
    /// A line across a row and a column within its first 12 u keeps the floor it walks: 5.3 u past a post on the flat and on up
    /// the stair, it is refused (the review of r5nav: the walked cell was lost there, and 666 of 4,708 such lines were taken).
    /// </summary>
    [Fact]
    public void AnAngledLineUpTheStairPastThePostIsRefused()
    {
        var (g, _) = Grid(40, 8, StairFloor, (6, 3));
        Assert.False(Taken(g, new AiVector(5f, 63.5f, 0f), new AiVector(200f, 120f, StairFloor(12)), new AiVector(392f, 88f, StairFloor(24))));
    }

    /// <summary>A line along the wall, as near it at its ends as between them, is not leaving it: 8 u off a wall the whole way, it is refused.</summary>
    [Fact]
    public void ALineAlongAWallInsideTheMarginIsRefused()
    {
        var (g, _) = Grid(30, 10, _ => 0f);
        Assert.False(Taken(g, new AiVector(24f, 8f, 0f), new AiVector(200f, 60f, 0f), new AiVector(424f, 8f, 0f)));
    }

    /// <summary>A line that leaves one wall and then passes a post on the same side mid-way is refused for the post.</summary>
    [Fact]
    public void LeavingAWallForgivesNoPostFurtherOn()
    {
        var a = new AiVector(27f, 8f, 0f);
        AiVector b = a + new AiVector(400f * MathF.Cos(10f * MathF.PI / 180f), 400f * MathF.Sin(10f * MathF.PI / 180f), 0f);
        // The line is at y 42.7 by x 224: a post in the column x 208..224, row y 16..32, has its corner 10.5 u to its right.
        var (open, _) = Grid(30, 10, _ => 0f);
        var (post, _) = Grid(30, 10, _ => 0f, (13, 1));
        Assert.True(Taken(open, a, new AiVector(200f, 140f, 0f), b));
        Assert.False(Taken(post, a, new AiVector(200f, 140f, 0f), b));
    }

    /// <summary>
    /// A line the margin off a wall gets one answer beside a wall on every side, and so does one a unit nearer and one a unit
    /// further (a footprint is half-open: points exactly 12 u out fell in the wall beside a north or east wall only).
    /// </summary>
    [Theory]
    [InlineData(12f, false)]
    [InlineData(11f, false)]
    [InlineData(13f, true)]
    public void TheMarginsEdgeIsTheSameBesideAWallOnEverySide(float off, bool taken)
    {
        // A room of 20 by 20 cells, x and y 0..320; each line runs 240 u along one wall, its ends at 40 and 280.
        var (g, _) = Grid(20, 20, _ => 0f);
        var answers = new Dictionary<string, bool>
        {
            ["south"] = Taken(g, new AiVector(40f, off, 0f), new AiVector(160f, 120f, 0f), new AiVector(280f, off, 0f)),
            ["north"] = Taken(g, new AiVector(40f, 320f - off, 0f), new AiVector(160f, 200f, 0f), new AiVector(280f, 320f - off, 0f)),
            ["west"] = Taken(g, new AiVector(off, 40f, 0f), new AiVector(120f, 160f, 0f), new AiVector(off, 280f, 0f)),
            ["east"] = Taken(g, new AiVector(320f - off, 40f, 0f), new AiVector(200f, 160f, 0f), new AiVector(320f - off, 280f, 0f)),
        };
        Assert.All(answers, p => Assert.True(p.Value == taken, $"{p.Key}: {(p.Value ? "taken" : "refused")}"));
    }

    /// <summary>
    /// Past a one-cell post, at every angle and offset, no line nearer the post's footprint than 10 u is taken: the side
    /// points 4 u apart meet a corner within 2 u of its nearest (8 u apart, one 8.2 u off was taken).
    /// </summary>
    [Fact]
    public void NoLineTakenPastAPostComesWithinTenUnitsOfIt()
    {
        var (g, _) = Grid(40, 40, _ => 0f, (20, 20));
        float nearest = float.MaxValue;
        string worst = "";
        int lines = 0;
        for (int angle = 0; angle < 180; angle += 3)
        {
            float r = angle * MathF.PI / 180f;
            var dir = new AiVector(MathF.Cos(r), MathF.Sin(r), 0f);
            var across = new AiVector(-dir.Y, dir.X, 0f);
            for (float off = 2f; off <= 20f; off += 0.5f)
            {
                // The line through the post's centre (328 328) moved across by off + the post's half-width along across.
                var centre = new AiVector(328f, 328f, 0f);
                float half = 8f * (MathF.Abs(across.X) + MathF.Abs(across.Y));
                AiVector mid = centre + (across * (off + half));
                AiVector a = mid - (dir * 200f), b = mid + (dir * 200f);
                if (!g.WalkableLine(g.FindCell(a + new AiVector(0f, 0f, 1f)).Index, a, b, ClearanceClass.Stand, new NavObstacleState(0)))
                    continue;
                lines++;
                var corners = new List<PathCorner> { new(a, NavEdgeType.Walk), new(mid + (across * 60f), NavEdgeType.Walk), new(b, NavEdgeType.Walk) };
                PathSmoother.Shortcut(g, ClearanceClass.Stand, new NavObstacleState(0), corners);
                if (corners.Count == 2 && Distance(a, b, 320f, 320f, 336f, 336f) < nearest)
                    (nearest, worst) = (Distance(a, b, 320f, 320f, 336f, 336f), $"angle {angle} off {off}");
            }
        }

        Assert.True(lines > 400, $"{lines} lines");
        Assert.True(nearest is >= 10f and <= 14f, $"{nearest} u at {worst}");
    }

    /// <summary>The distance in the ground plane from the line through <paramref name="a"/> and <paramref name="b"/> to the box (x0 y0)..(x1 y1) it does not cross.</summary>
    private static float Distance(AiVector a, AiVector b, float x0, float y0, float x1, float y1)
    {
        var dir = new AiVector(b.X - a.X, b.Y - a.Y, 0f);
        dir *= 1f / dir.Length;
        float best = float.MaxValue;
        foreach ((float x, float y) in new[] { (x0, y0), (x0, y1), (x1, y0), (x1, y1) })
            best = MathF.Min(best, MathF.Abs(((x - a.X) * dir.Y) - ((y - a.Y) * dir.X)));
        return best;
    }
}
