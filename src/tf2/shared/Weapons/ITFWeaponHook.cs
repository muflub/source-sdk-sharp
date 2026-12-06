using System.Reflection;

using SourceSharp.Abi;
using SourceSharp.Shared;

using TF2.Shared.Conditions;
using TF2.Shared.Econ;

namespace TF2.Shared;

/// <summary>
/// The weapon a hook is asked about: its row, its script, and when an owner
/// is known (an attack), who holds it, their conditions, the item's
/// attributes and the player's own manager (stock's
/// <c>CTFPlayer::m_AttributeManager</c>, the walk a
/// <c>CALL_ATTRIB_HOOK_FLOAT_ON_OTHER</c> takes). Asked for a clip size or a
/// fire interval the core names no owner, so <see cref="OwnerIndex"/> is 0
/// and the rest null there. Asked at a deploy the context also carries the
/// item of the weapon being put away and how long ago that one came into the
/// hands — the arms of stock's <c>Deploy</c> read it from there.
/// </summary>
public readonly record struct TFWeaponHookContext(
    WeaponType Type,
    TFWeaponScript Script,
    int OwnerIndex = 0,
    TFConditions? Conditions = null,
    IAttributeProvider? Item = null,
    IAttributeProvider? Manager = null,
    IAttributeProvider? PreviousItem = null,
    float SecondsSincePreviousDeploy = 0f);

/// <summary>
/// A link in every TF weapon's chain (plan D10): <see cref="TFWeaponBehaviour"/>
/// asks each hook at the same points the core asks the behaviour, so a mod
/// layered on TF2 (Descent's item effects) changes a TF weapon by adding a hook,
/// never by subclassing one. TF2's own rules are the chain's first members:
/// the item attributes (<see cref="TFAttributeWeaponHook"/>) and the crit
/// boost (<see cref="TFCritBoostHook"/>).
///
/// <para>
/// The ORDER is the hook's assembly layer, then its <see cref="IOrderedHook.HookOrder"/>
/// (<see cref="TFWeaponHookChain"/>): TF2's hooks run before a mod's built on it
/// whatever their numbers. A link is handed the value so far and returns the
/// next; every default is "unchanged". Hooks run on the server and on every
/// client replay of the command, so they decide from their inputs alone.
/// </para>
/// </summary>
public interface ITFWeaponHook : IOrderedHook
{
    /// <summary>The full clip (<c>GetMaxClip1</c>'s <c>mult_clipsize</c>).</summary>
    int ModifyClip(in TFWeaponHookContext weapon, int clip) => clip;

    /// <summary>
    /// The rounds one pool shot burns (<c>GetAmmoPerShot</c>'s
    /// <c>mod_ammo_per_shot</c>, <c>tf_weaponbase_gun.cpp:464-467</c>), asked
    /// with the script's count.
    /// </summary>
    int PrimaryAmmoPerShot(in TFWeaponHookContext weapon, int perShot) => perShot;

    /// <summary>
    /// The pool the primary draws on, where the script's is not the answer
    /// (<c>mod_use_metal_ammo_type</c>, <c>basecombatweapon_shared.cpp:269-276</c>).
    /// Null for the script's own.
    /// </summary>
    string? PrimaryAmmoPool(in TFWeaponHookContext weapon) => null;

    /// <summary>The seconds between shots (<c>ApplyFireDelay</c>'s <c>mult_postfiredelay</c>).</summary>
    float ModifyInterval(in TFWeaponHookContext weapon, float interval) => interval;

    /// <summary>
    /// The pellets one shot throws (<c>mult_bullets_per_shot</c>,
    /// <c>CALL_ATTRIB_HOOK_FLOAT_ON_OTHER</c> over <c>nBulletsPerShot</c>,
    /// <c>tf_fx_shared.cpp:305</c>), asked with the row's floored count before
    /// the volley's multiplication.
    /// </summary>
    int ModifyPellets(in TFWeaponHookContext weapon, int pellets) => pellets;

    /// <summary>
    /// The rounds one airblast needs and spends (<c>mult_airblast_cost</c>,
    /// <c>CTFFlameThrower::SecondaryAttack</c>, tf_weapon_flamethrower.cpp:1192-1194):
    /// stock's <c>CALL_ATTRIB_HOOK_FLOAT</c> over the burst ammo through the
    /// item's scale, the product truncated into the int. The one number is both what the blast
    /// checks against the reserve and what it spends.
    /// </summary>
    int ModifyAirBlastCost(in TFWeaponHookContext weapon, int ammo) => ammo;

    /// <summary>
    /// The shot cone through the item's multiplier (<c>mult_spread_scale</c>,
    /// <c>CTFWeaponBaseGun::GetWeaponSpread</c>'s first arm,
    /// <c>tf_weaponbase_gun.cpp:844-847</c>): asked with the cone's sine as the
    /// script dressed it, so a percentage item scales the cone whole before the
    /// pellets sample it.
    /// </summary>
    float ModifySpread(in TFWeaponHookContext weapon, float spread) => spread;

    /// <summary>
    /// The reduced-health cone of <c>GetWeaponSpread</c>
    /// (<c>panic_attack_negative</c>, <c>tf_weaponbase_gun.cpp:866-872</c>):
    /// asked after <see cref="ModifySpread"/>, with the cone sine so far. The
    /// held item's value scales the sine by the owner's health fraction
    /// between 20 and 90 percent — hurt fires tighter, near-full keeps the
    /// cone as it stands (<c>RemapValClamped</c>, so a fraction outside the
    /// band clamps to its ends).
    /// </summary>
    float ModifyPanicAttack(in TFWeaponHookContext weapon, float spread) => spread;

    /// <summary>
    /// The consecutive-shot gate of <c>GetWeaponSpread</c>
    /// (<c>mult_spread_scales_consecutive</c>, <c>tf_weaponbase_gun.cpp:874-882</c>):
    /// stock asks it over a zero scaler, so a hook answers the attribute's walk
    /// and the cone widens by the shot streak only on a non-zero.
    /// </summary>
    float ModifyConsecutiveSpread(in TFWeaponHookContext weapon, float scaler) => scaler;

    /// <summary>
    /// The weapon's own word on the fixed pellet table
    /// (<c>fixed_shot_pattern</c>, <c>tf_fx_shared.cpp:425-431</c>): true turns
    /// the table on where the convar and the match group stand quiet.
    /// </summary>
    bool FixedShotPattern(in TFWeaponHookContext weapon) => false;

    /// <summary>
    /// The seconds a reload takes — <c>CTFWeaponBase::SetReloadTimer</c>'s
    /// scaled duration (<c>tf_weaponbase.cpp:2266-2331</c>): the script's or
    /// the animation's time as it would stand, which the hooks multiply. The
    /// reload's clock is predicted state, so the arms read from the context
    /// alone.
    /// </summary>
    float ModifyReloadTime(in TFWeaponHookContext weapon, float duration) => duration;

    /// <summary>
    /// The seconds a switch leaves on the clocks (<c>CTFWeaponBase::Deploy</c>'s
    /// multiplier, <c>tf_weaponbase.cpp:1255-</c>): the row's deploy seconds as
    /// asked, scaled by the incoming item's <c>mult_single_wep_deploy_time</c>
    /// and — once <see cref="TFWeaponHookContext.SecondsSincePreviousDeploy"/>
    /// passes the asked seconds — the outgoing item's
    /// <c>mult_switch_from_wep_deploy_time</c>.
    /// </summary>
    float ModifyDeployTime(in TFWeaponHookContext weapon, float seconds) => seconds;

    /// <summary>A shot's damage before a crit (<c>GetProjectileDamage</c>'s <c>mult_dmg</c>).</summary>
    float ModifyDamage(in TFWeaponHookContext weapon, float damage) => damage;

    /// <summary>
    /// A fully charged sniper shot's damage (<c>sniper_full_charge_damage_bonus</c>,
    /// <c>CTFSniperRifle::GetProjectileDamage</c>, tf_weapon_sniperrifle.cpp:896-899),
    /// asked after the chain's <see cref="ModifyDamage"/> as stock asks it last.
    /// </summary>
    float ModifyFullChargeDamage(in TFWeaponHookContext weapon, float damage) => damage;

    /// <summary>Asked before a primary attack spends anything; false vetoes it.</summary>
    bool BeforeFire(in TFWeaponHookContext weapon, in WeaponAttackContext attack) => true;

    /// <summary>
    /// Whether the weapon may come into the hands — the behaviour's
    /// <c>CanDeploy</c> through the chain: stock's per-class
    /// <c>CanDeploy</c> overrides (<c>CTFKnife::CanDeploy</c>,
    /// tf_weapon_knife.cpp:521-531) asked where the base class asks its own.
    /// Asked of a holstered candidate by the switch; any false vetoes.
    /// </summary>
    bool CanDeploy(in TFWeaponHookContext weapon, in WeaponAttackContext attack) => true;

    /// <summary>
    /// Whether the weapon in the hands may leave them — the behaviour's <c>CanHolster</c> through the chain:
    /// <c>CTFWeaponBase::CanHolster</c>'s own arms (the honourbound blade's, tf_weaponbase.cpp:1162-1181). Any false vetoes.
    /// </summary>
    bool CanHolster(in TFWeaponHookContext weapon, in WeaponAttackContext attack) => true;

    /// <summary>Told as the weapon leaves the hands (<c>CTFWeaponBase::Holster</c>, tf_weaponbase.cpp:1195-1215).</summary>
    void Holster(in TFWeaponHookContext weapon, in WeaponAttackContext attack) { }

    /// <summary>Told as the weapon comes into the hands, over the deploy's timers (<c>CTFWeaponBase::Deploy</c>, tf_weaponbase.cpp:1317-1325).</summary>
    void Deploy(in TFWeaponHookContext weapon, in WeaponAttackContext attack) { }

    /// <summary>Told after a primary attack has fired.</summary>
    void AfterFire(in TFWeaponHookContext weapon, in WeaponAttackContext attack) { }

    /// <summary>The owner's side of the crit roll: whether it may crit, a boost, the chance's scale.</summary>
    TFCritOwner CritPolicy(in TFWeaponHookContext weapon, TFCritOwner policy) => policy;

    /// <summary>
    /// A kind's own crit, decided whole: <c>CTFWeaponBase::CalcIsAttackCritical</c>'s
    /// virtual helpers that a kind overrides — <c>CTFKnife</c>'s answer
    /// <c>IsBackstab()</c> (<c>tf_weapon_knife.cpp:487-500</c>) — so the melee
    /// helper never runs: no draw, no bucket paid, no check counted. The first
    /// hook that answers wins; null rolls as usual.
    /// </summary>
    TFCritResult? CritAnswer(in TFWeaponHookContext weapon) => null;

    /// <summary>
    /// The sniper charge's rate (<c>mult_sniper_charge_per_sec</c>,
    /// <c>CTFSniperRifle::ApplyChargeSpeedModifications</c>,
    /// tf_weapon_sniperrifle.cpp:643-645), asked before the accrual clamps it
    /// to twice the stock (:381-382).
    /// </summary>
    float ModifyChargeRate(in TFWeaponHookContext weapon, float rate) => rate;

    /// <summary>
    /// The seconds the carbine's boost buff holds once the alt-fire spends a
    /// full meter (<c>minicrit_boost_when_charged</c>,
    /// <c>CTFChargedSMG::SecondaryAttack</c>, tf_weapon_smg.cpp:164-170), a
    /// plain zero before the hook walks the held item, the short buff not
    /// granted at all (:166).
    /// </summary>
    float MinicritBoostSeconds(in TFWeaponHookContext weapon, float seconds) => seconds;

    /// <summary>
    /// The seconds the minigun's wind-up takes (<c>mult_minigun_spinup_time</c>,
    /// <c>CTFMinigun::SharedAttack</c>'s idle case, tf_weapon_minigun.cpp:259-260).
    /// The damage and spread ramps keep the plain constant, as stock's
    /// <c>GetWindUpDuration() - TF_MINIGUN_SPINUP_TIME</c> does (:1001, :1024).
    /// </summary>
    float ModifySpinUpTime(in TFWeaponHookContext weapon, float seconds) => seconds;

    /// <summary>
    /// The rounds a second the spun minigun drains
    /// (<c>uses_ammo_while_aiming</c>, <c>CTFMinigun::SharedAttack</c>'s tail,
    /// tf_weapon_minigun.cpp:452-453): stock's <c>CALL_ATTRIB_HOOK_INT</c>
    /// over zero, so a percentage-format attribute drains nothing, as stock's
    /// does. The meter accrues over the commands and cuts whole rounds past
    /// one (:456-464).
    /// </summary>
    float AmmoDrainPerSecond(in TFWeaponHookContext weapon, float perSecond) => perSecond;

    /// <summary>
    /// The projectile sweep a fired shot asks
    /// (<c>attack_projectiles</c>, <c>CTFMinigun::SharedAttack</c>'s fired
    /// branch, <c>tf_weapon_minigun.cpp:376-377</c>): stock's
    /// <c>CALL_ATTRIB_HOOK_INT</c> over zero.
    /// </summary>
    int AttackEnemyProjectiles(in TFWeaponHookContext weapon, int count) => count;

    /// <summary>
    /// The ring of fire a spun command asks (<c>ring_of_fire_while_aiming</c>,
    /// <c>CTFMinigun::SharedAttack</c>, <c>tf_weapon_minigun.cpp:440-448</c>):
    /// stock's <c>CALL_ATTRIB_HOOK_INT</c> over zero; the value is the plasma
    /// each ringed enemy takes.
    /// </summary>
    int RingOfFireDamage(in TFWeaponHookContext weapon, int damage) => damage;

    /// <summary>
    /// The melee smack's reach (<c>melee_range_multiplier</c>,
    /// <c>tf_weaponbase_melee.cpp:420</c>), asked with the row's
    /// <see cref="WeaponType.MeleeRange"/>.
    /// </summary>
    float ModifyMeleeRange(in TFWeaponHookContext weapon, float range) => range;

    /// <summary>
    /// The melee swing's hull (<c>melee_bounds_multiplier</c>,
    /// <c>tf_weaponbase_melee.cpp:399</c>), asked with the 18-unit box.
    /// </summary>
    float ModifyMeleeBounds(in TFWeaponHookContext weapon, float bounds) => bounds;

    /// <summary>
    /// Whether the smack's hit asks the crit-from-behind arm
    /// (<c>crit_from_behind</c>, <c>tf_weaponbase_melee.cpp:819-820</c>).
    /// </summary>
    bool CritFromBehind(in TFWeaponHookContext weapon) => false;

    /// <summary>
    /// Whether the smack's blow also reaches the sapper riding a friendly
    /// building (<c>set_dmg_apply_to_sapper</c>, the melee's sapper arm,
    /// <c>tf_weaponbase_melee.cpp:469-494</c>). Stock's
    /// <c>CALL_ATTRIB_HOOK_INT</c> gate over zero.
    /// </summary>
    bool DmgApplyToSapper(in TFWeaponHookContext weapon) => false;

    /// <summary>
    /// Whether a clean miss hurts its own owner (<c>hit_self_on_miss</c>, the
    /// Boston Basher's miss tax, <c>tf_weaponbase_melee.cpp:755-763</c>):
    /// stock's <c>CALL_ATTRIB_HOOK_INT</c> gates on equality with one, so only
    /// the attribute answering exactly one turns the arm on.
    /// </summary>
    bool HitSelfOnMiss(in TFWeaponHookContext weapon) => false;

    /// <summary>
    /// Whether a crit from the item lands with nothing behind it
    /// (<c>crit_does_no_damage</c>, <c>CTFWeaponBaseMelee::GetMeleeDamage</c>,
    /// <c>tf_weaponbase_melee.cpp:989-1002</c>): stock's
    /// <c>CALL_ATTRIB_HOOK_INT</c> over zero; set, a crit hit's damage is the
    /// zero the Holiday Punch's laugh is paid in.
    /// </summary>
    bool CritDoesNoDamage(in TFWeaponHookContext weapon) => false;

    /// <summary>
    /// Whether the item's crits force the victim to laugh
    /// (<c>crit_forces_victim_to_laugh</c>, the melee's forced-laugh arm,
    /// <c>tf_weaponbase_melee.cpp:884-901</c>): stock's
    /// <c>CALL_ATTRIB_HOOK_INT</c> gate over zero.
    /// </summary>
    bool CritForcesVictimToLaugh(in TFWeaponHookContext weapon) => false;

    /// <summary>
    /// Whether the item tickles same-weaponed enemies into laughing
    /// (<c>tickle_enemies_wielding_same_weapon</c>, the tickle arm,
    /// <c>tf_weaponbase_melee.cpp:903-927</c>): stock's
    /// <c>CALL_ATTRIB_HOOK_INT</c> gate over zero; no crit asks it.
    /// </summary>
    bool TickleEnemiesWieldingSameWeapon(in TFWeaponHookContext weapon) => false;

    /// <summary>
    /// The seconds the held fists' silent mark-for-death rides
    /// (<c>self_mark_for_death</c>, <c>CTFWeaponBaseMelee::ItemPreFrame</c>,
    /// <c>tf_weaponbase_melee.cpp:354-368</c>, and the same ask in
    /// <c>Holster</c> :153-158): stock's <c>CALL_ATTRIB_HOOK_INT</c> starts
    /// from zero, so an item without the attribute marks nobody.
    /// </summary>
    int SelfMarkForDeath(in TFWeaponHookContext weapon, int seconds) => seconds;

    /// <summary>
    /// Whether the load leaves whole (<c>auto_fires_full_clip</c>,
    /// <c>CTFWeaponBase::AutoFiresFullClip</c>, tf_weaponbase.cpp:1871-1876):
    /// such a weapon reloads by its own arm and never the idle top-up.
    /// </summary>
    bool FiresFullClip(in TFWeaponHookContext weapon) => false;

    /// <summary>
    /// Whether the gun may keep loading past a full clip while the trigger is
    /// held (<c>can_overload</c>, <c>CTFWeaponBase::CanOverload</c>,
    /// tf_weaponbase.cpp:1887-1893): its answer gates the shell-by-shell
    /// reload's finish (tf_weaponbase.cpp:2064), an overloading gun holding
    /// the reload open where a plain one finishes on full.
    /// </summary>
    bool CanOverload(in TFWeaponHookContext weapon) => false;

    /// <summary>
    /// Whether the shell-by-shell loader of its own turns its singly-reload
    /// off for this item (<c>set_scattergun_no_reload_single</c>,
    /// <c>CTFScatterGun::Reload</c>, tf_weapon_shotgun.cpp:299-309): stock's
    /// <c>CALL_ATTRIB_HOOK_INT</c> over zero, and the whole clip lands at once
    /// on the whole-clip clock when the answer is the set's <c>== 1</c>.
    /// </summary>
    bool ReloadsWithWholeClip(in TFWeaponHookContext weapon) => false;

    /// <summary>
    /// Whether the rifle refuses its unzoomed shots (<c>sniper_only_fire_zoomed</c>,
    /// <c>CTFSniperRifle::MustBeZoomedToFire</c>, tf_weapon_sniperrifle.cpp:708-713):
    /// set, <c>Fire</c> (:794-800) denies an unzoomed attack with the
    /// rate-limited dry click of <c>HandleNoScopeFireDeny</c> (:718-731).
    /// </summary>
    bool OnlyFireZoomed(in TFWeaponHookContext weapon) => false;

    /// <summary>
    /// Whether the fired shot draws the rail tracer
    /// (<c>sniper_fires_tracer</c> / <c>sniper_fires_tracer_HIDDEN</c>,
    /// <c>CTFPlayer::MaybeDrawRailgunBeam</c>, tf_player_shared.cpp:10103-10115):
    /// set, or with the sniper's charge rage buff on, the shot asks the tracer
    /// effect for its beam.
    /// </summary>
    bool FiresTracer(in TFWeaponHookContext weapon) => false;

    /// <summary>
    /// Whether the fully charged shot pierces every player along its path
    /// (<c>sniper_penetrate_players_when_charged</c>,
    /// <c>CTFSniperRifle::GetPenetrateType</c>, tf_weapon_sniperrifle.cpp:758-769).
    /// Only the attribute: the charged test is the caller's, as stock's
    /// <c>IsFullyCharged</c> gate is the rifle's own.
    /// </summary>
    bool PenetratesPlayersWhenCharged(in TFWeaponHookContext weapon) => false;

    /// <summary>
    /// The rounds one energy shot costs (<c>GetEnergyShotCost</c>,
    /// tf_weapon_raygun.h:52-63): the base's five through the item's
    /// <c>energy_weapon_no_drain</c> — set, the shot costs nothing and the
    /// meter never checks it.
    /// </summary>
    float EnergyShotCost(in TFWeaponHookContext weapon, float cost) => cost;

    /// <summary>
    /// The whole shots the tank holds (<c>Energy_GetMaxEnergy</c>'s count,
    /// <c>tf_weaponbase.cpp:6357-6367</c>) through the item's
    /// <c>mult_clipsize_upgrade</c>, truncated into the count stock casts it
    /// into.
    /// </summary>
    int ModifyEnergyShots(in TFWeaponHookContext weapon, int shots) => shots;

    /// <summary>
    /// Whether the ring pierces to a second body
    /// (<c>energy_weapon_penetration</c>, <c>ShouldPenetrate</c>,
    /// tf_weapon_raygun.cpp:359-370); it decides the ring's hit between the
    /// penetrating twenty and the single-hit sixty.
    /// </summary>
    bool EnergyPenetrates(in TFWeaponHookContext weapon) => false;

    /// <summary>
    /// Whether the meter stands with no second purse
    /// (<c>energy_weapon_no_ammo</c>): set, the recharge tops the shots up
    /// from nothing and the reserve stays out of it.
    /// </summary>
    bool EnergyNoAmmo(in TFWeaponHookContext weapon) => false;
}

/// <summary>
/// The <see cref="ITFWeaponHook"/> chain, ordered by assembly layer and then
/// <see cref="IOrderedHook.HookOrder"/>. The layer is the assembly's name
/// without its side suffix (<c>TF2.Server</c> and <c>TF2.Client</c> are both
/// <c>TF2</c>), so the order is the same on both sides; a raw name would put
/// <c>TF2.Descent.Server</c> before <c>TF2.Server</c> and <c>TF2.Client</c>
/// before <c>TF2.Descent.Client</c>. A hook that throws is reported by name
/// and the value before it stands.
/// </summary>
[SideService(Side.Server)]
[SideService(Side.Client)]
public sealed class TFWeaponHookChain(IHooks<ITFWeaponHook>? hooks = null, ILog? log = null)
{
    private IReadOnlyList<ITFWeaponHook>? _sorted;

    /// <summary>A chain over a fixed list (facts, and composition without a container).</summary>
    public static TFWeaponHookChain Of(params ITFWeaponHook[] hooks) => new(new FixedHooks(hooks));

    /// <summary>The hooks in the order they are asked.</summary>
    public IReadOnlyList<ITFWeaponHook> All => _sorted ??= Sort(hooks?.All ?? []);

    /// <summary>An assembly's layer, the core's rule (<see cref="HookOrder.Layer(Assembly)"/>): its name without the side segments.</summary>
    public static string Layer(Assembly assembly) => HookOrder.Layer(assembly);

    public static IReadOnlyList<ITFWeaponHook> Sort(IEnumerable<ITFWeaponHook> hooks) =>
        hooks.OrderBy(h => Layer(h.GetType().Assembly), StringComparer.Ordinal)
             .ThenBy(h => h.HookOrder)
             .ToArray();

    public int ModifyClip(in TFWeaponHookContext weapon, int clip)
    {
        foreach (var hook in All)
            clip = Guard(hook, nameof(ITFWeaponHook.ModifyClip), clip, weapon, static (h, w, v) => h.ModifyClip(in w, v));
        return clip;
    }

    /// <summary>The first hook naming a pool wins; none leaves the script's own.</summary>
    public string? PrimaryAmmoPool(in TFWeaponHookContext weapon)
    {
        foreach (var hook in All)
        {
            try
            {
                if (hook.PrimaryAmmoPool(in weapon) is { } pool)
                    return pool;
            }
            catch (Exception e)
            {
                Report(hook, nameof(ITFWeaponHook.PrimaryAmmoPool), e);
            }
        }

        return null;
    }

    public int PrimaryAmmoPerShot(in TFWeaponHookContext weapon, int perShot)
    {
        foreach (var hook in All)
            perShot = Guard(hook, nameof(ITFWeaponHook.PrimaryAmmoPerShot), perShot, weapon, static (h, w, v) => h.PrimaryAmmoPerShot(in w, v));
        return perShot;
    }

    public float ModifyInterval(in TFWeaponHookContext weapon, float interval)
    {
        foreach (var hook in All)
            interval = Guard(hook, nameof(ITFWeaponHook.ModifyInterval), interval, weapon, static (h, w, v) => h.ModifyInterval(in w, v));
        return interval;
    }

    public int ModifyPellets(in TFWeaponHookContext weapon, int pellets)
    {
        foreach (var hook in All)
            pellets = Guard(hook, nameof(ITFWeaponHook.ModifyPellets), pellets, weapon, static (h, w, v) => h.ModifyPellets(in w, v));
        return pellets;
    }

    public int ModifyAirBlastCost(in TFWeaponHookContext weapon, int ammo)
    {
        foreach (var hook in All)
            ammo = Guard(hook, nameof(ITFWeaponHook.ModifyAirBlastCost), ammo, weapon, static (h, w, v) => h.ModifyAirBlastCost(in w, v));
        return ammo;
    }

    public float ModifySpread(in TFWeaponHookContext weapon, float spread)
    {
        foreach (var hook in All)
            spread = Guard(hook, nameof(ITFWeaponHook.ModifySpread), spread, weapon, static (h, w, v) => h.ModifySpread(in w, v));
        return spread;
    }

    public float ModifyPanicAttack(in TFWeaponHookContext weapon, float spread)
    {
        foreach (var hook in All)
            spread = Guard(hook, nameof(ITFWeaponHook.ModifyPanicAttack), spread, weapon, static (h, w, v) => h.ModifyPanicAttack(in w, v));
        return spread;
    }

    public float ModifyConsecutiveSpread(in TFWeaponHookContext weapon, float scaler)
    {
        foreach (var hook in All)
            scaler = Guard(hook, nameof(ITFWeaponHook.ModifyConsecutiveSpread), scaler, weapon, static (h, w, v) => h.ModifyConsecutiveSpread(in w, v));
        return scaler;
    }

    public bool FixedShotPattern(in TFWeaponHookContext weapon)
    {
        foreach (var hook in All)
        {
            try
            {
                if (hook.FixedShotPattern(in weapon))
                    return true;
            }
            catch (Exception e)
            {
                Report(hook, nameof(ITFWeaponHook.FixedShotPattern), e);
            }
        }

        return false;
    }

    public float ModifyReloadTime(in TFWeaponHookContext weapon, float duration)
    {
        foreach (var hook in All)
            duration = Guard(hook, nameof(ITFWeaponHook.ModifyReloadTime), duration, weapon, static (h, w, v) => h.ModifyReloadTime(in w, v));
        return duration;
    }

    public float ModifyDeployTime(in TFWeaponHookContext weapon, float seconds)
    {
        foreach (var hook in All)
            seconds = Guard(hook, nameof(ITFWeaponHook.ModifyDeployTime), seconds, weapon, static (h, w, v) => h.ModifyDeployTime(in w, v));
        return seconds;
    }

    public float ModifyDamage(in TFWeaponHookContext weapon, float damage)
    {
        foreach (var hook in All)
            damage = Guard(hook, nameof(ITFWeaponHook.ModifyDamage), damage, weapon, static (h, w, v) => h.ModifyDamage(in w, v));
        return damage;
    }

    public float ModifyFullChargeDamage(in TFWeaponHookContext weapon, float damage)
    {
        foreach (var hook in All)
            damage = Guard(hook, nameof(ITFWeaponHook.ModifyFullChargeDamage), damage, weapon, static (h, w, v) => h.ModifyFullChargeDamage(in w, v));
        return damage;
    }

    public float ModifyChargeRate(in TFWeaponHookContext weapon, float rate)
    {
        foreach (var hook in All)
            rate = Guard(hook, nameof(ITFWeaponHook.ModifyChargeRate), rate, weapon, static (h, w, v) => h.ModifyChargeRate(in w, v));
        return rate;
    }

    public float MinicritBoostSeconds(in TFWeaponHookContext weapon, float seconds)
    {
        foreach (var hook in All)
            seconds = Guard(hook, nameof(ITFWeaponHook.MinicritBoostSeconds), seconds, weapon, static (h, w, v) => h.MinicritBoostSeconds(in w, v));
        return seconds;
    }

    public float ModifySpinUpTime(in TFWeaponHookContext weapon, float seconds)
    {
        foreach (var hook in All)
            seconds = Guard(hook, nameof(ITFWeaponHook.ModifySpinUpTime), seconds, weapon, static (h, w, v) => h.ModifySpinUpTime(in w, v));
        return seconds;
    }

    public float AmmoDrainPerSecond(in TFWeaponHookContext weapon, float perSecond)
    {
        foreach (var hook in All)
            perSecond = Guard(hook, nameof(ITFWeaponHook.AmmoDrainPerSecond), perSecond, weapon, static (h, w, v) => h.AmmoDrainPerSecond(in w, v));
        return perSecond;
    }

    public int AttackEnemyProjectiles(in TFWeaponHookContext weapon, int count)
    {
        foreach (var hook in All)
            count = Guard(hook, nameof(ITFWeaponHook.AttackEnemyProjectiles), count, weapon, static (h, w, v) => h.AttackEnemyProjectiles(in w, v));
        return count;
    }

    public int RingOfFireDamage(in TFWeaponHookContext weapon, int damage)
    {
        foreach (var hook in All)
            damage = Guard(hook, nameof(ITFWeaponHook.RingOfFireDamage), damage, weapon, static (h, w, v) => h.RingOfFireDamage(in w, v));
        return damage;
    }

    public float ModifyMeleeRange(in TFWeaponHookContext weapon, float range)
    {
        foreach (var hook in All)
            range = Guard(hook, nameof(ITFWeaponHook.ModifyMeleeRange), range, weapon, static (h, w, v) => h.ModifyMeleeRange(in w, v));
        return range;
    }

    public float ModifyMeleeBounds(in TFWeaponHookContext weapon, float bounds)
    {
        foreach (var hook in All)
            bounds = Guard(hook, nameof(ITFWeaponHook.ModifyMeleeBounds), bounds, weapon, static (h, w, v) => h.ModifyMeleeBounds(in w, v));
        return bounds;
    }

    /// <summary>Any hook asking for the behind-crit arm turns the question yes.</summary>
    public bool CritFromBehind(in TFWeaponHookContext weapon)
    {
        foreach (var hook in All)
        {
            try
            {
                if (hook.CritFromBehind(in weapon))
                    return true;
            }
            catch (Exception e)
            {
                Report(hook, nameof(ITFWeaponHook.CritFromBehind), e);
            }
        }

        return false;
    }

    /// <summary>Any hook answering the attribute with exactly one turns the miss tax on.</summary>
    public bool HitSelfOnMiss(in TFWeaponHookContext weapon)
    {
        foreach (var hook in All)
        {
            try
            {
                if (hook.HitSelfOnMiss(in weapon))
                    return true;
            }
            catch (Exception e)
            {
                Report(hook, nameof(ITFWeaponHook.HitSelfOnMiss), e);
            }
        }

        return false;
    }

    /// <summary>Any hook bearing the attribute turns the sapper arm on.</summary>
    public bool DmgApplyToSapper(in TFWeaponHookContext weapon)
    {
        foreach (var hook in All)
        {
            try
            {
                if (hook.DmgApplyToSapper(in weapon))
                    return true;
            }
            catch (Exception e)
            {
                Report(hook, nameof(ITFWeaponHook.DmgApplyToSapper), e);
            }
        }

        return false;
    }

    /// <summary>Any hook bearing the attribute zeroes a crit's damage.</summary>
    public bool CritDoesNoDamage(in TFWeaponHookContext weapon)
    {
        foreach (var hook in All)
        {
            try
            {
                if (hook.CritDoesNoDamage(in weapon))
                    return true;
            }
            catch (Exception e)
            {
                Report(hook, nameof(ITFWeaponHook.CritDoesNoDamage), e);
            }
        }

        return false;
    }

    /// <summary>Any hook bearing the attribute turns the forced laugh on.</summary>
    public bool CritForcesVictimToLaugh(in TFWeaponHookContext weapon)
    {
        foreach (var hook in All)
        {
            try
            {
                if (hook.CritForcesVictimToLaugh(in weapon))
                    return true;
            }
            catch (Exception e)
            {
                Report(hook, nameof(ITFWeaponHook.CritForcesVictimToLaugh), e);
            }
        }

        return false;
    }

    /// <summary>Any hook bearing the attribute turns the tickle arm on.</summary>
    public bool TickleEnemiesWieldingSameWeapon(in TFWeaponHookContext weapon)
    {
        foreach (var hook in All)
        {
            try
            {
                if (hook.TickleEnemiesWieldingSameWeapon(in weapon))
                    return true;
            }
            catch (Exception e)
            {
                Report(hook, nameof(ITFWeaponHook.TickleEnemiesWieldingSameWeapon), e);
            }
        }

        return false;
    }

    /// <summary>The seconds ride the hook that carries the mark.</summary>
    public int SelfMarkForDeath(in TFWeaponHookContext weapon, int seconds)
    {
        foreach (var hook in All)
        {
            try
            {
                seconds = hook.SelfMarkForDeath(in weapon, seconds);
            }
            catch (Exception e)
            {
                Report(hook, nameof(ITFWeaponHook.SelfMarkForDeath), e);
            }
        }

        return seconds;
    }

    /// <summary>Any hook loading the weapon whole turns the question yes.</summary>
    public bool FiresFullClip(in TFWeaponHookContext weapon)
    {
        foreach (var hook in All)
        {
            try
            {
                if (hook.FiresFullClip(in weapon))
                    return true;
            }
            catch (Exception e)
            {
                Report(hook, nameof(ITFWeaponHook.FiresFullClip), e);
            }
        }

        return false;
    }

    /// <summary>Any hook overloading its clip turns the question yes.</summary>
    public bool CanOverload(in TFWeaponHookContext weapon)
    {
        foreach (var hook in All)
        {
            try
            {
                if (hook.CanOverload(in weapon))
                    return true;
            }
            catch (Exception e)
            {
                Report(hook, nameof(ITFWeaponHook.CanOverload), e);
            }
        }

        return false;
    }

    /// <summary>Any hook whose item turns the singly-reload off answers whole.</summary>
    public bool ReloadsWithWholeClip(in TFWeaponHookContext weapon)
    {
        foreach (var hook in All)
        {
            try
            {
                if (hook.ReloadsWithWholeClip(in weapon))
                    return true;
            }
            catch (Exception e)
            {
                Report(hook, nameof(ITFWeaponHook.ReloadsWithWholeClip), e);
            }
        }

        return false;
    }

    /// <summary>Any hook whose item asks the zoomed-only arm turns the question yes.</summary>
    public bool OnlyFireZoomed(in TFWeaponHookContext weapon)
    {
        foreach (var hook in All)
        {
            try
            {
                if (hook.OnlyFireZoomed(in weapon))
                    return true;
            }
            catch (Exception e)
            {
                Report(hook, nameof(ITFWeaponHook.OnlyFireZoomed), e);
            }
        }

        return false;
    }

    /// <summary>Any hook whose item or owner asks the rail tracer turns the question yes.</summary>
    public bool FiresTracer(in TFWeaponHookContext weapon)
    {
        foreach (var hook in All)
        {
            try
            {
                if (hook.FiresTracer(in weapon))
                    return true;
            }
            catch (Exception e)
            {
                Report(hook, nameof(ITFWeaponHook.FiresTracer), e);
            }
        }

        return false;
    }

    /// <summary>Any hook whose item pierces the charged shot turns the question yes.</summary>
    public bool PenetratesPlayersWhenCharged(in TFWeaponHookContext weapon)
    {
        foreach (var hook in All)
        {
            try
            {
                if (hook.PenetratesPlayersWhenCharged(in weapon))
                    return true;
            }
            catch (Exception e)
            {
                Report(hook, nameof(ITFWeaponHook.PenetratesPlayersWhenCharged), e);
            }
        }

        return false;
    }

    public TFCritOwner CritPolicy(in TFWeaponHookContext weapon, TFCritOwner policy)
    {
        foreach (var hook in All)
            policy = Guard(hook, nameof(ITFWeaponHook.CritPolicy), policy, weapon, static (h, w, v) => h.CritPolicy(in w, v));
        return policy;
    }

    /// <summary>The first hook that answers a kind's whole crit, else null.</summary>
    public TFCritResult? CritAnswer(in TFWeaponHookContext weapon)
    {
        foreach (var hook in All)
        {
            try
            {
                if (hook.CritAnswer(in weapon) is { } answer)
                    return answer;
            }
            catch (Exception e)
            {
                Report(hook, nameof(ITFWeaponHook.CritAnswer), e);
            }
        }

        return null;
    }

    /// <summary>Every hook is asked (a veto does not stop the others); any false vetoes.</summary>
    public bool BeforeFire(in TFWeaponHookContext weapon, in WeaponAttackContext attack)
    {
        bool fire = true;
        foreach (var hook in All)
        {
            try
            {
                fire &= hook.BeforeFire(in weapon, in attack);
            }
            catch (Exception e)
            {
                Report(hook, nameof(ITFWeaponHook.BeforeFire), e);
            }
        }
        return fire;
    }

    /// <summary>Every hook is asked, as <see cref="BeforeFire"/>; any false vetoes the deploy.</summary>
    public bool CanDeploy(in TFWeaponHookContext weapon, in WeaponAttackContext attack)
    {
        bool deploy = true;
        foreach (var hook in All)
        {
            try
            {
                deploy &= hook.CanDeploy(in weapon, in attack);
            }
            catch (Exception e)
            {
                Report(hook, nameof(ITFWeaponHook.CanDeploy), e);
            }
        }
        return deploy;
    }

    /// <summary>Every hook is asked, as <see cref="CanDeploy"/>; any false keeps the weapon in the hands.</summary>
    public bool CanHolster(in TFWeaponHookContext weapon, in WeaponAttackContext attack)
    {
        bool holster = true;
        foreach (var hook in All)
        {
            try
            {
                holster &= hook.CanHolster(in weapon, in attack);
            }
            catch (Exception e)
            {
                Report(hook, nameof(ITFWeaponHook.CanHolster), e);
            }
        }
        return holster;
    }

    public void Holster(in TFWeaponHookContext weapon, in WeaponAttackContext attack)
    {
        foreach (var hook in All)
        {
            try
            {
                hook.Holster(in weapon, in attack);
            }
            catch (Exception e)
            {
                Report(hook, nameof(ITFWeaponHook.Holster), e);
            }
        }
    }

    public void Deploy(in TFWeaponHookContext weapon, in WeaponAttackContext attack)
    {
        foreach (var hook in All)
        {
            try
            {
                hook.Deploy(in weapon, in attack);
            }
            catch (Exception e)
            {
                Report(hook, nameof(ITFWeaponHook.Deploy), e);
            }
        }
    }

    public void AfterFire(in TFWeaponHookContext weapon, in WeaponAttackContext attack)
    {
        foreach (var hook in All)
        {
            try
            {
                hook.AfterFire(in weapon, in attack);
            }
            catch (Exception e)
            {
                Report(hook, nameof(ITFWeaponHook.AfterFire), e);
            }
        }
    }

    public float EnergyShotCost(in TFWeaponHookContext weapon, float cost)
    {
        foreach (var hook in All)
            cost = Guard(hook, nameof(ITFWeaponHook.EnergyShotCost), cost, weapon, static (h, w, v) => h.EnergyShotCost(in w, v));
        return cost;
    }

    public int ModifyEnergyShots(in TFWeaponHookContext weapon, int shots)
    {
        foreach (var hook in All)
            shots = Guard(hook, nameof(ITFWeaponHook.ModifyEnergyShots), shots, weapon, static (h, w, v) => h.ModifyEnergyShots(in w, v));
        return shots;
    }

    public bool EnergyPenetrates(in TFWeaponHookContext weapon)
    {
        foreach (var hook in All)
        {
            try
            {
                if (hook.EnergyPenetrates(in weapon))
                    return true;
            }
            catch (Exception e)
            {
                Report(hook, nameof(ITFWeaponHook.EnergyPenetrates), e);
            }
        }

        return false;
    }

    public bool EnergyNoAmmo(in TFWeaponHookContext weapon)
    {
        foreach (var hook in All)
        {
            try
            {
                if (hook.EnergyNoAmmo(in weapon))
                    return true;
            }
            catch (Exception e)
            {
                Report(hook, nameof(ITFWeaponHook.EnergyNoAmmo), e);
            }
        }

        return false;
    }

    private T Guard<T>(ITFWeaponHook hook, string what, T value, in TFWeaponHookContext weapon,
                       Func<ITFWeaponHook, TFWeaponHookContext, T, T> call)
    {
        try
        {
            return call(hook, weapon, value);
        }
        catch (Exception e)
        {
            Report(hook, what, e);
            return value;
        }
    }

    private void Report(ITFWeaponHook hook, string what, Exception e) =>
        log?.Warning($"[TF2/Weapons] ITFWeaponHook.{what} on {hook.GetType().FullName} threw: {e.Message}; the value before it stands\n");

    private sealed class FixedHooks(ITFWeaponHook[] hooks) : IHooks<ITFWeaponHook>
    {
        public IReadOnlyList<ITFWeaponHook> All => hooks;

        public void Each(string what, Action<ITFWeaponHook> call)
        {
            foreach (var hook in hooks)
                call(hook);
        }
    }
}

/// <summary>Registers the <see cref="ITFWeaponHook"/> dispatch on each side.</summary>
[SideService(Side.Server)]
[SideService(Side.Client)]
public sealed class TFWeaponHooksRegistrar : ISideServiceRegistrar
{
    public void Register(ISideServiceRegistry registry) => registry.AddHooks<ITFWeaponHook>();
}
