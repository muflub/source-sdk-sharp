using System.Collections.Immutable;

using TF2.Descent.Rules.Hero;
using TF2.Descent.Rules.Items;

namespace TF2.Descent.Server.Save;

/// <summary>An item the vendors keep for buy-back, with the price it sold for (what buying it back costs).</summary>
public sealed record SavedSale(ItemInstance Item, long SoldFor);

/// <summary>
/// An item the Lost &amp; Found holds for the hero, with where he carried it (an equipment slot, a
/// belt slot, else the backpack), so a reclaim puts it back there as a corpse's loot does.
/// </summary>
public sealed record SavedLost(ItemInstance Item, string? Equipped = null, int? Belt = null);

/// <summary>
/// One unhosted hero as the local save keeps him between runs (the user's ruling, 2026-12-06,
/// plan_descent_logic E8 as amended): the sheet (class, level, XP, attributes, skills, the bar,
/// reached depth), the Australium, the backpack, the equipment, the belt, the stash, the
/// vendors' buy-back and what waits in the Lost &amp; Found (his corpse included: a restart
/// loses its level, as a level change does). Items carry no ledger id: ids belong to one
/// process, and the ledger gives each loaded item a fresh one.
/// </summary>
public sealed record SavedHero(string Key, HeroSheet Sheet)
{
    public long Australium { get; init; }

    public ImmutableSortedDictionary<int, ItemInstance> Backpack { get; init; } = ImmutableSortedDictionary<int, ItemInstance>.Empty;

    public ImmutableSortedDictionary<string, ItemInstance> Equipped { get; init; } =
        ImmutableSortedDictionary<string, ItemInstance>.Empty.WithComparers(StringComparer.Ordinal);

    public ImmutableSortedDictionary<int, ItemInstance> Belt { get; init; } = ImmutableSortedDictionary<int, ItemInstance>.Empty;

    public ImmutableSortedDictionary<int, ItemInstance> Stash { get; init; } = ImmutableSortedDictionary<int, ItemInstance>.Empty;

    /// <summary>The vendors' buy-back, oldest first, as the inventory keeps it.</summary>
    public ImmutableList<SavedSale> BuyBack { get; init; } = ImmutableList<SavedSale>.Empty;

    /// <summary>What the Lost &amp; Found holds of his, in the order a reclaim takes it.</summary>
    public ImmutableList<SavedLost> LostAndFound { get; init; } = ImmutableList<SavedLost>.Empty;
}

/// <summary>
/// Where an unhosted hero is loaded from (the user's ruling, 2026-12-06): the local save, read
/// once a hero, which the sheets (<see cref="Hero.HeroSheets"/>) and the in-memory ledger
/// (<see cref="Items.InMemoryItemLedger"/>) both start a hero from. Hosted play never asks: the
/// hosting service is the record.
/// </summary>
public interface IHeroSaves
{
    /// <summary>
    /// The hero saved under <paramref name="key"/> (<see cref="Items.HeroKeys.Unhosted"/>); null
    /// for none, a fresh start, or a save that could not be read (kept aside and said).
    /// </summary>
    SavedHero? Saved(string key);
}

/// <summary>No save: every hero is new (a test's ledger or sheets, built with none).</summary>
public sealed class NoHeroSaves : IHeroSaves
{
    public SavedHero? Saved(string key) => null;
}
