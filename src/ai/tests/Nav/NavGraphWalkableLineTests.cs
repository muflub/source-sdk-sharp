using Xunit;

namespace SourceSharp.Ai.Tests.Nav;

/// <summary>
/// <see cref="NavGraph.WalkableLine"/> across a cell's corner: its samples are 4 u apart, so a line through the point where
/// four cells meet steps from one cell to the one diagonally across, which is no neighbour (lane r5nav: one line in five
/// across open 16 u cells was refused so). The line is a walk when both cells beside the corner are, as a body crossing
/// there overlaps both.
/// </summary>
public sealed class NavGraphWalkableLineTests
{
    /// <summary>A grid of 16 u cells <paramref name="w"/> by <paramref name="h"/> from (0 0), joined to their four neighbours; <paramref name="crouch"/> cells admit only a crouching body, <paramref name="holes"/> are no cell.</summary>
    private static NavGraph Grid(int w, int h, (int X, int Y)[] holes, params (int X, int Y)[] crouch) => Cells(w, h, holes, crouch).Graph;

    private static (NavGraph Graph, Dictionary<(int, int), CellId> Ids) Cells(int w, int h, (int X, int Y)[] holes, (int X, int Y)[] crouch, Action<NavGraphBuilder, Dictionary<(int, int), CellId>>? more = null)
    {
        var b = new NavGraphBuilder();
        var ids = new Dictionary<(int, int), CellId>();
        for (int x = 0; x < w; x++)
        {
            for (int y = 0; y < h; y++)
            {
                if (holes.Contains((x, y)))
                    continue;
                ClearanceClasses admits = crouch.Contains((x, y)) ? ClearanceClasses.Crouch : ClearanceClasses.Stand | ClearanceClasses.Crouch;
                ids[(x, y)] = b.AddCell(new NavCell(x * 16f, y * 16f, (x + 1) * 16f, (y + 1) * 16f, 0f, admits, NavCellFlags.None, 1f));
            }
        }

        foreach (((int x, int y), CellId id) in ids)
        {
            if (ids.TryGetValue((x + 1, y), out CellId e))
                b.AddBoth(id, e, NavEdgeType.Walk);
            if (ids.TryGetValue((x, y + 1), out CellId n))
                b.AddBoth(id, n, NavEdgeType.Walk);
        }

        more?.Invoke(b, ids);
        return (b.Build(), ids);
    }

    private static bool Walkable(NavGraph g, AiVector a, AiVector b, ClearanceClass cls = ClearanceClass.Stand, NavObstacleState? obstacles = null)
        => g.WalkableLine(g.FindCell(a + new AiVector(0f, 0f, 1f)).Index, a, b, cls, obstacles ?? new NavObstacleState(0));

    // (8 8) to (40 40): the samples at (13.7 13.7) and (16.5 16.5) fall on either side of the corner (16 16).
    private static readonly AiVector From = new(8f, 8f, 0f), To = new(40f, 40f, 0f);

    [Fact]
    public void ALineThroughACellsCornerOnOpenFloorIsAWalk()
    {
        Assert.True(Walkable(Grid(4, 4, []), From, To));
    }

    /// <summary>A wall's corner on either side of the line's crossing leaves the body only one cell beside it: no walk.</summary>
    [Fact]
    public void ALineThroughACornerPastAWallIsNoWalk()
    {
        Assert.False(Walkable(Grid(4, 4, [(1, 0)]), From, To), "the cell east of the corner's south-west is a hole");
        Assert.False(Walkable(Grid(4, 4, [(0, 1)]), From, To), "the cell north of it is a hole");
    }

    /// <summary>A cell beside the corner that admits only a crouching body is a wall to a standing one, and so is the cell across it.</summary>
    [Fact]
    public void ACellBesideOrAcrossTheCornerTheBodyCannotStandInIsNoWalk()
    {
        Assert.False(Walkable(Grid(4, 4, [], (1, 0)), From, To), "a crouch cell beside the corner");
        Assert.True(Walkable(Grid(4, 4, [], (1, 0)), From, To, ClearanceClass.Crouch), "which a crouching body walks");
        Assert.False(Walkable(Grid(4, 4, [], (1, 1)), From, To), "a crouch cell across it");
        Assert.False(Walkable(Grid(4, 4, [], (1, 1)), From, new AiVector(30f, 30f, 0f)), "the line ending in that crouch cell");
    }

    /// <summary>A cell beside the corner that no route goes through (a solid a bot knows of) leaves one side: no walk.</summary>
    [Fact]
    public void ABlockedCellBesideTheCornerIsNoWalk()
    {
        var (g, ids) = Cells(4, 4, [], []);
        var cells = new byte[g.CellCount];
        cells[ids[(1, 0)].Index] = NavCellBlocks.Blocked;
        Assert.True(Walkable(g, From, To), "open");
        Assert.False(Walkable(g, From, To, ClearanceClass.Stand, new NavObstacleState(0) { Cells = new NavCellBlocks(cells) }), "the cell east of the corner's south-west blocked");
    }

    /// <summary>Two edges to one neighbour (a walk and a door) are one side of the corner, not two.</summary>
    [Fact]
    public void TwoEdgesToOneNeighbourAreOneSide()
    {
        var (g, _) = Cells(4, 4, [(0, 1)], [], (b, ids) => b.AddBoth(ids[(0, 0)], ids[(1, 0)], NavEdgeType.Door));
        Assert.False(Walkable(g, From, To));
    }

    /// <summary>Every line across open floor is a walk, from every start of a 3 by 1.5 u lattice over a cell row to a corner 390 u on (one in five was refused).</summary>
    [Fact]
    public void EveryLineAcrossOpenFloorIsAWalk()
    {
        NavGraph g = Grid(30, 10, []);
        var b = new AiVector(408f, 72f, 0f);
        int lines = 0;
        for (float y = 48.5f; y < 64f; y += 1.5f)
        {
            for (float x = 16.5f; x < 64f; x += 3f)
            {
                Assert.True(Walkable(g, new AiVector(x, y, 0f), b), $"from ({x} {y})");
                lines++;
            }
        }

        Assert.Equal(11 * 16, lines);
    }
}
