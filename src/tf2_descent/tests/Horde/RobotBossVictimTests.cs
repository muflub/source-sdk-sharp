using TF2.Descent.Server.Hero;
using TF2.Server.Combat;

using Xunit;

namespace TF2.Descent.Tests.Horde;

/// <summary>
/// Which Descent victims pay TF2's whole on-hit walk (<see cref="ITFBossVictim"/>, stock's
/// Halloween-boss test in <c>ApplyOnHitAttributes</c>): a robot body and the target dummy do,
/// so a Blutsauger heals and an Ubersaw fills off them; the Tank, stock's <c>CTFTankBoss</c>,
/// does not.
/// </summary>
public sealed class RobotBossVictimTests
{
    [Fact]
    public void A_robot_body_pays_the_whole_on_hit_walk()
    {
        var rig = new ServerHordeRig();

        Assert.True(rig.Lent("soldier").Body.IsBoss);
    }

    [Fact]
    public void A_tank_body_pays_the_walk_only_to_the_ammo_refund()
    {
        var rig = new ServerHordeRig();
        var (_, soldier) = rig.Lent("soldier");
        var (_, tank) = rig.Lent("tank");

        Assert.Equal((true, false), (soldier.IsBoss, tank.IsBoss));
    }

    [Fact]
    public void The_target_dummy_pays_the_walk_as_a_robot_does()
    {
        ITFBossVictim dummy = new HeroDummy(null!);

        Assert.True(dummy.IsBoss);
    }
}
