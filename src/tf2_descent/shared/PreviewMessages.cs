using SourceSharp.Abi;

// Compiled into both TF2.Descent.Server and TF2.Descent.Client, as Messages.cs.

namespace TF2.Descent.Shared;

//=============================================================================
// THE SHEET WITH A CHANGE APPLIED, TO ITS OWNER (the item tooltip's stat
// deltas, the character sheet's staged-point preview). The client asks with
// tf2_descent_sheet_preview; the server answers with the hero's numbers now
// and with the change applied, both by the rules' SheetPreviews, so the client
// never derives a stat itself.
//=============================================================================

/// <summary>
/// The rows of a preview, in order: each attribute's Now in tenths (attributes.json's
/// order), maximum life, maximum mana, armour, crit chance in tenths of a percent, the
/// damage range's least and most, then each resistance in percent (damage_types.json's
/// order). The client knows both tables' sizes from its catalog.
/// </summary>
public static class PreviewRows
{
    public const int LifeMax = 0, ManaMax = 1, Armour = 2, CritTenths = 3, DamageMin = 4, DamageMax = 5;

    /// <summary>How many scalar rows sit between the attributes and the resistances.</summary>
    public const int Scalars = 6;

    /// <summary>The most rows a preview carries.</summary>
    public const int MaxRows = 24;

    /// <summary>The most stat totals a preview carries: the stats the attributes' points buy.</summary>
    public const int MaxStats = 12;

    /// <summary>
    /// The stats whose totals a preview carries, in order: every stat an attribute's point buys
    /// (attributes.json's order, then each attribute's perPoint order), each once, at most
    /// <see cref="MaxStats"/>. Both sides list them from their copy of the content.
    /// </summary>
    public static List<string> Stats(IEnumerable<IEnumerable<string>> perPointStats)
    {
        var stats = new List<string>();
        foreach (var attribute in perPointStats)
            foreach (var stat in attribute)
                if (!stats.Contains(stat) && stats.Count < MaxStats)
                    stats.Add(stat);
        return stats;
    }

    /// <summary>The row of the scalar <paramref name="scalar"/> after <paramref name="attributes"/> attribute rows.</summary>
    public static int Scalar(int attributes, int scalar) => attributes + scalar;

    /// <summary>The row of resistance <paramref name="resist"/>.</summary>
    public static int Resist(int attributes, int resist) => attributes + Scalars + resist;

    /// <summary>The words of the request: the staged points (<c>-</c> for none) and the item (<c>-</c> for none).</summary>
    public const string Command = "tf2_descent_sheet_preview";

    /// <summary>No staged points, or no item.</summary>
    public const string None = "-";

    /// <summary>The item words: a backpack cell, a stash cell, or a ware by its stock id.</summary>
    public const string Backpack = "backpack", Stash = "stash", Ware = "ware";

    /// <summary>The words of a worn item taken off: <c>equipped:&lt;slot&gt;</c>, the slot's index in inventory.json.</summary>
    public const string Equipped = "equipped";

    /// <summary>The words of one more rank of a skill: <c>skill:&lt;skill id&gt;</c>.</summary>
    public const string Skill = "skill";

    /// <summary>
    /// A skill's own rows (<see cref="SheetPreviewView.SkillBefore"/>), in tenths: the mana a cast
    /// costs, its cooldown in seconds, its damage, then each stat its effects grant in the
    /// rules' <c>SkillRules.StatsOf</c> order.
    /// </summary>
    public const int SkillMana = 0, SkillCooldown = 1, SkillDamage = 2, SkillStats = 3;

    /// <summary>The most rows a skill's numbers carry.</summary>
    public const int MaxSkillRows = 16;

    /// <summary>No equipment slot in <see cref="SheetPreviewNumbers.Slot"/>.</summary>
    public const byte NoSlot = byte.MaxValue;
}

/// <summary>A preview as the client reads it (see <see cref="PreviewRows"/>).</summary>
public sealed record SheetPreviewView(uint Fingerprint, uint Serial, string Refusal, int Slot,
                                      IReadOnlyList<int> Before, IReadOnlyList<int> After,
                                      IReadOnlyList<int> StatsBefore, IReadOnlyList<int> StatsAfter)
{
    /// <summary>For a skill's preview, the skill's own rows at its rank (<see cref="PreviewRows.SkillMana"/>); empty otherwise.</summary>
    public IReadOnlyList<int> SkillBefore { get; init; } = [];

    /// <summary>The same rows at the next rank (the rank's own when it is the last).</summary>
    public IReadOnlyList<int> SkillAfter { get; init; } = [];
}

public interface ISheetPreviewHook
{
    void OnSheetPreview(SheetPreviewView preview);
}

/// <summary>
/// The answer to one preview request (<c>hero_preview</c>): the request's serial, the rules'
/// refusal of the change ("" when none), the equipment slot an equip takes (its index in
/// inventory.json, <see cref="PreviewRows.NoSlot"/> for none), every row now and after, and
/// the totals of <see cref="PreviewRows.Stats"/> in tenths, now and after.
/// </summary>
public partial struct SheetPreviewNumbers
{
    public partial uint Fingerprint { get; set; }
    public partial uint Serial { get; set; }
    public partial string Refusal { get; set; }
    public partial byte Slot { get; set; }

    [UserMessageArray(MaxCount = PreviewRows.MaxRows)]
    public partial short[] Before { get; set; }

    [UserMessageArray(MaxCount = PreviewRows.MaxRows)]
    public partial short[] After { get; set; }

    [UserMessageArray(MaxCount = PreviewRows.MaxStats)]
    public partial short[] StatsBefore { get; set; }

    [UserMessageArray(MaxCount = PreviewRows.MaxStats)]
    public partial short[] StatsAfter { get; set; }

    [UserMessageArray(MaxCount = PreviewRows.MaxSkillRows)]
    public partial short[] SkillBefore { get; set; }

    [UserMessageArray(MaxCount = PreviewRows.MaxSkillRows)]
    public partial short[] SkillAfter { get; set; }

    public SheetPreviewView View() => new(
        Fingerprint, Serial, Refusal ?? "", Slot == PreviewRows.NoSlot ? -1 : Slot, Ints(Before), Ints(After),
        Ints(StatsBefore), Ints(StatsAfter))
    {
        SkillBefore = Ints(SkillBefore),
        SkillAfter = Ints(SkillAfter),
    };

    private static int[] Ints(short[]? values) => values is null ? [] : Array.ConvertAll(values, v => (int)v);
}

[UserMessage(Name)]
public sealed class SheetPreviewMessage(IHooks<ISheetPreviewHook>? hooks) : IUserMessage<SheetPreviewNumbers>
{
    public SheetPreviewMessage() : this(null) { }

    public const string Name = "hero_preview";

    public void OnReceived(SheetPreviewNumbers message)
    {
        var view = message.View();
        hooks?.Each(nameof(ISheetPreviewHook.OnSheetPreview), h => h.OnSheetPreview(view));
    }
}
