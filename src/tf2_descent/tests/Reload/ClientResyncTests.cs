using SourceSharp.Abi;
using SourceSharp.Tests;
using TF2.Descent.Server.Reload;
using TF2.Descent.Shared;
using Xunit;

namespace TF2.Descent.Tests.Reload;

/// <summary>
/// After a hot reload of either side (plan_descent_logic L35) a player is sent every view again:
/// each carried player by the reloaded server, each client that asks after its own reload; the
/// reloaded client asks. Before it a client reload left the belt, inventory and map empty.
/// </summary>
public sealed class ClientResyncTests
{
    private sealed class Sender : IClientResync
    {
        public List<int> Asked { get; } = [];
        public void Resync(int playerIndex) => Asked.Add(playerIndex);
    }

    private sealed class Senders(params IClientResync[] all) : IHooks<IClientResync>
    {
        public IReadOnlyList<IClientResync> All => all;
        public void Each(string what, Action<IClientResync> call) { foreach (var s in all) call(s); }
    }

    [Fact]
    public void A_carried_player_is_sent_every_view_again_by_every_sender()
    {
        var a = new Sender();
        var b = new Sender();
        var resync = new ClientResync(new Senders(a, b), new RecordingLog());

        ((IClientLifecycle)resync).OnClientCarried(3);

        Assert.Equal([3], a.Asked);
        Assert.Equal([3], b.Asked);
    }

    [Fact]
    public void A_clients_ask_after_its_reload_is_claimed_and_answered_and_another_message_is_not()
    {
        var a = new Sender();
        var resync = new ClientResync(new Senders(a), new RecordingLog());

        Assert.True(((IClientLifecycle)resync).OnClientMessage(2, ResyncMessage.Key, []));
        Assert.False(((IClientLifecycle)resync).OnClientMessage(2, TicketReply.Key, []));

        Assert.Equal([2], a.Asked);
    }
}
