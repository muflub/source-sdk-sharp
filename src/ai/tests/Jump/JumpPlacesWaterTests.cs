using SourceSharp.Ai.TF2.Jump;
using SourceSharp.Ai.TF2.Nav;
using Xunit;
using static SourceSharp.Ai.Tests.Jump.JumpRig;

namespace SourceSharp.Ai.Tests.Jump;

/// <summary>
/// The route links' pass reads the level's water at each takeoff, as the planner does (review b22 D2): a yard of 96 by 64 columns
/// with a block 16 columns square raised three tenths of the blast's rise, whose dry pass finds links onto it.
/// </summary>
public class JumpPlacesWaterTests
{
    private const int Wide = 96, Deep = 64, BlockX = 44, BlockY = 24, BlockSize = 16;
    private const float Voxel = 16f;

    private static readonly Lazy<JumpEnvelope> Reach = new(() => Envelope());

    private static readonly Lazy<(VoxelColumns Columns, NavGraph Graph)> Yard = new(() =>
    {
        float height = Voxel * MathF.Round(0.3f * Reach.Value.Rise / Voxel);
        VoxelColumns columns = VoxelColumns.Of(0f, 0f, Voxel, Wide, Deep,
            (x, y) => [new FreeSpan(x >= BlockX && x < BlockX + BlockSize && y >= BlockY && y < BlockY + BlockSize ? height : 0f, 8192f)]);
        return (columns, GraphOf(columns));
    });

    private static JumpPlacesResult Pass(Func<int, JumpWaterAt>? water)
    {
        (VoxelColumns columns, NavGraph graph) = Yard.Value;
        GraphJumpWalk walk = GraphJumpWalk.Of(graph, RunSpeed);
        JumpWater? table = water is null ? null : new JumpWater([.. Enumerable.Range(0, graph.CellCount).Select(water)]);
        return new JumpPlaces(graph, columns, Search(columns, walk: walk), walk, Reach.Value, JumpPlacesSettings.Of(TFNavProfile.ModNumbers), water: table).Find();
    }

    /// <summary>Every takeoff deeper than a wade makes no link: the simulator has no water movement to fly it by.</summary>
    [Fact]
    public void ATakeoffDeeperThanAWadeMakesNoLink()
    {
        Assert.NotEmpty(Pass(null).Links);
        Assert.Empty(Pass(_ => new JumpWaterAt(float.NaN, true)).Links);
    }

    /// <summary>
    /// A takeoff in the deepest wade the table makes (its surface at TF's 53 u waist) is priced as the dry pass prices it: every
    /// link's blast goes off over the surface (the forward stretch's 42.8 u, the r5dem2 row), so stock's water rule never reaches
    /// it, and only the deep refusal changes a link today. The surface still reaches the search and the flight (JumpAsk's
    /// WaterSurface), for a recipe that fires under it.
    /// </summary>
    [Fact]
    public void ATakeoffInAWadeTheTableMakesIsPricedAsTheDryPass()
    {
        float wade = JumpWater.Waist;
        float dry = Pass(null).Links.Sum(l => l.Health), wet = Pass(c => new JumpWaterAt(Yard.Value.Graph.Cell(c).FloorZ + wade, false)).Links.Sum(l => l.Health);
        Assert.True(dry > 0f && dry == wet, $"dry links' health {dry}, in a {wade} u wade {wet}");
    }
}
