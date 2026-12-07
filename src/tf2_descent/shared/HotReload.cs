namespace TF2.Descent.Shared;

/// <summary>What becomes of a service's state across a hot reload (plan_descent_logic L35).</summary>
public enum HotReload
{
    /// <summary>
    /// Carried: written by the build that goes and read back by the one that comes, by the service
    /// itself (the server's <c>ISaveCustom</c>, the client's <c>IReloadParticipant</c>) or by the
    /// service <see cref="HotReloadAttribute.By"/> names.
    /// </summary>
    Carried,

    /// <summary>
    /// Rebuilt: made again by the reloaded build from what was carried or what stands (the entities,
    /// the carried players, the level's files): at its <c>OnLevelCarried</c>, a carried client
    /// (<c>OnClientCarried</c>), a resend (<c>Resync</c>), a carried player component
    /// (<c>AttachCarried</c>), or by the service <see cref="HotReloadAttribute.By"/> names.
    /// </summary>
    Rebuilt,

    /// <summary>Lost on purpose, with the reason: a counter, a cache filled again on first ask, a frame's scratch, a constant table.</summary>
    Transient,
}

/// <summary>
/// The census mark of a TF2 Descent service that holds state (plan_descent_logic L35): what a hot
/// reload does with it, and why. The census fact (<c>HotReloadCensusTests</c>) fails a service that
/// holds state and carries no mark, a <see cref="HotReload.Carried"/> one that carries nothing,
/// and a <see cref="HotReload.Rebuilt"/> one that nothing rebuilds, so a new service cannot
/// silently lose its state at the next reload (the frozen horde and empty belt of 2026-12-06).
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class HotReloadAttribute(HotReload fate, string why) : Attribute
{
    public HotReload Fate { get; } = fate;

    public string Why { get; } = why;

    /// <summary>The service that carries or rebuilds this one's state, when it is not this one.</summary>
    public Type? By { get; init; }
}
