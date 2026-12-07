using System.Buffers.Binary;
using System.Globalization;
using SourceSharp.MapFormats.Bsp;
using SourceSharp.MapFormats.Bsp.Structs;
using SourceSharp.MapFormats.Compression;

namespace SourceSharp.Ai.TF2.Knowledge;

/// <summary>One plane of a brush: a point p is on its inside when <c>N·p ≤ D</c>.</summary>
public readonly record struct HurtPlane(float Nx, float Ny, float Nz, float D);

/// <summary>A trigger_hurt's volume as the map draws it: its brushes (each convex, the planes it lies inside), and their box.</summary>
public sealed record HurtBrushVolume(AiVector Mins, AiVector Maxs, HurtPlane[][] Brushes)
{
    /// <summary>
    /// Whether a body's column at (<paramref name="x"/>, <paramref name="y"/>) from <paramref name="low"/> to
    /// <paramref name="high"/>, <paramref name="halfWidth"/> to a side, meets a brush: each brush's planes pushed out by the
    /// box's reach along them (the body is a box), and the column clipped by them.
    /// </summary>
    public bool Meets(float x, float y, float low, float high, float halfWidth)
    {
        foreach (HurtPlane[] brush in Brushes)
        {
            float lo = low, hi = high;
            bool outside = false;
            foreach (HurtPlane p in brush)
            {
                float d = p.D + halfWidth * (MathF.Abs(p.Nx) + MathF.Abs(p.Ny));
                float rest = p.Nx * x + p.Ny * y - d;
                if (MathF.Abs(p.Nz) < 1e-6f)
                {
                    if (rest > 0f)
                    {
                        outside = true;
                        break;
                    }

                    continue;
                }

                float z = -rest / p.Nz;
                if (p.Nz > 0f)
                    hi = MathF.Min(hi, z);
                else
                    lo = MathF.Max(lo, z);
                if (lo > hi)
                {
                    outside = true;
                    break;
                }
            }

            if (!outside)
                return true;
        }

        return false;
    }
}

/// <summary>
/// The level's trigger_hurt brushes, read from its map file (the BSP's models, nodes, leaves, leaf brushes, brushes, brush sides
/// and planes): a hurt zone's box over-covers a brush that is not a box (cp_mossrock's kill triggers slope under its floors, so
/// a floor inside a trigger's box stands outside its brush). A zone is matched to its volume by their boxes.
/// </summary>
public sealed class TFHurtBrushes(IReadOnlyList<HurtBrushVolume> volumes)
{
    /// <summary>A zone's box and a volume's agree to this much on each face to be one trigger.</summary>
    public const float MatchSlack = 2f;

    private const int ModelBytes = 48, NodeBytes = 32, LeafBytes = 32, BrushBytes = 12, SideBytes = 8, PlaneBytes = 20;

    public IReadOnlyList<HurtBrushVolume> Volumes { get; } = volumes;

    /// <summary>The volume whose box is <paramref name="mins"/>..<paramref name="maxs"/> to <see cref="MatchSlack"/>, or null.</summary>
    public HurtBrushVolume? Of(AiVector mins, AiVector maxs)
    {
        foreach (HurtBrushVolume v in Volumes)
        {
            if (Near(v.Mins, mins) && Near(v.Maxs, maxs))
                return v;
        }

        return null;
    }

    private static bool Near(AiVector a, AiVector b)
        => MathF.Abs(a.X - b.X) <= MatchSlack && MathF.Abs(a.Y - b.Y) <= MatchSlack && MathF.Abs(a.Z - b.Z) <= MatchSlack;

    /// <summary>
    /// The trigger_hurt volumes of the map file <paramref name="bsp"/>, from its header's eight lumps alone (the entities, models,
    /// nodes, leaves, leaf brushes, brushes, brush sides and planes), each unpacked only if it is LZMA-packed (<c>ValveLzma</c>):
    /// no copy of the file's other lumps and no unpacking of them, as <c>MapEntities.Read</c> slices the entity lump. It runs on
    /// the game thread at the level's load: on this box 16 to 19 ms for cp_mossrock (40 MB, 50 packed lumps) and 34 to 38 ms for
    /// pl_embargo (144 MB), where MapFormats' whole-file load took 409 to 815 ms and 1,018 to 1,248 ms (review r5pyr2, finding 4).
    /// </summary>
    /// <exception cref="InvalidDataException">The bytes are not a bsp, a lump lies outside them, or a packed lump does not unpack.</exception>
    public static TFHurtBrushes Read(ReadOnlySpan<byte> bsp)
    {
        if (bsp.Length < BspData.HeaderSize || BinaryPrimitives.ReadInt32LittleEndian(bsp) != BspData.Ident)
            throw new InvalidDataException("not a bsp: the VBSP ident is missing");
        byte[] entities = Lump(bsp, EntitiesLump);
        int end = Array.IndexOf(entities, (byte)0);
        string text = System.Text.Encoding.UTF8.GetString(entities, 0, end >= 0 ? end : entities.Length);
        return Read(EntityLump.ParseText(text), Lump(bsp, ModelsLump), Lump(bsp, NodesLump), Lump(bsp, LeafsLump), Lump(bsp, LeafBrushesLump),
                    Lump(bsp, BrushesLump), Lump(bsp, BrushSidesLump), Lump(bsp, PlanesLump));
    }

    /// <summary>The lumps' indices in the header (bspfile.h's LUMP_*).</summary>
    internal const int EntitiesLump = 0, PlanesLump = 1, NodesLump = 5, LeafsLump = 10, ModelsLump = 14, LeafBrushesLump = 17, BrushesLump = 18,
                      BrushSidesLump = 19;

    /// <summary>Lump <paramref name="index"/> of <paramref name="bsp"/>, unpacked when it is stored LZMA-packed.</summary>
    internal static byte[] Lump(ReadOnlySpan<byte> bsp, int index)
    {
        int at = 8 + index * 16;
        int offset = BinaryPrimitives.ReadInt32LittleEndian(bsp[at..]);
        int length = BinaryPrimitives.ReadInt32LittleEndian(bsp[(at + 4)..]);
        if (offset < 0 || length < 0 || (long)offset + length > bsp.Length)
            throw new InvalidDataException($"bsp lump {index} lies outside the file");
        ReadOnlySpan<byte> lump = bsp.Slice(offset, length);
        return ValveLzma.IsCompressed(lump) ? ValveLzma.Decompress(lump) : lump.ToArray();
    }

    private static TFHurtBrushes Read(IEnumerable<BspEntity> entities, byte[] models, byte[] nodes, byte[] leaves, byte[] leafBrushes, byte[] brushes,
                                      byte[] sides, byte[] planes)
    {
        var volumes = new List<HurtBrushVolume>();
        foreach (BspEntity e in entities)
        {
            if (e.ClassName != TFMapKnowledge.TriggerHurtClass || e.Get("model") is not { Length: > 1 } model || model[0] != '*'
                || !int.TryParse(model.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) || (index + 1) * ModelBytes > models.Length)
                continue;
            AiVector origin = Vec(e.Get("origin"));
            ReadOnlySpan<byte> m = models.AsSpan(index * ModelBytes, ModelBytes);
            var mins = new AiVector(F(m, 0), F(m, 4), F(m, 8)) + origin;
            var maxs = new AiVector(F(m, 12), F(m, 16), F(m, 20)) + origin;
            int head = BinaryPrimitives.ReadInt32LittleEndian(m[36..]);
            var found = new HashSet<int>();
            Walk(head, nodes, leaves, leafBrushes, found);
            var shapes = new List<HurtPlane[]>();
            foreach (int b in found.Order())
            {
                if ((b + 1) * BrushBytes > brushes.Length)
                    continue;
                int first = BinaryPrimitives.ReadInt32LittleEndian(brushes.AsSpan(b * BrushBytes));
                int count = BinaryPrimitives.ReadInt32LittleEndian(brushes.AsSpan(b * BrushBytes + 4));
                var shape = new HurtPlane[count];
                for (int s = 0; s < count; s++)
                {
                    int plane = BinaryPrimitives.ReadUInt16LittleEndian(sides.AsSpan((first + s) * SideBytes));
                    ReadOnlySpan<byte> p = planes.AsSpan(plane * PlaneBytes, PlaneBytes);
                    var n = new AiVector(F(p, 0), F(p, 4), F(p, 8));
                    shape[s] = new HurtPlane(n.X, n.Y, n.Z, F(p, 12) + n.Dot(origin));
                }

                shapes.Add(shape);
            }

            if (shapes.Count > 0)
                volumes.Add(new HurtBrushVolume(mins, maxs, [.. shapes]));
        }

        return new TFHurtBrushes(volumes);
    }

    /// <summary>
    /// The brushes of every leaf under node <paramref name="node"/> (a child under 0 is the leaf -1 - child). Each node is walked
    /// once and each index checked in 64-bit arithmetic, so a damaged tree (a cycle, an index past its lump) ends the walk there.
    /// </summary>
    internal static void Walk(int node, byte[] nodes, byte[] leaves, byte[] leafBrushes, HashSet<int> into)
    {
        var stack = new Stack<int>();
        var seen = new HashSet<int>();
        stack.Push(node);
        while (stack.Count > 0)
        {
            int n = stack.Pop();
            if (!seen.Add(n))
                continue;
            if (n < 0)
            {
                long leaf = -1L - n;
                if ((leaf + 1) * LeafBytes > leaves.Length)
                    continue;
                int first = BinaryPrimitives.ReadUInt16LittleEndian(leaves.AsSpan((int)leaf * LeafBytes + 24));
                int count = BinaryPrimitives.ReadUInt16LittleEndian(leaves.AsSpan((int)leaf * LeafBytes + 26));
                for (int i = 0; i < count && (first + i + 1) * 2 <= leafBrushes.Length; i++)
                    into.Add(BinaryPrimitives.ReadUInt16LittleEndian(leafBrushes.AsSpan((first + i) * 2)));
                continue;
            }

            if ((n + 1L) * NodeBytes > nodes.Length)
                continue;
            stack.Push(BinaryPrimitives.ReadInt32LittleEndian(nodes.AsSpan(n * NodeBytes + 4)));
            stack.Push(BinaryPrimitives.ReadInt32LittleEndian(nodes.AsSpan(n * NodeBytes + 8)));
        }
    }

    private static float F(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadSingleLittleEndian(b[at..]);

    private static AiVector Vec(string? text)
    {
        string[] parts = (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 3
               && float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
               && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y)
               && float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float z)
            ? new AiVector(x, y, z) : default;
    }
}
