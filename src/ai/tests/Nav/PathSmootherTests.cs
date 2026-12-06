using Xunit;

namespace SourceSharp.Ai.Tests.Nav;

/// <summary>Paths are taut and smooth, never a grid zigzag (plan_hl2mp_ai §3.4.3).</summary>
public class PathSmootherTests
{
    // A corridor three cells wide and twelve long.
    private static readonly string[] Corridor = ["............", "............", "............"];

    private static (NavGraph, List<CellId>) Corridor4Connected(int[,] ids, NavGraph g, CellId from, CellId to)
    {
        var path = new List<CellId>();
        new NavPathfinder().Find(g, from, to, ClearanceClass.Stand, new NavObstacleState(0), path, 100_000, out _);
        return (g, path);
    }

    private static List<PathCorner> Smoothed(NavGraph g, List<CellId> corridor, AiVector start, AiVector end)
    {
        var corners = new List<PathCorner>();
        PathSmoother.Funnel(g, corridor, start, end, corners);
        PathSmoother.Shortcut(g, ClearanceClass.Stand, new NavObstacleState(0), corners);
        var samples = new List<PathCorner>();
        PathSmoother.CatmullRom(corners, Grids.Size * 0.5f, samples);
        return samples;
    }

    [Fact]
    public void AStraightCorridorTurnsNoMoreThanFiveDegrees()
    {
        var (g, ids) = Grids.Parse(Corridor);
        // From the bottom-left cell to the top-right: a 4-connected cell path is a staircase.
        var (_, cells) = Corridor4Connected(ids, g, Grids.At(ids, 0, 2), Grids.At(ids, 11, 0));
        List<PathCorner> path = Smoothed(g, cells, g.Cell(Grids.At(ids, 0, 2)).Centre, g.Cell(Grids.At(ids, 11, 0)).Centre);
        Assert.InRange(Grids.MaxTurnDegrees(path), 0f, 5f);
    }

    [Fact]
    public void TheFunnelAloneBendsInThatCorridor()
    {
        // The control for the shortcut: the cheapest cell path runs along one
        // side, so the funnel through it alone turns by more than five degrees.
        var (g, ids) = Grids.Parse(Corridor);
        var (_, cells) = Corridor4Connected(ids, g, Grids.At(ids, 0, 2), Grids.At(ids, 11, 0));
        var corners = new List<PathCorner>();
        PathSmoother.Funnel(g, cells, g.Cell(Grids.At(ids, 0, 2)).Centre, g.Cell(Grids.At(ids, 11, 0)).Centre, corners);
        Assert.True(Grids.MaxTurnDegrees(corners) > 5f, "the funnel alone keeps the corridor's bend");
    }

    [Fact]
    public void AShortcutStopsAtAWall()
    {
        var (g, ids) = Grids.Parse(
            ".   ",
            ".   ",
            ".   ",
            "....");
        var (_, cells) = Corridor4Connected(ids, g, Grids.At(ids, 0, 0), Grids.At(ids, 3, 3));
        var corners = new List<PathCorner>();
        PathSmoother.Funnel(g, cells, g.Cell(Grids.At(ids, 0, 0)).Centre, g.Cell(Grids.At(ids, 3, 3)).Centre, corners);
        PathSmoother.Shortcut(g, ClearanceClass.Stand, new NavObstacleState(0), corners);
        // Both corners round the inner one stay: a line cut between them passes within WallMargin of its walls.
        Assert.Equal(4, corners.Count);
    }

    /// <summary>
    /// A portal's end with a place beyond it is no wall: the funnel still pulls to it. In the wide corridor the cheapest
    /// cell path runs along one side, and the funnel's bends sit on the corridor's inner cell sides, exactly.
    /// </summary>
    [Fact]
    public void AFunnelCornerWithAPlaceBeyondItStaysOnTheCellSide()
    {
        var (g, ids) = Grids.Parse(Corridor);
        var (_, cells) = Corridor4Connected(ids, g, Grids.At(ids, 0, 2), Grids.At(ids, 11, 0));
        var corners = new List<PathCorner>();
        PathSmoother.Funnel(g, cells, g.Cell(Grids.At(ids, 0, 2)).Centre, g.Cell(Grids.At(ids, 11, 0)).Centre, corners);
        Assert.Contains(corners.Skip(1).SkipLast(1), c => c.Point.X % Grids.Size == 0f && c.Point.Y % Grids.Size == 0f
                                                          && c.Point.Y > 0f && c.Point.Y < 3 * Grids.Size);
    }

    [Fact]
    public void AShortcutKeepsAJump()
    {
        var b = new NavGraphBuilder();
        CellId a0 = b.AddCell(new NavCell(0, 0, 32, 32, 0, ClearanceClasses.Stand | ClearanceClasses.Crouch, 0, 1f));
        CellId a1 = b.AddCell(new NavCell(32, 0, 64, 32, 0, ClearanceClasses.Stand | ClearanceClasses.Crouch, 0, 1f));
        CellId hi = b.AddCell(new NavCell(64, 0, 96, 32, 30, ClearanceClasses.Stand | ClearanceClasses.Crouch, 0, 1f));
        b.AddBoth(a0, a1, NavEdgeType.Walk);
        b.AddEdge(a1, hi, NavEdgeType.Jump, 20f);
        NavGraph g = b.Build();
        var corners = new List<PathCorner>();
        PathSmoother.Funnel(g, [a0, a1, hi], g.Cell(a0).Centre, g.Cell(hi).Centre, corners);
        PathSmoother.Shortcut(g, ClearanceClass.Stand, new NavObstacleState(0), corners);
        Assert.Contains(corners, c => c.Arrive == NavEdgeType.Jump);
    }

    [Fact]
    public void TheCellCentresOfThatCorridorZigzag()
    {
        // The control: without the funnel the same corridor turns 90 degrees,
        // so the fact above is about the smoothing, not the corridor.
        var (g, ids) = Grids.Parse(Corridor);
        var (_, cells) = Corridor4Connected(ids, g, Grids.At(ids, 0, 2), Grids.At(ids, 11, 0));
        var centres = cells.Select(c => new PathCorner(g.Cell(c).Centre, NavEdgeType.Walk)).ToList();
        Assert.True(Grids.MaxTurnDegrees(centres) >= 45f, "the cell path is a staircase");
    }

    [Fact]
    public void AnLCorridorBendsTwiceRoundItsInnerCornerOffBothWalls()
    {
        var (g, ids) = Grids.Parse(
            ".   ",
            ".   ",
            ".   ",
            "....");
        var (_, cells) = Corridor4Connected(ids, g, Grids.At(ids, 0, 0), Grids.At(ids, 3, 3));
        var corners = new List<PathCorner>();
        PathSmoother.Funnel(g, cells, g.Cell(Grids.At(ids, 0, 0)).Centre, g.Cell(Grids.At(ids, 3, 3)).Centre, corners);
        // Start, the inner corner of the L (x = 32, y = 32) passed WallMargin off each of its walls (r3s14: a line along a
        // wall's cells caught the body on it), end.
        Assert.Equal("(16 112) (20 32) (32 20) (112 16)", string.Join(" ", corners.Select(c => $"({c.Point.X} {c.Point.Y})")));
    }

    /// <summary>The nearest the line <paramref name="corners"/> passes to <paramref name="p"/>, in the ground plane.</summary>
    private static float Nearest(List<PathCorner> corners, AiVector p)
    {
        float best = float.MaxValue;
        for (int i = 0; i + 1 < corners.Count; i++)
        {
            AiVector a = corners[i].Point, b = corners[i + 1].Point;
            float dx = b.X - a.X, dy = b.Y - a.Y, len2 = (dx * dx) + (dy * dy);
            float t = len2 < 1e-6f ? 0f : Math.Clamp((((p.X - a.X) * dx) + ((p.Y - a.Y) * dy)) / len2, 0f, 1f);
            float ex = a.X + (t * dx) - p.X, ey = a.Y + (t * dy) - p.Y;
            best = MathF.Min(best, MathF.Sqrt((ex * ex) + (ey * ey)));
        }

        return best;
    }

    /// <summary>
    /// The L's inner corner is passed as far off in each of its four orientations (the review of r3s14: with one cell asked
    /// beyond a portal's end, a wall's corner counted on one side of a corner and not the other, and the path ran through
    /// the corner of the wall in one orientation).
    /// </summary>
    [Theory]
    [InlineData(new[] { ".   ", ".   ", ".   ", "...." }, 0, 0, 3, 3, 32f, 32f)]
    [InlineData(new[] { "   .", "   .", "   .", "...." }, 3, 0, 0, 3, 96f, 32f)]
    [InlineData(new[] { "....", ".   ", ".   ", ".   " }, 0, 3, 3, 0, 32f, 96f)]
    [InlineData(new[] { "....", "   .", "   .", "   ." }, 3, 3, 0, 0, 96f, 96f)]
    public void AnLsInnerCornerIsPassedAsFarOffWhicheverWayItFaces(string[] rows, int fromX, int fromY, int toX, int toY, float cornerX, float cornerY)
    {
        var (g, ids) = Grids.Parse(rows);
        var (_, cells) = Corridor4Connected(ids, g, Grids.At(ids, fromX, fromY), Grids.At(ids, toX, toY));
        var corners = new List<PathCorner>();
        PathSmoother.Funnel(g, cells, g.Cell(Grids.At(ids, fromX, fromY)).Centre, g.Cell(Grids.At(ids, toX, toY)).Centre, corners);
        PathSmoother.Shortcut(g, ClearanceClass.Stand, new NavObstacleState(0), corners);
        // 12 u off each wall at the corner: 12 √2 / 2 off the corner itself.
        Assert.InRange(Nearest(corners, new AiVector(cornerX, cornerY, 0f)), (PathSmoother.WallMargin / MathF.Sqrt(2f)) - 0.01f, PathSmoother.WallMargin);
    }

    /// <summary>A grid <paramref name="w"/> by <paramref name="h"/> of <paramref name="size"/> u cells, every one a place, its floors <paramref name="floor"/>(x, y), each joined to its four neighbours.</summary>
    private static (NavGraph Graph, CellId[,] Ids) Field(int w, int h, float size, Func<int, int, float> floor)
    {
        var b = new NavGraphBuilder();
        var ids = new CellId[w, h];
        for (int x = 0; x < w; x++)
        {
            for (int y = 0; y < h; y++)
                ids[x, y] = b.AddCell(new NavCell(x * size, y * size, (x + 1) * size, (y + 1) * size, floor(x, y), ClearanceClasses.Stand | ClearanceClasses.Crouch, NavCellFlags.None, 1f));
        }

        for (int x = 0; x < w; x++)
        {
            for (int y = 0; y < h; y++)
            {
                if (x + 1 < w)
                    b.AddBoth(ids[x, y], ids[x + 1, y], NavEdgeType.Walk);
                if (y + 1 < h)
                    b.AddBoth(ids[x, y], ids[x, y + 1], NavEdgeType.Walk);
            }
        }

        return (b.Build(), ids);
    }

    private static List<PathCorner> Walked(NavGraph g, CellId from, CellId to)
    {
        var cells = new List<CellId>();
        new NavPathfinder().Find(g, from, to, ClearanceClass.Stand, new NavObstacleState(0), cells, 100_000, out _);
        var corners = new List<PathCorner>();
        PathSmoother.Funnel(g, cells, g.Cell(from).Centre, g.Cell(to).Centre, corners);
        PathSmoother.Shortcut(g, ClearanceClass.Stand, new NavObstacleState(0), corners);
        return corners;
    }

    /// <summary>
    /// A wide ramp of the derivation's 16 u cells rising 8 u a column is crossed on the straight, up as well as down (the
    /// review of r3s14: a side line's first place, 12 u along, was looked for only under it, so every shortcut going up
    /// was refused).
    /// </summary>
    [Fact]
    public void AWideRampIsCrossedStraightUpAndDown()
    {
        var (g, ids) = Field(24, 14, 16f, (x, _) => x * 8f);
        // From cells in from the ramp's sides, so the straight line keeps the margin off them.
        Assert.True(g.WalkableLine(ids[2, 4].Index, g.Cell(ids[2, 4]).Centre, g.Cell(ids[21, 8]).Centre, ClearanceClass.Stand, new NavObstacleState(0)));
        Assert.Equal(2, Walked(g, ids[2, 4], ids[21, 8]).Count);
        Assert.Equal(2, Walked(g, ids[21, 8], ids[2, 4]).Count);
    }

    /// <summary>A graph of 16 u cells at z 0 where <paramref name="rows"/> has a '.' (row 0 at the top, y down as the rows go), each joined to its four neighbours.</summary>
    private static (NavGraph Graph, Dictionary<(int, int), CellId> Ids) Plan16(params string[] rows) => Plan16Hops(rows, []);

    /// <summary>As <see cref="Plan16"/>, with a door hop both ways between each pair of (column, row) cells in <paramref name="hops"/>.</summary>
    internal static (NavGraph Graph, Dictionary<(int, int), CellId> Ids) Plan16Hops(string[] rows, ((int, int) A, (int, int) B)[] hops)
    {
        var b = new NavGraphBuilder();
        var ids = new Dictionary<(int, int), CellId>();
        for (int r = 0; r < rows.Length; r++)
        {
            for (int x = 0; x < rows[r].Length; x++)
            {
                if (rows[r][x] != '.')
                    continue;
                float y = (rows.Length - 1 - r) * 16f;
                ids[(x, r)] = b.AddCell(new NavCell(x * 16f, y, (x * 16f) + 16f, y + 16f, 0f, ClearanceClasses.Stand | ClearanceClasses.Crouch, NavCellFlags.None, 1f));
            }
        }

        foreach (((int x, int r), CellId id) in ids)
        {
            if (ids.TryGetValue((x + 1, r), out CellId e))
                b.AddBoth(id, e, NavEdgeType.Walk);
            if (ids.TryGetValue((x, r + 1), out CellId s))
                b.AddBoth(id, s, NavEdgeType.Walk);
        }

        foreach (((int, int) a, (int, int) hb) in hops)
            b.AddBoth(ids[a], ids[hb], NavEdgeType.Door);
        return (b.Build(), ids);
    }

    // Two rooms with two gap columns between them (x 80..112), crossed only by a door hop from (7 2) to (4 2); the hop's line
    // is y 56. The east room's south-east corner is 48 u south of that line.
    private static readonly string[] HopRooms =
    [
        ".....  ........",
        ".....  ........",
        ".....  ........",
        ".....  ........",
        ".....  ........",
        ".....  ........",
    ];

    private static List<PathCorner> SquaredHop(string[] rows, (int, int) from, (int, int) to)
    {
        var (g, ids) = Plan16Hops(rows, [((7, 2), (4, 2))]);
        List<PathCorner> corners = Smoothed16(g, ids[from], ids[to]);
        PathSmoother.SquareHops(g, ClearanceClass.Stand, new NavObstacleState(0), corners);
        return corners;
    }

    /// <summary>
    /// A path that comes to a forced door hop across its line is brought onto the line a whole approach short of the take-off,
    /// so the body crosses the gap facing it (the review of r3s14: ctf_2fort's red up door, met off its line by its jamb).
    /// </summary>
    [Fact]
    public void ADoorHopMetAcrossItsLineIsSquaredAWholeApproachShortOfItsTakeOff()
    {
        List<PathCorner> corners = SquaredHop(HopRooms, (14, 5), (0, 0));
        int hop = corners.FindIndex(c => c.Arrive == NavEdgeType.Door);
        Assert.True(hop >= 2, "the hop is a forced corner after a take-off");
        Assert.Equal(new AiVector(120f, 56f, 0f), corners[hop - 1].Point);
        Assert.Equal(new AiVector(120f + PathSmoother.HopApproach, 56f, 0f), corners[hop - 2].Point);
    }

    /// <summary>A path already on the hop's line is left as it is.</summary>
    [Fact]
    public void ADoorHopMetAlongItsLineIsLeftAsItIs()
    {
        var (g, ids) = Plan16Hops(HopRooms, [((7, 2), (4, 2))]);
        List<PathCorner> corners = Smoothed16(g, ids[(14, 2)], ids[(0, 2)]);
        var before = corners.ToList();
        PathSmoother.SquareHops(g, ClearanceClass.Stand, new NavObstacleState(0), corners);
        Assert.Equal(before, corners);
    }

    /// <summary>When the line back from the take-off runs into a wall, no corner is added: the body walks there as before.</summary>
    [Fact]
    public void ADoorHopWithAWallBehindItsTakeOffIsLeftAsItIs()
    {
        string[] rows =
        [
            ".....  ........",
            ".....  ........",
            ".....  . ......",
            ".....  ........",
            ".....  ........",
            ".....  ........",
        ];
        var (g, ids) = Plan16Hops(rows, [((7, 2), (4, 2))]);
        List<PathCorner> corners = Smoothed16(g, ids[(14, 5)], ids[(0, 0)]);
        var before = corners.ToList();
        PathSmoother.SquareHops(g, ClearanceClass.Stand, new NavObstacleState(0), corners);
        Assert.Equal(before, corners);
    }

    // HopRooms two rows taller (y 0..128), the hop from (7 4) to (4 4) still along y 56, and a post: the cell x 160..176,
    // y 64..80, just north of the hop's line (the review of r5nav's probe).
    private static readonly string[] HopRoomsPost =
    [
        ".....  ........",
        ".....  ........",
        ".....  ........",
        ".....  ... ....",
        ".....  ........",
        ".....  ........",
        ".....  ........",
        ".....  ........",
    ];

    /// <summary>The nearest any leg of <paramref name="corners"/> comes to the box (x0 y0)..(x1 y1), in the ground plane.</summary>
    private static float NearestTo(List<PathCorner> corners, float x0, float y0, float x1, float y1)
    {
        float best = float.MaxValue;
        for (int i = 0; i + 1 < corners.Count; i++)
        {
            AiVector a = corners[i].Point, b = corners[i + 1].Point;
            for (int s = 0; s <= 200; s++)
            {
                AiVector p = a + ((b - a) * (s / 200f));
                float dx = MathF.Max(MathF.Max(x0 - p.X, 0f), p.X - x1), dy = MathF.Max(MathF.Max(y0 - p.Y, 0f), p.Y - y1);
                best = MathF.Min(best, MathF.Sqrt((dx * dx) + (dy * dy)));
            }
        }

        return best;
    }

    /// <summary>
    /// The squared leg keeps the wall margin: a post beside it, 0.5 u off the line to the approach corner, leaves the path as
    /// the shortcut made it (the review of r5nav: 246 of 1,440 squared paths came under 10 u from a post).
    /// </summary>
    [Fact]
    public void ADoorHopIsNotSquaredPastAPost()
    {
        var (g, ids) = Plan16Hops(HopRoomsPost, [((7, 4), (4, 4))]);
        List<PathCorner> corners = Smoothed16(g, ids[(14, 1)], ids[(0, 4)], new AiVector(226f, 109f, 0f));
        float before = NearestTo(corners, 160f, 64f, 176f, 80f);
        PathSmoother.SquareHops(g, ClearanceClass.Stand, new NavObstacleState(0), corners);
        Assert.True(before >= 10f, $"the shortcut's path keeps {before} u off the post");
        Assert.True(NearestTo(corners, 160f, 64f, 176f, 80f) >= 10f, $"the squared path keeps {NearestTo(corners, 160f, 64f, 176f, 80f)} u off the post");
    }

    /// <summary>A leg to the approach corner that cannot be walked (a hole on it, the margin's side points both on floor) leaves the path as it is.</summary>
    [Fact]
    public void ADoorHopIsNotSquaredOverAHole()
    {
        string[] rows =
        [
            ".....  ........",
            ".....  ........",
            ".....  .... ...",
            ".....  ........",
            ".....  ........",
            ".....  ........",
            ".....  ........",
            ".....  ........",
        ];
        var (g, _) = Plan16Hops(rows, [((7, 4), (4, 4))]);
        var corners = new List<PathCorner>
        {
            new(new AiVector(200f, 104f, 0f), NavEdgeType.Walk),
            new(new AiVector(120f, 56f, 0f), NavEdgeType.Walk),
            new(new AiVector(72f, 56f, 0f), NavEdgeType.Door),
        };
        var before = corners.ToList();
        PathSmoother.SquareHops(g, ClearanceClass.Stand, new NavObstacleState(0), corners);
        Assert.Equal(before, corners);
    }

    /// <summary>A post beside the leg to the approach corner, 9.2 u off it and far from the corner itself, leaves the path as it is: the leg asks the margin as a shortcut does.</summary>
    [Fact]
    public void ADoorHopIsNotSquaredWhenItsLegPassesAPost()
    {
        string[] rows =
        [
            ".....  ........",
            ".....  ........",
            ".....  ........",
            ".....  ..... ..",
            ".....  ........",
            ".....  ........",
            ".....  ........",
            ".....  ........",
        ];
        var (g, _) = Plan16Hops(rows, [((7, 4), (4, 4))]);
        var corners = new List<PathCorner>
        {
            new(new AiVector(200f, 104f, 0f), NavEdgeType.Walk),
            new(new AiVector(120f, 56f, 0f), NavEdgeType.Walk),
            new(new AiVector(72f, 56f, 0f), NavEdgeType.Door),
        };
        var before = corners.ToList();
        PathSmoother.SquareHops(g, ClearanceClass.Stand, new NavObstacleState(0), corners);
        Assert.Equal(before, corners);
    }

    /// <summary>
    /// A new corner 8 u under a post, its leg arriving from the south 17 u off the post's corner (no wall beside it for the
    /// margin's side points, which forgive the leg's last 12 u), is not made: the corner itself keeps the margin on one side.
    /// </summary>
    [Fact]
    public void ADoorHopIsNotSquaredOntoACornerUnderAPost()
    {
        var (g, _) = Plan16Hops(HopRoomsPost, [((7, 4), (4, 4))]);
        var corners = new List<PathCorner>
        {
            new(new AiVector(200f, 8f, 0f), NavEdgeType.Walk),
            new(new AiVector(120f, 56f, 0f), NavEdgeType.Walk),
            new(new AiVector(72f, 56f, 0f), NavEdgeType.Door),
        };
        var before = corners.ToList();
        PathSmoother.SquareHops(g, ClearanceClass.Stand, new NavObstacleState(0), corners);
        Assert.Equal(before, corners);
    }

    /// <summary>The same leg with no hole is squared, so the refusal above is the hole's.</summary>
    [Fact]
    public void ThatLegWithNoHoleIsSquared()
    {
        var (g, _) = Plan16Hops([.. Enumerable.Repeat(".....  ........", 8)], [((7, 4), (4, 4))]);
        var corners = new List<PathCorner>
        {
            new(new AiVector(200f, 104f, 0f), NavEdgeType.Walk),
            new(new AiVector(120f, 56f, 0f), NavEdgeType.Walk),
            new(new AiVector(72f, 56f, 0f), NavEdgeType.Door),
        };
        PathSmoother.SquareHops(g, ClearanceClass.Stand, new NavObstacleState(0), corners);
        Assert.Equal(new AiVector(160f, 56f, 0f), corners[1].Point);
    }

    /// <summary>A corner before the take-off nearer than twice the approach gets one half the way back along the line.</summary>
    [Fact]
    public void ADoorHopMetFromNearIsSquaredHalfTheWayBack()
    {
        var (g, ids) = Plan16Hops(HopRooms, [((7, 2), (4, 2))]);
        var corners = new List<PathCorner>
        {
            new(new AiVector(152f, 40f, 0f), NavEdgeType.Walk),
            new(new AiVector(120f, 56f, 0f), NavEdgeType.Walk),
            new(new AiVector(72f, 56f, 0f), NavEdgeType.Door),
        };
        PathSmoother.SquareHops(g, ClearanceClass.Stand, new NavObstacleState(0), corners);
        Assert.Equal(new AiVector(136f, 56f, 0f), corners[1].Point);
    }

    private static List<PathCorner> Smoothed16(NavGraph g, CellId from, CellId to, AiVector? start = null, AiVector? end = null)
    {
        var cells = new List<CellId>();
        new NavPathfinder().Find(g, from, to, ClearanceClass.Stand, new NavObstacleState(0), cells, 100_000, out _);
        var corners = new List<PathCorner>();
        PathSmoother.Funnel(g, cells, start ?? g.Cell(from).Centre, end ?? g.Cell(to).Centre, corners);
        PathSmoother.Shortcut(g, ClearanceClass.Stand, new NavObstacleState(0), corners);
        return corners;
    }

    /// <summary>
    /// On the derivation's 16 u cells, a corridor two cells wide turning a corner keeps the whole margin off the inner wall:
    /// the portal's end at the wall moves 12 u, past the edge cells' centres, as its other end is open.
    /// </summary>
    [Fact]
    public void OnSixteenUnitCellsATwoCellCorridorKeepsTheWholeMarginRoundItsCorner()
    {
        var (g, ids) = Plan16("..      ", "..      ", "..      ", "..      ", "........", "........");
        List<PathCorner> corners = Smoothed16(g, ids[(0, 0)], ids[(7, 5)]);
        // The inner corner of the turn is at (32 32).
        Assert.InRange(Nearest(corners, new AiVector(32f, 32f, 0f)), (PathSmoother.WallMargin / MathF.Sqrt(2f)) - 0.01f, PathSmoother.WallMargin);
    }

    /// <summary>
    /// A strip one 16 u cell wide keeps what its cells keep and no more: its corners stand at its portals' middles, 8 u off
    /// each side, and never cross (the margin's 12 u from each side would put a 16 u portal's two ends past each other). Round
    /// the bend the line passes the inner corner (16 16) 8 / √2 = 5.7 u off.
    /// </summary>
    [Fact]
    public void OnSixteenUnitCellsAOneCellStripTurnsOnItsCentreLine()
    {
        var (g, ids) = Plan16(".   ", ".   ", ".   ", "....");
        List<PathCorner> corners = Smoothed16(g, ids[(0, 0)], ids[(3, 3)]);
        Assert.Equal("(8 56) (8 16) (16 8) (56 8)", string.Join(" ", corners.Select(c => $"({c.Point.X} {c.Point.Y})")));
    }

    /// <summary>
    /// A line through a strip narrower than the margin each way, between two rooms, is the walk: no line there keeps the
    /// margin, so the shortcut takes the plain line and not the funnel's corners at the strip's mouths.
    /// </summary>
    [Fact]
    public void AStripNarrowerThanTheMarginTakesThePlainLine()
    {
        var (g, ids) = Plan16(
            "....          ....",
            "....          ....",
            "..................",
            "....          ....",
            "....          ....");
        List<PathCorner> corners = Smoothed16(g, ids[(1, 2)], ids[(16, 2)], new AiVector(24f, 34f, 0f), new AiVector(264f, 46f, 0f));
        Assert.Equal(2, corners.Count);
    }

    /// <summary>
    /// Beyond a wide body's floor the cells that admit only a smaller one are no place for it: the corner of an L whose
    /// outside is crouch-only floor is passed off its wall by a standing body, and taken tight by a crouching one, for
    /// which that floor goes on (the review of r3s14: a wide hull got half the change).
    /// </summary>
    [Fact]
    public void FloorThatAdmitsOnlyASmallerBodyIsAWallToALargerOne()
    {
        var b = new NavGraphBuilder();
        var ids = new Dictionary<(int, int), CellId>();
        // The L of the four-orientation fact, its inner side filled with crouch-only cells.
        string[] rows = [".ccc", ".ccc", ".ccc", "...."];
        for (int r = 0; r < 4; r++)
        {
            for (int x = 0; x < 4; x++)
            {
                ClearanceClasses classes = rows[r][x] == '.' ? ClearanceClasses.Stand | ClearanceClasses.Crouch : ClearanceClasses.Crouch;
                float y = (3 - r) * 32f;
                ids[(x, r)] = b.AddCell(new NavCell(x * 32f, y, (x * 32f) + 32f, y + 32f, 0f, classes, NavCellFlags.None, 1f));
            }
        }

        foreach (((int x, int r), CellId id) in ids)
        {
            if (ids.TryGetValue((x + 1, r), out CellId e))
                b.AddBoth(id, e, NavEdgeType.Walk);
            if (ids.TryGetValue((x, r + 1), out CellId s))
                b.AddBoth(id, s, NavEdgeType.Walk);
        }

        NavGraph g = b.Build();
        var cells = new List<CellId>();
        new NavPathfinder().Find(g, ids[(0, 0)], ids[(3, 3)], ClearanceClass.Stand, new NavObstacleState(0), cells, 100_000, out _);
        var stand = new List<PathCorner>();
        var crouch = new List<PathCorner>();
        PathSmoother.Funnel(g, cells, g.Cell(ids[(0, 0)]).Centre, g.Cell(ids[(3, 3)]).Centre, stand, ClearanceClass.Stand);
        PathSmoother.Funnel(g, cells, g.Cell(ids[(0, 0)]).Centre, g.Cell(ids[(3, 3)]).Centre, crouch, ClearanceClass.Crouch);
        var corner = new AiVector(32f, 32f, 0f);
        Assert.InRange(Nearest(stand, corner), (PathSmoother.WallMargin / MathF.Sqrt(2f)) - 0.01f, PathSmoother.WallMargin);
        Assert.InRange(Nearest(crouch, corner), 0f, 0.01f);
    }

    /// <summary>
    /// The funnel alone (as a follower routing round a stuck spot walks it, with no shortcut) runs straight along a room's
    /// edge row of 16 u cells beside a wall on any of its four sides, either way: with a portal's ends named by one end's
    /// side of the cells' centre line, the margin's 12 u move crossed them beside a wall on the -x or -y side, and the
    /// funnel set a corner at every cell, 4 u to and fro.
    /// </summary>
    [Theory]
    [InlineData("south", false)]
    [InlineData("south", true)]
    [InlineData("west", false)]
    [InlineData("west", true)]
    [InlineData("north", false)]
    [InlineData("north", true)]
    [InlineData("east", false)]
    [InlineData("east", true)]
    public void TheFunnelAloneRunsStraightBesideAWallOnAnySide(string wall, bool back)
    {
        const int Long = 33, Deep = 6;
        bool alongX = wall is "south" or "north";
        var rows = new string[alongX ? Deep : Long];
        for (int r = 0; r < rows.Length; r++)
            rows[r] = new string('.', alongX ? Long : Deep);
        var (g, ids) = Plan16(rows);
        // Plan16's row 0 is the top (north); column 0 the west.
        var edge = new List<CellId>();
        for (int i = 0; i < Long; i++)
        {
            edge.Add(wall switch
            {
                "south" => ids[(i, Deep - 1)],
                "north" => ids[(i, 0)],
                "west" => ids[(0, i)],
                _ => ids[(Deep - 1, i)],
            });
        }

        if (back)
            edge.Reverse();
        var corners = new List<PathCorner>();
        PathSmoother.Funnel(g, edge, g.Cell(edge[0]).Centre, g.Cell(edge[^1]).Centre, corners, ClearanceClass.Stand);
        Assert.True(corners.Count <= 4, $"{corners.Count} corners: {string.Join(" ", corners.Take(6).Select(c => $"({c.Point.X} {c.Point.Y})"))}");
    }

    /// <summary>A corner on the floor under the bot's cell is no straight walk: live, dm_lockdown's stair landing cut to the corner beneath it and held there.</summary>
    [Fact]
    public void AShortcutDoesNotCutToACornerOnTheFloorUnderIt()
    {
        const ClearanceClasses Both = ClearanceClasses.Stand | ClearanceClasses.Crouch;
        var b = new NavGraphBuilder();
        CellId landing = b.AddCell(new NavCell(0f, 0f, 32f, 32f, 64f, Both, NavCellFlags.None, 1f));
        CellId beside = b.AddCell(new NavCell(32f, 0f, 64f, 32f, 64f, Both, NavCellFlags.None, 1f));
        b.AddCell(new NavCell(0f, 0f, 32f, 32f, 0f, Both, NavCellFlags.None, 1f));
        b.AddBoth(landing, beside, NavEdgeType.Walk);
        NavGraph g = b.Build();
        var open = new NavObstacleState(0);
        Assert.True(g.WalkableLine(landing.Index, new AiVector(8f, 16f, 64f), new AiVector(48f, 16f, 64f), ClearanceClass.Crouch, open));
        Assert.False(g.WalkableLine(landing.Index, new AiVector(8f, 16f, 64f), new AiVector(24f, 16f, 0f), ClearanceClass.Crouch, open));
    }

    [Fact]
    public void AStraightRunHasOnlyItsEnds()
    {
        var (g, ids) = Grids.Parse(".....");
        var (_, cells) = Corridor4Connected(ids, g, Grids.At(ids, 0, 0), Grids.At(ids, 4, 0));
        var corners = new List<PathCorner>();
        PathSmoother.Funnel(g, cells, g.Cell(Grids.At(ids, 0, 0)).Centre, g.Cell(Grids.At(ids, 4, 0)).Centre, corners);
        Assert.Equal(2, corners.Count);
    }

    [Fact]
    public void AJumpIsAForcedCornerArrivedByJumping()
    {
        var b = new NavGraphBuilder();
        CellId a0 = b.AddCell(new NavCell(0, 0, 32, 32, 0, ClearanceClasses.Stand | ClearanceClasses.Crouch, 0, 1f));
        CellId a1 = b.AddCell(new NavCell(32, 0, 64, 32, 0, ClearanceClasses.Stand | ClearanceClasses.Crouch, 0, 1f));
        CellId hi = b.AddCell(new NavCell(96, 0, 128, 32, 30, ClearanceClasses.Stand | ClearanceClasses.Crouch, 0, 1f));
        b.AddBoth(a0, a1, NavEdgeType.Walk);
        b.AddEdge(a1, hi, NavEdgeType.Jump, 20f);
        NavGraph g = b.Build();
        var corners = new List<PathCorner>();
        PathSmoother.Funnel(g, [a0, a1, hi], g.Cell(a0).Centre, g.Cell(hi).Centre, corners);
        Assert.Contains(corners, c => c.Arrive == NavEdgeType.Jump && c.Point == g.Cell(hi).Centre);
    }

    [Fact]
    public void SamplesAreAtMostHalfACellApart()
    {
        var corners = new List<PathCorner> { new(new AiVector(0, 0, 0), 0), new(new AiVector(100, 0, 0), 0), new(new AiVector(100, 100, 0), 0) };
        var samples = new List<PathCorner>();
        PathSmoother.CatmullRom(corners, 16f, samples);
        Assert.All(Enumerable.Range(1, samples.Count - 1),
                   i => Assert.True(samples[i].Point.DistanceTo(samples[i - 1].Point) <= 16f * 1.2f, $"sample {i}"));
    }

    [Fact]
    public void TheSplinePassesThroughTheCorners()
    {
        var corners = new List<PathCorner> { new(new AiVector(0, 0, 0), 0), new(new AiVector(100, 0, 0), 0), new(new AiVector(100, 100, 0), 0) };
        var samples = new List<PathCorner>();
        PathSmoother.CatmullRom(corners, 16f, samples);
        Assert.Contains(samples, s => s.Point == new AiVector(100, 0, 0));
    }
}
