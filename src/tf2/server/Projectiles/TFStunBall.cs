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
using TF2.Shared.Conditions;

namespace TF2.Server.Projectiles;

/// <summary>The Sandman's ball's numbers (<c>tf_weapon_bat.cpp</c>), each with its stock line.</summary>
public static class TFStunBallDefs
{
    /// <summary>The entity's name (<c>LINK_ENTITY_TO_CLASS( tf_projectile_stun_ball )</c>, :94).</summary>
    public const string EntityName = "tf_projectile_stun_ball";

    /// <summary><c>TF_WEAPON_STUNBALL_MODEL</c> (:100).</summary>
    public const string Model = "models/weapons/w_models/w_baseball.mdl";

    /// <summary><c>sv_proj_stunball_damage</c>'s default (:109): the love tap's shot.</summary>
    public const float Damage = 15f;

    /// <summary>The full flight's tap: the shot times this (:787).</summary>
    public const float MaxFlightDamageMult = 1.5f;

    /// <summary><c>tf_scout_stunball_base_duration</c>'s default (:107): the stun's length at the full flight.</summary>
    public const float BaseDuration = 6f;

    /// <summary><c>FLIGHT_TIME_TO_MAX_STUN</c> (:708): the seconds aloft to the strongest stun.</summary>
    public const float FlightToMax = 0.8f;

    /// <summary>The flight's share past which a hit stuns at all (:732).</summary>
    public const float LeastShare = 0.1f;

    /// <summary>The slow (:736's <c>flStunAmount</c>): half the speed, outside MvM.</summary>
    public const float StunAmount = 0.5f;

    /// <summary>The shortest stun (:737), and what the full flight adds (:740-743).</summary>
    public const float LeastDuration = 2f, MaxFlightBonus = 1f;

    /// <summary>The ball's life (<c>Spawn</c>'s DieContext, :672), and what is left of it after a hit (:799).</summary>
    public const float Lifetime = 15f, AfterHitSeconds = 4f;

    /// <summary>
    /// The stun one hit of a ball <paramref name="aloft"/> seconds in the air gives (<c>ApplyBallImpactEffectOnVictim</c>,
    /// :730-744): none at a tenth of the flight or less; else at least 2 s, the base's share of the flight, and a second
    /// more with the special sound at the full flight.
    /// </summary>
    public static (bool Stuns, float Seconds, TFStunFlags Flags) StunOf(float aloft)
    {
        float share = Math.Min(aloft, FlightToMax) / FlightToMax;
        if (share <= LeastShare)
            return (false, 0f, TFStunFlags.None);
        bool max = share >= 1f;
        float seconds = Math.Max(LeastDuration, BaseDuration * share) + (max ? MaxFlightBonus : 0f);
        return (true, seconds, (max ? TFStunFlags.SpecialSound : TFStunFlags.Sound) | TFStunFlags.Movement);
    }

    /// <summary>The love tap's damage for a ball <paramref name="aloft"/> seconds up (:787).</summary>
    public static float DamageOf(float aloft) => Math.Min(aloft, FlightToMax) / FlightToMax >= 1f ? Damage * MaxFlightDamageMult : Damage;
}

/// <summary>
/// The Sandman's ball (<c>CTFStunBall</c>, <c>tf_weapon_bat.cpp:600-980</c>): the bat's alt-fire lobs it as the Wrap
/// Assassin's ornament (<see cref="TFBallOrnament"/>, its subclass in stock: the same <c>GetBallDynamics</c>, the grenade
/// base's gravity), and the first enemy player it touches in flight is stunned by its time aloft and tapped
/// (<c>ApplyBallImpactEffectOnVictim</c>, :709-805): a movement slow of half for at least 2 s, the base 6 s times the
/// flight's share of 0.8 s, a second more at the full flight; then 15 damage, 22.5 at the full flight, the baseball
/// custom, the throw's crit roll. An invulnerable player is neither (:725-726); one with his eyes under water is tapped
/// but not stunned (:768). Teammates are flown past (<c>PipebombTouch</c>'s <c>!InSameTeam</c>, :883). After a hit, or
/// once it strikes the world (stock's touched ball, which stuns no more, :849), it stays where it stopped for the rest
/// of its life: 4 s after a hit (:799), its 15 s life after a miss (:672).
///
/// <para>
/// Not here (docs/divergences.md): the struck-world ball's bounce and roll (a flyer of the port stops at its touch,
/// as the ornament's does), its pickup by a Scout as ammunition (:849-878, the resting ball's touch and the holstered
/// bat's bar have no seam), <c>ShouldBallTouch</c>'s screening (:935-978, as the ornament's), the MvM bots' stronger
/// stun (:746-758), the trail and the sounds.
/// </para>
/// </summary>
[ScriptedEntity(TFStunBallDefs.EntityName, ScriptedEntityKind.Projectile)]
public sealed class TFStunBall : FlyingProjectile, ITFOwnedProjectile
{
    private readonly TFDamageScopes Scopes;
    private readonly DamageHitGroups HitGroups;
    private readonly IEngineDamage Damage;
    private readonly IEnginePlayers Players;
    private readonly ITFPlayerConditions Conditions;
    private readonly TFPlayerCarriers Carriers;
    private readonly ITFWeaponOwners Owners;
    private readonly IGameClock Clock;

    private float _createdAt;

    public TFStunBall(IEngineEntityPhysics physics, EntityMotion motion, IEngineDamage damage, TFDamageScopes scopes,
                      DamageHitGroups hitGroups, IEnginePlayers players, ITFPlayerConditions conditions,
                      TFPlayerCarriers carriers, ITFWeaponOwners owners, IGameClock clock)
        : base(physics, motion)
    {
        Damage = damage;
        Scopes = scopes;
        HitGroups = hitGroups;
        Players = players;
        Conditions = conditions;
        Carriers = carriers;
        Owners = owners;
        Clock = clock;
    }

    protected override float GravityScale => TFProjectileDefs.OrnamentGravity;

    protected override string ProjectileModel => TFStunBallDefs.Model;

    public TFWeaponId Weapon { get; private set; }
    public string WeaponName { get; private set; } = "";
    public bool Critical { get; private set; }

    /// <summary>Whether its flight is over: it struck the world or a player (stock's <c>m_bTouched</c>).</summary>
    public bool Touched { get; private set; }

    /// <summary>The thrower's deal: whose it is and its roll (<c>CreateBall</c>, :1089-1094), and the creation time the stun reads.</summary>
    public void ArmedBy(TFWeaponId weapon, string name, bool critical)
    {
        Weapon = weapon;
        WeaponName = name;
        Critical = critical;
        _createdAt = Clock.Now;
    }

    public int OwnerIndex => Shooter.EntryIndex;

    public override void OnSpawn()
    {
        base.OnSpawn();
        Physics.SetFriction(Handle, TFProjectileDefs.OrnamentFriction);
        SetContextThink(ExpiryContext, TFStunBallDefs.Lifetime);
    }

    /// <summary>The spawn think's name: <c>SUB_Remove</c> 15 s out (:672).</summary>
    public const string ExpiryContext = "StunBallExpire";

    public override void OnThink(string context)
    {
        if (context == ExpiryContext)
            Remove();
        else
            base.OnThink(context);
    }

    /// <summary>A teammate is no one to the ball (:883): it flies past him.</summary>
    protected override bool FliesThrough(EntityHandle toucher)
        => Entities.IsPlayer(toucher) && Players.GetTeam(toucher) == Players.GetTeam(Attribution);

    protected override void Impact(EntityHandle hit)
    {
        float aloft = Clock.Now - _createdAt;
        Touched = true;
        if (!Entities.IsPlayer(hit) || Players.GetTeam(hit) == Players.GetTeam(Attribution) || !Players.IsAlive(hit))
        {
            // The world, or a body that is no player: a touched ball, at rest for what is left of its life.
            Linger(Math.Max(0f, TFStunBallDefs.Lifetime - aloft));
            return;
        }

        Linger(TFStunBallDefs.AfterHitSeconds);

        // Can't stun an invul player (:725-726): the whole arm, the tap with it.
        bool invulnerable = Conditions.Of(hit.EntryIndex) is { } conds
                            && (new TFConditionEffects().IsInvulnerable(conds.Bits) || conds.Has(TFCond.InvulnerableWearingoff));
        if (invulnerable)
            return;

        var (stuns, seconds, flags) = TFStunBallDefs.StunOf(aloft);
        if (stuns && !Owners.EyesUnderwater(hit.EntryIndex))
            Carriers.Part<TFStunStack>(hit.EntryIndex)?.Stun(hit, seconds, TFStunBallDefs.StunAmount, flags, Attribution);

        // The love tap (:771-791): the shot, the baseball custom, the crit bit on the throw's roll.
        using (HitGroups.Push(HitGroup.Generic, Critical))
        using (Scopes.Push(TFDamageCustom.Baseball, Weapon, WeaponName))
            Damage.TakeDamage(hit, Attribution, TFStunBallDefs.DamageOf(aloft),
                              TFWeaponDamageTypes.Of(Weapon) | (Critical ? TFDamageBits.Critical : 0));
    }
}
