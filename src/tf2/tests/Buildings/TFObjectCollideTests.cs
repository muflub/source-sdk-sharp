using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;
using SourceSharp.Tests;

using TF2.Server.Buildings;
using TF2.Shared;
using TF2.Shared.Rules;

using Xunit;

namespace TF2.Tests.Buildings;

/// <summary>
/// Buildings in stock's collision groups (CBaseObject::Spawn's SetSolidToPlayers, tf_obj.cpp:386, 3368-3379, over
/// objects.txt's SolidToPlayerMovement; the sapper's CBaseObjectUpgrade COMBATOBJECT) and their player-movement team
/// arm (<see cref="TFObjectCollide"/>, CBaseObject::ShouldCollide, baseobject_shared.cpp:464-490).
/// </summary>
public sealed class TFObjectCollideTests
{
    private const int RedMoverMask = TFContents.BlueTeam;   // CTFGameMovement::PlayerSolidMask: the other team's bit
    private const int BlueMoverMask = TFContents.RedTeam;

    private static int SpawnedGroup(BuildingsRig rig, EntityHandle building)
    {
        EngineCall? set = rig.Engine.AllOf("EntityPhysics.SetCollisionGroup").LastOrDefault(c => c.ArgAs<EntityHandle>(0) == building);
        Assert.True(set is not null, "the building set no collision group");
        return (int)set!.Value.ArgAs<CollisionGroup>(1);
    }

    [Fact]
    public void A_sentry_spawns_in_the_object_group()
    {
        var rig = new BuildingsRig();
        var sentry = rig.Spawn<TFSentryGun>(TFSentryGun.MapClass);
        Assert.Equal(TFCollisionGroup.Object, SpawnedGroup(rig, sentry.Handle));
    }

    [Fact]
    public void A_dispenser_spawns_in_the_object_group()
    {
        var rig = new BuildingsRig();
        var dispenser = rig.Spawn<TFDispenser>(TFDispenser.MapClass);
        Assert.Equal(TFCollisionGroup.Object, SpawnedGroup(rig, dispenser.Handle));
    }

    [Fact]
    public void A_teleporter_spawns_solid_to_every_players_movement()
    {
        var rig = new BuildingsRig();
        var teleporter = rig.Spawn<TFTeleporter>(TFTeleporter.MapClass);
        Assert.Equal(TFCollisionGroup.ObjectSolidToPlayerMovement, SpawnedGroup(rig, teleporter.Handle));
    }

    [Fact]
    public void A_sapper_spawns_in_the_combat_object_group()
    {
        var rig = new BuildingsRig();
        var sapper = rig.Spawn<TFSapper>(TFSapper.MapClass);
        Assert.Equal(TFCollisionGroup.CombatObject, SpawnedGroup(rig, sapper.Handle));
    }

    [Fact]
    public void A_teammates_movement_walks_through_an_object()
    {
        Assert.False(TFObjectCollide.Collides(TFCollisionGroup.Object, (int)TFTeam.Red, RedMoverMask));
        Assert.False(TFObjectCollide.Collides(TFCollisionGroup.Object, (int)TFTeam.Blue, BlueMoverMask));
    }

    [Fact]
    public void An_enemys_movement_is_stopped_by_an_object()
    {
        Assert.True(TFObjectCollide.Collides(TFCollisionGroup.Object, (int)TFTeam.Red, BlueMoverMask));
        Assert.True(TFObjectCollide.Collides(TFCollisionGroup.Object, (int)TFTeam.Blue, RedMoverMask));
    }

    [Fact]
    public void A_teleporter_stops_a_teammates_movement_too()
        => Assert.True(TFObjectCollide.Collides(TFCollisionGroup.ObjectSolidToPlayerMovement, (int)TFTeam.Red, RedMoverMask));

    [Fact]
    public void The_rule_leaves_every_trace_but_a_players_movement_alone()
    {
        var rig = new BuildingsRig();
        var builder = rig.AddBuilder();
        var sentry = rig.Spawn<TFSentryGun>(TFSentryGun.MapClass);
        sentry.StartPlacement(builder);
        var rule = new TFObjectCollide(rig.Registry);
        Assert.True(sentry.Team is (int)TFTeam.Red or (int)TFTeam.Blue, $"the builder's team is {sentry.Team}");

        // A mask with neither team's bit, which the movement arm would refuse.
        Assert.True(rule.ShouldCollide(EntityHandle.None, sentry.Handle, CollisionGroup.None, 0));
        Assert.True(rule.ShouldCollide(EntityHandle.None, sentry.Handle, (CollisionGroup)EngineCollisionGroup.Player, 0));
        Assert.False(rule.ShouldCollide(EntityHandle.None, sentry.Handle, TFTeamCollision.PlayerMovement, 0));
    }

    [Fact]
    public void The_rule_asks_the_objects_team_for_a_players_movement()
    {
        var rig = new BuildingsRig();
        var builder = rig.AddBuilder();
        var sentry = rig.Spawn<TFSentryGun>(TFSentryGun.MapClass);
        sentry.StartPlacement(builder);
        var rule = new TFObjectCollide(rig.Registry);
        int team = sentry.Team;
        Assert.True(team is (int)TFTeam.Red or (int)TFTeam.Blue, $"the builder's team is {team}");
        int own = team == (int)TFTeam.Red ? RedMoverMask : BlueMoverMask;
        int enemy = team == (int)TFTeam.Red ? BlueMoverMask : RedMoverMask;

        Assert.False(rule.ShouldCollide(EntityHandle.None, sentry.Handle, TFTeamCollision.PlayerMovement, own));
        Assert.True(rule.ShouldCollide(EntityHandle.None, sentry.Handle, TFTeamCollision.PlayerMovement, enemy));
    }
}
