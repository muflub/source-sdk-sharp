//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;
using TF2.Shared;
using TF2.Shared.Rules;

namespace TF2.Server.Buildings;

/// <summary>
/// A building's own trace arm, <c>CBaseObject::ShouldCollide</c> (baseobject_shared.cpp:464-490): a player's movement
/// trace meets an object in <see cref="TFCollisionGroup.Object"/> (the sentry, the dispenser) only when its mask carries
/// the object's own team's contents bit, and the mover's mask (<c>CTFGameMovement::PlayerSolidMask</c>, the movement
/// rules' mask arm) carries only the other team's: an enemy is stopped and a teammate walks through. An object in
/// <see cref="TFCollisionGroup.ObjectSolidToPlayerMovement"/> (the teleporter) stops every player's movement, and
/// every other trace and entity is left to the chain's other arms and the group matrix.
/// </summary>
[SideService(Side.Server)]
public sealed class TFObjectCollide(IEntityDirectory entities) : IEntityCollideRule, IOrderedHook
{
    /// <summary>Beside <c>TFRespawnRoomCollide</c> (+945) in TF2's band: registered under its own type, so the chain
    /// collects it by assignability and its order is unique.</summary>
    public const int Order = 1_000_000 - 1_000 + 944;

    public int HookOrder => Order;

    public bool ShouldCollide(EntityHandle mover, EntityHandle entity, CollisionGroup group, int contentsMask)
    {
        if (group != TFTeamCollision.PlayerMovement || entities.Get(entity) is not TFBaseObject building)
            return true;

        return Collides(building.StockCollisionGroup, building.Team, contentsMask);
    }

    /// <summary>The player-movement arm over the object's group and team and the mover's mask.</summary>
    public static bool Collides(int objectGroup, int team, int contentsMask)
    {
        if (objectGroup == TFCollisionGroup.ObjectSolidToPlayerMovement)
            return true;

        return team switch
        {
            (int)TFTeam.Red => (contentsMask & TFContents.RedTeam) != 0,
            (int)TFTeam.Blue => (contentsMask & TFContents.BlueTeam) != 0,
            _ => true,
        };
    }
}
