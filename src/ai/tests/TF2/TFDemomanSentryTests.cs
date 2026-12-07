using SourceSharp.Ai.Server;
using SourceSharp.Ai.TF2.Jump;
using SourceSharp.Ai.TF2.Knowledge;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using SourceSharp.Shared;
using TF2.Shared;
using Xunit;
using static SourceSharp.Ai.Tests.TF2.TFDemomanTests;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The Demoman's sentry kill as stock's TFBot plays it (TFDemomanSentry.cs: <c>CTFBotDestroyEnemySentry</c>,
/// <c>CTFBotStickybombSentrygun</c>): the aim by a simulated impact within 75 u, traced; the corner stand out of the sentry's
/// sight; the opportunistic uncharged shot within 1,500 u; the hold on the launcher's own charge bar; the detonation once
/// three are out and all rest; the leftovers detonated at the end.
/// </summary>
public sealed class TFDemomanSentryTests
{
    private static WeaponFacts StickyFacts => Weapons.All.First(w => w.Kind == Stickies);

    private static readonly AiVector Eye = new(0f, 0f, 68f);

    /// <summary>The elevation, in degrees, of a look from <paramref name="from"/>.</summary>
    private static float ElevationOf(AiVector from, AiVector look)
    {
        AiVector d = look - from;
        return MathF.Atan2(d.Z, MathF.Sqrt((d.X * d.X) + (d.Y * d.Y))) * 180f / MathF.PI;
    }

    private static AiVector? LandsAt(AiVector middle, float charge, float elevation)
    {
        WeaponFacts own = StickyFacts;
        return TFDemomanSentryKill.Impact(Eye, 0f, elevation, TFDemomanSentryKill.SpeedAt(charge), in own, TFKnowledge.GrenadeDrag, middle.Z);
    }

    /// <summary>
    /// The aim onto a sentry 800 u off is uncharged and the flattest that lands: its simulated impact is within 75 u of the
    /// sentry's middle, and one degree flatter is not.
    /// </summary>
    [Fact]
    public void TheAimIsTheFlattestUnchargedOneThatLands()
    {
        AiVector middle = new(800f, 0f, TFDemomanSentryKill.MiddleUp);
        WeaponFacts own = StickyFacts;
        (float charge, AiVector look) = TFDemomanSentryKill.Aim(Eye, middle, in own, TFKnowledge.GrenadeDrag, uncharged: false, _ => true)!.Value;
        float e = MathF.Round(ElevationOf(Eye, look));
        Assert.Equal(0f, charge);
        Assert.True(LandsAt(middle, 0f, e)!.Value.DistanceTo(middle) <= TFDemomanSentryKill.AimRadius);
        Assert.False(LandsAt(middle, 0f, e - 1f) is { } flatter && flatter.DistanceTo(middle) <= TFDemomanSentryKill.AimRadius);
    }

    /// <summary>
    /// Past an uncharged sticky's reach (1,600 u) the aim takes the least charge that lands: none uncharged, a charged one
    /// otherwise, and nothing a step of charge less lands at any elevation.
    /// </summary>
    [Fact]
    public void PastATapsReachTheAimTakesTheLeastCharge()
    {
        AiVector middle = new(1600f, 0f, TFDemomanSentryKill.MiddleUp);
        WeaponFacts own = StickyFacts;
        Assert.Null(TFDemomanSentryKill.Aim(Eye, middle, in own, TFKnowledge.GrenadeDrag, uncharged: true, _ => true));
        (float charge, _) = TFDemomanSentryKill.Aim(Eye, middle, in own, TFKnowledge.GrenadeDrag, uncharged: false, _ => true)!.Value;
        Assert.True(charge > 0f);
        float less = charge - TFDemomanSentryKill.ChargeStep;
        for (float e = TFDemomanSentryKill.LowestDeg; e <= TFDemomanSentryKill.HighestDeg; e += TFDemomanSentryKill.ElevationStepDeg)
            Assert.False(LandsAt(middle, less, e) is { } hit && hit.DistanceTo(middle) <= TFDemomanSentryKill.AimRadius, $"{less} at {e} lands");
    }

    /// <summary>An impact whose line to the sentry's middle is not clear (the trace) is no aim.</summary>
    [Fact]
    public void AnUntracedImpactIsNoAim()
    {
        WeaponFacts own = StickyFacts;
        Assert.Null(TFDemomanSentryKill.Aim(Eye, new AiVector(800f, 0f, 33f), in own, TFKnowledge.GrenadeDrag, uncharged: false, _ => false));
    }

    /// <summary>A sight table where the sentry sees exactly the cells along +x past <paramref name="wallX"/>.</summary>
    private sealed class WallSight(NavGraph graph, float wallX) : ICellSight
    {
        public float Range => 3000f;

        public bool Visible(int a, int b) => graph.Cell(b).Centre.X > wallX && graph.Cell(a).Centre.X > wallX;

        public float Exposure(int cell) => 0.5f;
    }

    /// <summary>
    /// The corner stand: from a cell well behind a wall that hides the sentry, the first cell beside the sentry's fire, itself
    /// out of it: out of its sight, one step from where it sees.
    /// </summary>
    [Fact]
    public void TheCornerStandIsOneStepOutOfTheSentrysFire()
    {
        NavGraph g = TFField.Floor();
        const float wall = 1500f;
        var sight = new WallSight(g, wall);
        AiVector sentryAt = new(2000f, 256f, 0f);
        int from = g.FindCell(new AiVector(200f, 256f, 0f)).Index, sentry = g.FindCell(sentryAt).Index;
        int stand = TFDemomanSentryKill.CornerStand(g, sight, from, sentry, sentryAt, TFKnowledge.SentryRange);
        Assert.True(stand >= 0);
        bool Fire(int c) => g.Cell(c).Centre.DistanceTo(sentryAt) < TFKnowledge.SentryRange && sight.Visible(sentry, c);
        Assert.False(Fire(stand));
        Assert.Contains(g.EdgesFrom(stand).ToArray(), e => Fire(e.To));
    }

    /// <summary>
    /// The stand is found however many cells lie before the fire (stock's search has no reach): on a field of 16 u cells (256 x 48)
    /// the search from x 200 passes about 8,000 cells before the wall at 2,700, past the old cap of 6,000.
    /// </summary>
    [Fact]
    public void TheCornerStandIsFoundAcrossFineCells()
    {
        const float size = 16f;
        const int length = 256, width = 48;
        var b = new NavGraphBuilder();
        var ids = new CellId[length, width];
        for (int x = 0; x < length; x++)
        {
            for (int y = 0; y < width; y++)
                ids[x, y] = b.AddCell(new NavCell(x * size, y * size, (x + 1) * size, (y + 1) * size, 0f, ClearanceClasses.Stand | ClearanceClasses.Crouch, NavCellFlags.None, 1f));
        }

        for (int x = 0; x < length; x++)
        {
            for (int y = 0; y < width; y++)
            {
                if (x + 1 < length)
                    b.AddBoth(ids[x, y], ids[x + 1, y], NavEdgeType.Walk);
                if (y + 1 < width)
                    b.AddBoth(ids[x, y], ids[x, y + 1], NavEdgeType.Walk);
            }
        }

        NavGraph g = b.Build();
        var sight = new WallSight(g, 2700f);
        AiVector sentryAt = new(3500f, 384f, 0f);
        int stand = TFDemomanSentryKill.CornerStand(g, sight, g.FindCell(new AiVector(200f, 384f, 0f)).Index, g.FindCell(sentryAt).Index, sentryAt, TFKnowledge.SentryRange);
        Assert.True(stand >= 0 && g.Cell(stand).Centre.X < 2700f && g.Cell(stand).Centre.X > 2650f, $"stand at {(stand >= 0 ? g.Cell(stand).Centre : default)}");
    }

    /// <summary>A sight table whose near answers stop at 1,024 u and whose long-line pass sees every pair: the sentry's 1,100 u range spans both.</summary>
    private sealed class ShortNearSight(NavGraph graph) : ICellSight, SourceSharp.Ai.Server.Nav.ILongSight
    {
        public float Range => 1024f;

        public float LongRange => 3000f;

        public bool Visible(int a, int b) => graph.Cell(a).Centre.DistanceTo(graph.Cell(b).Centre) <= Range;

        public bool VisibleFar(int a, int b) => true;

        public float Exposure(int cell) => 0.5f;
    }

    /// <summary>
    /// A cell 1,088 u from the sentry, past the near table's 1,024 u and inside the 1,100 u range, is in its fire by the long-line pass;
    /// one 1,152 u off is not.
    /// </summary>
    [Fact]
    public void TheFireReachesTheRangePastTheNearTable()
    {
        NavGraph g = TFField.Floor();
        var sight = new ShortNearSight(g);
        AiVector sentryAt = new(2080f, 288f, 0f);
        int gun = g.FindCell(sentryAt).Index;
        int inside = g.FindCell(new AiVector(1000f, 288f, 0f)).Index, outside = g.FindCell(new AiVector(940f, 288f, 0f)).Index;
        Assert.Equal((true, false), (TFDemomanSentryKill.InFire(g, sight, gun, sentryAt, TFKnowledge.SentryRange, inside),
                                     TFDemomanSentryKill.InFire(g, sight, gun, sentryAt, TFKnowledge.SentryRange, outside)));
    }

    /// <summary>A strip of 64 u cells along x whose one way past x 640 is a double jump (cell 9 to 10): the rest walks.</summary>
    private static NavGraph JumpStrip()
    {
        var b = new NavGraphBuilder();
        var ids = new CellId[40];
        for (int x = 0; x < 40; x++)
            ids[x] = b.AddCell(new NavCell(x * 64f, 0f, (x + 1) * 64f, 64f, 0f, ClearanceClasses.Stand | ClearanceClasses.Crouch, NavCellFlags.None, 1f));
        for (int x = 0; x + 1 < 40; x++)
            b.AddBoth(ids[x], ids[x + 1], x == 9 ? NavEdgeType.DoubleJump : NavEdgeType.Walk);
        return b.Build();
    }

    /// <summary>
    /// A stand past a double jump is not taken by a bot that walks (the band spot's walking edges); with every edge it is (the control).
    /// </summary>
    [Fact]
    public void WalkingOnlyTheStandPastADoubleJumpIsNotTaken()
    {
        NavGraph g = JumpStrip();
        var sight = new WallSight(g, 1500f);
        AiVector sentryAt = new(2400f, 32f, 0f);
        int from = g.FindCell(new AiVector(32f, 32f, 0f)).Index, gun = g.FindCell(sentryAt).Index;
        int any = TFDemomanSentryKill.CornerStand(g, sight, from, gun, sentryAt, TFKnowledge.SentryRange, out _);
        int walking = TFDemomanSentryKill.CornerStand(g, sight, from, gun, sentryAt, TFKnowledge.SentryRange, out _, walkOnly: true);
        Assert.Equal((true, -1), (any >= 0, walking));
    }

    /// <summary>The same with the double jump inside the gun's range (x 640, the gun at x 1,400 behind a wall at 1,000): walking, no stand.</summary>
    [Fact]
    public void WalkingOnlyADoubleJumpInTheRangeIsNotCrossed()
    {
        NavGraph g = JumpStrip();
        var sight = new WallSight(g, 1000f);
        AiVector sentryAt = new(1400f, 32f, 0f);
        int from = g.FindCell(new AiVector(32f, 32f, 0f)).Index, gun = g.FindCell(sentryAt).Index;
        Assert.True(sentryAt.X - 640f < TFKnowledge.SentryRange, "the stimulus: the jump is inside the range");
        int any = TFDemomanSentryKill.CornerStand(g, sight, from, gun, sentryAt, TFKnowledge.SentryRange, out _);
        int walking = TFDemomanSentryKill.CornerStand(g, sight, from, gun, sentryAt, TFKnowledge.SentryRange, out _, walkOnly: true);
        Assert.Equal((true, -1), (any >= 0, walking));
    }

    /// <summary>A refused cell is no stand: refusing the first, another is taken, and the way to it is filled from his own cell.</summary>
    [Fact]
    public void ARefusedStandIsPassedAndTheWayIsFilled()
    {
        NavGraph g = TFField.Floor();
        var sight = new WallSight(g, 1500f);
        AiVector sentryAt = new(2000f, 256f, 0f);
        int from = g.FindCell(new AiVector(200f, 256f, 0f)).Index, gun = g.FindCell(sentryAt).Index;
        int first = TFDemomanSentryKill.CornerStand(g, sight, from, gun, sentryAt, TFKnowledge.SentryRange, out _);
        var route = new List<int>();
        int next = TFDemomanSentryKill.CornerStand(g, sight, from, gun, sentryAt, TFKnowledge.SentryRange, out _, c => c == first, route: route);
        Assert.True(first >= 0 && next >= 0 && next != first, $"first {first}, next {next}");
        Assert.Equal((from, next), (route[0], route[^1]));
    }

    /// <summary>
    /// A strip of 40 cells <paramref name="size"/> wide along x, cells 20 on at <paramref name="lowerZ"/>, joined by <paramref name="kind"/>
    /// one way from cell 19 to 20 (both ways for a walk), by walks elsewhere.
    /// </summary>
    private static NavGraph StepStrip(NavEdgeType kind, float lowerZ, float size = 64f)
    {
        var b = new NavGraphBuilder();
        var ids = new CellId[40];
        for (int x = 0; x < 40; x++)
            ids[x] = b.AddCell(new NavCell(x * size, 0f, (x + 1) * size, size, x >= 20 ? lowerZ : 0f, ClearanceClasses.Stand | ClearanceClasses.Crouch, NavCellFlags.None, 1f));
        for (int x = 0; x + 1 < 40; x++)
        {
            if (x == 19 && kind != NavEdgeType.Walk)
                b.AddEdge(ids[x], ids[x + 1], kind);
            else
                b.AddBoth(ids[x], ids[x + 1], NavEdgeType.Walk);
        }

        return b.Build();
    }

    /// <summary>A step into the fire that is a drop is no peek (no way back up): with the fire's edge at a drop, no stand; at a walk, one.</summary>
    [Fact]
    public void ADropIntoTheFireIsNoPeek()
    {
        AiVector sentryAt = new(1900f, 32f, 0f);
        int Stand(NavEdgeType kind)
        {
            NavGraph g = StepStrip(kind, 0f);
            return TFDemomanSentryKill.CornerStand(g, new WallSight(g, 1280f), g.FindCell(new AiVector(32f, 32f, 0f)).Index, g.FindCell(sentryAt).Index,
                                                   sentryAt, TFKnowledge.SentryRange, out _);
        }

        Assert.Equal((true, -1), (Stand(NavEdgeType.Walk) >= 0, Stand(NavEdgeType.Drop)));
    }

    /// <summary>Where the aim past cell 19 of a 16 u strip falls, coming from cell 18: 328 is 16 u past its middle, 312 its middle.</summary>
    private static float AimPast(NavGraph g) => TFDemomanSentryKill.OverAim(g, g.FindCell(new AiVector(312f, 8f, 1f)).Index, new AiVector(296f, 8f, 0f)).X;

    /// <summary>On the level the aim is 16 u past the cell's middle.</summary>
    [Fact]
    public void TheAimPastACellTakesALevelFloor() => Assert.Equal(328f, AimPast(StepStrip(NavEdgeType.Walk, 0f, 16f)), 0.01f);

    /// <summary>A floor a walk joins 12 u up (a ramp, a step) is the cell's floor too: the aim is 16 u past.</summary>
    [Fact]
    public void TheAimPastACellTakesARisingFloor() => Assert.Equal(328f, AimPast(StepStrip(NavEdgeType.Walk, 12f, 16f)), 0.01f);

    /// <summary>A floor 200 u below, though a walk joins it: the aim is the cell's middle (the floor's rule alone).</summary>
    [Fact]
    public void TheAimPastACellStopsAtAFloorBelow() => Assert.Equal(312f, AimPast(StepStrip(NavEdgeType.Walk, -200f, 16f)), 0.01f);

    /// <summary>A floor at the cell's height joined by a drop alone: the aim is the cell's middle (the edge's rule alone).</summary>
    [Fact]
    public void TheAimPastACellStopsAtADropEdge() => Assert.Equal(312f, AimPast(StepStrip(NavEdgeType.Drop, 0f, 16f)), 0.01f);

    /// <summary>The fire is a set of cells the gun sees (and its own); nothing else in range.</summary>
    private sealed class SetSight(Func<int, bool> seen) : ICellSight
    {
        public float Range => 3000f;

        public bool Visible(int a, int b) => seen(a) && seen(b);

        public float Exposure(int cell) => 0.5f;
    }

    /// <summary>
    /// Escaping the fire, the first cell out is a stand only with a walk back to its peek: on the 64 u strip with the fire cells 15 to 19
    /// and a drop from 19 to 20, from cell 19 the stand is cell 14 (walked back from), not 20 (dropped to).
    /// </summary>
    [Fact]
    public void EscapingTheStandHasAWalkBackToItsPeek()
    {
        NavGraph g = StepStrip(NavEdgeType.Drop, 0f);
        var sight = new SetSight(c => c is >= 15 and <= 19);
        AiVector gunAt = g.Cell(17).Centre;
        int stand = TFDemomanSentryKill.CornerStand(g, sight, 19, 17, gunAt, TFKnowledge.SentryRange, out int peek);
        Assert.Equal((14, 15), (stand, peek));
    }

    /// <summary>Escaping from the gun's own cell when it sees nothing else: with no peek on the gun, no stand; without the rule, one (the control).</summary>
    [Fact]
    public void EscapingNoPeekIsOnTheGun()
    {
        NavGraph g = TFField.Floor();
        var sight = new SetSight(_ => false);
        AiVector gunAt = new(2016f, 288f, 0f);
        int gun = g.FindCell(gunAt).Index;
        int any = TFDemomanSentryKill.CornerStand(g, sight, gun, gun, gunAt, TFKnowledge.SentryRange, out _);
        int ruled = TFDemomanSentryKill.CornerStand(g, sight, gun, gun, gunAt, TFKnowledge.SentryRange, out _, peekNotGun: true);
        Assert.Equal((true, -1), (any >= 0, ruled));
    }

    /// <summary>A Demoman with no stand (the sentry off the graph) asks again on a return to the walk, as stock's OnResume does (:805-808).</summary>
    [Fact]
    public void WithNoStandAReturnAsksAgain()
    {
        NavGraph g = TFField.Floor();
        var f = new TFField(weapons: Weapons, floor: g, sight: new WallSight(g, 1500f)) { Hud = StockKit() };
        AiVector at = new(600f, 256f, 0f), sentry = new(2400f, 900f, 0f);
        Verdicts(f, at, sentry, 2);
        Assert.Equal(1L, Counter(f, "demoman.sentry_no_corners"));
        for (int k = 0; k < 6; k++)
            f.StepSeeing(Holding(at), null, [Sentry(sentry)], null, Drawn(Enemy, at + new AiVector(-300f, 0f, 0f), TFField.Blue));
        Verdicts(f, at, sentry, 30);
        Assert.Equal(2L, Counter(f, "demoman.sentry_no_corners"));
    }

    /// <summary>
    /// A return keeps the stand only while a way to it stands: on the corridor field his stand east of the gun, taken from the corridor,
    /// back from a leave on the west floor (no way east but through the fire) a new one is drawn.
    /// </summary>
    [Fact]
    public void AReturnWithNoWayToTheStandDrawsAnother()
    {
        NavGraph g = TFSoldierPlayTests.Corridor();
        var f = new TFField(weapons: Weapons, floor: g, sight: new TFSoldierPlayTests.RangeSight(g)) { Hud = StockKit() };
        AiVector sentry = new(1700f, 224f, 0f), corridor = new(300f, 480f, 0f), west = new(300f, 224f, 0f);
        Verdicts(f, corridor, sentry, 2);
        Assert.Equal(1L, Counter(f, "demoman.sentry_corners"));
        for (int k = 0; k < 6; k++)
            f.StepSeeing(Holding(west), null, [Sentry(sentry)], null, Drawn(Enemy, west + new AiVector(-200f, 0f, 0f), TFField.Blue));
        Verdicts(f, west, sentry, 30);
        Assert.Equal(2L, Counter(f, "demoman.sentry_corners"));
    }

    /// <summary>A peek on the gun's own cell is left out before the draw: every index drawn names a peek elsewhere.</summary>
    [Fact]
    public void APeekOnTheGunIsLeftOutBeforeTheDraw()
    {
        NavGraph g = TFField.Floor();
        AiVector sentryAt = new(2016f, 288f, 0f);
        int gun = g.FindCell(sentryAt).Index, from = g.FindCell(new AiVector(200f, 288f, 0f)).Index;
        var sight = new RowSight(g, gun);
        int count = 0;
        TFDemomanSentryKill.CornerStand(g, sight, from, gun, sentryAt, TFKnowledge.SentryRange, out _, draw: n => { count = n; return 0; }, peekNotGun: true);
        Assert.True(count > 1, $"the stimulus: {count} approaches");
        for (int i = 0; i < count; i++)
        {
            int at = i;
            TFDemomanSentryKill.CornerStand(g, sight, from, gun, sentryAt, TFKnowledge.SentryRange, out int peek, draw: _ => at, peekNotGun: true);
            Assert.NotEqual(gun, peek);
        }
    }

    /// <summary>The gun sees only the floor's bottom row east of x 2,100 (and its own cell).</summary>
    private sealed class RowSight(NavGraph graph, int gun) : ICellSight
    {
        public float Range => 3000f;

        public bool Visible(int a, int b) => (a == gun && Seen(b)) || (b == gun && Seen(a));

        private bool Seen(int c) => graph.Cell(c).Centre.Y < 64f && graph.Cell(c).Centre.X > 2100f;

        public float Exposure(int cell) => 0.5f;
    }

    /// <summary>
    /// Each fire cell the search steps into adds one approach, the cell it stepped from (stock's search visits an area once, :398-401):
    /// with the fire a block whose corner cell has two cells beside it out of the fire, the approaches are the fire cells reached.
    /// </summary>
    [Fact]
    public void EachFireCellAddsOneApproach()
    {
        NavGraph g = TFField.Floor();
        AiVector sentryAt = new(2400f, 96f, 0f);
        var sight = new BlockSight(g);
        int gun = g.FindCell(sentryAt).Index, from = g.FindCell(new AiVector(200f, 288f, 0f)).Index;
        int count = 0;
        TFDemomanSentryKill.CornerStand(g, sight, from, gun, sentryAt, TFKnowledge.SentryRange, out _, draw: n => { count = n; return 0; });
        int edgeCells = 0;
        for (int c = 0; c < g.CellCount; c++)
        {
            if (!TFDemomanSentryKill.InFire(g, sight, gun, sentryAt, TFKnowledge.SentryRange, c))
                continue;
            edgeCells += g.EdgesFrom(c).ToArray().Any(e => !TFDemomanSentryKill.InFire(g, sight, gun, sentryAt, TFKnowledge.SentryRange, e.To)) ? 1 : 0;
        }

        Assert.Equal(edgeCells, count);
    }

    /// <summary>The gun sees the cells east of x 1,500 below y 256 (a block with a corner).</summary>
    private sealed class BlockSight(NavGraph graph) : ICellSight
    {
        public float Range => 3000f;

        public bool Visible(int a, int b) => In(a) && In(b);

        private bool In(int c) => graph.Cell(c).Centre.X > 1500f && graph.Cell(c).Centre.Y < 256f;

        public float Exposure(int cell) => 0.5f;
    }

    /// <summary>
    /// Every approach is weighed and one is drawn (stock's <c>RandomInt</c> over its approach areas): the draw is told how many, more
    /// than one here, and the first and the last drawn are different stands, each out of the fire and beside it.
    /// </summary>
    [Fact]
    public void TheStandIsDrawnAmongEveryApproach()
    {
        NavGraph g = TFField.Floor();
        var sight = new WallSight(g, 1500f);
        AiVector sentryAt = new(2000f, 256f, 0f);
        int from = g.FindCell(new AiVector(200f, 256f, 0f)).Index, gun = g.FindCell(sentryAt).Index;
        int count = 0;
        int first = TFDemomanSentryKill.CornerStand(g, sight, from, gun, sentryAt, TFKnowledge.SentryRange, out _, draw: n => { count = n; return 0; });
        int last = TFDemomanSentryKill.CornerStand(g, sight, from, gun, sentryAt, TFKnowledge.SentryRange, out int peek, draw: n => n - 1);
        bool Fire(int c) => TFDemomanSentryKill.InFire(g, sight, gun, sentryAt, TFKnowledge.SentryRange, c);
        Assert.True(count > 1 && first != last, $"{count} approaches, first {first}, last {last}");
        Assert.True(!Fire(last) && Fire(peek) && g.EdgesFrom(last).ToArray().Any(e => e.To == peek), $"last {g.Cell(last).Centre}");
    }

    /// <summary>The Demoman draws his stand on a stream of his own: over eight seeds the sentry gets more than one stand.</summary>
    [Fact]
    public void TheDemomansStandIsDrawnPerBot()
    {
        var goals = new HashSet<AiVector>();
        for (ulong seed = 1; seed <= 8; seed++)
        {
            NavGraph g = TFField.Floor();
            var f = new TFField(seed: seed, weapons: Weapons, floor: g, sight: new WallSight(g, 1500f)) { Hud = StockKit() };
            Verdicts(f, new AiVector(600f, 256f, 0f), new AiVector(2400f, 256f, 0f), 2);
            goals.Add(f.Decider.Doing.Goal);
        }

        Assert.True(goals.Count > 1, $"{goals.Count} stand(s)");
    }

    /// <summary>Starting inside the sentry's fire, the stand is the first cell out of it.</summary>
    [Fact]
    public void FromInsideTheFireTheStandIsTheFirstCellOut()
    {
        NavGraph g = TFField.Floor();
        var sight = new WallSight(g, 1500f);
        AiVector sentryAt = new(2000f, 256f, 0f);
        int from = g.FindCell(new AiVector(1700f, 256f, 0f)).Index;
        int stand = TFDemomanSentryKill.CornerStand(g, sight, from, g.FindCell(sentryAt).Index, sentryAt, TFKnowledge.SentryRange);
        Assert.True(stand >= 0 && g.Cell(stand).Centre.X < 1500f, $"stand at {(stand >= 0 ? g.Cell(stand).Centre : default)}");
    }

    // ------------------------------------------------------------------ the flight through the level's solids

    /// <summary>A level of 32 u columns over x -200..2800, y -400..400: a floor at 0 and a ceiling at <paramref name="ceiling"/> everywhere.</summary>
    private static VoxelColumns Level(float ceiling)
        => VoxelColumns.Of(-200f, -400f, 32f, 100, 25, (_, _) => [new FreeSpan(0f, ceiling)]);

    /// <summary>
    /// An uncharged sticky reaches a sentry 800 u off only on a lob: under an open sky the opportunistic aim is found; under a
    /// ceiling 120 u up the lob meets the ceiling and falls short, and none is.
    /// </summary>
    [Fact]
    public void AnArcThroughACeilingIsRefused()
    {
        WeaponFacts own = StickyFacts;
        AiVector middle = new(800f, 0f, 33f);
        Assert.NotNull(TFDemomanSentryKill.AimThrough(Level(2000f), Eye, middle, in own, TFKnowledge.GrenadeDrag, uncharged: true));
        Assert.Null(TFDemomanSentryKill.AimThrough(Level(120f), Eye, middle, in own, TFKnowledge.GrenadeDrag, uncharged: true));
    }

    /// <summary>
    /// With the sky open (a ceiling at 2,000 u), an aim is taken whose flight, through the level, first meets its solid within
    /// 75 u of the sentry's middle with a free line from the middle to it.
    /// </summary>
    [Fact]
    public void AClearArcIsTaken()
    {
        WeaponFacts own = StickyFacts;
        VoxelColumns open = Level(2000f);
        AiVector middle = new(800f, 0f, 33f);
        (float charge, AiVector look) = TFDemomanSentryKill.AimThrough(open, Eye, middle, in own, TFKnowledge.GrenadeDrag, uncharged: false)!.Value;
        AiVector hit = TFDemomanSentryKill.Flown(open, Eye, look, TFDemomanSentryKill.SpeedAt(charge), in own, TFKnowledge.GrenadeDrag)!.Value;
        Assert.True(hit.DistanceTo(middle) <= TFDemomanSentryKill.AimRadius, $"hit {hit}");
        Assert.True(TFDemomanSentryKill.LineFree(open, middle, hit));
    }

    /// <summary>
    /// Stock's trace from the sentry's middle to the impact: with no free line from the middle to any impact (here the middle
    /// is boxed in by a column of solid round it), no aim is taken, though impacts land within 75 u of it.
    /// </summary>
    [Fact]
    public void AnImpactWithNoFreeLineToTheMiddleIsNotTaken()
    {
        VoxelColumns boxed = VoxelColumns.Of(-200f, -400f, 32f, 100, 25, (x, y) =>
        {
            float cx = -200f + (32f * x) + 16f, cy = -400f + (32f * y) + 16f;
            return cx is > 800f and < 832f && MathF.Abs(cy) < 20f ? [] : [new FreeSpan(0f, 2000f)];
        });
        WeaponFacts own = StickyFacts;
        Assert.Null(TFDemomanSentryKill.AimThrough(boxed, Eye, new AiVector(816f, 0f, 33f), in own, TFKnowledge.GrenadeDrag, uncharged: false));
    }

    /// <summary>
    /// Stock's yaw spread finds an arc past a corner's edge: a wall from the floor to a 200 u ceiling at x 472..536 on the
    /// line to a sentry 600 u off and to its right (y up to 16) blocks the direct yaw (the hull leaves 8 u right of the eye);
    /// an arc a few degrees left passes its edge and still lands within 75 u. One is taken, off the direct yaw.
    /// </summary>
    [Fact]
    public void TheYawSpreadFindsAnArcPastAWall()
    {
        VoxelColumns walled = VoxelColumns.Of(-200f, -400f, 32f, 100, 25, (x, y) =>
        {
            float cx = -200f + (32f * x) + 16f, cy = -400f + (32f * y);
            return cx is > 470f and < 550f && cy < 0f ? [] : [new FreeSpan(0f, 200f)];
        });
        WeaponFacts own = StickyFacts;
        AiVector middle = new(600f, 0f, 33f);
        (_, AiVector look) = TFDemomanSentryKill.AimThrough(walled, Eye, middle, in own, TFKnowledge.GrenadeDrag, uncharged: false)!.Value;
        Assert.True(MathF.Abs(look.Y - Eye.Y) > 1f, $"look {look}: the direct yaw");
    }

    /// <summary>
    /// The flight is stock's hull from the muzzle (16 forward, 8 right, 6 down of the eye, a 16 u box): standing behind cover
    /// that reaches 60 u, just under his eye (68 u), a 5° shot whose line from the eye clears the cover clips it at the
    /// muzzle and meets it by him; over open ground the same shot flies on.
    /// </summary>
    [Fact]
    public void AnArcThatClipsHisOwnCoverAtTheMuzzleMeetsIt()
    {
        VoxelColumns cover = VoxelColumns.Of(-200f, -400f, 32f, 100, 25, (x, _) => x is 6 or 7 ? [new FreeSpan(60f, 2000f)] : [new FreeSpan(0f, 2000f)]);
        WeaponFacts own = StickyFacts;
        AiVector look = Eye + (TFDemomanSentryKill.Direction(0f, 5f) * 500f);
        float speed = TFDemomanSentryKill.SpeedAt(0.5f);
        AiVector clipped = TFDemomanSentryKill.Flown(cover, Eye, look, speed, in own, TFKnowledge.GrenadeDrag)!.Value;
        AiVector open = TFDemomanSentryKill.Flown(Level(2000f), Eye, look, speed, in own, TFKnowledge.GrenadeDrag)!.Value;
        Assert.True(clipped.DistanceTo(Eye) < 40f, $"clipped {clipped}");
        Assert.True(open.DistanceTo(Eye) > 300f, $"open {open}");
        // Cover one column thick (x -8..24), a full charge: the hull begins in it, and a hull begun in a solid has met it
        // (stock's trace starts solid), though the first step would be clear of it.
        VoxelColumns thin = VoxelColumns.Of(-200f, -400f, 32f, 100, 25, (x, _) => x is 6 ? [new FreeSpan(60f, 2000f)] : [new FreeSpan(0f, 2000f)]);
        AiVector met = TFDemomanSentryKill.Flown(thin, Eye, look, TFDemomanSentryKill.SpeedAt(1f), in own, TFKnowledge.GrenadeDrag)!.Value;
        Assert.True(met.DistanceTo(Eye) < 40f, $"met {met}");
    }

    /// <summary>
    /// The hull leaves 8 u to the right of the eye (stock assumes no flipped viewmodel): a wall along his right side, 8 u off
    /// his eye, meets a shot straight along it at the muzzle; the same wall 8 u off on his left does not.
    /// </summary>
    [Fact]
    public void TheHullLeavesEightUnitsRightOfTheEye()
    {
        VoxelColumns Walled(bool right) => VoxelColumns.Of(-200f, -200f, 8f, 200, 50, (_, y) =>
        {
            float bottom = -200f + (8f * y);
            return (right ? bottom < -8f : bottom >= 8f) ? [] : [new FreeSpan(0f, 2000f)];
        });
        WeaponFacts own = StickyFacts;
        AiVector look = Eye + (TFDemomanSentryKill.Direction(0f, 5f) * 500f);
        float speed = TFDemomanSentryKill.SpeedAt(0.5f);
        AiVector onRight = TFDemomanSentryKill.Flown(Walled(true), Eye, look, speed, in own, TFKnowledge.GrenadeDrag)!.Value;
        AiVector onLeft = TFDemomanSentryKill.Flown(Walled(false), Eye, look, speed, in own, TFKnowledge.GrenadeDrag)!.Value;
        Assert.True(onRight.DistanceTo(Eye) < 40f, $"right {onRight}");
        Assert.True(onLeft.DistanceTo(Eye) > 300f, $"left {onLeft}");
    }

    /// <summary>
    /// The search's prune is exact: over every look of the grid and three charges, through an open level and a walled one, a
    /// flight given the sentry's middle ends where the unpruned flight ends whenever that is within 75 u of the middle, and is
    /// given up (null) only when the unpruned one ends farther; and it gives up some (the yaws wide of the middle, the lobs
    /// flying over, the throws going back).
    /// </summary>
    [Fact]
    public void TheSearchsPruneGivesUpOnlyArcsThatCannotLand()
    {
        WeaponFacts own = StickyFacts;
        VoxelColumns walled = VoxelColumns.Of(-200f, -400f, 32f, 100, 25, (x, y) =>
        {
            float cx = -200f + (32f * x) + 16f, cy = -400f + (32f * y);
            return cx is > 470f and < 550f && cy < 0f ? [] : [new FreeSpan(0f, 200f)];
        });
        int pruned = 0, landed = 0, landedBehind = 0;
        // A sentry 600 u ahead, and one just behind him, which the steepest lobs reach falling back.
        foreach ((VoxelColumns level, AiVector middle) in new[] { (Level(2000f), new AiVector(600f, 0f, 33f)), (walled, new AiVector(600f, 0f, 33f)),
                                                                  (Level(2000f), new AiVector(-40f, 0f, 33f)) })
        {
            foreach (float charge in new[] { 0f, 0.5f, 1f })
            {
                for (float yaw = -30f; yaw <= 30f; yaw += 5f)
                {
                    for (float e = -30f; e <= 85f; e += 2f)
                    {
                        AiVector look = Eye + (TFDemomanSentryKill.Direction(yaw, e) * 500f);
                        float speed = TFDemomanSentryKill.SpeedAt(charge);
                        AiVector? full = TFDemomanSentryKill.Flown(level, Eye, look, speed, in own, TFKnowledge.GrenadeDrag);
                        AiVector? cut = TFDemomanSentryKill.Flown(level, Eye, look, speed, in own, TFKnowledge.GrenadeDrag, middle);
                        bool lands = full is { } h && h.DistanceTo(middle) <= TFDemomanSentryKill.AimRadius;
                        if (lands)
                        {
                            landed++;
                            if (middle.X < 0f)
                                landedBehind++;
                            Assert.Equal(full, cut);
                        }
                        else if (cut is null)
                            pruned++;
                        else
                            Assert.Equal(full, cut);
                    }
                }
            }
        }

        Assert.True(landed > 0 && pruned > 0 && landedBehind > 0, $"landed {landed} ({landedBehind} behind), pruned {pruned}");
    }

    /// <summary>A level the decider is handed through its jump advisor.</summary>
    private sealed class LevelJumps(VoxelColumns columns) : IJumpAdvisor
    {
        public JumpPlan? Advise(in JumpStretchAsk ask) => null;

        public VoxelColumns? Columns => columns;
    }

    /// <summary>
    /// In a game, the aim flies through the level the jump advisor serves: 800 u from a sentry in sight, the opportunistic
    /// (uncharged) shot begins the kill under an open sky; under a ceiling 120 u up its lob is refused and the kill begins by
    /// the line of fire instead.
    /// </summary>
    [Theory]
    [InlineData(120f, 0L)]
    [InlineData(2000f, 1L)]
    public void TheOpportunisticShotFliesThroughTheLevelItIsServed(float ceiling, long opportunistic)
    {
        var f = new TFField(weapons: Weapons, jumps: new LevelJumps(Level(ceiling))) { Hud = StockKit() };
        AiVector at = new(0f, 0f, 0f), sentry = new(800f, 0f, 0f);
        for (int n = 0; n < 3; n++)
            f.StepSeeing(Holding(at), null, [Sentry(sentry)]);
        Assert.Equal(opportunistic, Counter(f, "demoman.sentry_opportunistic"));
        Assert.True(IsLaying(f.Decider.Doing.Verdict), f.Decider.Doing.Verdict);
    }

    /// <summary>
    /// The opportunistic shot is stock's (tf_bot_destroy_enemy_sentry.cpp:660-664): at the sentry as he knows it, seen or
    /// remembered. Seen once from 2,000 u (past the shot's 1,500 u), then out of view from 800 u, an uncharged aim through
    /// the open level begins the kill where he stands.
    /// </summary>
    [Fact]
    public void TheOpportunisticShotNeedsTheSentryKnownNotInSight()
    {
        var f = new TFField(weapons: Weapons, jumps: new LevelJumps(Level(2000f))) { Hud = StockKit() };
        AiVector sentry = new(800f, 0f, 0f);
        f.StepSeeing(Holding(new AiVector(-1200f, 0f, 0f)), null, [Sentry(sentry)]);
        Assert.Equal(0L, Counter(f, "demoman.sentry_opportunistic"));
        for (int n = 0; n < 3; n++)
            f.StepSeeing(Holding(new AiVector(0f, 0f, 0f)), null, []);
        Assert.Equal(1L, Counter(f, "demoman.sentry_opportunistic"));
        Assert.True(IsLaying(f.Decider.Doing.Verdict), f.Decider.Doing.Verdict);
    }

    // ------------------------------------------------------------------ the play

    private static SelfState Holding(AiVector at, int clip = 8) => Self(at, Stickies, clip);

    /// <summary>Decides at <paramref name="at"/> with the sentry at <paramref name="sentry"/> in the view: the verdicts.</summary>
    private static string[] Verdicts(TFField f, AiVector at, AiVector sentry, int decides)
        => [.. Enumerable.Range(0, decides).Select(_ =>
        {
            f.StepSeeing(Holding(at), null, [Sentry(sentry)]);
            return f.Decider.Doing.Verdict;
        })];

    /// <summary>
    /// The opportunistic shot reaches no further than 1,500 u from the eye: from a ledge 800 u over a sentry, 1,200 u off flat
    /// (1,440 u from the eye) an uncharged aim begins the kill where he stands; 1,400 u off flat (1,610 u) he walks on.
    /// </summary>
    [Fact]
    public void TheOpportunisticShotReachesNoFurtherThan1500()
    {
        string First(float flat)
        {
            TFField f = Demo();
            return Verdicts(f, Mid + new AiVector(0f, 0f, 800f), Mid + new AiVector(flat, 0f, 0f), 1)[0];
        }

        Assert.Equal(("stickies at a sentry", "to a sentry's stand"), (First(1200f), First(1400f)));
    }

    /// <summary>
    /// Laying at a sentry 950 u off and 300 u up (a tap cannot climb onto it, so the aim is charged): the trigger is held while
    /// the HUD's charge bar has not begun (the launcher's refire or draw) or is short of the aim's charge, and let go once it
    /// reaches it, whatever the bot's own clock says.
    /// </summary>
    [Fact]
    public void TheChargeIsLetGoOnTheLaunchersOwnBar()
    {
        TFField f = Demo();
        AiVector sentry = Mid + new AiVector(950f, 0f, 300f);
        IntentCommand last = default;
        for (int n = 0; n < 12 && f.Decider.Doing.Verdict != "charging a sticky at a sentry"; n++)
            last = f.StepSeeing(Holding(Mid), null, [Sentry(sentry)]);
        Assert.Equal("charging a sticky at a sentry", f.Decider.Doing.Verdict);
        // The bar has not begun for many decides (a long refire): the trigger stays held.
        for (int n = 0; n < 15; n++)
        {
            last = f.StepSeeing(Holding(Mid), null, [Sentry(sentry)]);
            Assert.Equal((ActionKind.Fire, FireStyle.Spray), (last.Action.Kind, last.Action.Style));
        }

        f.Hud = StockKit(new TFMeter(TFDemomanMeters.LauncherCharge, 0.05f));
        last = f.StepSeeing(Holding(Mid), null, [Sentry(sentry)]);
        Assert.Equal(ActionKind.Fire, last.Action.Kind);   // begun, short of the charge
        f.Hud = StockKit(new TFMeter(TFDemomanMeters.LauncherCharge, 4f));
        last = f.StepSeeing(Holding(Mid), null, [Sentry(sentry)]);
        Assert.NotEqual(ActionKind.Fire, last.Action.Kind);   // reached it: let go
    }

    /// <summary>
    /// An uncharged shot (a sentry 800 u off, level) waits for the launcher's bar to begin: with the bar at 0 the trigger
    /// stays held decide after decide (the refire, the draw), and it is let go the decide after the bar shows a charge begun.
    /// </summary>
    [Fact]
    public void AnUnchargedShotWaitsForTheBarToBegin()
    {
        TFField f = Demo();
        AiVector sentry = Mid + new AiVector(800f, 0f, 0f);
        for (int n = 0; n < 12 && f.Decider.Doing.Verdict != "charging a sticky at a sentry"; n++)
            f.StepSeeing(Holding(Mid), null, [Sentry(sentry)]);
        IntentCommand[] held = [.. Enumerable.Range(0, 6).Select(_ => f.StepSeeing(Holding(Mid), null, [Sentry(sentry)]))];
        Assert.All(held, i => Assert.Equal(ActionKind.Fire, i.Action.Kind));
        f.Hud = StockKit(new TFMeter(TFDemomanMeters.LauncherCharge, 0.09f));
        Assert.NotEqual(ActionKind.Fire, f.StepSeeing(Holding(Mid), null, [Sentry(sentry)]).Action.Kind);
    }

    /// <summary>
    /// The aim is searched again after he has moved from where it was found (stock: past 1 u): laying with an aim, he is
    /// moved 100 u aside, and a second aim is found; standing still, none is.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AfterAMoveTheAimIsSearchedAgain(bool moved)
    {
        AiVector sentry = Mid + new AiVector(800f, 0f, 0f);
        TFField f = Laying(sentry);
        long Aims() => f.Decider.ClassCounters().Single(p => p.Key == "demoman.sentry_aims").Value;
        // The first sticky let go on the bar (charging, the search waits), then the bar back at rest.
        f.Hud = StockKit(new TFMeter(TFDemomanMeters.LauncherCharge, 0.09f));
        f.StepSeeing(Holding(Mid), null, [Sentry(sentry)]);
        f.Hud = StockKit();
        long before = Aims();
        AiVector at = moved ? Mid + new AiVector(0f, 100f, 0f) : Mid;
        for (int n = 0; n < 3; n++)
            f.StepSeeing(Holding(at), null, [Sentry(sentry)]);
        Assert.Equal(moved ? before + 1 : before, Aims());
    }

    /// <summary>Laying at a sentry 800 u off for six decides (begun by the sentry in a clear line within 1,000 u).</summary>
    private static TFField Laying(AiVector sentry)
    {
        TFField f = Demo();
        string[] v = Verdicts(f, Mid, sentry, 6);
        Assert.Contains(v, x => x is "stickies at a sentry" or "charging a sticky at a sentry");
        return f;
    }

    /// <summary>
    /// The detonation is stock's: three of his stickies out and every one at rest, wherever they lie (here 400 u short of the
    /// sentry), detonate; one of the three still moving, nothing.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ThreeOutAndAllAtRestAreDetonated(bool allRest)
    {
        AiVector sentry = Mid + new AiVector(800f, 0f, 0f);
        TFField f = Laying(sentry);
        ThingFacts[] things = [Sentry(sentry), Own(301, Mid + new AiVector(400f, 0f, 0f)), Own(302, Mid + new AiVector(400f, 60f, 0f)),
                               Own(303, Mid + new AiVector(400f, -60f, 0f), allRest ? default : new AiVector(200f, 0f, 0f))];
        bool detonated = false;
        for (int n = 0; n < 20 && !detonated; n++)
            detonated = Detonates(f, f.StepSeeing(Holding(Mid, clip: 5), null, things));
        Assert.Equal(allRest, detonated);
    }

    /// <summary>
    /// An old set of four at rest when the laying begins (stickies out from before, by the sentry) is detonated first, as
    /// the old set (stock's OnStart), not as the kill's own three: no sentry detonation is counted and no seen-kill window
    /// opens for it.
    /// </summary>
    [Fact]
    public void AnOldSetOfFourIsDetonatedFirstAsTheOldSet()
    {
        TFField f = Demo();
        AiVector sentry = Mid + new AiVector(800f, 0f, 0f);
        ThingFacts[] old = [Own(401, sentry - new AiVector(60f, 0f, 0f)), Own(402, sentry - new AiVector(60f, 40f, 0f)),
                            Own(403, sentry - new AiVector(60f, -40f, 0f)), Own(404, sentry - new AiVector(90f, 0f, 0f))];
        // Out and armed before he sees the sentry.
        for (int n = 0; n < 12; n++)
            f.StepSeeing(Holding(Mid, clip: 4), null, old);
        bool detonated = false;
        for (int n = 0; n < 12 && !detonated; n++)
            detonated = Detonates(f, f.StepSeeing(Holding(Mid, clip: 4), null, [Sentry(sentry), .. old]));
        Dictionary<string, long> c = f.Decider.ClassCounters().ToDictionary(p => p.Key, p => p.Value);
        Assert.True(detonated);
        Assert.Equal((1L, 0L), (c["demoman.sentry_old_set_detonations"], c[TFDemomanClass.SentryDetonations]));
    }

    /// <summary>
    /// The seen kill counts only the laying's own detonation: an old set detonated as the kill begins, the sentry then gone
    /// from a view that would show it, counts no kill (the frozen batch's f6 kill was such a one). The game sends no
    /// building-destroyed notice to its clients' feeds, so the bot's sight is the only witness.
    /// </summary>
    [Fact]
    public void AnOldSetsDetonationCountsNoKill()
    {
        var f = new TFField(weapons: Weapons, sight: new FlatSight(true)) { Hud = StockKit() };
        AiVector sentry = Mid + new AiVector(800f, 0f, 0f);
        ThingFacts[] old = [Own(401, sentry - new AiVector(60f, 0f, 0f)), Own(402, sentry - new AiVector(60f, 40f, 0f)),
                            Own(403, sentry - new AiVector(60f, -40f, 0f))];
        for (int n = 0; n < 12; n++)
            f.StepSeeing(Holding(Mid, clip: 5), null, old);
        bool went = false;
        for (int n = 0; n < 12 && !went; n++)
            went = Detonates(f, f.StepSeeing(Holding(Mid, clip: 5), null, [Sentry(sentry), .. old]));
        Assert.True(went);
        for (int n = 0; n < 5; n++)
            f.StepSeeing(Holding(Mid, clip: 5), null, []);
        Assert.Equal(0L, Counter(f, TFDemomanClass.SentryKills));
    }

    /// <summary>
    /// Laying, a hit ends the kill (stock's OnInjured), and what he left out is detonated (stock's OnEnd): two armed stickies
    /// out, a hit, and the next decides detonate them; with no hit, two of the three he needs are not detonated.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheLeftoversOfAnEndedKillAreDetonated(bool hit)
    {
        AiVector sentry = Mid + new AiVector(800f, 0f, 0f);
        TFField f = Laying(sentry);
        ThingFacts[] things = [Sentry(sentry), Own(301, Mid + new AiVector(400f, 0f, 0f)), Own(302, Mid + new AiVector(400f, 60f, 0f))];
        for (int n = 0; n < 12; n++)
            f.StepSeeing(Holding(Mid, clip: 6), null, things);
        if (hit)
            f.Memory.Apply(AiEvent.Damaged(f.Bot, new Tick(f.Tick), Enemy, 30f, new AiVector(-1f, 0f, 0f), 0));
        bool detonated = false;
        for (int n = 0; n < 12 && !detonated; n++)
            detonated = Detonates(f, f.StepSeeing(Holding(Mid, clip: 6), null, things));
        Assert.Equal(hit, detonated);
    }

    /// <summary>
    /// The laying ends when its branch stops running (stock's OnSuspend): laying at a sentry, the enemy lifts his flag and
    /// the chase wins the tree; two decides on, he is no longer laying, and he fights the carrier in sight with a shot at
    /// him (or takes out the weapon to), where a laying that outlived its branch held the launcher on the sentry's aim.
    /// </summary>
    [Fact]
    public void AfterTheLayingsBranchStopsHeFightsAgain()
    {
        AiVector sentry = Mid + new AiVector(800f, 0f, 0f);
        TFField f = Laying(sentry);
        ObjectiveKnowledge lifted = TFField.Ctf(ObjectiveState.Carried, Mid - new AiVector(500f, 0f, 0f), redCarrier: Enemy.Slot);
        IntentCommand[] intents = [.. Enumerable.Range(0, 15).Select(_ => f.StepSeeing(Holding(Mid), lifted, [Sentry(sentry)], null,
                                                                                          Drawn(Enemy, Mid - new AiVector(500f, 0f, 0f), TFField.Blue)))];
        Assert.Contains(intents, i => (i.Action.Kind == ActionKind.Fire && i.Look.Kind == LookKind.Actor) || i.Action.Kind == ActionKind.SelectWeapon);
        Assert.NotEqual("charging a sticky at a sentry", f.Decider.Doing.Verdict);
    }

    private static long Counter(TFField f, string name) => f.Decider.ClassCounters().Single(p => p.Key == name).Value;

    private static bool IsLaying(string verdict)
        => verdict is "stickies at a sentry" or "charging a sticky at a sentry" or "stickies laid at a sentry" or "searching for an aim at a sentry";

    /// <summary>A dry launcher with nothing of the laying's out ends it (stock's "Out of ammo"): the sentry is given up.</summary>
    [Fact]
    public void ADryLauncherEndsTheLaying()
    {
        AiVector sentry = Mid + new AiVector(800f, 0f, 0f);
        TFField f = Laying(sentry);
        string[] after = [.. Enumerable.Range(0, 4).Select(_ =>
        {
            f.StepSeeing(Self(Mid, Stickies, 0, reserve: 0), null, [Sentry(sentry)]);
            return f.Decider.Doing.Verdict;
        })];
        Assert.Equal(1L, Counter(f, "demoman.sentry_dry_ends"));
        Assert.DoesNotContain(after.Skip(1), IsLaying);
    }

    /// <summary>A complete set resting with one sticky inside the self-blast guard (60 u from him) ends the laying: he cannot detonate it there.</summary>
    [Fact]
    public void ASetRestingInsideTheBlastEndsTheLaying()
    {
        AiVector sentry = Mid + new AiVector(800f, 0f, 0f);
        TFField f = Laying(sentry);
        ThingFacts[] set = [Sentry(sentry), Own(301, Mid + new AiVector(400f, 0f, 0f)), Own(302, Mid + new AiVector(400f, 60f, 0f)),
                            Own(303, Mid + new AiVector(60f, 0f, 0f))];
        bool detonated = false;
        for (int n = 0; n < 20; n++)
            detonated |= Detonates(f, f.StepSeeing(Holding(Mid, clip: 5), null, set));
        Assert.False(detonated);
        Assert.Equal(1L, Counter(f, "demoman.sentry_self_blast_ends"));
    }

    /// <summary>
    /// The kill feed's line for the sentry being laid at (object_destroyed, <see cref="AiEventKind.BuildingDestroyed"/>) ends
    /// the laying, as stock's "Sentry destroyed": he lays no more at it, and it is not picked again though he saw it a
    /// moment ago.
    /// </summary>
    [Fact]
    public void TheFeedNamingTheSentryDestroyedEndsTheLaying()
    {
        AiVector sentry = Mid + new AiVector(800f, 0f, 0f);
        TFField f = Laying(sentry);
        f.StepSeeing(Holding(Mid), null, [], [AiEvent.BuildingDestroyed(f.Bot, new Tick(f.Tick + 1), 900, ActorId.None)]);
        string[] after = [.. Enumerable.Range(0, 4).Select(_ =>
        {
            f.StepSeeing(Holding(Mid), null, []);
            return f.Decider.Doing.Verdict;
        })];
        Assert.Equal(1L, Counter(f, "demoman.sentry_fed_ends"));
        Assert.DoesNotContain(after, IsLaying);
        Assert.DoesNotContain(after, v => v == "to a sentry's stand");
    }

    /// <summary>Another building's line in the feed, with his sentry out of view, does not end the laying.</summary>
    [Fact]
    public void AnotherBuildingInTheFeedDoesNotEndTheLaying()
    {
        AiVector sentry = Mid + new AiVector(800f, 0f, 0f);
        TFField f = Laying(sentry);
        f.StepSeeing(Holding(Mid), null, [], [AiEvent.BuildingDestroyed(f.Bot, new Tick(f.Tick + 1), 901, ActorId.None)]);
        f.StepSeeing(Holding(Mid), null, []);
        Assert.Equal(0L, Counter(f, "demoman.sentry_fed_ends"));
        Assert.True(IsLaying(f.Decider.Doing.Verdict), f.Decider.Doing.Verdict);
    }

    /// <summary>
    /// A feed line older than his last sight of a sentry with that id (the id's earlier building) does not end the laying
    /// at the one he sees now.
    /// </summary>
    [Fact]
    public void AFeedLineOlderThanTheSightDoesNotEndTheLaying()
    {
        AiVector sentry = Mid + new AiVector(800f, 0f, 0f);
        TFField f = Laying(sentry);
        f.StepSeeing(Holding(Mid), null, [Sentry(sentry)], [AiEvent.BuildingDestroyed(f.Bot, new Tick(f.Tick - 1), 900, ActorId.None)]);
        f.StepSeeing(Holding(Mid), null, [Sentry(sentry)]);
        Assert.Equal(0L, Counter(f, "demoman.sentry_fed_ends"));
        Assert.True(IsLaying(f.Decider.Doing.Verdict), f.Decider.Doing.Verdict);
    }

    /// <summary>Standing at <paramref name="at"/>, two sets laid 500 u on with the sentry out of the view, each detonated; then two decides with nothing out.</summary>
    private static void TwoUnseenSets(TFField f, AiVector at)
    {
        for (int set = 0; set < TFDemomanSentryKill.UnseenSets; set++)
        {
            ThingFacts[] laid = [Own(310 + (set * 3), at + new AiVector(500f, 0f, 0f)), Own(311 + (set * 3), at + new AiVector(500f, 60f, 0f)),
                                 Own(312 + (set * 3), at + new AiVector(500f, -60f, 0f))];
            bool went = false;
            for (int n = 0; n < 20 && !went; n++)
                went = Detonates(f, f.StepSeeing(Holding(at, clip: 5), null, laid));
            Assert.True(went, $"set {set} not detonated");
            for (int n = 0; n < 2; n++)
                f.StepSeeing(Holding(at, clip: 5), null, []);
        }
    }

    /// <summary>
    /// Sets detonated at a sentry he saw in the laying, then lost, do not end it (stock lays on while the sentry lives; the feed
    /// tells him when it does not).
    /// </summary>
    [Fact]
    public void SetsAtASentrySeenInTheLayingDoNotEndIt()
    {
        TFField f = Laying(Mid + new AiVector(800f, 0f, 0f));
        TwoUnseenSets(f, Mid);
        Assert.True(IsLaying(f.Decider.Doing.Verdict), f.Decider.Doing.Verdict);
        Assert.Equal(0L, Counter(f, "demoman.sentry_unseen_ends"));
    }

    /// <summary>
    /// The feed's fallback (the coordinator's ruling on review r5-dem's finding 3): a laying begun at a sentry he knows but does not
    /// see (the opportunistic shot from a corner), not seen since, ends after <see cref="TFDemomanSentryKill.UnseenSets"/> sets, as a
    /// sentry gone with no feed line would be laid at until the launcher was dry.
    /// </summary>
    [Fact]
    public void SetsAtASentryNotSeenSinceTheLayingBeganEndIt()
    {
        var f = new TFField(weapons: Weapons, jumps: new LevelJumps(Level(2000f))) { Hud = StockKit() };
        AiVector at = new(0f, 0f, 0f), sentry = new(800f, 0f, 0f);
        f.StepSeeing(Holding(new AiVector(-1200f, 0f, 0f)), null, [Sentry(sentry)]);
        for (int n = 0; n < 3; n++)
            f.StepSeeing(Holding(at), null, []);
        Assert.True(IsLaying(f.Decider.Doing.Verdict), f.Decider.Doing.Verdict);
        TwoUnseenSets(f, at);
        Assert.Equal(1L, Counter(f, "demoman.sentry_unseen_ends"));
        Assert.False(IsLaying(f.Decider.Doing.Verdict), f.Decider.Doing.Verdict);
    }

    /// <summary>A laying that launches nothing for its idle bound (the launcher's bar never begins) ends: the sentry is given up.</summary>
    [Fact]
    public void ALayingThatLaunchesNothingEnds()
    {
        AiVector sentry = Mid + new AiVector(800f, 0f, 0f);
        TFField f = Laying(sentry);
        int decides = (int)(TFDemomanSentryKill.IdleSeconds / (DecideSchedule.Period * 0.015f)) + 4;
        for (int n = 0; n < decides; n++)
            f.StepSeeing(Holding(Mid), null, [Sentry(sentry)]);
        Assert.Equal(1L, Counter(f, "demoman.sentry_idle_ends"));
    }

    /// <summary>
    /// With the pipes as the sentry's weapon (the Loch-n-Load's), there is no laying and no corner: in a clear line 800 u
    /// off, where a sticky kit lays, he does not; and he keeps out of the sentry's range.
    /// </summary>
    [Fact]
    public void ThePipesNeverLay()
    {
        var f = new TFField(weapons: Weapons) { Hud = TFDemomanLochComboTests.LochKit() };
        AiVector sentry = Mid + new AiVector(800f, 0f, 0f);
        string[] v = [.. Enumerable.Range(0, 8).Select(_ =>
        {
            f.StepSeeing(Self(Mid, Pipes, 3), null, [Sentry(sentry)]);
            return f.Decider.Doing.Verdict;
        })];
        Assert.DoesNotContain(v, IsLaying);
        Assert.Equal(0L, Counter(f, "demoman.sentry_stand_decides"));
    }

    /// <summary>Laying, an enemy in sight 400 u the other way does not take him off the sentry: no shot at the enemy, no weapon change.</summary>
    [Fact]
    public void LayingAnEnemyInSightDoesNotTakeHimOffTheSentry()
    {
        AiVector sentry = Mid + new AiVector(800f, 0f, 0f);
        TFField f = Laying(sentry);
        IntentCommand[] intents = [.. Enumerable.Range(0, 12).Select(_ => f.StepSeeing(Holding(Mid), null, [Sentry(sentry)], null,
                                                                                          Drawn(Enemy, Mid - new AiVector(400f, 0f, 0f), TFField.Blue)))];
        Assert.DoesNotContain(intents, i => i.Action.Kind == ActionKind.Fire && i.Look.Kind == LookKind.Actor);
        Assert.DoesNotContain(intents, i => i.Action.Kind == ActionKind.SelectWeapon);
        Assert.Equal("charging a sticky at a sentry", f.Decider.Doing.Verdict);
    }

    /// <summary>
    /// The laying's stamp is its sentry's own: laying at sentry A, a hit, then the pick moves to B (seen 350 u off, nearer than
    /// half A's distance) and B's laying begins after the hit. The hit is no reason to end B's laying (the stamp reset on the
    /// new pick); kept, A's older stamp would end it at once.
    /// </summary>
    [Fact]
    public void AHitBeforeTheNewSentrysLayingDoesNotEndIt()
    {
        AiVector a = Mid + new AiVector(800f, 0f, 0f), b = Mid - new AiVector(350f, 0f, 0f);
        TFField f = Laying(a);
        f.Memory.Apply(AiEvent.Damaged(f.Bot, new Tick(f.Tick), Enemy, 30f, new AiVector(-1f, 0f, 0f), 0));
        ThingFacts sentryB = new(901, ThingKind.Building, (int)TFThingType.Sentry, b, default, TFField.Blue, 0, 1, -1);
        for (int n = 0; n < 6; n++)
            f.StepSeeing(Holding(Mid), null, [sentryB]);
        Assert.Equal(0L, Counter(f, "demoman.sentry_hurt_ends"));
        Assert.True(IsLaying(f.Decider.Doing.Verdict), f.Decider.Doing.Verdict);
    }

    /// <summary>
    /// A hit while laying ends that laying only (stock's OnInjured: no bar on the sentry): the laying ends, and within the
    /// monitor's half second he lays at the same sentry again.
    /// </summary>
    [Fact]
    public void AHitEndsThisLayingOnly()
    {
        AiVector sentry = Mid + new AiVector(800f, 0f, 0f);
        TFField f = Laying(sentry);
        f.Memory.Apply(AiEvent.Damaged(f.Bot, new Tick(f.Tick), Enemy, 30f, new AiVector(-1f, 0f, 0f), 0));
        string[] v = Verdicts(f, Mid, sentry, 10);
        Assert.Equal(1L, Counter(f, "demoman.sentry_hurt_ends"));
        Assert.Equal("to a sentry's stand", v[0]);
        Assert.True(IsLaying(v[^1]), v[^1]);
    }

    /// <summary>
    /// A hit ends the laying only, whatever the errand's age: a laying begun 19 s after the pick and hit at 25 s does not
    /// give the sentry up to the walk's 20 s bound; he lays at it again.
    /// </summary>
    [Fact]
    public void AHitLateInTheErrandEndsTheLayingOnly()
    {
        TFField f = Demo();
        AiVector sentry = Mid + new AiVector(2400f, 0f, 0f), near = Mid + new AiVector(1600f, 0f, 0f);
        string[] walk = Verdicts(f, Mid, sentry, 210);
        Assert.Equal("to a sentry's stand", walk[^1]);
        string[] lay = Verdicts(f, near, sentry, 67);
        Assert.True(IsLaying(lay[^1]), lay[^1]);
        f.Memory.Apply(AiEvent.Damaged(f.Bot, new Tick(f.Tick), Enemy, 30f, new AiVector(-1f, 0f, 0f), 0));
        string[] after = Verdicts(f, near, sentry, 10);
        Assert.Equal((1L, 0L), (Counter(f, "demoman.sentry_hurt_ends"), Counter(f, "demoman.sentry_time_give_ups")));
        Assert.True(IsLaying(after[^1]), after[^1]);
    }

    /// <summary>A hit while walking to the sentry (not laying) does not end the kill: stock's OnInjured is the laying's alone.</summary>
    [Fact]
    public void AHitWhileWalkingDoesNotEndTheKill()
    {
        TFField f = Demo();
        AiVector sentry = Mid + new AiVector(2400f, 0f, 0f);
        Verdicts(f, Mid, sentry, 2);
        Assert.Equal("to a sentry's stand", f.Decider.Doing.Verdict);
        f.Memory.Apply(AiEvent.Damaged(f.Bot, new Tick(f.Tick), Enemy, 30f, new AiVector(-1f, 0f, 0f), 0));
        for (int n = 0; n < 3; n++)
            f.StepSeeing(Holding(Mid), null, []);
        Assert.Equal("to a sentry's stand", f.Decider.Doing.Verdict);
    }

    /// <summary>The Demoman with stickies on the floor behind a wall at x 1,500 that hides the sentry at x 2,400: the stand counters after two decides at x 600.</summary>
    private static (long Corners, long None, string Verdict, AiVector Goal) StandAt(AiVector sentry)
    {
        NavGraph g = TFField.Floor();
        var f = new TFField(weapons: Weapons, floor: g, sight: new WallSight(g, 1500f)) { Hud = StockKit() };
        Verdicts(f, new AiVector(600f, 256f, 0f), sentry, 2);
        return (Counter(f, "demoman.sentry_corners"), Counter(f, "demoman.sentry_no_corners"), f.Decider.Doing.Verdict, f.Decider.Doing.Goal);
    }

    /// <summary>The stand worked out at a corner is counted (lane r5sol6), and he walks to it, short of the wall.</summary>
    [Fact]
    public void ACornerStandIsCounted()
    {
        (long corners, long none, string verdict, AiVector goal) = StandAt(new AiVector(2400f, 256f, 0f));
        Assert.Equal((1L, 0L, "to a sentry's stand"), (corners, none, verdict));
        Assert.True(goal.X < 1500f, $"{goal}");
    }

    /// <summary>A sentry on no cell has no corner: counted none, and he walks at the sentry itself (stock's with no stand).</summary>
    [Fact]
    public void NoCornerStandIsCountedNone()
    {
        (long corners, long none, _, _) = StandAt(new AiVector(2400f, 900f, 0f));
        Assert.Equal((0L, 1L), (corners, none));
    }

    /// <summary>The Demoman takes no stand past a double jump: he walks (stock searches only areas he traverses, :429).</summary>
    [Fact]
    public void TheDemomanTakesNoStandPastADoubleJump()
    {
        NavGraph g = JumpStrip();
        var f = new TFField(weapons: Weapons, floor: g, sight: new WallSight(g, 1500f)) { Hud = StockKit() };
        Verdicts(f, new AiVector(32f, 32f, 0f), new AiVector(2400f, 32f, 0f), 2);
        Assert.Equal((0L, 1L), (Counter(f, "demoman.sentry_corners"), Counter(f, "demoman.sentry_no_corners")));
    }

    /// <summary>
    /// The walk to the stand keeps to the search's way a leg at a time (stock walks its safest route): from 840 u off the stand, his goal
    /// is a leg and a cell from him, not the stand.
    /// </summary>
    [Fact]
    public void TheWalkToTheStandGoesALegAtATime()
    {
        NavGraph g = TFField.Floor();
        var f = new TFField(weapons: Weapons, floor: g, sight: new WallSight(g, 1500f)) { Hud = StockKit() };
        AiVector at = new(600f, 256f, 0f);
        Verdicts(f, at, new AiVector(2400f, 256f, 0f), 2);
        int stand = TFDemomanSentryKill.CornerStand(g, new WallSight(g, 1500f), g.FindCell(at).Index, g.FindCell(new AiVector(2400f, 256f, 0f)).Index,
                                                    new AiVector(2400f, 256f, 0f), TFKnowledge.SentryRange);
        Assert.True(g.Cell(stand).Centre.DistanceTo(at) > TFDecider.CornerRouteLead + TFField.CellSize, $"the stimulus: the stand is past a leg ({g.Cell(stand).Centre})");
        Assert.Equal("to a sentry's stand", f.Decider.Doing.Verdict);
        Assert.True(f.Decider.Doing.Goal.DistanceTo(at) <= TFDecider.CornerRouteLead + TFField.CellSize, $"{f.Decider.Doing.Goal}");
    }

    /// <summary>A return to the walk after an enemy took him keeps the stand, its way standing: no stand is drawn again.</summary>
    [Fact]
    public void AReturnToTheWalkKeepsTheStand()
    {
        NavGraph g = TFField.Floor();
        var f = new TFField(weapons: Weapons, floor: g, sight: new WallSight(g, 1500f)) { Hud = StockKit() };
        AiVector at = new(600f, 256f, 0f), sentry = new(2400f, 256f, 0f);
        Verdicts(f, at, sentry, 2);
        Assert.Equal(1L, Counter(f, "demoman.sentry_corners"));
        for (int k = 0; k < 6; k++)
            f.StepSeeing(Holding(at), null, [Sentry(sentry)], null, Drawn(Enemy, at + new AiVector(-300f, 0f, 0f), TFField.Blue));
        string[] back = Verdicts(f, at, sentry, 30);
        Assert.Contains("to a sentry's stand", back);
        Assert.Equal(1L, Counter(f, "demoman.sentry_corners"));
    }

    /// <summary>A sight table that answers one way for every pair of cells: a wall between, or none.</summary>
    private sealed class FlatSight(bool clear) : ICellSight
    {
        public float Range => 3000f;

        public bool Visible(int a, int b) => clear;

        public float Exposure(int cell) => 0.5f;
    }

    /// <summary>Facing the place a seen sentry stood, the sentry gone from the view for 40 decides: what the Demoman remembers after.</summary>
    private static int SentriesAfterLookingAway(bool clearSight)
    {
        var f = new TFField(weapons: Weapons, sight: new FlatSight(clearSight)) { Hud = StockKit() };
        AiVector sentry = Mid + new AiVector(1250f, 0f, 0f);
        f.StepSeeing(Holding(Mid), null, [Sentry(sentry)]);
        Assert.Single(f.Decider.Sentries.ToArray());
        SelfState facing = Holding(Mid) with { Eye = new AiAngles(0f, 0f, 0f) };
        for (int n = 0; n < 40; n++)
            f.StepSeeing(facing, null, []);
        return f.Decider.Sentries.Length;
    }

    /// <summary>A sentry the Demoman looks at where it stood, in clear sight, and no longer sees is forgotten (it was destroyed).</summary>
    [Fact]
    public void ASentryNoLongerSeenWhereItStoodIsForgotten() => Assert.Equal(0, SentriesAfterLookingAway(clearSight: true));

    /// <summary>A sentry behind a wall (the sight table says the bot's cell does not see its cell) is kept, though not seen.</summary>
    [Fact]
    public void ASentryBehindAWallIsKept() => Assert.Equal(1, SentriesAfterLookingAway(clearSight: false));

    /// <summary>
    /// After the kill's detonation (three at rest), the sentry gone from a view that would show it is a kill seen; still
    /// standing, none. And the stages reach the counters.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASentryGoneAfterItsDetonationIsAKillSeen(bool gone)
    {
        var f = new TFField(weapons: Weapons, sight: new FlatSight(true)) { Hud = StockKit() };
        AiVector sentry = Mid + new AiVector(800f, 0f, 0f);
        Verdicts(f, Mid, sentry, 6);
        ThingFacts[] laid = [Sentry(sentry), Own(301, sentry - new AiVector(60f, 0f, 0f)), Own(302, sentry - new AiVector(60f, 50f, 0f)),
                             Own(303, sentry - new AiVector(60f, -50f, 0f))];
        bool went = false;
        for (int n = 0; n < 20 && !went; n++)
            went = Detonates(f, f.StepSeeing(Holding(Mid, clip: 5), null, laid));
        Assert.True(went);
        for (int n = 0; n < 5; n++)
            f.StepSeeing(Holding(Mid, clip: 5), null, gone ? [] : [Sentry(sentry)]);
        Dictionary<string, long> c = f.Decider.ClassCounters().ToDictionary(p => p.Key, p => p.Value);
        Assert.Equal(gone ? 1L : 0L, c[TFDemomanClass.SentryKills]);
        Assert.True(c["demoman.sentry_stand_decides"] > 0 && c[TFDemomanClass.SentryDetonations] > 0);
    }

    /// <summary>
    /// The batch's measures of the laying: the decides it held, and, when the set goes, how far its armed stickies rest from
    /// the sentry (60 u, 78 u and 78 u here: one inside the 75 u disc).
    /// </summary>
    [Fact]
    public void TheDetonationCountsWhereTheSetRested()
    {
        var f = new TFField(weapons: Weapons, sight: new FlatSight(true)) { Hud = StockKit() };
        AiVector sentry = Mid + new AiVector(800f, 0f, 0f);
        Verdicts(f, Mid, sentry, 6);
        ThingFacts[] laid = [Sentry(sentry), Own(301, sentry - new AiVector(60f, 0f, 0f)), Own(302, sentry - new AiVector(60f, 50f, 0f)),
                             Own(303, sentry - new AiVector(60f, -50f, 0f))];
        bool went = false;
        for (int n = 0; n < 20 && !went; n++)
            went = Detonates(f, f.StepSeeing(Holding(Mid, clip: 5), null, laid));
        Assert.True(went);
        Dictionary<string, long> c = f.Decider.ClassCounters().ToDictionary(p => p.Key, p => p.Value);
        Assert.Equal((3L, 1L), (c[TFDemomanClass.RestingCount], c[TFDemomanClass.RestingNear]));
        Assert.InRange(c[TFDemomanClass.RestingSum], 214L, 216L);
        Assert.True(c[TFDemomanClass.LayingDecides] > 0);
    }

    /// <summary>
    /// Where the set rests, for the batch: from the thrower (his origin, the sentry 800 u off), short or long of the sentry
    /// along the line to it by more than 75 u, and whether a kill seen after it had a sticky within the blast's 146 u of the
    /// sentry (a set 400 u short cannot have killed it; one by it can).
    /// </summary>
    [Theory]
    [InlineData(-60f, 0L, 0L, 1L)]
    [InlineData(-400f, 3L, 0L, 0L)]
    [InlineData(200f, 0L, 3L, 0L)]
    public void TheSetsRestIsCountedFromTheThrowerAndAlongTheThrow(float offset, long shortOf, long longOf, long backed)
    {
        var f = new TFField(weapons: Weapons, sight: new FlatSight(true)) { Hud = StockKit() };
        AiVector sentry = Mid + new AiVector(800f, 0f, 0f);
        Verdicts(f, Mid, sentry, 6);
        AiVector rest = sentry + new AiVector(offset, 0f, 0f);
        ThingFacts[] laid = [Sentry(sentry), Own(301, rest), Own(302, rest + new AiVector(0f, 30f, 0f)), Own(303, rest - new AiVector(0f, 30f, 0f))];
        bool went = false;
        for (int n = 0; n < 20 && !went; n++)
            went = Detonates(f, f.StepSeeing(Holding(Mid, clip: 5), null, laid));
        Assert.True(went);
        for (int n = 0; n < 5; n++)
            f.StepSeeing(Holding(Mid, clip: 5), null, []);
        long from = (long)(800f + offset);
        Assert.InRange(Counter(f, TFDemomanClass.RestingFromSum), (3 * from) - 3, (3 * from) + 3);
        Assert.Equal((shortOf, longOf), (Counter(f, TFDemomanClass.RestingShort), Counter(f, TFDemomanClass.RestingLong)));
        Assert.Equal((1L, backed), (Counter(f, TFDemomanClass.SentryKills), Counter(f, TFDemomanClass.SentryKillsBacked)));
    }

    /// <summary>The HUD's charge bar: none while the launcher is not charging, the seconds since the charge began while it is.</summary>
    [Fact]
    public void TheChargeBarIsTheSecondsSinceTheChargeBegan()
    {
        var idle = new WeaponNetState();
        idle.BindLocal();
        var charging = new WeaponNetState();
        charging.BindLocal();
        charging.BehaviourMeter = 10f;
        Assert.Equal((0f, 1.5f), (TFDemomanMeters.ChargeShown(idle, 11.5f), TFDemomanMeters.ChargeShown(charging, 11.5f)));
    }
}
