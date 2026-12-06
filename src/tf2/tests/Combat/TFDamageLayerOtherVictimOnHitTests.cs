using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;
using SourceSharp.Tests;

using TF2.Server.Combat;
using TF2.Shared;
using TF2.Shared.Combat;
using TF2.Shared.Conditions;
using TF2.Shared.Econ;
using TF2.Shared.Player;

using Xunit;

namespace TF2.Tests.Combat;

/// <summary>A victim that is not a player, runs the damage rules and is a boss (stock's
/// <c>CHalloweenBaseBoss</c> test in the on-hit walk).</summary>
internal sealed class BossVictim : ScriptedEntity, ITFBossVictim
{
    public override bool RunsDamageRules => true;

    public bool IsBoss { get; set; } = true;
}

/// <summary>
/// The attacker's on-hit arms over a victim that is not a player and runs the damage rules:
/// stock's <c>CTFBaseBoss::OnTakeDamage</c> tail (rage, then the hitting weapon's
/// <c>ApplyOnHitAttributes</c>; <c>tf_base_boss.cpp:445-470</c>) and its
/// <c>OnTakeDamage_Alive</c> (<c>npc_hurt</c>, <c>OnDealtDamage</c>, the boss damage stat;
/// :473-579). A plain such victim is stock's tank: the walk stops after the ammo refund. A
/// boss (<see cref="ITFBossVictim"/>) pays the rest of the walk. What stock asks of a player
/// victim stays off for both. Each fact's control is the same rig's player victim or the
/// other kind of entity.
/// </summary>
public sealed class TFDamageLayerOtherVictimOnHitTests
{
    private static readonly EntityHandle Tank = new(0x0001_0040u);
    private static readonly EntityHandle Boss = new(0x0001_0041u);

    private const DamageType Ranged = DamageType.Bullet | TFDamageBits.UseDistanceMod;

    private static CombatRig Rig(TFClass attackerClass = TFClass.Soldier, string weapon = "tf_weapon_pistol")
    {
        var rig = new CombatRig { AttackerWeapon = weapon };
        rig.AttackerState.PlayerClass = (int)attackerClass;
        rig.Entities.Placed[Tank] = new OtherVictim { Handle = Tank };
        rig.Entities.Placed[Boss] = new BossVictim { Handle = Boss };
        rig.Resupply.MaxHealthAnswer = 200;
        rig.Engine.Ignores("Players.GiveAmmo");
        rig.Engine.Returns("GameEvents.EventCreate", IntPtr.Zero)    // a fact that reads an event stubs a handle
                  .Returns("GameEvents.EventFire", true);
        return rig;
    }

    private int _nextDef = 9500;

    /// <summary>An item carrying every attribute named, as the loadout hands it out.</summary>
    private AttributeContainer Item(params (string Hook, float Value)[] attrs)
    {
        var container = new AttributeContainer(null, AttributeProviderType.Generic);
        foreach (var (hook, value) in attrs)
        {
            int def = _nextDef++;
            container.Set(AttributeValue.OfFloat(
                new AttributeDefinition(def, "attr " + def, hook, AttributeDescriptionFormat.Additive,
                                        AttributeEffectType.Neutral, false, false,
                                        AttributeValueType.Default, MergedKeys.Block("x")), value));
        }

        return container;
    }

    private void Arm(CombatRig rig, params (string Hook, float Value)[] attrs)
        => rig.Owners.Items[CombatRig.Attacker.EntryIndex] = Item(attrs);

    //-------------------------------------------------------------------------
    // The on-hit health (tf_weaponbase.cpp:5142-5257).
    //-------------------------------------------------------------------------

    /// <summary>A boss's hit heals the item's <c>add_onhit_addhealth</c> and fires
    /// <c>player_healonhit</c>, as a player victim's does.</summary>
    [Fact]
    public void An_onhit_heal_item_heals_its_owner_off_a_boss()
    {
        var rig = Rig();
        rig.Engine.Returns("GameEvents.EventCreate", new IntPtr(7));
        Arm(rig, ("add_onhit_addhealth", 20f));

        Assert.Equal(20f, rig.Hit(20f, Ranged, victim: Boss), 4);

        Assert.Equal("take 4 20 False", Assert.Single(rig.Resupply.Takes));
        Assert.Contains("player_healonhit", Created(rig));
    }

    /// <summary>The shipped Blutsauger (item 36, <c>add_onhit_addhealth</c> 3) on a medic's
    /// syringe: a boss heals him three a hit. (The Black Box's heal is not this walk's: it is
    /// <c>add_health_on_radius_damage</c>, which stock pays only for enemy players a blast
    /// reached, tf_gamerules.cpp:5652-5655.)</summary>
    [NotOnCiFact("reads the shipped TF2 schema: the Steam install under bin/<config>/content, which a runner has not")]
    public void The_shipped_blutsauger_heals_a_medic_off_a_boss()
    {
        string path = RepoLayout.Repo("bin", RepoLayout.Config, "content", "tf", "scripts", "items", "items_game.txt");
        Assert.True(File.Exists(path), $"{path} is missing: the game's content dir holds the shipped schema");
        var blutsauger = EconTestFiles.Schema(File.ReadAllText(path)).Item(36)
            ?? throw new InvalidOperationException("the shipped schema has no item 36");
        var rig = Rig(TFClass.Medic, "tf_weapon_syringegun_medic");
        rig.Owners.Items[CombatRig.Attacker.EntryIndex] = new AttributeContainer(blutsauger, AttributeProviderType.Weapon);

        rig.Hit(10f, DamageType.Bullet, victim: Tank);
        Assert.Empty(rig.Resupply.Takes);                  // the control: the tank pays no health

        rig.Hit(10f, DamageType.Bullet, victim: Boss);
        Assert.Equal("take 4 3 False", Assert.Single(rig.Resupply.Takes));
    }

    /// <summary>The walk's victim gate (:5090-5095): a victim that is neither a player nor a
    /// boss — the tank, the buildables — gives no health.</summary>
    [Fact]
    public void An_onhit_heal_item_heals_nobody_off_a_tank()
    {
        var rig = Rig();
        rig.Engine.Returns("GameEvents.EventCreate", new IntPtr(7));
        Arm(rig, ("add_onhit_addhealth", 20f));

        rig.Hit(20f, Ranged, victim: Tank);
        Assert.Empty(rig.Resupply.Takes);
        Assert.DoesNotContain("player_healonhit", Created(rig));

        rig.Hit(20f, Ranged, victim: Boss);
        Assert.Single(rig.Resupply.Takes);                 // the control: the boss pays
    }

    /// <summary>The test is asked at each hit: the same entity answering no is the tank.</summary>
    [Fact]
    public void A_boss_victim_that_answers_no_heals_nobody()
    {
        var rig = Rig();
        Arm(rig, ("add_onhit_addhealth", 20f));
        var boss = (BossVictim)rig.Entities.Placed[Boss];

        boss.IsBoss = false;
        rig.Hit(20f, Ranged, victim: Boss);
        Assert.Empty(rig.Resupply.Takes);

        boss.IsBoss = true;
        rig.Hit(20f, Ranged, victim: Boss);
        Assert.Single(rig.Resupply.Takes);                 // the control: the same entity answering yes pays
    }

    /// <summary>The burn's return (:5137-5139): an afterburn tick on a boss heals nothing.</summary>
    [Fact]
    public void A_burn_tick_on_a_boss_heals_nobody()
    {
        var rig = Rig(TFClass.Pyro);
        rig.Owners.Held[CombatRig.Attacker.EntryIndex] = "tf_weapon_flamethrower";
        Arm(rig, ("add_onhit_addhealth", 20f));

        using (rig.Scopes.Push(TFDamageCustom.Burning, TFWeaponId.Flamethrower, "tf_weapon_flamethrower"))
            rig.Hit(8f, TFBurn.TickDamageType, victim: Boss);
        Assert.Empty(rig.Resupply.Takes);

        using (rig.Scopes.Push(TFDamageCustom.None, TFWeaponId.Flamethrower, "tf_weapon_flamethrower"))
            rig.Hit(8f, DamageType.Bullet, victim: Boss);
        Assert.Single(rig.Resupply.Takes);                 // the control: the same scope without the burn pays
    }

    /// <summary>The Concheror's share (:5213-5215): a carrier in the regen buff heals 0.35
    /// of his hit on a boss.</summary>
    [Fact]
    public void The_concherors_buff_heals_a_share_of_a_hit_on_a_boss()
    {
        var rig = Rig();
        rig.AttackerState.SetConditions(TFCondMask.Of(TFCond.Regenondamagebuff));

        rig.Hit(40f, Ranged, victim: Boss);

        Assert.Equal("take 4 14 False", Assert.Single(rig.Resupply.Takes));
    }

    //-------------------------------------------------------------------------
    // The ammo refund (:5059-5079): before the victim gate.
    //-------------------------------------------------------------------------

    /// <summary>The refund asks no victim: a tank's hit pays the item's share into the
    /// weapon's pool.</summary>
    [Fact]
    public void The_ammo_refund_pays_off_a_tank()
    {
        var rig = Rig();
        Arm(rig, ("add_onhit_addammo", 50f));

        rig.Hit(20f, Ranged, victim: Tank);

        var grant = Assert.Single(rig.Engine.AllOf("Players.GiveAmmo"));
        Assert.Equal(CombatRig.Attacker, grant.ArgAs<EntityHandle>(0));
        Assert.Equal(10, grant.ArgAs<int>(1));
    }

    //-------------------------------------------------------------------------
    // The rage (tf_base_boss.cpp:445-459).
    //-------------------------------------------------------------------------

    /// <summary>Buff 1 (:453): a soldier's banner fills from the damage he deals a tank,
    /// over 6, as from a player.</summary>
    [Fact]
    public void A_soldiers_banner_fills_from_a_hit_on_a_tank()
    {
        var rig = Rig();
        Arm(rig, (TFRageMeter.BuffTypeAttribute, 1f));

        rig.Hit(12f, Ranged, victim: Tank);

        Assert.Equal(2f, rig.AttackerState.RageMeter);
    }

    /// <summary>The boss passes the damage unscaled (:453): the <c>rage_giving_scale</c> a player
    /// victim's arm reads off the victim's own items (tf_player.cpp:9714-9715) does not double it.</summary>
    [Fact]
    public void A_hit_on_a_tank_fills_the_banner_without_the_giving_scale()
    {
        // The scale is additive onto the hook's 1: one more is twice the damage.
        var player = Rig();
        Arm(player, (TFRageMeter.BuffTypeAttribute, 1f));
        player.Owners.Managers[CombatRig.Victim.EntryIndex] = Item((TFRageMeter.GivingScaleAttribute, 1f));
        player.Hit(12f, Ranged);

        var tank = Rig();
        Arm(tank, (TFRageMeter.BuffTypeAttribute, 1f), (TFRageMeter.GivingScaleAttribute, 1f));
        tank.Hit(12f, Ranged, victim: Tank);

        Assert.Equal((4f, 2f), (player.AttackerState.RageMeter, tank.AttackerState.RageMeter));
    }

    /// <summary>Stock reads <c>rage_giving_scale</c> in the victim's OnTakeDamage
    /// (tf_player.cpp:9714-9715, CALL_ATTRIB_HOOK_FLOAT on the victim): the scale on the
    /// attacker's hitting item gives nothing.</summary>
    [Fact]
    public void A_giving_scale_on_the_hitting_item_does_not_scale_a_player_victims_rage()
    {
        var rig = Rig();
        Arm(rig, (TFRageMeter.BuffTypeAttribute, 1f), (TFRageMeter.GivingScaleAttribute, 1f));

        rig.Hit(12f, Ranged);

        Assert.Equal(2f, rig.AttackerState.RageMeter);
    }

    /// <summary>The burn arm takes the same victim's scale (:9734): a pyro's rage from a burn
    /// on a player wearing one more scale fills twice.</summary>
    [Fact]
    public void A_player_victims_giving_scale_doubles_a_pyros_burn_rage()
    {
        var rig = Rig(TFClass.Pyro);
        rig.Owners.Held[CombatRig.Attacker.EntryIndex] = "tf_weapon_flamethrower";
        Arm(rig, (TFRageMeter.BuffTypeAttribute, TFRageMeter.PyroRageBuffType));
        rig.Owners.Managers[CombatRig.Victim.EntryIndex] = Item((TFRageMeter.GivingScaleAttribute, 1f));

        using (rig.Scopes.Push(TFDamageCustom.Burning, TFWeaponId.Flamethrower, "tf_weapon_flamethrower"))
            rig.Hit(3f, TFBurn.TickDamageType);
        Assert.Equal(2f, rig.AttackerState.RageMeter, 4);
    }

    /// <summary>Buff 5 (:456-459): a pyro's rage fills from a burn on a tank over 30, where
    /// a player victim's burn fills it over 3.</summary>
    [Fact]
    public void A_pyros_rage_fills_from_a_burn_on_a_tank_over_thirty()
    {
        var rig = Rig(TFClass.Pyro);
        rig.Owners.Held[CombatRig.Attacker.EntryIndex] = "tf_weapon_flamethrower";
        Arm(rig, (TFRageMeter.BuffTypeAttribute, TFRageMeter.PyroRageBuffType));

        using (rig.Scopes.Push(TFDamageCustom.Burning, TFWeaponId.Flamethrower, "tf_weapon_flamethrower"))
            rig.Hit(30f, TFBurn.TickDamageType, victim: Tank);
        Assert.Equal(1f, rig.AttackerState.RageMeter, 4);

        using (rig.Scopes.Push(TFDamageCustom.Burning, TFWeaponId.Flamethrower, "tf_weapon_flamethrower"))
            rig.Hit(30f, TFBurn.TickDamageType);
        Assert.Equal(11f, rig.AttackerState.RageMeter, 4);  // the player victim's ten on top
    }

    //-------------------------------------------------------------------------
    // The meters past the gate.
    //-------------------------------------------------------------------------

    /// <summary>The Ubersaw (:5259-5281): a medic's hit on a boss fills his medigun.</summary>
    [Fact]
    public void An_ubersaw_hit_on_a_boss_fills_the_medics_meter()
    {
        var rig = Rig(TFClass.Medic);
        Arm(rig, ("add_onhit_ubercharge", 0.25f));

        rig.Hit(20f, TFDamageBits.Melee | DamageType.Club, victim: Boss);

        Assert.Equal(0.25f, rig.Mediguns.ChargeLevel(CombatRig.Attacker.EntryIndex), 4);
    }

    /// <summary>The Baby Face's boost (:5299-5308): a scout's hit on a boss pays his hype.</summary>
    [Fact]
    public void A_baby_faces_hit_on_a_boss_pays_the_boost()
    {
        var rig = Rig(TFClass.Scout, "tf_weapon_pep_brawler_blaster");
        Arm(rig, (TFHype.BoostAttribute, 1f));

        rig.Hit(20f, Ranged, victim: Boss);

        Assert.Equal(20f / TFHype.PepMod, rig.AttackerState.HypeMeter, 4);
    }

    /// <summary>The Persuader (:5152-5162): a hit on a boss refills the demoman's charge.</summary>
    [Fact]
    public void A_charge_on_hit_item_refills_the_charge_off_a_boss()
    {
        var rig = Rig(TFClass.Demoman);
        rig.AttackerState.ChargeMeter = 50f;
        Arm(rig, ("charge_meter_on_hit", 0.2f));

        rig.Hit(20f, TFDamageBits.Melee | DamageType.Club, victim: Boss);

        Assert.Equal(70f, rig.AttackerState.ChargeMeter, 4);
    }

    /// <summary>Speed on hit (:5164-5170): a hit on a boss puts the attacker on the boost.</summary>
    [Fact]
    public void A_speed_on_hit_item_boosts_its_owner_off_a_boss()
    {
        var rig = Rig();
        Arm(rig, ("speed_boost_on_hit", 3f));

        rig.Hit(20f, Ranged, victim: Boss);

        Assert.True(rig.Conditions.InCond(CombatRig.Attacker, TFCond.SpeedBoost));
    }

    /// <summary>The gate (:5090-5095) holds the meters too: the Ubersaw, the Baby Face's
    /// boost and the Persuader take nothing from a tank.</summary>
    [Fact]
    public void A_tank_fills_none_of_the_meters_past_the_gate()
    {
        var medic = Rig(TFClass.Medic);
        Arm(medic, ("add_onhit_ubercharge", 0.25f));
        medic.Hit(20f, TFDamageBits.Melee | DamageType.Club, victim: Tank);

        var scout = Rig(TFClass.Scout, "tf_weapon_pep_brawler_blaster");
        Arm(scout, (TFHype.BoostAttribute, 1f));
        scout.Hit(20f, Ranged, victim: Tank);

        var demo = Rig(TFClass.Demoman);
        demo.AttackerState.ChargeMeter = 50f;
        Arm(demo, ("charge_meter_on_hit", 0.2f));
        demo.Hit(20f, TFDamageBits.Melee | DamageType.Club, victim: Tank);

        Assert.Equal((0f, 0f, 50f),
                     (medic.Mediguns.ChargeLevel(CombatRig.Attacker.EntryIndex), scout.AttackerState.HypeMeter,
                      demo.AttackerState.ChargeMeter));
    }

    /// <summary>The spy's cloak on hit (tf_gamerules.cpp:6802-6813) is the modify rules'
    /// arm that asks no victim: a tank's hit fills the meter.</summary>
    [Fact]
    public void A_spys_cloak_on_hit_fills_off_a_tank()
    {
        var rig = Rig(TFClass.Spy, "tf_weapon_revolver");
        rig.AttackerState.CloakMeter = 10f;
        Arm(rig, ("add_cloak_on_hit", 15f));

        rig.Hit(20f, Ranged, victim: Tank);

        Assert.Equal(25f, rig.AttackerState.CloakMeter, 4);
    }

    //-------------------------------------------------------------------------
    // What stock asks of a player victim stays off.
    //-------------------------------------------------------------------------

    /// <summary>The kill heal is <c>Event_KilledOther</c>'s player victim's alone
    /// (tf_player.cpp:11030, :11395): a boss's death heals nobody.</summary>
    [Fact]
    public void A_kill_heal_item_heals_nobody_off_a_boss_kill()
    {
        var rig = Rig();
        Arm(rig, ("heal_on_kill", 25f));
        rig.Engine.Returns("Entities.GetHealth", 50);

        rig.Hit(60f, Ranged, victim: Boss);
        Assert.Empty(rig.Resupply.Takes);

        rig.Hit(60f, Ranged);
        Assert.Single(rig.Resupply.Takes);                 // the control: a player's kill pays
    }

    /// <summary>The Soda Popper's hype is the alive rules' <c>pVictim</c> block
    /// (tf_gamerules.cpp:7526-7532): a boss's hit pays none.</summary>
    [Fact]
    public void A_soda_poppers_hit_on_a_boss_pays_no_hype()
    {
        var rig = Rig(TFClass.Scout, "tf_weapon_soda_popper");
        Arm(rig, (TFHype.GainAttribute, 1f));

        rig.Hit(100f, Ranged, victim: Boss);
        Assert.Equal(0f, rig.AttackerState.HypeMeter);

        rig.Hit(100f, Ranged);
        Assert.True(rig.AttackerState.HypeMeter > 0f, "the control: a player's hit pays the hype");
    }

    //-------------------------------------------------------------------------
    // OnTakeDamage_Alive (tf_base_boss.cpp:473-579).
    //-------------------------------------------------------------------------

    /// <summary>The <c>npc_hurt</c> event (:492-524): the victim's edict, its health before
    /// the hit, the damage, the crit, the attacker's user id and held weapon's id.</summary>
    [Fact]
    public void A_hit_on_a_tank_fires_npc_hurt()
    {
        var rig = Rig();
        rig.Engine.Returns("GameEvents.EventCreate", new IntPtr(9));
        rig.Engine.Returns("Entities.GetHealth", 300);

        rig.Hit(20f, Ranged, critical: true, victim: Tank);

        Assert.Equal(["npc_hurt"], Created(rig));
        Assert.Equal(Tank.EntryIndex, SetInt(rig, "entindex"));
        Assert.Equal(300, SetInt(rig, "health"));
        Assert.Equal(60, SetInt(rig, "damageamount"));
        Assert.True(rig.Engine.Calls.Last(c => c.Member == "GameEvents.EventSetBool" && c.ArgAs<string>(1) == "crit")
                       .ArgAs<bool>(2));
        Assert.Equal(100 + CombatRig.Attacker.EntryIndex, SetInt(rig, "attacker_player"));
        Assert.Equal((int)TFWeaponId.Pistol, SetInt(rig, "weaponid"));
        Assert.Equal(1, rig.Engine.CountOf("GameEvents.EventFire"));
    }

    /// <summary>Event_BossDamage (:576, tf_gamestats.cpp:1262-1275): the hit books to the
    /// attacker's boss damage stat, a player victim's hit does not.</summary>
    [Fact]
    public void A_hit_on_a_tank_books_the_boss_damage_stat()
    {
        var rig = Rig();

        rig.Hit(20f, Ranged);
        int afterPlayer = rig.Stats.Round(CombatRig.Attacker.EntryIndex, TFStat.DamageBoss);
        rig.Hit(20f, Ranged, victim: Tank);
        int afterTank = rig.Stats.Round(CombatRig.Attacker.EntryIndex, TFStat.DamageBoss);

        Assert.Equal((0, 20), (afterPlayer, afterTank));
    }

    private static string[] Created(CombatRig rig)
        => rig.Engine.AllOf("GameEvents.EventCreate").Select(c => c.ArgAs<string>(0)).ToArray();

    private static int SetInt(CombatRig rig, string key)
        => rig.Engine.Calls.Last(c => c.Member == "GameEvents.EventSetInt" && c.ArgAs<string>(1) == key).ArgAs<int>(2);
}
