using System.Globalization;

using SourceSharp.Abi;

using TF2.Descent.Client.Content;
using TF2.Descent.Client.Items;
using TF2.Descent.Shared;

namespace TF2.Descent.Client.Ui;

//=============================================================================
// What the hero's windows share (plan_descent_logic UI3): the line a button
// sends the server, the pointer's last report, and the item views turned into
// the screens' shape. Nothing here decides an outcome: a button asks the
// server, and what the server decided arrives in the owner's caches.
//=============================================================================

/// <summary>A line to the server as the client's own command (forwarded: the client answers none of the hero's verbs).</summary>
public interface IDescentCommandLine
{
    void Send(string line);
}

/// <summary><see cref="IDescentCommandLine"/> through the engine's console.</summary>
[SideService(Side.Client, As = [typeof(IDescentCommandLine)])]
public sealed class EngineCommandLine(IFwdEngineClient engine) : IDescentCommandLine
{
    public void Send(string line) => engine.SubmitConsoleLine(line);
}

/// <summary>
/// The row a window's pointer last reported, for as long as the pointer stays:
/// a screen reports its hovered row every frame it is hovered, and nothing
/// when the pointer leaves, so a report older than <see cref="HoldSeconds"/>
/// has lapsed.
/// </summary>
public abstract class PointerReport(IGameClock clock)
{
    /// <summary>How long a report lasts without being made again.</summary>
    public const float HoldSeconds = 0.25f;

    private float _at = float.NegativeInfinity;

    /// <summary>The reported row (meaningful while <see cref="Active"/>).</summary>
    public int Row { get; private set; } = -1;

    /// <summary>A second number the report carries (the sheet's derived plate).</summary>
    public int Other { get; private set; } = -1;

    public bool Active => clock.Now - _at <= HoldSeconds && clock.Now >= _at;

    /// <summary>When the last report was made: of two pointers, the later one is under the mouse.</summary>
    public float ReportedAt => _at;

    public void Report(int row, int other = -1)
    {
        Row = row;
        Other = other;
        _at = clock.Now;
    }
}

/// <summary>The character sheet's pointer: the attribute row (<see cref="PointerReport.Row"/>) or derived plate (<see cref="PointerReport.Other"/>).</summary>
[SideService(Side.Client)]
public sealed class SheetPointer(IGameClock clock) : PointerReport(clock);

/// <summary>The inventory's pointer: a backpack cell, or an equipment slot as <c>-1 - slot</c>.</summary>
[SideService(Side.Client)]
public sealed class ItemPointer(IGameClock clock) : PointerReport(clock);

/// <summary>The skill tree's pointer: the card's skill (its index in the table).</summary>
[SideService(Side.Client)]
public sealed class SkillPointer(IGameClock clock) : PointerReport(clock);

/// <summary>The owner's item views in the screens' shape, named and pictured from the content the client embeds.</summary>
[HotReload(HotReload.Transient, "the screen's own state, built again from the caches as it draws; a reload closes nothing the core's windows keep")]
[SideService(Side.Client)]
public sealed class ItemViewNames(DescentCatalog catalog, ItemIcons icons)
{
    // The values as a line shows them, made once each: a tooltip asks for its lines every frame.
    private readonly Dictionary<(int Value, bool Percent), string> _shown = [];

    /// <summary>The name an item reads by: its unique's, else its base's; "" for a row the client does not have.</summary>
    public string NameOf(OwnerItemView item) =>
        DescentCatalog.At(catalog.Uniques, item.Unique)?.Name ?? DescentCatalog.At(catalog.Bases, item.Base)?.Name ?? "";

    /// <summary>The base of an item, or null for a row the client does not have.</summary>
    public CatalogBase? BaseOf(OwnerItemView item) => DescentCatalog.At(catalog.Bases, item.Base);

    /// <summary>The item as a slot or a tooltip draws it.</summary>
    public DescentItemView View(OwnerItemView item)
    {
        int rarity = Math.Clamp(item.Rarity, 0, (int)DescentRarity.Australium);
        bool negative = false;
        foreach (var (affix, _) in item.Affixes)
            negative |= DescentCatalog.At(catalog.Affixes, affix)?.Cursed == true;
        bool unusable = (item.Flags & ItemViewFlags.Unusable) != 0;
        return new DescentItemView(
            NameOf(item), (DescentRarity)rarity, item.ItemLevel, item.Identified,
            item.Durability, item.MaxDurability, item.Affixes.Count,
            HasUnusual: rarity >= (int)DescentRarity.Unusual || item.Unusual >= 0,
            Broken: (item.Flags & ItemViewFlags.Broken) != 0,
            Inactive: (item.Flags & ItemViewFlags.Inactive) != 0 || unusable,
            NegativeAffix: negative,
            Icon: icons.Of(item.Base));
    }

    /// <summary>
    /// An affix line as the tooltip prints it: the affix's name and its value, a TF
    /// multiplier as the percent it moves the number (1.08 is +8), any other stat as rolled;
    /// the stat it moves, the value signed with % for a percent stat or a multiplier (a flag,
    /// indestructible, shows no value), and whether the affix is a curse.
    /// A TF multiplier under 1 that is no curse (reload time, time between shots, spread) is a
    /// gain the stat's name words as one, as stock TF2's value_is_inverted_percentage does
    /// ("14% faster reload time"): 0.86 reads +14 "Faster reload time".
    /// </summary>
    public DescentAffixLine Line(int affix, float value)
    {
        var row = DescentCatalog.At(catalog.Affixes, affix);
        bool inverted = row is { TF: true, Cursed: false } && value < 1f;
        double shown = row is { TF: true } ? (inverted ? 1 - value : value - 1) * 100 : value;
        int rounded = (int)Math.Round(shown, MidpointRounding.AwayFromZero);
        if (row is null)
            return new DescentAffixLine("", rounded);
        bool flag = row.Stat == "indestructible";
        bool percent = row.TF || row.Stat.EndsWith("_pct", StringComparison.Ordinal);
        return new DescentAffixLine(row.Name, rounded, DescentCatalog.AffixStatToken(row.Stat),
                                    flag ? "" : Shown(rounded, percent), row.Cursed);
    }

    /// <summary>A line's value as shown: <c>+8</c>, <c>-14%</c>.</summary>
    private string Shown(int value, bool percent)
    {
        if (!_shown.TryGetValue((value, percent), out var text))
            _shown[(value, percent)] = text = Signed(value) + (percent ? "%" : "");
        return text;
    }

    /// <summary>The family's name of an item's base, "" for none.</summary>
    public string FamilyOf(OwnerItemView item) =>
        BaseOf(item) is { Family: { } family } ? catalog.Families.FirstOrDefault(f => f.Id == family)?.Name ?? "" : "";

    /// <summary>The unusual effect's name, "" for none or hidden.</summary>
    public string EffectOf(OwnerItemView item) => DescentCatalog.At(catalog.UnusualEffects, item.Unusual)?.Name ?? "";

    /// <summary>
    /// The tooltip's requirement line: the first requirement the server says is unmet
    /// (the level first, then the base's attributes in order), else the first there is;
    /// "" for a base with none. Met is the server's word (the view's unmet bits).
    /// </summary>
    public (string Token, bool Met) Requirement(OwnerItemView item)
    {
        if (BaseOf(item) is not { } b)
            return ("", true);
        bool levelUnmet = (item.Unmet & 1) != 0;
        if (levelUnmet && b.Level > 1)
            return (DescentCatalog.LevelRequirementToken(b.Level), false);
        for (int k = 0; k < b.Requires.Count; k++)
            if ((item.Unmet & (1 << (k + 1))) != 0)
                return (DescentCatalog.RequirementToken(b.Requires[k].Attribute, b.Requires[k].Min), false);
        if (b.Requires.Count > 0)
            return (DescentCatalog.RequirementToken(b.Requires[0].Attribute, b.Requires[0].Min), true);
        if (b.Level > 1)
            return (DescentCatalog.LevelRequirementToken(b.Level), true);
        return ("", true);
    }

    /// <summary>A whole number with its sign (<c>+3</c>, <c>-0.5</c>), for a hover line's value.</summary>
    public static string Signed(double value) =>
        value.ToString("+0.##;-0.##;0", CultureInfo.InvariantCulture);
}
