//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;
using TF2.Server.Combat;
using TF2.Server.Player;
using TF2.Shared;
using TF2.Shared.Combat;
using TF2.Shared.Econ;

namespace TF2.Server.Weapons;

/// <summary>
/// The honourbound blade's toll (the Half-Zatoichi's <c>honorbound</c>, <c>CTFWeaponBase::IsHonorBound</c>,
/// tf_weaponbase.cpp:6717-6722): drawn, it may not be put away until it has killed, unless its holder can pay. Each
/// player's kills since the weapon in his hands was deployed (<c>m_iKillCountSinceLastDeploy</c>): set to none at the
/// deploy (tf_weaponbase.cpp:1323), one more for a kill by the weapon in his hands (<c>IncrementKillCountSinceLastDeploy</c>,
/// tf_player.cpp:21897-21907, from <c>CTFGameRules::PlayerKilled</c>, tf_gamerules.cpp:11583); and the deploy's next
/// attack (<c>m_flFirstPrimaryAttack</c>, :1324), before which a quick switch goes free. The server's arm: the client
/// predicts the switch and the server's refusal corrects it (stock networks the count; this port does not yet).
/// </summary>
[SideService(Side.Server)]
public sealed class TFHonorBound(ITFWeaponOwners owners, TFDamageRecords records) : IPlayerDeathHook, IOrderedHook
{
    private readonly int[] _kills = new int[Slots];
    private readonly float[] _firstAttack = new float[Slots];

    /// <summary>The players a table holds.</summary>
    public const int Slots = 256;

    /// <summary>Stock's toll and its floor: holstering costs this, and with no more health than this the blade stays (tf_weaponbase.cpp:1172, :1210).</summary>
    public const float Toll = 50f;

    /// <summary>After the player band's kill stats (+109) and the CTF objective source's +110: a kill counted once the death's own walk has read it.</summary>
    public int HookOrder => TFPlayerOrders.KillStats + 2;

    /// <summary>The player's kills by the weapon in his hands since it was deployed.</summary>
    public int KillsSinceDeploy(int player) => (uint)player < Slots ? _kills[player] : 0;

    /// <summary>The weapon came into <paramref name="player"/>'s hands, its first attack at <paramref name="firstAttack"/>.</summary>
    public void Deployed(int player, float firstAttack)
    {
        if ((uint)player >= Slots)
            return;
        _kills[player] = 0;
        _firstAttack[player] = firstAttack;
    }

    /// <summary>Whether the honourbound weapon in <paramref name="player"/>'s hands is past its quick switch at <paramref name="now"/> with no kill (stock's first gate and the count).</summary>
    public bool Owes(int player, float now) => (uint)player < Slots && _kills[player] == 0 && now >= _firstAttack[player];

    public void OnPlayerDied(PlayerDeath death)
    {
        if (death.Attacker == EntityHandle.None || death.Attacker == death.Player)
            return;
        int attacker = death.Attacker.EntryIndex;
        // Only a kill by the weapon in the hands counts (a rocket landing after the switch does not).
        if (records.LastHit(death.Player.EntryIndex) is not { } hit || hit.Attacker != death.Attacker || (uint)attacker >= Slots
            || owners.ItemOf(attacker, hit.WeaponName) is not { } weapon || !ReferenceEquals(weapon, owners.ActiveItemOf(attacker)))
            return;
        _kills[attacker]++;
    }
}

/// <summary>
/// The honourbound blade's arms in the weapon chain (<c>CTFWeaponBase::CanHolster</c>, tf_weaponbase.cpp:1162-1181, and
/// <c>Holster</c>, :1195-1215): past the quick switch with no kill since its deploy, the blade stays in hands of 50 health or
/// less, and leaving any others costs them 50 (<c>DMG_PREVENT_PHYSICS_FORCE</c> over the weapon's own damage type, the
/// holder his own attacker).
/// </summary>
[SideService(Side.Server)]
public sealed class TFHonorBoundHook(TFHonorBound honour, AttributeHooks attributes, IEnginePlayers players, IEngineEntities entities, IEngineDamage damage)
    : ITFWeaponHook
{
    /// <summary>The honourbound mark (<c>CALL_ATTRIB_HOOK_INT( iHonorbound, honorbound )</c>).</summary>
    public const string HonorBoundAttrib = TFSwordHook.HonorBoundAttrib;

    /// <summary>After the revenge arms (+217), off every other weapon hook's order.</summary>
    public int HookOrder => 1_000_000 - 1_000 + 218;

    private bool Bound(in TFWeaponHookContext weapon) => weapon.Item is not null && attributes.Int(0, HonorBoundAttrib, weapon.Item) != 0;

    public void Deploy(in TFWeaponHookContext weapon, in WeaponAttackContext attack)
        => honour.Deployed(weapon.OwnerIndex, Math.Max(attack.Now, attack.Weapon.NextPrimaryAttack));

    public bool CanHolster(in TFWeaponHookContext weapon, in WeaponAttackContext attack)
    {
        if (!Bound(in weapon) || !honour.Owes(weapon.OwnerIndex, attack.Now))
            return true;
        EntityHandle owner = players.GetHandle(weapon.OwnerIndex);
        return owner == EntityHandle.None || entities.GetHealth(owner) > TFHonorBound.Toll;
    }

    public void Holster(in TFWeaponHookContext weapon, in WeaponAttackContext attack)
    {
        if (!Bound(in weapon) || !honour.Owes(weapon.OwnerIndex, attack.Now))
            return;
        EntityHandle owner = players.GetHandle(weapon.OwnerIndex);
        if (owner == EntityHandle.None || entities.GetHealth(owner) <= 0)
            return;
        damage.Apply(owner, owner, TFHonorBound.Toll, TFWeaponDamageTypes.Of(weapon.Script.Id) | DamageType.PreventPhysicsForce);
    }
}
