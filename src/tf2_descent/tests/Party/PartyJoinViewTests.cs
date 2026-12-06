using Xunit;

namespace TF2.Descent.Tests.Party;

/// <summary>
/// Hosted, a hero is a hero here only once the host's join answers, which can come after his spawn: the join sends
/// him his party and every mate here the party again, so their frames name him from his slot (seen live 2026-12-06:
/// a mate's frame kept his character id).
/// </summary>
public sealed class PartyJoinViewTests
{
    [Fact]
    public async Task A_heros_join_sends_him_and_his_mates_here_the_party()
    {
        var kit = new PartyKit(1, 2, 3);
        Assert.True((await kit.Parties.Make([PartyKit.Hero(1), PartyKit.Hero(2)])).Ok);
        int me = kit.ViewsTo(2), mate = kit.ViewsTo(1), stranger = kit.ViewsTo(3);

        kit.Sync.OnHeroJoined(2, PartyKit.Hero(2));

        Assert.Equal((me + 1, mate + 1, stranger), (kit.ViewsTo(2), kit.ViewsTo(1), kit.ViewsTo(3)));
    }
}
