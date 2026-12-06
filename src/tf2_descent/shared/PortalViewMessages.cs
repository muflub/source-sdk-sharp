using System.Buffers.Binary;
using System.IO.Compression;

using SourceSharp.Abi;

// Compiled into both TF2.Descent.Server and TF2.Descent.Client (plan_side_isolation §2.4): a
// town portal's view on its way (the death plan's M5). The capturing client sends the six faces
// up to its level server in chunks; the server keeps them; a town server sends them down to its
// clients in user messages, and each client writes the cube its exit pad draws.

namespace TF2.Descent.Shared;

/// <summary>
/// The view's bytes on the wire: the six RGB888 faces (<see cref="Side"/> square, in stock
/// buildcubemaps' face order) packed into one blob, cut into numbered parts. Packed is
/// <see cref="Bits"/> bits a channel (RGB555), each value less the average of its left and upper
/// neighbours on its face (PNG's Average filter), deflated: about 54 KB for a town view, where the
/// faces deflated as they are took 130 KB and a user message carries 200 bytes (measured on a
/// capture in tf2_descent_town, 2026-12-05). The plan's JPEG has no encoder in the runtime.
/// </summary>
public static class PortalViewWire
{
    /// <summary>The client's chunks up to the server (<c>IEngineNetworking.SendServerMessage</c>).</summary>
    public const string Key = "tf2_descent:portalview";

    /// <summary>A face's side in pixels (the plan's 6 x 128²).</summary>
    public const int Side = 128;

    public const int Faces = 6;

    /// <summary>The six faces' RGB888 bytes, unpacked.</summary>
    public const int FacesBytes = Faces * Side * Side * 3;

    /// <summary>The longest blob carried: the faces deflated, which never grows them past this.</summary>
    public const int MaxPacked = FacesBytes + FacesBytes / 64 + 1024;

    /// <summary>A part's header: portal, serial, index, count (four little-endian u16).</summary>
    public const int HeaderBytes = 8;

    /// <summary>The blob bytes in one client chunk: a SourceSharp client message carries about 4 KiB.</summary>
    public const int ChunkBytes = 3584;

    /// <summary>The bits a channel keeps on the wire.</summary>
    public const int Bits = 5;

    /// <summary>The six faces packed: quantised to <see cref="Bits"/> bits, Average-filtered per face, deflated (zlib).</summary>
    public static byte[] Pack(ReadOnlySpan<byte> faces)
    {
        if (faces.Length != FacesBytes)
            throw new ArgumentException($"six {Side}x{Side} RGB888 faces are {FacesBytes} bytes, not {faces.Length}", nameof(faces));
        var filtered = new byte[FacesBytes];
        const int row = Side * 3, face = Side * row;
        for (int i = 0; i < FacesBytes; i++)
        {
            int inFace = i % face;
            int left = inFace % row >= 3 ? faces[i - 3] >> (8 - Bits) : 0;
            int up = inFace >= row ? faces[i - row] >> (8 - Bits) : 0;
            filtered[i] = (byte)((faces[i] >> (8 - Bits)) - ((left + up) >> 1));
        }
        using var output = new MemoryStream();
        using (var z = new ZLibStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
            z.Write(filtered);
        return output.ToArray();
    }

    /// <summary>
    /// The faces a blob holds, each channel's <see cref="Bits"/> bits widened back to eight (the
    /// high bits repeated below); false for a blob that is not exactly six faces packed.
    /// </summary>
    public static bool TryUnpack(ReadOnlySpan<byte> packed, out byte[] faces)
    {
        faces = [];
        if (packed.IsEmpty || packed.Length > MaxPacked)
            return false;
        var values = new byte[FacesBytes];
        try
        {
            using var input = new MemoryStream(packed.ToArray(), writable: false);
            using var z = new ZLibStream(input, CompressionMode.Decompress);
            int read = 0;
            while (read < values.Length)
            {
                int n = z.Read(values, read, values.Length - read);
                if (n == 0)
                    return false;
                read += n;
            }
            if (z.ReadByte() != -1)
                return false;
        }
        catch (InvalidDataException)
        {
            return false;
        }

        const int row = Side * 3, face = Side * row, max = (1 << Bits) - 1;
        for (int i = 0; i < FacesBytes; i++)
        {
            int inFace = i % face;
            int left = inFace % row >= 3 ? values[i - 3] : 0;
            int up = inFace >= row ? values[i - row] : 0;
            int v = (byte)(values[i] + ((left + up) >> 1));
            if (v > max)
                return false;
            values[i] = (byte)v;
        }
        for (int i = 0; i < FacesBytes; i++)
            values[i] = (byte)((values[i] << (8 - Bits)) | (values[i] >> (2 * Bits - 8)));
        faces = values;
        return true;
    }

    /// <summary>How many parts of <paramref name="partBytes"/> a blob of <paramref name="length"/> bytes takes.</summary>
    public static int PartCount(int length, int partBytes) => Math.Max(1, (length + partBytes - 1) / partBytes);

    /// <summary>Part <paramref name="index"/> of <paramref name="packed"/>'s client chunks: the header, then its bytes.</summary>
    public static byte[] Chunk(int portal, int serial, ReadOnlySpan<byte> packed, int index)
    {
        int count = PartCount(packed.Length, ChunkBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, count);
        ReadOnlySpan<byte> body = packed.Slice(index * ChunkBytes, Math.Min(ChunkBytes, packed.Length - index * ChunkBytes));
        var chunk = new byte[HeaderBytes + body.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(chunk, (ushort)portal);
        BinaryPrimitives.WriteUInt16LittleEndian(chunk.AsSpan(2), (ushort)serial);
        BinaryPrimitives.WriteUInt16LittleEndian(chunk.AsSpan(4), (ushort)index);
        BinaryPrimitives.WriteUInt16LittleEndian(chunk.AsSpan(6), (ushort)count);
        body.CopyTo(chunk.AsSpan(HeaderBytes));
        return chunk;
    }

    /// <summary>A client chunk read back; false for one too short to hold a header.</summary>
    public static bool TryReadChunk(ReadOnlySpan<byte> chunk, out int portal, out int serial, out int index, out int count, out ReadOnlySpan<byte> body)
    {
        portal = serial = index = count = 0;
        body = default;
        if (chunk.Length < HeaderBytes || chunk.Length > HeaderBytes + ChunkBytes)
            return false;
        portal = BinaryPrimitives.ReadUInt16LittleEndian(chunk);
        serial = BinaryPrimitives.ReadUInt16LittleEndian(chunk[2..]);
        index = BinaryPrimitives.ReadUInt16LittleEndian(chunk[4..]);
        count = BinaryPrimitives.ReadUInt16LittleEndian(chunk[6..]);
        body = chunk[HeaderBytes..];
        return true;
    }
}

/// <summary>
/// A blob put back together from its parts, one blob at a time per key: a part of a newer
/// serial starts over; a part out of range, of another count, or past <see cref="PortalViewWire.MaxPacked"/>
/// is dropped.
/// </summary>
public sealed class PortalViewParts
{
    private sealed class Blob(int serial, int count)
    {
        public int Serial { get; } = serial;
        public int Count { get; } = count;
        public byte[]?[] Parts { get; } = new byte[]?[count];
        public int Have { get; set; }
        public int Bytes { get; set; }
    }

    private readonly Dictionary<(int Who, int Portal), Blob> _pending = [];

    /// <summary>Blobs under way.</summary>
    public int Pending => _pending.Count;

    /// <summary>
    /// Takes part <paramref name="index"/> of <paramref name="count"/> of <paramref name="who"/>'s
    /// blob for <paramref name="portal"/>; answers the whole blob once its last part is in, else null.
    /// </summary>
    public byte[]? Add(int who, int portal, int serial, int index, int count, ReadOnlySpan<byte> body, int partBytes)
    {
        int maxCount = PortalViewWire.PartCount(PortalViewWire.MaxPacked, partBytes);
        if (count <= 0 || count > maxCount || index < 0 || index >= count || body.IsEmpty || body.Length > partBytes)
            return null;

        var key = (who, portal);
        if (!_pending.TryGetValue(key, out var p) || p.Serial != serial || p.Count != count)
        {
            p = new Blob(serial, count);
            _pending[key] = p;
        }
        if (p.Parts[index] is not null)
            return null;
        if (p.Bytes + body.Length > PortalViewWire.MaxPacked)
        {
            _pending.Remove(key);
            return null;
        }
        p.Parts[index] = body.ToArray();
        p.Have++;
        p.Bytes += body.Length;
        if (p.Have < p.Count)
            return null;

        _pending.Remove(key);
        var blob = new byte[p.Bytes];
        int at = 0;
        foreach (byte[]? part in p.Parts)
        {
            part!.CopyTo(blob, at);
            at += part.Length;
        }
        return blob;
    }

    /// <summary>Drops everything under way from <paramref name="who"/>.</summary>
    public void Forget(int who)
    {
        foreach (var key in _pending.Keys.Where(k => k.Who == who).ToList())
            _pending.Remove(key);
    }

    public void Clear() => _pending.Clear();
}

//-----------------------------------------------------------------------------
// Server -> client: capture a view here; a view's part.
//-----------------------------------------------------------------------------

/// <summary>The capturing client is asked to render portal <c>portal</c>'s view at a point.</summary>
public interface IPortalCaptureHook
{
    void OnPortalCapture(int portal, int serial, Vector origin);
}

/// <summary>A part of a portal's view, for the town's exit pad.</summary>
public interface IPortalViewPartHook
{
    void OnPortalViewPart(int portal, int serial, int index, int count, byte[] bytes);
}

/// <summary>The ask: portal number, the capture's serial, and where (the teleporter's eye point).</summary>
public partial struct PortalCapture
{
    public partial ushort Portal { get; set; }
    public partial ushort Serial { get; set; }
    public partial float X { get; set; }
    public partial float Y { get; set; }
    public partial float Z { get; set; }
}

[UserMessage(Name)]
public sealed class PortalCaptureMessage(IHooks<IPortalCaptureHook>? hooks) : IUserMessage<PortalCapture>
{
    /// <summary>For a side that registers the declaration without dispatching it.</summary>
    public PortalCaptureMessage() : this(null) { }

    public const string Name = "portal_capture";

    public void OnReceived(PortalCapture message)
    {
        int portal = message.Portal, serial = message.Serial;
        var at = new Vector(message.X, message.Y, message.Z);
        hooks?.Each(nameof(IPortalCaptureHook.OnPortalCapture), h => h.OnPortalCapture(portal, serial, at));
    }
}

/// <summary>A part of a view's blob: the town pad's portal number, the view's serial, which part of how many, its bytes.</summary>
public partial struct PortalViewPart
{
    /// <summary>The blob bytes in one part: a user message carries 255 bytes in all.</summary>
    public const int MaxBytes = 200;

    public partial ushort Portal { get; set; }
    public partial ushort Serial { get; set; }
    public partial ushort Index { get; set; }
    public partial ushort Count { get; set; }

    [UserMessageArray(MaxCount = MaxBytes)]
    public partial byte[] Bytes { get; set; }
}

[UserMessage(Name)]
public sealed class PortalViewPartMessage(IHooks<IPortalViewPartHook>? hooks) : IUserMessage<PortalViewPart>
{
    /// <summary>For a side that registers the declaration without dispatching it.</summary>
    public PortalViewPartMessage() : this(null) { }

    public const string Name = "portal_view";

    public void OnReceived(PortalViewPart message)
    {
        int portal = message.Portal, serial = message.Serial, index = message.Index, count = message.Count;
        byte[] bytes = message.Bytes ?? [];
        hooks?.Each(nameof(IPortalViewPartHook.OnPortalViewPart), h => h.OnPortalViewPart(portal, serial, index, count, bytes));
    }
}
