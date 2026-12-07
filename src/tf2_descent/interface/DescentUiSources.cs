namespace TF2.Descent.Client.Ui;

// THE DATA INTERFACES THE DESCENT SCREENS READ (docs/plans/descent_ui.md §4).
// Same contract as src/client/interface/Ui/UiSources.cs: a screen never sees
// the engine; index-and-count shapes so reading them each frame allocates
// nothing; one interface per concern, and a panel takes only what it reads.
// The wiring (netstate → these) lives in src/tf2_descent/client/Ui; the samples
// answer them with fixed data, which is what makes every screen previewable.
// In TF2.Descent.Client.Interface (plan_descent_logic UI1), not beside the
// screens: the UI loader holds the screen assembly in its own collectible
// context while the sources live on the game side, and the container resolves
// by interface identity, so both halves must name the one type the parent
// context holds. The namespace stays the screens' own.

/// <summary>Which of D5's rarity rungs an item sits on (0..4, the ladder order).</summary>
public enum DescentRarity : byte
{
    Stock,
    Vintage,
    Strange,
    Unusual,
    Australium,
}

/// <summary>What a <see cref="DescentItemSlot"/> holds: the 2i <c>ItemView</c> shape the server sends.</summary>
public readonly record struct DescentItemView(
    string BaseName,           // ui.Data: the item's base type, case kept
    DescentRarity Rarity,
    int ItemLevel,
    bool Identified,           // false: affixes and unusual hidden (D22) — the view carries none
    int Durability,
    int MaxDurability,         // 0 = no durability (never wear)
    int AffixCount,
    bool HasUnusual,           // the Star chip; its name only when Identified
    bool Broken,               // durability 0: equipped, grants nothing (D21)
    bool Inactive,             // an unmet requirement: contributes nothing (C.3)
    bool NegativeAffix,        // R28: at least one affix is a curse (red rows)
    string Icon = "");         // L31: the TF2 backpack material its cell draws (…_large), "" for none: the name stands in

/// <summary>
/// One affix line of an item tooltip (never present on an unidentified view): the affix's name and
/// value, and as the tooltip reads it, "+8 Aim": the stat it moves (a token), the value as shown
/// (signed, with % for a percent or a TF multiplier; "" for a flag such as indestructible), and
/// whether it is a curse (red; any other roll is green).
/// </summary>
public readonly record struct DescentAffixLine(string Name, int Value, string StatToken = "", string Shown = "", bool Cursed = false);

// ---- HUD --------------------------------------------------------------------

/// <summary>Life and mana, the two orbs: current and maximum each, and what a point of regen looks like.</summary>
public interface IDescentVitals
{
    bool HasHero { get; }
    int Life { get; }
    int LifeMax { get; }
    int Mana { get; }
    int ManaMax { get; }
}

/// <summary>The potion belt: four fixed slots with a shared cooldown (D16, A.5 Field Rations).</summary>
public interface IDescentBelt
{
    int SlotCount { get; }                       // 4
    string SlotName(int i);                      // ui.Data, "" for an empty slot
    string SlotIcon(int i);                      // the potion's backpack material (L31), "" for none
    int SlotCountOf(int i);                      // remaining uses
    bool SlotReady { get; }                      // the shared cooldown
}

/// <summary>The XP bar and the level-up chip.</summary>
public interface IDescentXp
{
    int Level { get; }
    long Xp { get; }
    long XpToNext { get; }                       // round(100·L^2.2), from the server
    int AttributePoints { get; }
    int SkillPoints { get; }
}

/// <summary>The local hero's last level-up, for the HUD's flourish: the XP bar's pulse and the banner.</summary>
public interface IDescentLevelUp
{
    float SinceLevelUp { get; }                  // seconds since it, on this level; negative when there was none
    int LevelReached { get; }                    // the level it reached
}

/// <summary>The keys bound now to the windows a hero spends his points in; empty when unbound.</summary>
public interface IDescentHeroKeys
{
    string CharSheetKey { get; }                 // stat points: the character sheet
    string SkillTreeKey { get; }                 // skill points: the skill tree
}

/// <summary>One party member, as the HUD's frames and the party window show them (R26).</summary>
public readonly record struct DescentPartyMember(
    string Name, string ClassToken, int Level,
    int Life, int LifeMax, bool Downed, bool Local, bool Hardcore,
    int DistanceUnits, bool OffLevel);

/// <summary>The party, up to four (R8).</summary>
public interface IDescentParty
{
    int MemberCount { get; }
    DescentPartyMember Member(int i);
}

/// <summary>The mini-boss or boss bar, when one is alive and in sight.</summary>
public interface IDescentBoss
{
    bool Present { get; }
    string Name { get; }                         // ui.Data: Sir Nukesalot (D13)
    int Life { get; }
    int LifeMax { get; }
    int PhaseCount { get; }                      // ticks along the bar
    int Phase { get; }                           // current, 0-based
}

/// <summary>The spell being cast or channelled (R27's actions).</summary>
public interface IDescentCastBar
{
    bool Casting { get; }
    string SpellName { get; }                    // ui.Data
    float Fraction { get; }                      // 0..1
    bool Interrupted { get; }
}

/// <summary>Equipped gear at or below a durability warning line (Phase 8's HUD warning).</summary>
public interface IDescentGearWarning
{
    bool Present { get; }
    string ItemName { get; }                     // ui.Data
    float Fraction { get; }
}
/// <summary>What the automap marks on a revealed room (2m's marker kinds).</summary>
public enum DescentMapMarker : byte
{
    Stairs,
    Boss,
    Corpse,           // a downed hero or a cleared pack worth looting
    Party,            // a party member's position
    ShrineUnused,
    ShrineUsed,
    Container,        // opened or openable
    ContainerLocked,  // needs a key or a kit
    Portal,           // the town return
    Trap,
    Fountain,         // a healing fountain

    // The town's stalls (its map: the town arm of the automap).
    Shop,             // the Vendor's weapons
    Identify,         // the Spy
    Healer,           // the Medic's potions
    Gambler,          // the Scout's crates
    Stash,            // the stash locker
    Repair,           // the Engineer's repair
    Armourer,         // the Engineer's armour
    Bench,            // the crafting bench
}

/// <summary>One attribute row of the sheet (C.1): base, rolled now, cap, and the pending +.</summary>
public readonly record struct DescentAttribute(
    string NameToken,      // #Descent_Attr_Brawn …
    int Base,              // class base + distributed points
    int Now,               // base + item modifiers (never below 1, C.1)
    int Cap,               // class cap (10 per level −1, plus set/covenant bonuses)
    int Pending);          // points staged by the sheet's + buttons, unconfirmed
/// <summary>One revealed marker.</summary>
public readonly record struct DescentMarker(DescentMapMarker Kind, int RoomIndex, float X, float Y, int Storey);

/// <summary>
/// The revealed room graph, as the server sent it (2m: a room's outline
/// arrives when it is revealed and not before; the client draws only this).
/// Rooms are axis-aligned rects on the layout generator's abstract du grid
/// (the room prefabs are boxes); doors are short ticks across a shared wall.
/// </summary>
public interface IDescentAutomap
{
    int RoomCount { get; }
    float RoomX(int room);
    float RoomY(int room);
    float RoomW(int room);
    float RoomH(int room);
    int RoomStorey(int room);
    bool RoomCurrentStorey(int room);             // the hero's storey, drawn brighter
    bool RoomDiscovered(int room);                // seen through a door, not entered: its outline only, fainter
    int DoorStubCount { get; }
    float DoorStubX(int i);
    float DoorStubY(int i);
    float DoorStubW(int i);
    float DoorStubH(int i);
    int MarkerCount { get; }
    DescentMarker Marker(int i);
    int StoreyCount { get; }
    int HeroStorey { get; }
    float HeroX { get; }
    float HeroY { get; }
    float HeroHeadingDeg { get; }
    int FocusStorey { get; }                       // the storey the view shows; the map screen's tabs set it
}

/// <summary>Whether the map overlay is up: Diablo's Tab map, drawn over the view with the HUD still live.</summary>
public interface IDescentMapOverlay
{
    bool Shown { get; }
}

/// <summary>The whole sheet: C.1's fields, left to right, in read order.</summary>
public interface IDescentSheet
{
    string Name { get; }                          // ui.Data
    string ClassToken { get; }                    // #Descent_Class_Soldier …
    int Level { get; }
    long Xp { get; }
    long XpToNext { get; }
    long Australium { get; }
    int AttributeCount { get; }                   // 4: Brawn, Smarts, Aim, Grit
    DescentAttribute Attribute(int i);
    int AttributePoints { get; }                  // points to distribute
    int Life { get; }
    int LifeMax { get; }
    int Mana { get; }
    int ManaMax { get; }
    int Armour { get; }
    int CritPercent { get; }
    int DamageMin { get; }
    int DamageMax { get; }                        // the equipped weapon's real range (C.1)
    int ResistCount { get; }                      // 4
    string ResistLabel(int i);                    // #Descent_Type_* / #Descent_Resist_*
    int ResistPercent(int i);
    int ResistCap { get; }                        // 75
    bool HasPartyReviveHint { get; }
    /// <summary>The vitals as they will read once the staged points apply
    /// (the sheet's preview ink); equal to the live values with nothing
    /// staged. The view-model computes them with the same formula the server
    /// uses — native code and screens never make the derived-stat decision.</summary>
    int PendingLifeMax { get; }
    int PendingManaMax { get; }
}

/// <summary>
/// The staged-spend contract (the sheet's apply/reset flow): + buttons stage
/// points on one attribute at a time; nothing reaches the server until the
/// hero applies the plan, and a reset hands every staged point back. The
/// staging itself lives in the sheet's view-model (the server is the apply's
/// endpoint), so the screen only ever reads <see cref="DescentAttribute.Pending"/>
/// and <see cref="IDescentSheet.PendingLife"/>-style previews of the plan.
/// </summary>
public interface IDescentSheetActions
{
    void Stage(int attributeIndex, int count);
    void Apply();
    void Reset();

    /// <summary>The attribute row or derived plate under the pointer (-1 on
    /// the other); the host's view-model builds the hint from it
    /// (see <see cref="IDescentSheetHover"/>).</summary>
    void Hover(int attributeIndex, int derivedIndex);
}

// ---- items, inventory, equipment (D4, R29) -----------------------------------

/// <summary>Which paper-doll slot a cell is. Fixed order; the amulet is R29's.</summary>
public enum DescentEquipSlot : byte
{
    Primary, Secondary, Melee, Hat, Body, Feet, Trinket1, Trinket2, Amulet,
}

/// <summary>The equipment slots and their earned/locked state (unearned = skill-gated, drawn locked).</summary>
public interface IDescentEquipment
{
    int SlotCount { get; }                        // 9
    DescentEquipSlot Slot(int i);
    bool SlotEarned(int i);
    DescentItemView? SlotItem(int i);             // null: empty
}
/// <summary>
/// One item of a grid (plan_descent_logic, 2026-12-06): its key (the top-left cell it covers,
/// row · columns + column; at or past the grid's capacity a withdraw-only key off the grid),
/// how many cells wide and tall it is, what it is, and whether it is withdraw-only (keyed off
/// the grid, or reaching past its last row: 2d's overflow).
/// </summary>
public readonly record struct DescentGridItem(int Key, int Width, int Height, DescentItemView Item, bool WithdrawOnly);

/// <summary>
/// The shape the backpack, the stash and a vendor's wares present to <see cref="Parts.ItemGrid"/>:
/// a grid of a fixed width where each item covers its size's cells and is keyed by its top-left
/// cell. Which cells are taken is the items' footprints; the source never says per cell.
/// </summary>
public interface IDescentItemGridSource
{
    int Columns { get; }                          // the grid's fixed width
    int Capacity { get; }                         // the grid's cells (whole rows); a key past it is withdraw-only
    int ItemCount { get; }                        // items held, the withdraw-only ones included
    DescentGridItem Item(int i);                  // the i-th item, in no particular order
    int UsedCells { get; }                        // the cells the items on the grid cover (the caption's count)
    int KeySpan { get; }                          // max(Capacity, the highest key + 1): the keys a screen reserves for this grid
    bool Overflow { get; }                        // an item is withdraw-only (2d)
    DescentItemView? Cell(int key);               // the item keyed at this cell (its top-left); null for none
}

 // (There is no backpack-only interface: the backpack is an
 // IDescentItemGridSource, and the belt strip on the inventory's footer
 // reads IDescentBelt — an empty marker interface would be data nobody
 // reads wearing a name.)

/// <summary>What a panel asks of an item: hover, use, move. Index is slot-or-cell keyed by the owner screen.</summary>
public interface IDescentItemActions
{
    void Hover(int slotOrCell);
    void Use(int slotOrCell);
    void Move(int fromCell, int toCell);
    void ToBelt(int cell, int beltSlot);          // a backpack potion onto a belt slot (0-based)
    void OffBelt(int beltSlot, int cell);         // a belt slot's potion into a backpack cell
}

/// <summary>An item hovered anywhere: the tooltip's subject, plus the compare target when relevant.</summary>
public interface IDescentItemHover
{
    bool Hovering { get; }
    DescentItemView Item { get; }
    int AffixLineCount { get; }
    DescentAffixLine AffixLine(int i);
    string Family { get; }                        // ui.Data: "rocket launcher" (R17)
    string UnusualEffect { get; }                 // ui.Data, "" when none/hidden
    string RequirementToken { get; }              // "#Descent_Req_Brawn 14"-style copy, "" when none
    bool RequirementMet { get; }
    bool CompareHas { get; }                      // the equipped sibling to show the delta against
    DescentItemView CompareItem { get; }          // named in the compare row: what the delta is against
    int CompareAffixCount { get; }
    DescentAffixLine CompareAffix(int i);
    long Price { get; }                           // a vendor's price for it, the tooltip's footer line; 0: none
    bool PriceCovered { get; }                    // the purse covers the price
}

/// <summary>
/// One number a previewed change moves: its name (a token), its value now and after as the
/// sheet prints them, and whether after is the better (green; worse reads red).
/// </summary>
public readonly record struct DescentStatDelta(string NameToken, string Before, string After, bool Better);

/// <summary>
/// The item under the pointer, previewed (the tooltip's 3D view and stat changes): the
/// engine's turning view of its model (a backend texture id; Has false while none is drawn,
/// and for an item with no model), and what equipping it would do to the hero's own sheet,
/// the server's numbers before and after: the lines that change, or the rules' refusal of
/// the equip (<c>#Descent_Refused_*</c>, "" when it may be equipped). Waiting while the
/// server has not answered for this item.
/// </summary>
public interface IDescentItemPreview
{
    bool Showing { get; }
    bool Removing { get; }                        // the subject is worn: the changes are taking it off ("If removed")
    bool HasView { get; }
    int ViewTexture { get; }
    bool Waiting { get; }
    string RefusalToken { get; }
    int DeltaCount { get; }
    DescentStatDelta Delta(int i);
}

/// <summary>The character sheet's values a staged plan moves.</summary>
public enum DescentSheetValue : byte
{
    Life, Mana, Armour, Crit, Damage, Resist,
}

/// <summary>
/// The character sheet with its staged points applied, by the server's rules: for each value
/// (a resistance by its index), whether the plan moves it, what it reads after as the sheet
/// prints it, and whether that is the better. Active once points are staged and the server
/// has answered for them; an unmoved value is drawn as it is.
/// </summary>
public interface IDescentSheetPreview
{
    bool Active { get; }
    bool Moved(DescentSheetValue value, int index = 0);
    string After(DescentSheetValue value, int index = 0);
    bool Better(DescentSheetValue value, int index = 0);
}

// ---- the inspect modal ---------------------------------------------------------
//
// The item inspect (docs/plans/descent_ui.md 7: real 3D rasterisation is
// engine wiring, out of the UI's scope): the UI declares each view through a
// texture handle from a data interface, exactly as the hover/tooltip sources
// are fake-driven, and the screens never touch the engine. The view-model
// owns the state (which cell is being inspected, which view is showing);
// the part reads it and reports the pointer.

/// <summary>
/// The inspect modal's subject: the item under inspection (null: nothing),
/// which of the two views is showing (false: the weapon alone, the default
/// and the answer while the engine has sent nothing else), and the two
/// surfaces it may show - the weapon by itself, and the weapon mounted on
/// the hero, each a backend texture id the preview marks with its handle.
/// A surface the engine has not sent reads Has*Surface false, and the
/// viewport waits for it (the plan's rasterisation stays engine-side).
/// </summary>
public interface IDescentInspect
{
    bool Showing { get; }
    DescentItemView? Item { get; }
    bool ShowsMounted { get; }
    bool HasWeaponSurface { get; }
    int WeaponTexture { get; }
    bool HasMountedSurface { get; }
    int MountedTexture { get; }
    string CharacterName { get; }                 // ui.Data: who wears it in the mounted view
}

/// <summary>
/// The inspect modal's sink: a slot's corner button opens the modal for
/// that cell (the owner screen's keying, as <see cref="IDescentItemActions"/>'
/// indices), the close button and Esc close it, and the two-view switch
/// picks the mounted view. The view-model answers on the next frame
/// through <see cref="IDescentInspect"/>.
/// </summary>
public interface IDescentInspectActions
{
    void OpenInspect(int slotOrCell);
    void Close();
    void ShowMounted(bool mounted);
}

// ---- skills and spells (Appendix A, R27) -------------------------------------

/// <summary>What kind of skill card this is (A.1).</summary>
public enum DescentSkillKind : byte
{
    Action, Upgrade, UpgradeFamily, UpgradeTriggered, Toggle, Capstone, Utility,
}

/// <summary>One skill on a tier ladder or the Mercenary tab.</summary>
public readonly record struct DescentSkill(
    int Id, string NameToken, DescentSkillKind Kind,
    int Rank, int MaxRank, int BonusRanks,
    int Tier, int TierUnlockLevel, int HeroLevel,
    bool Unlocked, bool Buyable,
    string ManaCost, string Cooldown,             // ui.Data-style copy strings ("12 / 10 s"), "" for none
    string FamilyTag,                             // the family token after the card's accent dot, "" unless UpgradeFamily
    bool PrereqMet);

/// <summary>A tab's worth of skills.</summary>
public interface IDescentSkillTab
{
    string TitleToken { get; }                    // #Descent_Tab_Ordnance …
    int SkillCount { get; }
    DescentSkill Skill(int i);
    int PrereqCount(int skillIndex);
    int PrereqId(int skillIndex, int i);          // the needed skill id
    int SynergyCount(int skillIndex);
    string SynergyText(int skillIndex, int i);    // ui.Data caption
}

/// <summary>The skill window's data.</summary>
public interface IDescentSkills
{
    string ClassToken { get; }
    int HeroLevel { get; }
    int SkillPoints { get; }
    int TabCount { get; }                         // 3 class tabs + Mercenary
    IDescentSkillTab Tab(int i);
}

/// <summary>Buying a rank (server-side, permanent short of a respec).</summary>
public interface IDescentSkillActions
{
    void Buy(int skillId);

    /// <summary>The card the pointer rests on; the host's view-model builds
    /// the card's hint from it (see <see cref="IDescentSkillHover"/>). The
    /// sample fake forces the content instead of waiting for the
    /// pointer.</summary>
    void Hover(int skillId);
}

/// <summary>One known spell or scroll stack (R27).</summary>
public readonly record struct DescentSpell(
    string NameToken, int Rank, int MaxRank,
    int SmartsRequirement, bool SmartsMet,        // below: inactive, not forgotten
    string ManaCost, bool IsScroll, int ScrollCount, int ScrollStackMax);

/// <summary>The spellbook's data.</summary>
public interface IDescentSpells
{
    int SpellCount { get; }
    DescentSpell Spell(int i);
}

/// <summary>The spellbook's one report: the known-spell row (or scroll chip,
/// as <c>-i - 1</c>) under the pointer. The book itself is read-only (R27 —
/// casts are belt/keys), so this is its only sink; the host's view-model
/// builds the hint from it (see <see cref="IDescentSpellHover"/>).</summary>
public interface IDescentSpellActions
{
    void Hover(int index);
}

// ---- town: vendors, stash, church, crafting, crates ---------------------------

/// <summary>Which vendor's face and stance the panel wears (D15).</summary>
public enum DescentVendorKind : byte
{
    Weapons,        // Saxton Hale
    Armour,         // Engineer: also repair + the bench
    Healing,        // Medic: potions
    Magic,          // Merasmus: tomes, respec
    Identify,       // Spy (service stance)
    Repair,         // Engineer's service stance (single / all)
    Gambling,       // Scout's crate stall
}
/// <summary>One vendor ware: the ware as the 2i projection, its price in
/// Australium, whether the player can pay it (it dims when not), and where it
/// sits in the vendor's grid: its top-left cell and its size in cells (the
/// server's layout of the list, plan_descent_logic 2026-12-06).</summary>
public readonly record struct DescentWare(DescentItemView Item, long Price, bool Affordable,
                                          int Width = 1, int Height = 1);

/// <summary>The vendor panel's data.</summary>
public interface IDescentVendor
{
    DescentVendorKind Kind { get; }
    string VendorNameToken { get; }               // #Descent_Vendor_Hale …
    string StanceToken { get; }                   // one-line pitch / service caption
    long PlayerAustralium { get; }
    int BuyCount { get; }
    DescentWare Buy(int i);
    int SellCount { get; }
    DescentWare Sell(int i);
    long ServiceFee { get; }                      // identify / repair one; 0 = n/a
    long ServiceFeeAll { get; }                   // repair-all; 0 = n/a
    bool SellTab { get; }                         // whether the Sell tab exists (shops only)
}

/// <summary>Buy / sell / service actions.</summary>
public interface IDescentVendorActions
{
    void Buy(int wareIndex);

    /// <summary>A ware dragged onto the player's grid: bought into <paramref name="cell"/>
    /// (the footprint's top-left) when it fits there, else the first fit; the server decides.</summary>
    void BuyAt(int wareIndex, int cell);
    void Sell(int wareIndex);
    void ServiceOne(int itemIndex);
    void ServiceAll();

    /// <summary>The ware row under the pointer: the popup's subject
    /// (see <see cref="IDescentVendorHover"/>).</summary>
    void HoverWare(int wareIndex);

    /// <summary>The player's backpack cell under the pointer (the identify
    /// bench's items, the crate stall's rollable stack): the popup's
    /// subject, keyed like <see cref="ServiceOne"/>'s index.</summary>
    void HoverBackpack(int itemIndex);
}

/// <summary>
/// The vendor's 3D portrait (D15's face; docs/plans/descent_ui.md 7 keeps the
/// rasterisation engine-side): the panel declares the surface, the engine
/// paints it. An inactive portrait draws nothing, so a vendor mid-sentence
/// and a vendor in the background are different pictures, and every sample
/// without the source renders the plain window.
/// </summary>
public interface IDescentVendorPortrait
{
    bool Active { get; }
    int Texture { get; }
}

/// <summary>The stash locker: the account's shared grid, capacity = highest Storage Plan rank (D4).</summary>
public interface IDescentStash : IDescentItemGridSource
{
    int StoragePlanRankShown { get; }             // the account's highest living rank
}

/// <summary>A depth row in the church's picker (R6, D8).</summary>
public readonly record struct DescentDepthRow(
    int Depth, string TilesetToken, bool Reached, bool LeaderReached, bool Locked, bool Boss);

/// <summary>The church's descent list.</summary>
public interface IDescentDescent
{
    string PartyLeaderToken { get; }              // ui.Data caption (D8)
    int RowCount { get; }
    DescentDepthRow Row(int i);
}

/// <summary>Descend now (the leader decides; members follow).</summary>
public interface IDescentDescentActions
{
    void Descend(int depth);
}

/// <summary>The crate stall: the base card, the published odds table (D23), the opening state.</summary>
public interface IDescentCrate
{
    string BaseName { get;                        // ui.Data: the chosen base type
    }
    long PriceAustralium { get; }
    bool Affordable { get; }
    int OddsRowCount { get; }
    DescentRarity OddsRarity(int i);
    long OddsWeight(int i);                       // x of 100,000
    bool Opening { get; }                         // the reveal state
    DescentItemView? OpenedItem { get; }
}

/// <summary>Open it (in-game Australium only; no real-money path, D23).</summary>
public interface IDescentCrateActions
{
    void Open();
}

/// <summary>The crafting bench (D24): recipe list, item under work, metal pockets.</summary>
public interface IDescentCraft
{
    int RecipeTabCount { get; }
    string RecipeTabToken(int i);                 // #Descent_Craft_Choose …
    int RecipeTabIndex { get; }
    string InputsToken { get; }                   // what this recipe eats, caption
    DescentItemView? ItemUnderTest { get; }
    int AffixLineCount { get; }
    DescentAffixLine AffixLine(int i);
    int LockedCount { get; }                      // affixes that stay (re-roll keeps them byte-identical)
    bool RerollAffixLocked(int i);
    int RerollCount { get; }                      // the rising cost on this item
    long RerollCost { get; }
    int Scrap { get; }
    int Reclaimed { get; }
    int Refined { get; }
    bool CanCraft { get; }
    string PreviewToken { get; }                  // "a random &lt;base&gt; at your level"
}

/// <summary>Craft actions.</summary>
public interface IDescentCraftActions
{
    void SelectRecipeTab(int i);
    void ToggleLock(int affixIndex);
    void Craft();
}

// ---- the hover hint tip (every subject screen anchors one popup beside the
// row the pointer rests on). One content shape; each subject wires its own
// sub-interface so the source-use facts see a screen reading only its own
// subject. The content is the host's view-model — like ItemTooltip's affix
// lines, the screen never decides what a stat, skill or spell means; it only
// reports which row the pointer is on (through the subject's actions sink)
// and anchors the popup (docs/plans/descent_ui.md §3 HintTip). ----

/// <summary>The content of the small hover popup: a title, an optional muted
/// subtitle, and copy lines each with an optional centred value under them.</summary>
public interface IDescentHintTip
{
    bool Active { get; }                            // false: draw nothing
    string TitleToken { get; }                      // "#Descent_Attr_Brawn"; empty: use TitleData
    string TitleData { get; }                       // the title as game data
    string SubtitleData { get; }                    // the muted line beside the title ("1/3", "20s"); null: none
    int LineCount { get; }                          // 0: no detail lines
    string LineToken(int i);                        // a copy line as a token; empty: use LineData
    string LineData(int i);                         // a copy line as game data
    string LineGood(int i);                         // a value pinned right at this line; null: none
    bool LineGoodNegative(int i);                   // the pinned value is a cost (the red rungs)
    string ValueToken(int i);                       // the emphasised value line as a token; empty: use ValueData
    string ValueData(int i);                        // the emphasised value — a number, not copy
    bool ValueGood(int i);                          // the value reads positive (tone.Positive) rather than sheet text
}

/// <summary>The character sheet's hover subject: the attribute row or derived
/// plate under the pointer; -1 is inactive. Combat plates are
/// <c>HoverDerived</c> 0..4 (Life, Mana, Armour, Crit, Damage, the
/// <c>Derived()</c> row order). Resist rows stay un-hovered: their row is
/// 24 du tall, under the lint's interactive hit target.</summary>
public interface IDescentSheetHover : IDescentHintTip
{
    int HoverAttribute { get; }
    int HoverDerived { get; }
}

/// <summary>
/// The skill tree's hover subject, the skill tooltip's content (the user's ask of 2026-12-06:
/// "this should say what the skill does or how it improves the char"): the card under the
/// pointer (-1 for none), its name, rank and kind, what it does in words, its own numbers at
/// this rank and the next (mana, cooldown, damage, the stats it grants: the server's, from the
/// rules), the hero's sheet now and with the next rank (the server's preview of buying it), and
/// why the next rank cannot be bought now.
/// </summary>
public interface IDescentSkillHover
{
    int HoveredSkill { get; }
    bool Active { get; }
    string NameToken { get; }
    string RankData { get; }                      // "1 / 5"
    string KindToken { get; }
    string DescriptionToken { get; }
    bool AtMaxRank { get; }                       // no next rank: the numbers are this rank's alone
    int EffectCount { get; }
    DescentStatDelta Effect(int i);               // the skill's own number: this rank, the next
    bool Waiting { get; }                         // the server has not answered yet
    int DeltaCount { get; }
    DescentStatDelta Delta(int i);                // the hero's sheet: now, with the next rank
    string WhyToken { get; }                      // "#Descent_SkillWhy_NoPoints"; "" for none
    string WhyData { get; }                       // the level a BelowLevel needs
}

/// <summary>The spellbook's hover subject: the known-spell index, or a scroll
/// chip's as <c>-i - 1</c>; -1 means no row (an inactive tip).</summary>
public interface IDescentSpellHover : IDescentHintTip
{
    int HoveredSpell { get; }
}

/// <summary>The vendor's ware under the pointer, an item like any other: the ware tooltip's subject
/// (the ItemTooltip, with its price as the footer line); <see cref="WareIndex"/> is the stock row,
/// -1 for none.</summary>
public interface IDescentVendorHover : IDescentItemHover
{
    int WareIndex { get; }
}
// ---- downed (R26) -------------------------------------------------------------

/// <summary>The local hero is down: bleed-out timer, revive progress.</summary>
public interface IDescentDowned
{
    bool Downed { get; }
    float BleedOutSecondsLeft { get; }
    float BleedOutTotal { get; }
    bool BeingRevived { get; }
    string ReviverName { get; }                   // ui.Data
    float ReviveFraction { get; }
    string NearestMemberName { get; }             // ui.Data
    int NearestMemberDistance { get; }
}
