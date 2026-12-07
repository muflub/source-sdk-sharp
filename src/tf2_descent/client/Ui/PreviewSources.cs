using System.Globalization;
using System.Text;

using SourceSharp.Abi;
using SourceSharp.Client;

using TF2.Descent.Client.Content;
using TF2.Descent.Client.Items;
using TF2.Descent.Client.Town;
using TF2.Descent.Shared;

namespace TF2.Descent.Client.Ui;

//=============================================================================
// THE SHEET WITH A CHANGE APPLIED, ON THE CLIENT: the item tooltip's stat
// changes and the character sheet's staged-point preview. The client never
// derives a stat: it asks the server (tf2_descent_sheet_preview) for the
// change under the pointer or on the plan, and prints the numbers the
// server's rules answered (hero_preview), before and after.
//=============================================================================

/// <summary>
/// The previews the server answered: one change asked at a time (the staged points and the
/// item, in <c>tf2_descent_sheet_preview</c>'s words), the answer kept while the change, the
/// hero's sheet numbers and his items stay as they were. A change is asked once, again after
/// <see cref="RetrySeconds"/> unanswered, and again whenever the hero's numbers or items move.
/// </summary>
[HotReload(HotReload.Transient, "the screen's own state, built again from the caches as it draws; a reload closes nothing the core's windows keep")]
[SideService(Side.Client)]
public sealed class SheetPreviewCache(IDescentCommandLine line, DescentCatalog catalog, IHeroSheetNumbers numbers,
                                      IItemViews items, IGameClock clock)
    : ISheetPreviewHook, IClientLevelHook, IOrderedHook
{
    /// <summary>How long an ask may go unanswered before it is made again.</summary>
    public const float RetrySeconds = 1f;

    public int HookOrder => 1104;

    private uint _serial;
    private (string Staged, string Item, SheetNumbersView? Sheet, int Items)? _asked;
    private float _askedAt = float.NegativeInfinity;
    private SheetPreviewView? _answer;

    /// <summary>The server's answer for the change; null until it answers (the ask goes out here).</summary>
    public SheetPreviewView? Ask(string staged, string item)
    {
        var key = (staged, item, numbers.Sheet, items.Version);
        bool lapsed = _answer is null && (clock.Now - _askedAt > RetrySeconds || clock.Now < _askedAt);
        if (_asked != key || lapsed)
        {
            _asked = key;
            _answer = null;
            _askedAt = clock.Now;
            _serial++;
            line.Send(string.Create(CultureInfo.InvariantCulture, $"{PreviewRows.Command} {_serial} {staged} {item}"));
            return null;
        }
        return _answer;
    }

    public void OnSheetPreview(SheetPreviewView preview)
    {
        if (preview.Serial == _serial && preview.Fingerprint == catalog.Fingerprint)
            _answer = preview;
    }

    public void OnLevelShutdown()
    {
        _asked = null;
        _answer = null;
    }
}

/// <summary>The client's dispatch of <c>hero_preview</c>.</summary>
[SideService(Side.Client)]
public sealed class SheetPreviewRegistrar : ISideServiceRegistrar
{
    public void Register(ISideServiceRegistry registry) => registry.AddHooks<ISheetPreviewHook>();
}

/// <summary>
/// A preview's numbers as the sheet prints them (<see cref="PreviewRows"/>): each attribute's
/// Now (whole), maximum life and mana, armour, crit chance (percent, to a tenth), the damage
/// range, each resistance (percent). Higher is the better for every one, a range by its sum.
/// The stat totals (<see cref="PreviewRows.Stats"/>) print to a tenth, signed; for a stat in
/// <see cref="LowerIsBetter"/> less is the better.
/// </summary>
public static class PreviewNumbers
{
    /// <summary>The stats whose lower total is the better: spread (stats.json says no direction, so it is said here).</summary>
    public static bool LowerIsBetter(string stat) => stat == "spread_pct";

    /// <summary>The stats a preview's totals are of, as the server lists them.</summary>
    public static List<string> Stats(DescentCatalog catalog) =>
        PreviewRows.Stats(catalog.Attributes.Select(a => a.PerPoint.Select(p => p.Stat)));

    private static string Whole(int v) => v.ToString(CultureInfo.InvariantCulture);

    public static string Tenths(int tenths) => (tenths / 10.0).ToString("0.#", CultureInfo.InvariantCulture);

    public static string Signed(int tenths) => (tenths / 10.0).ToString("+0.#;-0.#;0", CultureInfo.InvariantCulture);

    public static string Percent(string v) => v + " %";

    public static string Range(int min, int max) => string.Create(CultureInfo.InvariantCulture, $"{min} - {max}");

    /// <summary>An attribute's Now as the sheet's plate prints it (never below 1).</summary>
    public static int Attribute(int tenths) => Math.Max(1, (int)Math.Round(tenths / 10.0, MidpointRounding.AwayFromZero));

    /// <summary>Every line the preview moves, in the rows' order: the item tooltip's stat changes.</summary>
    public static void Lines(SheetPreviewView p, DescentCatalog catalog, List<DescentStatDelta> into)
    {
        into.Clear();
        int attributes = catalog.Attributes.Count;
        if (p.Before.Count < attributes + PreviewRows.Scalars || p.After.Count != p.Before.Count)
            return;
        for (int i = 0; i < attributes; i++)
            Add(into, catalog.Attributes[i].NameToken, Attribute(p.Before[i]), Attribute(p.After[i]), Whole);
        int Row(int scalar) => PreviewRows.Scalar(attributes, scalar);
        Add(into, "#Descent_Hud_Life", p.Before[Row(PreviewRows.LifeMax)], p.After[Row(PreviewRows.LifeMax)], Whole);
        Add(into, "#Descent_Hud_Mana", p.Before[Row(PreviewRows.ManaMax)], p.After[Row(PreviewRows.ManaMax)], Whole);
        Add(into, "#Descent_Sheet_Armour", p.Before[Row(PreviewRows.Armour)], p.After[Row(PreviewRows.Armour)], Whole);
        Add(into, "#Descent_Sheet_Crit", p.Before[Row(PreviewRows.CritTenths)], p.After[Row(PreviewRows.CritTenths)],
            v => Percent(Tenths(v)));
        int bMin = p.Before[Row(PreviewRows.DamageMin)], bMax = p.Before[Row(PreviewRows.DamageMax)];
        int aMin = p.After[Row(PreviewRows.DamageMin)], aMax = p.After[Row(PreviewRows.DamageMax)];
        if ((bMin, bMax) != (aMin, aMax))
            into.Add(new DescentStatDelta("#Descent_Sheet_Damage", Range(bMin, bMax), Range(aMin, aMax), aMin + aMax > bMin + bMax));
        for (int t = 0; t < catalog.DamageTypes.Count; t++)
        {
            int row = PreviewRows.Resist(attributes, t);
            if (row < p.Before.Count)
                Add(into, "#Descent_Type_" + catalog.DamageTypes[t].Name, p.Before[row], p.After[row], v => Percent(Whole(v)));
        }
    }

    private static void Add(List<DescentStatDelta> into, string token, int before, int after, Func<int, string> print)
    {
        if (before != after)
            into.Add(new DescentStatDelta(token, print(before), print(after), after > before));
    }
}

/// <summary>
/// The engine's turning view of an item's model (the tooltip's and the inspect modal's 3D
/// view): asked each frame it shows, by the item base's index in the catalog; the texture id
/// once a frame of that base's model is drawn, else 0. Nothing is drawn in a frame nobody asks.
/// </summary>
public interface IItemModelView
{
    int Show(int baseIndex);
}

/// <summary>
/// The item under the pointer, previewed (<see cref="IDescentItemPreview"/>): a backpack or
/// stash cell or an equipped slot of the hero's windows (<see cref="ItemPointer"/>), or a ware
/// of the vendor's (<see cref="WarePointer"/>), whichever reported last. Its model turns in the
/// engine's view; for a backpack, stash or ware item, the server's preview of equipping it
/// gives the stat lines that change, or the rules' refusal; for a worn item, the server's
/// preview of taking it off (the user's ask of 2026-12-06: the same stats, the other way round).
/// </summary>
[HotReload(HotReload.Transient, "the screen's own state, built again from the caches as it draws; a reload closes nothing the core's windows keep")]
[SideService(Side.Client, As = [typeof(IDescentItemPreview)])]
public sealed class ItemPreviewSource(ItemPointer pointer, WarePointer wares, IItemViews items, ITownView town,
                                      DescentCatalog catalog, SheetPreviewCache previews, IItemModelView views)
    : IDescentItemPreview
{
    private readonly List<DescentStatDelta> _lines = [];
    private SheetPreviewView? _built;
    private (int Kind, long At) _wordsFor = (-1, -1);
    private string _words = PreviewRows.None;

    /// <summary>The item under the pointer and how a preview names it ("" for none).</summary>
    private (OwnerItemView? Item, int Kind, long At) Subject()
    {
        bool cell = pointer.Active && !items.ContentMismatch;
        bool ware = wares.Active && town.Window is { Screen: TownScreen.Vendor } && wares.Row >= 0
                    && wares.Row < town.List(TownList.Stock).Count;
        if (ware && (!cell || wares.ReportedAt >= pointer.ReportedAt))
        {
            return town.List(TownList.Stock)[wares.Row] is { } w ? (w.Item, 3, w.Item.Id) : (null, -1, -1);
        }
        if (!cell)
            return (null, -1, -1);
        int span = StashKeys.Span(items);
        if (pointer.Row >= span)
            return (items.In(ItemContainer.Stash, pointer.Row - span), 2, pointer.Row - span);
        if (pointer.Row >= 0)
            return (items.In(ItemContainer.Backpack, pointer.Row), 1, pointer.Row);
        return (items.In(ItemContainer.Equipped, -1 - pointer.Row), 0, -1 - pointer.Row);
    }

    private string Words(int kind, long at)
    {
        if (_wordsFor == (kind, at))
            return _words;
        _wordsFor = (kind, at);
        _words = kind switch
        {
            1 => string.Create(CultureInfo.InvariantCulture, $"{PreviewRows.Backpack}:{at}"),
            2 => string.Create(CultureInfo.InvariantCulture, $"{PreviewRows.Stash}:{at}"),
            3 => string.Create(CultureInfo.InvariantCulture, $"{PreviewRows.Ware}:{at}"),
            0 => string.Create(CultureInfo.InvariantCulture, $"{PreviewRows.Equipped}:{at}"),
            _ => PreviewRows.None,
        };
        return _words;
    }

    /// <summary>The server's answer for the subject (equipping it, or for a worn one taking it off); null for none yet.</summary>
    private SheetPreviewView? Answer()
    {
        var (item, kind, at) = Subject();
        if (item is null || kind < 0)
            return null;
        if (DescentCatalog.At(catalog.Bases, item.Base) is not { IsGear: true })
            return null;
        return previews.Ask(PreviewRows.None, Words(kind, at));
    }

    public bool Showing => Subject().Item is not null;

    public bool HasView => ViewTexture != 0;

    public int ViewTexture => Subject().Item is { } item ? views.Show(item.Base) : 0;

    public bool Waiting
    {
        get
        {
            var (item, kind, _) = Subject();
            return item is not null && kind >= 0 && DescentCatalog.At(catalog.Bases, item.Base) is { IsGear: true } && Answer() is null;
        }
    }

    public bool Removing => Subject() is { Item: not null, Kind: 0 };

    public string RefusalToken => Answer() is { Refusal.Length: > 0 } p ? OwnerRefusalTokens.Of(p.Refusal) : "";

    public int DeltaCount => Lines().Count;

    public DescentStatDelta Delta(int i) => i >= 0 && i < Lines().Count ? Lines()[i] : default;

    private List<DescentStatDelta> Lines()
    {
        var answer = Answer();
        if (ReferenceEquals(answer, _built))
            return _lines;
        _built = answer;
        if (answer is null || answer.Refusal.Length > 0)
            _lines.Clear();
        else
            PreviewNumbers.Lines(answer, catalog, _lines);
        return _lines;
    }
}

/// <summary>The tooltip's word for an equip the rules refuse: <c>#Descent_Tip_Cannot_&lt;code&gt;</c> for the codes an item can be refused by, else <c>#Descent_Tip_Cannot</c>.</summary>
public static class OwnerRefusalTokens
{
    /// <summary>The refusal codes the language file words for the tooltip.</summary>
    public static bool Worded(string code) => code is "requirement" or "level" or "wrong_class" or "unidentified" or "unusable";

    public static string Of(string code) => Worded(code) ? "#Descent_Tip_Cannot_" + code : "#Descent_Tip_Cannot";
}

/// <summary>
/// The character sheet with its staged points applied (<see cref="IDescentSheetPreview"/>):
/// the plan's points asked of the server as one change, the answer's rows read back as the
/// sheet prints them; the stat totals for the attribute hint. Inactive with nothing staged,
/// before the server answers, or when it refuses the spend.
/// </summary>
[HotReload(HotReload.Transient, "the screen's own state, built again from the caches as it draws; a reload closes nothing the core's windows keep")]
[SideService(Side.Client, As = [typeof(IDescentSheetPreview)])]
public sealed class SheetPreviewSource(SheetPlan plan, DescentCatalog catalog, SheetPreviewCache previews)
    : IDescentSheetPreview
{
    private readonly int[] _wordsFor = new int[SheetNumbers.MaxRows];
    private string _words = PreviewRows.None;
    private List<string>? _stats;

    /// <summary>The plan in the preview's words: <c>aim:3,grit:1</c>, or <c>-</c>.</summary>
    public string Words()
    {
        bool same = true;
        for (int i = 0; i < _wordsFor.Length; i++)
            same &= _wordsFor[i] == plan.Pending(i);
        if (same)
            return _words;
        var sb = new StringBuilder();
        for (int i = 0; i < _wordsFor.Length; i++)
        {
            _wordsFor[i] = plan.Pending(i);
            if (_wordsFor[i] <= 0 || DescentCatalog.At(catalog.Attributes, i) is not { } a)
                continue;
            if (sb.Length > 0)
                sb.Append(',');
            sb.Append(CultureInfo.InvariantCulture, $"{a.Id}:{_wordsFor[i]}");
        }
        _words = sb.Length == 0 ? PreviewRows.None : sb.ToString();
        return _words;
    }

    /// <summary>The server's answer for the plan; null with nothing staged, none yet, or a refusal.</summary>
    public SheetPreviewView? Answer() =>
        plan.Staged > 0 && previews.Ask(Words(), PreviewRows.None) is { Refusal.Length: 0 } p ? p : null;

    public bool Active => Answer() is not null;

    private int Attributes => catalog.Attributes.Count;

    /// <summary>The rows a value reads (two for the damage range).</summary>
    private (int A, int B) Rows(DescentSheetValue value, int index) => value switch
    {
        DescentSheetValue.Life => (PreviewRows.Scalar(Attributes, PreviewRows.LifeMax), -1),
        DescentSheetValue.Mana => (PreviewRows.Scalar(Attributes, PreviewRows.ManaMax), -1),
        DescentSheetValue.Armour => (PreviewRows.Scalar(Attributes, PreviewRows.Armour), -1),
        DescentSheetValue.Crit => (PreviewRows.Scalar(Attributes, PreviewRows.CritTenths), -1),
        DescentSheetValue.Damage => (PreviewRows.Scalar(Attributes, PreviewRows.DamageMin), PreviewRows.Scalar(Attributes, PreviewRows.DamageMax)),
        _ => (PreviewRows.Resist(Attributes, index), -1),
    };

    private static int At(IReadOnlyList<int> rows, int row) => row >= 0 && row < rows.Count ? rows[row] : 0;

    public bool Moved(DescentSheetValue value, int index = 0)
    {
        if (Answer() is not { } p)
            return false;
        var (a, b) = Rows(value, index);
        if (value == DescentSheetValue.Crit)
            return Crit(At(p.Before, a)) != Crit(At(p.After, a));
        return At(p.Before, a) != At(p.After, a) || (b >= 0 && At(p.Before, b) != At(p.After, b));
    }

    /// <summary>The crit plate's whole percent, as the sheet rounds it.</summary>
    private static int Crit(int tenths) => (int)Math.Round(tenths / 10.0, MidpointRounding.AwayFromZero);

    public string After(DescentSheetValue value, int index = 0)
    {
        if (Answer() is not { } p)
            return "";
        var (a, b) = Rows(value, index);
        int v = At(p.After, a);
        return value switch
        {
            DescentSheetValue.Damage => PreviewNumbers.Range(v, At(p.After, b)),
            DescentSheetValue.Crit => PreviewNumbers.Percent(Crit(v).ToString(CultureInfo.InvariantCulture)),
            DescentSheetValue.Resist => PreviewNumbers.Percent(v.ToString(CultureInfo.InvariantCulture)),
            _ => v.ToString(CultureInfo.InvariantCulture),
        };
    }

    public bool Better(DescentSheetValue value, int index = 0)
    {
        if (Answer() is not { } p)
            return false;
        var (a, b) = Rows(value, index);
        int before = At(p.Before, a) + (b >= 0 ? At(p.Before, b) : 0);
        int after = At(p.After, a) + (b >= 0 ? At(p.After, b) : 0);
        return after > before;
    }

    /// <summary>A stat's total now and after the plan, in tenths; null when the answer does not carry it.</summary>
    public (int Before, int After)? Total(string stat)
    {
        if (Answer() is not { } p)
            return null;
        int i = (_stats ??= PreviewNumbers.Stats(catalog)).IndexOf(stat);
        return i >= 0 && i < p.StatsBefore.Count && i < p.StatsAfter.Count ? (p.StatsBefore[i], p.StatsAfter[i]) : null;
    }

    /// <summary>Maximum life or mana now and after the plan; null when inactive.</summary>
    public (int Before, int After)? Pool(bool life)
    {
        if (Answer() is not { } p)
            return null;
        int row = PreviewRows.Scalar(Attributes, life ? PreviewRows.LifeMax : PreviewRows.ManaMax);
        return (At(p.Before, row), At(p.After, row));
    }
}
