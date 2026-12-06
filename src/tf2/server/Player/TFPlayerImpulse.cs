//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//


using SourceSharp.Abi;
using SourceSharp.Server.Interop;
using SourceSharp.Shared;

using TF2.Shared;
using TF2.Shared.Econ;
using TF2.Shared.Player;

namespace TF2.Server.Player;

/// <summary>
/// <c>CTFPlayer::ApplyAbsVelocityImpulse</c> (tf_player.cpp:3339-3363) as the core's player impulse rule
/// (<see cref="IPlayerImpulseRule"/>): every impulse a TF player takes, a blast's push, a shove, a launch, lands
/// scaled as stock's override scales it.
/// <list type="bullet">
/// <item>A Sniper holding his aim (<c>TF_COND_AIMING</c>) takes it through his
/// <c>mult_aiming_knockback_resistance</c> (:3344-3346), read off the player's own manager as stock's hook walks
/// the player (the Cozy Camper is worn).</item>
/// <item>A tiny player (<c>TF_COND_HALLOWEEN_TINY</c>, Minify) takes it twice over, unless in a kart (:3348-3351).</item>
/// <item>With a parachute open (<c>TF_COND_PARACHUTE_ACTIVE</c>) its horizontal part is half again (:3354-3360).
/// Stock's Mann vs. Machine bot arm there (no horizontal push at all) is deferred with the mode
/// (docs/divergences.md).</item>
/// </list>
/// The scale multiplies the whole impulse (:3362).
/// </summary>
[SideService(Side.Server, As = [typeof(IPlayerImpulseRule)])]
public sealed class TFPlayerImpulse(ITFPlayerData players, ITFPlayerConditions conditions, AttributeHooks attributes, ITFWeaponOwners owners)
    : IPlayerImpulseRule, IOrderedHook
{
    /// <summary>A stage of its own in TF2's player band.</summary>
    public const int Order = TFPlayerOrders.Impulse;

    /// <summary>How much more of a push a tiny player takes (:3350).</summary>
    public const float TinyScale = 2f;

    /// <summary>How much more of a horizontal push a player under an open parachute takes (:3357).</summary>
    public const float ParachuteHorizontalScale = 1.5f;

    public int HookOrder => Order;

    public Vector Impulse(EntityHandle player, Vector impulse)
    {
        int index = player.EntryIndex;
        if (players.Predicted(index) is not { } state)
            return impulse;

        Vector force = impulse;
        float scale = 1f;
        if (state.Class() == TFClass.Sniper && conditions.InCond(player, TFCond.Aiming))
            scale = attributes.Float(scale, "mult_aiming_knockback_resistance", owners.ManagerOf(index));

        if (conditions.InCond(player, TFCond.HalloweenTiny) && !conditions.InCond(player, TFCond.HalloweenKart))
            scale *= TinyScale;

        if (conditions.InCond(player, TFCond.ParachuteActive))
            force = new Vector(force.X * ParachuteHorizontalScale, force.Y * ParachuteHorizontalScale, force.Z);

        return force * scale;
    }
}

