using SourceSharp.Client.Ui;
using SourceSharp.Client.Ui.Toolkit;
using TF2.Descent.Client.Ui.Parts;

namespace TF2.Descent.Client.Ui.Screens;

// The vendor from fakes (the ui-screen loop's sample step): one sample per
// skin the VendorKind names — Hale's weapons, the Engineer's armour and his
// repair bench, the medic's consumables, Merasmus's tomes, the Spy's identify
// service with an unidentified row picked, the Scout's crate stall — plus the
// service stance at the window's minimum. Ware names are
// ui.Data (game copy, case kept); every #Descent_* token lives in
// game/mod_tf2_descent/resource/tf2_descent_english.txt.

public static class VendorSamples
{
    public static UiScreen Build(UiSampleServices s, FakeWareVendor vendor, FakeWareGrid grid,
        FakeWareHover? wareHover = null, FakeVendorItemHover? itemHover = null, MemoryWindowStore? store = null)
    {
        if (!s.Has<IUiWindowStore>())
            s.Add<IUiWindowStore>(store ?? new MemoryWindowStore());
        s.Add<IDescentVendor>(vendor);
        s.Add<IDescentItemGridSource>(grid);
        s.Add<IDescentVendorActions>(new FakeWareActions());
        // The hint fake answers both keys (the screen's hover subject and the
        // HintTip part's content): one view-model, as the game's DI wires it.
        // The resting samples leave it inactive — an inactive tip draws
        // nothing, which is the pointer-less state. Same for the item
        // tooltip's subject (an inactive tooltip draws nothing).
        s.Add<IDescentVendorHover>(wareHover ??= new FakeWareHover());
        s.Add<IDescentHintTip>(wareHover);
        s.Add<IDescentItemHover>(itemHover ??= new FakeVendorItemHover());
        return s.Create<Vendor>();
    }

    /// <summary>UI4: a buy the server refused, on the window's own status line.</summary>
    [UiSample("hale-refused: not enough Australium")]
    private static UiScreen HaleRefused(UiSampleServices s)
    {
        s.Add<IDescentTownStatus>(new FakeTownStatus("#Descent_Town_not_enough_australium", "", true));
        return HaleStock(s);
    }

    /// <summary>UI4: the Engineer's repair done, on the status line.</summary>
    [UiSample("engineer-repaired")]
    private static UiScreen EngineerRepaired(UiSampleServices s)
    {
        s.Add<IDescentTownStatus>(new FakeTownStatus("#Descent_Town_Done_repair_all", "37", false));
        return EngineerRepair(s);
    }

    /// <summary>A stall with nothing to sell and a hero with nothing to sell it: both grids empty.</summary>
    [UiSample("empty-stall")]
    private static UiScreen EmptyStall(UiSampleServices s) => Build(s,
        new FakeWareVendor
        {
            Kind = DescentVendorKind.Weapons,
            VendorNameToken = "#Descent_Vendor_Hale",
            StanceToken = "#Descent_Vendor_Stance_Weapons",
            PlayerAustralium = 40,
            SellTab = true,
        },
        new FakeWareGrid { Items = [] });

    /// <summary>The hero's backpack packed to the last cell (fifteen crowbars, two to a column, and fifteen rations) beside Hale's launchers.</summary>
    [UiSample("full-backpack")]
    private static UiScreen FullBackpack(UiSampleServices s)
    {
        var items = new DescentItemView?[30];
        for (int i = 0; i < items.Length; i++)
            items[i] = i < 15 ? Item("Crowbar", (DescentRarity)(i % 3), 10 + i, dur: 8, durMax: 10) : Item("Ham", DescentRarity.Stock, 5);
        return Build(s,
            new FakeWareVendor
            {
                Kind = DescentVendorKind.Weapons,
                VendorNameToken = "#Descent_Vendor_Hale",
                StanceToken = "#Descent_Vendor_Stance_Weapons",
                PlayerAustralium = 1200,
                SellTab = true,
                BuyWares =
                [
                    Ware("Rocket Launcher", DescentRarity.Strange, 42, 90),
                    Ware("Minigun", DescentRarity.Vintage, 31, 55),
                    Ware("Scattergun", DescentRarity.Stock, 22, 18),
                ],
            },
            new FakeWareGrid { Items = items });
    }

    [UiSample("hale-stock")]
    private static UiScreen HaleStock(UiSampleServices s) => Build(s,
        new FakeWareVendor
        {
            Kind = DescentVendorKind.Weapons,
            VendorNameToken = "#Descent_Vendor_Hale",
            StanceToken = "#Descent_Vendor_Stance_Weapons",
            PlayerAustralium = 1200,
            SellTab = true,
            BuyWares =
            [
                Ware("Rocket Launcher", DescentRarity.Strange, 42, 90),
                Ware("Minigun", DescentRarity.Vintage, 31, 55),
                Ware("Deadringer's Repeater", DescentRarity.Unusual, 55, 899, unusual: true),
                Ware("Golden Frying Pan", DescentRarity.Australium, 61, 4200, affordable: false),
                Ware("Scattergun", DescentRarity.Stock, 22, 18),
                Ware("SMG", DescentRarity.Vintage, 27, 40, identified: false),
                Ware("Knife", DescentRarity.Stock, 15, 9),
                Ware("Medigun", DescentRarity.Strange, 40, 160),
                Ware("Shotgun", DescentRarity.Stock, 20, 22, dur: 3, durMax: 8),
            ],
            SellWares =
            [
                Ware("Sold Scattergun", DescentRarity.Stock, 22, 8),
                Ware("Sold Flask", DescentRarity.Vintage, 18, 14, affordable: false),
            ],
        },
        new FakeWareGrid
        {
            Capacity = 80,
            Items =
            [
                Item("Uchigatana", DescentRarity.Unusual, 44, unusual: true, affixes: 3),
                Item("Cow Mangosa", DescentRarity.Strange, 38, dur: 20, durMax: 20, affixes: 2),
                Item("Worn Boots", DescentRarity.Stock, 12, dur: 1, durMax: 14, broken: true),
                Item("Vacillator", DescentRarity.Vintage, 26, dur: 9, durMax: 16, affixes: 1),
                Item("Saxton's Gauntlets", DescentRarity.Strange, 33, affixes: 2),
                Item("Ham", DescentRarity.Stock, 5),
                Item("Crowbar", DescentRarity.Vintage, 17, dur: 6, durMax: 10),
                Item("Backpack Charm", DescentRarity.Vintage, 9, affixes: 1),
            ],
        });

    [UiSample("engineer-armour")]
    private static UiScreen EngineerArmour(UiSampleServices s) => Build(s,
        new FakeWareVendor
        {
            Kind = DescentVendorKind.Armour,
            VendorNameToken = "#Descent_Vendor_Engineer",
            StanceToken = "#Descent_Vendor_Stance_Armour",
            PlayerAustralium = 300,
            SellTab = true,
            BuyWares =
            [
                Ware("Riveted Vest", DescentRarity.Strange, 38, 210),
                Ware("Hard Hat", DescentRarity.Vintage, 24, 60),
                Ware("Shotgunner's Greaves", DescentRarity.Unusual, 47, 780, unusual: true),
                Ware("Sentry Plating", DescentRarity.Australium, 58, 3600, affordable: false),
                Ware("Bone-Plate Belt", DescentRarity.Stock, 16, 26),
                Ware("Welded Buckler", DescentRarity.Vintage, 29, 88, identified: false),
                Ware("Engineer's Goggles", DescentRarity.Stock, 12, 14, dur: 4, durMax: 9),
            ],
            SellWares =
            [
                Ware("Sold Hard Hat", DescentRarity.Vintage, 24, 15),
            ],
        },
        new FakeWareGrid
        {
            Capacity = 80,
            Items =
            [
                Item("Roadside Rig", DescentRarity.Strange, 36, unusual: true, affixes: 3),
                Item("Welded Gauntlets", DescentRarity.Vintage, 22, dur: 11, durMax: 11, affixes: 1),
                Item("Cracked Guard", DescentRarity.Stock, 10, dur: 0, durMax: 12, broken: true),
                Item("Spanner Charm", DescentRarity.Vintage, 8, affixes: 1),
                Item("Dust Mask", DescentRarity.Stock, 6),
            ],
        });

    [UiSample("medic-potions")]
    private static UiScreen MedicPotions(UiSampleServices s) => Build(s,
        new FakeWareVendor
        {
            Kind = DescentVendorKind.Healing,
            VendorNameToken = "#Descent_Vendor_Medic",
            StanceToken = "#Descent_Vendor_Stance_Healing",
            PlayerAustralium = 40,
            SellTab = false,
            BuyWares =
            [
                Ware("Small Health Kit", DescentRarity.Stock, 3, 4),
                Ware("Medic's Tonic", DescentRarity.Vintage, 8, 12),
                Ware("Rocket Launcher", DescentRarity.Stock, 4, 6),
                Ware("Adrenaline Vial", DescentRarity.Strange, 14, 30),
                Ware("Medical Mist", DescentRarity.Unusual, 21, 90, unusual: true, affordable: false),
                Ware("Grapeshot Syrup", DescentRarity.Vintage, 7, 10),
            ],
            SellWares = [],
        },
        new FakeWareGrid
        {
            Capacity = 80,
            Items =
            [
                Item("Health Kit", DescentRarity.Stock, 3),
                Item("Health Kit", DescentRarity.Stock, 3),
                Item("Vial", DescentRarity.Vintage, 6),
                Item("Bone Splint", DescentRarity.Stock, 4, dur: 5, durMax: 5),
                Item("Canteen", DescentRarity.Vintage, 7, dur: 2, durMax: 9),
            ],
        });

    [UiSample("merasmus-magic")]
    private static UiScreen MerasmusMagic(UiSampleServices s) => Build(s,
        new FakeWareVendor
        {
            Kind = DescentVendorKind.Magic,
            VendorNameToken = "#Descent_Vendor_Merasmus",
            StanceToken = "#Descent_Vendor_Stance_Magic",
            PlayerAustralium = 260,
            SellTab = false,
            BuyWares =
            [
                Ware("Tome of the Pyro's Fire", DescentRarity.Strange, 30, 140),
                Ware("Chaos Tome", DescentRarity.Vintage, 18, 55),
                Ware("Merasmus's Mismatched Grimoire", DescentRarity.Unusual, 44, 660, unusual: true, affordable: false),
                Ware("Voodoo Codex", DescentRarity.Stock, 9, 12),
                Ware("Scroll of the Imp", DescentRarity.Strange, 26, 95),
                Ware("Tome of Forgotten Names", DescentRarity.Vintage, 1, 250),
            ],
            SellWares = [],
        },
        new FakeWareGrid
        {
            Capacity = 80,
            Items =
            [
                Item("Familiar's Bell", DescentRarity.Vintage, 12, affixes: 1),
                Item("Cracked Oracle Glass", DescentRarity.Strange, 27, dur: 3, durMax: 9),
                Item("Charred Bookmark", DescentRarity.Stock, 2),
            ],
        });

    [UiSample("spy-identify")]
    private static UiScreen SpyIdentify(UiSampleServices s) => Build(s,
        new FakeWareVendor
        {
            Kind = DescentVendorKind.Identify,
            VendorNameToken = "#Descent_Vendor_Spy",
            StanceToken = "#Descent_Vendor_Stance_Identify",
            PlayerAustralium = 90,
            SellTab = false,
            ServiceFee = 25,
            BuyWares = [],
            SellWares = [],
        },
        new FakeWareGrid
        {
            Capacity = 40,
            Items =
            [
                Item("Fists of Radium", DescentRarity.Strange, 29, identified: false, affixes: 0),
                Item("Locket", DescentRarity.Unusual, 35, identified: false, affixes: 0, unusual: true),
                Item("Bootstraps", DescentRarity.Vintage, 14, identified: false, dur: 8, durMax: 8),
                Item("Coin", DescentRarity.Stock, 1, identified: false),
            ],
        });

    /// <summary>The Repairman's service stance: the pack's first piece is whole,
    /// so the picked row proves <c>FirstServiceable</c> skipped it for the
    /// broken one, and the fee plates price that piece and the whole pack.</summary>
    [UiSample("engineer-repair")]
    private static UiScreen EngineerRepair(UiSampleServices s) => Build(s,
        new FakeWareVendor
        {
            Kind = DescentVendorKind.Repair,
            VendorNameToken = "#Descent_Vendor_Engineer",
            StanceToken = "#Descent_Vendor_Stance_Repair",
            PlayerAustralium = 150,
            SellTab = false,
            ServiceFee = 30,
            ServiceFeeAll = 110,
            BuyWares = [],
            SellWares = [],
        },
        new FakeWareGrid
        {
            Capacity = 40,
            Items =
            [
                Item("Vacillator", DescentRarity.Vintage, 26, dur: 16, durMax: 16, affixes: 1),
                Item("Worn Boots", DescentRarity.Stock, 12, dur: 0, durMax: 14, broken: true),
                Item("Crowbar", DescentRarity.Vintage, 17, dur: 6, durMax: 10),
                Item("Ham", DescentRarity.Stock, 5),
            ],
        });

    /// <summary>The pointer on the first ware row: the hint popup hangs at
    /// the row's edge with the price note (the fake names the row; a real
    /// pointer reports through <see cref="IDescentVendorActions.HoverWare"/>).</summary>
    [UiSample("hale-ware-hovered")]
    private static UiScreen HaleWareHovered(UiSampleServices s)
        => Build(s,
            new FakeWareVendor
            {
                Kind = DescentVendorKind.Weapons,
                VendorNameToken = "#Descent_Vendor_Hale",
                StanceToken = "#Descent_Vendor_Stance_Weapons",
                PlayerAustralium = 1200,
                SellTab = true,
                BuyWares =
                [
                    Ware("Rocket Launcher", DescentRarity.Strange, 42, 90),
                    Ware("Minigun", DescentRarity.Vintage, 31, 55),
                    Ware("Scattergun", DescentRarity.Stock, 22, 18),
                ],
                SellWares = [],
            },
            new FakeWareGrid { Capacity = 80, Items = [] },
            wareHover: new FakeWareHover { WareIndex = 0 });

    /// <summary>The pointer on a ware with the item preview wired: the ware's model turns in
    /// the hint and what buying and equipping it would do to the hero's sheet closes it.</summary>
    [UiSample("hale-ware-previewed")]
    private static UiScreen HaleWarePreviewed(UiSampleServices s)
    {
        s.Add<IDescentItemPreview>(FakeItemPreview.Changes(ware: true));
        return HaleWareHovered(s);
    }

    /// <summary>The pointer on an identify bench's item: the ItemTooltip
    /// hangs at the grid, naming the affixes the "?" hides (D22).</summary>
    [UiSample("spy-item-hovered")]
    private static UiScreen SpyItemHovered(UiSampleServices s)
        => Build(s,
            new FakeWareVendor
            {
                Kind = DescentVendorKind.Identify,
                VendorNameToken = "#Descent_Vendor_Spy",
                StanceToken = "#Descent_Vendor_Stance_Identify",
                PlayerAustralium = 90,
                SellTab = false,
                ServiceFee = 25,
                BuyWares = [],
                SellWares = [],
            },
            new FakeWareGrid
            {
                Capacity = 40,
                Items =
                [
                    Item("Fists of Radium", DescentRarity.Strange, 29, identified: false, affixes: 0),
                    Item("Locket", DescentRarity.Unusual, 35, identified: false, affixes: 0, unusual: true),
                ],
            },
            itemHover: new FakeVendorItemHover
            {
                Hovering = true,
                Item = Item("Fists of Radium", DescentRarity.Strange, 29, affixes: 3),
            });

    /// <summary>The player's grid at the vendor's 40-du cells with the inspect modal wired:
    /// each item wears its inspect chip in its bottom-left corner, clear of the name a
    /// one-cell-wide item (the knife, the crowbar) runs along its top.</summary>
    [UiSample("hale-shop-inspect-buttons")]
    private static UiScreen HaleShopInspectButtons(UiSampleServices s)
    {
        s.Add<IDescentInspect>(new ClosedInspect());
        s.Add<IDescentInspectActions>(new NoInspectActions());
        return Build(s,
            new FakeWareVendor
            {
                Kind = DescentVendorKind.Weapons,
                VendorNameToken = "#Descent_Vendor_Hale",
                StanceToken = "#Descent_Vendor_Stance_Weapons",
                PlayerAustralium = 1200,
                SellTab = true,
                BuyWares = [Ware("Scattergun", DescentRarity.Stock, 22, 18)],
                SellWares = [],
            },
            new FakeWareGrid
            {
                Capacity = 40,
                Items =
                [
                    Item("Knife", DescentRarity.Vintage, 9),
                    Item("Crowbar", DescentRarity.Stock, 4),
                    Item("Rocket Launcher", DescentRarity.Strange, 12),
                    Item("Bottle", DescentRarity.Stock, 1),
                ],
            });
    }

    [UiSample("scout-crates")]
    private static UiScreen ScoutCrates(UiSampleServices s) => Build(s,
        new FakeWareVendor
        {
            Kind = DescentVendorKind.Gambling,
            VendorNameToken = "#Descent_Vendor_Scout",
            StanceToken = "#Descent_Vendor_Stance_Gambling",
            PlayerAustralium = 120,
            SellTab = false,
            BuyWares = [Ware("Salvaged Crate", DescentRarity.Vintage, 1, 45)],
            SellWares = [],
        },
        new FakeWareGrid { Capacity = 8, Items = [] });

    /// <summary>The service stance at the window's minimum, where the plan's
    /// layout is tightest: the grid and the fee column stack (under 900 du the
    /// window is narrow), and the fee plates, the two primaries and the purse
    /// must all still fit.</summary>
    [UiSample("resized to its minimum")]
    private static UiScreen Minimum(UiSampleServices s)
        => Build(s,
            new FakeWareVendor
            {
                Kind = DescentVendorKind.Repair,
                VendorNameToken = "#Descent_Vendor_Engineer",
                StanceToken = "#Descent_Vendor_Stance_Repair",
                PlayerAustralium = 150,
                SellTab = false,
                ServiceFee = 30,
                ServiceFeeAll = 110,
                BuyWares = [],
                SellWares = [],
            },
            new FakeWareGrid
            {
                Capacity = 40,
                Items =
                [
                    Item("Worn Boots", DescentRarity.Stock, 12, dur: 0, durMax: 14, broken: true),
                    Item("Crowbar", DescentRarity.Vintage, 17, dur: 6, durMax: 10),
                ],
            },
            store: new MemoryWindowStore().With("vendor", new UiWindowPlacement(200, 120, 640, 420)));

    // ---- builders ---------------------------------------------------------------

    private static DescentWare Ware(string name, DescentRarity rarity, int ilvl, long price,
        bool affordable = true, bool identified = true, bool unusual = false, int dur = 0, int durMax = 0)
    {
        var (w, h) = SampleSize(name);
        return new(Item(name, rarity, ilvl, identified, unusual, dur, durMax), price, affordable, -1, w, h);
    }

    /// <summary>A sample item's cells, as the content would size its base (a launcher 2x4, armour 2x2 or 2x3, a potion 1x1).</summary>
    public static (int W, int H) SampleSize(string name) => name switch
    {
        "Rocket Launcher" or "Minigun" or "Uchigatana" => (2, 4),
        "Scattergun" or "Shotgun" or "Medigun" or "Riveted Vest" or "Sentry Plating" or "Roadside Rig" or "Cow Mangosa"
            or "Vacillator" or "Sold Scattergun" => (2, 3),
        "Golden Frying Pan" or "Knife" or "Crowbar" => (1, 3),
        "Deadringer's Repeater" or "SMG" or "Hard Hat" or "Shotgunner's Greaves" or "Welded Buckler" or "Engineer's Goggles"
            or "Worn Boots" or "Saxton's Gauntlets" or "Welded Gauntlets" or "Cracked Guard" or "Fists of Radium" or "Bootstraps"
            or "Salvaged Crate" or "Sold Hard Hat" or "Dust Mask" => (2, 2),
        "Chaos Tome" or "Tome of Forgotten Names" or "Tome of the Pyro's Fire" or "Voodoo Codex"
            or "Merasmus's Mismatched Grimoire" => (1, 2),
        _ => (1, 1),
    };

    private static DescentItemView Item(string name, DescentRarity rarity, int ilvl, bool identified = true,
        bool unusual = false, int dur = 0, int durMax = 0, int affixes = 0, bool broken = false)
        => new(name, rarity, ilvl, identified, dur, durMax, affixes, unusual, broken, false, false);
}

// ---- fakes --------------------------------------------------------------------

public sealed class FakeWareVendor : IDescentVendor
{
    public DescentVendorKind Kind { get; init; }
    public string VendorNameToken { get; init; } = "#Descent_Vendor_Hale";
    public string StanceToken { get; init; } = "#Descent_Vendor_Stance_Weapons";
    public long PlayerAustralium { get; init; }
    public DescentWare[] BuyWares { get; init; } = [];
    public DescentWare[] SellWares { get; init; } = [];
    public long ServiceFee { get; init; }
    public long ServiceFeeAll { get; init; }
    public bool SellTab { get; init; }
    public int WareColumns { get; init; } = 10;

    private DescentWare[]? _buy, _sell;

    public int BuyCount => BuyWares.Length;
    public DescentWare Buy(int i) => (_buy ??= Laid(BuyWares, WareColumns))[i];
    public int SellCount => SellWares.Length;
    public DescentWare Sell(int i) => (_sell ??= Laid(SellWares, WareColumns))[i];

    /// <summary>The wares laid out as the server lays a vendor's list out (the rules' <c>VendorCells</c>): each at the first fit, in the shortest grid that holds them; a ware given a key keeps it.</summary>
    private static DescentWare[] Laid(DescentWare[] wares, int cols)
    {
        int maxH = 1;
        foreach (var w in wares)
            maxH = Math.Max(maxH, w.Height);
        for (int rows = maxH; ; rows++)
        {
            var taken = new bool[rows * cols];
            var laid = new DescentWare[wares.Length];
            bool all = true;
            for (int i = 0; i < wares.Length && all; i++)
            {
                var w = wares[i];
                int at = w.Key >= 0 ? w.Key : -1;
                for (int col = 0; at < 0 && col + w.Width <= cols; col++)
                    for (int row = 0; at < 0 && row + w.Height <= rows; row++)
                    {
                        bool free = true;
                        for (int r = row; r < row + w.Height && free; r++)
                            for (int c = col; c < col + w.Width && free; c++)
                                free = !taken[r * cols + c];
                        if (free)
                            at = row * cols + col;
                    }
                if (at < 0 || at / cols + w.Height > rows)
                {
                    all = false;
                    break;
                }
                for (int r = at / cols; r < at / cols + w.Height; r++)
                    for (int c = at % cols; c < at % cols + w.Width; c++)
                        taken[r * cols + c] = true;
                laid[i] = w with { Key = at };
            }
            if (all)
                return laid;
        }
    }
}

/// <summary>The player's backpack beside a vendor (packed as the rules pack, <see cref="FakeItemGrid"/>).</summary>
public sealed class FakeWareGrid : FakeItemGrid
{
    public FakeWareGrid() => SizeBy = v => VendorSamples.SampleSize(v.BaseName);
}

public sealed class FakeWareActions : IDescentVendorActions
{
    public string Last { get; private set; } = "";
    public int LastIndex { get; private set; } = -1;

    public void Buy(int wareIndex) => (Last, LastIndex) = ("buy", wareIndex);
    public void Sell(int wareIndex) => (Last, LastIndex) = ("sell", wareIndex);
    public void ServiceOne(int itemIndex) => (Last, LastIndex) = ("service-one", itemIndex);
    public void ServiceAll() => (Last, LastIndex) = ("service-all", -1);
    public void HoverWare(int wareIndex) => (Last, LastIndex) = ("hover-ware", wareIndex);
    public void HoverBackpack(int itemIndex) => (Last, LastIndex) = ("hover-backpack", itemIndex);
}

/// <summary>The ware hint's content — the shopkeep's pitch for the row the
/// pointer names. Which ware is hovered is a settable property: a sample
/// forces one; a real pointer reports it through
/// <see cref="IDescentVendorActions.HoverWare"/>. The pitch is server copy,
/// so the fake speaks ui.Data lines, exactly as the host's view-model would.</summary>
public sealed class FakeWareHover : IDescentVendorHover
{
    /// <summary>Set by a sample to force the popup; -1 keeps it inactive.</summary>
    public int WareIndex { get; set; } = -1;

    public bool Active => WareIndex >= 0;
    public string TitleToken => string.Empty;
    public string TitleData => "Rocket Launcher";
    public string SubtitleData => "ilvl 42";
    public int LineCount => 1;
    public string LineToken(int i) => string.Empty;
    public string LineData(int i) => "Fires rockets. Ask about the ammo bundle.";
    public string LineGood(int i) => null!;
    public bool LineGoodNegative(int i) => false;
    public string ValueToken(int i) => string.Empty;
    public string ValueData(int i) => "90 Australium";
    public bool ValueGood(int i) => true;
}

/// <summary>The identify bench's / crate stall's item tooltip subject: the
/// identified view of the hovered item, so the popup can show what the "?"
/// hides (D22 — the slot shows "?", the tooltip is the Spy's service).</summary>
public sealed class FakeVendorItemHover : IDescentItemHover
{
    public bool Hovering { get; init; }
    public DescentItemView Item { get; init; } = new("Fists of Radium", DescentRarity.Strange, 29, true, 0, 0, 3, false, false, false, false);
    public string Family { get; init; } = "melee weapon";
    public string UnusualEffect { get; init; } = "";
    public bool CompareHas { get; init; }
    public DescentItemView CompareItem { get; init; }

    public int AffixLineCount => Item.AffixCount;
    public DescentAffixLine AffixLine(int i) => i switch
    {
        0 => new("Base Attack Rate", 11),
        1 => new("Melee Range", 6),
        _ => new("Burn Damage", 4),
    };
    public string RequirementToken => "#Descent_Req_Brawn";
    public int RequirementValue => 12;
    public bool RequirementMet => true;
    public int CompareAffixCount => CompareHas ? AffixLineCount : 0;
    public DescentAffixLine CompareAffix(int i) => AffixLine(i);
}

/// <summary>A town window's status line, fixed (UI4).</summary>
public sealed class FakeTownStatus(string token, string data, bool error) : IDescentTownStatus
{
    public string StatusToken => token;

    public string StatusData => data;

    public bool StatusError => error;
}

/// <summary>The inspect modal, closed: the grid still offers each item's inspect chip.</summary>
public sealed class ClosedInspect : IDescentInspect
{
    public bool Showing => false;
    public DescentItemView? Item => null;
    public bool ShowsMounted => false;
    public bool HasWeaponSurface => false;
    public int WeaponTexture => 0;
    public bool HasMountedSurface => false;
    public int MountedTexture => 0;
    public string CharacterName => "";
}

/// <summary>The inspect chips' sink: a sample's taps land nowhere.</summary>
public sealed class NoInspectActions : IDescentInspectActions
{
    public void OpenInspect(int slotOrCell) { }
    public void Close() { }
    public void ShowMounted(bool mounted) { }
}
