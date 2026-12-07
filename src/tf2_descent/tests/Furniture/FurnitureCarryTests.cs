using TF2.Descent.Rules.Furniture;
using TF2.Descent.Server.Furniture;
using TF2.Descent.Tests.Reload;
using Xunit;

namespace TF2.Descent.Tests.Furniture;

/// <summary>
/// A hot reload carries the level's furniture (plan_descent_logic L35): the reloaded build
/// furnishes the level from its seed again and puts each row back as it was (a shrine used, a
/// crate broken), over the pool and the breakables' entity the build before made; before it the
/// furniture came back with no rows and no pool, every crate whole and every shrine unused.
/// </summary>
public sealed class FurnitureCarryTests
{
    private static FurnitureService Reloaded(FurnitureRig rig)
    {
        var after = rig.NewService(new FurnitureParking());
        CarryRig.Carry(rig.Service, after, rig.Engine);
        after.OnLevelCarried(rig.Level.Current!.Map);
        return after;
    }

    [Fact]
    public async Task A_shrine_used_stays_used_after_a_hot_reload_on_the_pool_the_build_before_made()
    {
        var rig = new FurnitureRig(FurnitureRig.SeedWith((FurnitureKind.Shrine, null)));
        var shrine = rig.First(FurnitureKind.Shrine);
        Assert.Equal(FurnitureService.UseOutcome.Used, await rig.Service.UseAs(shrine, rig.Stand(FurnitureRig.SlotA, shrine)));
        int made = rig.Spawner.Made;

        var after = Reloaded(rig);

        Assert.True(after.Ready);
        Assert.True(after.Rows.Single(r => r.Marker == shrine.Marker).Shrine!.Used);
        Assert.Equal(rig.Service.Rows.Count, after.Rows.Count);
        Assert.Equal(rig.Service.Made, after.Made);
        Assert.Equal(made, rig.Spawner.Made);   // no entity made again
    }

    [Fact]
    public async Task A_crate_broken_stays_broken_after_a_hot_reload_and_its_entity_is_the_same()
    {
        var rig = new FurnitureRig(1, level: FurnitureRig.D1S1Breakables);
        var spawner = new RigBreakablesSpawner(rig.Registry);
        var breakables = new FurnitureBreakables(rig.Service, rig.Heroes, spawner, rig.World, rig.Log);
        breakables.OnLevelReady(rig.Level.Current!.Map);
        var crate = rig.First(FurnitureKind.Breakable);
        rig.Service.ForceNext(BreakOutcome.Nothing);
        Assert.True(rig.Service.Strike(crate, rig.Stand(FurnitureRig.SlotA, crate).Player, 10));
        Assert.Equal(BreakOutcome.Nothing, await rig.Service.Break(crate));

        var after = Reloaded(rig);
        var breakablesAfter = new FurnitureBreakables(after, rig.Heroes, spawner, rig.World, rig.Log);
        CarryRig.Carry(breakables, breakablesAfter, rig.Engine);
        breakablesAfter.OnLevelCarried(rig.Level.Current!.Map);
        ((SourceSharp.Abi.IFrameLifecycle)breakablesAfter).OnThink(0.015f);

        Assert.True(after.Rows.Single(r => r.Marker == crate.Marker).Went);
        Assert.Same(breakables.Entity, breakablesAfter.Entity);
        Assert.True(breakablesAfter.IsBroken(crate.BreakableSlot!.Value));
        Assert.Equal(1, after.Broken);
    }

    [Fact]
    public void A_reloaded_furniture_with_nothing_carried_has_no_rows()
    {
        // The negative control: the reload before the carry.
        var rig = new FurnitureRig(1);
        var after = rig.NewService(new FurnitureParking());

        after.OnLevelCarried(rig.Level.Current!.Map);

        Assert.False(after.Ready);
        Assert.Empty(after.Rows);
    }
}
