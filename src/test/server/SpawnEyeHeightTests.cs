using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;

using Xunit;

namespace SourceSharp.Tests;

/// <summary>
/// The spawn's eye height is the class's from the spawn on (todo 2026-11-22, lane r5spy2): stock TF2's Spawn sets
/// <c>SetViewOffset( GetClassEyeHeight() )</c> after ForceRespawn wrote the class (tf_player.cpp:3733). Live at d07b253e32 a
/// Pyro changed to Demoman stood at TF's VEC_VIEW, 72, until its first command, and the eye movement writes only at an
/// unduck's end; the spawn point's choice asked the eye before the class hook ran.
/// </summary>
public sealed class SpawnEyeHeightTests
{
    private static readonly EntityHandle Player = new(0x0001_0001u);

    /// <summary>A mod's movement rules whose standing eye is the class the spawn hook wrote (TF's ClassEyeHeight).</summary>
    private sealed class ClassEyes : IMovementRules
    {
        public readonly Dictionary<int, float> Written = new();

        public MovementParams? Constants => null;

        public float JumpScale(in JumpRequest request) => 1f;

        public float FrictionScale(int playerIndex, float friction, float speed, bool ducking, int groundMaterial) => 1f;

        public float MaxSpeedScale(int playerIndex, float maxSpeed, bool ducking, int groundMaterial) => 1f;

        public float EyeHeight(int playerIndex, float standing) => Written.TryGetValue(playerIndex, out float eye) ? eye : standing;
    }

    /// <summary>A mod's spawn hook that writes the class in its OnSpawning, at TF's band (TFPlayerSpawns).</summary>
    private sealed class ClassWriter(ClassEyes eyes, float eye) : IPlayerSpawnHook, IOrderedHook
    {
        public int HookOrder => 1_000_000 - 1_000 + 300;

        public void OnSpawning(EntityHandle player, float now) => eyes.Written[player.EntryIndex] = eye;

        public void OnSpawned(EntityHandle player, float now)
        {
        }
    }

    private static PlayerNetState Spawned(float? classEye, int observerMode = 0)
    {
        var (_, _, _, registry) = WeaponDeathTests.LiveWorld();
        ((SsPlayer)registry.Get(Player)!).State.ObserverMode = observerMode;
        var eyes = new ClassEyes();
        var container = new ServiceContainer();
        container.AddInstance<IMovementRules>(eyes);
        var rules = new MovementRulesResolver(container);
        // Registered with the eye first and the class after: the chain's order, not the registration's, puts the eye last.
        var hooks = new ServiceContainer();
        hooks.AddInstance(typeof(SpawnEyeHeight), new SpawnEyeHeight(rules, registry));
        if (classEye is { } eye)
            hooks.AddInstance(typeof(ClassWriter), new ClassWriter(eyes, eye));
        var chain = new Hooks<IPlayerSpawnHook>(hooks, new RecordingLog());
        chain.Each(nameof(IPlayerSpawnHook.OnSpawning), h => h.OnSpawning(Player, 0f));
        chain.Each(nameof(IPlayerSpawnHook.OnSpawned), h => h.OnSpawned(Player, 0f));
        return ((SsPlayer)registry.Get(Player)!).State;
    }

    /// <summary>The eye is the class the spawn hook just wrote (a Scout's 65, a Heavy's 75); the control: no class, the standing view.</summary>
    [Theory]
    [InlineData(65f)]
    [InlineData(75f)]
    public void TheSpawnsEyeIsTheClassWrittenInTheSpawn(float classEye)
    {
        Assert.Equal(classEye, Spawned(classEye).ViewOffset.Z);
        Assert.Equal(Movement.Current.View.Z, Spawned(null).ViewOffset.Z);
    }

    /// <summary>A spawn into the observers keeps the observer modes' eye (Observers sets it): the spawn's eye leaves it as it was.</summary>
    [Fact]
    public void AnObserversSpawnKeepsItsEye()
    {
        PlayerNetState observer = Spawned(65f, observerMode: 6);
        Assert.NotEqual(65f, observer.ViewOffset.Z);
        Assert.Equal(65f, Spawned(65f).ViewOffset.Z);   // the control: in play, the class's
    }

    /// <summary>
    /// Review b22 Y1: the module's own registration (ServerModule.RegisterSpawnHooks, which Initialize calls) puts the spawn's
    /// eye at the end of the spawn hook chain, after a mod's class hook registered after it.
    /// </summary>
    [Fact]
    public void TheModulesSpawnChainEndsInTheSpawnsEye()
    {
        var (_, _, _, registry) = WeaponDeathTests.LiveWorld();
        var services = new ServiceContainer();
        var rules = new ServiceContainer();
        services.AddInstance(new MovementRulesResolver(rules));
        services.AddInstance<IEntityDirectory>(registry);
        ServerModule.RegisterSpawnHooks(services, new RecordingLog());
        services.AddInstance(typeof(ClassWriter), new ClassWriter(new ClassEyes(), 65f));
        IReadOnlyList<IPlayerSpawnHook> chain = services.Require<IHooks<IPlayerSpawnHook>>().All;
        Assert.Equal(2, chain.Count);
        Assert.IsType<SpawnEyeHeight>(chain[^1]);
    }
}
