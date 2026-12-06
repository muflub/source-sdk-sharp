using SourceSharp.Ai;
using TF2.Descent.Ai.Brains;
using TF2.Descent.Ai.Level;
using TF2.Descent.Ai.Roster;

using Xunit;

using static TF2.Descent.Tests.Horde.HordeFixtures;

namespace TF2.Descent.Tests.Horde;

/// <summary>
/// A summoned ally's brain and the horde's brains about it (plan_descent_logic 8.6, the coordinator's ruling of
/// 2026-12-05): each side sees the other's robots as foes and its own as mates, an ally sees no hero, a hit by a
/// robot of the other side names it, and an ally's HUD names its summoner's place, which it follows.
/// </summary>
public sealed class SummonedAllyBrainTests
{
    /// <summary>Recognition at any temperament is well within this many ticks (a second and a half).</summary>
    private const int Recognise = 100;

    private static RobotId Ally(BrainRig rig, AiVector at, int summoner = 2, string template = "soldier", ulong seed = 7, bool joinLastPack = false)
    {
        var id = rig.Roster.Summon(template, 1.0, rig.Level.RoomAt(at), new PackMarker(at, 0f), seed, 1, summoner, long.MaxValue - 1, joinLastPack);
        Assert.True(id.IsValid);
        return id;
    }

    private static PerceivedView ViewOf(BrainRig rig, int body)
    {
        Assert.True(rig.Brains.Session.Snapshots.TryGet(new Tick((int)rig.Now), out var snap));
        return snap.ViewFor(body) ?? throw new InvalidOperationException($"no view for body {body}");
    }

    private static ActorFacts[] Foes(PerceivedView view) => [.. view.Sighted.ToArray().Where(f => HordeView.IsHero(f))];

    /// <summary>A robot of the horde at the middle of room 0 facing +X, an ally 300 units before it facing it.</summary>
    private static (BrainRig Rig, int Robot, int Ally) FaceToFace()
    {
        var rig = new BrainRig { Slide = false };
        int robot = rig.Lend(rig.Robot(Centre(0) + At(-150, 0), "soldier", seed: 1), yaw: 0f);
        int ally = rig.Lend(Ally(rig, Centre(0) + At(150, 0)), yaw: 180f);
        return (rig, robot, ally);
    }

    [Fact]
    public void A_robot_of_the_horde_sees_an_ally_as_a_foe()
    {
        var (rig, robot, ally) = FaceToFace();

        rig.Tick(Recognise);

        var foe = Assert.Single(Foes(ViewOf(rig, robot)));
        Assert.Equal(rig.Brains.BrainAt(ally), foe.Id);
        Assert.Equal(HordeBrains.HeroTeam, foe.Team);
    }

    [Fact]
    public void An_ally_sees_a_robot_of_the_horde_as_a_foe()
    {
        var (rig, robot, ally) = FaceToFace();

        rig.Tick(Recognise);

        Assert.Equal(rig.Brains.BrainAt(robot), Assert.Single(Foes(ViewOf(rig, ally))).Id);
        Assert.Equal(HordeBrains.RobotTeam, ViewOf(rig, ally).Self.Team);
    }

    [Fact]
    public void A_wall_between_them_hides_each_from_the_other()
    {
        var (rig, robot, ally) = FaceToFace();
        rig.Lines.Clear = (_, _) => false;

        rig.Tick(Recognise);

        Assert.Empty(Foes(ViewOf(rig, robot)));
        Assert.Empty(Foes(ViewOf(rig, ally)));
    }

    [Fact]
    public void Two_allies_of_other_casts_in_sight_of_each_other_are_no_foes()
    {
        var rig = new BrainRig { Slide = false };
        int a = rig.Lend(Ally(rig, Centre(0) + At(-150, 0), seed: 1), yaw: 0f);
        int b = rig.Lend(Ally(rig, Centre(0) + At(150, 0), seed: 2), yaw: 180f);

        rig.Tick(Recognise);

        Assert.Empty(Foes(ViewOf(rig, a)));
        Assert.Empty(Foes(ViewOf(rig, b)));
    }

    [Fact]
    public void A_robot_of_the_horde_that_sees_an_ally_alerts_its_pack()
    {
        var (rig, robot, _) = FaceToFace();
        int pack = rig.Roster.Pack(rig.Pool.Holder(robot).Index);

        rig.Tick(Recognise);

        Assert.Equal((AlertLevel.Alerted, -1), (rig.Roster.PackAlert(pack), rig.Roster.ContactSeat(pack)));
    }

    [Fact]
    public void An_ally_sees_no_hero()
    {
        var rig = new BrainRig { Slide = false };
        int ally = rig.Lend(Ally(rig, Centre(0)), yaw: 0f);
        rig.Hero(1, Centre(0) + At(200, 0));

        rig.Tick(Recognise);

        Assert.Empty(Foes(ViewOf(rig, ally)));
    }

    [Fact]
    public void A_robot_of_the_horde_sees_the_same_hero()
    {
        var rig = new BrainRig { Slide = false };
        int robot = rig.Lend(rig.Robot(Centre(0)), yaw: 0f);
        rig.Hero(1, Centre(0) + At(200, 0));

        rig.Tick(Recognise);

        Assert.Single(Foes(ViewOf(rig, robot)));
    }

    [Fact]
    public void A_hit_by_an_ally_names_it_and_its_way()
    {
        var (rig, robot, ally) = FaceToFace();
        rig.Lines.Clear = (_, _) => false;
        rig.Tick(2);

        rig.Brains.Hit(rig.Now, rig.Pool.Holder(robot), -1, 10f, false, rig.Poses.Position(robot), attackerBody: ally);
        rig.Tick(20);

        AiVector dir = rig.Brains.Session.BrainIn(robot)!.Memory!.Board.LastDamageDir;
        Assert.True(dir.X > 0.99f, $"{dir}");
    }

    [Fact]
    public void An_allys_view_names_where_its_summoner_stands()
    {
        var rig = new BrainRig { Slide = false };
        var id = Ally(rig, Centre(0), summoner: 2);
        int ally = rig.Lend(id);
        rig.Roster.Follow([new HeroPlace(2, 1, Centre(1))]);

        rig.Tick(2);

        Assert.Equal(Centre(1), HordeHud.FollowOf(ViewOf(rig, ally)));
    }

    [Fact]
    public void A_robot_of_the_hordes_view_names_no_summoner()
    {
        var rig = new BrainRig { Slide = false };
        int robot = rig.Lend(rig.Robot(Centre(0)));

        rig.Tick(2);

        Assert.Null(HordeHud.FollowOf(ViewOf(rig, robot)));
    }

    [Fact]
    public void A_recorded_hud_gives_back_the_summoners_place()
    {
        var view = new PerceivedView(1);
        view.SetGameHud(new RecordedGameHud(new HordeHud(4, At(1.5f, -2f, 3f)).Recorded()));

        Assert.Equal(At(1.5f, -2f, 3f), HordeHud.FollowOf(view));
        Assert.Equal(4, HordeHud.SealedArenaOf(view));
    }

    [Fact]
    public void A_recorded_hud_of_four_bytes_names_no_summoner()
    {
        var view = new PerceivedView(1);
        view.SetGameHud(new RecordedGameHud(new HordeHud(4).Recorded()));

        Assert.Null(HordeHud.FollowOf(view));
    }

    [Fact]
    public void An_ally_with_nothing_to_fight_runs_after_its_summoner()
    {
        var rig = new BrainRig();
        var id = Ally(rig, Centre(0), summoner: 2);
        int ally = rig.Lend(id);
        rig.Roster.Follow([new HeroPlace(2, 0, Centre(0))]);
        rig.Tick(10);   // its brain starts with its home at the summoner's first place
        rig.Roster.Follow([new HeroPlace(2, 2, Centre(2))]);

        int ticks = rig.TickUntil(() => rig.Poses.Position(ally).DistanceTo(Centre(2)) <= HuntDecider.FollowUnits, 3000);

        Assert.True(ticks < 3000, $"the ally stands at {rig.Poses.Position(ally)}");
    }

    /// <summary>
    /// <paramref name="watcher"/> and its foe <paramref name="foe"/> see each other, then a wall comes between them and the
    /// foe walks on: the watcher's last sight of the foe is a lost contact, which it goes to look for (the hunt's last-known
    /// node, or its search there).
    /// </summary>
    private static HuntDecider.Node LostThenSought(BrainRig rig, int watcher, int foe)
    {
        rig.Tick(Recognise);
        Assert.Single(Foes(ViewOf(rig, watcher)));
        rig.Lines.Clear = (_, _) => false;
        rig.Poses.Set(foe, rig.Poses.Position(foe) + At(0, 200), 0f);
        Assert.True(rig.TickUntil(() => Foes(ViewOf(rig, watcher)).Length == 0, 1000) < 1000, "the foe was never lost");
        rig.Tick(20);
        return rig.NodeOf(watcher) ?? HuntDecider.Node.Hunt;
    }

    [Fact]
    public void A_robot_of_the_horde_goes_to_look_for_an_ally_it_lost()
    {
        var (rig, robot, ally) = FaceToFace();
        rig.Slide = true;

        Assert.Contains(LostThenSought(rig, robot, ally), new[] { HuntDecider.Node.LastKnown, HuntDecider.Node.Search });
    }

    [Fact]
    public void An_ally_goes_to_look_for_a_robot_of_the_horde_it_lost()
    {
        var (rig, robot, ally) = FaceToFace();
        rig.Slide = true;
        rig.Roster.Follow([new HeroPlace(2, 0, Centre(0) + At(150, 0))]);   // its summoner where it stands: home is no pull away

        Assert.Contains(LostThenSought(rig, ally, robot), new[] { HuntDecider.Node.LastKnown, HuntDecider.Node.Search });
    }

    [Fact]
    public void An_ally_hears_no_heros_sound()
    {
        var rig = new BrainRig { Slide = false };
        var id = Ally(rig, Centre(0));
        rig.Lend(id);
        rig.Tick(2);

        rig.Sounds.Add(new HordeSound(SoundKind.Gunfire, Centre(0) + At(100, 0), 3000f, 1, 0));
        rig.Tick(2);

        Assert.Equal(-1, rig.Roster.Carried(id.Index).TargetSeat);
    }
}
