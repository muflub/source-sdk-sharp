using System.Buffers.Binary;

using SourceSharp.Abi;
using TF2.Descent.Shared;

namespace TF2.Descent.Server.Portal;

/// <summary>Where the portals' views are kept between a level and the town: bytes by key.</summary>
public interface IPortalViewStore
{
    /// <summary>The blob under <paramref name="key"/>, or null when none is kept (or it cannot be read).</summary>
    Task<byte[]?> Get(string key);

    /// <summary>Keeps <paramref name="blob"/> under <paramref name="key"/>, in place of any; false when refused.</summary>
    Task<bool> Set(string key, byte[] blob);
}

/// <summary>
/// The host's TOWN store as the views use it (D-H17: one space every hub and level shares; a value
/// at most 64 KiB). A view can be larger, so it is kept in parts: <c>key/0</c>, <c>key/1</c>, ...
/// of at most <see cref="PartBytes"/>, written first, then the head under <c>key</c> (the part
/// count, a little-endian u16), so a reader never finds a head whose parts are not all written.
/// Unhosted, the same contract over this process's memory: the level change keeps the process.
/// </summary>
[HotReload(HotReload.Transient, "the portals' pictures are captured again")]
[SideService(Side.Server, As = [typeof(IPortalViewStore)])]
public sealed class PortalViewStore(IPortalRoute route, IHostTownStore host, ILog log) : IPortalViewStore
{
    /// <summary>A part's most bytes: under the host's 64 KiB value limit.</summary>
    public const int PartBytes = 60 * 1024;

    private readonly Dictionary<string, byte[]> _memory = new(StringComparer.Ordinal);

    public async Task<byte[]?> Get(string key)
    {
        if (!route.Hosted)
            return _memory.TryGetValue(key, out byte[]? kept) ? kept : null;

        byte[]? head = await host.Get(key);
        if (head is not { Length: 2 })
            return null;
        int count = BinaryPrimitives.ReadUInt16LittleEndian(head);
        if (count == 0)
            return null;
        using var blob = new MemoryStream();
        for (int i = 0; i < count; i++)
        {
            byte[]? part = await host.Get(PartKey(key, i));
            if (part is null)
            {
                log.Warning($"[TF2Descent/PortalView] {key}: part {i} of {count} is missing\n");
                return null;
            }
            blob.Write(part);
        }
        return blob.ToArray();
    }

    public async Task<bool> Set(string key, byte[] blob)
    {
        if (!route.Hosted)
        {
            _memory[key] = blob;
            return true;
        }

        int count = Math.Max(1, (blob.Length + PartBytes - 1) / PartBytes);
        if (count > ushort.MaxValue)
            return false;
        for (int i = 0; i < count; i++)
        {
            int at = i * PartBytes;
            if (!await host.Set(PartKey(key, i), blob.AsSpan(at, Math.Min(PartBytes, blob.Length - at)).ToArray()))
                return false;
        }
        var head = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(head, (ushort)count);
        return await host.Set(key, head);
    }

    /// <summary>The key of a view's part <paramref name="index"/>.</summary>
    public static string PartKey(string key, int index) => key + "/" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
