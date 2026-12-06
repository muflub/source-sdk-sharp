//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Shared;

using TF2.Shared;
using TF2.Shared.Econ;

namespace TF2.Server.Weapons;

/// <summary>
/// <c>CTFPlayerShared::OnAttack</c> (<c>shared/tf/tf_player_shared.cpp:4644-4655</c>): an attack made under
/// <c>TF_COND_ENERGY_BUFF</c> marks the attacker for death, silently, for the player's own
/// <c>mod_mark_attacker_for_death</c> seconds when its walk answers over 1 (the hook's base,
/// <c>CALL_ATTRIB_HOOK_FLOAT_ON_OTHER( m_pOuter, ... )</c>): Crit-a-Cola's 5 s (item 163). Stock calls it at the tail
/// of every attack (the gun's, the melee's swing, the flamethrower's, the bat's ball); the hook chain's
/// <see cref="ITFWeaponHook.AfterFire"/> is that tail here.
/// </summary>
[SideService(Side.Server)]
public sealed class TFMarkOnAttackHook(AttributeHooks attributes) : ITFWeaponHook
{
    /// <summary>The attribute class the drink carries.</summary>
    public const string Attribute = "mod_mark_attacker_for_death";

    /// <summary>A place of its own among TF2's orders: after the Frontier Justice's (217) and the honourbound blade's (218), the shot's own tails, before the knife's (984).</summary>
    public const int Order = 1_000_000 - 1_000 + 219;

    public int HookOrder => Order;

    public void AfterFire(in TFWeaponHookContext weapon, in WeaponAttackContext attack)
    {
        if (weapon.Conditions is not { } conditions || !conditions.Has(TFCond.EnergyBuff))
            return;
        float seconds = attributes.Float(1f, Attribute, weapon.Manager);
        if (seconds > 1f)
            conditions.Add(TFCond.MarkedfordeathSilent, seconds);
    }
}
