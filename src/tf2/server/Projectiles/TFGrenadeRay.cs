//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;
using TF2.Server.Buildings;

namespace TF2.Server.Projectiles;

/// <summary>
/// <c>CTFWeaponBaseGrenadeProj::VPhysicsUpdate</c>'s server branch (<c>tf_weaponbase_grenadeproj.cpp:716-795</c>), which
/// every grenade inherits (the pipe, the sticky, the jar and the cleaver): a ray one tick ahead of the body touches what it
/// strikes (:774), then bounces off a friend or an enemy (:776-793). The grenades are in TF_COLLISIONGROUP_GRENADES, which
/// never meets a player in the solver or his movement (<c>tf_gamerules.cpp:18052-18059</c>, <c>TFCollisionGroupRules</c>).
/// Stock meets a player two ways: this ray, on his hitboxes, and the touch its FSOLID_TRIGGER body gets when its box
/// overlaps his (<c>tf_weapon_grenade_pipebomb.cpp:533</c>, the engine's TriggerMoved, which asks no collision group).
///
/// <para>
/// Stock's filter (<c>CTraceFilterCollisionGrenades</c>, :667-707) is entities only and skips the thrower, other grenades,
/// rockets, debris, respawn rooms and the default group: of what this port has, a player and a building are what it
/// returns. Here the trace is the plain line, which stops on whatever it meets first: <see cref="Struck"/> keeps only what
/// <see cref="TeamOf"/> gives a team, so the world, props, doors, ammo packs and projectiles end the ray with no hit, and a
/// grenade or a default-group entity in front hides a player behind it, where stock's filter passes them
/// (docs/divergences.md). The trace is <see cref="TraceMask.Shot"/> for stock's hitbox, monster and solid mask.
/// </para>
/// </summary>
public static class TFGrenadeRay
{
    /// <summary>
    /// The team a grenade reads off what it meets: a player's (<see cref="IEnginePlayers.GetTeam"/>), a building's
    /// (<see cref="TFBaseObject.Team"/>); 0 for anything else, for which <c>GetTeam</c> answers -1.
    /// </summary>
    public static int TeamOf(IEngineEntities entities, IEnginePlayers players, IEntityDirectory directory, EntityHandle who)
    {
        if (who == EntityHandle.None)
            return 0;
        if (entities.IsPlayer(who))
            return players.GetTeam(who);
        return directory.Get(who) is TFBaseObject building ? building.Team : 0;
    }

    /// <summary>
    /// Stock's "an enemy we can damage" (<c>GetTeamNumber() &amp;&amp; != GetTeamNumber() &amp;&amp; m_takedamage != DAMAGE_NO</c>,
    /// tf_weapon_grenade_pipebomb.cpp:759, :877) over <see cref="TeamOf"/>: a player or a building of another team, both of
    /// which take damage (a building's <c>m_takedamage</c> is <c>DAMAGE_YES</c> unless map-placed invulnerable, tf_obj.cpp:390-397).
    /// </summary>
    public static bool IsEnemy(int theirTeam, int myTeam) => theirTeam > 0 && myTeam > 0 && theirTeam != myTeam;

    /// <summary>TF_GRENADE_PROJECTILE_MINS / MAXS (<c>tf_shareddefs.h:2830-2831</c>): the grenade's ±2 box.</summary>
    public const float BoxExtent = 2f;

    /// <summary>
    /// The grenade's box, as <c>CTFWeaponBaseGrenadeProj::Spawn</c> makes it before its body: <c>FSOLID_NOT_STANDABLE</c>,
    /// <c>SOLID_BBOX</c> (<c>tf_weaponbase_grenadeproj.cpp:269-270</c>) and <c>UTIL_SetSize</c> to the ±2 box (:275). The
    /// body's creation then makes the solidity <see cref="TriggerTheBody"/>'s.
    /// </summary>
    public static void TouchOnTheBox(IEngineEntities entities, EntityHandle self)
    {
        entities.SetBounds(self, new Vector(-BoxExtent, -BoxExtent, -BoxExtent), new Vector(BoxExtent, BoxExtent, BoxExtent));
        entities.SetSolidity(self, SolidType.BoundingBox, SolidFlags.NotStandable);
    }

    /// <summary>
    /// The grenade's solidity once its body is made, stock's other way to meet a player: <c>VPhysicsInitNormal( SOLID_BBOX,
    /// 0, false )</c> (<c>tf_weaponbase_grenadeproj.cpp:280</c>, which sets the flags to none, <c>baseentity_shared.cpp
    /// :1297-1305</c>) and then the pipebomb Spawn's <c>AddSolidFlags( FSOLID_TRIGGER )</c> "so we can damage enemy players"
    /// (<c>tf_weapon_grenade_pipebomb.cpp:533</c>), which the jar, the milk, the gas and the cleaver inherit:
    /// <c>SOLID_BBOX</c> with <c>FSOLID_TRIGGER</c> alone. A trigger's every move asks the engine's TriggerMoved, which
    /// touches each solid entity whose box overlaps and asks no collision group: the grenade's touch runs on a player's
    /// bounding box though its group never meets him in the solver. Asked from the body's creation, which here sets
    /// <c>SOLID_VPHYSICS</c> as it makes the object.
    /// </summary>
    public static void TriggerTheBody(IEngineEntities entities, EntityHandle self)
        => entities.SetSolidity(self, SolidType.BoundingBox, SolidFlags.Trigger);

    /// <summary>The ray's hit when stock's filter would pass it: something with a team that is not the thrower; else null.</summary>
    public static TraceResult? Struck(IEngineWorldQuery world, IEngineEntities entities, IEnginePlayers players,
                                      IEntityDirectory directory, EntityHandle self, EntityHandle thrower,
                                      Vector origin, Vector velocity, float frameTime)
    {
        TraceResult hit = world.TraceLine(origin, origin + velocity * frameTime, TraceMask.Shot, self);
        EntityHandle struck = hit.Entity;
        if (struck == EntityHandle.None || struck == thrower || TeamOf(entities, players, directory, struck) <= 0)
            return null;
        return hit;
    }

    /// <summary>
    /// The bounce off a friend or an enemy (:776-793): the velocity reflected about the hit's normal (:781), times the
    /// grenade's elasticity (<see cref="TFProjectileDefs.PipebombElasticity"/>, :784), an enemy half again (:786-789), the
    /// angular velocity reversed and halved (:791).
    /// </summary>
    public static void BounceOff(IEngineEntities entities, EntityHandle self, Vector velocity, in TraceResult hit, bool enemy)
    {
        Vector reflected = -2f * hit.Normal * velocity.Dot(hit.Normal) + velocity;
        reflected *= TFProjectileDefs.PipebombElasticity;
        if (enemy)
            reflected *= 0.5f;
        entities.SetVelocity(self, reflected);
        entities.SetAngularVelocity(self, entities.GetAngularVelocity(self) * -0.5f);
    }
}
