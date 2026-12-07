using SourceSharp.Abi;
using SourceSharp.Ai;
using TF2.Descent.Ai.Bodies;
using TF2.Descent.Ai.Roster;
using TF2.Descent.Server.Horde;
using TF2.Descent.Tests.Reload;
using Xunit;

namespace TF2.Descent.Tests.Horde;

/// <summary>
/// A hot reload under a level (plan_descent_logic L35): the horde is carried and resumed over the
/// bodies the build before made, rather than coming back empty with every robot frozen where it
/// stood (the user's report of 2026-12-06).
/// </summary>
public sealed partial class HordeServiceTests
{
    /// <summary>A level's horde a fight has moved on: robot 0 lent a body and hurt.</summary>
    private static (Kit Kit, HordeController Controller) Fought()
    {
        var kit = new Kit();
        kit.Service.OnLevelReady(Depth1);
        var controller = kit.Service.Current!;
        Assert.True(controller.LendByHand(0, kit.Clock.Tick, out string why), why);
        controller.Roster!.Hurt(0, 3);
        return (kit, controller);
    }

    /// <summary>The build that goes: its record written, its controller's managed half gone with it.</summary>
    private static Kit Reloaded(Kit kit, HordeController before)
    {
        var record = CarryRig.Save(kit.Service);
        before.End();             // the old build's controller goes with its assembly; the entity stays
        kit.Rig.Parking.Clear();  // the parking table is the old build's service
        var after = new Kit(kit);
        CarryRig.Restore(after.Service, record, kit.Rig.Engine);
        return after;
    }

    [Fact]
    public void A_reloaded_build_resumes_the_horde_the_build_before_left()
    {
        var (kit, before) = Fought();
        string digest = RosterTests.Digest(before.Roster!);
        int lent = before.Bodies!.Lent, parked = kit.Rig.Parking.Count;
        var lease = before.Roster!.Lease(0);

        var after = Reloaded(kit, before);
        after.Service.OnLevelCarried(Depth1);

        var resumed = after.Service.Current!;
        Assert.True(resumed.Begun);
        Assert.Equal(digest, RosterTests.Digest(resumed.Roster!));
        Assert.Equal(RobotState.Embodied, resumed.Roster!.State(0));
        Assert.Equal(lent, resumed.Bodies!.Lent);
        Assert.Equal(parked, kit.Rig.Parking.Count);               // the parked bodies are parked again
        Assert.Equal(resumed.Roster.Id(0), resumed.Pool!.Holder(lease.Body));
        Assert.Same(resumed.Bodies, PoolOf(resumed.Bodies.Body(lease.Body)));
        Assert.Equal(64, kit.Rig.Spawner.Bodies);                  // no body was made again
        Assert.Equal(1, kit.Rig.Spawner.Controllers);
        Assert.Contains(kit.Rig.Log.Lines, l => l.Text.Contains("the horde carried across the reload: ") && l.Text.Contains("1 embodied"));
    }

    [Fact]
    public void A_reloaded_build_with_nothing_carried_has_no_horde_until_the_next_level()
    {
        // The negative control: the reload's own path before the carry, which froze every robot.
        var (kit, before) = Fought();
        before.End();
        var after = new Kit(kit);
        CarryRig.Restore(after.Service, new ReloadRecord("empty"), kit.Rig.Engine);

        after.Service.OnLevelCarried(Depth1);

        Assert.Null(after.Service.Current);
    }

    [Fact]
    public void A_horde_carried_for_another_map_is_not_resumed()
    {
        var (kit, before) = Fought();
        var after = Reloaded(kit, before);

        after.Service.OnLevelCarried("tf2_descent-2-s1");

        Assert.Null(after.Service.Current);
    }

    [Fact]
    public void A_lent_body_carries_its_own_half_of_the_lend_into_its_new_managed_half()
    {
        var (kit, before) = Fought();
        var body = before.Bodies!.Body(before.Roster!.Lease(0).Body);
        var fresh = new RobotBody(kit.Rig.Engine, kit.Rig.Skins);

        CarryRig.Carry(body, fresh, kit.Rig.Engine);

        Assert.Equal((body.Index, body.Parked, body.Lease, body.Robot, body.Side), (fresh.Index, fresh.Parked, fresh.Lease, fresh.Robot, fresh.Side));
        Assert.Equal((body.Position, body.Yaw, body.Scale, body.Model, body.EngineHealth), (fresh.Position, fresh.Yaw, fresh.Scale, fresh.Model, fresh.EngineHealth));
        Assert.False(fresh.Parked);
    }

    private static RobotBodies? PoolOf(RobotBody body) =>
        (RobotBodies?)typeof(RobotBody).GetField("_pool", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(body);
}
