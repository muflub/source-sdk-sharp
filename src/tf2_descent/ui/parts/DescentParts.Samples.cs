using SourceSharp.Client.Ui;
using SourceSharp.Client.Ui.Toolkit;
using TF2.Descent.Client.Ui.Parts;

namespace TF2.Descent.Client.Ui.Screens;

// The parts' gallery (ui-screen loop step 2): each shared part drawn in the
// states it must look right in, over the busy backdrop like the HUD's life.
// Data names are ui.Data (game copy); every #Descent_* token lives in
// game/mod_tf2_descent/resource/tf2_descent_english.txt.

internal static class DescentPartGallery
{
    private static DescentItemView Item(string name, DescentRarity r, int dur = 0, int durMax = 0,
        bool id = true, bool broken = false, bool unusual = false)
        => new(name, r, 24, id, dur, durMax, 3, unusual, broken, false, false, SampleArt.Of(name));

    [UiGallery("ItemSlot", "stock, empty, locked, damaged, unusual, unidentified")]
    private static UiScreen Slots(UiSampleServices s)
    {
        var slot = new ItemSlot(SampleArt.Library(s));
        return new UiPartPreview("ItemSlot", (ref UiFrame ui) =>
        {
            using (ui.Panel().Pad(Space.S, Space.S).Fill(Tone.Surface))
                using (ui.Row(Space.S, Align.Centre))
                {
                    ui.Sub("stock", slot, new ItemSlotProps(Item("Force-A-Bonk", DescentRarity.Stock, 18, 40), false, false, false, false));
                    ui.Sub("empty", slot, new ItemSlotProps(null, false, false, false, false));
                    ui.Sub("locked", slot, new ItemSlotProps(null, true, false, false, false));
                    ui.Sub("vintage", slot, new ItemSlotProps(Item("Gunboats", DescentRarity.Vintage, 3, 40), false, false, true, false));
                    ui.Sub("broken", slot, new ItemSlotProps(Item("Deadhead", DescentRarity.Strange, 0, 40, true, true), false, false, false, false));
                    ui.Sub("unusual", slot, new ItemSlotProps(Item("Axe", DescentRarity.Unusual, unusual: true), false, false, false, true));
                    ui.Sub("unknown", slot, new ItemSlotProps(Item("Charged USP", DescentRarity.Australium, id: false), false, true, false, false));
                }
        });
    }

    /// <summary>Pictures in wells of every shape (L31): the doll's short wide cell, a 2x2, a 2x3 and a
    /// 1x2 grid item, and an item whose picture binds nothing, which draws its name.</summary>
    [UiGallery("ItemSlot", "pictures: doll, 2x2, 2x3, 1x2, no picture")]
    private static UiScreen SlotPictures(UiSampleServices s)
    {
        var slot = new ItemSlot(SampleArt.Library(s));
        const float Two = 2 * ItemSlot.SizeDu + ItemGrid.GapDu, Three = 3 * ItemSlot.SizeDu + 2 * ItemGrid.GapDu;
        return new UiPartPreview("ItemSlot", (ref UiFrame ui) =>
        {
            using (ui.Panel().Pad(Space.S, Space.S).Fill(Tone.Surface))
                using (ui.Row(Space.S, Align.Start))
                {
                    ui.Sub("doll", slot, new ItemSlotProps(Item("Rocket Launcher", DescentRarity.Vintage, 40, 60), false, false, true, false,
                                                           WidthDu: BeltStrip.SlotDu, HeightDu: ItemSlot.SizeDu));
                    ui.Sub("helm", slot, new ItemSlotProps(Item("War Helm", DescentRarity.Stock, 30, 40), false, false, false, false,
                                                           WidthDu: Two, HeightDu: Two));
                    ui.Sub("shotgun", slot, new ItemSlotProps(Item("Shotgun", DescentRarity.Strange, 22, 40, unusual: true), false, false, false, false,
                                                              WidthDu: Two, HeightDu: Three));
                    ui.Sub("tome", slot, new ItemSlotProps(Item("Tome of Fireball", DescentRarity.Stock), false, false, false, false,
                                                           HeightDu: Two));
                    ui.Sub("bare", slot, new ItemSlotProps(Item("Vacillator", DescentRarity.Stock, 20, 40), false, false, false, false,
                                                           WidthDu: Two, HeightDu: Two));
                }
        });
    }

    [UiGallery("TownStatusLine", "refused, done, done with data")]
    private static UiScreen TownStatus(UiSampleServices s)
    {
        var line = new TownStatusLine();
        return new UiPartPreview("TownStatusLine", (ref UiFrame ui) =>
        {
            using (ui.Panel().Pad(Space.S, Space.S).Fill(Tone.Surface).Width(Size.Du(480)))
            {
                ui.Sub("refused", line, new TownStatusProps("#Descent_Town_not_enough_australium", "", true));
                ui.Sub("done", line, new TownStatusProps("#Descent_Town_Done_buy", "Rocket Launcher", false));
                ui.Sub("code", line, new TownStatusProps("#Descent_Town_Refused", "host:Conflict:lease_lost", true));
            }
        });
    }

    [UiGallery("ItemSlot", "inspectable: the corner button")]
    private static UiScreen SlotInspectable(UiSampleServices s)
    {
        var slot = new ItemSlot(SampleArt.Library(s));
        return new UiPartPreview("ItemSlot", (ref UiFrame ui) =>
        {
            using (ui.Panel().Pad(Space.S, Space.S).Fill(Tone.Surface))
                using (ui.Row(Space.S, Align.Centre))
                {
                    ui.Sub("inspecting", slot,
                        new ItemSlotProps(Item("Force-A-Bonk", DescentRarity.Unusual, unusual: true),
                                          false, false, false, false, true, 3, new FakeInspectActions()));
                    ui.Sub("plain", slot,
                        new ItemSlotProps(Item("Force-A-Bonk", DescentRarity.Unusual, unusual: true),
                                          false, false, false, false));
                }
        });
    }

    // The inspect modal's two views (the plan's 7: the texture handle is the
    // engine's surface; the preview stamps it, so the picture names it). The
    // hidden state draws nothing and therefore gets no gallery entry.
    [UiGallery("InspectModal", "weapon alone")]
    private static UiScreen InspectWeapon(UiSampleServices s)
        => new UiPanelPreview("InspectModal",
            new InspectModal(new FakeInspect(), new FakeInspectActions()), layer: UiLayerKind.Menu);

    [UiGallery("InspectModal", "mounted on the hero")]
    private static UiScreen InspectMounted(UiSampleServices s)
        => new UiPanelPreview("InspectModal",
            new InspectModal(new FakeInspect { Mounted = true }, new FakeInspectActions()),
            layer: UiLayerKind.Menu);

    // The vendor's 3D portrait (plan 7: the surface is the engine's, the
    // panel declares it): the stall with the portrait injected mid-sentence
    // (the texture stamp names the surface, the right column's plate layers
    // over it). The plain stall is what every vendor sample already draws,
    // so the gallery carries the declared-surface state alone.
    [UiSample("portrait-identify")]
    private static UiScreen Portrait(UiSampleServices s)
    {
        if (!s.Has<IUiWindowStore>())
            s.Add<IUiWindowStore>(new MemoryWindowStore());
        s.Add<IDescentVendor>(new FakeWareVendor
        {
            Kind = DescentVendorKind.Identify,
            VendorNameToken = "#Descent_Vendor_Spy",
            StanceToken = "#Descent_Vendor_Stance_Identify",
            PlayerAustralium = 900,
            ServiceFee = 45,
            BuyWares = [],
            SellWares = [],
        });
        s.Add<IDescentItemGridSource>(new FakeWareGrid
        {
            Capacity = 40,
            Items =
            [
                new DescentItemView("Unidentified Revolver", DescentRarity.Vintage, 17,
                                    false, 6, 10, 0, false, false, false, false),
            ],
            Sizes = [(2, 2)],
        });
        s.Add<IDescentVendorActions>(new FakeWareActions());
        s.Add<IDescentVendorHover>(new FakeWareHover());
        s.Add<IDescentItemHover>(new FakeVendorItemHover());
        s.Add<IDescentVendorPortrait>(new FakeGalleryPortrait());
        SampleArt.Seed(s);
        return s.Create<Vendor>();
    }

    [UiGallery("OrbPair", "healthy")]
    private static UiScreen OrbsFull(UiSampleServices s)
    {
        s.Add<IDescentVitals>(new FakeVitals());
        return new UiPanelPreview("OrbPair", s.Create<OrbPair>());
    }

    [UiGallery("OrbPair", "low life, mid mana")]
    private static UiScreen OrbsLow(UiSampleServices s)
        => new UiPanelPreview("OrbPair", new OrbPair(new FakeVitals { Life = 18, LifeMax = 140, Mana = 44, ManaMax = 120 }));

    [UiGallery("BeltStrip", "two potions, one on cooldown")]
    private static UiScreen Belt(UiSampleServices s)
        => new UiPanelPreview<BeltStripProps>("BeltStrip", new BeltStrip(new FakeBelt { SlotReady = false, Names = ["Healing Buff", "Vitality", "", ""], Counts = [4, 1, 0, 0] }, SampleArt.Library(s)), default);

    [UiGallery("BeltStrip", "armed to move a potion, slot 2 picked")]
    private static UiScreen BeltArmed(UiSampleServices s)
        => new UiPanelPreview<BeltStripProps>("BeltStrip", new BeltStrip(new FakeBelt { Names = ["Sandvich Bite", "Bonk! Shot", "", ""], Counts = [2, 1, 0, 0], Icons = [SampleArt.Sandvich, SampleArt.Bonk, "", ""] }, SampleArt.Library(s)),
                                              new BeltStripProps(OnSlot: _ => { }, Picked: 1), layer: UiLayerKind.Menu);

    [UiGallery("SkillSlotsStrip", "cooling down, one charging")]
    private static UiScreen SkillSlots(UiSampleServices s)
        => new UiPanelPreview<SkillSlotsProps>("SkillSlotsStrip", new SkillSlotsStrip(new FakeSkillSlots
        {
            Names = ["#Descent_SkillName_patriot_missile", "#Descent_SkillName_rocket_leap", "", "#Descent_SkillName_rain_of_freedom", "", ""],
            Cooldowns = [0.6f, 0f, 0f, 0.2f, 0f, 0f],
            Charging = 2,
        }), default);

    [UiGallery("SkillSlotsStrip", "armed to take a skill")]
    private static UiScreen SkillSlotsArmed(UiSampleServices s)
        => new UiPanelPreview<SkillSlotsProps>("SkillSlotsStrip", new SkillSlotsStrip(new FakeSkillSlots()),
                                               new SkillSlotsProps(Armed: true, OnSlot: _ => { }), layer: UiLayerKind.Menu);

    [UiGallery("StatusRow", "a refusal shown")]
    private static UiScreen Status(UiSampleServices s)
        => new UiPanelPreview("StatusRow", new StatusRow(new FakeWindowStatus()), layer: UiLayerKind.Menu);

    [UiGallery("PartyPill", "healthy, low, downed, hardcore, reviving")]
    private static UiScreen Pills(UiSampleServices s)
        => new UiPartPreview("PartyPill", (ref UiFrame ui) =>
        {
            var pill = new PartyPill();
            // Judged on the opaque Surface the HUD and the downed overlay
            // actually put them on: a Scrim fill hides the chip's contrast
            // from the lint (the downed lane found HC in Danger measured
            // 4.4:1 over an opaque Surface).
            using (ui.Panel().Fill(Tone.Surface).Pad(Space.S, Space.S))
            using (ui.Column(Space.S, Align.Start))
            {
                ui.Sub("a", pill, new PartyPillProps(new DescentPartyMember("Bugha", "#Descent_Class_Soldier", 18, 140, 140, false, true, false, 0, false), true, false));
                ui.Sub("b", pill, new PartyPillProps(new DescentPartyMember("Sentry", "#Descent_Class_Engineer", 16, 22, 130, false, false, true, 0, false), true, false));
                ui.Sub("c", pill, new PartyPillProps(new DescentPartyMember("Dr. Grordison", "#Descent_Class_Medic", 17, 0, 118, true, false, false, 1234, false), true, false));
                ui.Sub("d", pill, new PartyPillProps(new DescentPartyMember("Merasmus", "#Descent_Class_Spy", 17, 88, 110, true, false, false, 96, false), true, true));
            }
        });

    [UiGallery("XpBar", "mid, points waiting")]
    private static UiScreen Xp(UiSampleServices s)
    {
        var xp = new FakeXp { AttributePoints = 2, SkillPoints = 1 };
        return new UiPanelPreview("XpBar", new XpBar(xp, new FakeLevelUp(), new LevelUpHint(xp, new FakeHeroKeys())));
    }

    [UiGallery("XpBar", "just levelled")]
    private static UiScreen XpLevelled(UiSampleServices s)
    {
        var xp = new FakeXp { Level = 19, Xp = 240, XpToNext = 13_600, AttributePoints = 5, SkillPoints = 1 };
        return new UiPanelPreview("XpBar", new XpBar(xp, new FakeLevelUp { Since = 0.1f, Level = 19 }, new LevelUpHint(xp, new FakeHeroKeys())));
    }

    [UiGallery("XpBar", "nothing to spend")]
    private static UiScreen XpSpent(UiSampleServices s)
    {
        var xp = new FakeXp { SkillPoints = 0 };
        return new UiPanelPreview("XpBar", new XpBar(xp, new FakeLevelUp(), new LevelUpHint(xp, new FakeHeroKeys())));
    }

    [UiGallery("LevelUpBanner", "level 19")]
    private static UiScreen Banner(UiSampleServices s)
        => new UiPanelPreview("LevelUpBanner", new LevelUpBanner(new FakeLevelUp { Since = 0.1f, Level = 19 }));

    [UiGallery("RankPips", "filled, empty, item-bonus")]
    private static UiScreen Pips(UiSampleServices s)
        => new UiPartPreview("RankPips", (ref UiFrame ui) =>
        {
            var pips = new RankPips();
            using (ui.Panel().Fill(Tone.Surface).Pad(Space.S, Space.S))
            using (ui.Column(Space.S, Align.Start))
            {
                ui.Sub("full", pips, new RankPipsProps(3, 3, 0));
                ui.Sub("some", pips, new RankPipsProps(1, 3, 0));
                ui.Sub("bonus", pips, new RankPipsProps(1, 3, 1));
            }
        });

    [UiGallery("NumberPlate", "stat, resistance")]
    private static UiScreen Plates(UiSampleServices s)
        => new UiPartPreview("NumberPlate", (ref UiFrame ui) =>
        {
            var plate = new NumberPlate();
            using (ui.Panel().Fill(Tone.Surface).Pad(Space.S, Space.S))
            using (ui.Column(Space.S, Align.Start))
            {
                ui.Sub("a", plate, new NumberPlateProps("45", DescentPaints.Raised, Text.Number, 96));
                ui.Sub("b", plate, new NumberPlateProps("50 %", (UiPaint)Tone.Text, Text.Number, 96));
                ui.Sub("c", plate, new NumberPlateProps("72 / 75", DescentPaints.Capped, Text.Number, 120));
            }
        });

    [UiGallery("AutomapCanvas", "revealed rooms")]
    private static UiScreen Map(UiSampleServices s)
        => new UiPanelPreview<AutomapProps>("AutomapCanvas", new AutomapCanvas(new FakeAutomap()), new AutomapProps(480, 480));

    [UiGallery("AutomapCanvas", "one storey")]
    private static UiScreen MapFlat(UiSampleServices s)
        => new UiPanelPreview<AutomapProps>("AutomapCanvas", new AutomapCanvas(new FakeAutomapFlat()), new AutomapProps(240, 240));

    [UiGallery("AutomapCanvas", "the town, the corner minimap's size")]
    private static UiScreen MapTown(UiSampleServices s)
        => new UiPanelPreview<AutomapProps>("AutomapCanvas", new AutomapCanvas(TF2.Descent.Client.Ui.Screens.FakeBigMap.Town()),
                                            new AutomapProps(240, 180, HeroHeading: true));

    [UiGallery("RarityChip", "the ladder")]
    private static UiScreen Ladder(UiSampleServices s)
        => new UiPartPreview("RarityChip", (ref UiFrame ui) =>
        {
            var chip = new RarityChip();
            using (ui.Row(Space.M, Align.Centre))
                for (DescentRarity r = 0; r <= DescentRarity.Australium; r++)
                    ui.Sub($"chip{(int)r}", chip, r);
        });

    [UiGallery("ItemGrid", "items of every size, two on the withdraw-only strip")]
    private static UiScreen Grid(UiSampleServices s)
        => new UiPanelPreview<ItemGridProps>("ItemGrid", new ItemGrid(new ItemSlot(SampleArt.Library(s))),
            new ItemGridProps(new FakeGrid(), null, null));

    /// <summary>A picked item's drop previewed where it fits: the accent footprint over free cells.</summary>
    [UiGallery("ItemGrid", "drop preview: fits")]
    private static UiScreen GridDropFits(UiSampleServices s)
    {
        var part = new ItemGrid(new ItemSlot(SampleArt.Library(s)));
        part.Point(38);
        var grid = new FakeGrid();
        return new UiPanelPreview<ItemGridProps>("ItemGrid", part,
            new ItemGridProps(grid, null, i => { }, Picked: grid.Item(0).Key, UseEmpty: true));
    }

    /// <summary>A picked item's drop previewed over two items: the danger footprint (the server would refuse).</summary>
    [UiGallery("ItemGrid", "drop preview: refused")]
    private static UiScreen GridDropRefused(UiSampleServices s)
    {
        var part = new ItemGrid(new ItemSlot(SampleArt.Library(s)));
        part.Point(11);
        var grid = new FakeGrid();
        return new UiPanelPreview<ItemGridProps>("ItemGrid", part,
            new ItemGridProps(grid, null, i => { }, Picked: grid.Item(11).Key, UseEmpty: true));
    }

    [UiGallery("ItemTooltip", "hovered, unidentified")]
    private static UiScreen TipHidden(UiSampleServices s)
        => new UiPanelPreview("ItemTooltip", new ItemTooltip(new FakeHover { Unid = true }),
            layer: UiLayerKind.Menu);

    [UiGallery("ItemTooltip", "identified, durability, compare")]
    private static UiScreen TipFull(UiSampleServices s)
        => new UiPanelPreview("ItemTooltip", new ItemTooltip(new FakeHover()), layer: UiLayerKind.Menu);

    [UiGallery("ItemTooltip", "the model turning, stat changes up and down")]
    private static UiScreen TipPreview(UiSampleServices s)
        => new UiPanelPreview("ItemTooltip", new ItemTooltip(new FakeHover(), FakeItemPreview.Changes()), layer: UiLayerKind.Menu);

    [UiGallery("ItemTooltip", "the rules refuse the equip")]
    private static UiScreen TipRefused(UiSampleServices s)
        => new UiPanelPreview("ItemTooltip", new ItemTooltip(new FakeHover(), FakeItemPreview.Refused()), layer: UiLayerKind.Menu);

    [UiGallery("ItemTooltip", "waiting on the server, no model")]
    private static UiScreen TipWaiting(UiSampleServices s)
        => new UiPanelPreview("ItemTooltip", new ItemTooltip(new FakeHover(), new FakeItemPreview { Waiting = true }),
                              layer: UiLayerKind.Menu);

    [UiGallery("AttributeRow", "base, raised, cursed, capped, plus")]
    private static UiScreen AttrRows(UiSampleServices s)
        => new UiPartPreview("AttributeRow", (ref UiFrame ui) =>
        {
            var attr = new AttributeRow();
            using (ui.Panel().Pad(Space.S, Space.S).Fill(Tone.Surface))
            using (ui.Column(Space.S, Align.Start))
            {
                ui.Sub("a0", attr, new AttributeRowProps(0, new DescentAttribute("#Descent_Attr_Brawn", 12, 12, 62, 0), false, null));
                ui.Sub("a1", attr, new AttributeRowProps(1, new DescentAttribute("#Descent_Attr_Smarts", 10, 14, 62, 0), false, null));
                ui.Sub("a2", attr, new AttributeRowProps(2, new DescentAttribute("#Descent_Attr_Aim", 11, 8, 62, 0), false, null));
                ui.Sub("a3", attr, new AttributeRowProps(3, new DescentAttribute("#Descent_Attr_Grit", 62, 66, 62, 0), true, null));
            }
        });

    [UiGallery("ResistRow", "mid, at cap")]
    private static UiScreen ResistRows(UiSampleServices s)
        => new UiPartPreview("ResistRow", (ref UiFrame ui) =>
        {
            var resist = new ResistRow();
            using (ui.Panel().Pad(Space.S, Space.S).Fill(Tone.Surface))
            using (ui.Column(Space.S, Align.Start))
            {
                ui.Sub("r0", resist, new ResistRowProps(DescentDamageTypes.Fire, 30, 75));
                ui.Sub("r1", resist, new ResistRowProps(DescentDamageTypes.Blast, 21, 75));
                ui.Sub("r2", resist, new ResistRowProps(DescentDamageTypes.Bullet, 44, 75));
                ui.Sub("r3", resist, new ResistRowProps(DescentDamageTypes.Shock, 75, 75));
            }
        });

    [UiGallery("NumberField", "fee rows")]
    private static UiScreen FeeFields(UiSampleServices s)
        => new UiPartPreview("NumberField", (ref UiFrame ui) =>
        {
            var field = new NumberField();
            using (ui.Panel().Pad(Space.S, Space.S).Fill(Tone.Surface))
            using (ui.Column(Space.S, Align.Start))
            {
                ui.Sub("f0", field, new NumberFieldProps("#Descent_Field_RepairFee", "120", (UiPaint)Tone.Text));
                ui.Sub("f1", field, new NumberFieldProps("#Descent_Field_RepairAll", "840", (UiPaint)Tone.Warning));
            }
        });

    [UiGallery("SkillCard", "buyable, pips, locked by tier, locked by prereq")]
    private static UiScreen SkillCards(UiSampleServices s)
        => new UiPartPreview("SkillCard", (ref UiFrame ui) =>
        {
            var skill = new SkillCard();
            using (ui.Row(Space.M, Align.Start))
            {
                ui.Sub("s0", skill, new SkillCardProps(
                    new DescentSkill(1, "#Descent_Skill_RocketJump", DescentSkillKind.Action,
                        2, 5, 1, 1, 1, 18, true, true, "12 / 10 s", "", "", true), null, null));
                ui.Sub("s1", skill, new SkillCardProps(
                    new DescentSkill(2, "#Descent_Skill_FamilyBullet", DescentSkillKind.UpgradeFamily,
                        1, 3, 0, 2, 8, 18, true, false, "", "", "#Descent_Skill_RocketJump", true), null, null));
                ui.Sub("s2", skill, new SkillCardProps(
                    new DescentSkill(3, "#Descent_Skill_Barrage", DescentSkillKind.Capstone,
                        0, 1, 0, 4, 24, 18, false, false, "", "", "", false), null, null));
                ui.Sub("s3", skill, new SkillCardProps(
                    new DescentSkill(4, "#Descent_Skill_ReloadLoop", DescentSkillKind.UpgradeTriggered,
                        0, 4, 0, 2, 1, 18, true, false, "", "", "", false), null, null));
            }
        });

    [UiGallery("MetalPockets", "three stacks")]
    private static UiScreen Metals(UiSampleServices s)
        => new UiPanelPreview<MetalPocketsProps>("MetalPockets", new MetalPockets(),
            new MetalPocketsProps(8, 3, 1));

    [UiGallery("CoinLabel", "amount, short")]
    private static UiScreen Coins(UiSampleServices s)
        => new UiPartPreview("CoinLabel", (ref UiFrame ui) =>
        {
            var coin = new CoinLabel();
            using (ui.Panel().Pad(Space.S, Space.S).Fill(Tone.Surface))
            using (ui.Column(Space.S, Align.Start))
            {
                ui.Sub("c0", coin, new CoinLabelProps(1043, false));
                ui.Sub("c1", coin, new CoinLabelProps(52, true));
            }
        });

    // The four hover screens draw the tip's ordinary states (title, one or
    // two copy lines, a good pinned value). The gallery takes the two the
    // screens never show: a cost pinned at a line (the red rungs) and a
    // value that reads as plain text, on a tip with no subtitle.
    [UiGallery("HintTip", "cost line, plain value")]
    private static UiScreen Hint(UiSampleServices s)
        => new UiPanelPreview("HintTip", new HintTip(new GalleryTip()), UiAnchor.Centre, UiLayerKind.Menu);

    /// <summary>A fixed tip: the part reads its subject through
    /// <see cref="IDescentHintTip"/>, so the gallery gives it one.</summary>
    private sealed class GalleryTip : IDescentHintTip
    {
        public bool Active => true;
        public string TitleToken => "#Descent_Attr_Grit";
        public string TitleData => string.Empty;
        public string SubtitleData => string.Empty;
        public int LineCount => 2;
        public string LineToken(int i) => i == 0 ? "#Descent_Attr_Grit_Detail" : string.Empty;
        public string LineData(int i) => i == 0 ? string.Empty : "Wearing it costs speed; the belt buckle keeps it honest.";
        public string LineGood(int i) => i == 0 ? "-3" : null!;
        public bool LineGoodNegative(int i) => true;
        public string ValueToken(int i) => string.Empty;
        public string ValueData(int i) => "cap 20";
        public bool ValueGood(int i) => false;
    }
}

/// <summary>The gallery's portrait source: the stall is talking, the engine
/// has sent the render (handle 41; the preview stamps it).</summary>
file sealed class FakeGalleryPortrait : IDescentVendorPortrait
{
    public bool Active => true;
    public int Texture => 41;
}

/// <summary>A fixed inspect subject for the modal's gallery: a Strange
/// shotgun with both engine surfaces sent. <see cref="Mounted"/> flips the
/// showing view, as the view-model's answer to the tab does.</summary>
file sealed class FakeInspect : IDescentInspect
{
    public bool Mounted { get; init; }
    public bool Showing => true;
    public DescentItemView? Item => new("The Back Scatter", DescentRarity.Strange, 21,
                                        true, 40, 82, 3, false, false, false, true);
    public bool ShowsMounted => Mounted;
    public bool HasWeaponSurface => true;
    public int WeaponTexture => 21;
    public bool HasMountedSurface => true;
    public int MountedTexture => 22;
    public string CharacterName => "Sentry";
}

/// <summary>The modal gallery's sink: the taps land here; the faked
/// view-model does not move, so the preview shows one view at a time.</summary>
file sealed class FakeInspectActions : IDescentInspectActions
{
    public int LastCell { get; private set; } = -1;
    public int Closes { get; private set; }
    public bool? LastMounted { get; private set; }
    public void OpenInspect(int slotOrCell) => LastCell = slotOrCell;
    public void Close() => Closes++;
    public void ShowMounted(bool mounted) => LastMounted = mounted;
}

/// <summary>
/// A grid for the samples (plan_descent_logic, 2026-12-06): <see cref="Items"/> packed in order
/// at the first fit the rules use (the columns left to right, each top to bottom), each its
/// <see cref="Sizes"/> entry's cells (one cell when it has none); an item that fits nowhere goes
/// to the next withdraw-only key past <see cref="Capacity"/>. A null item leaves no item. With
/// <see cref="Keys"/>, an item goes at its key instead (a key of -1 still packs).
/// </summary>
public class FakeItemGrid : IDescentItemGridSource
{
    private DescentGridItem[]? _packed;

    public DescentItemView?[] Items { get; init; } = [];
    public (int W, int H)[] Sizes { get; init; } = [];
    public int[] Keys { get; init; } = [];
    public int Columns { get; init; } = 10;
    public int Capacity { get; init; } = 60;

    /// <summary>An item's cells when <see cref="Sizes"/> has none for it; one cell without it.</summary>
    public Func<DescentItemView, (int W, int H)>? SizeBy { get; init; }

    private DescentGridItem[] Packed => _packed ??= Pack();

    public int ItemCount => Packed.Length;
    public DescentGridItem Item(int i) => Packed[i];
    public int UsedCells
    {
        get
        {
            int used = 0;
            foreach (var it in Packed)
                if (!it.WithdrawOnly)
                    used += it.Width * it.Height;
            return used;
        }
    }
    public int KeySpan
    {
        get
        {
            int span = Capacity;
            foreach (var it in Packed)
                span = Math.Max(span, it.Key + 1);
            return span;
        }
    }
    public bool Overflow
    {
        get
        {
            foreach (var it in Packed)
                if (it.WithdrawOnly)
                    return true;
            return false;
        }
    }
    public DescentItemView? Cell(int key)
    {
        foreach (var it in Packed)
            if (it.Key == key)
                return it.Item;
        return null;
    }

    private DescentGridItem[] Pack()
    {
        int cols = Columns, rows = Capacity / cols;
        var taken = new bool[rows * cols];
        var packed = new List<DescentGridItem>();
        int next = rows * cols;
        for (int i = 0; i < Items.Length; i++)
        {
            if (Items[i] is not { } view)
                continue;
            var (w, h) = i < Sizes.Length ? Sizes[i] : SizeBy?.Invoke(view) ?? (1, 1);
            int key = i < Keys.Length && Keys[i] >= 0 ? Keys[i] : Fit(taken, cols, rows, w, h);
            if (key < 0)
                key = next++;
            int row = key / cols, col = key % cols;
            bool inside = key < rows * cols && col + w <= cols && row + h <= rows;
            if (key < rows * cols)
                for (int r = row; r < Math.Min(rows, row + h); r++)
                    for (int c = col; c < Math.Min(cols, col + w); c++)
                        taken[r * cols + c] = true;
            packed.Add(new DescentGridItem(key, w, h, view, !inside));
        }
        return [.. packed];
    }

    private static int Fit(bool[] taken, int cols, int rows, int w, int h)
    {
        for (int col = 0; col + w <= cols; col++)
            for (int row = 0; row + h <= rows; row++)
            {
                bool free = true;
                for (int r = row; r < row + h && free; r++)
                    for (int c = col; c < col + w && free; c++)
                        free = !taken[r * cols + c];
                if (free)
                    return row * cols + col;
            }
        return -1;
    }
}

/// <summary>A backpack for the grid gallery: rarity ladder, an unidentified, a broken
/// weapon, items of every size, and two past the capacity (the 2d withdraw-only strip).</summary>
file sealed class FakeGrid : FakeItemGrid
{
    public FakeGrid()
    {
        Capacity = 40;
        Items =
        [
            new DescentItemView("Force-A-Nature", DescentRarity.Vintage, 21, true, 65, 65, 3, false, false, false, false, SampleArt.Of("Force-A-Nature")),
            new DescentItemView("The Back Scatter", DescentRarity.Stock, 14, true, 40, 82, 2, false, false, false, false, SampleArt.Of("The Back Scatter")),
            new DescentItemView("The Equalizer", DescentRarity.Stock, 24, true, 90, 90, 1, false, false, false, false, SampleArt.Of("The Equalizer")),
            new DescentItemView("The Disciplinary Action", DescentRarity.Stock, 9, true, 0, 100, 1, false, true, false, false, SampleArt.Of("The Disciplinary Action")),
            new DescentItemView("Strange Resistance Band", DescentRarity.Strange, 15, true, 25, 25, 2, false, false, false, false, SampleArt.Of("Strange Resistance Band")),
            new DescentItemView("Unusual Taunt Hat", DescentRarity.Unusual, 7, true, 11, 11, 1, true, false, false, false, SampleArt.Of("Unusual Taunt Hat")),
            new DescentItemView("Australium Butterfly Knife", DescentRarity.Australium, 22, true, 30, 30, 4, false, false, false, false, SampleArt.Of("Australium Butterfly Knife")),
            new DescentItemView("The Crossup Contract", DescentRarity.Stock, 5, false, 10, 10, 0, false, false, false, false, SampleArt.Of("The Crossup Contract")),
            new DescentItemView("The Sandman", DescentRarity.Vintage, 11, true, 33, 55, 3, false, false, true, false, SampleArt.Of("The Sandman")),
            new DescentItemView("DeMatterializer", DescentRarity.Stock, 18, true, 55, 55, 2, false, false, false, true, SampleArt.Of("DeMatterializer")),
            new DescentItemView("Aged Bonk Hat", DescentRarity.Vintage, 4, true, 8, 8, 1, false, false, false, false, SampleArt.Of("Aged Bonk Hat")),
            new DescentItemView("The Catted Pilot", DescentRarity.Strange, 19, true, 45, 45, 3, false, false, false, false, SampleArt.Of("The Catted Pilot")),
            new DescentItemView("Iron Bomber", DescentRarity.Vintage, 12, true, 30, 30, 1, false, false, false, false, SampleArt.Of("Iron Bomber")),
        ];
        Sizes = [(2, 3), (2, 3), (2, 3), (1, 3), (1, 1), (2, 2), (1, 3), (1, 2), (1, 3), (2, 3), (2, 2), (2, 4), (2, 3)];
    }
}

/// <summary>A hovered item for the tooltip gallery: affix rows, a curse, durability,
/// an unmet requirement, and the equipped-item compare with one rising and one
/// falling delta. <see cref="Unid"/> swaps to the D22 unidentified shape.</summary>
file sealed class FakeHover : IDescentItemHover
{
    public bool Unid { get; init; }

    public bool Hovering => true;
    public DescentItemView Item => Unid
        ? new DescentItemView("Strange Bonk! Helmet", DescentRarity.Strange, 12, false, 20, 20, 0, false, false, false, false)
        : new DescentItemView("The Back Scatter", DescentRarity.Vintage, 21, true, 40, 82, 3, false, false, false, true);
    public int AffixLineCount => Unid ? 0 : 3;
    public DescentAffixLine AffixLine(int i) => Unid ? default : i switch
    {
        0 => new DescentAffixLine("of Precision", 4, "#Descent_AffixStat_crit_chance_pct", "+4%"),
        1 => new DescentAffixLine("of Reloading", 14, "#Descent_AffixStat_mult_reload_time", "+14%"),
        _ => new DescentAffixLine("Exposed", -20, "#Descent_AffixStat_resist_bullet_pct", "-20%", Cursed: true),
    };
    public string Family => "shotgun";
    public string UnusualEffect => "";
    public string RequirementToken => "#Descent_Req_Brawn";
    public int RequirementValue => 14;
    public bool RequirementMet => false;
    public bool CompareHas => !Unid;
    public DescentItemView CompareItem =>
        new DescentItemView("The Screamer", DescentRarity.Stock, 19, true, 55, 55, 2, false, false, false, false);
    public int CompareAffixCount => Unid ? 0 : 3;
    public DescentAffixLine CompareAffix(int i) => Unid ? default : i switch
    {
        0 => new DescentAffixLine("of Precision", 2, "#Descent_AffixStat_crit_chance_pct", "+2%"),
        1 => new DescentAffixLine("of Reloading", 8, "#Descent_AffixStat_mult_reload_time", "+8%"),
        _ => new DescentAffixLine("Exposed", -20, "#Descent_AffixStat_resist_bullet_pct", "-20%", Cursed: true),
    };
    public long Price => 0;
    public bool PriceCovered => true;
}

/// <summary>A single-storey reveal: the level's whole known world at once.</summary>
file sealed class FakeAutomapFlat : IDescentAutomap
{
    private readonly (float X, float Y, float W, float H)[] Rooms =
    [
        (64, 448, 192, 192),
        (352, 352, 320, 192),
        (768, 320, 192, 128),
        (704, 640, 256, 192),
    ];

    public int RoomCount => Rooms.Length;
    public float RoomX(int r) => Rooms[r].X;
    public float RoomY(int r) => Rooms[r].Y;
    public float RoomW(int r) => Rooms[r].W;
    public float RoomH(int r) => Rooms[r].H;
    public int RoomStorey(int r) => 1;
    public bool RoomCurrentStorey(int r) => true;
    public bool RoomDiscovered(int r) => false;

    public int DoorStubCount => 3;
    public float DoorStubX(int i) => i switch { 0 => 256, 1 => 672, _ => 832 };
    public float DoorStubY(int i) => i switch { 0 => 512, 1 => 416, _ => 672 };
    public float DoorStubW(int i) => 4;
    public float DoorStubH(int i) => i == 2 ? 96 : 32;

    // Marker centres are ordinary map points; the canvas wraps each glyph and
    // stub in a zero-size box so the lint never compares them against the room
    // borders they sit on (see AutomapCanvas).
    private readonly DescentMarker[] Markers =
    [
        new(DescentMapMarker.Stairs, 3, 900, 700, 1),
        new(DescentMapMarker.Corpse, 1, 420, 420, 1),
        new(DescentMapMarker.Trap, 1, 560, 480, 1),
        new(DescentMapMarker.Portal, 0, 120, 536, 1),
    ];

    public int MarkerCount => Markers.Length;
    public DescentMarker Marker(int i) => Markers[i];
    public int StoreyCount => 1;
    public int HeroStorey => 1;
    public float HeroX => 300;
    public float HeroY => 448;
    public float HeroHeadingDeg => 0;
    public int FocusStorey => 1;
}

/// <summary>A window status line for the samples: a refusal's reason, shown.</summary>
public sealed class FakeWindowStatus : IDescentWindowStatus
{
    public bool Showing { get; init; } = true;
    public string Text { get; init; } = "Requirement not met: Direct Hit";
}

/// <summary>
/// The item preview a sample hands the tooltip (<see cref="IDescentItemPreview"/>): the
/// engine's view as a stamped handle (the preview marks it; the pixels are the engine's), and
/// the server's numbers before and after as the source would print them.
/// </summary>
public sealed class FakeItemPreview : IDescentItemPreview
{
    public bool Showing { get; init; } = true;
    public bool Removing { get; init; }
    public bool HasView => ViewTexture != 0;
    public int ViewTexture { get; init; }
    public bool Waiting { get; init; }
    public string RefusalToken { get; init; } = "";
    public DescentStatDelta[] Lines { get; init; } = [];
    public int DeltaCount => Lines.Length;
    public DescentStatDelta Delta(int i) => Lines[i];

    /// <summary>A launcher over the hero's own: more damage and crit, less armour (the old one's affix goes).</summary>
    public static FakeItemPreview Changes() => new()
    {
        ViewTexture = 31,
        Lines =
        [
            new("#Descent_Attr_Aim", "41", "47", true),
            new("#Descent_Sheet_Armour", "118", "104", false),
            new("#Descent_Sheet_Crit", "17 %", "18.5 %", true),
            new("#Descent_Sheet_Damage", "59 - 146", "64 - 158", true),
            new("#Descent_Type_Fire", "12 %", "8 %", false),
        ],
    };

    /// <summary>An item the hero's Now does not meet: the rules' refusal, no change.</summary>
    public static FakeItemPreview Refused() => new() { ViewTexture = 31, RefusalToken = "#Descent_Tip_Cannot_requirement" };

    /// <summary>Worn boots taken off: what they grant goes (every after lower, so red).</summary>
    public static FakeItemPreview Removal() => new()
    {
        Removing = true,
        ViewTexture = 31,
        Lines =
        [
            new("#Descent_Attr_Grit", "52", "45", false),
            new("#Descent_Hud_Life", "509", "481", false),
            new("#Descent_Sheet_Armour", "118", "100", false),
        ],
    };
}
