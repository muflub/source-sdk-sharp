using SourceSharp.Client.Ui;
using SourceSharp.Client.Ui.Screens;
using SourceSharp.Client.Ui.Screens.Samples;
using SourceSharp.Client.Ui.Toolkit;

using Xunit;

namespace SourceSharp.Tests.Ui;

/// <summary>
/// The HUD's messages (game_text, env_message, a server's HUD message) draw whether the player lives or not, as stock's
/// CHudMessage (message.cpp, no hidden bits): a death screen's line is a HUD message sent while the player is dead.
/// </summary>
public class HudMapTextTests
{
    private static readonly UiFontLibrary Fonts = new();

    private static string[] Texts(bool alive)
    {
        var ctx = UiSamples.PreviewContext(SourceSharpTheme.Create(), Fonts, UiSamplesTests.Language());
        var player = new FakeLocalPlayer { Alive = alive, Health = alive ? 100 : 0 };
        var text = new FakeHudText { Messages = [new HudTextLine("You have died", -1f, 0.35f, new UiColor(255, 220, 160, 255), 1f)] };
        UiSamples.Render(ctx, HudSamples.Build(new UiSampleServices(), player, text, stamp: new FakeBuildStamp { Visible = false }),
                         UiSamples.Screen(1920, 1080), 100.0);
        var els = UiTestKit.Elements(ctx);
        return [.. Enumerable.Range(0, els.Length).Select(i => UiTestKit.RunText(ctx, i))];
    }

    [Fact]
    public void A_hud_message_draws_while_the_player_is_dead()
    {
        Assert.Contains("You have died", Texts(alive: false));
    }

    [Fact]
    public void A_hud_message_draws_while_the_player_lives()
    {
        Assert.Contains("You have died", Texts(alive: true));
    }
}
