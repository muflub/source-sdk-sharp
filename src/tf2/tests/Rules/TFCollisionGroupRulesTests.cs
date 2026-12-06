extern alias client;
using SourceSharp.Abi;
using SourceSharp.Shared;
using TF2.Shared.Rules;
using Xunit;
using CAbi = client::SourceSharp.Abi;
using ClientRules = client::TF2.Shared.Rules.TFCollisionGroupRules;

namespace TF2.Tests.Rules;

/// <summary>
/// <see cref="TFCollisionGroupRules"/>: <c>CTFGameRules::ShouldCollide</c> (tf_gamerules.cpp:18000-18116) over TF's
/// groups with stock's numbers (tf_shareddefs.h:1315-1329), registered on both sides.
/// </summary>
public sealed class TFCollisionGroupRulesTests
{
    private const int None = (int)EngineCollisionGroup.None;
    private const int Debris = (int)EngineCollisionGroup.Debris;
    private const int Player = (int)EngineCollisionGroup.Player;
    private const int PlayerMovement = (int)EngineCollisionGroup.PlayerMovement;
    private const int Weapon = (int)EngineCollisionGroup.Weapon;
    private const int Projectile = (int)EngineCollisionGroup.Projectile;

    private static readonly CollisionGroups TF = CollisionGroups.Of(new TFCollisionGroupRules());

    [Fact]
    public void The_groups_are_stocks_numbers()
    {
        Assert.Equal(new[] { 20, 21, 22, 23, 24, 25, 26, 27, 28 },
                     new[] { TFCollisionGroup.Grenades, TFCollisionGroup.Object, TFCollisionGroup.ObjectSolidToPlayerMovement,
                             TFCollisionGroup.CombatObject, TFCollisionGroup.Rockets, TFCollisionGroup.RespawnRooms,
                             TFCollisionGroup.Tank, TFCollisionGroup.RocketButNotWithOtherRockets, TFCollisionGroup.Count });
        Assert.Equal(TFCollisionGroup.Count, TF.Count);
    }

    [Fact]
    public void A_grenade_never_meets_a_players_body_or_movement()
    {
        Assert.False(TF.Collide(TFCollisionGroup.Grenades, Player));
        Assert.False(TF.Collide(Player, TFCollisionGroup.Grenades));
        Assert.False(TF.Collide(PlayerMovement, TFCollisionGroup.Grenades));
    }

    [Fact]
    public void A_grenade_meets_the_world_and_props_but_not_another_grenade()
    {
        Assert.True(TF.Collide(TFCollisionGroup.Grenades, None));
        Assert.True(TF.Collide(TFCollisionGroup.Grenades, (int)EngineCollisionGroup.Interactive));
        Assert.False(TF.Collide(TFCollisionGroup.Grenades, TFCollisionGroup.Grenades));
    }

    [Fact]
    public void A_rocket_meets_a_players_body_not_his_movement()
    {
        Assert.True(TF.Collide(Player, TFCollisionGroup.Rockets));
        Assert.False(TF.Collide(PlayerMovement, TFCollisionGroup.Rockets));
        Assert.True(TF.Collide(Player, TFCollisionGroup.RocketButNotWithOtherRockets));
        Assert.False(TF.Collide(PlayerMovement, TFCollisionGroup.RocketButNotWithOtherRockets));
    }

    [Fact]
    public void A_rocket_passes_weapons_grenades_and_projectiles()
    {
        foreach (int other in new[] { Weapon, TFCollisionGroup.Grenades, Projectile })
        {
            Assert.False(TF.Collide(other, TFCollisionGroup.Rockets), $"{other} with a rocket");
            Assert.False(TF.Collide(other, TFCollisionGroup.RocketButNotWithOtherRockets), $"{other} with a rocket of the other kind");
        }
    }

    [Fact]
    public void Two_rockets_meet_unless_one_is_the_kind_that_passes_rockets()
    {
        Assert.True(TF.Collide(TFCollisionGroup.Rockets, TFCollisionGroup.Rockets));
        Assert.False(TF.Collide(TFCollisionGroup.Rockets, TFCollisionGroup.RocketButNotWithOtherRockets));
        Assert.False(TF.Collide(TFCollisionGroup.RocketButNotWithOtherRockets, TFCollisionGroup.RocketButNotWithOtherRockets));
    }

    [Fact]
    public void A_respawn_room_meets_players_alone()
    {
        Assert.True(TF.Collide(Player, TFCollisionGroup.RespawnRooms));
        Assert.True(TF.Collide(PlayerMovement, TFCollisionGroup.RespawnRooms));
        Assert.False(TF.Collide(None, TFCollisionGroup.RespawnRooms));
        Assert.False(TF.Collide(TFCollisionGroup.Rockets, TFCollisionGroup.RespawnRooms));
    }

    [Fact]
    public void No_player_meets_a_combat_object_or_the_tank()
    {
        foreach (int player in new[] { Player, PlayerMovement })
        {
            Assert.False(TF.Collide(player, TFCollisionGroup.CombatObject));
            Assert.False(TF.Collide(player, TFCollisionGroup.Tank));
        }
    }

    [Fact]
    public void A_building_is_solid_to_players_and_their_movement_in_the_matrix()
    {
        // Stock's matrix passes both building groups to the base, which collides them: the team pass is the
        // building's own ShouldCollide (baseobject_shared.cpp:464-490).
        foreach (int group in new[] { TFCollisionGroup.Object, TFCollisionGroup.ObjectSolidToPlayerMovement })
        {
            Assert.True(TF.Collide(Player, group));
            Assert.True(TF.Collide(PlayerMovement, group));
        }
    }

    [Fact]
    public void A_players_movement_passes_projectiles()
    {
        Assert.True(CollisionRules.ShouldCollide(EngineCollisionGroup.PlayerMovement, EngineCollisionGroup.Projectile));
        Assert.False(TF.Collide(PlayerMovement, Projectile));
    }

    [Fact]
    public void Among_the_shared_groups_TF_differs_only_in_a_players_movement_against_projectiles()
    {
        uint[] shared = CollisionRules.BuildMatrix(), rows = TF.Rows();
        var differ = new List<(int, int)>();
        for (int a = 0; a < shared.Length; a++)
        for (int b = 0; b < shared.Length; b++)
        {
            if (((shared[a] >> b) & 1) != ((rows[a] >> b) & 1))
                differ.Add((a, b));
        }

        Assert.Equal(new List<(int, int)> { (PlayerMovement, Projectile), (Projectile, PlayerMovement) }, differ);
    }

    [Fact]
    public void Debris_still_meets_nothing_of_TFs()
    {
        for (int group = TFCollisionGroup.Grenades; group < TFCollisionGroup.Count; group++)
            Assert.False(TF.Collide(Debris, group), $"debris with {group}");
    }

    [Fact]
    public void The_server_registration_gives_the_server_TFs_matrix()
    {
        var c = new ServiceContainer();
        SideServices.Register(c, Side.Server, new[] { typeof(TFCollisionGroupRules) });

        CollisionGroups groups = CollisionGroups.Resolve(c);
        Assert.Equal(TFCollisionGroup.Count, groups.Count);
        Assert.False(groups.Collide(TFCollisionGroup.Grenades, Player));
    }

    [Fact]
    public void The_client_registration_gives_the_client_TFs_matrix()
    {
        var c = new CAbi.ServiceContainer();
        CAbi.SideServices.Register(c, Side.Client, new[] { typeof(ClientRules) });

        CAbi.CollisionGroups groups = CAbi.CollisionGroups.Resolve(c);
        Assert.Equal(TFCollisionGroup.Count, groups.Count);
        Assert.False(groups.Collide(TFCollisionGroup.Grenades, Player));
    }
}
