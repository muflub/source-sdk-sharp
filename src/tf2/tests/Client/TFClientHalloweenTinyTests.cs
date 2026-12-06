extern alias client;

using SourceSharp.Abi;

using Xunit;

using Cond = client::TF2.Shared.TFCond;
using Engine = client::SourceSharp.Abi.RecordingEngine;
using Hook = client::TF2.Client.Player.TFClientHalloweenTiny;

namespace TF2.Tests.Client;

/// <summary>
/// The client's copy of <c>TF_COND_HALLOWEEN_TINY</c>'s model scale (<see cref="Hook"/>): stock's client reads the
/// server's networked scale (<c>SetModelScale( 0.5f )</c>, tf_player_shared.cpp:5292, and 1 at :5402); here the client
/// sets it from the condition word it decodes, for any player.
/// </summary>
public sealed class TFClientHalloweenTinyTests
{
    private static readonly EntityHandle Somebody = new(0x0002_0005u);

    private static (Engine Engine, Hook Hook) Rig()
    {
        var engine = new Engine();
        return (engine, new Hook(engine));
    }

    [Fact]
    public void A_tiny_player_is_drawn_at_half_scale()
    {
        var (engine, hook) = Rig();

        hook.OnAdded(Somebody, Cond.HalloweenTiny);

        var call = Assert.Single(engine.AllOf("EntityRender.SetModelScale"));
        Assert.Equal((Somebody, 0.5f), (call.ArgAs<EntityHandle>(0), call.ArgAs<float>(1)));
    }

    [Fact]
    public void A_tiny_players_end_draws_him_at_full_scale()
    {
        var (engine, hook) = Rig();
        hook.OnAdded(Somebody, Cond.HalloweenTiny);

        hook.OnRemoved(Somebody, Cond.HalloweenTiny);

        Assert.Equal(1f, engine.Last("EntityRender.SetModelScale")!.Value.ArgAs<float>(1));
    }

    [Fact]
    public void Another_condition_scales_nobody()
    {
        var (engine, hook) = Rig();

        hook.OnAdded(Somebody, Cond.HalloweenGiant);
        hook.OnRemoved(Somebody, Cond.Taunting);

        Assert.Equal(0, engine.CountOf("EntityRender.SetModelScale"));
    }
}
