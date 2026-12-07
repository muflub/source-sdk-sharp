using System.Globalization;

using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;

using TF2.Descent.Rules;
using TF2.Descent.Rules.Hero;
using TF2.Descent.Rules.Inventory;
using TF2.Descent.Server.Gear;
using TF2.Descent.Server.Hero;
using TF2.Descent.Server.Items;
using TF2.Descent.Server.Town;
using TF2.Descent.Shared;

using ItemInstance = TF2.Descent.Rules.Items.ItemInstance;

namespace TF2.Descent.Server.OwnerViews;

/// <summary>
/// THE SHEET WITH A CHANGE APPLIED, TO ITS OWNER: the answer to
/// <c>tf2_descent_sheet_preview &lt;serial&gt; &lt;staged&gt; &lt;item&gt;</c>, where
/// <c>staged</c> is <c>-</c> or <c>attribute:count</c> pairs joined by commas (the sheet's
/// staged points) and <c>item</c> is <c>-</c>, <c>backpack:&lt;cell&gt;</c>,
/// <c>stash:&lt;cell&gt;</c> or <c>ware:&lt;stock id&gt;</c> (the item under the pointer).
/// The numbers are the rules' (<see cref="SheetPreviews.Preview"/>) over the hero's live
/// sheet, his worn items and every non-item contribution the live sheet reads; the damage
/// range is the weapon in hand's read with the previewed stats, or for a weapon previewed
/// into its slot, that slot's weapon before against the previewed one after
/// (<see cref="IHeroWeaponDamage"/>). Sent to the asker alone, as <see cref="SheetPreviewNumbers"/>.
/// </summary>
[SideService(Side.Server)]
public sealed class OwnerSheetPreviews(
    IUserMessageSender sender,
    Heroes heroes,
    HeroEquipment equipment,
    IItemLedger ledger,
    IHooks<IHeroContributionSource> contributions,
    IHeroWeaponDamage weapons,
    IWareItems wares,
    IEngineEntities entities,
    TF2DescentRules rules)
    : IClientCommandHook, IOrderedHook
{
    /// <summary>In TF2 Descent's owner-views block (UI3).</summary>
    public const int Order = ModStages.First + 1135;

    public int HookOrder => Order;

    private uint? _fingerprint;

    private uint Fingerprint => _fingerprint ??= ContentKeys.Fingerprint(rules.Content);

    public bool Handle(EntityHandle player, string command, ReadOnlySpan<string> args)
    {
        if (command != PreviewRows.Command)
            return false;
        int index = entities.GetIndex(player);
        if (heroes.Of(index) is not { } hero)
            return false;
        if (args.Length < 3 || !uint.TryParse(args[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint serial)
            || Staged(args[1]) is not { } staged)
            return true;
        _ = Answer(hero, serial, staged, args[2]);
        return true;
    }

    /// <summary>The staged words as attribute counts; null for words that do not parse.</summary>
    public static Dictionary<string, int>? Staged(string words)
    {
        var staged = new Dictionary<string, int>(StringComparer.Ordinal);
        if (words == PreviewRows.None)
            return staged;
        foreach (var pair in words.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = pair.IndexOf(':');
            if (colon <= 0 || !int.TryParse(pair.AsSpan(colon + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int count))
                return null;
            string attribute = pair[..colon];
            staged[attribute] = staged.GetValueOrDefault(attribute) + count;
        }
        return staged;
    }

    private async Task Answer(HeroComponent hero, uint serial, Dictionary<string, int> staged, string itemWords)
    {
        (ItemInstance? item, bool missing) = await ItemOf(hero.PlayerIndex, itemWords);
        if (Of(hero, serial, staged, item, missing) is { } numbers)
            sender.Send(numbers, hero.PlayerIndex);
    }

    /// <summary>The item the words name; missing when they name one that is not there.</summary>
    private async Task<(ItemInstance? Item, bool Missing)> ItemOf(int player, string words)
    {
        if (words == PreviewRows.None)
            return (null, false);
        int colon = words.IndexOf(':');
        if (colon <= 0 || !long.TryParse(words.AsSpan(colon + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out long at))
            return (null, true);
        var h = equipment.HeroOf(player) is { } key ? ledger.Find(key) : null;
        ItemInstance? item = words[..colon] switch
        {
            PreviewRows.Backpack => h?.Inventory.Backpack.GetValueOrDefault((int)at)?.Item,
            PreviewRows.Stash => h?.Stash.Slots.GetValueOrDefault((int)at)?.Item,
            PreviewRows.Ware => await wares.WareOf(player, at),
            _ => null,
        };
        return (item, item is null);
    }

    /// <summary>
    /// The preview of <paramref name="hero"/> with <paramref name="staged"/> spent and <paramref name="item"/>
    /// equipped; null with no sheet or stats. A missing item is refused as <see cref="InventoryRefusals.NoItem"/>.
    /// </summary>
    public SheetPreviewNumbers? Of(HeroComponent hero, uint serial, IReadOnlyDictionary<string, int> staged,
                                   ItemInstance? item, bool missing = false)
    {
        if (hero.Sheet is not { } sheet || hero.Stats is null)
            return null;
        var key = equipment.HeroOf(hero.PlayerIndex);
        var worn = key is not null && ledger.Find(key) is { } h
            ? h.Inventory.Equipped
            : System.Collections.Immutable.ImmutableSortedDictionary<string, Held>.Empty;
        var others = hero.PlayerIndex > 0
            ? contributions.All.SelectMany(c => c.ContributionsOf(hero.PlayerIndex, sheet)).ToList()
            : [];

        var p = rules.Previews.Preview(sheet, worn, others, new SheetChange { Staged = staged, Equip = missing ? null : item });
        string refusal = missing ? InventoryRefusals.NoItem : p.Refusal ?? "";

        var (beforeRange, afterRange) = Ranges(hero, p, worn, item);
        var slots = rules.Content.InventorySettings.Equipment;
        int slot = p.Slot is null ? -1 : slots.ToList().FindIndex(s => s.Id == p.Slot);
        return new SheetPreviewNumbers
        {
            Fingerprint = Fingerprint,
            Serial = serial,
            Refusal = refusal,
            Slot = slot < 0 ? PreviewRows.NoSlot : (byte)slot,
            Before = Rows(p.Before, beforeRange),
            After = Rows(refusal.Length > 0 ? p.Before : p.After, refusal.Length > 0 ? beforeRange : afterRange),
            StatsBefore = Totals(p.Before),
            StatsAfter = Totals(refusal.Length > 0 ? p.Before : p.After),
        };
    }

    /// <summary>The damage range before and after: the slot's weapons for a weapon equipped, else the weapon in hand's.</summary>
    private ((int, int)?, (int, int)?) Ranges(HeroComponent hero, SheetPreview p, IReadOnlyDictionary<string, Held> worn, ItemInstance? item)
    {
        if (item is not null && p.Slot is { } slot && !p.Refused
            && rules.Content.ItemBases.TryGet(item.BaseId, out var b) && b.Kind == TF2.Descent.Rules.Items.ItemKinds.Weapon)
        {
            var before = worn.TryGetValue(slot, out var held) && equipment.TFItemOf(held.Id, held.Item, p.GearBefore, slot) is { } was
                ? weapons.RangeOf(hero, was, p.Before)
                : null;
            var after = equipment.TFItemOf(0, item, p.GearAfter, slot) is { } will ? weapons.RangeOf(hero, will, p.After) : null;
            return (before, after);
        }
        return (weapons.RangeOf(hero, p.Before), weapons.RangeOf(hero, p.After));
    }

    private List<string>? _stats;

    /// <summary>The stats whose totals a preview carries (<see cref="PreviewRows.Stats"/>).</summary>
    public IReadOnlyList<string> Stats => _stats ??= PreviewRows.Stats(rules.Content.Attributes.Rows.Select(a => a.PerPoint.Select(p => p.Stat)));

    private short[] Totals(HeroStats stats) => [.. Stats.Select(s => SheetNumbers.Short(stats.Total(s) * 10))];

    private short[] Rows(HeroStats stats, (int Min, int Max)? range)
    {
        var content = rules.Content;
        var rows = new List<short>();
        foreach (var a in content.Attributes.Rows.Take(SheetNumbers.MaxRows))
            rows.Add(SheetNumbers.Short(stats.Now(a.Id) * 10));
        rows.Add(SheetNumbers.Short(HeroNetState.Whole(stats.MaxLife)));
        rows.Add(SheetNumbers.Short(HeroNetState.Whole(stats.MaxMana)));
        rows.Add(SheetNumbers.Short(stats.Armour));
        rows.Add(SheetNumbers.Short(stats.CritChance * 1000));
        rows.Add(SheetNumbers.Short(range?.Min ?? 0));
        rows.Add(SheetNumbers.Short(range?.Max ?? 0));
        foreach (var t in content.DamageTypes.Rows.Take(SheetNumbers.MaxRows))
            rows.Add(SheetNumbers.Short(stats.Resist(t.Id) * 100));
        return [.. rows.Take(PreviewRows.MaxRows)];
    }
}
