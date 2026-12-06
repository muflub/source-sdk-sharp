using System.Reflection;
using SourceSharp.Abi;
using SourceSharp.Server;
using TF2.Server.Buildings;
using TF2.Shared;
using Xunit;

namespace TF2.Tests.Buildings;

/// <summary>
/// A building's hit is told to the hurt hooks (<see cref="ScriptedEntity.TellsHurt"/>, lane r4hit): the bots' hit sense
/// reads a hit on a sentry from that chain, and before this a building's damage never reached it (a staged kill told the
/// Soldier's bot no building hit at all). Its own rule still makes the number: the mods' modifiers are not asked.
/// </summary>
public sealed class TFBuildingHurtToldTests
{
    private sealed class Tap : IEntityHurtHook
    {
        public List<EntityHurt> Heard { get; } = new();
        public void OnEntityHurt(in EntityHurt hurt) => Heard.Add(hurt);
    }

    private sealed class ListHooks<T>(params T[] hooks) : IHooks<T> where T : class
    {
        public IReadOnlyList<T> All => hooks;
        public void Each(string what, Action<T> call) { foreach (T h in hooks) call(h); }
    }

    /// <summary>Game rules that must not be asked: a building's hit is not folded.</summary>
    public class Unasked : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args)
            => throw new InvalidOperationException($"asked {method?.Name}");
    }

    [Fact]
    public void ABuiltSentrysHitIsToldToTheHurtHooksUnfolded()
    {
        var rig = new BuildingsRig();
        EntityHandle engineer = rig.AddBuilder(TFTeam.Red);
        EntityHandle soldier = rig.AddBuilder(TFTeam.Blue, TFClass.Soldier);
        var building = rig.Spawn<TestBuilding>(TestBuilding.MapClass);
        building.StartPlacement(engineer);
        rig.Clock.Now = 100f;
        building.StartBuilding();
        rig.Clock.Now += TFObjectInfo.Of(TFObjectType.Sentrygun)!.BuildTime;
        building.OnThink();

        var tap = new Tap();
        rig.Services.AddInstance(new ScriptedDamage(DispatchProxy.Create<IGameRules, Unasked>(), rig.Engine, new DamageHitGroups(),
                                                    new ListHooks<IEntityHurtHook>(tap), new ListHooks<IEntityDeathHook>()));
        int taken = rig.Registry.Damaged(building.Handle, soldier, 40f, (int)DamageType.Blast);

        Assert.True(taken > 0, "the stimulus: the built sentry took the hit");
        EntityHurt hurt = Assert.Single(tap.Heard);
        Assert.Equal((building.Handle, soldier, taken), (hurt.Victim, hurt.Attacker, hurt.Taken));
    }
}
