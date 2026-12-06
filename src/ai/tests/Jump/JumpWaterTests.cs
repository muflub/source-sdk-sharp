using SourceSharp.Ai.TF2.Jump;
using Xunit;

namespace SourceSharp.Ai.Tests.Jump;

/// <summary>
/// A takeoff's water from its <c>.nav3d</c> floor leaf, a run of wet 16 u voxels (review b22 D1 to D3): one voxel is shallower than a
/// wade and priced dry; two are a wade, its surface taken at its lowest, a voxel over the floor; three or more may be waist deep and
/// are refused.
/// </summary>
public sealed class JumpWaterTests
{
    [Fact]
    public void OneWetVoxelIsDryTwoAWadeAndThreeDeep()
    {
        JumpWaterAt one = JumpWater.Of(100f, 116f, 16f), two = JumpWater.Of(100f, 132f, 16f), three = JumpWater.Of(100f, 148f, 16f);
        Assert.True(float.IsNaN(one.Surface) && !one.Deep, "one voxel: dry");
        Assert.Equal((116f, false), (two.Surface, two.Deep));
        Assert.True(three.Deep, "three voxels: deep");
        // A run a hair over two voxels is three (the surface may be in its top one); a hair under, two.
        Assert.True(JumpWater.Of(100f, 132.5f, 16f).Deep);
        Assert.Equal(116f, JumpWater.Of(100f, 131.99f, 16f).Surface);
    }

    [Fact]
    public void ACellOffTheTableIsDryAndTheCountsAreTheCells()
    {
        var water = new JumpWater([JumpWaterAt.Dry, new JumpWaterAt(40f, false), new JumpWaterAt(float.NaN, true), new JumpWaterAt(60f, false)]);
        Assert.Equal((2, 1), (water.Wades, water.Deeps));
        Assert.Equal(40f, water.At(new CellId(1)).Surface);
        Assert.True(float.IsNaN(water.At(new CellId(9)).Surface));
        Assert.True(float.IsNaN(water.At(CellId.None).Surface));
    }
}
