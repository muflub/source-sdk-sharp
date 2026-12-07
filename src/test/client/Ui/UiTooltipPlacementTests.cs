using SourceSharp.Client.Ui;
using SourceSharp.Client.Ui.Toolkit;
using SourceSharp.UiPreview;

using Xunit;

namespace SourceSharp.Tests.Ui;

/// <summary>
/// Every tooltip a sample shows is whole on the screen at every preview size and UI scale, and
/// where the sample holds the pointer, hangs from it (the user's ruling of 2026-12-06: "move the
/// popup dialog to under the mouse (top left corner is where the mouse is or a few pixels off)"):
/// its top-left at the pointer plus the offset, or on an axis where that leaves the screen, its
/// far edge at the pointer less the offset; never over the pointer. A tooltip is an overlay
/// named tip, hint, waretip or itemtip.
/// </summary>
public class UiTooltipPlacementTests
{
    private static readonly HashSet<string> TooltipNames = ["tip", "hint", "waretip", "itemtip"];

    private static readonly UiFontLibrary Fonts = new();

    /// <summary>The groups whose screens hang tooltips (the Descent hero and town windows).</summary>
    private static readonly HashSet<string> Groups = ["inventory", "stash", "vendor", "charsheet", "skilltree", "spellbook"];

    private const float Off = UiBox.PointerOffsetPx;

    [Fact]
    public void Every_tooltip_is_whole_on_screen_and_hangs_from_the_pointer_at_every_size()
    {
        var problems = new List<string>();
        int tooltips = 0, atPointer = 0;

        foreach (var sample in PreviewRun.AllSamples().Where(s => !s.Gallery && Groups.Contains(s.Group)))
            foreach (var size in UiSamples.Sizes())
            {
                var ctx = UiSamples.PreviewContext(UiGoldenTests.ThemeOf(sample), Fonts, UiSamplesTests.Language());
                UiSamples.Render(ctx, sample.Create(), size.Screen, sample.Now);
                var screen = size.Screen;
                float left = screen.Safe.Left, top = screen.Safe.Top;
                float right = screen.W - screen.Safe.Right, bottom = screen.H - screen.Safe.Bottom;
                bool pointer = ctx.MouseX >= 0 && ctx.MouseY >= 0;
                float px = ctx.MouseX, py = ctx.MouseY;
                foreach (var e in UiTestKit.Elements(ctx))
                {
                    string name = UiTestKit.NameOf(ctx, e);
                    if (e.Parent != -1 || !TooltipNames.Contains(name))
                        continue;
                    tooltips++;
                    var r = e.Rect;
                    string at = $"{sample.Group}/{sample.Slug} {size.Name}: {name} {r}";
                    if (r.X < left - 0.5f || r.Y < top - 0.5f || r.X + r.W > right + 0.5f || r.Y + r.H > bottom + 0.5f)
                        problems.Add($"{at} leaves the screen ({screen.W}x{screen.H})");
                    if (!pointer)
                        continue;
                    atPointer++;
                    if (px >= r.X && px < r.X + r.W && py >= r.Y && py < r.Y + r.H)
                        problems.Add($"{at} lies under the pointer ({px}, {py})");
                    // Each axis: the near edge at pointer + offset where that fits, else the far edge at pointer - offset.
                    bool xFits = px + Off + r.W <= right + 0.5f;
                    bool yFits = py + Off + r.H <= bottom + 0.5f;
                    float wantX = xFits ? px + Off : px - Off - r.W;
                    float wantY = yFits ? py + Off : py - Off - r.H;
                    if ((wantX >= left - 0.5f && Math.Abs(r.X - wantX) > 1f) || (wantY >= top - 0.5f && Math.Abs(r.Y - wantY) > 1f))
                        problems.Add($"{at} is not at the pointer ({px}, {py}): wanted ({wantX}, {wantY})");
                }
            }

        Assert.True(tooltips > 0, "the samples show tooltips");
        Assert.True(atPointer > 0, "a sample holds the pointer under a tooltip");
        Assert.True(problems.Count == 0, $"{problems.Count} problems:\n" + string.Join("\n", problems.Take(20)));
    }
}
