using SourceSharp.Abi;
using SourceSharp.Server;

using TF2.Descent.Server.Items;

namespace TF2.Descent.Server.Save;

/// <summary>
/// <c>tf2_descent_save_fresh [slot]</c>: retires the unhosted save of the player in the slot (1, a
/// listen server's own player, by default): the save and its backup are moved aside, nothing of
/// the hero playing is written again, and the next start is a new hero. The other way to a fresh
/// hero is to start with <see cref="HeroSaveFiles.FreshFlag"/>. Hosted it is refused: the host
/// holds the character.
/// </summary>
[ConCommand("tf2_descent_save_fresh", Help = "tf2_descent_save_fresh [player slot]: move the unhosted save aside; the next start is a new hero (unhosted only).")]
public sealed class SaveFreshCommand(HostService host, HeroSaveFiles files, IConnectedClients clients, ILog log)
{
    public void Execute([ArgRange(1, 64)] int slot = 1)
    {
        if (host.Mode == HostingMode.Hosted)
        {
            log.Warning("[TF2Descent/Save] tf2_descent_save_fresh: refused hosted, where the host holds the character\n");
            return;
        }
        if (HeroKeys.Unhosted(clients, slot) is not { } key)
        {
            log.Warning($"[TF2Descent/Save] tf2_descent_save_fresh: no player in slot {slot}\n");
            return;
        }

        bool retired = files.Retire(key);
        log.Msg(retired
            ? $"[TF2Descent/Save] tf2_descent_save_fresh: {key}'s save is moved aside and no longer written; the next start is a new hero\n"
            : $"[TF2Descent/Save] tf2_descent_save_fresh: {key} has no save ({files.Off ?? files.Directory}); nothing more of this hero is written\n");
    }
}
