using SourceSharp.Abi;
using SourceSharp.Client;

using TF2.Descent.Shared;

namespace TF2.Descent.Client.Reload;

/// <summary>
/// After a client hot reload (plan_descent_logic L35) every cache the server's messages filled is
/// empty: the belt, the inventory, the sheet, the skills, the automap, the bestiary, the party,
/// the loot seats. Rather than carry each, the reloaded client asks the server for them again
/// (<see cref="ResyncMessage"/>), which answers with what it sends at a spawn. Carries one byte
/// of its own: the reload's walk restores no participant whose section the build before left
/// empty, so an empty one would never ask.
/// </summary>
[HotReload(HotReload.Carried, "one byte, so the reloaded client's walk restores it and it asks")]
[SideService(Side.Client)]
public sealed class ResyncOnReload(IEngineNetworking network, ILog log) : IReloadParticipant
{
    /// <summary>Whether the last restore's ask reached the channel.</summary>
    public bool Asked { get; private set; }

    public void Save(ReloadWriter writer) => writer.Write(true);

    public void Restore(ReloadReader reader)
    {
        _ = reader.ReadBool();
        Asked = network.SendServerMessage(ResyncMessage.Key, []);
        log.Msg(Asked
            ? "[TF2Descent/Reload] the client's views asked of the server again after the reload\n"
            : "[TF2Descent/Reload] the client's views could not be asked again: no channel to the server\n");
    }
}
