extern alias client;

using Xunit;

using IGameClock = client::SourceSharp.Abi.IGameClock;
using Src = client::TF2.Descent.Client.Ui;

namespace TF2.Descent.Tests.Ui;

/// <summary>The pointer held on a row for a live check with no mouse (<c>tf2_descent_ui_hover</c>).</summary>
public sealed class PointerHoldTests
{
    private sealed class Clock : IGameClock
    {
        public float Now { get; set; } = 10f;
    }

    private static void Frames(Src.PointerHold hold, Clock clock, float seconds)
    {
        for (float t = 0; t < seconds; t += 0.1f)
        {
            clock.Now += 0.1f;
            hold.ClientThink(0.1f);
        }
    }

    [Fact]
    public void A_held_row_stays_under_the_pointer_past_a_reports_lapse()
    {
        var clock = new Clock();
        var cells = new Src.ItemPointer(clock);
        var hold = new Src.PointerHold(cells, new Src.WarePointer(clock), clock);

        hold.Hold(ware: false, row: 3, seconds: 5);
        Frames(hold, clock, 2);

        Assert.True(cells.Active);
        Assert.Equal(3, cells.Row);
    }

    [Fact]
    public void The_hold_lets_go_when_its_time_is_up()
    {
        var clock = new Clock();
        var wares = new Src.WarePointer(clock);
        var hold = new Src.PointerHold(new Src.ItemPointer(clock), wares, clock);

        hold.Hold(ware: true, row: 1, seconds: 1);
        Frames(hold, clock, 2);

        Assert.False(hold.Holding);
        Assert.False(wares.Active);
    }

    [Fact]
    public void Without_a_hold_the_frames_report_nothing()
    {
        var clock = new Clock();
        var cells = new Src.ItemPointer(clock);
        var hold = new Src.PointerHold(cells, new Src.WarePointer(clock), clock);

        Frames(hold, clock, 1);

        Assert.False(cells.Active);
    }
}
