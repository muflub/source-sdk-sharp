using SourceSharp.Abi;
using SourceSharp.Shared;

using TF2.Server.Player;
using TF2.Server.Projectiles;
using TF2.Shared;
using TF2.Shared.Conditions;
using TF2.Shared.Econ;
using TF2.Tests.Weapons;

using Xunit;

namespace TF2.Tests.Projectiles;

/// <summary>
/// What an airblast's push of an enemy does besides the push (<c>CTFFlameThrower::DeflectPlayer</c>,
/// tf_weapon_flamethrower.cpp:1660-1662 and 1833-1849): nothing at all to a player immune to pushback; else the Pyro joins
/// the victim's damager history (the credit for a push to his death), a shield charge ends, and an Über's push pays
/// bonus points.
/// </summary>
public class TFAirBlastPushFacts
{
    /// <summary>An enemy (team 3, the blaster 2) inside the cone at (128, 0, 0), the push's way +X.</summary>
    private static FlameRig EnemyInCone()
    {
        var rig = new FlameRig();
        rig.Directory.Instance = null;
        rig.Engine.FillsSphere(FlameRig.Victim);
        rig.Engine.Returns("Entities.IsPlayer", true);
        rig.Engine.Returns("Entities.GetOrigin", new Vector(128f, 0f, 0f));
        rig.Engine.Returns("Entities.GetBounds", (new Vector(-16f, -16f, 0f), new Vector(16f, 16f, 72f)));
        var teams = new Queue<int>([3, 2]);
        rig.Engine.ReturnsEachCall("Players.GetTeam", () => teams.Count > 0 ? teams.Dequeue() : 2);
        var centers = new Queue<Vector>([new Vector(128f, 0f, 64f), new Vector(0f, 0f, 64f)]);
        rig.Engine.ReturnsEachCall("Entities.GetWorldSpaceCenter", () => centers.Count > 0 ? centers.Dequeue() : new Vector(0f, 0f, 64f));
        return rig;
    }

    private static void Blast(FlameRig rig)
        => rig.Effects.AirBlast(new WeaponAttackContext(default!, null!, null!, 1f, true, null!, new WeaponCommand(1, 5, 3)),
                                WeaponFixtures.Parse("tf_weapon_flamethrower"));

    [Fact]
    public void A_pushed_enemy_has_the_pyro_as_his_latest_damager()
    {
        var rig = EnemyInCone();
        float now = ((IGameClock)rig.Engine).Now;
        Assert.Equal(EntityHandle.None, rig.Records.RecentDamager(FlameRig.Victim.EntryIndex, 0, 5f, now));

        Blast(rig);

        Assert.NotNull(rig.Engine.Last("Entities.ApplyVelocityImpulse"));
        Assert.Equal(FlameRig.Player, rig.Records.RecentDamager(FlameRig.Victim.EntryIndex, 0, 5f, now));
    }

    [Fact]
    public void A_quick_fix_uber_is_not_pushed()
    {
        var rig = EnemyInCone();
        rig.Conditions.Grant(FlameRig.Victim, TFCond.Megaheal);

        Blast(rig);

        Assert.Null(rig.Engine.Last("Entities.ApplyVelocityImpulse"));
        Assert.Empty(rig.Conditions.Added);
        Assert.Equal(EntityHandle.None, rig.Records.RecentDamager(FlameRig.Victim.EntryIndex, 0, 5f, ((IGameClock)rig.Engine).Now));
    }

    [Fact]
    public void A_player_immune_to_pushback_is_not_pushed()
    {
        var rig = EnemyInCone();
        rig.Conditions.Grant(FlameRig.Victim, TFCond.ImmuneToPushback);

        Blast(rig);

        Assert.Null(rig.Engine.Last("Entities.ApplyVelocityImpulse"));
    }

    [Fact]
    public void A_spun_up_heavy_whose_kit_grants_immunity_is_not_pushed()
    {
        var rig = EnemyInCone();
        rig.Conditions.Grant(FlameRig.Victim, TFCond.Aiming);
        rig.Owners.Classes[FlameRig.Victim.EntryIndex] = TFClass.HeavyWeapons;
        rig.Owners.Managers[FlameRig.Victim.EntryIndex] = rig.AttributeItem("spunup_push_force_immunity", AttributeDescriptionFormat.Additive, 1f);

        Blast(rig);

        Assert.Null(rig.Engine.Last("Entities.ApplyVelocityImpulse"));
    }

    [Fact]
    public void A_spun_up_heavy_without_the_immunity_is_pushed()
    {
        var rig = EnemyInCone();
        rig.Conditions.Grant(FlameRig.Victim, TFCond.Aiming);
        rig.Owners.Classes[FlameRig.Victim.EntryIndex] = TFClass.HeavyWeapons;

        Blast(rig);

        Assert.NotNull(rig.Engine.Last("Entities.ApplyVelocityImpulse"));
    }

    [Fact]
    public void A_charging_demoman_pushed_ends_his_charge()
    {
        var rig = EnemyInCone();
        // The victim's carrier (index 5), attached as the composite does.
        var carrierHandle = new EntityHandle(0x0004_0021u);
        rig.Engine.Returns("Entities.Create", carrierHandle).Returns("Entities.GetIndex", FlameRig.Victim.EntryIndex);
        var data = new TFPlayerDataEntity(rig.Engine);
        data.State.BindLocal();
        rig.Directory.Holds(carrierHandle, data);
        new TFPlayerCarrier(rig.Engine, rig.Directory, rig.Carriers, rig.Log).Attach(FlameRig.Victim);
        TFConditions charge = rig.Carriers.ConditionsOf(FlameRig.Victim.EntryIndex)!;
        charge.Add(TFCond.ShieldCharge, 1.5f);
        rig.Conditions.Grant(FlameRig.Victim, TFCond.ShieldCharge);
        Assert.Equal(1.5f, charge.Duration(TFCond.ShieldCharge));

        Blast(rig);

        Assert.True(charge.Has(TFCond.ShieldCharge));
        Assert.Equal(0f, charge.Duration(TFCond.ShieldCharge));
    }

    [Fact]
    public void Pushing_an_uber_pays_the_pyro_five_bonus_points()
    {
        var rig = EnemyInCone();
        rig.Conditions.Grant(FlameRig.Victim, TFCond.Invulnerable);

        Blast(rig);

        Assert.Equal(TFFlameEffects.UberPushBonus, rig.Stats.Round(FlameRig.Player.EntryIndex, TFStat.BonusPoints));
    }

    [Fact]
    public void Pushing_a_plain_enemy_pays_no_bonus_points()
    {
        var rig = EnemyInCone();

        Blast(rig);

        Assert.NotNull(rig.Engine.Last("Entities.ApplyVelocityImpulse"));
        Assert.Equal(0, rig.Stats.Round(FlameRig.Player.EntryIndex, TFStat.BonusPoints));
    }
}
