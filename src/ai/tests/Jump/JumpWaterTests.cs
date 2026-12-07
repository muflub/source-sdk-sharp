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
    /// <summary>One wet voxel is shallower than a wade, and priced dry.</summary>
    [Fact]
    public void OneWetVoxelIsDry()
        => Assert.Equal(JumpWaterAt.Dry, JumpWater.Of(100f, 116f, 16f));

    /// <summary>Two wet voxels are a wade, the surface at its lowest (the floor and a voxel).</summary>
    [Fact]
    public void TwoWetVoxelsAreAWadeAtTheirLowest()
        => Assert.Equal(new JumpWaterAt(116f, false), JumpWater.Of(100f, 132f, 16f));

    /// <summary>Three wet voxels (48 u at their highest, under TF's 53 u waist) are a wade too, at the floor and two voxels.</summary>
    [Fact]
    public void ThreeWetVoxelsAreAWadeUnderTheWaist()
        => Assert.Equal(new JumpWaterAt(132f, false), JumpWater.Of(100f, 148f, 16f));

    /// <summary>Four wet voxels may reach past the waist (64 u at their highest): deep, refused.</summary>
    [Fact]
    public void FourWetVoxelsAreDeep()
        => Assert.True(JumpWater.Of(100f, 164f, 16f).Deep);

    /// <summary>A surface no more than a unit over the floor is dry: the unit over the feet (stock's <c>WL_Feet</c> point) is out of it.</summary>
    [Fact]
    public void ASurfaceAUnitOverTheFloorIsDry()
        => Assert.Equal(JumpWaterAt.Dry, JumpWater.OfSurface(100f, 101f, JumpWater.Waist));

    /// <summary>Just past the unit it is a wade at that surface.</summary>
    [Fact]
    public void ASurfaceJustPastAUnitIsAWade()
        => Assert.Equal(new JumpWaterAt(101.25f, false), JumpWater.OfSurface(100f, 101.25f, JumpWater.Waist));

    /// <summary>At the waist itself, still a wade: the waist's point is not under the surface.</summary>
    [Fact]
    public void ASurfaceAtTheWaistIsAWade()
        => Assert.Equal(new JumpWaterAt(153f, false), JumpWater.OfSurface(100f, 153f, JumpWater.Waist));

    /// <summary>Just past the waist it is deep (stock's <c>WL_Waist</c>: the game swims the body).</summary>
    [Fact]
    public void ASurfaceJustPastTheWaistIsDeep()
        => Assert.True(JumpWater.OfSurface(100f, 153.25f, JumpWater.Waist).Deep);

    /// <summary>A dry table's key is empty, so a dry level keeps its links' cache key.</summary>
    [Fact]
    public void ADryTablesKeyIsEmpty()
        => Assert.Equal("", new JumpWater([JumpWaterAt.Dry, JumpWaterAt.Dry]).Key());

    /// <summary>The key names a wet cell's surface: two surfaces a unit apart give two keys.</summary>
    [Fact]
    public void TheKeyNamesAWetCellsSurface()
        => Assert.NotEqual(new JumpWater([JumpWaterAt.Dry, new JumpWaterAt(40f, false)]).Key(), new JumpWater([JumpWaterAt.Dry, new JumpWaterAt(41f, false)]).Key());

    /// <summary>The key is built once and kept: both link passes ask it of one table (review r5-cls round 2, finding 6).</summary>
    [Fact]
    public void TheKeyIsBuiltOnce()
    {
        var wet = new JumpWater([JumpWaterAt.Dry, new JumpWaterAt(40f, false)]);
        Assert.Same(wet.Key(), wet.Key());
    }

    /// <summary>The key names a deep cell.</summary>
    [Fact]
    public void TheKeyNamesADeepCell()
        => Assert.NotEqual("", new JumpWater([new JumpWaterAt(float.NaN, true)]).Key());

    /// <summary>
    /// The waist the level's table sorts by is the game's TF movement's (stock's <c>CTFGameMovement::CheckWater</c>): the hull's
    /// middle, 41 u, and 12 more.
    /// </summary>
    [Fact]
    public void TheTablesWaistIsTFs()
        => Assert.Equal(53f, JumpWater.Waist);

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
