using System.Collections.Immutable;

using TF2.Descent.Ai.Director;
using TF2.Descent.Ai.Roster;

namespace TF2.Descent.Server.Horde;

/// <summary>A rolled robot as the level names it across visits: its home room and marker and its row seed (the boss's marker is -1).</summary>
public readonly record struct KeptRobot(int Room, int Marker, ulong Seed)
{
    public static KeptRobot Of(PlannedRobot robot) => new(robot.Room, robot.Marker, robot.Seed);

    public static KeptRobot Of(RobotRoster roster, int row) => new(roster.HomeRoom(row), roster.HomeMarker(row), roster.Seed(row));
}

/// <summary>
/// What a level's horde keeps when its heroes leave it (plan_descent_logic L27): the party size its
/// roster was rolled for, so the same seed rolls the same roster again; the rolled robots killed, which
/// stay dead (the living go back to their posts at full life); and the kills told, so the next visit's
/// kill numbers, which the loot rolls key on, carry on rather than start again at 0.
/// </summary>
public sealed record KeptHorde(int PartySize, ImmutableHashSet<KeptRobot> Dead, uint KillsTold)
{
    /// <summary>
    /// <paramref name="plan"/> without the robots killed: each pack loses its dead, and a pack with
    /// none left goes. The plan is otherwise as the director rolled it.
    /// </summary>
    public LevelPlan Without(LevelPlan plan)
    {
        if (Dead.IsEmpty)
            return plan;
        var packs = ImmutableArray.CreateBuilder<PlannedPack>(plan.Packs.Length);
        foreach (var pack in plan.Packs)
        {
            var living = pack.Robots.Where(r => !Dead.Contains(KeptRobot.Of(r))).ToImmutableArray();
            if (living.Length > 0)
                packs.Add(living.Length == pack.Robots.Length ? pack : pack with { Robots = living });
        }
        return plan with { Packs = packs.ToImmutable() };
    }

    /// <summary>
    /// What <paramref name="controller"/>'s horde keeps now, over what <paramref name="before"/> kept
    /// (the robots killed on an earlier visit, which were never rolled onto this roster): every rolled
    /// row dead (a summoned robot is no rolled row, and is not kept), and the kills told so far.
    /// </summary>
    public static KeptHorde Of(KeptHorde? before, HordeController controller)
    {
        var roster = controller.Roster!;
        int rolled = Math.Min(controller.Roll!.Robots, roster.Count);
        var dead = (before?.Dead ?? []).ToBuilder();
        uint kills = controller.FirstKill;
        for (int i = 0; i < roster.Count; i++)
        {
            if (roster.State(i) != RobotState.Dead || roster.IsAlly(i))
                continue;
            kills++;
            if (i < rolled)
                dead.Add(KeptRobot.Of(roster, i));
        }
        return new KeptHorde(controller.PartySize, dead.ToImmutable(), kills);
    }
}
