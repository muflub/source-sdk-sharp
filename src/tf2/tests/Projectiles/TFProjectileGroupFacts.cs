using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;
using SourceSharp.Tests;

using TF2.Server.Projectiles;
using TF2.Shared.Rules;

using Xunit;

namespace TF2.Tests.Projectiles;

/// <summary>
/// Each TF projectile spawns in stock's collision group, and a flyer sweeps in its own: the grenades'
/// TF_COLLISIONGROUP_GRENADES (tf_weaponbase_grenadeproj.cpp:278), the rockets' TFCOLLISION_GROUP_ROCKETS
/// (tf_weaponbase_rocket.cpp:157), the arrows' ROCKET_BUT_NOT_WITH_OTHER_ROCKETS (tf_weaponbase_gun.cpp:801) and the
/// syringe's COLLISION_GROUP_PROJECTILE (tf_projectile_base.cpp:125).
/// </summary>
public sealed class TFProjectileGroupFacts
{
    private static int SpawnedGroup(ProjectileRig rig)
    {
        EngineCall? set = rig.Engine.Last("EntityPhysics.SetCollisionGroup");
        Assert.True(set is not null, "the projectile set no collision group");
        return (int)set!.Value.ArgAs<CollisionGroup>(1);
    }

    [Fact]
    public void A_pipe_spawns_in_the_grenade_group()
    {
        var rig = new ProjectileRig();
        rig.Pipebomb().OnSpawn();
        Assert.Equal(TFCollisionGroup.Grenades, SpawnedGroup(rig));
    }

    [Fact]
    public void A_sticky_spawns_in_the_grenade_group()
    {
        var rig = new ProjectileRig();
        rig.Sticky().OnSpawn();
        Assert.Equal(TFCollisionGroup.Grenades, SpawnedGroup(rig));
    }

    [Fact]
    public void A_jar_spawns_in_the_grenade_group()
    {
        var rig = new ProjectileRig();
        rig.Jar().OnSpawn();
        Assert.Equal(TFCollisionGroup.Grenades, SpawnedGroup(rig));
    }

    [Fact]
    public void A_rocket_spawns_in_the_rocket_group()
    {
        var rig = new ProjectileRig();
        rig.Rocket().OnSpawn();
        Assert.Equal(TFCollisionGroup.Rockets, SpawnedGroup(rig));
    }

    [Fact]
    public void An_arrow_spawns_in_the_group_that_passes_rockets()
    {
        var rig = new ProjectileRig();
        rig.Arrow().OnSpawn();
        Assert.Equal(TFCollisionGroup.RocketButNotWithOtherRockets, SpawnedGroup(rig));
    }

    [Fact]
    public void A_syringe_spawns_in_the_projectile_group()
    {
        var rig = new ProjectileRig();
        rig.Syringe().OnSpawn();
        Assert.Equal((int)EngineCollisionGroup.Projectile, SpawnedGroup(rig));
    }

    [Fact]
    public void A_rockets_flight_sweeps_in_the_rocket_group()
    {
        var rig = new ProjectileRig();
        var rocket = rig.Rocket();
        rocket.Handle = ProjectileRig.ProjectileHandle;
        rig.Directory.Instance = rocket;
        rig.Engine.Returns("Entities.GetParent", EntityHandle.None)
                  .Returns("Entities.GetOrigin", Vector.Zero)
                  .Returns("WorldQuery.TraceEntityInGroup", new TraceResult(false, 1f, Vector.Zero, Vector.Zero, EntityHandle.None))
                  .Ignores("Entities.SetOrigin");

        rig.MotionDirectory.Bind(ProjectileRig.ProjectileHandle, rocket);
        rocket.FiredBy(ProjectileRig.Player, new Vector(1100f, 0f, 0f));
        rig.Motion.RunFrame(0.015f);

        EngineCall? swept = rig.Engine.Last("WorldQuery.TraceEntityInGroup");
        Assert.True(swept is not null, "the rocket made no sweep in its group");
        Assert.Equal(TFCollisionGroup.Rockets, swept!.Value.ArgAs<int>(5));
    }
}
