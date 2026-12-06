using SourceSharp.Abi;
using SourceSharp.Shared;

namespace TF2.Descent.Server.Horde.Motion;

/// <summary>
/// Robots of one side are one team, as MvM's are, and a robot body does not block another
/// of its side (plan_descent_logic HO3; stock TF2: teammates pass through each other,
/// <c>tf_avoidteammates</c>, and push apart where they overlap, which
/// <see cref="RobotMotion"/>'s separation does). A member of the server's
/// per-entity trace chain (<see cref="IEntityCollideRule"/>): a trace that
/// passes a robot body (its motion's step and accept, the audit's place test,
/// a robot's own attack traces) does not hit another robot body of its side.
/// Every other trace is unchanged: a hero, a rocket, a bullet still hit robots, a
/// robot's sweeps still hit the world, props and heroes (a hero in a doorway
/// still stops a robot, ruling L9), and a summoned ally's swing or shot hits the
/// horde's robots and theirs hit it, as enemies block each other in TF2 (8.6).
/// </summary>
[SideService(Side.Server)]
public sealed class RobotsPassRobots(RobotMotion motion) : IEntityCollideRule, IOrderedHook
{
    public const int Order = ModStages.First + 530;

    public int HookOrder => Order;

    public bool ShouldCollide(EntityHandle mover, EntityHandle entity, CollisionGroup group, int contentsMask)
        => mover == EntityHandle.None || motion.BodyOf(mover) is not (> 0 and var a) || motion.BodyOf(entity) is not (> 0 and var b)
           || !motion.SameSide(a, b);
}
