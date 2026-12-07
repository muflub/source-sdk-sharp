using System.Buffers.Binary;
using SourceSharp.Ai.TF2.Knowledge;
using SourceSharp.MapFormats.Bsp;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>The level's water brushes (<see cref="TFWaterBrushes"/>): the surface over a place, read from the map file's brushes (review b22 D2).</summary>
public sealed class TFWaterBrushesTests
{
    /// <summary>A box brush's six planes.</summary>
    private static HurtPlane[] Box(float x0, float y0, float z0, float x1, float y1, float z1) =>
    [
        new(1f, 0f, 0f, x1), new(-1f, 0f, 0f, -x0), new(0f, 1f, 0f, y1), new(0f, -1f, 0f, -y0), new(0f, 0f, 1f, z1), new(0f, 0f, -1f, -z0),
    ];

    /// <summary>Over a point inside a water brush, the surface is the brush's top there; over one beside it or above it, none.</summary>
    [Fact]
    public void TheSurfaceIsTheTopOfTheBrushThatHoldsThePoint()
    {
        var water = new TFWaterBrushes([Box(0f, 0f, -50f, 100f, 100f, 40f)]);
        Assert.Equal(40f, water.SurfaceOver(50f, 50f, 1f));
        Assert.True(float.IsNaN(water.SurfaceOver(150f, 50f, 1f)), "beside the brush");
        Assert.True(float.IsNaN(water.SurfaceOver(50f, 50f, 41f)), "over the surface");
    }

    /// <summary>A brush stacked on the one that holds the point is the same water: the surface is the top one's.</summary>
    [Fact]
    public void AStackedBrushRaisesTheSurface()
    {
        var water = new TFWaterBrushes([Box(0f, 0f, 40f, 100f, 100f, 64f), Box(0f, 0f, -50f, 100f, 100f, 40f)]);
        Assert.Equal(64f, water.SurfaceOver(50f, 50f, 1f));
    }

    /// <summary>A sloped top (a wedge falling from 60 at x 0 to 20 at x 100): the surface is the slope's height over the point.</summary>
    [Fact]
    public void ASlopedTopIsReadWhereThePointIs()
    {
        float n = 1f / MathF.Sqrt(1f + 0.16f);
        HurtPlane[] wedge = [.. Box(0f, 0f, -50f, 100f, 100f, 100f), new(0.4f * n, 0f, n, 60f * n)];
        Assert.Equal(40f, new TFWaterBrushes([wedge]).SurfaceOver(50f, 50f, 1f), 3);
    }

    /// <summary>The three brushes the read facts use: solid at x 0-100, water (0x20) at 200-300 to z 30, slime (0x10) at 400-500 to z 10.</summary>
    private static byte[] Three() => Bsp((1, (0f, 0f, -50f, 100f, 100f, 0f)), (0x20, (200f, 0f, -50f, 300f, 100f, 30f)), (0x10, (400f, 0f, -50f, 500f, 100f, 10f)));

    /// <summary>A map file's water and slime brushes are read, and its solid one is not: two of the three.</summary>
    [Fact]
    public void TheReadKeepsTheWaterAndSlimeBrushesOfAMapFile()
        => Assert.Equal(2, TFWaterBrushes.Read(Three()).Brushes.Count);

    /// <summary>The water brush read stands where the map puts it: its top, 30, over a point in it.</summary>
    [Fact]
    public void AReadWaterBrushsSurfaceIsItsTop()
        => Assert.Equal(30f, TFWaterBrushes.Read(Three()).SurfaceOver(250f, 50f, 1f));

    /// <summary>The slime brush read is water too: its top, 10.</summary>
    [Fact]
    public void AReadSlimeBrushsSurfaceIsItsTop()
        => Assert.Equal(10f, TFWaterBrushes.Read(Three()).SurfaceOver(450f, 50f, 1f));

    /// <summary>Over the solid brush there is no water.</summary>
    [Fact]
    public void OverTheSolidBrushThereIsNoWater()
        => Assert.True(float.IsNaN(TFWaterBrushes.Read(Three()).SurfaceOver(50f, 50f, -10f)));

    /// <summary>
    /// Only the world's water is read (review r5-cls finding 7): a water brush of a brush entity (in the brushes lump, under no leaf
    /// of model 0) stands in its own space and is not.
    /// </summary>
    [Fact]
    public void ABrushEntitysWaterIsNotTheWorlds()
        => Assert.Single(TFWaterBrushes.Read(Bsp([(0x20, (200f, 0f, -50f, 300f, 100f, 30f), true), (0x20, (400f, 0f, -50f, 500f, 100f, 30f), false)])).Brushes);

    /// <summary>A brush whose sides run past their lump (first 1, count 0x7FFFFFFF, an int sum that overflows) is skipped, not read.</summary>
    [Fact]
    public void ABrushWhoseSidesRunPastTheirLumpIsSkipped()
    {
        byte[] bsp = Three();
        Patch(bsp, 18, 12 + 0, 1);
        Patch(bsp, 18, 12 + 4, int.MaxValue);
        Assert.Single(TFWaterBrushes.Read(bsp).Brushes);
    }

    /// <summary>A brush whose first side is negative is skipped.</summary>
    [Fact]
    public void ABrushWithANegativeFirstSideIsSkipped()
    {
        byte[] bsp = Three();
        Patch(bsp, 18, 12 + 0, -6);
        Assert.Single(TFWaterBrushes.Read(bsp).Brushes);
    }

    /// <summary>A brush with a side whose plane lies past the planes lump is skipped.</summary>
    [Fact]
    public void ABrushWithAPlanePastItsLumpIsSkipped()
    {
        byte[] bsp = Three();
        PatchUShort(bsp, 19, 6 * 8, 0xFFFF);
        Assert.Single(TFWaterBrushes.Read(bsp).Brushes);
    }

    /// <summary>A tree whose node leads back to itself ends the walk (within 10 s, not never): the world's leaf under it is read.</summary>
    [Fact]
    public async Task ATreeThatLoopsEndsTheWalk()
    {
        byte[] bsp = Bsp([(0x20, (200f, 0f, -50f, 300f, 100f, 30f), true), (0x10, (400f, 0f, -50f, 500f, 100f, 10f), true)], looped: true);
        Task<int> read = Task.Run(() => TFWaterBrushes.Read(bsp).Brushes.Count);
        Assert.Same(read, await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(10))));
        Assert.Equal(2, await read);
    }

    /// <summary>Writes <paramref name="value"/> at <paramref name="at"/> in lump <paramref name="lump"/> of <paramref name="bsp"/>.</summary>
    private static void Patch(byte[] bsp, int lump, int at, int value)
        => BinaryPrimitives.WriteInt32LittleEndian(bsp.AsSpan(BinaryPrimitives.ReadInt32LittleEndian(bsp.AsSpan(8 + lump * 16)) + at), value);

    private static void PatchUShort(byte[] bsp, int lump, int at, ushort value)
        => BinaryPrimitives.WriteUInt16LittleEndian(bsp.AsSpan(BinaryPrimitives.ReadInt32LittleEndian(bsp.AsSpan(8 + lump * 16)) + at), value);

    /// <summary>Bytes that are no map file are refused.</summary>
    [Fact]
    public void BytesThatAreNoMapFileAreRefused()
        => Assert.Throws<InvalidDataException>(() => TFWaterBrushes.Read(new byte[2000]));

    /// <summary>A map file whose brushes are <paramref name="brushes"/>, each a box of its contents, all the world's.</summary>
    internal static byte[] Bsp(params (int Contents, (float X0, float Y0, float Z0, float X1, float Y1, float Z1) Box)[] brushes)
        => Bsp([.. brushes.Select(b => (b.Contents, b.Box, true))]);

    /// <summary>
    /// A map file whose brushes are <paramref name="brushes"/>, each a box of its contents: model 0's head node a leaf (or, with
    /// <paramref name="looped"/>, a node whose children are itself and that leaf) whose leaf brushes are the world's.
    /// </summary>
    internal static byte[] Bsp(IReadOnlyList<(int Contents, (float X0, float Y0, float Z0, float X1, float Y1, float Z1) Box, bool World)> brushes, bool looped = false)
    {
        var planes = new List<byte>();
        var sides = new List<byte>();
        var brushBytes = new List<byte>();
        var leafBrushes = new List<byte>();
        for (int n = 0; n < brushes.Count; n++)
        {
            (int contents, var b, bool world) = brushes[n];
            HurtPlane[] box = Box(b.X0, b.Y0, b.Z0, b.X1, b.Y1, b.Z1);
            int first = sides.Count / 8;
            foreach (HurtPlane p in box)
            {
                int index = planes.Count / 20;
                var plane = new byte[20];
                BinaryPrimitives.WriteSingleLittleEndian(plane.AsSpan(0), p.Nx);
                BinaryPrimitives.WriteSingleLittleEndian(plane.AsSpan(4), p.Ny);
                BinaryPrimitives.WriteSingleLittleEndian(plane.AsSpan(8), p.Nz);
                BinaryPrimitives.WriteSingleLittleEndian(plane.AsSpan(12), p.D);
                planes.AddRange(plane);
                var side = new byte[8];
                BinaryPrimitives.WriteUInt16LittleEndian(side, (ushort)index);
                sides.AddRange(side);
            }

            var brush = new byte[12];
            BinaryPrimitives.WriteInt32LittleEndian(brush.AsSpan(0), first);
            BinaryPrimitives.WriteInt32LittleEndian(brush.AsSpan(4), box.Length);
            BinaryPrimitives.WriteInt32LittleEndian(brush.AsSpan(8), contents);
            brushBytes.AddRange(brush);
            if (world)
                leafBrushes.AddRange(BitConverter.GetBytes((ushort)n));
        }

        // One leaf (version 1, 32 bytes): its leaf brushes from 0, as many as the world has.
        var leaf = new byte[32];
        BinaryPrimitives.WriteUInt16LittleEndian(leaf.AsSpan(24), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(leaf.AsSpan(26), (ushort)(leafBrushes.Count / 2));
        // Model 0 (48 bytes): its head node at 36, the leaf (-1) or node 0.
        var model = new byte[48];
        BinaryPrimitives.WriteInt32LittleEndian(model.AsSpan(36), looped ? 0 : -1);
        // Node 0 (32 bytes): its children at 4 and 8, itself and the leaf.
        var node = new byte[32];
        BinaryPrimitives.WriteInt32LittleEndian(node.AsSpan(4), 0);
        BinaryPrimitives.WriteInt32LittleEndian(node.AsSpan(8), -1);

        var header = new byte[BspData.HeaderSize];
        BinaryPrimitives.WriteInt32LittleEndian(header, BspData.Ident);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), 20);
        var all = new List<byte>(header);
        void Lump(int index, IReadOnlyCollection<byte> bytes)
        {
            BinaryPrimitives.WriteInt32LittleEndian(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(all).Slice(8 + index * 16), all.Count);
            BinaryPrimitives.WriteInt32LittleEndian(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(all).Slice(8 + index * 16 + 4), bytes.Count);
            all.AddRange(bytes);
        }

        Lump(1, planes);
        Lump(5, node);
        Lump(10, leaf);
        Lump(14, model);
        Lump(17, leafBrushes);
        Lump(18, brushBytes);
        Lump(19, sides);
        return [.. all];
    }
}
