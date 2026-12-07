using TF2.Descent.Ai.Roster;
using TF2.Descent.Server.Horde;
using TF2.Descent.Server.Level;
using Xunit;

namespace TF2.Descent.Tests.Horde;

/// <summary>A level left keeps its horde for re-entry (plan_descent_logic L27): the dead stay dead, the living keep their roster.</summary>
public sealed partial class HordeServiceTests
{
    private const string Depth1 = "tf2_descent-1-s1";
    private const string Depth2 = "tf2_descent-2-s1";

    /// <summary>Enters <paramref name="map"/> as the lifecycle does: the memory first, then the horde at level ready.</summary>
    private static RobotRoster Enter(Kit kit, string map, bool hosted = false)
    {
        kit.Memory.Enter(map, hosted);
        kit.Service.OnLevelReady(map);
        return kit.Service.Current!.Roster!;
    }

    private static List<KeptRobot> Robots(RobotRoster roster) =>
        [.. Enumerable.Range(0, roster.Count).Select(i => KeptRobot.Of(roster, i))];

    /// <summary>Kills rows 0 and 1 and leaves the level; answers the roster's robots as they stood, and the two killed.</summary>
    private static (List<KeptRobot> All, KeptRobot[] Killed) KillTwoAndLeave(Kit kit, string map = Depth1, bool hosted = false)
    {
        var roster = Enter(kit, map, hosted);
        var all = Robots(roster);
        Assert.True(roster.Hurt(0, 1e9));
        Assert.True(roster.Hurt(1, 1e9));
        kit.Service.OnLevelShutdownPreEntity();
        return (all, [all[0], all[1]]);
    }

    [Fact]
    public void Robots_killed_on_a_level_left_stay_dead_when_it_is_entered_again()
    {
        var kit = new Kit();
        var (all, killed) = KillTwoAndLeave(kit);
        Enter(kit, Depth2);
        kit.Service.OnLevelShutdownPreEntity();

        var again = Robots(Enter(kit, Depth1));

        Assert.True(all.Count > 2);
        Assert.Equal(all.Count - 2, again.Count);
        Assert.DoesNotContain(killed[0], again);
        Assert.DoesNotContain(killed[1], again);
        Assert.Equal(all.Except(killed), again);
    }

    [Fact]
    public void The_living_keep_their_roster_though_the_party_grew()
    {
        var kit = new Kit();
        var (all, killed) = KillTwoAndLeave(kit);

        kit.Party.Size = 4;
        var again = Enter(kit, Depth1);

        Assert.Equal(1, kit.Service.Current!.PartySize);
        Assert.Equal(all.Except(killed), Robots(again));
        Assert.All(Enumerable.Range(0, again.Count), i => Assert.Equal(RobotState.Asleep, again.State(i)));
        Assert.All(Enumerable.Range(0, again.Count), i => Assert.Equal(again.Stats(i).Life, again.Life(i)));
    }

    [Fact]
    public void The_kill_numbers_go_on_from_the_last_visit()
    {
        var kit = new Kit();
        KillTwoAndLeave(kit);

        Enter(kit, Depth1);

        Assert.Equal(2u, kit.Service.Current!.FirstKill);
        Assert.Equal(2u, kit.Memory.Kept(Depth1)!.Horde!.KillsTold);
    }

    [Fact]
    public void A_second_visits_kills_join_the_first_visits()
    {
        var kit = new Kit();
        var (all, _) = KillTwoAndLeave(kit);
        var second = Enter(kit, Depth1);
        Assert.True(second.Hurt(0, 1e9));
        kit.Service.OnLevelShutdownPreEntity();

        var third = Robots(Enter(kit, Depth1));

        Assert.Equal(all.Count - 3, third.Count);
        Assert.Equal(3, kit.Memory.Kept(Depth1)!.Horde!.Dead.Count);
        Assert.Equal(3u, kit.Memory.Kept(Depth1)!.Horde!.KillsTold);
    }

    [Fact]
    public void A_level_left_says_what_it_keeps()
    {
        var kit = new Kit();
        var (all, _) = KillTwoAndLeave(kit);

        Assert.Contains(kit.Rig.Log.Lines, m => m.Text.Contains(
            $"[TF2Descent/Horde] {Depth1} left: kept for re-entry, 2 robots killed stay dead, {all.Count - 2} alive go back to their posts"));
    }

    [Fact]
    public void A_new_seed_at_the_depth_starts_a_full_roster()
    {
        var kit = new Kit();
        var (all, _) = KillTwoAndLeave(kit);

        var fresh = Enter(kit, "tf2_descent-1-s2");

        Assert.Equal(all.Count, fresh.Count);
        Assert.Equal(0u, kit.Service.Current!.FirstKill);
    }

    [Fact]
    public void A_new_process_starts_a_full_roster()
    {
        var kit = new Kit();
        var (all, _) = KillTwoAndLeave(kit);

        var restarted = new Kit();
        var fresh = Enter(restarted, Depth1);

        Assert.Equal(all.Count, fresh.Count);
    }

    [Fact]
    public void A_hosted_level_keeps_no_dead()
    {
        var kit = new Kit();
        var (all, _) = KillTwoAndLeave(kit, hosted: true);

        var again = Enter(kit, Depth1, hosted: true);

        Assert.Equal(all.Count, again.Count);
        Assert.Null(kit.Service.Current!.Kept);
    }
}
