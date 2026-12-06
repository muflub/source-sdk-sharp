//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Server;

using TF2.Shared;
using TF2.Shared.Conditions;
using TF2.Shared.Movement;

namespace TF2.Server.Player;

/// <summary>
/// The server arms of the spellbook's two self conditions in stock's
/// <c>OnConditionAdded</c>/<c>OnConditionRemoved</c> (tf_player_shared.cpp:1790-1804, :2119-2133), both
/// <c>GAME_DLL</c> only:
/// <list type="bullet">
/// <item><c>TF_COND_HALLOWEEN_TINY</c> (<c>OnAddHalloweenTiny</c> :5289-5296, <c>OnRemoveHalloweenTiny</c>
/// :5399-5448): the model at half scale — which the movement's hulls and eyes follow, stock's <c>VEC_*_SCALED</c>
/// (the client sets its own copy from the same condition, <c>TF2.Client.Player.TFClientHalloweenTiny</c>, the scale
/// being no networked word here) — the voice pitch and head scale attributes on the player, and at the end the
/// full size back, the attributes off, and the player moved out of anything his full hull now stands in, or killed
/// when nowhere fits.</item>
/// <item><c>TF_COND_HALLOWEEN_SPEED_BOOST</c> (<c>OnAddHalloweenSpeedBoost</c> :5208-5216,
/// <c>OnRemoveHalloweenSpeedBoost</c> :5222-5229): <c>TF_COND_SPEED_BOOST</c> beside it, and the three halloween
/// attributes on the player — half the reload time (<c>hwn_mult_reload_time</c>), half the time between shots
/// (<c>hwn_mult_postfiredelay</c>) and half again the jump (<c>mod_jump_height</c>); the end takes all four off.
/// Its air dash is <c>CanAirDash</c>'s own arm (<see cref="TF2.Shared.Movement.TFJump"/>).</item>
/// </list>
/// The head scale and the voice pitch are carried as stock carries them, attributes on the player's list; their
/// readers (the head bone's scale, <c>tf_player.cpp:22412</c>, and the client's voice pitch,
/// <c>c_tf_player.cpp:11719</c>) are not in this build.
/// </summary>
[SideService(Side.Server)]
public sealed class TFHalloweenConditionArms(ITFPlayerConditions conditions, TFPlayerCarriers carriers,
                                             IEngineEntityRender render, IEngineEntities entities,
                                             IEngineWorldQuery world, IEnginePlayers players, IEngineDamage damage,
                                             ITFWeaponOwners owners)
    : ITFConditionHook, IOrderedHook
{
    /// <summary><c>SetModelScale( 0.5f )</c> (:5292).</summary>
    public const float TinyScale = 0.5f;

    /// <summary><c>ApplyAttributeToPlayer( "voice pitch scale", 1.3f )</c> (:5293).</summary>
    public const string VoicePitchScale = "voice pitch scale";

    /// <summary><c>ApplyAttributeToPlayer( "head scale", 3.f )</c> (:5294).</summary>
    public const string HeadScale = "head scale";

    /// <summary>The halloween speed boost's attributes, each with stock's value (:5211-5213).</summary>
    public static IReadOnlyList<(string Name, float Value)> SpeedBoostAttributes =>
    [
        ("halloween reload time decreased", 0.5f),
        ("halloween fire rate bonus", 0.5f),
        ("halloween increased jump height", 1.5f),
    ];

    /// <summary>The unstick's extra lift (<c>flExtraHeight</c>, :5418).</summary>
    public const float UnstickLift = 10f;

    /// <summary><c>COLLISION_GROUP_NONE</c>, the filter's group (:5412).</summary>
    private const int CollisionGroupNone = 0;

    public int HookOrder => TFPlayerOrders.HalloweenConditionArms;

    public void OnAdded(EntityHandle player, TFCond cond)
    {
        switch (cond)
        {
            case TFCond.HalloweenTiny:
                render.SetModelScale(player, TinyScale);                     // :5292
                Attributes(player)?.Add(VoicePitchScale, 1.3f);              // :5293
                Attributes(player)?.Add(HeadScale, 3f);                      // :5294
                break;

            case TFCond.HalloweenSpeedBoost:
                conditions.Add(player, TFCond.SpeedBoost);                   // :5211
                foreach (var (name, value) in SpeedBoostAttributes)          // :5212-5214
                    Attributes(player)?.Add(name, value);
                break;
        }
    }

    public void OnRemoved(EntityHandle player, TFCond cond)
    {
        switch (cond)
        {
            case TFCond.HalloweenTiny:
                render.SetModelScale(player, 1f);                            // :5402
                Attributes(player)?.Remove(VoicePitchScale);                 // :5404
                Attributes(player)?.Remove(HeadScale);                       // :5405
                Unstick(player);
                break;

            case TFCond.HalloweenSpeedBoost:
                conditions.Remove(player, TFCond.SpeedBoost);                // :5225
                foreach (var (name, _) in SpeedBoostAttributes)              // :5226-5228
                    Attributes(player)?.Remove(name);
                break;
        }
    }

    /// <summary>
    /// The full size back in a place it may not fit (:5407-5446): the hull — the duck hull while ducking — traced
    /// where the player stands against <c>MASK_PLAYERSOLID</c>, past his teammates (<c>CTraceFilterIgnoreTeammates</c>);
    /// stuck, each of stock's six offsets is swept from where he stands, and the first clear one is where he is put,
    /// his angles kept; when none is, he dies (<c>CommitSuicide( false, true )</c>).
    /// </summary>
    private void Unstick(EntityHandle player)
    {
        if (!players.IsAlive(player))
            return;

        // VEC_HULL_MIN/MAX, or the duck pair while FL_DUCKING (:5409-5410).
        bool ducking = owners.DuckingOf(player.EntryIndex);
        MovementParams hulls = TFViewVectors.Params;
        Vector mins = ducking ? hulls.DuckHullMin : hulls.HullMin;
        Vector maxs = ducking ? hulls.DuckHullMax : hulls.HullMax;
        Vector origin = entities.GetOrigin(player);
        if (!Hit(player, origin, origin, mins, maxs))
            return;

        float height = maxs.Z - mins.Z;
        foreach (Vector offset in Offsets(height))
        {
            Vector to = origin + offset;
            if (Hit(player, origin, to, mins, maxs))
                continue;

            entities.Teleport(player, to, entities.GetAngles(player), zeroVelocity: false);   // :5436
            return;
        }

        // :5446, the house suicide (TFChangeTeamKillRule's): lethal generic damage with no attacker.
        damage.Apply(player, EntityHandle.None, PlayerSelfCommand.SuicideDamage, DamageType.Generic);
    }

    /// <summary>Stock's <c>vTest</c> (:5420-5428): four diagonal steps up by the lift, a hull's height and the lift above, the same below.</summary>
    public static IReadOnlyList<Vector> Offsets(float height) =>
    [
        new(32f, 32f, UnstickLift),
        new(-32f, -32f, UnstickLift),
        new(-32f, 32f, UnstickLift),
        new(32f, -32f, UnstickLift),
        new(0f, 0f, height + UnstickLift),
        new(0f, 0f, -height - UnstickLift),
    ];

    /// <summary><c>result.DidHit()</c> — any fraction short of the end or a start inside — unless it is a teammate that stopped it.</summary>
    private bool Hit(EntityHandle player, Vector from, Vector to, Vector mins, Vector maxs)
    {
        EntityHullTrace tr = world.EntityTraceHull(player, from, to, mins, maxs, GameMovement.MaskPlayerSolid, CollisionGroupNone);
        if (!tr.StartSolid && !tr.AllSolid && tr.Fraction >= 1f)
            return false;

        return !(tr.Entity != EntityHandle.None && entities.IsPlayer(tr.Entity)
                 && players.GetTeam(tr.Entity) == players.GetTeam(player));
    }

    private TFPlayerAttributes? Attributes(EntityHandle player) => carriers.Part<TFPlayerAttributes>(player.EntryIndex);
}
