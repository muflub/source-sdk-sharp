using SourceSharp.Abi;

namespace SourceSharp.Client.Interop;

/// <summary>
/// The quad draw's normals: CMeshBuilder::Normal3fv asserts each component within
/// 1.05, and a debug game stops on it. A quad whose normal it would refuse is
/// drawn with every normal made unit (along its own way; up with no length or no
/// number), and the material it was drawn with is told once, so the caller that
/// hands it can be found (the user's game died there on 2026-12-06).
/// </summary>
public sealed class FxQuadNormalMender(ILog log)
{
    /// <summary>The materials a quad with a bad normal was drawn with, each told once.</summary>
    private readonly HashSet<int> _told = [];

    /// <summary>The quads as given when every normal passes, else a mended copy.</summary>
    public ReadOnlySpan<FxVertex> Mend(int material, ReadOnlySpan<FxVertex> vertices, Func<int, string> materialName)
    {
        int bad = FirstBadNormal(vertices);
        if (bad < 0)
            return vertices;
        if (_told.Add(material))
        {
            Vector n = vertices[bad].Normal;
            log.Warning($"[SourceSharp/Fx] a quad drawn with {materialName(material)} (material {material}) " +
                        $"has the normal ({n.X}, {n.Y}, {n.Z}); drawn with it made unit\n");
        }
        FxVertex[] mended = vertices.ToArray();
        for (int i = 0; i < mended.Length; i++)
            mended[i].Normal = Mended(mended[i].Normal);
        return mended;
    }

    /// <summary>The first vertex whose normal the mesh builder's assert refuses (a
    /// component past 1.05 either way, or not a number); -1 with none.</summary>
    public static int FirstBadNormal(ReadOnlySpan<FxVertex> vertices)
    {
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector n = vertices[i].Normal;
            if (!(MathF.Abs(n.X) <= 1.05f && MathF.Abs(n.Y) <= 1.05f && MathF.Abs(n.Z) <= 1.05f))
                return i;
        }
        return -1;
    }

    /// <summary>A normal made unit; one with no length or no number points up.</summary>
    public static Vector Mended(Vector n)
    {
        float len = MathF.Sqrt(n.X * n.X + n.Y * n.Y + n.Z * n.Z);
        return float.IsFinite(len) && len > 1e-6f ? new Vector(n.X / len, n.Y / len, n.Z / len) : new Vector(0f, 0f, 1f);
    }
}
