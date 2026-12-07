using SourceSharp.Abi;

using TF2.Descent.Shared;

namespace TF2.Descent.Server.Reload;

/// <summary>
/// A sender of a player's client views (his items, sheet, skills, belt, wear, automap, bestiary,
/// party, the loot seats he holds): sends him everything again, as at his spawn, with nothing else
/// a spawn does. Asked by <see cref="ClientResync"/>.
/// </summary>
public interface IClientResync
{
    void Resync(int playerIndex);
}

/// <summary>
/// A hot reload of either side (plan_descent_logic L35) leaves a client's views out of step with
/// the server: a server reload carried his state but its senders know nothing sent, and a client
/// reload threw away every cache the server's messages filled (the user's empty belt and map,
/// 2026-12-06). Each carried player (<see cref="OnClientCarried"/>) and each client that asks
/// after its own reload (<see cref="ResyncMessage.Key"/>, sent by the client's
/// <c>ResyncOnReload</c>) is sent every view again by every <see cref="IClientResync"/>.
/// </summary>
[HotReload(HotReload.Transient, "counters for the dev readout, which start again")]
[SideService(Side.Server)]
public sealed class ClientResync(IHooks<IClientResync> senders, ILog log) : IClientLifecycle
{
    /// <summary>Late in TF2 Descent's block: after the hero, his ledger and his kit are taken up.</summary>
    public int ClientLifecycleOrder => ModStages.First + 2102;

    /// <summary>Times a player was sent his views again.</summary>
    public int Resyncs { get; private set; }

    public void OnClientCarried(int entIndex) => Resync(entIndex, "the server's hot reload");

    public bool OnClientMessage(int entIndex, string key, ReadOnlySpan<byte> payload)
    {
        if (key != ResyncMessage.Key)
            return false;
        Resync(entIndex, "his client's hot reload");
        return true;
    }

    private void Resync(int entIndex, string why)
    {
        senders.Each(nameof(IClientResync.Resync), s => s.Resync(entIndex));
        Resyncs++;
        log.Msg($"[TF2Descent/Reload] player {entIndex}'s views sent again after {why}: {senders.All.Count} sender(s)\n");
    }
}
