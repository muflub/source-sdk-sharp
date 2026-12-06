using Xunit;

namespace SourceSharp.Ai.Tests.Nav;

/// <summary>
/// A follower's smoothing memo (<see cref="PathSmootherMemo"/>): the corridor is smoothed again every tick from where the
/// bot stands, and the memo answers what does not change with the bot's place (the portals' wall margins, the margin of a
/// shortcut between two corners). It never changes a path.
/// </summary>
public sealed class PathSmootherMemoTests
{
    // Rooms, a post, a one-cell strip and a two-cell corridor round a corner, on 16 u cells.
    private static readonly string[] Rooms =
    [
        "........   .........",
        "........   .........",
        "...  ...............",
        "...  ...   .........",
        "........   ..  .....",
        "........   .........",
        "  ..       .........",
        "  ..................",
        "  ......   .........",
    ];

    private static readonly string[] RoomsWithAPost =
    [
        "........   .........",
        "........   .........",
        "...  ...............",
        "...  ...   .........",
        "........   ..  .....",
        "........   .........",
        "  ..       .........",
        "  .......  .........",
        "  ......   .........",
    ];

    /// <summary>The bot walking the corridor from <paramref name="from"/> to <paramref name="to"/>: the corners from each cell's centre along it, smoothed as the follower does.</summary>
    private static List<List<PathCorner>> Walk(NavGraph g, CellId from, CellId to, PathSmootherMemo? memo)
    {
        var cells = new List<CellId>();
        new NavPathfinder().Find(g, from, to, ClearanceClass.Stand, new NavObstacleState(0), cells, 100_000, out _);
        var walked = new List<List<PathCorner>>();
        for (int i = 0; i < cells.Count; i++)
        {
            var corners = new List<PathCorner>();
            List<CellId> rest = cells.GetRange(i, cells.Count - i);
            PathSmoother.Funnel(g, rest, g.Cell(cells[i]).Centre + new AiVector(3f, -2f, 0f), g.Cell(to).Centre, corners, ClearanceClass.Stand, memo);
            PathSmoother.Shortcut(g, ClearanceClass.Stand, new NavObstacleState(0), corners, memo);
            walked.Add(corners);
        }

        return walked;
    }

    private static IEnumerable<((int, int) From, (int, int) To)> Pairs(Dictionary<(int, int), CellId> ids)
    {
        (int, int)[] keys = [.. ids.Keys.OrderBy(k => k)];
        for (int i = 0; i < keys.Length; i += 7)
        {
            for (int j = keys.Length - 1 - (i % 5); j >= 0; j -= 11)
                yield return (keys[i], keys[j]);
        }
    }

    [Fact]
    public void EveryPathWalkedWithTheMemoIsThePathWithout()
    {
        var (g, ids) = PathSmootherTests.Plan16Hops(Rooms, []);
        var memo = new PathSmootherMemo();
        int paths = 0;
        foreach (((int, int) from, (int, int) to) in Pairs(ids))
        {
            List<List<PathCorner>> plain = Walk(g, ids[from], ids[to], null), remembered = Walk(g, ids[from], ids[to], memo);
            Assert.Equal(plain.Count, remembered.Count);
            for (int i = 0; i < plain.Count; i++)
                Assert.Equal(plain[i], remembered[i]);
            paths += plain.Count;
        }

        Assert.True(paths > 1000, $"{paths} paths compared");
        Assert.True(memo.Count > 0, "the memo answered");
    }

    [Fact]
    public void ASecondWalkOfACorridorAsksTheMemoNothingNew()
    {
        var (g, ids) = PathSmootherTests.Plan16Hops(Rooms, []);
        var memo = new PathSmootherMemo();
        Walk(g, ids[(0, 0)], ids[(19, 8)], memo);
        (int first, long asks, long hits) = (memo.Count, memo.Asks, memo.Hits);
        Walk(g, ids[(0, 0)], ids[(19, 8)], memo);
        Assert.True(first > 0, "the first walk was remembered");
        Assert.Equal(first, memo.Count);
        Assert.True(memo.Asks > asks, "the second walk asked");
        Assert.Equal(memo.Asks - asks, memo.Hits - hits);
    }

    /// <summary>Another graph's answers are not this one's: a post where the first graph had floor changes the path, memo or not.</summary>
    [Fact]
    public void AMemoMovedToAnotherGraphForgetsTheFirst()
    {
        var (open, openIds) = PathSmootherTests.Plan16Hops(Rooms, []);
        var (post, postIds) = PathSmootherTests.Plan16Hops(RoomsWithAPost, []);
        var memo = new PathSmootherMemo();
        foreach (((int, int) from, (int, int) to) in Pairs(openIds))
            Walk(open, openIds[from], openIds[to], memo);

        int differ = 0;
        foreach (((int, int) from, (int, int) to) in Pairs(postIds))
        {
            List<List<PathCorner>> plain = Walk(post, postIds[from], postIds[to], null), remembered = Walk(post, postIds[from], postIds[to], memo);
            for (int i = 0; i < plain.Count; i++)
                Assert.Equal(plain[i], remembered[i]);
            List<List<PathCorner>> before = Walk(open, openIds[from], openIds[to], null);
            differ += before.Count != plain.Count || before.Zip(plain).Any(p => !p.First.SequenceEqual(p.Second)) ? 1 : 0;
        }

        Assert.True(differ > 0, "the post changes some path");
    }

    /// <summary>A body of another class reads the same graph's walls otherwise (floor that admits only a smaller body is a wall to it).</summary>
    [Fact]
    public void AMemoAskedForAnotherClassForgetsTheFirst()
    {
        var b = new NavGraphBuilder();
        var ids = new Dictionary<(int, int), CellId>();
        // An L of standing floor; the outside of its corner (x 32..64, y 32..64) admits only a crouching body.
        for (int x = 0; x < 4; x++)
        {
            for (int y = 0; y < 4; y++)
            {
                bool stand = x < 2 || y < 2;
                ids[(x, y)] = b.AddCell(new NavCell(x * 16f, y * 16f, (x + 1) * 16f, (y + 1) * 16f, 0f,
                                                    stand ? ClearanceClasses.Stand | ClearanceClasses.Crouch : ClearanceClasses.Crouch, NavCellFlags.None, 1f));
            }
        }

        foreach (((int x, int y), CellId id) in ids)
        {
            if (ids.TryGetValue((x + 1, y), out CellId e))
                b.AddBoth(id, e, NavEdgeType.Walk);
            if (ids.TryGetValue((x, y + 1), out CellId n))
                b.AddBoth(id, n, NavEdgeType.Walk);
        }

        NavGraph g = b.Build();
        var corridor = new List<CellId> { ids[(0, 3)], ids[(0, 2)], ids[(0, 1)], ids[(1, 1)], ids[(2, 1)], ids[(3, 1)], ids[(3, 0)] };
        List<PathCorner> Funnelled(ClearanceClass cls, PathSmootherMemo? memo)
        {
            var corners = new List<PathCorner>();
            PathSmoother.Funnel(g, corridor, g.Cell(corridor[0]).Centre, g.Cell(corridor[^1]).Centre, corners, cls, memo);
            return corners;
        }

        var memo = new PathSmootherMemo();
        List<PathCorner> crouched = Funnelled(ClearanceClass.Crouch, memo);
        List<PathCorner> stood = Funnelled(ClearanceClass.Stand, memo);
        Assert.Equal(Funnelled(ClearanceClass.Stand, null), stood);
        Assert.NotEqual(crouched, stood);
    }

    /// <summary>A long game keeps no more than <see cref="PathSmootherMemo.Limit"/> answers of a kind: past it that kind is forgotten.</summary>
    [Fact]
    public void TheMemoForgetsPastItsLimit()
    {
        var (g, ids) = PathSmootherTests.Plan16Hops(Rooms, []);
        var memo = new PathSmootherMemo(16);
        var unbounded = new PathSmootherMemo(int.MaxValue);
        int most = 0;
        foreach (((int, int) from, (int, int) to) in Pairs(ids))
        {
            Walk(g, ids[from], ids[to], memo);
            Walk(g, ids[from], ids[to], unbounded);
            most = Math.Max(most, memo.Count);
        }

        Assert.True(unbounded.Count > 4 * 16 * 2, $"{unbounded.Count} answers asked");
        Assert.InRange(most, 16, 3 * 16);
    }

    /// <summary>Open floor 30 by 10 cells of 16 u, a post at x 160..176, y 32..48.</summary>
    private static NavGraph OpenWithAPost() => PathSmootherMarginTests.Grid(30, 10, _ => 0f, (10, 2)).Graph;

    private static int Shortcut(NavGraph g, AiVector from, PathSmootherMemo? memo)
    {
        var corners = new List<PathCorner> { new(from, NavEdgeType.Walk), new(new AiVector(200f, 140f, 0f), NavEdgeType.Walk), new(new AiVector(408f, 72f, 0f), NavEdgeType.Walk) };
        PathSmoother.Shortcut(g, ClearanceClass.Stand, new NavObstacleState(0), corners, memo);
        return corners.Count;
    }

    /// <summary>
    /// The margin from where the bot stands is asked once a cell: a line from (16.5 50) passing the post 10.5 u off is
    /// refused, and from (25.5 56) in the same cell, a line 14 u off it that is taken asked alone, the memo answers as first
    /// asked there; from (34.5 56), a cell on, it is asked again and taken. (Each line is walkable: a line through a cell's
    /// corner between two of its 4 u samples is not.)
    /// </summary>
    [Fact]
    public void TheMarginFromTheBotsPlaceIsAskedOnceACell()
    {
        NavGraph g = OpenWithAPost();
        var memo = new PathSmootherMemo();
        int[] got = [Shortcut(g, new AiVector(16.5f, 50f, 0f), null), Shortcut(g, new AiVector(25.5f, 56f, 0f), null), Shortcut(g, new AiVector(34.5f, 56f, 0f), null),
                     Shortcut(g, new AiVector(16.5f, 50f, 0f), memo), Shortcut(g, new AiVector(25.5f, 56f, 0f), memo), Shortcut(g, new AiVector(34.5f, 56f, 0f), memo)];
        Assert.Equal([3, 2, 2, 3, 3, 2], got);
    }

    /// <summary>A squared hop's leg from a corner past the bot's own place is the same every tick: the second squaring answers it from the memo, and squares the same.</summary>
    [Fact]
    public void ASquaredHopsLegPastTheBotIsRemembered()
    {
        var (g, _) = PathSmootherTests.Plan16Hops([.. Enumerable.Repeat(".....  ........", 8)], [((7, 4), (4, 4))]);
        List<PathCorner> Corners() =>
        [
            new(new AiVector(230f, 120f, 0f), NavEdgeType.Walk),
            new(new AiVector(200f, 104f, 0f), NavEdgeType.Walk),
            new(new AiVector(120f, 56f, 0f), NavEdgeType.Walk),
            new(new AiVector(72f, 56f, 0f), NavEdgeType.Door),
        ];
        List<PathCorner> plain = Corners();
        PathSmoother.SquareHops(g, ClearanceClass.Stand, new NavObstacleState(0), plain);
        var memo = new PathSmootherMemo();
        List<PathCorner> first = Corners(), second = Corners();
        PathSmoother.SquareHops(g, ClearanceClass.Stand, new NavObstacleState(0), first, memo);
        long hits = memo.Hits;
        PathSmoother.SquareHops(g, ClearanceClass.Stand, new NavObstacleState(0), second, memo);
        Assert.Equal(new AiVector(160f, 56f, 0f), plain[2].Point);
        Assert.Equal(plain, first);
        Assert.Equal(plain, second);
        Assert.Equal(hits + 1, memo.Hits);
    }
}
