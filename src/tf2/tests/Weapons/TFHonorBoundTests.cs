using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;
using SourceSharp.Tests;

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
        public readonly TFHonorBoundKills Kills;
        public readonly TFHonorBoundHook Hook;
        public readonly IAttributeProvider Katana = Arm(TFSwordHook.HonorBoundAttrib, 1f), Shovel = Arm("mult_dmg", 1f);

        public Rig()
        {
            Honour = new TFHonorBound();
            Kills = new TFHonorBoundKills(Honour, Owners, Records);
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
            Kills.OnPlayerDied(new PlayerDeath(Victim, VictimIndex, OwnerHandle, default, EntityHandle.None));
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

    /// <summary>
    /// For a second after a resupply the blade goes free (<c>CTFPlayer::Regenerate</c>, tf_player.cpp:4116-4118): put away half a
    /// second after a locker, no toll; a second and a half after, the toll.
    /// </summary>
    [Fact]
    public void ForASecondAfterAResupplyTheBladeGoesFree()
    {
        var rig = new Rig();
        rig.Drawn();
        rig.Health = 120;
        rig.Honour.Regenerated(Owner, 20f);
        rig.Hook.Holster(rig.Blade(), Rig.At(20.5f));
        Assert.Equal(0, rig.Engine.CountOf("Damage.Apply"));
        rig.Hook.Holster(rig.Blade(), Rig.At(21.5f));
        Assert.Equal(1, rig.Engine.CountOf("Damage.Apply"));
    }

    /// <summary>A kill scored with the blade in hand by another path than a death (a Dead Ringer's feign, tf_player.cpp:9685) frees it too.</summary>
    [Fact]
    public void AFeignScoredWithTheBladeFreesIt()
    {
        var rig = new Rig();
        rig.Drawn();
        rig.Honour.KillScored(rig.Owners, Owner, TFWeaponTypes.Katana);
        rig.Health = 30;
        Assert.True(rig.Hook.CanHolster(rig.Blade(), Rig.At(12f)));
    }

    /// <summary>
    /// A Dead Ringer's feign under a katana's hit counts as the attacker's kill (stock's <c>OnTakeDamage</c>, tf_player.cpp:9685): the
    /// spy's feign, with the hit's weapon the attacker's katana in hand, frees the attacker's blade.
    /// </summary>
    [Fact]
    public void ADeadRingersFeignCountsAsTheAttackersKill()
    {
        const int attacker = 5;
        var owners = new FakeOwners();
        owners.ByName[attacker] = new() { [TFWeaponTypes.Katana] = Arm(TFSwordHook.HonorBoundAttrib, 1f) };
        owners.Held[attacker] = TFWeaponTypes.Katana;
        var honour = new TFHonorBound();
        var rig = new TF2.Tests.Spy.SpyRig(honour: honour);
        rig.Owners.ByName[attacker] = owners.ByName[attacker];
        rig.Owners.Held[attacker] = TFWeaponTypes.Katana;
        rig.Owners.ByName[TF2.Tests.Spy.SpyRig.Spy.EntryIndex] = new() { [TF2.Server.Player.TFSpyComponent.WatchScript] = Arm("set_weapon_mode", 1f) };
        rig.State.CloakMeter = 100f;
        rig.Clock.Now = 100f;
        rig.Spies.ActivateInvisibilityWatch(TF2.Tests.Spy.SpyRig.Spy.EntryIndex);
        honour.Deployed(attacker, 99f);
        using (rig.Scopes.Push(TFDamageCustom.None, TFWeaponId.Sword, TFWeaponTypes.Katana))
            Assert.True(rig.Spies.FeignDeathHit(TF2.Tests.Spy.SpyRig.Spy.EntryIndex, new EntityHandle(0x0003_0000u | attacker)));
        Assert.Equal(1, honour.KillsSinceDeploy(attacker));
    }

    /// <summary>The resupply tells the blade's grace: <see cref="TFPlayerResupply.Regenerate"/> with the toll's service given puts the first allowed attack a second on.</summary>
    [Fact]
    public void TheResupplyStartsTheGrace()
    {
        var rig = new Rig();
        var player = new TF2.Tests.Player.PlayerRig();
        player.As(TFClass.Soldier);
        player.Engine.Returns("Clock.Now", 40f);
        var conditions = new TF2.Server.Player.TFPlayerConditions(player.Carriers, player.Engine, new TF2.Tests.Rules.ListHooks<TF2.Server.Player.ITFConditionHook>(), player.Engine);
        var resupply = new TF2.Server.Player.TFPlayerResupply(player.Carriers, player.Classes, player.Engine, player.Engine, conditions, player.Loadout, player.Engine,
                                                              player.Items, new AttributeHooks(),
                                                              scripts: new TFWeaponScripts(player.Log, WeaponFixtures.ShippedWithClasses()), catalog: player.Catalog,
                                                              arsenal: new Arsenal(player.Log, player.Engine, player.Engine, player.Engine, player.Engine, player.Engine,
                                                                                   player.Engine, player.Engine, player.Engine,
                                                                                   new ScriptedEntityRegistry(TestEngines.Server()), player.Engine, new DamageHitGroups()),
                                                              hpMin: DeclaredConVars.Holding<TF2.Server.TFMaxHealthDrainHpMinConVar>(null),
                                                              deployCost: DeclaredConVars.Holding<TF2.Server.TFMaxHealthDrainDeployCostConVar>(null),
                                                              clock: player.Engine, equipHooks: new TF2.Tests.Rules.ListHooks<TF2.Server.Player.ITFWeaponEquipHook>(),
                                                              honour: rig.Honour);
        int index = TF2.Tests.Player.PlayerRig.Index;
        rig.Honour.Deployed(index, 10.5f);
        Assert.True(rig.Honour.Owes(index, 40.5f));
        resupply.Regenerate(TF2.Tests.Player.PlayerRig.Player);
        Assert.False(rig.Honour.Owes(index, 40.5f));
        Assert.True(rig.Honour.Owes(index, 41.5f));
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
