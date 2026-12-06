//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;
using TF2.Server.Weapons;
using TF2.Shared;
using TF2.Shared.Econ;
using TF2.Shared.Player;

namespace TF2.Server.Combat;

/// <summary>
/// <c>CTFPlayer::ApplyPunchImpulseX</c> (tf_player.cpp:3406-3434), the view punch the hit's flinch and the airblast's push
/// share: the pitch of the player's punch set to the impulse, its yaw and roll kept (:3430), unless the player is a Sniper
/// aiming through a fully charged sniper rifle whose item carries <see cref="NoFlinchAttribute"/> (:3410-3426).
/// </summary>
[SideService(Side.Server)]
public sealed class TFPunchImpulse(ITFPlayerData players, IEnginePlayers enginePlayers, IEntityDirectory directory,
                                   TFWeaponScripts scripts, AttributeHooks attributes, ITFWeaponOwners owners, IGameClock clock)
{
    /// <summary>The Machina's family: a fully charged, aimed rifle takes no flinch.</summary>
    public const string NoFlinchAttribute = "aiming_no_flinch";

    /// <summary>Punches <paramref name="player"/>'s view pitch to <paramref name="impulse"/>; false when the aimed rifle refuses it.</summary>
    public bool ApplyX(EntityHandle player, float impulse)
    {
        if (players.Predicted(player.EntryIndex) is { } state && state.Class() == TFClass.Sniper && state.Conditions().Has(TFCond.Aiming))
        {
            string heldName = enginePlayers.GetActiveWeapon(player);
            TFWeaponId held = heldName.Length > 0 && scripts.Get(heldName) is { } heldScript ? heldScript.Id : TFWeaponId.None;
            if (TFDamageModifyRules.IsSniperRifle(held) && FullyCharged(player)
                && attributes.Int(0, NoFlinchAttribute, owners.ManagerOf(player.EntryIndex)) > 0)
                return false;                                                              // :3418-3423
        }

        Vector punch = enginePlayers.GetPunch(player);
        Vector velocity = directory.Get(player) is SsPlayer holder ? holder.State.PunchAngleVel.AsVector() : default;
        enginePlayers.SetPunch(player, new Vector(impulse, punch.Y, punch.Z), velocity);   // :3430
        return true;
    }

    /// <summary>
    /// <c>CTFSniperRifle::IsFullyCharged</c> (tf_weapon_sniperrifle.cpp:565-568), shared with the damage layer's headshot arm:
    /// the charge of <paramref name="player"/>'s active weapon (<c>m_flChargedDamage</c>, <see cref="TFSniperRifleBehaviour.Charge"/>)
    /// has reached <c>TF_WEAPON_SNIPERRIFLE_DAMAGE_MAX</c>; an unreadable weapon is not charged.
    /// </summary>
    public bool FullyCharged(EntityHandle player) =>
        directory.Get(enginePlayers.GetActiveWeaponEntity(player)) is SsWeapon { State: { } state }
        && TFSniperRifleBehaviour.Charge(state, clock.Now) >= TFSniperRifleBehaviour.DamageMax;
}
