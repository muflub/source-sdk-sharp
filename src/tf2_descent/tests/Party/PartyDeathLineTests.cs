using TF2.Descent.Server.Party;

using Xunit;

namespace TF2.Descent.Tests.Party;

/// <summary>
/// The party's death line (plan_descent_death §5): when a hero dies, his party's other members on this server are
/// told, naming him by his player name as every party notice does; a hero outside the party, and the dead hero
/// himself, are not.
/// </summary>
public sealed class PartyDeathLineTests
{
    private static PartyKit Partied()
    {
        var kit = new PartyKit(1, 2, 3);
        Assert.True(kit.Parties.Make([PartyKit.Hero(1), PartyKit.Hero(2)]).Result.Ok);
        return kit;
    }

    [Fact]
    public void A_party_mate_here_is_told_by_the_dead_heros_player_name()
    {
        var kit = Partied();
        int before = kit.NoticesTo(2).Count;

        kit.Notices.Died(1, PartyKit.Hero(1));

        Assert.Equal([$"{PartyNotices.DiedToken} [Name1]"], kit.NoticesTo(2).Skip(before));
    }

    [Fact]
    public void A_hero_outside_the_party_is_not_told()
    {
        var kit = Partied();
        int mate = kit.NoticesTo(2).Count, stranger = kit.NoticesTo(3).Count, all = kit.NoticesTo(0).Count;

        kit.Notices.Died(1, PartyKit.Hero(1));

        Assert.True(kit.NoticesTo(2).Count > mate, "the stimulus: the mate is told");
        Assert.Equal((stranger, all), (kit.NoticesTo(3).Count, kit.NoticesTo(0).Count));
    }

    [Fact]
    public void The_dead_hero_is_not_told_his_own_death_by_the_party()
    {
        var kit = Partied();
        int before = kit.NoticesTo(1).Count;

        kit.Notices.Died(1, PartyKit.Hero(1));

        Assert.Equal(before, kit.NoticesTo(1).Count);
    }
}
