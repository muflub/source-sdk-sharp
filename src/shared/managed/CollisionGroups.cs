using System.Text;
using SourceSharp.Shared;

namespace SourceSharp.Abi;

/// <summary>
/// The side's one collision-group matrix: row <c>a</c>, bit <c>b</c> is "group
/// <c>a</c> collides with group <c>b</c>". Built once, after the mods are in,
/// from the mod's <see cref="ICollisionGroupRules"/> arms first and the shared
/// predicate (<see cref="CollisionRules.ShouldCollide"/>) for every pair the
/// arms hand back, and sized to the mod's groups. A side with no mod rules has
/// exactly the shared matrix.
///
/// <para>
/// Every reader on a side reads this one object: the server's trace filter,
/// vphysics' pair filter (<c>PhysicsSolverRules</c>) and the pusher; the
/// client's prediction clip and its solver. A group outside the matrix
/// collides, as stock's predicate answers for a group it does not name.
/// </para>
/// </summary>
public sealed class CollisionGroups
{
    /// <summary>The widest matrix: a row is a 32-bit word, and the wire's <c>m_CollisionGroup</c> holds 0..31.</summary>
    public const int MaxGroups = 32;

    private readonly Lazy<uint[]> _rows;

    private CollisionGroups(Lazy<uint[]> rows)
    {
        _rows = rows;
    }

    private static CollisionGroups Over(uint[] rows) => new(new Lazy<uint[]>(() => rows));

    /// <summary>The shared predicate alone, over its <see cref="CollisionRules.GroupCount"/> groups.</summary>
    public static CollisionGroups Shared() => Over(CollisionRules.BuildMatrix());

    /// <summary>
    /// The matrix of <paramref name="mod"/>'s arms over the shared predicate,
    /// or the shared one when there is no mod.
    /// </summary>
    public static CollisionGroups Of(ICollisionGroupRules? mod)
    {
        if (mod is null)
            return Shared();

        int count = mod.GroupCount;
        if (count < CollisionRules.GroupCount || count > MaxGroups)
            throw new ArgumentOutOfRangeException(nameof(mod),
                $"{mod.GetType().FullName} answers {count} collision groups: a mod's matrix holds the " +
                $"{CollisionRules.GroupCount} shared groups and at most {MaxGroups}");

        var rows = new uint[count];
        for (int a = 0; a < count; a++)
        {
            uint row = 0;
            for (int b = 0; b < count; b++)
            {
                // Stock swaps first, so the arms see the pair sorted.
                int lo = Math.Min(a, b), hi = Math.Max(a, b);
                bool collide = mod.ShouldCollide(lo, hi)
                               ?? CollisionRules.ShouldCollide((EngineCollisionGroup)lo, (EngineCollisionGroup)hi);
                if (collide)
                    row |= 1u << b;
            }

            rows[a] = row;
        }

        return Over(rows);
    }

    /// <summary>
    /// The side's matrix from its registrations, asked once the mods are in:
    /// none answers the shared matrix, one its own, and two are a startup
    /// error naming both (a group number has one meaning).
    /// </summary>
    public static CollisionGroups Resolve(IServiceLocator services)
    {
        if (services is not ServiceContainer container)
            throw new ServiceResolutionException("the collision groups need the side's ServiceContainer");

        IReadOnlyList<ICollisionGroupRules> all = container.ResolveAll<ICollisionGroupRules>();
        if (all.Count > 1)
        {
            var names = new StringBuilder();
            foreach (ICollisionGroupRules rules in all)
            {
                if (names.Length != 0)
                    names.Append(" and ");
                names.Append(rules.GetType().FullName).Append(" (").Append(rules.GetType().Assembly.GetName().Name).Append(')');
            }

            throw new ServiceResolutionException(
                "collision group rules are registered by " + all.Count + " mods: " + names +
                ". A collision group number has one meaning, so only one assembly may register ICollisionGroupRules.");
        }

        return Of(all.Count == 1 ? all[0] : null);
    }

    /// <summary>
    /// <see cref="Resolve"/>, taken on the first read: the side registers this
    /// before its mods (the solver and the pusher are built first) and reads it
    /// once they are in. The module reads it right after the mods' scan, so
    /// two owners fail the start, before any level.
    /// </summary>
    public static CollisionGroups After(IServiceLocator services)
        => new(new Lazy<uint[]>(() => Resolve(services)._rows.Value));

    /// <summary>The matrix's width: the shared groups, or one past the mod's highest.</summary>
    public int Count => _rows.Value.Length;

    /// <summary>A copy of the rows, for a reader that keeps its own (the trace filter).</summary>
    public uint[] Rows() => (uint[])_rows.Value.Clone();

    /// <summary>Whether two groups collide; true for a group outside the matrix.</summary>
    public bool Collide(int group0, int group1)
    {
        uint[] rows = _rows.Value;
        if ((uint)group0 >= (uint)rows.Length || (uint)group1 >= (uint)rows.Length)
            return true;
        return (rows[group0] & (1u << group1)) != 0;
    }

    /// <inheritdoc cref="Collide(int, int)"/>
    public bool Collide(EngineCollisionGroup group0, EngineCollisionGroup group1) => Collide((int)group0, (int)group1);
}
