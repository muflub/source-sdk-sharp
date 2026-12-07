using SourceSharp.Client.Ui;
using SourceSharp.Client.Ui.Toolkit;
using SourceSharp.UiPreview;

using TF2.Descent.Client.Ui;
using TF2.Descent.Client.Ui.Parts;
using TF2.Descent.Client.Ui.Screens;

using Xunit;

namespace SourceSharp.Tests.Ui;

/// <summary>
/// The HUD's level-up: the hint at the XP bar's end while points wait (naming the keys of the
/// sheet and the tree, gone once they are spent), the banner while the level-up flourishes, and
/// the bar's beats, hold and fade.
/// </summary>
public class DescentLevelUpHudTests
{
    private static readonly UiFontLibrary Fonts = new();

    private sealed class LiveXp : IDescentXp
    {
        public int Level { get; set; } = 18;
        public long Xp { get; set; } = 9_420;
        public long XpToNext { get; set; } = 12_800;
        public int AttributePoints { get; set; }
        public int SkillPoints { get; set; }
    }

    private sealed class LevelUp : IDescentLevelUp
    {
        public float SinceLevelUp { get; set; } = -1f;
        public int LevelReached { get; set; }
    }

    /// <summary>The HUD over the samples' fakes, with the XP and the level-up a fact changes between frames.</summary>
    private static UiScreen Built(LiveXp xp, LevelUp levelUp, FakeHeroKeys? keys)
    {
        var s = new UiSampleServices();
        s.Add<IDescentVitals>(new FakeVitals());
        s.Add<IDescentBelt>(new FakeBelt());
        s.Add<IDescentXp>(xp);
        s.Add<IDescentParty>(new FakeParty());
        s.Add<IDescentBoss>(new FakeBoss());
        s.Add<IDescentCastBar>(new FakeCast());
        s.Add<IDescentGearWarning>(new FakeGearWarn());
        s.Add<IDescentAutomap>(new FakeAutomap());
        s.Add<IDescentSkillSlots>(new FakeSkillSlots());
        s.Add<IDescentLevelUp>(levelUp);
        s.Add<IDescentHeroKeys>(keys ?? new FakeHeroKeys());
        return s.Create<DescentHud>();
    }

    private static string[] Names(UiContext ctx) => UiTestKit.Elements(ctx).Select(e => UiTestKit.NameOf(ctx, e)).ToArray();

    /// <summary>Renders <paramref name="hud"/> at <paramref name="now"/> (settled over <paramref name="settle"/> frames) and answers its element names.</summary>
    private static string[] Frame(UiContext ctx, UiScreen hud, double now, int settle = 45)
    {
        UiSamples.Render(ctx, hud, UiSamples.Screen(1920, 1080), now, settle);
        return Names(ctx);
    }

    /// <summary>The text each element of the last frame drew.</summary>
    private static string[] Texts(UiContext ctx) => [.. Enumerable.Range(0, UiTestKit.Elements(ctx).Length).Select(i => UiTestKit.RunText(ctx, i))];

    private static UiContext Context() => UiSamples.PreviewContext(SourceSharpTheme.Create(), Fonts, UiSamplesTests.Language());

    [Fact]
    public void The_hint_shows_while_points_wait_and_clears_once_they_are_spent()
    {
        var xp = new LiveXp { AttributePoints = 5, SkillPoints = 1 };
        var hud = Built(xp, new LevelUp(), null);
        var ctx = Context();

        Assert.Contains("levelhint", Frame(ctx, hud, 10.0));

        xp.AttributePoints = 0;
        Assert.Contains("levelhint", Frame(ctx, hud, 10.1));   // the skill point still waits

        xp.SkillPoints = 0;
        var spent = Frame(ctx, hud, 10.2);

        Assert.DoesNotContain("levelhint", spent);
        Assert.Contains("xp", spent);                           // the bar still drew
    }

    [Fact]
    public void The_hint_names_the_sheets_key_for_stat_points_and_the_trees_for_skill_points()
    {
        var keys = new FakeHeroKeys { CharSheet = "F1", SkillTree = "F2" };

        var a = Context();
        Assert.Contains("stats", Frame(a, Built(new LiveXp { AttributePoints = 5 }, new LevelUp(), keys), 10.0));
        var stats = Texts(a);
        var b = Context();
        Assert.Contains("skills", Frame(b, Built(new LiveXp { SkillPoints = 1 }, new LevelUp(), keys), 10.0));
        var skills = Texts(b);

        Assert.Contains("F1", stats);
        Assert.DoesNotContain("F2", stats);
        Assert.Contains("F2", skills);
        Assert.DoesNotContain("F1", skills);
    }

    [Fact]
    public void An_unbound_window_shows_its_points_with_no_keycap()
    {
        var ctx = Context();
        var names = Frame(ctx, Built(new LiveXp { AttributePoints = 5 }, new LevelUp(), new FakeHeroKeys { CharSheet = "" }), 10.0);
        var bound = Context();
        Frame(bound, Built(new LiveXp { AttributePoints = 5 }, new LevelUp(), new FakeHeroKeys()), 10.0);

        Assert.Contains("stats", names);
        Assert.Contains("C", Texts(bound));                     // the control: bound, the keycap draws
        Assert.DoesNotContain("C", Texts(ctx));
    }

    [Theory]
    [InlineData(-1f, false)]
    [InlineData(0f, true)]
    [InlineData(3.9f, true)]
    [InlineData(LevelUpFlourish.Seconds, false)]
    public void The_banner_shows_while_the_level_up_flourishes(float since, bool shown)
    {
        var names = Frame(Context(), Built(new LiveXp(), new LevelUp { SinceLevelUp = since, LevelReached = 19 }, null), 10.0);

        Assert.Equal(shown, names.Contains("levelup"));
        Assert.Contains("xp", names);
    }

    [Fact]
    public void The_banner_fades_out_once_the_flourish_ends()
    {
        var levelUp = new LevelUp { SinceLevelUp = 1f, LevelReached = 19 };
        var hud = Built(new LiveXp(), levelUp, null);
        var ctx = Context();
        Assert.Contains("levelup", Frame(ctx, hud, 10.0));

        levelUp.SinceLevelUp = LevelUpFlourish.Seconds + 0.1f;
        var fading = Frame(ctx, hud, 10.016, settle: 1);
        double t = 10.016;
        string[] gone = fading;
        for (int frame = 0; frame < 300 && gone.Contains("levelup"); frame++)
            gone = Frame(ctx, hud, t += 0.016, settle: 1);

        Assert.Contains("levelup", fading);                     // still there, fading, a frame on
        Assert.DoesNotContain("levelup", gone);
    }

    [Fact]
    public void The_bar_beats_three_times_then_holds_lit_until_the_flourish_ends()
    {
        float[] at = [0f, 0.3f, 0.6f, 0.8f, 1.1f, 1.3f, 1.6f, 3.9f, LevelUpFlourish.Seconds, -1f];
        float[] lit = [.. at.Select(LevelUpFlourish.Lit)];

        Assert.Equal([1f, LevelUpFlourish.Dimmed, 1f, LevelUpFlourish.Dimmed, 1f, LevelUpFlourish.Dimmed, 1f, 1f, 0f, 0f], lit);
        Assert.Equal(Motion.Quick, LevelUpFlourish.Easing(0.3f));
        Assert.Equal(Motion.Slow, LevelUpFlourish.Easing(LevelUpFlourish.Seconds));
    }
}
