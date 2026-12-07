using TF2.Descent.Server.Level;
using Xunit;

namespace TF2.Descent.Tests.Level;

/// <summary>The levels this process left, kept for re-entry by name (plan_descent_logic L27, 2026-12-06).</summary>
public sealed class LevelMemoryTests
{
    private readonly LevelServiceTests.ListLog _log = new();

    private LevelMemory Memory() => new(_log);

    [Fact]
    public void A_level_left_unhosted_is_kept_under_its_name()
    {
        var memory = Memory();
        memory.Enter("tf2_descent-1-s1", hosted: false);
        var kept = memory.Leaving();
        memory.Enter("tf2_descent-2-s1", hosted: false);

        Assert.NotNull(kept);
        Assert.Same(kept, memory.Kept("tf2_descent-1-s1"));
        Assert.Equal("tf2_descent-1-s1", kept!.Map);
    }

    [Fact]
    public void A_level_never_left_has_nothing_kept()
    {
        var memory = Memory();
        memory.Enter("tf2_descent-1-s1", hosted: false);

        Assert.Null(memory.Kept("tf2_descent-1-s1"));
        Assert.Null(memory.Kept("tf2_descent-2-s1"));
    }

    [Fact]
    public void The_same_level_left_twice_keeps_one_record()
    {
        var memory = Memory();
        memory.Enter("tf2_descent-1-s1", hosted: false);
        var first = memory.Leaving();
        memory.Enter("tf2_descent-2-s1", hosted: false);
        memory.Enter("tf2_descent-1-s1", hosted: false);
        var second = memory.Leaving();

        Assert.Same(first, second);
    }

    [Fact]
    public void A_new_seed_at_a_kept_depth_ends_the_old_levels_memory()
    {
        var memory = Memory();
        memory.Enter("tf2_descent-1-s1", hosted: false);
        memory.Leaving();
        memory.Enter("tf2_descent-2-s1", hosted: false);
        memory.Leaving();

        var ended = memory.Enter("tf2_descent-1-s2", hosted: false);

        Assert.Equal(["tf2_descent-1-s1"], ended);
        Assert.False(memory.Keeps("tf2_descent-1-s1"));
        Assert.True(memory.Keeps("tf2_descent-2-s1"));
        Assert.Null(memory.Kept("tf2_descent-1-s2"));
        Assert.Contains(_log.Lines, l => l.Contains("tf2_descent-1-s1's memory ends", StringComparison.Ordinal));
    }

    [Fact]
    public void The_same_seed_entered_again_ends_nothing()
    {
        var memory = Memory();
        memory.Enter("tf2_descent-1-s1", hosted: false);
        memory.Leaving();

        var ended = memory.Enter("tf2_descent-1-s1", hosted: false);

        Assert.Empty(ended);
        Assert.True(memory.Keeps("tf2_descent-1-s1"));
    }

    [Fact]
    public void A_hosted_level_keeps_nothing()
    {
        var memory = Memory();
        memory.Enter("tf2_descent-1-0a1b2c", hosted: true);

        Assert.False(memory.Keeping);
        Assert.Null(memory.Leaving());
        Assert.Empty(memory.Levels);
    }

    [Fact]
    public void The_town_is_never_kept()
    {
        var memory = Memory();
        memory.Enter("tf2_descent_town", hosted: false);

        Assert.False(memory.Keeping);
        Assert.Null(memory.Leaving());
    }

    [Fact]
    public void A_new_process_starts_with_no_memory()
    {
        var first = Memory();
        first.Enter("tf2_descent-1-s1", hosted: false);
        first.Leaving();

        var restarted = Memory();
        restarted.Enter("tf2_descent-1-s1", hosted: false);

        Assert.Single(first.Levels);
        Assert.Null(restarted.Kept("tf2_descent-1-s1"));
    }
}
