using SourceSharp.Host.Contracts;
using TF2.Descent.Rules;
using TF2.Descent.Rules.Loot;
using Xunit;

namespace TF2.Descent.Tests.Items;

/// <summary>
/// The Host.Contracts 1.4.1 kill potion of the Descent rules module: the potion one seat's roll of a kill
/// gave instead of an item, as the item the host mints for a hosted kill.
/// </summary>
public sealed class Contract141RulesFacts
{
    private static readonly TF2DescentRules R = ItemFixtures.NewRules();

    private static IGameRules Contract => R;

    private const ulong Seed = 0xC0FFEE;
    private const int Depth = 4;

    private static readonly CharacterSheet Sheet = R.SheetCodec.Write(R.Heroes.New("soldier", "ann"));

    private static uint First(Func<KillLoot, bool> match)
    {
        var hero = R.SheetCodec.Read(Sheet);
        for (uint k = 0; k < 4000; k++)
            if (match(R.SeatRoll(Seed, k, "pyro", Depth, 1, hero)))
                return k;
        throw new InvalidOperationException("no such kill in 4,000");
    }

    [Fact]
    public void A_potion_roll_gives_its_potion_as_the_item_to_mint()
    {
        uint kill = First(l => l.Outcome == LootOutcome.Potion);
        var rolled = R.SeatRoll(Seed, kill, "pyro", Depth, 1, R.SheetCodec.Read(Sheet));

        var item = Contract.KillPotion(Seed, kill, "pyro", Depth, 1, Sheet);

        Assert.NotNull(item);
        Assert.Equal(rolled.Potion, item.BaseType);
    }

    [Fact]
    public void A_roll_that_gave_no_potion_gives_nothing_to_mint()
    {
        uint kill = First(l => l.Outcome != LootOutcome.Potion);

        Assert.Null(Contract.KillPotion(Seed, kill, "pyro", Depth, 1, Sheet));
    }

    [Fact]
    public void The_host_replays_the_same_potion_item()
    {
        uint kill = First(l => l.Outcome == LootOutcome.Potion);

        var once = Contract.KillPotion(Seed, kill, "pyro", Depth, 1, Sheet)!;
        var again = Contract.KillPotion(Seed, kill, "pyro", Depth, 1, Sheet)!;

        Assert.Equal(once.Seed, again.Seed);
        Assert.Equal(once.Instance, again.Instance);
    }
}
