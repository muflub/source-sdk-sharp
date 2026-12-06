using SourceSharp.Host.Sdk;

namespace TF2.Descent.Server;

/// <summary>
/// The host's TOWN store (D-H17, SDK's <c>IHostStore.Town</c>): one space every hub and level
/// shares, bytes by key, at most 64 KiB a value. Every task completes on the game thread.
/// Unhosted, nothing calls it.
/// </summary>
public interface IHostTownStore
{
    /// <summary>The value under <paramref name="key"/>; null when there is none or the host refused (logged).</summary>
    Task<byte[]?> Get(string key);

    /// <summary>Writes <paramref name="value"/> under <paramref name="key"/>; false on a refusal (logged).</summary>
    Task<bool> Set(string key, byte[] value);
}

public sealed partial class HostLink : IHostTownStore
{
    Task<byte[]?> IHostTownStore.Get(string key) => Call(async sdk =>
    {
        var got = await sdk.Store.Town.Get(key);
        if (!got.Ok)
        {
            _log.Warning($"[TF2Descent/PortalView] the host refused to read {key}: {got.Refusal!.Error} ({got.Refusal.Reason})\n");
            return null;
        }
        return got.Value?.Value;
    });

    Task<bool> IHostTownStore.Set(string key, byte[] value) => Call(async sdk =>
    {
        var set = await sdk.Store.Town.Set(key, value);
        if (!set.Ok)
            _log.Warning($"[TF2Descent/PortalView] the host refused to write {key} ({value.Length} bytes): {set.Refusal!.Error} ({set.Refusal.Reason})\n");
        return set.Ok;
    });
}
