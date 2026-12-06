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
        // SourceSharp's name (5), which the native switch maps to the engine's COLLISION_GROUP_PROJECTILE (13).
        Assert.Equal((int)CollisionGroup.Projectile, SpawnedGroup(rig));
    }

    [Fact]
    public void A_syringe_sweeps_in_the_engines_projectile_group()
    {
        var rig = new ProjectileRig();
        var syringe = rig.Syringe();
        syringe.Handle = ProjectileRig.ProjectileHandle;
        rig.Directory.Instance = syringe;
        rig.Engine.Returns("Entities.GetParent", EntityHandle.None)
                  .Returns("Entities.GetOrigin", Vector.Zero)
                  .Returns("WorldQuery.TraceEntityInGroup", new TraceResult(false, 1f, Vector.Zero, Vector.Zero, EntityHandle.None))
                  .Ignores("Entities.SetOrigin");

        rig.MotionDirectory.Bind(ProjectileRig.ProjectileHandle, syringe);
        syringe.FiredBy(ProjectileRig.Player, new Vector(1000f, 0f, 0f));
        rig.Motion.RunFrame(0.015f);

        EngineCall? swept = rig.Engine.Last("WorldQuery.TraceEntityInGroup");
        Assert.True(swept is not null, "the syringe made no sweep in its group");
        Assert.Equal((int)EngineCollisionGroup.Projectile, swept!.Value.ArgAs<int>(5));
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

    // ---- the box touch: stock's FSOLID_TRIGGER on a ±2 box (tf_weapon_grenade_pipebomb.cpp:533, grenadeproj.cpp:275) ----

    private static void AssertTouchesOnItsBox(ProjectileRig rig, EntityHandle self)
    {
        EngineCall? solidity = rig.Engine.AllOf("Entities.SetSolidity").LastOrDefault(c => c.ArgAs<EntityHandle>(0) == self);
        Assert.True(solidity is not null, "the grenade set no solidity");
        Assert.Equal((SolidType.BoundingBox, SolidFlags.Trigger), (solidity!.Value.ArgAs<SolidType>(1), solidity.Value.ArgAs<SolidFlags>(2)));

        EngineCall? bounds = rig.Engine.AllOf("Entities.SetBounds").LastOrDefault(c => c.ArgAs<EntityHandle>(0) == self);
        Assert.True(bounds is not null, "the grenade set no box");
        Assert.Equal((new Vector(-2f, -2f, -2f), new Vector(2f, 2f, 2f)), (bounds!.Value.ArgAs<Vector>(1), bounds.Value.ArgAs<Vector>(2)));
    }

    [Fact]
    public void A_pipe_touches_on_its_box_as_a_trigger()
    {
        var rig = new ProjectileRig();
        var pipe = rig.Pipebomb();
        pipe.OnSpawn();
        pipe.OnPhysicsCreated();
        AssertTouchesOnItsBox(rig, pipe.Handle);
    }

    [Fact]
    public void A_sticky_touches_on_its_box_as_a_trigger()
    {
        var rig = new ProjectileRig();
        var sticky = rig.Sticky();
        sticky.OnSpawn();
        sticky.OnPhysicsCreated();
        AssertTouchesOnItsBox(rig, sticky.Handle);
    }

    [Fact]
    public void A_jar_touches_on_its_box_as_a_trigger()
    {
        var rig = new ProjectileRig();
        var jar = rig.Jar();
        jar.OnSpawn();
        jar.OnPhysicsCreated();
        AssertTouchesOnItsBox(rig, jar.Handle);
    }

    /// <summary>
    /// Stock's order: the Spawn's SOLID_BBOX with FSOLID_NOT_STANDABLE before the body (grenadeproj.cpp:269-270), then
    /// VPhysicsInitNormal( SOLID_BBOX, 0 ) clears the flags (:280) and the pipebomb Spawn adds FSOLID_TRIGGER (:533): the
    /// made body is SOLID_BBOX with the trigger alone.
    /// </summary>
    [Fact]
    public void The_body_ends_a_bounding_box_with_the_trigger_alone()
    {
        var rig = new ProjectileRig();
        var pipe = rig.Pipebomb();

        pipe.OnSpawn();
        EngineCall spawned = rig.Engine.AllOf("Entities.SetSolidity").Last(c => c.ArgAs<EntityHandle>(0) == pipe.Handle);
        Assert.Equal((SolidType.BoundingBox, SolidFlags.NotStandable), (spawned.ArgAs<SolidType>(1), spawned.ArgAs<SolidFlags>(2)));

        pipe.OnPhysicsCreated();
        EngineCall made = rig.Engine.AllOf("Entities.SetSolidity").Last(c => c.ArgAs<EntityHandle>(0) == pipe.Handle);
        Assert.Equal((SolidType.BoundingBox, SolidFlags.Trigger), (made.ArgAs<SolidType>(1), made.ArgAs<SolidFlags>(2)));
    }
}
