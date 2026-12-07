using TF2.Descent.Rules.Furniture;
using TF2.Descent.Server.Furniture;
using TF2.Descent.Server.Level;
using TF2.Descent.Shared;
using Xunit;

namespace TF2.Descent.Tests.Furniture;

/// <summary>
/// A level left keeps its furniture as it was left (plan_descent_logic L27): a shrine used, a container
/// opened, a crate broken stay so when the level is entered again; a new seed or a hosted level does not.
/// </summary>
public sealed class FurnitureKeptTests
{
    private const string Below = "tf2_descent-2-s1";

    /// <summary>A rig on <paramref name="level"/> (depth 1 seed 1 by default) at <paramref name="seed"/>, entered as the lifecycle enters it: the memory first.</summary>
    private static FurnitureRig Entered(ulong seed, LevelData? level = null, bool hosted = false)
    {
        var rig = new FurnitureRig(seed, ready: false, level: level);
        rig.Memory.Enter(rig.Level.Current!.Map, hosted);
        rig.LevelReady();
        return rig;
    }

    /// <summary>Leaves the level for <paramref name="next"/> and enters it again, as a hero's way down and way up do.</summary>
    private static void LeaveAndComeBack(FurnitureRig rig, string next = Below, bool hosted = false)
    {
        string map = rig.Level.Current!.Map;
        rig.Service.OnLevelShutdownPreEntity();
        rig.Floor.OnLevelShutdownPreEntity();
        rig.Spawner.NewLevel();
        rig.LootSpawner.NewLevel();
        rig.Memory.Enter(next, hosted);
        rig.Memory.Enter(map, hosted);
        rig.LevelReady();
    }

    private static FurnitureRow AtMarker(FurnitureRig rig, FurnitureRow before) => rig.Service.Rows.Single(r => r.Marker == before.Marker);

    [Fact]
    public async Task A_shrine_used_stays_used_when_its_level_is_entered_again()
    {
        var rig = Entered(FurnitureRig.SeedWith((FurnitureKind.Shrine, null)));
        var shrine = rig.First(FurnitureKind.Shrine);
        Assert.Equal(FurnitureService.UseOutcome.Used, await rig.Service.UseAs(shrine, rig.Stand(FurnitureRig.SlotA, shrine)));

        LeaveAndComeBack(rig);
        var again = AtMarker(rig, shrine);

        Assert.True(again.Shrine!.Used);
        Assert.Equal(FurnitureService.UseOutcome.Refused, await rig.Service.UseAs(again, rig.Stand(FurnitureRig.SlotA, again)));
    }

    [Fact]
    public async Task A_container_opened_stays_opened_when_its_level_is_entered_again()
    {
        var rig = Entered(SeedWithPlainContainer());
        var container = rig.Service.Rows.First(r => r.Kind == FurnitureKind.Container && r.Placed.KeyId is null && r.Placed.Trap is null);
        Assert.Equal(FurnitureService.UseOutcome.Used, await rig.Service.UseAs(container, rig.Stand(FurnitureRig.SlotA, container)));

        LeaveAndComeBack(rig);
        var again = AtMarker(rig, container);

        Assert.True(again.Container!.Opened);
        Assert.Equal(FurnitureService.UseOutcome.Refused, await rig.Service.UseAs(again, rig.Stand(FurnitureRig.SlotA, again)));
        Assert.Equal(FurnitureFlags.Opened, (FurnitureFlags)again.Entity!.State.Flags);
    }

    [Fact]
    public async Task A_crate_broken_stays_broken_when_its_level_is_entered_again()
    {
        var rig = Entered(1, FurnitureRig.D1S1Breakables);
        var crate = rig.First(FurnitureKind.Breakable);
        var hero = rig.Stand(FurnitureRig.SlotA, crate);
        rig.Service.ForceNext(BreakOutcome.Nothing);
        Assert.True(rig.Service.Strike(crate, hero.Player, 10));
        Assert.Equal(BreakOutcome.Nothing, await rig.Service.Break(crate));

        LeaveAndComeBack(rig);
        var again = AtMarker(rig, crate);
        var standing = rig.Service.Rows.Where(r => r.Kind == FurnitureKind.Breakable && r.Marker != crate.Marker).ToList();

        Assert.True(again.Went);
        Assert.Equal(BreakOutcome.Nothing, again.Broke);
        Assert.False(rig.Service.Strike(again, hero.Player, 10));
        Assert.NotEmpty(standing);
        Assert.All(standing, r => Assert.False(r.Gone));
    }

    [Fact]
    public async Task Only_what_changed_is_kept_and_the_leaving_says_so()
    {
        var rig = Entered(FurnitureRig.SeedWith((FurnitureKind.Shrine, null)));
        var shrine = rig.First(FurnitureKind.Shrine);
        await rig.Service.UseAs(shrine, rig.Stand(FurnitureRig.SlotA, shrine));

        LeaveAndComeBack(rig);

        var kept = rig.Memory.Kept(rig.Level.Current!.Map)!.Furniture!;
        Assert.Equal([shrine.Marker], kept.Fixtures.Keys);
        Assert.Contains(rig.Log.Lines, l => l.Text.Contains($"left: 1 of {rig.Service.Rows.Count} furniture kept as left (1 shrines used"));
        Assert.Contains(rig.Log.Lines, l => l.Text.Contains("kept from the last visit: 1 furniture as it was left"));
    }

    [Fact]
    public async Task A_new_seed_at_the_depth_stands_the_furniture_fresh()
    {
        var rig = Entered(FurnitureRig.SeedWith((FurnitureKind.Shrine, null)));
        var shrine = rig.First(FurnitureKind.Shrine);
        await rig.Service.UseAs(shrine, rig.Stand(FurnitureRig.SlotA, shrine));

        LeaveAndComeBack(rig, next: "tf2_descent-1-s2");

        Assert.False(AtMarker(rig, shrine).Shrine!.Used);
    }

    [Fact]
    public async Task A_hosted_level_keeps_no_furniture()
    {
        var rig = Entered(FurnitureRig.SeedWith((FurnitureKind.Shrine, null)), hosted: true);
        var shrine = rig.First(FurnitureKind.Shrine);
        await rig.Service.UseAs(shrine, rig.Stand(FurnitureRig.SlotA, shrine));

        LeaveAndComeBack(rig, hosted: true);

        Assert.False(AtMarker(rig, shrine).Shrine!.Used);
    }

    private static ulong SeedWithPlainContainer()
    {
        var rooms = LevelAdapters.ToFurniture(FurnitureRig.D1S1);
        for (ulong seed = 1; seed < 5000; seed++)
            if (FurnitureRig.Rules.Furniture.Placement.Furnish(seed, rooms).Placed.Any(p => p.Kind == FurnitureKind.Container && p.KeyId is null && p.Trap is null))
                return seed;
        throw new InvalidOperationException("no seed places a plain container");
    }
}
