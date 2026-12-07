using System.Globalization;

using SourceSharp.Tests;
using TF2.Descent.Rules.Inventory;
using TF2.Descent.Server.OwnerViews;
using TF2.Descent.Shared;
using TF2.Descent.Tests.Gear;

using Xunit;

namespace TF2.Descent.Tests.OwnerViews;

/// <summary>
/// The sheet with a change applied, to its owner: <c>tf2_descent_sheet_preview</c> answered by
/// the rules' preview over the hero's live sheet, worn items and contributions.
/// </summary>
public sealed class OwnerSheetPreviewsTests
{
    private const string Schema = "reads the shipped TF2 schema: the Steam install under bin/<config>/content, which a runner has not";

    private static int Attributes(OwnerRig rig) => rig.Rules.Content.Attributes.Count;

    private static int Row(OwnerRig rig, int scalar) => PreviewRows.Scalar(Attributes(rig), scalar);

    private static int AttributeRow(OwnerRig rig, string id) => rig.Rules.Content.Attributes.Rows.ToList().FindIndex(a => a.Id == id);

    private static string Cell(int cell) => PreviewRows.Backpack + ":" + cell.ToString(CultureInfo.InvariantCulture);

    [NotOnCiFact(Schema)]
    public void A_hat_into_the_empty_hat_slot_previews_its_armour_and_names_the_slot()
    {
        var rig = new OwnerRig();
        int cell = rig.Gear.Give(EquipmentRig.Item("cap"));

        Assert.True(rig.Preview(7, PreviewRows.None, Cell(cell)));

        var p = rig.Of<SheetPreviewNumbers>().Single().View();
        Assert.Equal(7u, p.Serial);
        Assert.Equal("", p.Refusal);
        Assert.Equal(rig.Rules.Content.InventorySettings.Equipment.ToList().FindIndex(s => s.Id == "hat"), p.Slot);
        Assert.Equal(p.Before[Row(rig, PreviewRows.Armour)] + 6, p.After[Row(rig, PreviewRows.Armour)]);
    }

    [NotOnCiFact(Schema)]
    public void Before_is_the_sheet_the_owner_was_sent()
    {
        var rig = new OwnerRig();
        var sheet = rig.Sheet.Of(rig.Hero)!.Value;

        rig.Preview(1, PreviewRows.None, PreviewRows.None);

        var p = rig.Of<SheetPreviewNumbers>().Single().View();
        Assert.Equal(sheet.NowTenths.Select(v => (int)v), p.Before.Take(Attributes(rig)));
        Assert.Equal(sheet.Armour, p.Before[Row(rig, PreviewRows.Armour)]);
        Assert.Equal(sheet.CritTenths, p.Before[Row(rig, PreviewRows.CritTenths)]);
        Assert.Equal(rig.Hero.Stats!.MaxLife, p.Before[Row(rig, PreviewRows.LifeMax)], 0.5);
        Assert.Equal(p.Before, p.After);
    }

    [NotOnCiFact(Schema)]
    public void Staged_points_preview_the_attribute_and_the_damage_they_buy()
    {
        var rig = new OwnerRig();
        rig.Level(5);
        Assert.True(rig.Hero.Sheet!.AttributePoints >= 4);

        rig.Preview(2, "aim:2,aim:2", PreviewRows.None);

        var p = rig.Of<SheetPreviewNumbers>().Single().View();
        Assert.Equal("", p.Refusal);
        Assert.Equal(p.Before[AttributeRow(rig, "aim")] + 40, p.After[AttributeRow(rig, "aim")]);
        Assert.True(p.After[Row(rig, PreviewRows.DamageMax)] > p.Before[Row(rig, PreviewRows.DamageMax)], "aim is projectile damage");
    }

    [NotOnCiFact(Schema)]
    public void Staged_points_preview_the_totals_of_what_a_point_buys()
    {
        var rig = new OwnerRig();
        rig.Level(5);
        int bullet = rig.Previews.Stats.ToList().IndexOf("damage_bullet_pct");
        Assert.True(bullet >= 0);

        rig.Preview(2, "aim:3", PreviewRows.None);

        var p = rig.Of<SheetPreviewNumbers>().Single().View();
        Assert.Equal(rig.Previews.Stats.Count, p.StatsBefore.Count);
        Assert.Equal(p.StatsBefore[bullet] + 30, p.StatsAfter[bullet]);       // aim: +1 % bullet damage a point, in tenths
    }

    [NotOnCiFact(Schema)]
    public void An_item_the_hero_fails_previews_the_rules_refusal_and_no_change()
    {
        var rig = new OwnerRig();
        rig.Level(6);   // the Direct Hit's level, not its aim 30
        int cell = rig.Gear.Give(EquipmentRig.Item("direct_hit"));

        rig.Preview(3, PreviewRows.None, Cell(cell));

        var p = rig.Of<SheetPreviewNumbers>().Single().View();
        Assert.Equal(InventoryRefusals.Requirement, p.Refusal);
        Assert.Equal(p.Before, p.After);
    }

    [NotOnCiFact(Schema)]
    public void A_cell_with_nothing_in_it_is_refused_as_no_item()
    {
        var rig = new OwnerRig();

        rig.Preview(4, PreviewRows.None, Cell(99));

        Assert.Equal(InventoryRefusals.NoItem, rig.Of<SheetPreviewNumbers>().Single().View().Refusal);
    }

    [NotOnCiFact(Schema)]
    public void A_weapon_previews_its_own_range_against_the_slots_weapon()
    {
        var rig = new OwnerRig();
        rig.Damage.Range = (1, 2);           // the weapon in hand: not what a weapon's preview reads
        rig.Damage.ItemRange = (60, 150);
        int cell = rig.Gear.Give(EquipmentRig.Item("rocket_launcher"));

        rig.Preview(5, PreviewRows.None, Cell(cell));

        var p = rig.Of<SheetPreviewNumbers>().Single().View();
        Assert.Equal("", p.Refusal);
        Assert.True(p.Before[Row(rig, PreviewRows.DamageMin)] >= 60);
        Assert.True(p.After[Row(rig, PreviewRows.DamageMax)] >= 150);
    }

    [NotOnCiFact(Schema)]
    public void A_worn_item_previews_taking_it_off()
    {
        var rig = new OwnerRig();
        int cell = rig.Gear.Give(EquipmentRig.Item("cap"));
        Assert.True(rig.Gear.Equip(cell, "hat").Ok);
        int hat = rig.Rules.Content.InventorySettings.Equipment.ToList().FindIndex(s => s.Id == "hat");

        rig.Preview(8, PreviewRows.None, PreviewRows.Equipped + ":" + hat.ToString(CultureInfo.InvariantCulture));

        var p = rig.Of<SheetPreviewNumbers>().Single().View();
        Assert.Equal("", p.Refusal);
        Assert.Equal(hat, p.Slot);
        Assert.Equal(p.Before[Row(rig, PreviewRows.Armour)] - 6, p.After[Row(rig, PreviewRows.Armour)]);
    }

    [NotOnCiFact(Schema)]
    public void An_empty_slot_taken_off_is_refused_as_no_item()
    {
        var rig = new OwnerRig();
        int hat = rig.Rules.Content.InventorySettings.Equipment.ToList().FindIndex(s => s.Id == "hat");

        rig.Preview(9, PreviewRows.None, PreviewRows.Equipped + ":" + hat.ToString(CultureInfo.InvariantCulture));

        Assert.Equal(InventoryRefusals.NoItem, rig.Of<SheetPreviewNumbers>().Single().View().Refusal);
    }

    [NotOnCiFact(Schema)]
    public void A_skill_previews_its_next_rank_and_its_own_numbers_now_and_then()
    {
        var rig = new OwnerRig();
        var stats = rig.Rules.Skills.Skill("marksmanship");
        int weapon = TF2.Descent.Rules.Skills.SkillRules.StatsOf(stats).ToList().IndexOf("damage_weapon_pct");

        rig.Preview(10, PreviewRows.None, PreviewRows.Skill + ":marksmanship");

        var p = rig.Of<SheetPreviewNumbers>().Single().View();
        Assert.Equal("", p.Refusal);
        Assert.Equal(0, p.SkillBefore[PreviewRows.SkillStats + weapon]);     // rank 0: nothing
        Assert.Equal(50, p.SkillAfter[PreviewRows.SkillStats + weapon]);     // rank 1: +5 %, in tenths
    }

    [NotOnCiFact(Schema)]
    public void A_ware_is_previewed_by_its_stock_id()
    {
        var rig = new OwnerRig();
        rig.Wares.Stock[41] = EquipmentRig.Item("cap");

        rig.Preview(6, PreviewRows.None, PreviewRows.Ware + ":41");

        var p = rig.Of<SheetPreviewNumbers>().Single().View();
        Assert.Equal(p.Before[Row(rig, PreviewRows.Armour)] + 6, p.After[Row(rig, PreviewRows.Armour)]);
    }

    [NotOnCiFact(Schema)]
    public void Another_command_passes_on()
    {
        var rig = new OwnerRig();

        Assert.False(rig.Previews.Handle(OwnerRig.Player, OwnerClientCommands.Equip, ["1"]));
        Assert.Empty(rig.Of<SheetPreviewNumbers>());
    }

    [Fact]
    public void Staged_words_add_up_per_attribute_and_refuse_garbage()
    {
        Assert.Equal(new Dictionary<string, int> { ["aim"] = 4, ["grit"] = 1 }, OwnerSheetPreviews.Staged("aim:3,grit:1,aim:1"));
        Assert.Empty(OwnerSheetPreviews.Staged(PreviewRows.None)!);
        Assert.Null(OwnerSheetPreviews.Staged("aim"));
    }

    [Fact]
    public void A_full_preview_fits_one_user_message()
    {
        var full = new SheetPreviewNumbers
        {
            Refusal = "backpack_full",
            Before = new short[PreviewRows.MaxRows],
            After = new short[PreviewRows.MaxRows],
            StatsBefore = new short[PreviewRows.MaxStats],
            StatsAfter = new short[PreviewRows.MaxStats],
            SkillBefore = new short[PreviewRows.MaxSkillRows],
            SkillAfter = new short[PreviewRows.MaxSkillRows],
        };
        Span<byte> buffer = stackalloc byte[512];
        int n = full.Write(buffer);
        Assert.InRange(n, 1, SourceSharp.Abi.UserMessageSender.MaxPayloadBytes);
    }
}
