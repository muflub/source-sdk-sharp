using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;
using SourceSharp.Tests;

using TF2.Shared;

using Xunit;

namespace TF2.Tests.Weapons;

/// <summary>
/// The weapon chain's holster arms ride the real switch (the honourbound blade's toll needs them, <c>TFHonorBound</c>): a
/// hook's CanHolster false keeps a melee in the hands, its Holster and Deploy are told of a switch. A heavy's fists and
/// shotgun over the real TF behaviour chain and the core arsenal (as TFMeleeLockFacts' rig).
/// </summary>
public sealed class TFHolsterChainFacts
{
    private static readonly EntityHandle Player = new(0x0001_0000u | TFWeaponWorld.Owner);
    private const string Fists = "tf_weapon_fists", Shotgun = "tf_weapon_shotgun_hwg";

    private sealed class Spy(bool veto) : ITFWeaponHook
    {
        public int HookOrder => 0;

        public List<string> Holstered { get; } = [];

        public List<string> Deployed { get; } = [];

        public bool CanHolster(in TFWeaponHookContext weapon, in WeaponAttackContext attack) => !veto;

        public void Holster(in TFWeaponHookContext weapon, in WeaponAttackContext attack) => Holstered.Add(weapon.Type.Name);

        public void Deploy(in TFWeaponHookContext weapon, in WeaponAttackContext attack) => Deployed.Add(weapon.Type.Name);
    }

    private static (Arsenal Arsenal, Spy Spy) Rig(bool veto)
    {
        var spy = new Spy(veto);
        var weapons = new TFWeaponWorld(spy);
        EntityHandle weapon = new(0x0003_0010u), viewModel = new(0x0003_0011u);
        var created = new Queue<EntityHandle>([weapon, viewModel]);
        var engine = new RecordingEngine()
            .Returns("Entities.IsValid", true)
            .Returns("Entities.GetIndex", TFWeaponWorld.Owner)
            .Returns("Entities.GetClassName", EntityNames.Player)
            .Returns("Entities.GetOrigin", default(Vector))
            .Returns("Entities.GetAngles", default(Vector))
            .Returns("Players.IsAlive", true)
            .Returns("Entities.GetEyeAngles", default(Vector))
            .Returns("EntityRender.LookupSequence", -1)
            .Returns("EntityRender.LookupSequenceByActivity", -1)
            .Returns("Clock.Now", 100f)
            .ReturnsEachCall("Entities.Create", () => created.Dequeue());
        var registry = new ScriptedEntityRegistry(TestEngines.Server());
        registry.RegisterAll(typeof(SsWeapon).Assembly);
        registry.Services = TestServices.Services(out _);
        registry.KeyValue(Player, EntityNames.Player, "targetname", "fixture_heavy");
        registry.Spawn(weapon, EntityNames.SsWeapon);
        registry.Spawn(viewModel, EntityNames.PredictedViewModel);
        weapons.Owners.Classes[TFWeaponWorld.Owner] = TFClass.HeavyWeapons;
        weapons.Owners.Of(TFWeaponWorld.Owner);
        var arsenal = new Arsenal(new RecordingLog(), engine, engine, engine, engine, engine, engine, engine, engine,
                                  registry, engine, new DamageHitGroups(), weapons: weapons.Catalog, ammo: weapons.Ammo, behaviours: weapons.Behaviours);
        Assert.True(arsenal.GiveWeapon(Player, Fists));
        Assert.True(arsenal.GiveWeapon(Player, Shotgun));
        Assert.Contains(arsenal.Switch(Player, Fists), new[] { SwitchOutcome.Switched, SwitchOutcome.AlreadyHeld });
        Assert.Equal(Fists, arsenal.ActiveWeaponName(Player));
        return (arsenal, spy);
    }

    /// <summary>A hook's CanHolster false keeps the fists in the hands; the control without the veto switches.</summary>
    [Fact]
    public void AHooksVetoKeepsTheMeleeInTheHands()
    {
        (Arsenal held, _) = Rig(veto: true);
        Assert.Equal(SwitchOutcome.CannotHolster, held.Switch(Player, Shotgun));
        (Arsenal free, _) = Rig(veto: false);
        Assert.Equal(SwitchOutcome.Switched, free.Switch(Player, Shotgun));
    }

    /// <summary>A switch tells the chain: the fists' Holster, the shotgun's Deploy.</summary>
    [Fact]
    public void ASwitchTellsTheChainItsHolsterAndDeploy()
    {
        (Arsenal arsenal, Spy spy) = Rig(veto: false);
        spy.Holstered.Clear();
        spy.Deployed.Clear();
        Assert.Equal(SwitchOutcome.Switched, arsenal.Switch(Player, Shotgun));
        Assert.Equal([Fists], spy.Holstered);
        Assert.Equal([Shotgun], spy.Deployed);
    }
}
