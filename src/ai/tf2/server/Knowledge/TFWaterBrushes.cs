using System.Buffers.Binary;
using SourceSharp.MapFormats.Bsp;

namespace SourceSharp.Ai.TF2.Knowledge;

/// <summary>
/// The level's water, as its map file's brushes draw it: each brush whose contents hold water or slime (bspfile.h's
/// <c>CONTENTS_WATER</c> 0x20, <c>CONTENTS_SLIME</c> 0x10), as the planes it lies inside. What a jump's takeoff needs of it is the
/// surface over a place (<see cref="SurfaceOver"/>): the <c>.nav3d</c> marks a wet floor only by its 16 u voxels (review b22 D2).
/// </summary>
public sealed class TFWaterBrushes(IReadOnlyList<HurtPlane[]> brushes)
{
    /// <summary>The contents that are water to a body (stock's <c>MASK_WATER</c> less <c>CONTENTS_MOVEABLE</c>, bspflags.h:112, a mover's own flag).</summary>
    public const int WaterContents = 0x20 | 0x10;

    private const int ModelBytes = 48, BrushBytes = 12, SideBytes = 8, PlaneBytes = 20;

    /// <summary>The water brushes, each its planes (a point p is inside when every plane's <c>N·p ≤ D</c>).</summary>
    public IReadOnlyList<HurtPlane[]> Brushes { get; } = brushes;

    // Each brush's box on the flat, from its axis-aligned sides (the compiler gives every brush its axial bevels): a column
    // outside it is not tested against the brush's planes (review r5-cls finding 9).
    private readonly (float MinX, float MinY, float MaxX, float MaxY)[] _boxes = [.. brushes.Select(FlatBox)];

    private static (float, float, float, float) FlatBox(HurtPlane[] brush)
    {
        (float minX, float minY, float maxX, float maxY) = (float.NegativeInfinity, float.NegativeInfinity, float.PositiveInfinity, float.PositiveInfinity);
        foreach (HurtPlane p in brush)
        {
            if (p.Ny == 0f && p.Nz == 0f && MathF.Abs(p.Nx) == 1f)
                (minX, maxX) = p.Nx > 0f ? (minX, MathF.Min(maxX, p.D)) : (MathF.Max(minX, -p.D), maxX);
            else if (p.Nx == 0f && p.Nz == 0f && MathF.Abs(p.Ny) == 1f)
                (minY, maxY) = p.Ny > 0f ? (minY, MathF.Min(maxY, p.D)) : (MathF.Max(minY, -p.D), maxY);
        }

        return (minX, minY, maxX, maxY);
    }

    /// <summary>
    /// The top of the water at (<paramref name="x"/>, <paramref name="y"/>) that holds height <paramref name="z"/>: the highest
    /// point of the column inside the brush that holds it, and of each water brush stacked on that one; NaN when no water brush
    /// holds the point.
    /// </summary>
    public float SurfaceOver(float x, float y, float z)
    {
        float top = float.NaN;
        for (int stacked = 0; stacked < 64; stacked++)
        {
            float found = float.NaN;
            for (int b = 0; b < _boxes.Length; b++)
            {
                (float minX, float minY, float maxX, float maxY) = _boxes[b];
                if (x < minX || x > maxX || y < minY || y > maxY)
                    continue;
                (float lo, float hi) = Column(Brushes[b], x, y);
                if (lo <= z && z <= hi && !(hi <= found))
                    found = hi;
            }

            if (float.IsNaN(found) || found <= top)
                break;
            (top, z) = (found, found);
        }

        return top;
    }

    /// <summary>The run of the column at (<paramref name="x"/>, <paramref name="y"/>) inside <paramref name="brush"/>: empty (lo over hi) when the column misses it.</summary>
    private static (float Lo, float Hi) Column(HurtPlane[] brush, float x, float y)
    {
        float lo = float.NegativeInfinity, hi = float.PositiveInfinity;
        foreach (HurtPlane p in brush)
        {
            float rest = p.Nx * x + p.Ny * y - p.D;
            if (MathF.Abs(p.Nz) < 1e-6f)
            {
                if (rest > 0f)
                    return (1f, 0f);
                continue;
            }

            float at = -rest / p.Nz;
            if (p.Nz > 0f)
                hi = MathF.Min(hi, at);
            else
                lo = MathF.Max(lo, at);
        }

        return (lo, hi);
    }

    /// <summary>
    /// The water brushes of the map file <paramref name="bsp"/>: the world's (model 0's, the brushes of the leaves under its head
    /// node, as <see cref="TFHurtBrushes"/> walks a model's), not a brush entity's, whose brushes stand in its own space and move
    /// (review r5-cls finding 7: <c>func_water_analog</c>, a toggled <c>func_brush</c>). From the models, nodes, leaves, leaf
    /// brushes, brushes, brush sides and planes lumps alone, each unpacked only if LZMA-packed. A brush whose sides or planes lie
    /// outside their lumps is no water (a damaged file; every index is checked in 64-bit arithmetic).
    /// </summary>
    /// <exception cref="InvalidDataException">The bytes are not a bsp, a lump lies outside them, or a packed lump does not unpack.</exception>
    public static TFWaterBrushes Read(ReadOnlySpan<byte> bsp)
    {
        if (bsp.Length < BspData.HeaderSize || BinaryPrimitives.ReadInt32LittleEndian(bsp) != BspData.Ident)
            throw new InvalidDataException("not a bsp: the VBSP ident is missing");
        byte[] models = TFHurtBrushes.Lump(bsp, TFHurtBrushes.ModelsLump), nodes = TFHurtBrushes.Lump(bsp, TFHurtBrushes.NodesLump),
               leaves = TFHurtBrushes.Lump(bsp, TFHurtBrushes.LeafsLump), leafBrushes = TFHurtBrushes.Lump(bsp, TFHurtBrushes.LeafBrushesLump),
               brushes = TFHurtBrushes.Lump(bsp, TFHurtBrushes.BrushesLump), sides = TFHurtBrushes.Lump(bsp, TFHurtBrushes.BrushSidesLump),
               planes = TFHurtBrushes.Lump(bsp, TFHurtBrushes.PlanesLump);
        var world = new HashSet<int>();
        if (models.Length >= ModelBytes)
            TFHurtBrushes.Walk(BinaryPrimitives.ReadInt32LittleEndian(models.AsSpan(36)), nodes, leaves, leafBrushes, world);
        var water = new List<HurtPlane[]>();
        foreach (int b in world.Order())
        {
            if ((long)(b + 1) * BrushBytes > brushes.Length)
                continue;
            ReadOnlySpan<byte> brush = brushes.AsSpan(b * BrushBytes, BrushBytes);
            if ((BinaryPrimitives.ReadInt32LittleEndian(brush[8..]) & WaterContents) == 0)
                continue;
            int first = BinaryPrimitives.ReadInt32LittleEndian(brush), count = BinaryPrimitives.ReadInt32LittleEndian(brush[4..]);
            if (first < 0 || count <= 0 || ((long)first + count) * SideBytes > sides.Length)
                continue;
            var shape = new HurtPlane[count];
            bool whole = true;
            for (int s = 0; s < count && whole; s++)
            {
                int plane = BinaryPrimitives.ReadUInt16LittleEndian(sides.AsSpan((first + s) * SideBytes));
                whole = (long)(plane + 1) * PlaneBytes <= planes.Length;
                if (!whole)
                    break;
                ReadOnlySpan<byte> p = planes.AsSpan(plane * PlaneBytes, PlaneBytes);
                shape[s] = new HurtPlane(F(p, 0), F(p, 4), F(p, 8), F(p, 12));
            }

            if (whole)
                water.Add(shape);
        }

        return new TFWaterBrushes(water);
    }

    private static float F(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadSingleLittleEndian(b[at..]);
}
