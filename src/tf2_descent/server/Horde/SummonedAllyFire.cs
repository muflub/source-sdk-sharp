using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;

using TF2.Descent.Ai.Roster;
using TF2.Descent.Server.Mode;

namespace TF2.Descent.Server.Horde;

/// <summary>
/// A summoned ally never hurts a hero (plan_descent_logic 8.6, the coordinator's ruling of 2026-12-05): a hit on a
/// player in the name of a robot body lent to a robot on the heroes' side (<see cref="RobotBody.Side"/>: its swing,
/// its bullet, its rocket's blast) is refused, as a teammate's is under TF2's friendly fire. Its hits on the horde's
/// robots are <see cref="RobotBodies.Hit"/>'s, and a hero's hit on it is refused there.
/// </summary>
[SideService(Side.Server)]
public sealed class SummonedAllyFire(IDescentModeState mode, IEntityDirectory directory, IEngineEntities entities) : IDamageRule, IOrderedHook
{
    /// <summary>Beside the heroes' own friendly fire (<see cref="HeroFriendlyFire"/>, First + 100).</summary>
    public const int Order = ModStages.First + 105;

    public int HookOrder => Order;

    public Decision Decide(in DamageContext hit)
    {
        if (!mode.Active || hit.Attacker == EntityHandle.None || hit.Attacker == hit.Victim || !entities.IsPlayer(hit.Victim))
            return Decision.UseStockRule;
        return directory.Get(hit.Attacker) is RobotBody { Side: RobotSide.Heroes } ? Decision.No : Decision.UseStockRule;
    }
}
