using SourceSharp.Host.Contracts;
using TF2.Descent.Rules;
using TF2.Descent.Rules.Hero;
using TF2.Descent.Rules.Loot;
using Xunit;

namespace TF2.Descent.Tests.Items;

/// <summary>
/// The Host.Contracts 1.4 kill roll of the Descent rules module (plan_descent_logic X1): one seat's
/// roll of a kill with the roller's magic find (Scavenger's <c>item_drop_pct</c>), asked through
/// the contract as the host replays it, and the same rule the game rolls each seat by.
/// </summary>
public sealed class Contract14RulesFacts
{
    private static readonly TF2DescentRules R = ItemFixtures.NewRules();

    private static IGameRules Contract => R;

    private const ulong Seed = 0xC0FFEE;
    private const int Depth = 4;

    private static HeroSheet Hero(int scavenger = 0)
    {
        var hero = R.Heroes.New("soldier", "ann");
        return scavenger > 0 ? hero with { SkillRanks = hero.SkillRanks.SetItem("scavenger", scavenger) } : hero;
    }

    private static CharacterSheet Sheet(int scavenger = 0) => R.SheetCodec.Write(Hero(scavenger));

    [Fact]
    public void A_heros_magic_find_is_six_percent_a_scavenger_rank()
    {
        Assert.Equal((0d, 30d), (R.ItemDropPct(Hero()), R.ItemDropPct(Hero(scavenger: 5))));
    }

    [Fact]
    public void Without_magic_find_the_sheets_roll_is_the_10_roll()
    {
        var sheet = Sheet();
        for (uint k = 0; k < 400; k++)
            Assert.Equal(Contract.KillRoll(Seed, k, "pyro", Depth, 2), Contract.KillRoll(Seed, k, "pyro", Depth, 2, sheet));
    }

    [Fact]
    public void A_scavengers_roll_drops_an_item_where_the_10_roll_does_not()
    {
        var sheet = Sheet(scavenger: 5);
        var found = Enumerable.Range(0, 4000).Select(k => (uint)k)
            .Count(k => !Contract.KillRoll(Seed, k, "pyro", Depth, 1).Drop && Contract.KillRoll(Seed, k, "pyro", Depth, 1, sheet).Drop);
        Assert.True(found > 0, "Scavenger 5 never turned a kill without an item into one with an item in 4,000 kills");
    }

    [Fact]
    public void The_contracts_roll_is_the_games_seat_roll_with_the_rollers_find()
    {
        var hero = Hero(scavenger: 3);
        var sheet = R.SheetCodec.Write(hero);
        for (uint k = 0; k < 400; k++)
        {
            var seat = R.SeatRoll(Seed, k, "pyro", Depth, 2, hero);
            Assert.Equal(seat, R.Loot.RollWithFind(Seed, k, "pyro", Depth, 2, 18, R.Salt));
            Assert.Equal(LootRules.ToContract(seat), Contract.KillRoll(Seed, k, "pyro", Depth, 2, sheet));
        }
    }

    [Fact]
    public void A_seat_roll_without_a_sheet_is_the_plain_roll()
    {
        for (uint k = 0; k < 400; k++)
            Assert.Equal(R.Loot.Roll(Seed, k, "pyro", Depth, 2, R.Salt), R.SeatRoll(Seed, k, "pyro", Depth, 2, null));
    }
}
