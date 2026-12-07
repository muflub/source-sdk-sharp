extern alias client;

using TF2.Descent.Client.Ui;

using Xunit;

using Catalog = client::TF2.Descent.Client.Content.DescentCatalog;
using HeroState = client::TF2.Descent.Client.HeroState;
using IGameClock = client::SourceSharp.Abi.IGameClock;
using IHeroSheetNumbers = client::TF2.Descent.Client.Items.IHeroSheetNumbers;
using IHeroStates = client::TF2.Descent.Client.IHeroStates;
using IItemViews = client::TF2.Descent.Client.Items.IItemViews;
using ItemContainer = client::TF2.Descent.Shared.ItemContainer;
using ItemViewFlags = client::TF2.Descent.Shared.ItemViewFlags;
using OwnerItemView = client::TF2.Descent.Shared.OwnerItemView;
using PreviewRows = client::TF2.Descent.Shared.PreviewRows;
using SheetNumbersView = client::TF2.Descent.Shared.SheetNumbersView;
using SheetPreviewView = client::TF2.Descent.Shared.SheetPreviewView;
using SkillWhy = client::TF2.Descent.Shared.SkillWhy;
using Src = client::TF2.Descent.Client.Ui;
using TownCache = client::TF2.Descent.Client.Town.TownCache;
using TownList = client::TF2.Descent.Shared.TownList;
using TownScreen = client::TF2.Descent.Shared.TownScreen;
using TownStance = client::TF2.Descent.Shared.TownStance;
using TownWindowView = client::TF2.Descent.Shared.TownWindowView;
using VendorWareView = client::TF2.Descent.Shared.VendorWareView;

namespace TF2.Descent.Tests.Ui;

/// <summary>
/// The sheet with a change applied, on the client: the preview cache that asks the server and
/// keeps its answer, the item tooltip's preview and the character sheet's staged-point preview,
/// each printing the server's numbers and deriving none.
/// </summary>
public sealed class PreviewSourcesTests
{
    private static readonly Catalog Content = new();
    private static int A => Content.Attributes.Count;
    private static int Attr(string id) => Content.Attributes.ToList().FindIndex(a => a.Id == id);
    private static int Base(string id) => Content.Bases.ToList().FindIndex(b => b.Id == id);
    private static int Row(int scalar) => PreviewRows.Scalar(A, scalar);
    private static int Stat(string id) => Src.PreviewNumbers.Stats(Content).IndexOf(id);

    private sealed class Lines : Src.IDescentCommandLine
    {
        public List<string> Sent { get; } = [];
        public void Send(string line) => Sent.Add(line);
    }

    private sealed class Clock : IGameClock
    {
        public float Now { get; set; } = 10f;
    }

    private sealed class Numbers : IHeroSheetNumbers
    {
        public SheetNumbersView? Sheet { get; set; } = Sheet();
    }

    private static SheetNumbersView Sheet(int armour = 4) => new(
        Content.Fingerprint, [20, 5, 20, 15], [200, 50, 200, 150], [90, 50, 90, 80],
        [0, 0, 0, 30], [0, 15, 0, 0], [3, 3, 3, 3], 75, armour, 25, 59, 146);

    private sealed class FakeItems : IItemViews
    {
        public List<OwnerItemView> Held { get; } = [];
        public int Version => Held.Count;
        public bool Synced => true;
        public bool ContentMismatch => false;
        public long Australium => 500;
        public int BackpackCapacity => 12;
        public IReadOnlyList<OwnerItemView> Items => Held;
        public OwnerItemView? In(ItemContainer container, int slot) => Held.FirstOrDefault(i => i.Container == container && i.Slot == slot);
    }

    private sealed class Heroes : IHeroStates
    {
        private readonly HeroState _hero = new(1, 3, 5, 340, 300, 400, 173, 30, 30, 10, 0, false, 0, false);
        public HeroState? Of(int playerIndex) => playerIndex == 1 ? _hero : null;
        public HeroState? Local() => _hero;
        public IReadOnlyList<HeroState> All() => [_hero];
    }

    private sealed class Views : Src.IItemModelView
    {
        public List<int> Asked { get; } = [];
        public int Texture { get; set; }
        public int Show(int baseIndex)
        {
            Asked.Add(baseIndex);
            return Texture;
        }
    }

    private static OwnerItemView Item(long id, ItemContainer container, int slot, string baseId) =>
        new(id, container, slot, Base(baseId), 1, 7, ItemViewFlags.Identified, 50, 60, 1, -1, -1, 0, []);

    /// <summary>An answer: every row 10 before, the moves given after, the stat totals 0 before.</summary>
    private static SheetPreviewView Answer(uint serial, string refusal = "", params (int Row, int After)[] moves)
    {
        int rows = A + PreviewRows.Scalars + Content.DamageTypes.Count;
        var before = Enumerable.Repeat(10, rows).ToArray();
        var after = (int[])before.Clone();
        foreach (var (row, value) in moves)
            after[row] = value;
        int stats = Src.PreviewNumbers.Stats(Content).Count;
        return new SheetPreviewView(Content.Fingerprint, serial, refusal, -1, before, after, new int[stats], new int[stats]);
    }

    private sealed record Rig(Lines Lines, Clock Clock, Numbers Numbers, FakeItems Items, Src.SheetPreviewCache Cache);

    private static Rig NewRig()
    {
        var lines = new Lines();
        var clock = new Clock();
        var numbers = new Numbers();
        var items = new FakeItems();
        return new Rig(lines, clock, numbers, items, new Src.SheetPreviewCache(lines, Content, numbers, items, clock));
    }

    //-------------------------------------------------------------------------
    // The cache
    //-------------------------------------------------------------------------

    [Fact]
    public void A_change_is_asked_once_and_its_answer_kept()
    {
        var rig = NewRig();

        Assert.Null(rig.Cache.Ask("aim:2", "-"));
        Assert.Null(rig.Cache.Ask("aim:2", "-"));
        rig.Cache.OnSheetPreview(Answer(1));

        Assert.NotNull(rig.Cache.Ask("aim:2", "-"));
        Assert.Equal(["tf2_descent_sheet_preview 1 aim:2 -"], rig.Lines.Sent);
    }

    [Fact]
    public void An_answer_to_an_older_ask_or_other_content_is_not_kept()
    {
        var rig = NewRig();
        rig.Cache.Ask("aim:2", "-");
        rig.Cache.Ask("aim:3", "-");

        rig.Cache.OnSheetPreview(Answer(1));
        rig.Cache.OnSheetPreview(Answer(2) with { Fingerprint = Content.Fingerprint + 1 });

        Assert.Null(rig.Cache.Ask("aim:3", "-"));
    }

    [Fact]
    public void New_sheet_numbers_ask_the_same_change_again()
    {
        var rig = NewRig();
        rig.Cache.Ask("-", "backpack:3");
        rig.Cache.OnSheetPreview(Answer(1));

        rig.Numbers.Sheet = Sheet(armour: 9);

        Assert.Null(rig.Cache.Ask("-", "backpack:3"));
        Assert.Equal("tf2_descent_sheet_preview 2 - backpack:3", rig.Lines.Sent[^1]);
    }

    [Fact]
    public void An_unanswered_ask_is_made_again_after_the_retry()
    {
        var rig = NewRig();
        rig.Cache.Ask("-", "backpack:3");
        rig.Clock.Now += Src.SheetPreviewCache.RetrySeconds / 2;
        rig.Cache.Ask("-", "backpack:3");
        Assert.Single(rig.Lines.Sent);

        rig.Clock.Now += Src.SheetPreviewCache.RetrySeconds;
        rig.Cache.Ask("-", "backpack:3");

        Assert.Equal(2, rig.Lines.Sent.Count);
    }

    //-------------------------------------------------------------------------
    // The lines
    //-------------------------------------------------------------------------

    [Fact]
    public void Only_the_rows_that_move_are_lines_up_better_and_down_worse()
    {
        var lines = new List<DescentStatDelta>();
        Src.PreviewNumbers.Lines(Answer(1, "", (Row(PreviewRows.Armour), 16), (Row(PreviewRows.LifeMax), 4),
                                            (Row(PreviewRows.CritTenths), 25)), Content, lines);

        Assert.Equal(
        [
            new DescentStatDelta("#Descent_Hud_Life", "10", "4", false),
            new DescentStatDelta("#Descent_Sheet_Armour", "10", "16", true),
            new DescentStatDelta("#Descent_Sheet_Crit", "1 %", "2.5 %", true),
        ], lines);
    }

    [Fact]
    public void The_damage_range_is_one_line()
    {
        var lines = new List<DescentStatDelta>();
        Src.PreviewNumbers.Lines(Answer(1, "", (Row(PreviewRows.DamageMin), 64), (Row(PreviewRows.DamageMax), 158)), Content, lines);

        Assert.Equal([new DescentStatDelta("#Descent_Sheet_Damage", "10 - 10", "64 - 158", true)], lines);
    }

    //-------------------------------------------------------------------------
    // The item tooltip's preview
    //-------------------------------------------------------------------------

    private sealed record ItemRig(Rig Rig, Src.ItemPointer Cells, Src.WarePointer Wares, TownCache Town, Views Views,
                                  Src.ItemPreviewSource Preview);

    private static ItemRig NewItemRig()
    {
        var rig = NewRig();
        var cells = new Src.ItemPointer(rig.Clock);
        var wares = new Src.WarePointer(rig.Clock);
        var town = new TownCache(Content);
        var views = new Views();
        return new ItemRig(rig, cells, wares, town, views,
                           new Src.ItemPreviewSource(cells, wares, rig.Items, town, Content, rig.Cache, views));
    }

    [Fact]
    public void A_backpack_item_under_the_pointer_asks_its_equip_and_shows_the_lines_that_move()
    {
        var r = NewItemRig();
        r.Rig.Items.Held.Add(Item(5, ItemContainer.Backpack, 3, "cap"));
        r.Cells.Report(3);

        Assert.True(r.Preview.Showing);
        Assert.True(r.Preview.Waiting);
        Assert.Equal("tf2_descent_sheet_preview 1 - backpack:3", r.Rig.Lines.Sent.Single());

        r.Rig.Cache.OnSheetPreview(Answer(1, "", (Row(PreviewRows.Armour), 16)));

        Assert.False(r.Preview.Waiting);
        Assert.Equal("", r.Preview.RefusalToken);
        Assert.Equal(new DescentStatDelta("#Descent_Sheet_Armour", "10", "16", true), Assert.Single(Enumerable.Range(0, r.Preview.DeltaCount).Select(r.Preview.Delta)));
    }

    [Fact]
    public void A_two_by_four_item_is_asked_by_its_key_the_top_left_cell()
    {
        // The grid reports an item's key from any cell of its footprint (DescentItemGridTests):
        // a launcher keyed at 12 covers 12, 13, 22, 23 ... 42, 43, and the pointer holds 12.
        var r = NewItemRig();
        r.Rig.Items.Held.Add(Item(5, ItemContainer.Backpack, 12, "rocket_launcher"));
        r.Cells.Report(12);

        Assert.True(r.Preview.Showing);
        Assert.True(r.Preview.Waiting);
        Assert.Equal("tf2_descent_sheet_preview 1 - backpack:12", r.Rig.Lines.Sent.Single());
    }

    [Fact]
    public void An_item_the_rules_refuse_shows_the_refusal_and_no_lines()
    {
        var r = NewItemRig();
        r.Rig.Items.Held.Add(Item(5, ItemContainer.Backpack, 3, "direct_hit"));
        r.Cells.Report(3);
        _ = r.Preview.Waiting;

        r.Rig.Cache.OnSheetPreview(Answer(1, "requirement"));

        Assert.Equal("#Descent_Tip_Cannot_requirement", r.Preview.RefusalToken);
        Assert.Equal(0, r.Preview.DeltaCount);
    }

    [Fact]
    public void An_equipped_item_shows_its_model_and_asks_what_taking_it_off_would_do()
    {
        // The user's ask of 2026-12-06: a worn item shows the same stats as a carried one, the
        // other way round ("If removed"); a loss reads red (after below before).
        var r = NewItemRig();
        int hat = Content.EquipSlots.ToList().FindIndex(e => e.Id == "hat");
        r.Rig.Items.Held.Add(Item(9, ItemContainer.Equipped, hat, "cap"));
        r.Views.Texture = 77;
        r.Cells.Report(-1 - hat);

        Assert.True(r.Preview.Showing);
        Assert.True(r.Preview.Removing);
        Assert.Equal(77, r.Preview.ViewTexture);
        Assert.True(r.Preview.Waiting);
        Assert.Equal($"tf2_descent_sheet_preview 1 - equipped:{hat}", r.Rig.Lines.Sent.Single());

        r.Rig.Cache.OnSheetPreview(Answer(1, "", (Row(PreviewRows.Armour), 4)));

        Assert.Equal(new DescentStatDelta("#Descent_Sheet_Armour", "10", "4", false), Assert.Single(Enumerable.Range(0, r.Preview.DeltaCount).Select(r.Preview.Delta)));
    }

    [Fact]
    public void A_carried_item_is_no_removal()
    {
        var r = NewItemRig();
        r.Rig.Items.Held.Add(Item(5, ItemContainer.Backpack, 3, "cap"));
        r.Cells.Report(3);

        Assert.False(r.Preview.Removing);
    }

    [Fact]
    public void A_potion_asks_no_preview()
    {
        var r = NewItemRig();
        string potion = Content.Bases.First(b => b.Kind == "potion").Id;
        r.Rig.Items.Held.Add(Item(5, ItemContainer.Backpack, 2, potion));
        r.Cells.Report(2);

        Assert.True(r.Preview.Showing);
        Assert.False(r.Preview.Waiting);
        Assert.Empty(r.Rig.Lines.Sent);
    }

    [Fact]
    public void A_ware_reported_after_the_grid_is_previewed_by_its_stock_id()
    {
        var r = NewItemRig();
        r.Rig.Items.Held.Add(Item(5, ItemContainer.Backpack, 3, "cap"));
        r.Town.OnTownWindow(new TownWindowView(TownScreen.Vendor, 0, TownStance.Armour, Content.Fingerprint, 20, 0, 0, [1, 2, 3],
                                               [75_000, 22_000, 3_000], "#Descent_Vendor_Hale", "#Descent_Vendor_Stance_Weapons", true));
        r.Town.OnVendorList(TownList.Stock, 1);
        r.Town.OnVendorWare(new VendorWareView(TownList.Stock, 0, 40, Item(31, ItemContainer.Backpack, -1, "helmet")));
        r.Cells.Report(3);
        r.Rig.Clock.Now += 0.1f;
        r.Wares.Report(0);

        _ = r.Preview.Waiting;

        Assert.Equal("tf2_descent_sheet_preview 1 - ware:31", r.Rig.Lines.Sent.Single());
    }

    [Fact]
    public void The_view_is_the_engine_surfaces_texture_once_drawn()
    {
        var r = NewItemRig();
        r.Rig.Items.Held.Add(Item(5, ItemContainer.Backpack, 3, "rocket_launcher"));
        r.Cells.Report(3);
        Assert.False(r.Preview.HasView);

        r.Views.Texture = 12;

        Assert.True(r.Preview.HasView);
        Assert.Equal(12, r.Preview.ViewTexture);
    }

    [Fact]
    public void Nothing_under_the_pointer_shows_nothing_and_asks_nothing()
    {
        var r = NewItemRig();

        Assert.False(r.Preview.Showing);
        Assert.Equal(0, r.Preview.ViewTexture);
        Assert.Empty(r.Views.Asked);
        Assert.Empty(r.Rig.Lines.Sent);
    }

    //-------------------------------------------------------------------------
    // The character sheet's preview
    //-------------------------------------------------------------------------

    private sealed record SheetRig(Rig Rig, Src.SheetPlan Plan, Src.SheetPreviewSource Preview);

    private static SheetRig NewSheetRig()
    {
        var rig = NewRig();
        var plan = new Src.SheetPlan(new Heroes(), rig.Numbers, Content, new Lines());
        return new SheetRig(rig, plan, new Src.SheetPreviewSource(plan, Content, rig.Cache));
    }

    [Fact]
    public void With_nothing_staged_the_sheet_preview_is_inactive_and_asks_nothing()
    {
        var s = NewSheetRig();

        Assert.False(s.Preview.Active);
        Assert.False(s.Preview.Moved(DescentSheetValue.Damage));
        Assert.Empty(s.Rig.Lines.Sent);
    }

    [Fact]
    public void Staged_points_are_asked_as_one_change_and_the_moved_values_read_after()
    {
        var s = NewSheetRig();
        s.Plan.Stage(Attr("aim"), 3);
        s.Plan.Stage(Attr("grit"), 1);
        Assert.False(s.Preview.Active);
        Assert.Equal("tf2_descent_sheet_preview 1 aim:3,grit:1 -", s.Rig.Lines.Sent.Single());

        s.Rig.Cache.OnSheetPreview(Answer(1, "", (Row(PreviewRows.DamageMin), 64), (Row(PreviewRows.DamageMax), 158),
                                          (PreviewRows.Resist(A, 2), 5)));

        Assert.True(s.Preview.Active);
        Assert.True(s.Preview.Moved(DescentSheetValue.Damage));
        Assert.Equal("64 - 158", s.Preview.After(DescentSheetValue.Damage));
        Assert.True(s.Preview.Better(DescentSheetValue.Damage));
        Assert.True(s.Preview.Moved(DescentSheetValue.Resist, 2));
        Assert.Equal("5 %", s.Preview.After(DescentSheetValue.Resist, 2));
        Assert.False(s.Preview.Better(DescentSheetValue.Resist, 2));
        Assert.False(s.Preview.Moved(DescentSheetValue.Armour));
        Assert.False(s.Preview.Moved(DescentSheetValue.Resist, 0));
    }

    [Fact]
    public void A_crit_move_under_the_plates_whole_percent_is_not_moved()
    {
        var s = NewSheetRig();
        s.Plan.Stage(Attr("aim"), 1);
        Assert.False(s.Preview.Active);   // the ask
        s.Rig.Cache.OnSheetPreview(Answer(1, "", (Row(PreviewRows.CritTenths), 11)));

        Assert.True(s.Preview.Active);
        Assert.False(s.Preview.Moved(DescentSheetValue.Crit));
    }

    [Fact]
    public void A_refused_spend_previews_nothing()
    {
        var s = NewSheetRig();
        s.Plan.Stage(Attr("aim"), 3);
        Assert.False(s.Preview.Active);   // the ask
        Assert.Single(s.Rig.Lines.Sent);
        s.Rig.Cache.OnSheetPreview(Answer(1, "NoPoints", (Row(PreviewRows.Armour), 16)));

        Assert.False(s.Preview.Active);
        Assert.False(s.Preview.Moved(DescentSheetValue.Armour));
    }

    [Fact]
    public void The_attribute_hint_reads_each_moved_total_now_and_after_the_whole_plan()
    {
        var s = NewSheetRig();
        var pointer = new Src.SheetPointer(s.Rig.Clock);
        var hover = new Src.SheetHoverSource(pointer, s.Rig.Numbers, Content, null!, s.Preview);
        s.Plan.Stage(Attr("aim"), 10);
        var answer = Answer(1);
        var before = (int[])answer.StatsBefore;
        var after = (int[])answer.StatsAfter;
        before[Stat("damage_bullet_pct")] = 200;
        after[Stat("damage_bullet_pct")] = 300;
        before[Stat("spread_pct")] = -60;
        after[Stat("spread_pct")] = -90;
        pointer.Report(Attr("aim"));
        _ = hover.LineCount;
        s.Rig.Cache.OnSheetPreview(answer);

        var lines = Enumerable.Range(0, hover.LineCount).Select(i => (hover.LineToken(i), hover.LineGood(i), hover.LineGoodNegative(i))).ToList();

        Assert.Contains(("#Descent_Stat_damage_bullet_pct", "+20 → +30", false), lines);
        Assert.Contains(("#Descent_Stat_spread_pct", "-6 → -9", false), lines);         // less spread is the better
        Assert.Contains(("#Descent_Stat_crit_chance_pct", "+0.1", false), lines);         // unmoved: what a point gives
    }

    [Fact]
    public void With_nothing_staged_the_attribute_hint_reads_what_a_point_gives()
    {
        var s = NewSheetRig();
        var pointer = new Src.SheetPointer(s.Rig.Clock);
        var hover = new Src.SheetHoverSource(pointer, s.Rig.Numbers, Content, null!, s.Preview);
        pointer.Report(Attr("aim"));

        var lines = Enumerable.Range(0, hover.LineCount).Select(i => (hover.LineToken(i), hover.LineGood(i), hover.LineGoodNegative(i))).ToList();

        Assert.Contains(("#Descent_Stat_damage_bullet_pct", "+1", false), lines);
        Assert.Contains(("#Descent_Stat_spread_pct", "-0.3", true), lines);
        Assert.Empty(s.Rig.Lines.Sent);
    }

    //-------------------------------------------------------------------------
    // The skill tooltip (the user's ask of 2026-12-06)
    //-------------------------------------------------------------------------

    private sealed class SkillRanks : client::TF2.Descent.Client.Items.IHeroSkillRanks
    {
        public int Rank { get; set; }
        public SkillWhy Why { get; set; } = SkillWhy.NoPoints;
        public bool Known => true;
        public int RankOf(int skill) => Rank;
        public SkillWhy WhyOf(int skill) => Why;
        public int NextLevelOf(int skill) => 6;
        public bool PrerequisitesMetOf(int skill) => true;
    }

    private static int SkillIndex(string id) => Content.Skills.ToList().FindIndex(s => s.Id == id);

    private static (Src.SkillHoverSource Hover, Rig Rig, Src.SkillPointer Pointer) SkillRig(int rank = 1)
    {
        var rig = NewRig();
        var pointer = new Src.SkillPointer(rig.Clock);
        return (new Src.SkillHoverSource(pointer, new SkillRanks { Rank = rank }, Content, rig.Cache), rig, pointer);
    }

    [Fact]
    public void A_skill_under_the_pointer_asks_its_next_rank_and_names_what_it_does()
    {
        var (hover, rig, pointer) = SkillRig();
        pointer.Report(SkillIndex("marksmanship"));

        Assert.Equal(("#Descent_SkillName_marksmanship", "1 / 5", "#Descent_SkillDesc_marksmanship"),
                     (hover.NameToken, hover.RankData, hover.DescriptionToken));
        Assert.Equal("#Descent_SkillWhy_NoPoints", hover.WhyToken);
        Assert.True(hover.Waiting);
        Assert.Equal("tf2_descent_sheet_preview 1 - skill:marksmanship", rig.Lines.Sent.Single());
    }

    [Fact]
    public void A_skills_own_numbers_read_this_rank_and_the_next_from_the_servers_rows()
    {
        var (hover, rig, pointer) = SkillRig();
        pointer.Report(SkillIndex("marksmanship"));
        _ = hover.Waiting;

        // marksmanship's stats: weapon damage, spread, projectile speed (in tenths): rank 1 and rank 2.
        rig.Cache.OnSheetPreview(Answer(1, "", (Row(PreviewRows.DamageMin), 12)) with
        {
            SkillBefore = [0, 0, 0, 50, -40, 30],
            SkillAfter = [0, 0, 0, 100, -80, 60],
        });

        var effects = Enumerable.Range(0, hover.EffectCount).Select(hover.Effect).ToList();
        Assert.Equal(
        [
            new DescentStatDelta("#Descent_Stat_damage_weapon_pct", "+5", "+10", true),
            new DescentStatDelta("#Descent_Stat_spread_pct", "-4", "-8", true),
            new DescentStatDelta("#Descent_Stat_projectile_speed_pct", "+3", "+6", true),
        ], effects);
        Assert.Contains(Enumerable.Range(0, hover.DeltaCount).Select(hover.Delta), d => d.NameToken == "#Descent_Sheet_Damage");
    }

    [Fact]
    public void An_actions_numbers_are_its_mana_cooldown_and_damage_a_dearer_cast_red()
    {
        var into = new List<DescentStatDelta>();
        var missile = Content.Skills[SkillIndex("patriot_missile")];

        Src.SkillHoverSource.Effects(missile, [80, 40, 610], [90, 40, 790], into);

        Assert.Equal(
        [
            new DescentStatDelta("#Descent_Hint_Mana", "8", "9", false),
            new DescentStatDelta("#Descent_Hint_Cooldown", "4 s", "4 s", true),
            new DescentStatDelta("#Descent_Sheet_Damage", "61", "79", true),
        ], into);
    }
}
