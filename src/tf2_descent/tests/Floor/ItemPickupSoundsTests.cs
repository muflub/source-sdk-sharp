using SourceSharp.Abi;
using SourceSharp.Tests;

using TF2.Descent.Rules.Items;
using TF2.Descent.Server.Loot;

using Xunit;

namespace TF2.Descent.Tests.Floor;

/// <summary>
/// Which sound an item taken from the floor plays (plan_descent_logic L32): the
/// item schema's <c>mouse_pressed_sound</c> for the base's TF item, else for the
/// stock item its icon is, else its kind's, else the schema's default.
/// </summary>
public sealed class ItemPickupSoundsTests
{
    private static ItemPickupSounds Small() => PickupSoundFixtures.Over(RecordingEngine.Default(), LootRig.Rules);

    [Fact]
    public void A_base_plays_the_sound_its_TF_item_names()
    {
        Assert.Equal(PickupSoundFixtures.ShovelSound, Small().Of("shovel"));
    }

    [Fact]
    public void A_base_with_no_TF_item_plays_the_sound_of_the_stock_item_its_icon_is()
    {
        Assert.Equal(PickupSoundFixtures.PotSound, Small().Of("helmet"));
    }

    [Fact]
    public void A_base_whose_TF_item_names_no_sound_plays_its_kind_s()
    {
        Assert.Equal("ui/item_bottle_pickup.wav", Small().Of("health_small"));
    }

    [Fact]
    public void A_base_whose_TF_item_the_schema_lacks_plays_its_kind_s()
    {
        Assert.Equal("ui/item_metal_weapon_pickup.wav", Small().Of("rocket_launcher"));
    }

    [Fact]
    public void A_base_the_rules_do_not_hold_plays_the_default()
    {
        Assert.Equal(ItemPickupSounds.Default, Small().Of("no_such_base"));
    }

    [Fact]
    public void Every_kind_names_a_sound()
    {
        foreach (string kind in new[] { ItemKinds.Weapon, ItemKinds.Armour, ItemKinds.Potion, ItemKinds.Metal, ItemKinds.Consumable, ItemKinds.Crate })
            Assert.StartsWith("ui/item_", ItemPickupSounds.OfKind(kind));
        Assert.Null(ItemPickupSounds.OfKind("no_such_kind"));
    }

    [Fact]
    public void All_holds_each_sound_once_with_the_default()
    {
        var all = Small().All();

        Assert.Equal(all.Count, all.Distinct(StringComparer.Ordinal).Count());
        Assert.Contains(ItemPickupSounds.Default, all);
        Assert.Contains(PickupSoundFixtures.ShovelSound, all);
        Assert.Contains(PickupSoundFixtures.PotSound, all);
        Assert.Contains("ui/item_crate_pickup.wav", all);
    }

    /// <summary>From the taker where he stands, fading with distance (SNDLVL_NORM), so those near hear it and the far do not.</summary>
    [Fact]
    public void Playing_sends_the_sound_from_where_the_taker_stands_at_the_normal_level()
    {
        var engine = RecordingEngine.Default();
        engine.Returns("Entities.IsValid", true);
        engine.Returns("Entities.GetOrigin", new Vector(10, 20, 30));
        var sounds = PickupSoundFixtures.Over(engine, LootRig.Rules);

        sounds.Play(7, "shovel");

        var played = Assert.Single(engine.Calls, c => c.Member == "Sound.EmitAmbientSound");
        Assert.Equal(7, played.ArgAs<int>(0));
        Assert.Equal(new Vector(10, 20, 30), played.ArgAs<Vector>(1));
        Assert.Equal(PickupSoundFixtures.ShovelSound, played.ArgAs<string>(2));
        Assert.Equal(1f, played.ArgAs<float>(3));
        Assert.Equal(75, played.ArgAs<int>(4));
        Assert.Equal(100, played.ArgAs<int>(6));
        Assert.Equal(1, sounds.Heard);
    }

    [Fact]
    public void Playing_for_a_slot_with_no_player_plays_nothing()
    {
        var engine = RecordingEngine.Default();
        var sounds = PickupSoundFixtures.Over(engine, LootRig.Rules);
        engine.Returns("Players.GetHandle", EntityHandle.None);

        sounds.Play(7, "shovel");

        Assert.DoesNotContain(engine.Calls, c => c.Member == "Sound.EmitAmbientSound");
        Assert.Equal(0, sounds.Heard);
    }

    /// <summary>
    /// The sound per kind over TF's shipped schema: a weapon, an armour piece, a
    /// potion, metal, a tome and a crate each play what its stock item plays when
    /// picked up in the backpack; the fists name none and play the weapon kind's.
    /// </summary>
    [NotOnCiTheory("reads the shipped TF2 schema: the Steam install under bin/<config>/content, which a runner has not")]
    [InlineData("rocket_launcher", "ui/item_heavy_gun_pickup.wav")]
    [InlineData("shovel", "ui/item_shovel_pickup.wav")]
    [InlineData("knife", "ui/item_knife_small_pickup.wav")]
    [InlineData("fists", "ui/item_metal_weapon_pickup.wav")]
    [InlineData("helmet", "ui/item_metal_pot_pickup.wav")]
    [InlineData("cap", "ui/item_hat_pickup.wav")]
    [InlineData("medal", "ui/item_metal_tiny_pickup.wav")]
    [InlineData("health_small", "ui/item_sandwich_drop.wav")]
    [InlineData("mana_small", "ui/item_soda_can_pickup.wav")]
    [InlineData("scrap", "ui/item_metal_scrap_pickup.wav")]
    [InlineData("tome_fireball", "ui/item_hat_pickup.wav")]
    [InlineData("dossier", "ui/item_paper_pickup.wav")]
    [InlineData("crate_armour", "ui/item_crate_pickup.wav")]
    public void Over_the_shipped_schema_a_base_plays_its_stock_item_s_sound(string baseId, string sound)
    {
        Assert.Equal(sound, PickupSoundFixtures.OverShipped(LootRig.Rules).Of(baseId));
    }

    /// <summary>Every sound an item may play is a wave TF2's sound pack holds, so none plays silence.</summary>
    [NotOnCiFact("reads the shipped TF2 schema and sound pack: the Steam install under bin/<config>/content, which a runner has not")]
    public void Every_sound_over_the_shipped_schema_is_a_wave_TF2_ships()
    {
        var packed = TF2.Descent.Tests.Ui.ItemIconFixtures.PackedFiles(TF2.Descent.Tests.Ui.ItemIconFixtures.ContentDir(), "tf2_sound_misc_dir.vpk");
        Assert.Contains("sound/ui/item_default_pickup.wav", packed);

        var all = PickupSoundFixtures.OverShipped(LootRig.Rules).All();

        Assert.True(all.Count > 10, $"only {all.Count} sounds");
        Assert.All(all, s => Assert.Contains("sound/" + s.ToLowerInvariant(), packed));
    }
}
