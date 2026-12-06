//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Shared;

namespace TF2.Shared.Rules;

/// <summary>
/// TF2's own collision groups, with stock's numbers (<c>tf_shareddefs.h:1315-1329</c>): the first is
/// <c>LAST_SHARED_COLLISION_GROUP</c> (<see cref="CollisionGroup.ModFirst"/>), so the int the engine
/// stores on the entity is stock's.
/// </summary>
public static class TFCollisionGroup
{
    /// <summary><c>TF_COLLISIONGROUP_GRENADES</c>: pipes, stickies, jars, cleavers; never a player.</summary>
    public const int Grenades = (int)CollisionGroup.ModFirst;

    /// <summary><c>TFCOLLISION_GROUP_OBJECT</c>: a building teammates pass and enemies' movement stops on.</summary>
    public const int Object = Grenades + 1;

    /// <summary><c>TFCOLLISION_GROUP_OBJECT_SOLIDTOPLAYERMOVEMENT</c>: a building every player's movement stops on.</summary>
    public const int ObjectSolidToPlayerMovement = Grenades + 2;

    /// <summary><c>TFCOLLISION_GROUP_COMBATOBJECT</c>: a building upgrade or a shield; no player meets it.</summary>
    public const int CombatObject = Grenades + 3;

    /// <summary><c>TFCOLLISION_GROUP_ROCKETS</c>: solid to players, not to their movement.</summary>
    public const int Rockets = Grenades + 4;

    /// <summary><c>TFCOLLISION_GROUP_RESPAWNROOMS</c>: collides with players only.</summary>
    public const int RespawnRooms = Grenades + 5;

    /// <summary><c>TFCOLLISION_GROUP_TANK</c>.</summary>
    public const int Tank = Grenades + 6;

    /// <summary><c>TFCOLLISION_GROUP_ROCKET_BUT_NOT_WITH_OTHER_ROCKETS</c>.</summary>
    public const int RocketButNotWithOtherRockets = Grenades + 7;

    /// <summary>One past the last: the matrix's width.</summary>
    public const int Count = Grenades + 8;
}

/// <summary>
/// <c>CTFGameRules::ShouldCollide</c> (<c>tf_gamerules.cpp:18000-18116</c>), TF's arms in stock's order over
/// the sorted pair; every pair they leave goes to the shared predicate, stock's
/// <c>BaseClass::ShouldCollide</c>. Registered on both sides, so the client's clip answers as the server's
/// filter does.
/// </summary>
[SideService(Side.Server)]
[SideService(Side.Client)]
public sealed class TFCollisionGroupRules : ICollisionGroupRules
{
    private const int Player = (int)EngineCollisionGroup.Player;
    private const int PlayerMovement = (int)EngineCollisionGroup.PlayerMovement;
    private const int Weapon = (int)EngineCollisionGroup.Weapon;
    private const int Projectile = (int)EngineCollisionGroup.Projectile;

    public int GroupCount => TFCollisionGroup.Count;

    public bool? ShouldCollide(int group0, int group1)
    {
        // A player's movement passes dropped weapons (:18008-18013).
        if (group0 == PlayerMovement && group1 == Weapon)
            return false;

        // ...and projectiles (:18015-18020).
        if (group0 == PlayerMovement && group1 == Projectile)
            return false;

        bool rocket1 = group1 is TFCollisionGroup.Rockets or TFCollisionGroup.RocketButNotWithOtherRockets;

        // A rocket meets a player's body, not his movement, nor weapons, grenades, projectiles or a non-rocket-colliding
        // rocket (:18022-18050).
        if (group0 == Player && rocket1)
            return true;
        if (group0 == PlayerMovement && rocket1)
            return false;
        if (group0 == Weapon && rocket1)
            return false;
        if (group0 == TFCollisionGroup.Grenades && rocket1)
            return false;
        if (group0 == Projectile && rocket1)
            return false;
        if (group0 == TFCollisionGroup.Rockets && group1 == TFCollisionGroup.RocketButNotWithOtherRockets)
            return false;
        if (group0 == TFCollisionGroup.RocketButNotWithOtherRockets && group1 == TFCollisionGroup.RocketButNotWithOtherRockets)
            return false;

        // A grenade never meets a player in the solver or his movement: its own ray does (:18052-18059).
        if (group0 == Player && group1 == TFCollisionGroup.Grenades)
            return false;
        if (group0 == PlayerMovement && group1 == TFCollisionGroup.Grenades)
            return false;

        // A respawn room meets players alone (:18061-18063).
        if (group1 == TFCollisionGroup.RespawnRooms)
            return group0 == Player || group0 == PlayerMovement;

        // Nor do two grenades meet (:18088-18094).
        if (group0 == TFCollisionGroup.Grenades && group1 == TFCollisionGroup.Grenades)
            return false;

        // Nor players with combat objects (:18096-18107), nor with the tank (:18109-18113).
        if ((group0 == PlayerMovement || group0 == Player) && group1 == TFCollisionGroup.CombatObject)
            return false;
        if ((group0 == Player || group0 == PlayerMovement) && group1 == TFCollisionGroup.Tank)
            return false;

        return null;
    }
}
