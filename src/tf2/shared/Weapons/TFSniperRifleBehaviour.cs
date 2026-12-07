//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Abi;
using SourceSharp.Shared;

using TF2.Shared.Player;

namespace TF2.Shared;

/// <summary>
/// The sniper's rifle: <c>CTFSniperRifle</c>'s zoom, charge and shot
/// (<c>shared/tf/tf_weapon_sniperrifle.cpp</c>).
///
/// <para>
/// THE SCOPE (<c>HandleZooms</c> :267-327): the secondary toggles it when its
/// timer allows (<c>Zoom</c> :479-490: the primary at least 0.1 s away, the
/// secondary <c>TF_WEAPON_SNIPERRIFLE_ZOOM_TIME</c> 0.3 s). Zooming in needs
/// ammunition and puts the owner in <c>TF_COND_ZOOMED</c> and
/// <c>TF_COND_AIMING</c> (<c>ZoomIn</c> :523-545); zooming out takes both away
/// and drops the charge (<c>ZoomOut</c> :574-603). A shot fired zoomed unzooms
/// 0.5 s later and rezooms 0.9 s after that while ammunition lasts
/// (<c>Fire</c> :784-857, <c>ZoomOutIn</c> :499-518, with <c>cl_autorezoom</c>'s
/// default on). The field of view is the server's effect
/// (<see cref="ITFWeaponEffects.Zoom"/>).
/// </para>
/// <para>
/// THE CHARGE (<c>ItemPostFrame</c> :329-400): zoomed and not waiting to
/// rezoom, once the secondary's timer has passed, the shot charges at
/// <c>TF_WEAPON_SNIPERRIFLE_CHARGE_PER_SEC</c> 50 a second up to
/// <c>TF_WEAPON_SNIPERRIFLE_DAMAGE_MAX</c> 150; the shot's damage is
/// <c>Max(charge, TF_WEAPON_SNIPERRIFLE_DAMAGE_MIN 50)</c> through
/// <c>mult_dmg</c> (<c>GetProjectileDamage</c> :870-905), so 0%, 50% and 100%
/// of a charge are 50, 75 and 150. The charge is kept as the time it began
/// (<see cref="WeaponNetState.BehaviourMeter"/>), not summed per frame, and
/// with the aiming stopped but the zoom still up it decays at
/// <c>TF_WEAPON_SNIPERRIFLE_UNCHARGE_PER_SEC</c> 75 a second (:392-400).
/// Leaving the ground unzooms and drops the charge and the rezoom
/// (<c>m_Shared.IsJumping</c> :360-371, ruled as not <c>FL_ONGROUND</c>).
/// </para>
/// <para>
/// THE CRIT (<c>CanFireCriticalShot</c> :1004-1062): no random crits; only a
/// crit boost (or the headshot the damage rules decide, Stage 2.7) crits.
/// </para>
///
/// <para>
/// Its predicted state: <see cref="WeaponNetState.BehaviourTimeA"/> the
/// unzoom time (under <see cref="ModeDecayClock"/>, the charge decay's last
/// update instead), <see cref="WeaponNetState.BehaviourTimeB"/> the rezoom
/// time (0 = none, stock's -1), <see cref="WeaponNetState.BehaviourMeter"/>
/// the charge's start (0 = none), <see cref="ModeRezoomAfterShot"/> and
/// <see cref="ModeDecayClock"/>.
/// </para>
/// </summary>
public class TFSniperRifleBehaviour(TFWeaponParts parts) : TFWeaponBehaviour(parts)
{
    public const float ChargePerSec = 50f;
    public const float UnchargePerSec = 75f;
    public const float DamageMin = 50f;
    public const float DamageMax = 150f;
    public const float ZoomTime = 0.3f;
    public const float UnzoomDelay = 0.5f;
    public const float RezoomDelay = 0.9f;

    /// <summary>TF_WEAPON_ZOOM_FOV (tf_shareddefs.h:399): the fov a zoom owns.</summary>
    public const int ZoomFov = 20;

    /// <summary>The seconds the fov ramp takes both ways, stock's <c>iZoomTime</c> (tf_weaponbase_gun.cpp:1060, 1082).</summary>
    public const float ZoomFovTime = 0.1f;

    /// <summary>TF_WEAPON_SNIPERRIFLE_NO_CRIT_AFTER_ZOOM_TIME (tf_weapon_sniperrifle.cpp:41): the zoom a headshot needs to be behind it.</summary>
    public const float NoCritAfterZoomTime = 0.2f;

    /// <summary><c>m_bRezoomAfterShot</c>.</summary>
    public const int ModeRezoomAfterShot = 1 << ModeKindShift;

    /// <summary>
    /// <see cref="WeaponNetState.BehaviourTimeA"/> is holding the charge
    /// decay's last update, not an unzoom time (see <see cref="UpdateCharge"/>).
    /// </summary>
    public const int ModeDecayClock = 1 << 9;

    /// <summary>
    /// The charged damage at <paramref name="now"/> (<c>m_flChargedDamage</c>)
    /// grown at <paramref name="ratePerSec"/> a second from the begin
    /// (<c>ItemPostFrame</c>'s accrual, capped as stock caps each frame,
    /// tf_weapon_sniperrifle.cpp:384).
    /// </summary>
    public static float Charge(WeaponNetState weapon, float now, float ratePerSec = ChargePerSec) =>
        weapon.BehaviourMeter > 0f ? Math.Clamp((now - weapon.BehaviourMeter) * ratePerSec, 0f, DamageMax) : 0f;

    /// <summary><c>GetProjectileDamage</c> before <c>mult_dmg</c>: the charge, never under the minimum.</summary>
    public static float DamageAt(float charge) => MathF.Max(charge, DamageMin);

    /// <summary>The least a jarating shot's urine lasts, stock's <c>flMinJarateTime</c> (tf_weapon_sniperrifle.cpp:1234).</summary>
    public const float JarateMinimum = 2f;

    /// <summary>
    /// <c>GetJarateTime</c> over <c>GetJarateTimeInternal</c>
    /// (tf_weapon_sniperrifle.cpp:1215-1223, :1228-1240): no charge begun
    /// (<c>m_flChargedDamage</c>, the meter), no urine; otherwise the charge
    /// remapped <see cref="DamageMin"/>..<see cref="DamageMax"/> to
    /// <see cref="JarateMinimum"/>..<paramref name="maxSeconds"/>, the item's
    /// <c>jarate_duration</c>. The plain charge rate reads the charge, as the
    /// hit-time read must without the shot's attack context; no jarating
    /// rifle carries a charge-rate hook.
    /// </summary>
    public static float Jarate(WeaponNetState weapon, float now, float maxSeconds) =>
        weapon.BehaviourMeter > 0f && maxSeconds > 0f
            ? CritBucket.RemapValClamped(Charge(weapon, now), DamageMin, DamageMax, JarateMinimum, maxSeconds)
            : 0f;

    /// <summary>
    /// The accrual's rate: the stock 50 through the hooks
    /// (<c>ApplyChargeSpeedModifications</c>, tf_weapon_sniperrifle.cpp:377-378,
    /// 643-645), clamped as stock clamps it (:381-382). Without a script the
    /// rifle is stock's own.
    /// </summary>
    private float ChargeRate(in WeaponAttackContext attack) =>
        ScriptOf(attack.Type) is not { } script
            ? ChargePerSec
            : Math.Clamp(Parts.Hooks.ModifyChargeRate(Context(in attack, script), ChargePerSec) + DecapRate(script, attack),
                         0f, 2f * ChargePerSec);

    /// <summary>The head count the decap bonus stops at, stock's <c>MAX_HEAD_BONUS</c> (tf_weapon_sniperrifle.cpp:1737).</summary>
    public const int DecapHeadBonus = 6;

    /// <summary>
    /// <c>CTFSniperRifleDecap::SniperRifleChargeRateMod</c>
    /// (tf_weapon_sniperrifle.cpp:1742-1745): a quarter of the base rate per
    /// banked decapitation past two, the count <c>GetCount</c> reads off the
    /// owner (:1750-1759) capped at <see cref="DecapHeadBonus"/>. Under two
    /// heads the term is negative — the tokenless Bazaar charges slower — and
    /// the accrual's clamp (:381-382) holds the total, as stock's does. The
    /// accrual adds it after the attribute hooks, the order :377-379 keeps.
    /// </summary>
    private float DecapRate(TFWeaponScript script, in WeaponAttackContext attack) =>
        script.Id != TFWeaponId.SniperrifleDecap
            ? 0f
            : 0.25f * (MathF.Min(Parts.Owners.DecapitationsOf(attack.Command.OwnerIndex), DecapHeadBonus) - 2f) * ChargePerSec;

    protected override float ShotBaseDamage(in WeaponAttackContext attack, TFWeaponScript script) =>
        DamageAt(Charge(attack.Weapon, attack.Now, ChargeRate(in attack)));

    /// <summary>
    /// <c>GetProjectileDamage</c>'s tail (tf_weapon_sniperrifle.cpp:896-899):
    /// a fully charged shot's damage through the chain's
    /// <c>sniper_full_charge_damage_bonus</c> arm, after the damage the chain
    /// has already scaled, as stock asks it last.
    /// </summary>
    public override ShotDamage ModifyShot(in WeaponAttackContext attack, ShotDamage shot)
    {
        var result = base.ModifyShot(in attack, shot);

        if (ScriptOf(attack.Type) is not { } script
            || Charge(attack.Weapon, attack.Now, ChargeRate(in attack)) < DamageMax)
            return result;

        var context = Context(in attack, script);
        result = result with { Damage = Parts.Hooks.ModifyFullChargeDamage(context, result.Damage) };

        // GetPenetrateType's arm (tf_weapon_sniperrifle.cpp:758-769): the
        // full charge turns the shot into a TF_DMG_CUSTOM_PENETRATE_ALL_PLAYERS
        // one when the item asks it.
        if (Parts.Hooks.PenetratesPlayersWhenCharged(context))
            result = result with { PenetratePlayers = true };

        return result;
    }

    protected override TFCritOwner KindCritPolicy(in WeaponAttackContext attack, TFCritOwner policy) =>
        policy with { CanFireCriticalShot = policy.CanFireCriticalShot && policy.CritBoosted };

    protected override bool HoldsAiming(in WeaponAttackContext attack) => IsZoomed(in attack);

    protected bool IsZoomed(in WeaponAttackContext attack) =>
        attack.Command.OwnerIndex > 0 && Parts.Owners.ConditionsOf(attack.Command.OwnerIndex) is { } c && c.Has(TFCond.Zoomed);

    private bool IsAiming(in WeaponAttackContext attack) =>
        attack.Command.OwnerIndex > 0 && Parts.Owners.ConditionsOf(attack.Command.OwnerIndex) is { } c && c.Has(TFCond.Aiming);

    /// <summary>The shooter's charge rage buff, stock's <c>TF_COND_SNIPERCHARGE_RAGE_BUFF</c>.</summary>
    private bool HasChargeRageBuff(in WeaponAttackContext attack) =>
        attack.Command.OwnerIndex > 0 && Parts.Owners.ConditionsOf(attack.Command.OwnerIndex) is { } c && c.Has(TFCond.SniperchargeRageBuff);

    /// <summary>The half-second floor between deny clicks (HandleNoScopeFireDeny's <c>m_flNextEmptySoundTime</c>, tf_weapon_sniperrifle.cpp:729).</summary>
    public const float DenyClickInterval = 0.5f;

    /// <summary>
    /// <c>CTFSniperRifle::Fire</c>'s zoomed-only arm (tf_weapon_sniperrifle.cpp:794-800):
    /// with <c>sniper_only_fire_zoomed</c> set (<c>MustBeZoomedToFire</c>
    /// :708-713) an unzoomed attack never fires; <c>HandleNoScopeFireDeny</c>
    /// (:718-731) clicks instead, at most twice a second on a held trigger. The
    /// click rides the machine's deny-click clock as its empty-gun arm does, so
    /// the half second holds on both sides' runs of one held press.
    /// </summary>
    public override bool BeforePrimaryAttack(in WeaponAttackContext attack)
    {
        if (!base.BeforePrimaryAttack(in attack))
            return false;

        if (ScriptOf(attack.Type) is not { } script
            || !Parts.Hooks.OnlyFireZoomed(Context(in attack, script))
            || IsZoomed(in attack))
            return true;

        if (attack.EffectsLive)
            attack.Arms.Sound(attack.Type.EmptySound);
        attack.Weapon.NextPrimaryAttack = attack.Now + DenyClickInterval;
        return false;
    }

    public override void PrimaryAttack(in WeaponAttackContext attack)
    {
        base.PrimaryAttack(in attack);

        var weapon = attack.Weapon;
        ClearDecayClock(weapon);
        if (IsZoomed(in attack))
        {
            if (weapon.Reserve > 0)
            {
                // SetRezoom(true): out in half a second and back in — but a
                // shooter under the charge rage buff skips the whole arm
                // (:815), so the scope stays up between shots.
                if (!HasChargeRageBuff(in attack))
                {
                    weapon.BehaviourTimeA = attack.Now + UnzoomDelay;
                    weapon.BehaviourMode |= ModeRezoomAfterShot;
                }
            }
            else
            {
                // SetRezoom(false): just zoom out in half a second (:832).
                weapon.BehaviourTimeA = attack.Now + UnzoomDelay;
                weapon.BehaviourMode &= ~ModeRezoomAfterShot;
            }
        }
        else
        {
            // The rack's SequenceDuration: none without a viewmodel animation.
            weapon.NextSecondaryAttack = attack.Now;
        }

        weapon.BehaviourMeter = 0f;

        // MaybeDrawRailgunBeam (tf_player_shared.cpp:10103-10130): the fired
        // shot of a tracer item draws the rail beam; the dispatch is the
        // observable, decided once per shot on the live run.
        if (attack.EffectsLive && ScriptOf(attack.Type) is { } script
            && Parts.Hooks.FiresTracer(Context(in attack, script)))
            Parts.Effects.Tracer(in attack, script);
    }

    public override void ItemPostFrame(in WeaponAttackContext attack)
    {
        if (ScriptOf(attack.Type) is { } script)
            RifleFrame(in attack, script);

        base.ItemPostFrame(in attack);
    }

    /// <summary>The rifle's own frame, which the Classic replaces whole.</summary>
    protected virtual void RifleFrame(in WeaponAttackContext attack, TFWeaponScript script)
    {
        HandleZooms(in attack, script);
        UpdateCharge(in attack);
        FocusPress(in attack);
    }

    /// <summary><c>k_RageBuffType_Sniper</c> (tf_player_shared.cpp:13866): the Focus's buff type.</summary>
    public const int FocusBuffType = 6;

    /// <summary>
    /// Sniper Rage, the Heatmaker's Focus (<c>CTFSniperRifle::ItemPostFrame</c>,
    /// tf_weapon_sniperrifle.cpp:420-431): reload held with any rage over 1
    /// lights the held item's <c>set_buff_type</c> through
    /// <c>ActivateRageBuff</c> (tf_player_shared.cpp:13753-13795) — the Focus
    /// skips the full-meter gate (:13756), its pulse count is the meter's share
    /// of the type's ten (:13790, an int scaled by a float), the drain stamp
    /// goes up (:13794) and <c>SetupRageBuffTimer</c> stamps the slot and pulses
    /// at once (:13741-13748). Stock asks it every frame the key is down, the
    /// stamp re-made each time; the drain and the later pulses are the
    /// player's tick's (<c>TFBuffRageTicker</c>).
    /// </summary>
    private void FocusPress(in WeaponAttackContext attack)
    {
        int owner = attack.Command.OwnerIndex;
        if ((attack.Weapon.LastButtons & (int)InputButtons.Reload) == 0 || owner <= 0
            || Parts.PlayerData.Predicted(owner) is not { } state || !(state.RageMeter > 1f))
            return;

        int buffType = _attributes.Int(0, TFRageMeter.BuffTypeAttribute, Parts.Owners.ItemOf(owner, attack.Type.Name));
        if (buffType <= 0)
            return;

        if (state.RageMeter < TFRageMeter.FullMeter && buffType != FocusBuffType)
            return;                                                    // :13756

        int pulses = TFRageMeter.BuffPulses;
        if (buffType == FocusBuffType)
            pulses = (int)(pulses * (state.RageMeter / TFRageMeter.FullMeter));   // :13790
        // Stock asks every frame the key is down and its speech refuses while the
        // player still speaks (SpeakConceptIfAllowed, tf_player.cpp:19882-19886);
        // the speech here keeps no speaking clock, so the cry rides the lighting
        // press alone, the one that finds the meter not yet draining.
        if (attack.EffectsLive && buffType == FocusBuffType && !state.RageDraining)
            Parts.Effects.FocusBattleCry(in attack);                   // :13789

        state.RageDraining = true;                                     // :13794
        state.RageBuffType = buffType;                                 // :13743
        state.RageBuffPulsesLeft = pulses;                             // :13744
        state.RageBuffNextPulseTime = attack.Now + TFBuffItemBehaviour.PulseInterval;   // :13745
        Parts.Effects.DeployBuff(in attack, buffType);                 // :13747
    }

    /// <summary>The zoom is the rifle's own secondary (<c>CTFSniperRifle</c>'s attack2, tf_weapon_sniperrifle.cpp:479-490), not the class skill; <see cref="ItemPostFrame"/>'s zoom arm runs it.</summary>
    public override void SecondaryAttack(in WeaponAttackContext attack) { }

    protected void HandleZooms(in WeaponAttackContext attack, TFWeaponScript script)
    {
        HandleZoomTimers(in attack, script);
        HandleZoomTrigger(in attack, script);
    }

    /// <summary>
    /// The frame's timers: the jump's clear, the shot's unzoom and the rezoom
    /// it arms (<c>CTFSniperRifle::HandleZooms</c>' :286-308, over the
    /// ItemPostFrame jump arm :360-371). The Classic's own HandleZooms
    /// (:1835-1856) runs none of these — its zoomed shot stays up.
    /// </summary>
    /// <summary>
    /// Stock's <c>m_Shared.IsJumping</c> (tf_weapon_sniperrifle.cpp:360, :483), ruled as off the ground and out of the water: stock's
    /// TF movement clears the flag when the feet meet water (tf_gamemovement.cpp:1471), so a swimming Sniper scopes.
    /// </summary>
    private bool Jumping(int owner) => Parts.Owners.OffGround(owner) && !Parts.Owners.InWater(owner);

    protected void HandleZoomTimers(in WeaponAttackContext attack, TFWeaponScript script)
    {
        var weapon = attack.Weapon;
        float now = attack.Now;
        bool offGround = attack.Command.OwnerIndex > 0 && Jumping(attack.Command.OwnerIndex);

        // Left the ground: out, and the charge and the rezoom with it
        // (ItemPostFrame's m_Shared.IsJumping arm, tf_weapon_sniperrifle.cpp:360-371).
        if (offGround)
        {
            if ((weapon.BehaviourMode & ModeDecayClock) != 0)
                weapon.BehaviourTimeA = 0f;
            if (IsZoomed(in attack))
                ZoomOut(in attack, script);
            weapon.BehaviourMeter = 0f;
            weapon.BehaviourMode &= ~(ModeRezoomAfterShot | ModeDecayClock);
            weapon.BehaviourTimeB = 0f;
        }

        bool decaying = (weapon.BehaviourMode & ModeDecayClock) != 0;

        if (!decaying && weapon.BehaviourTimeA > 0f && now > weapon.BehaviourTimeA)
        {
            bool rezoom = (weapon.BehaviourMode & ModeRezoomAfterShot) != 0;
            ZoomOut(in attack, script);
            if (rezoom)
                weapon.BehaviourTimeB = now + RezoomDelay;
        }

        if (weapon.BehaviourTimeB > 0f && now > weapon.BehaviourTimeB)
        {
            weapon.BehaviourTimeB = 0f;
            ZoomIn(in attack, script);
        }
    }

    /// <summary>The held secondary's toggle, the rezoom cancel and the jump refusal (:310-323, :479-490).</summary>
    protected void HandleZoomTrigger(in WeaponAttackContext attack, TFWeaponScript script)
    {
        var weapon = attack.Weapon;
        float now = attack.Now;
        bool decaying = (weapon.BehaviourMode & ModeDecayClock) != 0;

        if ((weapon.LastButtons & (int)InputButtons.Attack2) != 0 && weapon.NextSecondaryAttack <= now)
        {
            if (!decaying && (weapon.BehaviourTimeB > 0f || weapon.BehaviourTimeA > 0f))
            {
                // Rezooming already: cancel it, and no sooner than it would have.
                weapon.NextSecondaryAttack = weapon.BehaviourTimeB + ZoomTime;
                weapon.BehaviourTimeB = 0f;
            }
            else if (IsZoomed(in attack))
            {
                ZoomOut(in attack, script);
                weapon.NextPrimaryAttack = MathF.Max(weapon.NextPrimaryAttack, now + 0.1f);
                weapon.NextSecondaryAttack = now + ZoomTime;
            }
            else if (attack.Command.OwnerIndex <= 0 || !Jumping(attack.Command.OwnerIndex))
            {
                // Zoom refuses a zoom-in while jumping (tf_weapon_sniperrifle.cpp:479-490).
                ZoomIn(in attack, script);
                weapon.NextPrimaryAttack = MathF.Max(weapon.NextPrimaryAttack, now + 0.1f);
                weapon.NextSecondaryAttack = now + ZoomTime;
            }
        }
    }

    private void UpdateCharge(in WeaponAttackContext attack)
    {
        var weapon = attack.Weapon;
        if (weapon.NextSecondaryAttack > attack.Now)
            return;

        if (IsAiming(in attack) && (weapon.BehaviourMode & ModeRezoomAfterShot) == 0)
        {
            ClearDecayClock(weapon);
            if (weapon.BehaviourMeter <= 0f)
                weapon.BehaviourMeter = attack.Now;
        }
        else if (weapon.BehaviourMeter > 0f)
        {
            // Aiming stopped without a zoom-out: the charge runs back down at
            // TF_WEAPON_SNIPERRIFLE_UNCHARGE_PER_SEC 75 (ItemPostFrame :392-400).
            // The charge is kept as the time it began, so the decay moves the
            // begin later — 75/s off the charge is 75/r a second off it (1.5 at
            // the stock 50) — over the frames since the last one, read from the
            // charge as the last frame froze it (a read at now would grow it at
            // the charge rate first). That clock rides BehaviourTimeA under
            // ModeDecayClock, which is only free while no unzoom or rezoom is
            // pending: a pending one only follows a shot, and a shot zeroes
            // the charge.
            if ((weapon.BehaviourMode & ModeDecayClock) != 0)
            {
                float rate = ChargeRate(in attack);
                float charge = Charge(weapon, weapon.BehaviourTimeA, rate)
                             - UnchargePerSec * (attack.Now - weapon.BehaviourTimeA);
                if (charge > 0f)
                {
                    weapon.BehaviourMeter = attack.Now - charge / rate;
                    weapon.BehaviourTimeA = attack.Now;
                }
                else
                {
                    weapon.BehaviourMeter = 0f;
                    weapon.BehaviourMode &= ~ModeDecayClock;
                    weapon.BehaviourTimeA = 0f;
                }
            }
            else if (weapon.BehaviourTimeA == 0f && weapon.BehaviourTimeB == 0f)
            {
                weapon.BehaviourMode |= ModeDecayClock;
                weapon.BehaviourTimeA = attack.Now;
            }
        }
    }

    /// <summary>The decay's clock is not an unzoom time: put <see cref="WeaponNetState.BehaviourTimeA"/> back to none.</summary>
    private static void ClearDecayClock(WeaponNetState weapon)
    {
        if ((weapon.BehaviourMode & ModeDecayClock) != 0)
        {
            weapon.BehaviourMode &= ~ModeDecayClock;
            weapon.BehaviourTimeA = 0f;
        }
    }

    private void ZoomIn(in WeaponAttackContext attack, TFWeaponScript script)
    {
        if (attack.Weapon.Reserve <= 0 || attack.Command.OwnerIndex <= 0
            || Parts.Owners.ConditionsOf(attack.Command.OwnerIndex) is not { } conditions)
            return;

        // The fov write is the state write stock's BaseClass::ZoomIn makes
        // (tf_weaponbase_gun.cpp:1046-1064): a predicted one, on both sides, so
        // it rides the Arms ungated — a replay must re-write it every frame the
        // command replays, like the clocks below (gating it on EffectsLive is
        // what made the acked slot stand against the arrival). Stock calls it
        // before the AddCond: the order holds here.
        attack.Arms.SetFov(ZoomFov, ZoomFovTime);
        ClearDecayClock(attack.Weapon);
        conditions.Add(TFCond.Zoomed);
        conditions.Add(TFCond.Aiming);
        if (attack.EffectsLive)
            Parts.Effects.Zoom(in attack, script, zoomed: true);
    }

    protected void ZoomOut(in WeaponAttackContext attack, TFWeaponScript script)
    {
        var weapon = attack.Weapon;

        // Stock's BaseClass::ZoomOut first, before the condition drops
        // (tf_weaponbase_gun.cpp:1066-1084): the fov back to the player's own,
        // the same ungated predicted write as the zoom-in.
        attack.Arms.SetFov(0, ZoomFovTime);
        if (attack.Command.OwnerIndex > 0 && Parts.Owners.ConditionsOf(attack.Command.OwnerIndex) is { } conditions)
        {
            conditions.Remove(TFCond.Zoomed);
            conditions.Remove(TFCond.Aiming);
        }

        weapon.BehaviourTimeA = 0f;
        weapon.BehaviourTimeB = 0f;
        weapon.BehaviourMode &= ~(ModeRezoomAfterShot | ModeDecayClock);
        weapon.BehaviourMeter = 0f;
        if (attack.EffectsLive)
            Parts.Effects.Zoom(in attack, script, zoomed: false);
    }
}
