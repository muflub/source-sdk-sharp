using System.Collections.Immutable;

using TF2.Descent.Rules.Furniture;

namespace TF2.Descent.Server.Furniture;

/// <summary>
/// One piece of furniture as a level left keeps it (plan_descent_logic L27): what changed it for good.
/// A shrine used, a container opened, a Dispenser's charge, an explosive's health or its going off, a
/// trap spent, a crate or barrel broken and what it broke as. What was in flight (a fuse, a trap's
/// trip, a struck crate not broken yet) is not kept: it stands again as it stood before.
/// </summary>
public sealed record KeptFixture(ShrineState? Shrine, ContainerState? Container, DispenserState? Dispenser, ExplosiveState? Explosive,
                                 TrapState? Trap, bool Went, BreakOutcome? Broke);

/// <summary>A level's furniture as it was left, by the marker each piece stands on, and the keys the party had found there.</summary>
public sealed record KeptFurniture(ImmutableDictionary<int, KeptFixture> Fixtures, ImmutableHashSet<string> Keys)
{
    /// <summary>What <paramref name="rows"/> keep: every row changed from how the rules placed it.</summary>
    public static KeptFurniture Of(IEnumerable<FurnitureRow> rows, IEnumerable<string> keys, Func<FurnitureRow, bool> changed)
    {
        var fixtures = ImmutableDictionary.CreateBuilder<int, KeptFixture>();
        foreach (var row in rows)
            if (changed(row))
                fixtures[row.Marker] = new KeptFixture(row.Shrine, row.Container, row.Dispenser, row.Explosive,
                                                       row.Trap is { Phase: TrapPhase.Spent } spent ? spent : null, row.Went, row.Broke);
        return new KeptFurniture(fixtures.ToImmutable(), [.. keys]);
    }

    /// <summary>Puts what was kept for <paramref name="row"/>'s marker back on it; false when nothing was.</summary>
    public bool Restore(FurnitureRow row)
    {
        if (!Fixtures.TryGetValue(row.Marker, out var kept))
            return false;
        if (kept.Shrine is { } shrine && row.Shrine is not null)
            row.Shrine = shrine;
        if (kept.Container is { } container && row.Container is not null)
            row.Container = container;
        if (kept.Dispenser is { } dispenser && row.Dispenser is not null)
            row.Dispenser = dispenser;
        if (kept.Explosive is { } explosive && row.Explosive is not null)
            row.Explosive = explosive;
        if (kept.Trap is { } trap && row.Trap is not null)
            row.Trap = trap;
        row.Went = kept.Went;
        row.Broke = kept.Broke;
        return true;
    }
}
