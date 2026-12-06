using SourceSharp.Abi;
using SourceSharp.Tests;

using TF2.Descent.Rules.Content;
using TF2.Descent.Rules.Inventory;
using TF2.Descent.Rules.Items;
using TF2.Descent.Server.Gear;
using TF2.Descent.Shared;
using TF2.Descent.Tests.Items;
using TF2.Shared.Econ;

using Xunit;

namespace TF2.Descent.Tests.Gear;

/// <summary>
/// The Unusual effects of what a hero wears, onto his networked state (plan_descent_logic §8.5;
/// L11): each equipped item's effect, in inventory.json's slot order, each once, at most the
/// wire's four; nothing from the backpack; an item taken off leaves its place zero.
/// </summary>
public sealed class HeroUnusualsTests
{
    private static readonly DescentContent Content = DescentContent.Shipped();

    private static ItemInstance Unusual(string baseId, string effect) =>
        ItemFixtures.Item(baseId, 3, 10) with { UnusualEffect = effect };

    private static HeroInventory Wearing(params (string Slot, ItemInstance Item)[] items)
    {
        var equipped = new HeroInventory().Equipped;
        long id = 1;
        foreach (var (slot, item) in items)
            equipped = equipped.SetItem(slot, new Held(id++, item));
        return new HeroInventory { Equipped = equipped };
    }

    private static List<int> Effects(HeroInventory inventory)
    {
        var effects = new List<int>();
        HeroUnusuals.EffectsOf(inventory, Content, effects);
        return effects;
    }

    private static int Index(string effect) => Content.UnusualEffects.Rows.ToList().FindIndex(r => r.Id == effect);

    [Fact]
    public void An_equipped_unusual_names_its_effect()
    {
        Assert.Equal([Index("haunted_ghosts")], Effects(Wearing(("hat", Unusual("cap", "haunted_ghosts")))));
    }

    [Fact]
    public void The_effects_go_in_the_slot_order_of_inventory_json()
    {
        // primary comes before hat in inventory.json, whatever the order they were put on.
        var effects = Effects(Wearing(("hat", Unusual("cap", "haunted_ghosts")),
                                      ("primary", Unusual("rocket_launcher", "burning_flames"))));

        Assert.Equal([Index("burning_flames"), Index("haunted_ghosts")], effects);
    }

    [Fact]
    public void Two_items_of_one_effect_name_it_once()
    {
        var effects = Effects(Wearing(("hat", Unusual("cap", "sunbeams")), ("feet", Unusual("boots", "sunbeams"))));

        Assert.Equal([Index("sunbeams")], effects);
    }

    [Fact]
    public void No_more_effects_than_the_wire_holds()
    {
        var effects = Effects(Wearing(("primary", Unusual("rocket_launcher", "burning_flames")),
                                      ("hat", Unusual("cap", "scorching_flames")),
                                      ("body", Unusual("vest", "green_energy")),
                                      ("feet", Unusual("boots", "purple_energy")),
                                      ("amulet", Unusual("medal", "sunbeams"))));

        Assert.Equal(HeroNetState.UnusualSlots, effects.Count);
        Assert.DoesNotContain(Index("sunbeams"), effects);
    }

    [Fact]
    public void A_carried_item_shows_no_effect()
    {
        var inventory = new HeroInventory
        {
            Backpack = new HeroInventory().Backpack.Add(0, new Held(1, Unusual("cap", "haunted_ghosts"))),
        };

        Assert.Empty(Effects(inventory));
    }

    [Fact]
    public void The_wire_carries_each_effect_plus_one_and_zero_after_the_last()
    {
        var state = new HeroNetState();
        state.BindLocal();
        HeroUnusuals.Write(state, [2, 5]);

        HeroUnusuals.Write(state, [2]);

        Assert.Equal([3, 0, 0, 0], Enumerable.Range(0, HeroNetState.UnusualSlots).Select(i => (int)state.Unusuals[i]));
    }

    [NotOnCiFact("reads the shipped TF2 schema: the Steam install under bin/<config>/content, which a runner has not")]
    public void An_equipped_unusual_reaches_the_heros_networked_state()
    {
        var rig = new EquipmentRig();
        int from = rig.Give(Unusual("rocket_launcher", "burning_flames"));
        Assert.True(rig.Equip(from, "primary").Ok);

        new HeroUnusuals(new Mode(), rig.Hero.Heroes, rig.Equipment).Publish(rig.HeroComponent);

        Assert.Equal(Index("burning_flames") + 1, rig.HeroComponent.State!.Unusuals[0]);
    }

    [NotOnCiFact("reads the shipped TF2 schema: the Steam install under bin/<config>/content, which a runner has not")]
    public void Every_effect_names_a_cosmetic_system_of_the_shipped_schema()
    {
        // The client places each effect's system as stock places the schema's entry for it.
        var schema = new EquipmentRig(join: false).Schema;

        foreach (var effect in Content.UnusualEffects.Rows)
            Assert.True(schema.FindAttachedParticle(effect.Particle) is { Category: AttachedParticleCategory.Cosmetic },
                        $"{effect.Id}'s {effect.Particle} is no cosmetic Unusual system of items_game.txt");
    }

    private sealed class Mode : TF2.Descent.Server.Mode.IDescentModeState
    {
        public bool Active => true;
    }
}
