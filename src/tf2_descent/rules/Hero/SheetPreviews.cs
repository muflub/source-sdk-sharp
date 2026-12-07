using TF2.Descent.Rules.Content;
using TF2.Descent.Rules.Inventory;
using TF2.Descent.Rules.Items;
using TF2.Descent.Rules.Skills;

namespace TF2.Descent.Rules.Hero;

/// <summary>
/// A change the hero has not made yet, to preview on the sheet: attribute points staged on the
/// character sheet (attribute id to count, each spent as <see cref="HeroRules.Spend"/> spends
/// it), an item equipped in the slot an equip with no slot named takes, the item worn in an
/// equipment slot taken off (the worn item tooltip's "if removed"), a skill point spent on one
/// rank of a skill as <see cref="SkillRules.Buy"/> spends it (the skill tooltip's "next rank"),
/// or a mix.
/// </summary>
public sealed record SheetChange
{
    public IReadOnlyDictionary<string, int> Staged { get; init; } = new Dictionary<string, int>(StringComparer.Ordinal);

    public ItemInstance? Equip { get; init; }

    /// <summary>The equipment slot whose item comes off; null for none.</summary>
    public string? Unequip { get; init; }

    /// <summary>The skill one more rank is bought in; null for none.</summary>
    public string? Skill { get; init; }

    public static SheetChange Spend(IReadOnlyDictionary<string, int> staged) => new() { Staged = staged };

    public static SheetChange Equipping(ItemInstance item) => new() { Equip = item };

    public static SheetChange Removing(string slot) => new() { Unequip = slot };

    public static SheetChange Learning(string skill) => new() { Skill = skill };
}

/// <summary>
/// What a <see cref="SheetChange"/> would do: the hero's stats now and with the change applied,
/// both from <see cref="HeroRules.Stats"/> over the same contributions the live sheet reads.
/// A refused change (the rules' own refusal: an equip's <see cref="InventoryRules.EquipRefusal"/>,
/// a spend's <see cref="SpendRefusal"/>) previews as no change, with the refusal named. For an
/// equip: the slot it takes, the item it would replace (null for an empty slot), and the state
/// the rules would give it there (a broken item equips and counts for nothing).
/// </summary>
public sealed record SheetPreview(
    HeroStats Before,
    HeroStats After,
    string? Refusal,
    string? Slot,
    ItemInstance? Replaced,
    EquippedState? Placed,
    HeroSheet SheetAfter,
    EquipmentResult GearBefore,
    EquipmentResult GearAfter)
{
    public bool Refused => Refusal is not null;
}

/// <summary>
/// THE SHEET WITH A CHANGE APPLIED (the item tooltip's stat deltas and the character sheet's
/// staged-point preview): one function for both, over the rules that compute the real sheet.
/// The gear resolves as the server's equipment does (<see cref="Equipment.Resolve"/> over the
/// equipped items in inventory.json's slot order, no other contribution fed to the
/// requirements); the stats are <see cref="HeroRules.Stats"/> over the hero's non-item
/// contributions (skills, buffs: the caller's) plus the gear's. Never a second formula.
/// </summary>
public sealed class SheetPreviews
{
    private readonly DescentContent _content;
    private readonly HeroRules _heroes;
    private readonly ItemRules _items;
    private readonly InventoryRules _inventory;
    private readonly SkillRules _skills;

    public SheetPreviews(DescentContent content, HeroRules heroes, ItemRules items, InventoryRules inventory, SkillRules skills)
    {
        _content = content;
        _heroes = heroes;
        _items = items;
        _inventory = inventory;
        _skills = skills;
    }

    /// <summary>
    /// The equipment slot an equip with no slot named puts an item in (the inventory's verb):
    /// the first free slot taking its base's slot, else the first; null when no slot takes it.
    /// </summary>
    public string? SlotFor(ItemInstance item, IReadOnlyDictionary<string, Held> equipped)
    {
        if (!_content.ItemBases.TryGet(item.BaseId, out var b) || !b.IsGear)
            return null;
        var slots = _content.InventorySettings.Equipment.Where(e => e.Accepts == b.Slot).ToList();
        if (slots.Count == 0)
            return null;
        return (slots.FirstOrDefault(e => !equipped.ContainsKey(e.Id)) ?? slots[0]).Id;
    }

    /// <summary>
    /// The hero's stats now and with <paramref name="change"/> applied (see the class summary).
    /// <paramref name="others"/> are the hero's contributions from anything but his items; any
    /// item contribution in it is ignored, the gear's being this function's own. With
    /// <paramref name="othersAfter"/>, the contributions are asked again of the sheet the change
    /// gives (a skill's passives at its new rank); without it the same ones count after.
    /// </summary>
    public SheetPreview Preview(HeroSheet sheet, IReadOnlyDictionary<string, Held> equipped,
                                IReadOnlyList<Contribution> others, SheetChange change,
                                Func<HeroSheet, IReadOnlyList<Contribution>>? othersAfter = null)
    {
        var rest = others.Where(c => c.Source.Kind != SourceKind.Item).ToList();
        var worn = Worn(equipped, null, null);
        var gearBefore = _items.Equipment.Resolve(sheet, worn);
        var before = _heroes.Stats(sheet, [.. rest, .. gearBefore.Contributions]);

        string? refusal = null;
        var after = sheet;
        foreach (var (attribute, count) in change.Staged)
        {
            if (count == 0)
                continue;
            var spent = _heroes.Spend(after, attribute, count);
            if (!spent.Ok)
            {
                refusal = spent.Refusal.ToString();
                break;
            }
            after = spent.Sheet;
        }
        if (refusal is null && change.Skill is { } skill)
        {
            // The next rank previews whether a point is free or not (the skill tooltip says
            // "no skill points to spend" beside it): bought as if one were; every other
            // refusal of the buy (level, prerequisite, max rank) stands.
            var bought = _skills.Buy(after.SkillPoints > 0 ? after : after with { SkillPoints = 1 }, skill);
            if (!bought.Ok)
                refusal = bought.Refusal.ToString();
            else
                after = bought.Sheet;
        }

        string? slot = null;
        ItemInstance? replaced = null;
        var wornAfter = worn;
        if (refusal is null && change.Equip is { } item)
        {
            slot = SlotFor(item, equipped);
            if (slot is null)
            {
                refusal = InventoryRefusals.WrongSlot;
            }
            else
            {
                replaced = equipped.TryGetValue(slot, out var held) ? held.Item : null;
                var others2 = worn.Where(e => e.Slot != slot).ToList();
                refusal = _inventory.EquipRefusal(after, slot, item, others2);
                if (refusal is null)
                    wornAfter = Worn(equipped, slot, item);
            }
        }
        if (refusal is null && change.Unequip is { } off)
        {
            // Taken off: the slot empties; the rest of the gear resolves without it.
            slot = off;
            replaced = equipped.TryGetValue(off, out var held) ? held.Item : null;
            if (replaced is null)
                refusal = InventoryRefusals.NoItem;
            else
                wornAfter = [.. wornAfter.Where(e => e.Slot != off)];
        }

        if (refusal is not null)
            return new SheetPreview(before, before, refusal, slot, replaced, null, sheet, gearBefore, gearBefore);

        var restAfter = othersAfter is null ? rest : [.. othersAfter(after).Where(c => c.Source.Kind != SourceKind.Item)];
        var gearAfter = _items.Equipment.Resolve(after, wornAfter);
        var stats = _heroes.Stats(after, [.. restAfter, .. gearAfter.Contributions]);
        var placed = slot is null || change.Unequip is not null ? null : gearAfter.State(slot);
        return new SheetPreview(before, stats, null, slot, replaced, placed, after, gearBefore, gearAfter);
    }

    /// <summary>The equipped items in inventory.json's slot order, <paramref name="slot"/> holding <paramref name="item"/> when given.</summary>
    private List<EquippedItem> Worn(IReadOnlyDictionary<string, Held> equipped, string? slot, ItemInstance? item)
    {
        var worn = new List<EquippedItem>();
        foreach (var s in _content.InventorySettings.Equipment)
        {
            if (s.Id == slot && item is not null)
                worn.Add(new EquippedItem(s.Id, item));
            else if (equipped.TryGetValue(s.Id, out var held))
                worn.Add(new EquippedItem(s.Id, held.Item));
        }
        return worn;
    }
}
