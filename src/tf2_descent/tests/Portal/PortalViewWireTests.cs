using TF2.Descent.Shared;

using Xunit;

namespace TF2.Descent.Tests.Portal;

/// <summary>
/// A town portal's view on the wire (the death plan's M5, P6c): the faces packed to five bits a
/// channel and deflated, the client's chunks, and the parts put back together.
/// </summary>
public sealed class PortalViewWireTests
{
    private static byte[] Faces(int seed)
    {
        var rng = new Random(seed);
        var faces = new byte[PortalViewWire.FacesBytes];
        // Smooth with noise, as a render is: a gradient per face plus a little grain.
        for (int i = 0; i < faces.Length; i++)
            faces[i] = (byte)Math.Clamp((i / 3 % PortalViewWire.Side) * 2 + rng.Next(-6, 7), 0, 255);
        return faces;
    }

    private static byte Widened(byte b)
    {
        int v = b >> 3;
        return (byte)((v << 3) | (v >> 2));
    }

    [Fact]
    public void A_view_unpacks_to_its_faces_at_five_bits_a_channel()
    {
        byte[] faces = Faces(1);

        Assert.True(PortalViewWire.TryUnpack(PortalViewWire.Pack(faces), out byte[] back));

        Assert.Equal(faces.Select(Widened).ToArray(), back);
    }

    [Fact]
    public void Full_and_empty_channels_survive_the_packing()
    {
        var faces = new byte[PortalViewWire.FacesBytes];
        for (int i = 0; i < faces.Length; i += 2)
            faces[i] = 255;

        Assert.True(PortalViewWire.TryUnpack(PortalViewWire.Pack(faces), out byte[] back));

        Assert.Equal(faces, back);
    }

    [Fact]
    public void A_blob_cut_short_or_of_too_few_faces_is_refused()
    {
        byte[] packed = PortalViewWire.Pack(Faces(2));

        Assert.False(PortalViewWire.TryUnpack(packed.AsSpan(0, packed.Length / 2), out _));
        Assert.False(PortalViewWire.TryUnpack([], out _));

        using var output = new MemoryStream();
        using (var z = new System.IO.Compression.ZLibStream(output, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
            z.Write(new byte[PortalViewWire.FacesBytes - 3]);
        Assert.False(PortalViewWire.TryUnpack(output.ToArray(), out _));
    }

    [Fact]
    public void A_value_past_five_bits_is_refused()
    {
        using var output = new MemoryStream();
        var values = new byte[PortalViewWire.FacesBytes];
        values[0] = 32;
        using (var z = new System.IO.Compression.ZLibStream(output, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
            z.Write(values);

        Assert.False(PortalViewWire.TryUnpack(output.ToArray(), out _));
    }

    [Fact]
    public void A_chunk_carries_its_portal_serial_place_and_bytes()
    {
        byte[] packed = new byte[PortalViewWire.ChunkBytes * 2 + 10];
        new Random(3).NextBytes(packed);

        byte[] last = PortalViewWire.Chunk(7, 9, packed, 2);

        Assert.True(PortalViewWire.TryReadChunk(last, out int portal, out int serial, out int index, out int count, out var body));
        Assert.Equal((7, 9, 2, 3), (portal, serial, index, count));
        Assert.Equal(packed[(PortalViewWire.ChunkBytes * 2)..], body.ToArray());
        Assert.False(PortalViewWire.TryReadChunk(last.AsSpan(0, 5), out _, out _, out _, out _, out _));
    }

    [Fact]
    public void Parts_in_any_order_make_the_blob_once_the_last_is_in()
    {
        var parts = new PortalViewParts();
        byte[] blob = [1, 2, 3, 4, 5, 6, 7];

        Assert.Null(parts.Add(4, 3, 1, 2, 3, blob.AsSpan(6, 1), 3));
        Assert.Null(parts.Add(4, 3, 1, 0, 3, blob.AsSpan(0, 3), 3));
        byte[]? whole = parts.Add(4, 3, 1, 1, 3, blob.AsSpan(3, 3), 3);

        Assert.Equal(blob, whole);
        Assert.Equal(0, parts.Pending);
    }

    [Fact]
    public void A_part_of_a_newer_serial_starts_the_blob_over()
    {
        var parts = new PortalViewParts();

        parts.Add(4, 3, 1, 0, 2, [1], 3);
        Assert.Null(parts.Add(4, 3, 2, 1, 2, [9], 3));       // serial 2's second part: serial 1's first is not its
        Assert.Equal([8, 9], parts.Add(4, 3, 2, 0, 2, [8], 3));
    }

    [Fact]
    public void A_part_out_of_range_repeated_or_too_long_is_dropped()
    {
        var parts = new PortalViewParts();

        Assert.Null(parts.Add(4, 3, 1, 2, 2, [1], 3));        // index past the count
        Assert.Null(parts.Add(4, 3, 1, 0, 2, [1, 2, 3, 4], 3));  // longer than a part
        Assert.Equal(0, parts.Pending);
        parts.Add(4, 3, 1, 0, 2, [1], 3);
        Assert.Null(parts.Add(4, 3, 1, 0, 2, [5], 3));        // the same part again
        Assert.Equal([1, 2], parts.Add(4, 3, 1, 1, 2, [2], 3));
    }
}
