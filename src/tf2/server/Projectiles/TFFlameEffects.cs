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
using TF2.Shared.Econ;
using TF2.Shared.Player;
using TF2.Server.Combat;
using RevengePurse = TF2.Shared.Player.TFRevengeCrits;
using TF2.Server.Player;
using TF2.Server.Weapons;

namespace TF2.Server.Projectiles;

/// <summary>
/// The flame arm of the weapon effects (<c>ITFWeaponEffects.Flames</c> and
/// <c>AirBlast</c>, Stage 2.11): what stock's
/// <c>CTFFlameThrower::PrimaryAttack</c> does per tick after the shell — one
/// <c>CTFFlameManager</c> per burst-holding weapon, asked
/// <c>UpdateDamage</c> and <c>AddPoint</c> each firing interval out of the
/// muzzle (<c>tf_flamethrower_new_flame_offset</c>,
/// <c>tf_weapon_flamethrower.cpp:858-898</c>) — and what its
/// <c>SecondaryAttack</c> does: the airblast
/// (<c>CTFWeaponBase::DeflectProjectiles</c>, <c>tf_weaponbase.cpp:5900</c>,
/// the cray force <c>tf_weapon_flamethrower.cpp:1306-1566</c>). The damage
/// and the crit flag are the behaviour's
/// (<see cref="TFFlamethrowerBehaviour"/>).
///
/// <para>
/// Stock's sweep collects the sphere, keeps what it can see and what is
/// deflectable, retests players against a truncated cone
/// (<c>physcollision->IsBoxIntersectingCone</c>, :1685-1699) — the retest is
/// <see cref="TFAirBlastCone"/>, over the target's collision box and the
/// doubled deflection radius stock cones — and the cray force reflects a
/// grounded target off their ground and lifts them to its minimum Z
/// (<c>ComputeCrayAirBlastForce</c>, :1453-1565).
/// </para>
/// </summary>
[SideService(Side.Server, As = [typeof(ITFFlameEffects)])]
public sealed class TFFlameEffects(IEngineEntities entities, IEnginePlayers players,
                                   IEntityDirectory directory, IEngineWorldQuery world,
                                   IEngineNetworking networking, ITFPlayerConditions conditions,
                                   ITFWeaponOwners owners, ILog log,
                                   TFAirBlastCrayConVar airblastCray,
                                   TFFlameThrowerBurstZvelocityConVar burstZvelocity,
                                   TFPushbackScaleConVar pushbackScale,
                                   TFPushbackScaleVerticalConVar pushbackScaleVertical,
                                   TFPlayerCarriers carriers,
                                   AttributeHooks hooks, ITFPlayerResupply health, IEngineGameEvents events,
                                   ILagCompensation lagCompensation, TFAfterburns afterburns,
                                   TFDamageRecords records, IGameClock clock, ITFPlayerStats stats,
                                   TFPunchImpulse punches, IUniformRandom random)
    : ITFFlameEffects, IOrderedHook
{
    /// <summary>Stage 2.11's band (+960..+979 of TF2's thousand).</summary>
    public const int Order = 1_000_000 - 1_000 + 960;

    /// <summary>The airblast's view punch on the pushed player, <c>RandomInt( 10, 15 )</c> degrees of pitch (tf_weapon_flamethrower.cpp:1707).</summary>
    public const int ViewPunchMin = 10, ViewPunchMax = 15;

    /// <summary>The blaster's attribute that pushes no player (<c>CanAirBlastPushPlayer</c>, :377-378).</summary>
    public const string NoPushAttribute = "airblast_pushback_disabled";

    /// <summary>The blaster's attribute that spares the pushed player the punch (:1704-1705).</summary>
    public const string NoViewPunchAttribute = "airblast_pushback_no_viewpunch";

    /// <summary><c>DeflectProjectiles</c>' 64 (tf_weaponbase.cpp:5918).</summary>
    private const int MaxDeflected = 64;

    /// <summary><c>INVALID_ITEM_DEF_INDEX</c>: stock's <c>weapon_def_index</c> for an itemless weapon.</summary>
    private const int NoItemDefIndex = -1;

    /// <summary>Stock's <c>MAX_TRACE_LENGTH</c>.</summary>
    private const float MaxTraceLength = 5676f;

    /// <summary>The vacuum's box half extent (<c>vHull</c>, tf_weapon_flaregun.cpp:532).</summary>
    private const float VacuumHalfExtent = 16f;

    /// <summary>The vacuum's reach, the eye plus it along the aim (tf_weapon_flaregun.cpp:535).</summary>
    private const float VacuumReach = 256f;

    /// <summary>One manager per burst-holding owner, as stock's m_hFlameManager is per weapon.</summary>
    private readonly Dictionary<EntityHandle, EntityHandle> _managers = [];

    private readonly TFAirBlastCrayConVar _airblastCray = airblastCray;
    private readonly TFFlameThrowerBurstZvelocityConVar _burstZvelocity = burstZvelocity;
    private readonly TFPushbackScaleConVar _pushbackScale = pushbackScale;
    private readonly TFPushbackScaleVerticalConVar _pushbackVertical = pushbackScaleVertical;
    private readonly TFPlayerCarriers _carriers = carriers;
    private readonly TFAfterburns _afterburns = afterburns;

    public int HookOrder => Order;

    public void Flames(in WeaponAttackContext attack, TFWeaponScript script, ShotDamage shot)
    {
        EntityHandle owner = players.GetHandle(attack.Command.OwnerIndex);
        if (!entities.IsValid(owner))
            return;

        // The flame's session (tf_weapon_flamethrower.cpp:808, :934): the
        // per-tick cone work sees the other players where the pyro saw them.
        lagCompensation.Start(owner);
        try
        {
            Vector forward = Angles.Forward(entities.GetEyeAngles(owner));

            // The muzzle: the eye plus the flame offset's forward and right (the
            // convar's "40 5 0"; the up is 0) — GetFlameOriginPos
            // (tf_weapon_flamethrower.cpp:2111-2128).
            Vector right = Angles.RightUp(forward).Right;
            Vector muzzle = entities.GetEyePosition(owner)
                          + forward * TFAirBlastDefs.MuzzleForward + right * TFAirBlastDefs.MuzzleRight;

            if (ManagerFor(owner) is not { } manager)
                return;

            // UpdateDamage and AddPoint each firing interval (:892-897). Stock
            // reads the pyro's class off the attacker per collide; the seam reads
            // classes by index, so the answer rides in here. Stock's behind-crit
            // flag (:875-876) is the firing item's hook, asked the same way the
            // airblast's extinguish heal asks its own (:164), and reaches the
            // collide through UpdateDamage (:895): only the set's exactly one
            // turns it on.
            IAttributeProvider? item = owners.ItemOf(attack.Command.OwnerIndex, script.Name);
            manager.UpdateDamage(script, shot, TFFlameManagerDefs.BurnFrequency,
                                 owners.ClassOf(attack.Command.OwnerIndex) == TFClass.Pyro,
                                 hooks.Int(0, "set_flamethrower_back_crit", item) == 1);

            // The shooter's own velocity rides along (InitializePoint,
            // tf_flame.cpp:250-260).
            manager.AddPoint(muzzle, forward, entities.GetVelocity(owner));
            log.Msg($"[TF2/Flames] flame point by {owner}, {manager.PointCount} live\n");
        }
        finally
        {
            lagCompensation.Finish(owner);
        }
    }

    /// <summary>
    /// The owner's manager, created on the first tick and re-made when its
    /// last point removed it — stock's m_hFlameManager is a handle the weapon
    /// re-fills when it goes null (:879-890).
    /// </summary>
    private TFFlameManager? ManagerFor(EntityHandle owner)
    {
        if (_managers.TryGetValue(owner, out EntityHandle handle)
            && directory.Get(handle) is TFFlameManager alive)
            return alive;

        handle = entities.Create(TFFlameManagerDefs.ClassName);
        if (!entities.IsValid(handle))
            return null;

        entities.Spawn(handle);

        if (directory.Get(handle) is not TFFlameManager manager)
            return null;

        manager.SetAttacker(owner);
        _managers[owner] = handle;
        return manager;
    }

    /// <summary>
    /// The blast (<c>DeflectProjectiles</c>): refused outright with the
    /// blaster's eyes under the water (:5906-5907); everything in the
    /// deflection sphere the blaster can see, but never the blaster themself
    /// (:5932) — a rocket is sent back, a player pushed or a burning teammate
    /// put out.
    /// </summary>
    public void AirBlast(in WeaponAttackContext attack, TFWeaponScript script)
    {
        EntityHandle owner = players.GetHandle(attack.Command.OwnerIndex);
        if (!entities.IsValid(owner))
            return;

        if (Underwater(owner))
        {
            log.Msg($"[TF2/Flames] airblast refused, {owner} is underwater\n");
            return;
        }

        // The firing item: the extinguish heal reads its hook off it.
        IAttributeProvider? item = owners.ItemOf(attack.Command.OwnerIndex, script.Name);

        Vector forward = Angles.Forward(entities.GetEyeAngles(owner));
        Vector eye = entities.GetEyePosition(owner);
        // CTFFlameThrower::GetDeflectionRadius (tf_weapon_flamethrower.cpp:1231-1250): the
        // base radius under the item's deflection_size_multiplier (:1247).
        float radius = DeflectionRadius(item);
        Vector center = eye + forward * radius;

        Span<EntityHandle> nearby = stackalloc EntityHandle[MaxDeflected];
        int count = world.EntitiesInSphere(center, radius, nearby);

        for (int i = 0; i < count; i++)
        {
            EntityHandle target = nearby[i];
            if (target == EntityHandle.None || target == owner)
                continue;

            // Stock's FVisible (MASK_SOLID, :5938): nothing solid between but
            // the target themselves.
            Vector targetCenter = entities.GetWorldSpaceCenter(target);
            TraceResult seen = world.TraceLine(eye, targetCenter, TraceMask.ShotHull, owner);
            if (seen.Fraction != 1f && seen.Entity != target)
                continue;

            if (directory.Get(target) is TFRocket rocket)
            {
                if (NotOwnTeam(rocket.State.TeamNumber, owner))
                    Deflect(rocket, owner, eye, forward, targetCenter);
            }
            else if (directory.Get(target) is TFPipebomb pipe)
            {
                if (NotOwnTeam(pipe.State.TeamNumber, owner))
                    Deflect(pipe, owner, eye, forward, targetCenter, script.Primary.Damage);
            }
            else if (directory.Get(target) is TFStickybomb bomb)
            {
                if (NotOwnTeam(bomb.State.TeamNumber, owner))
                    Deflect(bomb, owner, eye, forward, targetCenter);
            }
            else if (directory.Get(target) is TFProjectileEnergyRing ring)
            {
                // Stock's ring is never deflected (its IsDeflectable is false —
                // tf_projectile_energy_ring.h:57); the owner's item's
                // energy_weapon_no_deflect, read through the entity, says the
                // same for items that carry it.
                if (ring.RefusesDeflect())
                    log.Msg($"[TF2/Flames] {TFProjectileEntityNames.EnergyRing} spared by {owner}\n");
            }
            else if (directory.Get(target) is TFProjectileEnergyBall ball)
            {
                // The ball is deflectable (tf_projectile_energy_ball.h:53)
                // unless its owner's item rules otherwise — the stock header
                // answers plain true, the attribute answers the same way the
                // ring's header does for its own kind.
                if (!ball.RefusesDeflect())
                    Deflect(ball, owner, eye, forward, targetCenter);
            }
            else if (directory.Get(target) is TFFlare flare)
            {
                if (NotOwnTeam(flare.State.TeamNumber, owner))
                    Deflect(flare, owner, eye, forward, targetCenter);
            }
            else if (directory.Get(target) is TFArrow arrow)
            {
                // The arrow's team is its owner's (CTFProjectile_Arrow keeps no row of its own here).
                if (NotOwnTeam(players.GetTeam(players.GetHandle(arrow.OwnerIndex)), owner))
                    Deflect(arrow, owner, eye, forward, targetCenter);
            }
            else if (entities.IsPlayer(target))
                DeflectPlayer(item, target, owner, eye, forward, targetCenter);
        }

        log.Msg($"[TF2/Flames] airblast by {owner} over {count} near\n");
    }

    /// <summary>
    /// Stock's own-team refusal (<c>tf_weapon_flamethrower.cpp:1914-1920</c>,
    /// the passtime ball's excepted — the port has no ball): a projectile of
    /// the blaster's own team is not deflected at all. The team is the wire's,
    /// which is the thrower's or the last deflector's as the type keeps it; 0
    /// is no team at all, never one's own.
    /// </summary>
    private bool NotOwnTeam(int team, EntityHandle deflector)
        => team == 0 || team != players.GetTeam(deflector);

    /// <summary>
    /// The deflection's aim (<c>DeflectEntity</c>'s trace and direction,
    /// <c>tf_weaponbase.cpp:6050-6055</c>) with the old speed applied along it
    /// (:6069-6083, the seam's write reaches the physics object): the ray from
    /// the eyes along the aim stops where it may, and the direction is from
    /// that stop to the target.
    /// </summary>
    private Vector Arc(EntityHandle target, EntityHandle owner, Vector eye, Vector forward, Vector targetCenter)
    {
        TraceResult tr = world.TraceLine(eye, eye + forward * MaxTraceLength, TraceMask.ShotHull, owner);
        Vector direction = (tr.End - targetCenter).Normalized;
        entities.SetVelocity(target, direction * entities.GetVelocity(target).Length);
        return direction;
    }

    /// <summary>
    /// A pipe, through the same <c>DeflectEntity</c> (:6043-6090): the arc
    /// above, then the pipe's own <c>Deflected</c> (:6086) — and the facing to
    /// match the direction it leaves on (:6088-6090).
    /// </summary>
    private void Deflect(TFPipebomb pipe, EntityHandle owner, Vector eye, Vector forward, Vector pipeCenter, float scriptDamage)
    {
        Vector direction = Arc(pipe.Handle, owner, eye, forward, pipeCenter);
        // The pipe's launcher is the deflector's weapon now (tf_weapon_grenade_pipebomb.cpp:1249): its script damage is
        // what the deflector's own pass in the pipe's blast takes (tf_weaponbase_grenadeproj.cpp:387).
        pipe.DeflectedBy(owner, conditions.InCond(owner, TFCond.Critboosted),
                         players.GetActiveWeapon(owner), scriptDamage);
        entities.SetAngles(pipe.Handle, Angles.FromVector(direction));
        log.Msg($"[TF2/Flames] {TFProjectileEntityNames.Pipebomb} deflected by {owner}, its own pass worth {pipe.SelfBaseDamage}\n");
    }

    /// <summary>
    /// A sticky, through the same <c>DeflectEntity</c> (:6043-6090): the arc,
    /// then the sticky's own <c>Deflected</c> (:6086) — the blow whose force
    /// is the aim times <c>DeflectionForce(WorldAlignSize, 90, 12)</c>
    /// (<c>tf_weaponbase.cpp:6103</c>) — and the facing (:6088-6090).
    /// </summary>
    private void Deflect(TFStickybomb bomb, EntityHandle owner, Vector eye, Vector forward, Vector bombCenter)
    {
        Vector direction = Arc(bomb.Handle, owner, eye, forward, bombCenter);
        (Vector mins, Vector maxs) = entities.GetBounds(bomb.Handle);
        bomb.DeflectedBy(owner, direction * DeflectionForce(maxs - mins, 90f, 12f));
        entities.SetAngles(bomb.Handle, Angles.FromVector(direction));
        log.Msg($"[TF2/Flames] {TFProjectileEntityNames.Stickybomb} deflected by {owner}\n");
    }

    /// <summary>
    /// <c>CTFWeaponBase::DeflectionForce</c> (<c>tf_weaponbase.cpp:6103-6113</c>)
    /// — the same formula as the flamethrower's <c>AirBurstDamageForce</c>
    /// (<c>tf_weapon_flamethrower.cpp:950-960</c>), the old arm's push: the
    /// damage times the reference box's volume constant over the target's,
    /// times the scale — at most 1000.
    /// </summary>
    private static float DeflectionForce(Vector size, float damage, float scale)
        => MathF.Min(damage * (48f * 48f * 82f) / (size.X * size.Y * size.Z) * scale, 1000f);

    /// <summary>
    /// A rocket (<c>DeflectEntity</c>, <c>tf_weaponbase.cpp:6043-6086</c>):
    /// the aim's ray stopped where it may, and the direction is from the
    /// rocket to that stop; the rocket leaves at its old speed along it.
    /// </summary>
    private void Deflect(TFRocket rocket, EntityHandle owner, Vector eye, Vector forward, Vector rocketCenter)
    {
        TraceResult tr = world.TraceLine(eye, eye + forward * MaxTraceLength, TraceMask.ShotHull, owner);
        Vector direction = (tr.End - rocketCenter).Normalized;

        rocket.DeflectBy(owner, direction * entities.GetVelocity(rocket.Handle).Length,
                         conditions.InCond(owner, TFCond.Critboosted));
        log.Msg($"[TF2/Flames] {TFProjectileEntityNames.Rocket} deflected by {owner}\n");
    }

    /// <summary>
    /// A flare, through the same <c>DeflectEntity</c> (<c>tf_weaponbase.cpp:6043-6090</c>) and its own <c>Deflected</c>
    /// (<c>tf_projectile_flare.cpp:589-615</c>): the arc at its old speed, the deflector's team, launcher and ownership, the
    /// crit under the boost, and the facing.
    /// </summary>
    private void Deflect(TFFlare flare, EntityHandle owner, Vector eye, Vector forward, Vector flareCenter)
    {
        float speed = entities.GetVelocity(flare.Handle).Length;
        Vector direction = Arc(flare.Handle, owner, eye, forward, flareCenter);
        flare.DeflectBy(owner, direction * speed, conditions.InCond(owner, TFCond.Critboosted), players.GetActiveWeapon(owner));
        entities.SetAngles(flare.Handle, Angles.FromVector(direction));
        log.Msg($"[TF2/Flames] {TFProjectileEntityNames.Flare} deflected by {owner}\n");
    }

    /// <summary>
    /// An arrow, through the same <c>DeflectEntity</c> (<c>tf_weaponbase.cpp:6043-6090</c>) and its own <c>Deflected</c>
    /// (<c>tf_projectile_arrow.cpp:1149-1180</c>): the arc at its old speed, the deflector's ownership and launcher, the crit
    /// under the boost, and the facing.
    /// </summary>
    private void Deflect(TFArrow arrow, EntityHandle owner, Vector eye, Vector forward, Vector arrowCenter)
    {
        float speed = entities.GetVelocity(arrow.Handle).Length;
        Vector direction = Arc(arrow.Handle, owner, eye, forward, arrowCenter);
        arrow.DeflectBy(owner, direction * speed, conditions.InCond(owner, TFCond.Critboosted), players.GetActiveWeapon(owner));
        entities.SetAngles(arrow.Handle, Angles.FromVector(direction));
        log.Msg($"[TF2/Flames] {TFProjectileEntityNames.Arrow} deflected by {owner}\n");
    }

    /// <summary>
    /// The mangler's ball, through the same <c>DeflectEntity</c>
    /// (<c>tf_weaponbase.cpp:6043-6090</c>) and its own <c>Deflected</c>
    /// (<c>tf_projectile_energy_ball.cpp:216-241</c>): the arc, then the
    /// ownership the stock deflection carries — the deflector's team, the
    /// deflector's active weapon, the crit under the boost.
    /// </summary>
    private void Deflect(TFProjectileEnergyBall ball, EntityHandle owner, Vector eye, Vector forward, Vector ballCenter)
    {
        TraceResult tr = world.TraceLine(eye, eye + forward * MaxTraceLength, TraceMask.ShotHull, owner);
        Vector direction = (tr.End - ballCenter).Normalized;

        ball.DeflectBy(owner, direction * entities.GetVelocity(ball.Handle).Length,
                       conditions.InCond(owner, TFCond.Critboosted), players.GetActiveWeapon(owner));
        log.Msg($"[TF2/Flames] {TFProjectileEntityNames.EnergyBall} deflected by {owner}\n");
    }

    /// <summary>
    /// A player (<c>CTFFlameThrower::DeflectPlayer</c>,
    /// <c>tf_weapon_flamethrower.cpp:1616-1855</c>): a burning teammate is put
    /// out (:1620-1622) — the blaster healed by the item's
    /// <c>extinguish_restores_health</c> (:1624-1643) — and nothing else touches them;
    /// an enemy is retested against the cone over their collision box
    /// (:1685-1699) and, still in, pushed by the arm <c>tf_airblast_cray</c>
    /// names — the cray force (:1720-1762: the reflect, the remaining power
    /// and the conditions, off the ground with the impulse) or the old
    /// pushback (:1764-1830).
    /// </summary>
    private void DeflectPlayer(IAttributeProvider? item, EntityHandle target, EntityHandle owner, Vector eye,
                               Vector forward, Vector targetCenter)
    {
        if (players.GetTeam(target) == players.GetTeam(owner))
        {
            if (conditions.InCond(target, TFCond.Burning))
            {
                if (conditions.Remove(target, TFCond.Burning))
                    HealExtinguisher(item, owner);
                log.Msg($"[TF2/Flames] airblast extinguished {target}\n");
            }
            return;
        }

        // Stock's CanAirBlastPushPlayer (:368-381, the gate at :1660): a blaster whose item carries
        // airblast_pushback_disabled pushes no enemy, and so punches none.
        if (hooks.Int(0, NoPushAttribute, item) != 0)
            return;

        // Stock's IsImmuneToPushback (:1661-1662; tf_player_shared.cpp:8135-8152): a
        // Quick-Fix Über, the immune condition, or a spun-up Heavy whose kit grants it.
        if (ImmuneToPushback(target))
            return;

        // The cone retest (stock's is over GetAbsOrigin + WorldAlignMins/Maxs,
        // against a cone twice the deflection radius long, :1685-1699).
        (Vector mins, Vector maxs) = entities.GetBounds(target);
        Vector targetOrigin = entities.GetOrigin(target);
        // The cone's half-angle wears the item's mult_airblast_cone_scale (:1682-1690).
        if (!TFAirBlastCone.BoxIntersects(targetOrigin + mins, targetOrigin + maxs,
                                          eye, forward, 2f * DeflectionRadius(item),
                                          hooks.Float(1f, "mult_airblast_cone_scale", item) * TFAirBlastDefs.AirBlastConeAngle))
            return;

        // The punch (:1702-1709): the pushed player's view pitched 10 to 15 degrees down by his own ApplyPunchImpulseX,
        // unless the blaster's item carries airblast_pushback_no_viewpunch.
        if (hooks.Int(0, NoViewPunchAttribute, item) == 0)
            punches.ApplyX(target, random.RandomInt(ViewPunchMin, ViewPunchMax));

        // The push direction is the aim with the direction to the target's
        // yaw (:1722-1736): pitch control is off.
        Vector toTarget = (targetCenter - entities.GetWorldSpaceCenter(owner)).Normalized;
        Vector aimAngles = Angles.FromVector(Angles.Forward(entities.GetEyeAngles(owner)));
        Vector toAngles = Angles.FromVector(toTarget);
        Vector pushDirection = Angles.Forward(new Vector(aimAngles.X, toAngles.Y, 0f));

        if (_airblastCray.Value)
        {
            // The cray arm (:1720-1762): the conds, then the force — the
            // ground strip is the seam's clearGround, stock's flag and
            // SetGroundEntity(NULL) pair (:1741-1742).
            conditions.Add(target, TFCond.AirCurrent);
            conditions.Add(target, TFCond.KnockedIntoAir);
            conditions.Add(target, TFCond.LostFooting, duration: TFAirBlastDefs.LoseFootingDuration);
            entities.ApplyVelocityImpulse(target, CrayForce(item, target, pushDirection), clearGround: true);
        }
        else
        {
            BlastPlayerTheOldWay(item, target, owner, toTarget);
        }

        // The push's after-effects (:1833-1849): the Pyro joins the victim's damager history, so a push to his death
        // is the Pyro's kill (TFEnvironmentalDeathCredit); a shield charge ends where it is (InterruptCharge,
        // tf_player_shared.cpp:6209-6215: the condition's time zeroed, the meter kept); and a push of an Über earns the
        // Pyro 5 bonus points (stock's minibosses' 10 have no port).
        records.NoteDamager(target.EntryIndex, owner, clock.Now);
        if (conditions.InCond(target, TFCond.ShieldCharge))
            _carriers.ConditionsOf(target.EntryIndex)?.SetDuration(TFCond.ShieldCharge, 0f);
        if (Invulnerable(target))
            stats.Increment(owner, TFStat.BonusPoints, UberPushBonus);

        log.Msg($"[TF2/Flames] airblast pushed {target}\n");
    }

    /// <summary>The bonus points for pushing an invulnerable player (tf_weapon_flamethrower.cpp:1845-1849, a non-miniboss's 5).</summary>
    public const int UberPushBonus = 5;

    /// <summary>
    /// <c>CTFPlayerShared::IsImmuneToPushback</c> (tf_player_shared.cpp:8135-8152): the Quick-Fix's Megaheal, the
    /// immune-to-pushback condition, or a Heavy aiming (spun up) whose items grant <c>spunup_push_force_immunity</c>.
    /// </summary>
    private bool ImmuneToPushback(EntityHandle target)
    {
        if (conditions.InCond(target, TFCond.Megaheal) || conditions.InCond(target, TFCond.ImmuneToPushback))
            return true;
        return conditions.InCond(target, TFCond.Aiming) && owners.ClassOf(target.EntryIndex) == TFClass.HeavyWeapons
               && hooks.Int(0, "spunup_push_force_immunity", owners.ManagerOf(target.EntryIndex)) != 0;
    }

    /// <summary><c>CTFPlayerShared::IsInvulnerable</c> (tf_player_shared.cpp:8099): any of the four invulnerable conditions.</summary>
    private bool Invulnerable(EntityHandle target)
        => conditions.InCond(target, TFCond.Invulnerable) || conditions.InCond(target, TFCond.InvulnerableUserBuff)
           || conditions.InCond(target, TFCond.InvulnerableHideUnlessDamaged) || conditions.InCond(target, TFCond.InvulnerableCardEffect);

    /// <summary>
    /// The extinguish heal (<c>tf_weapon_flamethrower.cpp:1624-1643</c>):
    /// <c>extinguish_restores_health</c> on the firing item heals the blaster
    /// by its value, and when anything healed the <c>player_healonhit</c>
    /// event names the amount, the healed edict and the firing item's
    /// defindex (stock's -1 without one).
    /// </summary>
    private void HealExtinguisher(IAttributeProvider? item, EntityHandle owner)
    {
        int restore = hooks.Int(0, "extinguish_restores_health", item);
        if (restore <= 0)
            return;

        health.TakeHealth(owner, restore);

        IntPtr ev = events.EventCreate("player_healonhit");
        if (ev == IntPtr.Zero)
            return;
        events.EventSetInt(ev, "amount", restore);
        events.EventSetInt(ev, "entindex", entities.GetIndex(owner));
        events.EventSetInt(ev, "weapon_def_index",
                           item is AttributeContainer { Item: { } def } ? def.Defindex : NoItemDefIndex);
        events.EventFire(ev);
    }

    /// <summary>
    /// The Manmelter's vacuum (<c>CTFFlareGun_Revenge::ChargePostFrame</c> over
    /// <c>ExtinguishPlayerInternal</c>, <c>tf_weapon_flaregun.cpp:518-603</c>):
    /// the hull box down the aim — half extents 16, 256 deep, MASK_SOLID
    /// (:532-535) — names one target, and a burning teammate of the blaster's
    /// is put out, the burner read before the extinguish takes the burn with
    /// it (:540-542). An enemy's burner banks the blaster a revenge crit, the
    /// purse's own clamp (<see cref="TFRevengeCrits"/>), and bears the
    /// condition with it while the count stands
    /// (<c>CTFPlayerShared::SetRevengeCrits</c>, tf_player_shared.cpp:14479-14482
    /// — this gun is the active weapon at both ends of the count); the
    /// teammate's fires earn nothing (:550). The heal is the enemy arm's too
    /// (:556-575), <see cref="HealExtinguisher"/>'s ask.
    /// </summary>
    public bool ExtinguishBeam(in WeaponAttackContext attack, TFWeaponScript script)
    {
        EntityHandle owner = players.GetHandle(attack.Command.OwnerIndex);
        if (!entities.IsValid(owner))
            return false;

        Vector forward = Angles.Forward(entities.GetEyeAngles(owner));
        Vector eye = entities.GetEyePosition(owner);

        Vector half = new(VacuumHalfExtent, VacuumHalfExtent, VacuumHalfExtent);
        HullResult hit = world.TraceHull(eye, eye + forward * VacuumReach, Vector.Zero - half, half, TraceMask.Solid, owner);
        EntityHandle target = hit.Entity;
        if (target == EntityHandle.None || target == owner || !entities.IsPlayer(target))
            return false;

        // ExtinguishPlayerInternal's two gates (:590-592): the teammate, and
        // the burn the vacuum is for.
        if (players.GetTeam(target) != players.GetTeam(owner)
            || !conditions.InCond(target, TFCond.Burning))
            return false;

        // The burner, before the removal takes the burn's answer with it
        // (:541-542's order).
        EntityHandle burner = _afterburns.Of(entities.GetIndex(target))?.Burn.Attacker ?? EntityHandle.None;

        if (!conditions.Remove(target, TFCond.Burning))
            return false;

        log.Msg($"[TF2/Flames] manmelter vacuum extinguished {target}\n");

        if (burner == EntityHandle.None
            || !entities.IsValid(burner)
            || players.GetTeam(burner) == players.GetTeam(owner))
            return true;

        var state = _carriers.Get(attack.Command.OwnerIndex);
        if (state is not { })
            return true;

        state.RevengeCrits = RevengePurse.Clamped(state.RevengeCrits + 1);
        if (!conditions.InCond(owner, TFCond.Critboosted))
            conditions.Add(owner, TFCond.Critboosted);

        HealExtinguisher(owners.ItemOf(attack.Command.OwnerIndex, script.Name), owner);
        return true;
    }

    /// <summary>
    /// The old airblast (:1764-1830): the stun unless the target is already
    /// airborne, <c>AirBurstDamageForce</c> (:950-960 — the deflection
    /// force's own formula) along the aim and the burst's vertical kick, the
    /// velocity stomped first (:1826), the push through the generic impulse
    /// (<c>tf_player.cpp:3369</c>) — its ground floor the flag answers, its
    /// vulnerability attributes and reverse blast arms waits, as the cray
    /// arm's own do. The blaster's item answers <c>airblast_pushback_no_stun</c>
    /// (:1773-1774), <c>airblast_pushback_scale</c> on the force (:1786) and
    /// <c>airblast_vertical_pushback_scale</c> on the lift (:1805-1806).
    /// </summary>
    private void BlastPlayerTheOldWay(IAttributeProvider? item, EntityHandle target, EntityHandle owner, Vector toTarget)
    {
        if (hooks.Int(0, "airblast_pushback_no_stun", item) == 0 && !conditions.InCond(target, TFCond.KnockedIntoAir))
            _carriers.Part<TFStunStack>(target.EntryIndex)?.Stun(target, TFAirBlastDefs.OldAirblastStunDuration,
                                                                  TFAirBlastDefs.OldAirblastStunAmount,
                                                                  TFStunFlags.Movement, owner);

        (Vector mins, Vector maxs) = entities.GetBounds(target);
        // The debug scales ride the power and the lift (:1789, :1811) — the
        // push is the force under tf_pushbackscalescale, the Z the burst
        // velocity under tf_pushbackscalescale_vertical.
        float force = hooks.Float(DeflectionForce(maxs - mins, TFAirBlastDefs.OldAirblastDamage, TFAirBlastDefs.OldAirblastPushScale),
                                  "airblast_pushback_scale", item);
        float lift = hooks.Float(_burstZvelocity.Value, "airblast_vertical_pushback_scale", item);
        Vector push = toTarget * (force * _pushbackScale.Value) + new Vector(0f, 0f, lift * _pushbackVertical.Value);

        // The pushed player's own vulnerability rides the whole push
        // (tf_player.cpp:3384's hook over the player, so the whole walk:
        // the Mantreads are a wearable, never held).
        push *= hooks.Float(1f, "airblast_vulnerability_multiplier",
                            owners.ManagerOf(target.EntryIndex));

        if (networking.EntityGetState(target, out _).HasFlag(EntityState.OnGround)
            && push.Z < TFAirBlastDefs.JumpMinSpeed)
            push = new Vector(push.X, push.Y, TFAirBlastDefs.JumpMinSpeed);

        entities.SetVelocity(target, Vector.Zero);
        conditions.Add(target, TFCond.KnockedIntoAir);
        // The flag strip of the generic impulse (:3396); the ground entity
        // goes with it, as the seam's clearGround clears both.
        entities.ApplyVelocityImpulse(target, push, clearGround: true);
    }

    /// <summary>
    /// <c>ComputeCrayAirBlastForce</c> (:1306-1566): the incoming momentum
    /// along the aim is reflected by the coefficient, whatever power is left
    /// over after the reflection's cost pushes (:1431-1451), a grounded
    /// target's into-ground momentum is mirrored off their ground normal
    /// (:1465-1505, traced over the player hull — stock's MASK_PLAYERSOLID,
    /// which the seam's solid mask stands in for), and a grounded target is
    /// lifted to <c>tf_airblast_cray_ground_minz</c> by power stolen from the
    /// push's XY (:1513-1564). The power and the final Z wear the blaster's
    /// item's <c>airblast_pushback_scale</c> and
    /// <c>airblast_vertical_pushback_scale</c> and the target's
    /// <c>airblast_vulnerability_multiplier</c> and
    /// <c>airblast_vertical_vulnerability_multiplier</c> (:1323-1327).
    /// </summary>
    private Vector CrayForce(IAttributeProvider? item, EntityHandle target, Vector aim)
    {
        Vector targetVelocity = entities.GetVelocity(target);
        IAttributeProvider? victim = owners.ManagerOf(target.EntryIndex);
        bool onGround = networking.EntityGetState(target, out _).HasFlag(EntityState.OnGround);

        Vector result = Vector.Zero;

        float momentumAlongAim = targetVelocity.Dot(aim);
        if (momentumAlongAim < 0f)
            result += aim * (-TFAirBlastDefs.ReflectCoeff * momentumAlongAim);

        // The blaster's item's pushback scale (CALL_ATTRIB_HOOK_FLOAT, :1324), the
        // target's airblast vulnerability (CALL_ATTRIB_HOOK_FLOAT_ON_OTHER :1326)
        // and the debug scale (:1330-1331) land in the power the push spends.
        float power = hooks.Float(TFAirBlastDefs.AirBlastPower, "airblast_pushback_scale", item);
        power = hooks.Float(power, "airblast_vulnerability_multiplier", victim);
        float remainingPush = power * _pushbackScale.Value - result.Length * TFAirBlastDefs.ReflectCostCoeff;
        if (remainingPush > 0f)
            result += aim * remainingPush;

        if (onGround)
        {
            // The ground normal, from a hull trace 5 down (:1472-1475).
            (Vector mins, Vector maxs) = entities.GetBounds(target);
            Vector targetOrigin = entities.GetOrigin(target);
            SurfaceTraceResult ground = world.TraceBox(targetOrigin, targetOrigin + new Vector(0f, 0f, -5f),
                                                       mins, maxs, TraceMask.Solid, target);
            if (ground.Hit)
            {
                float fromGround = (targetVelocity + result).Dot(ground.Normal);
                if (fromGround < 0f)
                    result += ground.Normal * (-2f * fromGround);
            }

            // The minimum Z, bought with the push's own XY (:1513-1564).
            if (TFAirBlastDefs.AirBlastGroundMinZ > 0f)
            {
                float addZ = TFAirBlastDefs.AirBlastGroundMinZ - (targetVelocity + result).Z;
                if (addZ > 0f)
                {
                    float initialXY = new Vector(result.X, result.Y, 0f).Length;
                    addZ = MathF.Min(addZ, initialXY);

                    float magnitudeSquared = result.LengthSquared;
                    if (magnitudeSquared < addZ * addZ)
                    {
                        // Redirect all available power upwards.
                        result = new Vector(0f, 0f, MathF.Sqrt(magnitudeSquared));
                    }
                    else
                    {
                        // Redirect to a (z + addZ) Z component without
                        // changing the magnitude or the XY projection:
                        // N = √(−addZ² − 2·addZ·z + x² + y²) / √(x² + y²).
                        float resultXYSquared = new Vector(result.X, result.Y, 0f).LengthSquared;
                        if (resultXYSquared > 0f)
                        {
                            // Stock's FastSqrt(0) here is a 0/0 NaN; a push
                            // with no XY is left as it is instead.
                            float scaleBase = -(addZ * addZ) - 2f * addZ * result.Z + resultXYSquared;
                            float scale = MathF.Sqrt(MathF.Max(scaleBase, 0f)) / MathF.Sqrt(resultXYSquared);
                            result = new Vector(result.X * scale, result.Y * scale, result.Z + addZ);
                        }
                    }
                }
            }
        }

        // The vertical scale lands once the ground work is done, on the
        // result's Z (:1574-1577) — the multiplier stock starts at 1 and the
        // blaster's item's airblast_vertical_pushback_scale (:1325), the target's
        // airblast_vertical_vulnerability_multiplier (:1327) and the debug
        // scale (:1332) raise.
        float vertical = hooks.Float(1f, "airblast_vertical_pushback_scale", item);
        vertical = hooks.Float(vertical, "airblast_vertical_vulnerability_multiplier", victim) * _pushbackVertical.Value;
        if (vertical != 1f)
            result = new Vector(result.X, result.Y, result.Z * vertical);

        return result;
    }

    /// <summary>The blast's reach: <see cref="TFAirBlastDefs.DeflectionRadius"/> under the item's <c>deflection_size_multiplier</c> (tf_weapon_flamethrower.cpp:1247).</summary>
    private float DeflectionRadius(IAttributeProvider? item)
        => hooks.Float(1f, "deflection_size_multiplier", item) * TFAirBlastDefs.DeflectionRadius;

    /// <summary>The blaster's eyes under the water: the movement state's water level at WL_Eyes.</summary>
    private bool Underwater(EntityHandle owner)
        => directory.Get(owner) is SsPlayer player && player.State.WaterLevel == GameMovement.WlEyes;
}

/// <summary>
/// The airblast's constants and the muzzle offset: the flamethrower's convars
/// (<c>tf_weapon_flamethrower.cpp:61-122</c>) and
/// <c>tf_flamethrower_new_flame_offset</c> "40 5 0" (:61) at their defaults.
/// </summary>
public static class TFAirBlastDefs
{
    /// <summary>The flame's start relative to the eye, the convar's forward and right.</summary>
    public const float MuzzleForward = 40f;
    public const float MuzzleRight = 5f;

    /// <summary><c>CTFWeaponBase::GetDeflectionRadius</c> (<c>tf_weaponbase.h:427</c>): the blast's reach.</summary>
    public const float DeflectionRadius = 128f;

    public const float AirBlastPower = 600f;
    public const float ReflectCoeff = 2f;
    public const float ReflectCostCoeff = 0.5f;
    public const float LoseFootingDuration = 0.5f;

    /// <summary>
    /// <c>tf_airblast_cray_ground_minz</c> 100: a grounded target's minimum
    /// away-from-ground speed after the push. <c>tf_airblast_cray_ground_reflect</c> defaults on.
    /// </summary>
    public const float AirBlastGroundMinZ = 100f;

    /// <summary>The old arm's stun (<c>tf_weapon_flamethrower.cpp:1780</c>) and burst force (:1784).</summary>
    public const float OldAirblastStunDuration = 0.5f;
    public const float OldAirblastStunAmount = 1f;
    public const float OldAirblastDamage = 60f;
    public const float OldAirblastPushScale = 6f;

    /// <summary>JUMP_MIN_SPEED (tf_player.cpp:151): the generic impulse's floor on a grounded target's Z.</summary>
    public const float JumpMinSpeed = 268.3281572999747f;

    /// <summary><c>tf_flamethrower_airblast_cone_angle</c> 35: the cone retest's half-angle, in degrees.</summary>
    public const float AirBlastConeAngle = 35f;
}

/// <summary>
/// A box against a truncated cone — <c>physcollision->IsBoxIntersectingCone</c>
/// over vphysics's <c>truncatedcone_t</c> (apex at <c>origin</c>, the base disc
/// of radius <c>h·tanθ</c> at <c>origin + h·normal</c>) — as plain math, for
/// the airblast's player retest (<c>tf_weapon_flamethrower.cpp:1685-1699</c>).
///
/// <para>
/// A separating-axis test over the cone's face families. The caps: the cone
/// lives in <c>0 ≤ normal·(p−apex) ≤ h</c>. The box's three axes against the
/// cone's support, which is the hull of the apex and the base disc and
/// reaches along a unit direction <c>d</c> to
/// <c>apex·d + h·(d·normal) ± r·√(1−(d·normal)²)</c>. The side planes, one
/// per radial direction φ through the apex with normal
/// <c>(u_φ − tanθ·normal)/L</c>: a corner of radius ρ and height z along the
/// axis clears the plane at φ when <c>cos(φ−β) ≥ tanθ·z/ρ</c> for its
/// azimuth β, so the box clears a whole plane when the corners' arcs share a
/// φ — which, when they share any, they share at an arc's end. None of the
/// three families separating means the box meets the cone; a touching tie
/// counts as meeting, as GJK's <c>startsolid</c> answers.
/// </para>
/// </summary>
public static class TFAirBlastCone
{
    public static bool BoxIntersects(Vector boxMins, Vector boxMaxs, Vector apex,
                                     Vector normal, float height, float halfAngleDegrees)
    {
        float k = MathF.Tan(halfAngleDegrees * MathF.PI / 180f);
        float radius = height * k;

        // The caps: the box's two faces in axis order, whichever end is which.
        float atMins = normal.Dot(boxMins - apex);
        float atMaxs = normal.Dot(boxMaxs - apex);
        float lo = MathF.Min(atMins, atMaxs);
        float hi = MathF.Max(atMins, atMaxs);
        if (hi < 0f || lo > height)
            return false;

        // The box's axes against the cone's support.
        if (SupportDisjoint(1f, 0f, 0f) || SupportDisjoint(0f, 1f, 0f) || SupportDisjoint(0f, 0f, 1f))
            return false;

        return !SidePlanesSeparate();

        bool SupportDisjoint(float ex, float ey, float ez)
        {
            float alongNormal = ex * normal.X + ey * normal.Y + ez * normal.Z;
            float lateral = radius * MathF.Sqrt(MathF.Max(0f, 1f - alongNormal * alongNormal));
            float atApex = ex * apex.X + ey * apex.Y + ez * apex.Z;
            float atBase = atApex + height * alongNormal;
            float coneLo = MathF.Min(atApex, atBase - lateral);
            float coneHi = MathF.Max(atApex, atBase + lateral);
            float boxLo = ex * boxMins.X + ey * boxMins.Y + ez * boxMins.Z;
            float boxHi = ex * boxMaxs.X + ey * boxMaxs.Y + ez * boxMaxs.Z;
            return boxHi < coneLo || boxLo > coneHi;
        }

        bool SidePlanesSeparate()
        {
            // A basis across the axis, for the corners' azimuths.
            Vector helper = MathF.Abs(normal.X) <= MathF.Abs(normal.Y) && MathF.Abs(normal.X) <= MathF.Abs(normal.Z)
                ? new Vector(1f, 0f, 0f)
                : (MathF.Abs(normal.Y) <= MathF.Abs(normal.Z) ? new Vector(0f, 1f, 0f) : new Vector(0f, 0f, 1f));
            Vector u = normal.Cross(helper).Normalized;
            Vector v = normal.Cross(u);

            Span<float> beta = stackalloc float[8];
            Span<float> clearsBelow = stackalloc float[8];
            Span<float> ends = stackalloc float[16];
            int corners = 0, candidates = 0;

            for (int i = 0; i < 8; i++)
            {
                Vector corner = new(
                    (i & 1) == 0 ? boxMins.X : boxMaxs.X,
                    (i & 2) == 0 ? boxMins.Y : boxMaxs.Y,
                    (i & 4) == 0 ? boxMins.Z : boxMaxs.Z);
                Vector rel = corner - apex;
                float z = normal.Dot(rel);
                Vector radial = rel - normal * z;
                float rho = radial.Length;

                // tanθ·z/ρ: ≤ −1 the corner clears every φ, ≥ 1 none — a
                // corner the side planes can never clear leaves none to
                // separate along. A corner on the axis is ±∞ by its height.
                float t;
                if (rho <= 0f)
                    t = z <= 0f ? -2f : 2f;
                else
                    t = k * z / rho;

                if (t >= 1f)
                    return false;

                beta[corners] = MathF.Atan2(radial.Dot(v), radial.Dot(u));
                clearsBelow[corners] = t;
                corners++;

                if (t > -1f)
                {
                    float half = MathF.Acos(t);
                    ends[candidates++] = beta[corners - 1] - half;
                    ends[candidates++] = beta[corners - 1] + half;
                }
            }

            // Every corner clears every φ: the box is beyond all of them.
            if (candidates == 0)
                return true;

            for (int e = 0; e < candidates; e++)
            {
                float phi = ends[e];
                bool all = true;
                for (int c = 0; c < corners && all; c++)
                    all = MathF.Cos(phi - beta[c]) >= clearsBelow[c];
                if (all)
                    return true;
            }

            return false;
        }
    }
}
