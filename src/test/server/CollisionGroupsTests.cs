using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Server.Interop;
using SourceSharp.Shared;

using Xunit;

namespace SourceSharp.Tests;

/// <summary>
/// The side's one collision-group matrix (<see cref="CollisionGroups"/>): with no mod rules it is the shared matrix
/// row for row; a mod's arms answer first, the shared predicate the rest; it is sized to the mod's groups and taken
/// once the mods are in; and its readers (the trace filter, the solver's rules, the pusher) read the mod's groups.
/// </summary>
public sealed class CollisionGroupsTests
{
    /// <summary>A mod with two groups past the shared ones: 20 meets nothing but the world, 21 refuses players.</summary>
    private sealed class TwoGroups : ICollisionGroupRules
    {
        public int GroupCount => 22;

        public bool? ShouldCollide(int group0, int group1)
        {
            if (group1 == 20)
                return group0 == 0;
            if (group0 == (int)EngineCollisionGroup.Player && group1 == 21)
                return false;
            // A shared pair the mod overrides: the world and a player.
            if (group0 == 0 && group1 == (int)EngineCollisionGroup.Player)
                return false;
            return null;
        }
    }

    private sealed class Wide(int count) : ICollisionGroupRules
    {
        public int GroupCount => count;
        public bool? ShouldCollide(int group0, int group1) => null;
    }

    private static void SameRows(uint[] expected, uint[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
            Assert.True(expected[i] == actual[i], $"row {i} ({(EngineCollisionGroup)i}): 0x{expected[i]:X8} against 0x{actual[i]:X8}");
    }

    [Fact]
    public void A_side_whose_mods_register_no_rules_has_todays_matrix_row_for_row()
        => SameRows(CollisionRulesTests.StockRows, CollisionGroups.Resolve(new ServiceContainer()).Rows());

    [Fact]
    public void A_mod_arm_answers_before_the_shared_predicate()
    {
        var groups = CollisionGroups.Of(new TwoGroups());

        Assert.True(CollisionRules.ShouldCollide(EngineCollisionGroup.None, EngineCollisionGroup.Player));
        Assert.False(groups.Collide(0, (int)EngineCollisionGroup.Player));
        Assert.False(groups.Collide((int)EngineCollisionGroup.Player, 0));
    }

    [Fact]
    public void A_pair_the_arms_leave_is_the_shared_predicates()
    {
        var groups = CollisionGroups.Of(new TwoGroups());
        uint[] shared = CollisionRules.BuildMatrix();
        uint[] rows = groups.Rows();

        for (int a = 0; a < CollisionRules.GroupCount; a++)
        {
            uint mask = a == 0 ? ~(1u << (int)EngineCollisionGroup.Player)
                      : a == (int)EngineCollisionGroup.Player ? ~1u : ~0u;
            Assert.True((shared[a] & mask & 0xFFFFFu) == (rows[a] & mask & 0xFFFFFu), $"row {a}");
        }
    }

    [Fact]
    public void A_mod_group_is_answered_both_ways_by_its_arm()
    {
        var groups = CollisionGroups.Of(new TwoGroups());

        Assert.True(groups.Collide(0, 20));
        Assert.False(groups.Collide(20, (int)EngineCollisionGroup.Player));
        Assert.False(groups.Collide((int)EngineCollisionGroup.Player, 21));
        Assert.False(groups.Collide(21, (int)EngineCollisionGroup.Player));
        // An unnamed pair with a mod group falls to the shared predicate, which collides it.
        Assert.True(groups.Collide(21, (int)EngineCollisionGroup.Npc));
    }

    [Fact]
    public void The_matrix_is_as_wide_as_the_mods_groups()
    {
        Assert.Equal(22, CollisionGroups.Of(new TwoGroups()).Count);
        Assert.Equal(CollisionRules.GroupCount, CollisionGroups.Of(null).Count);
    }

    [Fact]
    public void A_group_outside_the_matrix_collides()
    {
        var groups = CollisionGroups.Of(new TwoGroups());
        Assert.True(groups.Collide(22, (int)EngineCollisionGroup.Player));
        Assert.True(groups.Collide(-1, 0));
    }

    [Theory]
    [InlineData(19)]
    [InlineData(33)]
    public void A_width_outside_the_shared_groups_and_the_wire_is_refused(int count)
        => Assert.Throws<ArgumentOutOfRangeException>(() => CollisionGroups.Of(new Wide(count)));

    [Fact]
    public void Two_owners_fail_naming_both()
    {
        var container = new ServiceContainer();
        container.AddInstance<ICollisionGroupRules>(new TwoGroups());
        container.AddInstance(new Wide(24));

        var e = Assert.Throws<ServiceResolutionException>(() => CollisionGroups.Resolve(container));
        Assert.Contains(nameof(TwoGroups), e.Message);
        Assert.Contains(nameof(Wide), e.Message);
    }

    [Fact]
    public void The_matrix_is_taken_at_its_first_read_so_a_mod_registered_after_it_counts()
    {
        var container = new ServiceContainer();
        CollisionGroups groups = CollisionGroups.After(container);
        container.AddInstance<ICollisionGroupRules>(new TwoGroups());

        Assert.Equal(22, groups.Count);
        Assert.False(groups.Collide(20, (int)EngineCollisionGroup.Player));
    }

    [Fact]
    public void The_trace_filter_reads_a_mods_wider_matrix()
    {
        var rules = TraceFilterRules.Over(new NoCandidates(), CollisionGroups.Of(new TwoGroups()).Rows(),
                                          new LagHooks<IEntityCollideRule>());

        Assert.False(rules.GroupsCollide(20, (int)EngineCollisionGroup.Player));
        Assert.True(rules.GroupsCollide(20, 0));
    }

    [Fact]
    public void The_trace_filter_refuses_a_matrix_wider_than_a_word()
        => Assert.Throws<ArgumentException>(() => TraceFilterRules.Over(new NoCandidates(), new uint[33],
                                                                        new LagHooks<IEntityCollideRule>()));

    [Fact]
    public void The_solvers_rules_read_the_sides_matrix()
    {
        var rules = new PhysicsSolverRules(CollisionGroups.Of(new TwoGroups()));

        Assert.False(rules.GroupsCollide(20, (int)EngineCollisionGroup.Player));
        Assert.False(rules.GroupsCollide(0, (int)EngineCollisionGroup.Player));
        Assert.True(new PhysicsSolverRules(CollisionGroups.Shared()).GroupsCollide(0, (int)EngineCollisionGroup.Player));
    }

    private sealed class NoCandidates : ITraceCandidates
    {
        public bool TryRead(EntityHandle entity, out TraceCandidate candidate)
        {
            candidate = default;
            return false;
        }

        public bool IsWorld(EntityHandle entity) => false;
        public bool IsBrushModel(int modelIndex) => false;
    }
}
