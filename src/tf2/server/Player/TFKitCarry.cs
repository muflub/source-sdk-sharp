using SourceSharp.Abi;
using SourceSharp.Server;

using TF2.Server.Econ;

namespace TF2.Server.Player;

/// <summary>
/// A carried player's kit, built again at a hot reload: the items behind his
/// weapons and his own attribute manager (<see cref="TFPlayerItems"/>) and the
/// loadout's kit record are what the loadout made at his spawn, kept by a
/// build that the reload let go. Left empty, every attribute fell away until
/// his next spawn: a hero's max health stood at the class's (200 of 267, found
/// live on tf2_descent 2026-12-06), and every unlock lost its stats. The
/// loadout's own walk rebuilds them from his class and inventory, before the
/// attribute slices (order 45, 46) read them; no weapon is given.
/// <para>
/// THROUGH THE LOCATOR, at the take-up and not before: the loadout is a mod
/// service the composite's source must not build for every player it
/// composes, and a composition without one (a test's) answers nothing here.
/// </para>
/// </summary>
public sealed class TFKitCarry(IServiceLocator services, ILog log) : IPlayerComponent
{
    public int Order => 44;

    public bool AttachCarried(EntityHandle player)
    {
        if (services.Resolve(typeof(TFLoadoutProvider)) is not TFLoadoutProvider loadout)
            return true;

        int weapons = loadout.Weapons(player).Count();
        log.Msg($"[TF2/Loadout] player {player.EntryIndex} carried across the reload: his kit's items rebuilt " +
                $"({weapons} weapon row(s))\n");
        return true;
    }

    public void Attach(EntityHandle player) { }

    public void Tick(float now) { }

    public void Detach() { }
}
