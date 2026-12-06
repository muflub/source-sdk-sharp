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
/// attack (<c>m_flFirstPrimaryAttack</c>, :1324), before which a quick switch goes free, put off a second by a resupply
/// (<see cref="Regenerated"/>). A Dead Ringer's feign counts as a kill too (<see cref="KillScored"/>). The server's arm: the
/// client predicts the switch and the server's refusal corrects it (stock networks the count; docs/divergences.md's row).
/// The tables alone, with nothing to resolve, so the resupply, the spy and the chain may all hold it (the kills come in through
/// <see cref="TFHonorBoundKills"/>).
/// </summary>
[SideService(Side.Server)]
public sealed class TFHonorBound
{
    private readonly int[] _kills = new int[Slots];
    private readonly float[] _firstAttack = new float[Slots];

    /// <summary>The players a table holds.</summary>
    public const int Slots = 256;

    /// <summary>Stock's toll and its floor: holstering costs this, and with no more health than this the blade stays (tf_weaponbase.cpp:1172, :1210).</summary>
    public const float Toll = 50f;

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

    /// <summary>
    /// <paramref name="attacker"/> scored a kill with the weapon named <paramref name="weaponName"/>: a real death's
    /// (<see cref="TFHonorBoundKills"/>) or a Dead Ringer's feign (stock counts it too, <c>OnTakeDamage</c>, tf_player.cpp:9685; the
    /// Spy's <c>FeignDeathHit</c> tells it). Only a kill by the weapon in the hands counts (a rocket landing after the switch does not:
    /// <c>IncrementKillCountSinceLastDeploy</c>), as <paramref name="owners"/> say.
    /// </summary>
    public void KillScored(ITFWeaponOwners owners, int attacker, string weaponName)
    {
        ArgumentNullException.ThrowIfNull(owners);
        if ((uint)attacker >= Slots || owners.ItemOf(attacker, weaponName) is not { } weapon || !ReferenceEquals(weapon, owners.ActiveItemOf(attacker)))
            return;
        _kills[attacker]++;
    }

    /// <summary>
    /// A resupply (<c>CTFPlayer::Regenerate</c>, tf_player.cpp:4116-4118): the first allowed attack is put off a second, so for a
    /// second after a locker the honourbound blade may be put away free.
    /// </summary>
    public void Regenerated(int player, float now)
    {
        if ((uint)player < Slots)
            _firstAttack[player] = MathF.Max(_firstAttack[player], now + RegenerateGraceSeconds);
    }

    /// <summary>Stock's grace after a resupply (<c>curtime + 1.0f</c>).</summary>
    public const float RegenerateGraceSeconds = 1f;
}

/// <summary>A death's kill for the honourbound count (<c>CTFGameRules::PlayerKilled</c>, tf_gamerules.cpp:11583): the death walk's hook.</summary>
[SideService(Side.Server)]
public sealed class TFHonorBoundKills(TFHonorBound honour, ITFWeaponOwners owners, TFDamageRecords records) : IPlayerDeathHook, IOrderedHook
{
    /// <summary>After the player band's kill stats (+109) and the CTF objective source's +110: a kill counted once the death's own walk has read it.</summary>
    public int HookOrder => TFPlayerOrders.KillStats + 2;

    public void OnPlayerDied(PlayerDeath death)
    {
        if (death.Attacker == EntityHandle.None || death.Attacker == death.Player)
            return;
        if (records.LastHit(death.Player.EntryIndex) is { } hit && hit.Attacker == death.Attacker)
            honour.KillScored(owners, death.Attacker.EntryIndex, hit.WeaponName);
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
