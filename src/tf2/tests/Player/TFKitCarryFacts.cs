using SourceSharp.Abi;

using TF2.Server.Player;
using TF2.Shared;

using Xunit;

namespace TF2.Tests.Player;

/// <summary>
/// A carried player's kit items across a hot reload (2026-12-06, live on
/// tf2_descent): the reloaded build's item store was empty, so every attribute
/// fell away until his next spawn (a hero's max health stood at the class's).
/// </summary>
public class TFKitCarryFacts
{
    [Fact]
    public void A_carried_players_kit_items_and_manager_are_built_again()
    {
        var rig = new PlayerRig().As(TFClass.Soldier);
        Assert.Equal(0, rig.Items.Count(PlayerRig.Index));   // the reloaded build's empty store

        var services = new ServiceContainer().AddInstance(rig.Loadout);
        Assert.True(new TFKitCarry(services, rig.Log).AttachCarried(PlayerRig.Player));

        Assert.True(rig.Items.Count(PlayerRig.Index) >= 2, $"the Soldier's weapon items ({rig.Items.Count(PlayerRig.Index)})");
        Assert.NotNull(rig.Items.ManagerOf(PlayerRig.Index));
        Assert.Empty(rig.Engine.AllOf("Players.GiveItem"));
    }

    [Fact]
    public void A_composition_with_no_loadout_takes_the_player_up_and_builds_nothing()
    {
        var rig = new PlayerRig().As(TFClass.Soldier);

        Assert.True(new TFKitCarry(new ServiceContainer(), rig.Log).AttachCarried(PlayerRig.Player));
        Assert.Equal(0, rig.Items.Count(PlayerRig.Index));
    }
}
