using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;

using TF2.Server.Combat;
using TF2.Server.Weapons;
using TF2.Shared;
using TF2.Shared.Combat;
using TF2.Shared.Econ;

using Xunit;

namespace TF2.Tests.Weapons;

/// <summary>
/// The honourbound blade's toll (<see cref="TFHonorBound"/>, <see cref="TFHonorBoundHook"/>; stock's
/// <c>CTFWeaponBase::CanHolster</c> and <c>Holster</c>, tf_weaponbase.cpp:1162-1215): drawn and past its quick switch with
/// no kill, the Half-Zatoichi stays in hands of 50 or less and costs 50 to put away; a kill by it frees it.
/// </summary>
public sealed class TFHonorBoundTests
{
    private const int Owner = 3, VictimIndex = 4;
    private static readonly EntityHandle OwnerHandle = new(0x0001_0000u | Owner), Victim = new(0x0002_0000u | VictimIndex);

    private static IAttributeProvider Arm(string name, float value)
    {
        var container = new AttributeContainer(null, AttributeProviderType.Generic);
        container.Set(AttributeValue.OfFloat(
            new AttributeDefinition(515, $"attr {name}", name, AttributeDescriptionFormat.Additive,
                                    AttributeEffectType.Neutral, false, false,
                                    AttributeValueType.Default, MergedKeys.Block("x")), value));
        return container;
    }

    private sealed class Rig
    {
        public readonly RecordingEngine Engine = new();
        public readonly FakeOwners Owners = new();
        public readonly TFDamageRecords Records = new();
        public readonly TFHonorBound Honour;
        public readonly TFHonorBoundHook Hook;
        public readonly IAttributeProvider Katana = Arm(TFSwordHook.HonorBoundAttrib, 1f), Shovel = Arm("mult_dmg", 1f);

        public Rig()
        {
            Honour = new TFHonorBound(Owners, Records);
            Hook = new TFHonorBoundHook(Honour, new AttributeHooks(), Engine, Engine, Engine);
            Engine.Returns("Players.GetHandle", OwnerHandle);
            Owners.ByName[Owner] = new() { [TFWeaponTypes.Katana] = Katana };
            Owners.Held[Owner] = TFWeaponTypes.Katana;
        }

        public int Health { set => Engine.Returns("Entities.GetHealth", value); }

        public TFWeaponHookContext Blade(IAttributeProvider? item = null) => new(default, WeaponFixtures.Parse(TFSwordHook.SwordScript), Owner, Item: item ?? Katana);

        public static WeaponAttackContext At(float now, float nextAttack = 0f)
        {
            var w = new WeaponNetState();
            w.BindLocal();
            w.NextPrimaryAttack = nextAttack;
            return new WeaponAttackContext(default!, w, null!, now, true, null!);
        }

        /// <summary>The katana drawn at 10 s, its first swing at 10.5 s.</summary>
        public void Drawn() => Hook.Deploy(Blade(), At(10f, 10.5f));

        public void KillWithTheKatana()
        {
            Records.Note(VictimIndex, new TFHitRecord(OwnerHandle, 65f, DamageType.Generic, TFCritType.None, TFDamageCustom.None, TFWeaponId.Sword,
                                                      TFWeaponTypes.Katana, 11f), damager: false);
            Honour.OnPlayerDied(new PlayerDeath(Victim, VictimIndex, OwnerHandle, default, EntityHandle.None));
        }
    }

    /// <summary>Past the quick switch with no kill and 50 health, the blade stays; with 51, it may go.</summary>
    [Fact]
    public void WithFiftyHealthAndNoKillTheBladeStays()
    {
        var rig = new Rig();
        rig.Drawn();
        rig.Health = 50;
        Assert.False(rig.Hook.CanHolster(rig.Blade(), Rig.At(12f)));
        rig.Health = 51;
        Assert.True(rig.Hook.CanHolster(rig.Blade(), Rig.At(12f)));
    }

    /// <summary>Put away with no kill, it costs its holder 50, the holder his own attacker.</summary>
    [Fact]
    public void PuttingItAwayWithNoKillCostsFifty()
    {
        var rig = new Rig();
        rig.Drawn();
        rig.Health = 120;
        rig.Hook.Holster(rig.Blade(), Rig.At(12f));
        var call = Assert.Single(rig.Engine.AllOf("Damage.Apply"));
        Assert.Equal((OwnerHandle, OwnerHandle, TFHonorBound.Toll), (call.ArgAs<EntityHandle>(0), call.ArgAs<EntityHandle>(1), call.ArgAs<float>(2)));
    }

    /// <summary>A kill by the blade in hand frees it: no toll, and it may go at any health.</summary>
    [Fact]
    public void AKillFreesTheBlade()
    {
        var rig = new Rig();
        rig.Drawn();
        rig.KillWithTheKatana();
        rig.Health = 30;
        Assert.True(rig.Hook.CanHolster(rig.Blade(), Rig.At(12f)));
        rig.Hook.Holster(rig.Blade(), Rig.At(12f));
        Assert.Equal(0, rig.Engine.CountOf("Damage.Apply"));
    }

    /// <summary>A kill by another weapon than the one in hand (a rocket landing after the switch) does not count.</summary>
    [Fact]
    public void AKillByAnotherWeaponDoesNotCount()
    {
        var rig = new Rig();
        rig.Drawn();
        rig.Owners.Held[Owner] = "tf_weapon_rocketlauncher";
        rig.KillWithTheKatana();
        Assert.Equal(0, rig.Honour.KillsSinceDeploy(Owner));
    }

    /// <summary>Within the quick switch (before its first swing) the blade goes free.</summary>
    [Fact]
    public void AQuickSwitchGoesFree()
    {
        var rig = new Rig();
        rig.Drawn();
        rig.Health = 120;
        rig.Hook.Holster(rig.Blade(), Rig.At(10.2f));
        Assert.Equal(0, rig.Engine.CountOf("Damage.Apply"));
    }

    /// <summary>A weapon that is not honourbound pays nothing (the control).</summary>
    [Fact]
    public void AnUnboundWeaponPaysNothing()
    {
        var rig = new Rig();
        rig.Hook.Deploy(rig.Blade(rig.Shovel), Rig.At(10f, 10.5f));
        rig.Health = 40;
        Assert.True(rig.Hook.CanHolster(rig.Blade(rig.Shovel), Rig.At(12f)));
        rig.Hook.Holster(rig.Blade(rig.Shovel), Rig.At(12f));
        Assert.Equal(0, rig.Engine.CountOf("Damage.Apply"));
    }
}
