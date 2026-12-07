using SourceSharp.Abi;

using Xunit;

using static TF2.Descent.Tests.Hero.DownedRig;

namespace TF2.Descent.Tests.Hero;

/// <summary>
/// A hero's corpse stays on its level when he changes level (plan_descent_logic L27): the level is kept
/// for re-entry, so the corpse is not reaped to the Lost and Found; it stands there again, with its
/// items, when he comes back. The Lost and Found still takes it when the level's memory ends.
/// </summary>
public sealed class CorpseKeptTests
{
    private const string Depth1 = "tf2_descent-1-s1";
    private const string Depth2 = "tf2_descent-2-s1";
    private static readonly Vector There = new(100, 200, 0);

    /// <summary>A hero who died at <see cref="There"/> on depth 1 and stood again.</summary>
    private static DownedRig DiedOnDepth1(bool hosted = false)
    {
        var rig = new DownedRig();
        rig.Memory.Enter(Depth1, hosted);
        rig.Graves.OnLevelInit(Depth1);
        rig.Graves.OnLevelReady(Depth1);
        rig.Clock.Origins[PlayerOf(A)] = There;
        rig.Hit(A, 500);
        rig.RunTo(1200);
        rig.Clock.Respawn(PlayerOf(A));
        Assert.NotNull(rig.Graves.Of(rig.Key(A)));
        Assert.NotNull(rig.Ledger.Corpse(rig.Key(A)));
        return rig;
    }

    /// <summary>The level changes to <paramref name="map"/>, as the lifecycle runs it.</summary>
    private static void Go(DownedRig rig, string map, bool hosted = false)
    {
        rig.Graves.OnLevelShutdownPreEntity();
        rig.Memory.Enter(map, hosted);
        rig.Graves.OnLevelInit(map);
        rig.Graves.OnLevelReady(map);
    }

    [Fact]
    public void A_corpse_is_taken_up_over_its_own_entity_after_a_hot_reload_with_what_the_ledger_holds_on_it()
    {
        var rig = DiedOnDepth1();
        var before = rig.Graves.Of(rig.Key(A))!;
        int made = rig.Corpses.Made;
        var after = rig.NewGraves();

        TF2.Descent.Tests.Reload.CarryRig.Carry(rig.Graves, after);
        after.OnLevelCarried(Depth1);

        var again = after.Of(rig.Key(A))!;
        Assert.Equal((before.Entity, before.At, before.OwnerIndex), (again.Entity, again.At, again.OwnerIndex));
        Assert.Same(before.State, again.State);
        Assert.Equal(made, rig.Corpses.Made);   // no corpse made again
        Assert.Null(rig.NewGraves().Of(rig.Key(A)));   // the negative control: no carry, no corpse
    }

    [Fact]
    public void A_corpse_is_not_reaped_to_the_lost_and_found_when_its_hero_changes_level()
    {
        var rig = DiedOnDepth1();
        int items = rig.Ledger.Corpse(rig.Key(A))!.Items.Count;

        Go(rig, Depth2);

        Assert.Null(rig.Ledger.LostAndFound(rig.Key(A)));
        Assert.Equal(items, rig.Ledger.Corpse(rig.Key(A))!.Items.Count);
        Assert.Null(rig.Graves.Of(rig.Key(A)));
        Assert.True(rig.Memory.Kept(Depth1)!.Corpses.ContainsKey(rig.Key(A)));
    }

    [Fact]
    public void A_corpse_stands_again_with_its_items_when_its_level_is_entered_again()
    {
        var rig = DiedOnDepth1();
        var held = rig.Ledger.Corpse(rig.Key(A))!.Items;
        int made = rig.Corpses.Made;

        Go(rig, Depth2);
        Go(rig, Depth1);

        var corpse = rig.Graves.Of(rig.Key(A));
        Assert.NotNull(corpse);
        Assert.Equal(There, corpse!.At);
        Assert.Equal(made + 1, rig.Corpses.Made);
        Assert.Equal(There, rig.Corpses.Standing[corpse.Entity].At);
        Assert.Equal(held.Count, corpse.State.Items);
        Assert.Equal(held, rig.Ledger.Corpse(rig.Key(A))!.Items);
    }

    [Fact]
    public async Task A_corpse_kept_with_its_level_can_be_looted_when_he_comes_back()
    {
        var rig = DiedOnDepth1();
        Go(rig, "tf2_descent_town");
        Go(rig, Depth1);
        rig.Clock.Origins[PlayerOf(A)] = There;

        string answer = await rig.Graves.Use(A);

        Assert.StartsWith("recovered", answer, StringComparison.Ordinal);
        Assert.Null(rig.Ledger.LostAndFound(rig.Key(A)));
    }

    [Fact]
    public void No_lost_and_found_notice_is_told_for_a_corpse_kept_with_its_level()
    {
        var rig = DiedOnDepth1();
        Go(rig, Depth2);
        int before = Notices(rig);

        rig.Graves.Think();

        Assert.Equal(before, Notices(rig));
    }

    [Fact]
    public void A_new_seed_at_its_depth_ends_the_levels_memory_and_the_lost_and_found_takes_the_corpse()
    {
        var rig = DiedOnDepth1();
        Go(rig, Depth2);

        Go(rig, "tf2_descent-1-s2");

        Assert.Null(rig.Ledger.Corpse(rig.Key(A)));
        Assert.NotNull(rig.Ledger.LostAndFound(rig.Key(A)));
        Assert.Null(rig.Graves.Of(rig.Key(A)));
    }

    [Fact]
    public void A_level_not_kept_reaps_the_corpse_to_the_lost_and_found_as_before()
    {
        var rig = DiedOnDepth1(hosted: true);

        Go(rig, Depth2, hosted: true);

        Assert.Null(rig.Ledger.Corpse(rig.Key(A)));
        Assert.NotNull(rig.Ledger.LostAndFound(rig.Key(A)));
    }

    [Fact]
    public void A_death_on_another_level_takes_the_kept_corpse_there()
    {
        var rig = DiedOnDepth1();
        Go(rig, Depth2);
        var below = new Vector(900, 900, 0);
        rig.RunTo(3000);   // past his respawn's grace
        rig.Clock.Origins[PlayerOf(A)] = below;
        rig.Hit(A, 500);
        rig.RunTo(3200);   // he bleeds out

        Assert.Equal(below, rig.Graves.Of(rig.Key(A))!.At);
        Assert.False(rig.Memory.Kept(Depth1)!.Corpses.ContainsKey(rig.Key(A)));

        Go(rig, Depth1);

        Assert.Null(rig.Graves.Of(rig.Key(A)));
        Assert.NotNull(rig.Ledger.Corpse(rig.Key(A)));
        Assert.Null(rig.Ledger.LostAndFound(rig.Key(A)));
    }

    private static int Notices(DownedRig rig) =>
        rig.Messages.Calls.Count(c => c.Member == "UserMessages.Send" && (string)c.Arg(0)! == "TF2.Descent:notice");
}
