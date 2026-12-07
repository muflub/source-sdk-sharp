using SourceSharp.Abi;
using SourceSharp.Client.Interop;
using Xunit;

namespace SourceSharp.Tests;

/// <summary>
/// The quad draw's normals (FxQuadNormalMender, which ClientFxRenderSlots draws through): CMeshBuilder::Normal3fv asserts
/// each component within 1.05, and a debug game stops on the first one (the user's
/// game died there on 2026-12-06, shooting robots). A normal the assert refuses is
/// drawn made unit, and its material told once.
/// </summary>
public sealed class FxQuadNormalTests
{
    private static FxVertex[] Quad(Vector normal)
    {
        var v = new FxVertex[4];
        for (int i = 0; i < 4; i++)
            v[i] = new FxVertex(new Vector(i, 0, 0), 0f, 0f, 1f, 1f, 1f, 1f, normal);
        return v;
    }

    [Fact]
    public void A_unit_normal_is_no_bad_normal()
    {
        Assert.Equal(-1, FxQuadNormalMender.FirstBadNormal(Quad(new Vector(0.6f, 0f, 0.8f))));
    }

    [Fact]
    public void A_normal_scaled_by_a_giants_bones_is_a_bad_normal()
    {
        Assert.Equal(0, FxQuadNormalMender.FirstBadNormal(Quad(new Vector(0f, 1.75f, 0f))));
    }

    [Fact]
    public void A_normal_that_is_not_a_number_is_a_bad_normal()
    {
        Assert.Equal(0, FxQuadNormalMender.FirstBadNormal(Quad(new Vector(float.NaN, 0f, 0f))));
    }

    [Fact]
    public void A_bad_normal_is_made_unit_along_its_own_way()
    {
        Vector n = FxQuadNormalMender.Mended(new Vector(0f, 1.75f, 0f));
        Assert.Equal((0f, 1f, 0f), (n.X, n.Y, n.Z));
    }

    [Fact]
    public void A_normal_with_no_length_or_number_points_up()
    {
        Vector zero = FxQuadNormalMender.Mended(new Vector(0f, 0f, 0f));
        Vector nan = FxQuadNormalMender.Mended(new Vector(float.NaN, 1f, 0f));
        Assert.Equal(((0f, 0f, 1f), (0f, 0f, 1f)), ((zero.X, zero.Y, zero.Z), (nan.X, nan.Y, nan.Z)));
    }

    [Fact]
    public void A_material_drawing_bad_normals_is_told_once()
    {
        var log = new RecordingLog();
        var mender = new FxQuadNormalMender(log);

        mender.Mend(7, Quad(new Vector(0f, 1.75f, 0f)), _ => "seven");
        mender.Mend(7, Quad(new Vector(0f, 1.75f, 0f)), _ => "seven");
        mender.Mend(8, Quad(new Vector(0f, 0f, 1f)), _ => "eight");

        Assert.Single(log.Lines, l => l.Warning && l.Text.Contains("(material 7)"));
        Assert.DoesNotContain(log.Lines, l => l.Text.Contains("(material 8)"));
    }

    [Fact]
    public void A_mended_quad_carries_unit_normals_and_a_good_one_is_drawn_as_given()
    {
        var mender = new FxQuadNormalMender(new RecordingLog());
        FxVertex[] good = Quad(new Vector(0f, 0f, 1f));

        ReadOnlySpan<FxVertex> mended = mender.Mend(7, Quad(new Vector(0f, 1.75f, 0f)), _ => "seven");

        Assert.Equal(-1, FxQuadNormalMender.FirstBadNormal(mended));
        Assert.True(mender.Mend(8, good, _ => "eight") == good.AsSpan());
    }
}
