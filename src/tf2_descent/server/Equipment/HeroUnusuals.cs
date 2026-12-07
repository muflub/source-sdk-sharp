using SourceSharp.Abi;
using SourceSharp.Server;

using TF2.Descent.Rules.Content;
using TF2.Descent.Rules.Inventory;
using TF2.Descent.Server.Hero;
using TF2.Descent.Server.Items;
using TF2.Descent.Server.Mode;
using TF2.Descent.Server.OwnerViews;
using TF2.Descent.Shared;

namespace TF2.Descent.Server.Gear;

/// <summary>
/// THE UNUSUAL EFFECTS ON THE WIRE (plan_descent_logic §8.5; L11: what a hero has equipped is
/// seen by all): each frame, each hero's equipped items' Unusual effects onto his networked
/// state (<see cref="HeroNetState.Unusuals"/>), which every client holds and shows on him. The
/// effects go in inventory.json's slot order, each once (two items of one effect show one
/// system at one place), as many as the wire holds; the rest of the wire is zero. A hero with
/// no items in the ledger (or the mode off) wears none. The net state sends only what changed.
/// </summary>
[HotReload(HotReload.Transient, "the unusual effects are drawn again from the worn items at the next think")]
[SideService(Side.Server)]
public sealed class HeroUnusuals(IDescentModeState mode, Heroes heroes, HeroEquipment equipment) : IFrameLifecycle
{
    /// <summary>Beside the lamp's publish, which writes the same entity.</summary>
    public const int Order = ModStages.First + 1505;

    public int FrameOrder => Order;

    private readonly List<int> _effects = [];

    public void OnThink(float frameTime)
    {
        if (!mode.Active)
            return;
        foreach (var hero in heroes.All)
            Publish(hero);
    }

    /// <summary>The hero's equipped effects onto his state; none for a player this package does not claim.</summary>
    public void Publish(HeroComponent hero)
    {
        if (hero.State is not { } state)
            return;

        _effects.Clear();
        if (equipment.HeroOf(hero.PlayerIndex) is { } key && equipment.Ledger.Find(key) is { } held)
            EffectsOf(held.Inventory, equipment.Rules.Content, _effects);
        Write(state, _effects);
    }

    /// <summary>
    /// The Unusual effects of what <paramref name="inventory"/> has equipped, as
    /// unusual_effects.json indexes, in inventory.json's slot order, each once, at most
    /// <see cref="HeroNetState.UnusualSlots"/>.
    /// </summary>
    public static void EffectsOf(HeroInventory inventory, DescentContent content, List<int> into)
    {
        foreach (var slot in content.InventorySettings.Equipment)
        {
            if (into.Count >= HeroNetState.UnusualSlots)
                return;
            if (!inventory.Equipped.TryGetValue(slot.Id, out var item))
                continue;
            int effect = ContentKeys.IndexOf(content.UnusualEffects, item.Item.UnusualEffect);
            if (effect >= 0 && !into.Contains(effect))
                into.Add(effect);
        }
    }

    /// <summary>The effects onto the wire: each index plus one, zero past the last.</summary>
    public static void Write(HeroNetState state, IReadOnlyList<int> effects)
    {
        for (int i = 0; i < HeroNetState.UnusualSlots; i++)
            state.Unusuals[i] = i < effects.Count ? (byte)(effects[i] + 1) : (byte)0;
    }
}
