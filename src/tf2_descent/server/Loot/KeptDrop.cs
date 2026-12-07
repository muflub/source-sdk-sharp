using SourceSharp.Abi;

using TF2.Descent.Server.Items;

namespace TF2.Descent.Server.Loot;

/// <summary>
/// A drop left lying on a level its heroes left (plan_descent_logic L27): where it lies, each seat's
/// hero, item and Australium as they were left (owned by no client: a hero's client takes his seats
/// again when it comes back), and the kill's pile while it lay there.
/// </summary>
public sealed record KeptDrop(Vector At, IReadOnlyList<LootShare> Shares, AustraliumPile? Pile)
{
    /// <summary>What <paramref name="drop"/> keeps; null for one with nothing left on it.</summary>
    public static KeptDrop? Of(FloorDrop drop)
    {
        if (drop.Empty)
            return null;
        var pile = drop.Pile is { Australium: > 0 } p ? new AustraliumPile(p.Id, p.Australium, p.Killer) : null;
        return new KeptDrop(drop.Position, [.. drop.Seats.Select(s => new LootShare(s.Hero, 0, s.Item, s.Australium))], pile);
    }
}
