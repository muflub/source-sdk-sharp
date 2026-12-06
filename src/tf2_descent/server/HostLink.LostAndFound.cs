using System.Buffers.Binary;
using SourceSharp.Host.Sdk;

namespace TF2.Descent.Server;

/// <summary>One of a hero's entries in the host's Lost &amp; Found: when it went there and the instance its corpse lay on.</summary>
public sealed record HostLostEntry(string Id, DateTimeOffset Since, string OriginInstance);

/// <summary>
/// What the host's Lost &amp; Found holds of a hero (SDK <c>LostAndFound.List</c>: the reap of an instance moves the
/// corpses on it there, D-H18), and the newest of its entries he has been told of, kept in his character's store
/// (<c>lost_told</c>), so a notice is given once whichever server he stands on. Every task completes on the game
/// thread. Unhosted, nothing calls it.
/// </summary>
public interface IHostLostAndFound
{
    /// <summary>The hero's entries; null when he holds no lease here or the host refused (logged).</summary>
    Task<IReadOnlyList<HostLostEntry>?> Lost(string steamId);

    /// <summary>The newest entry time (Unix ms) the hero was told of; 0 when never; null when it could not be read (logged).</summary>
    Task<long?> ToldUpTo(string steamId);

    /// <summary>Records that the hero was told of every entry up to <paramref name="unixMs"/>; false on a refusal (logged).</summary>
    Task<bool> SetToldUpTo(string steamId, long unixMs);
}

public sealed partial class HostLink : IHostLostAndFound
{
    /// <summary>The character store's key of the newest Lost &amp; Found entry its hero was told of.</summary>
    public const string LostToldKey = "lost_told";

    async Task<IReadOnlyList<HostLostEntry>?> IHostLostAndFound.Lost(string steamId)
    {
        var listed = await Leased(steamId, (sdk, held) => sdk.LostAndFound.List(held.Lease.CharacterId));
        if (!listed.Ok)
        {
            LostRefused("list the Lost & Found of", steamId, listed.Refusal!);
            return null;
        }
        return [.. listed.Value.Select(e => new HostLostEntry(e.Id, e.Since, e.OriginInstance))];
    }

    async Task<long?> IHostLostAndFound.ToldUpTo(string steamId)
    {
        var got = await Leased(steamId, (sdk, held) => sdk.Store.Character(held.Lease).Get(LostToldKey));
        if (!got.Ok)
        {
            LostRefused("read the Lost & Found notices of", steamId, got.Refusal!);
            return null;
        }
        return got.Value is { Value.Length: 8 } entry ? BinaryPrimitives.ReadInt64LittleEndian(entry.Value) : 0;
    }

    async Task<bool> IHostLostAndFound.SetToldUpTo(string steamId, long unixMs)
    {
        var value = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(value, unixMs);
        var set = await Leased(steamId, (sdk, held) => sdk.Store.Character(held.Lease).Set(LostToldKey, value));
        if (!set.Ok)
            LostRefused("record the Lost & Found notices of", steamId, set.Refusal!);
        return set.Ok;
    }

    private void LostRefused(string what, string steamId, HostRefusal refusal) =>
        _log.Warning($"[TF2Descent/Corpse] the host refused to {what} {steamId}: {refusal.Error} ({refusal.Reason})\n");
}
