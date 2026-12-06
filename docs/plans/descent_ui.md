# descent_ui.md — the TF2.Descent client UI on the src/client/ui toolkit

> **Reviewed 2026-12-06:** Done in code: the screens it designs are under
> `src/tf2_descent/ui/screens`. Committed as a record. The text below is as
> it was written.

Design for Phase 8 (`plan_tf2_rpg.md` §10, lane F): every Descent panel the
plan names, written in `src/tf2_descent/ui/` as `UiScreen`s over the
SourceSharp UI toolkit (`src/client/ui/toolkit`), with the same
write → preview → look → lint → test → golden loop as `docs/ui/authoring.md`.
Uncommitted until reviewed.

## 0. Ground rules

- **The toolkit is the framework; Descent never forks it.** Screens derive
  from `UiScreen`/`UiPanel<TProps>`, lay out in du, speak in tokens
  (`Space`, `Tone`, `Text`, `Radius`, `Elevation`, `Motion`). Raw colours are
  allowed only through `UiPaint.FromGame`-style declared escapes — the
  rarity ladder (D5) is game data the theme cannot own, so it enters as one
  small `DescentTheme` static of `UiPaint` values with a lint comment each,
  mirroring how `UiPaint.FromGame` is treated.
- **Data-only interfaces.** Every screen reads game state through small
  constructor interfaces (`IDescent*Source`), one per concern, defined beside
  the screens. Screens never see the engine or `SourceSharp.Abi` (the
  assembly rule `UiAssemblyRulesTests` holds over the core; the same shape is
  held by the descent samples' fakes). R15 stays intact: this is pure managed
  client code; wiring the interfaces to netstate is Phase 8's `Descent.Client`
  work, not the UI assembly's.
- **No allocation in `Describe`, no statics with state, `ui.Data` for names,
  `ui.Number`/interpolation for numbers, `#Tokens` for all copy** in
  `game/mod_tf2_descent/resource/descent_english.txt` (UTF-16).
- **Every screen gets samples covering the states that break layouts**, and
  is looked at at every preview size (1024x768, 1280x1024, 1920x1080,
  2560x1080, 3440x1440, 1080x1920, 1440x2560, 1920x1080-ui1.5,
  1080x1920-ui1.75, plus dark/bright at 1920x1080).

## 1. The harness work first (one commit)

The preview tool discovers samples from two hard-coded assemblies
(`src/tools/UiPreview/PreviewRun.cs:73-74`) and reads one language file.
Three small, generic changes:

1. **Assembly registration**: `UiSamples.Discover` already takes
   `params Assembly[]`; `PreviewRun.AllSamples` gains a discovery-list file —
   `tools/ui-preview-assemblies.txt`, one `AssemblyName` per line, loaded by
   name from the tool's output directory next to it. The repo-list line for
   Descent is `TF2.Descent.Client.Ui`. A listed-but-missing assembly is a
   loud error (a missing input is a failure, never a pass). This is the only
   core touch; everything else is additive in the descent tree.
2. **Language chaining**: `PreviewOptions.LanguageFile` becomes
   `LanguageFiles` — the mod_test file plus, per the same assembly list,
   `<moddir>/resource/*_english.txt` if present. In-game this already works:
   `GameUiLocaliser` asks the mod's own file first.
3. **New project** `src/tf2_descent/ui/TF2.Descent.Client.Ui.csproj`, mirroring
   `src/client/ui/screens/SourceSharp.Client.Ui.csproj`: references the toolkit
   + client interface + UI analyzer only (no Abi, no core — so the assembly
   is testable and previewable standalone). Its output is copied next to
   UiPreview's by a `ProjectReference` from `src/tools/UiPreview` guarded on
   existence? No — simpler: UiPreview references it directly (this repo builds
   both; `DeployedReferencesTests` style fact checks the game never ships it).

`UiSamplesTests`/`UiNarrowTests`/`UiAllocationTests`/`make ui-lint` iterate
`PreviewRun.AllSamples()`, so every descent screen is automatically held to
the same on-screen, readable, allocation-free bar as the core screens.

## 2. The screens — what exists, how each works, how each looks

Narrow arrangement is chosen per screen (never stretched); menu screens are
`UiLayerKind.Menu` (cursor), HUD elements `UiLayerKind.Hud`. Menu panels are
**windows** (`ui.Window`, like the console/browser) so several can be open at
once — the Diablo parlor convention: I opens inventory, C sheet, T skills, M
automap, each closable independently, Esc pops the top one.

### 2.1 `descenthud` — the in-world HUD (Hud layer)

One `UiScreen` composed of sub-panels, one per element (the `Hud` exemplar's
shape). Read by: `IDescentVitals` (life/mana current+max, regen ticks),
`IDescentBelt` (4 potion slots: kind, count, cooldown fraction),
`IDescentXp` (xp, xp-to-next, level, points-unspent), `IDescentParty` (≤4:
name, class, life fraction, downed, distance, off-level), `IDescentBoss`
(name?, life fraction, incoming), `IDescentCastBar` (spell name, fraction,
channel?), `IPlayerWeapon`/`IPlayerAmmo` (reused from the core — the gun in
hand still reads like the core HUD).

Look: the Source HUD family — amber accents, dark pills.
- Bottom-left: **two orbs** — Life (red disc, IBM Plex Condensed number over
  max, danger tone below 25 %) and Mana (blue disc), 96 du each, side by side
  (Diablo's twin orbs, drawn as `ui.Rect` circles + `ui.Meter` ring via
  `Shape(Dot)` + animate; easing through `ui.Animate`). Below them the
  **XP bar**: a 2-px-line meter across the orbs' width, accent fill, level
  number at its end, pulsing `+` chip while unspent points exist.
- Bottom-centre: the **belt** — 4 keycap slots (`ui.KeyHint` style keycaps:
  1-4), icon + count, shared-cooldown wipe over the row.
- Bottom-right: the ammo panel — inherited `AmmoPanel` look, unchanged family.
- Top-centre: the **boss bar** when `IDescentBoss` is present: name in
  Heading, full-width 12-du meter, TeamB red, phase ticks; slides in with
  `Motion.Standard`.
- Left edge, above the orbs: **party frames** — one compact pill per member
  (class glyph `Shape(Person)`, name `ui.Data`, life meter, downed = danger
  `Cross45` + distance caption, revive-in-progress = accent ring meter).
  Narrow: frames move to a stacked row under the top-centre.
- Above the belt: **cast bar** — centred 320-du pill, spell name +
  easing fill; cancels visibly (danger flash) when interrupted.
- Top-right corner: the **minimap** (see 2.2) as its own panel.
- A `Raw`-free **near-broken gear warning**: caption row over the belt,
  Warning tone, item name `ui.Data` — the plan's "HUD warning when equipped
  gear is near broken".

Samples: idle, hurt-low-life, boss-fight-with-party, downed-party-member,
casting, gear-near-broken, empty (no party, no boss → draws only orbs+ammo;
UiSamplesTests requires every sample draw something — satisfied).

### 2.2 `minimap` — corner automap (Hud layer, gallery part too)

Reads `IDescentAutomap` (revealed room outlines as indexable polygon points,
markers with kind+room, hero position/heading, current storey). Draws from
sent data only — never asks "what's beyond" (2m's client contract). Corner
panel 240×180 du, `Surface` at reduced opacity; rooms as `Rect`/`Shape` tile
fills (seen: Line hairline; current storey brighter), markers as the
existing `UiShape` set mapped by kind (stairs→ChevronDown, corpse→Cross45,
party→Person, shrine→Star, container→Lock when locked, portal→Check),
hero as an accent triangle. Fullscreen version is a separate screen (2.7).
Facts: unvisited rooms absent; two storeys layer.

### 2.3 `charsheet` — the character sheet (window; R22, Appendix C)

Reads `IDescentSheet`: name, class, level, xp, xp-to-next, Australium, the
four attributes (base, now, cap), points-to-distribute, life/mana (max,
cur), armour, crit %, damage min/max, four resistances (cur, cap).
Actions: `IDescentSheetActions.Spend(attribute, count)` (the + buttons;
shift = 5 — sample states both).

Look: **field-for-field after the Diablo 1 sheet**, on the toolkit family.
Title `#Descent_Sheet_Title` + name/class header row; left column: Level /
Experience / Next level fields as right-numbered form rows (label Caption,
value Number, `SurfaceRaised` field plates), then the four attribute rows:
label, `[base][now]` pair as two number plates, `+` button only while points
remain. Colour rules exactly as C.1: **now blue** when above base, red below
base; **base gold** at cap; Life/Mana red when below max; resistance gold at
75 % cap. These five semantic colours are the declared theme escapes in
`DescentTheme` (blue/red/gold = Tone.Accent-adjacent game-data paints, each
one `Raw`-listed and commented like `FromGame`). Right column: Australium,
Armour, Crit, Damage (the `[45-52]` range as one Number pair), the four
resist rows. Bottom: Points to distribute big-number with the pulsing chip.
Narrow: two columns → one, derived stats after attributes, window min width
640 du.
Samples: fresh level-1 Soldier (no points, everything at base), level-18
mid-spend (Appendix C's own numbers: Brawn 45/62, points 5 — the reference
screenshot), capped (a maxed attribute, gold base + resistance at cap),
cursed (now < base → red), below-max life/mana.

### 2.4 `inventory` — backpack + paper doll + tooltips (window; D4, R29)

Reads `IDescentInventory`: equipment slots (11 incl. **amulet**), backpack
(count, capacity, overflow-withdraw-only flag), belt counts, currency; each
cell an `IDescentItemView` (base name, rarity, ilvl, identified, durability
0..max, affix lines name+value+sign, unusual effect, family, requirement
met/inactive flag). Actions: move/drop/equip via `IDescentItemActions`.

Look: centred dialog-like window 960×640. Left: **paper doll** — TF2's
silhouette positions: head(hat)/body/feet column, primary/secondary/melee
column, 2 trinkets + amulet cluster, potion belt strip along the bottom.
Unearned (locked) slots draw as `Lock`-marked `Line` outlines; withdraw-only
slots dim with a lock chip (2d). Right: **backpack grid** — one-cell slots
48×48 du in 8 columns (capacity from source, overflow rows flagged); `Grid`,
empty slots a 2-du `Line` well. Item slot: base-coloured frame =
**rarity colour** (D5 ladder in `DescentRarity`: Stock grey, Vintage green,
Strange blue, Unusual purple + a `Star` chip, Australium gold + `Star`);
unidentified items show `?` over the frame and never their affixes (2i's
`ItemView` shape makes that structural); durability hairline meter along the
slot's bottom, Danger at <25 %, `Cross45` chip at broken.
**Tooltip** (`ui.Overlay`, anchored like a dropdown): name in rarity colour
(`ui.Data`), ilvl + family caption, affix rows right-aligned numbers, cursed
(negative) rows in Danger red (R28), durability line "durability X of Y"
meter, requirements line, inactive/broken banner, and a **compare** block
when hovering over an equipped-eligible item vs the equipped one (Δ green/red).
Samples: full kit with unidentified stack + one Unusual + overflow rows +
broken weapon + hovered tooltip + compare.

### 2.5 `skilltree` — the class trees + Mercenary tab (window; Appendix A)

Reads `IDescentSkills`: class, hero level, unspent points, tabs (3 class +
Mercenary), per tab the tier grid, per skill: name token, kind (action/
upgrade/toggle/triggered), rank/maxRank, realRank vs bonus ranks (items' +1),
tier-unlock level, prerequisites (ids), mana/cd strings, synergy hints,
family ◆ tag. Actions: `Buy(skillId)`.

Look: window with `ui.Tabs` across the top (Ordnance / Airborne / Command /
Mercenary); body is a **tier ladder**: six tier rows, each tier a band with
its skills as 200-du cards (name Heading, rank "3 / 5" Number + rank pips as
`Shape(Dot)` row, kind caption, req row in TextMuted or Positive when met);
prerequisite links drawn as hairline `Rect` connectors between cards (2-du
`Line`), locked-by-prereq cards dimmed with `Lock`, locked-by-tier cards
showing the level caption. Buyable cards get an accent frame + `+` button;
points chip mirrors the sheet. Mercenary tab is the same cards without
connectors, grouped by heading (Capacity / Sustain / Fortune), each rank's
level floor as caption. Tooltips via the same overlay as inventory (mana,
cooldown, effect text — token copy from `descent_english.txt`).
Samples: Soldier mid-build (Appendix A's ranks with synergies), fresh
character (everything tier-1 only), capstone available, Mercenary-heavy
(pack-mule build).

### 2.6 `spellbook` — tomes and scrolls (window; R27)

Reads `IDescentSpells`: known spells (name, rank/max, Smarts requirement
met?, inactive banner, mana cost, damage hint, source class), scroll stack
counts (name, fixed rank, count / 10). Actions: cast-from-book preview
none; the book is read-only state (casts are belt/keys).

Look: window, two columns: known spells as list rows (rank pips, requirement
caption turning red when Now-Smarts dips below), scrolls as slot chips with
counts. Empty state ("no tomes read yet") when nothing known.

### 2.7 `automap` — the full overlay (Menu layer, modal)

Same source as minimap (2.2), shared drawing code in `AutomapCanvas`
(`UiPanel<AutomapProps{du scale, showLabels}>`); fullscreen window
(1280×720 default): rooms at 24-du grid, doors as gaps with stub ticks,
storey switcher (two storeys = two `ui.Tabs` chips, hero's storey default),
marker legend at the bottom, hero heading triangle, party markers in TeamA
blue. Esc closes (root dialog ask-to-close). A "reveal" sample (shrine
effect) and a partial-reveal sample prove unentered rooms are absent.

### 2.8 Vendor family — one screen, four skins

`vendor` (Menu window, 1040×680) parameterised by `VendorKind`
(weapons=Hale, armour=Engineer, healing=Medic, magic=Merasmus,
identify=Spy, gambling=Scout): reads `IDescentVendor` (vendor name token,
stance lines, stock rows: item view, price Australium, affordable flag;
player's Australium; fee schedules for identify/repair). Right half reuses
the inventory grid's `ItemSlot`/`ItemGrid` panels (shared parts, constructor
injected); left half is the wares list (VirtualList of rows: rarity-coloured
name, ilvl, price right-aligned Number, Danger when unaffordable). Buy /
Sell / Buy-back tab at bottom via `ui.Tabs` + `DialogButtons`.
**Identify** and **repair** are the same screen in "service" stance: the
player's grid on the left, the fee readout and a primary Button on the right
(single / all for repair).
Samples: Hale's stock incl. an Unusual, Medic potions, Spy's identify queue
with an unidentified row, Scout's crate stall (2.10 shares its odds panel).

### 2.9 `stash` — the resupply locker (window)

Same parts as inventory (reuses `ItemGrid`) twice: backpack ⇄ stash,
per-side capacity caption (20→100, highest Storage Plan rank shown),
withdraw-only flagging (2d's shrink rule) drawn as the same dim+lock chip.
Two grids side by side wide, stacked narrow.

### 2.10 `crate` and `craftbench`

`crate` (dialog 720×520, the Scout's gamble): base-type chosen upstream,
shown as the item's silhouette card; the **published odds table** as a
`Grid` (rarity name in rarity colour, "x,xxx / 100,000" + % Number column);
price row (Australium, Danger if short); `Open` primary Button; opening
state = Unusual-style sparkle? No — no particle fantasy: a reveal row where
the rolled item's card lands, rarity-coloured. Samples: preview state,
insufficient funds, just-opened (a Strange result).

`craftbench` (window 1120×680, the Engineer): left = recipe list (`ui.Tabs`
over Craft-by-base / Re-roll affix / Upgrade rarity / Combine potions /
Repair Kit), centre = the item under work with its affix rows each carrying
a **lock chip** (`Lock` shape = locked, `Chevron` = re-rollable; locked
rows' cost multiplier caption rising with rerollCount), right = metal input
pockets (Scrap/Reclaimed/Refined stacks as StatBlocks with 3⇄3 conversion
mini-buttons) and the Craft primary. Preview of output: "a random \<base\>
at your level" caption. Never-craftable Unusual is captioned once. Samples:
re-roll stance with two locked one unlocked, salvage stance, insufficient
metals.

### 2.11 `party` (window, small) + `depthpicker` (dialog)

`party`: up to 4 member cards (class, level, health, downed/where, hardcore
flag, invite/leave actions) + a code field (`ui.TextField`) — used from the
HUD pill click.
`depthpicker` (the church, R6/D8): list of depths 1..maxReached as rows —
depth number big, tileset name token (catacombs/mines/robot works by D14),
party rows underneath (leader's reached rule D8), `Descend` primary. Not-yet-
reached rows drawn disabled with `Lock`. Sample: solo reached 7, party of 4.

### 2.12 `downed` (Hud layer overlay)

R26: local hero downed — centre-bottom bleed-out timer (Display number,
Danger), revive progress meter when a member is in range, "drag to safety"
state; party pills (reusing the HUD's frames component, props
`{DownedFocus}`) showing who can revive. Samples: bleeding out alone; being
revived.

## 3. Shared parts (gallery-tested `UiPanel`s in `parts/`)

| part | props | reused by |
|---|---|---|
| `ItemSlot` | item view, state (empty/locked/withdraw-only/selected/hover) | inventory, stash, vendor, craftbench |
| `ItemGrid` | count, capacity, item accessor, overflow | inventory, stash, vendor |
| `ItemTooltip` | item view, compare-vs view | all item surfaces |
| `RarityChip` | rarity | slots, tooltips, crate, loot toasts |
| `AttributeRow` | label, base, now, cap, points | charsheet |
| `ResistRow` | type, value, cap | charsheet, tooltip compare |
| `SkillCard` | skill view, buyability | skilltree, spellbook-ish |
| `RankPips` | rank, max, bonus | SkillCard, spellbook |
| `NumberField` | label token, value (the Diablo plate row) | charsheet, vendor fee |
| `PartyPill` | member view, variant(hud/window) | descenthud, party, depthpicker |
| `AutomapCanvas` | map source, scale, labels | minimap, automap |
| `OrbPair` | life+mana views | descenthud (gallery: danger states) |
| `BeltStrip` | belt source | descenthud, inventory footer |
| `MetalPockets` | scrap/reclaimed/refined | craftbench |
| `CoinLabel` | Australium amount | vendor, crate, depthpicker |

`DescentRarity`/`DescentTheme`: the rarity ladder + sheet semantic colours
as `UiPaint`s (raw-by-declaration, each justified; lint lists them for
review, same contract as `Raw.*` elsewhere).

## 4. Data interfaces (in `src/tf2_descent/interface/DescentUiSources.cs`)

`IDescentVitals`, `IDescentBelt`, `IDescentXp`, `IDescentParty(+Member(i))`,
`IDescentBoss`, `IDescentCastBar`, `IDescentAutomap(+Room(i)/Marker(i))`,
`IDescentSheet(+Attrs(i)/Resists(i))`, `IDescentInventory`,
`IDescentEquipment`, `IDescentItemView` (the 2i projection shape),
`IDescentItemActions`, `IDescentSkills(+Skill(i))`, `IDescentSpells`,
`IDescentVendor(+Ware(i))`, `IDescentStash`, `IDescentCraft(+Metal(i))`,
`IDescentCrate(+OddsRow(i))`, `IDescentPartyActions`, `IDescentDescent(R6)`,
`IDescentDowned`. Index-and-count shapes (no allocations); each panel takes
only what it reads (`UiSourceUseTests`-style fact replicated over the descent
assembly in `src/test/client/Ui/` by registering the descent assembly in the
scan's type list).

## 5. Look, in one paragraph

One family with the core UI — translucent dark panels over the world, amber
house accent, IBM Plex Condensed numerals — carrying Diablo's **information
shape**, not its stonework: orbs bottom-left, belt bottom-centre, the sheet's
Base/Now number plates, rarity colour as data (never decoration), tier
ladders for skills, paper doll on the left of every grid. At most four type
roles and six tones per screen (lint-enforced); copy in tokens; names in
`ui.Data`.

## 6. Build order (each step: write → preview → look → lint → test → commit)

0. Harness commit (assembly list, language chaining, csproj, hello-world
   sample screen to prove the loop). — previews: `descenthud` skeleton.
1. Shared parts gallery (ItemSlot, RarityChip, NumberField, OrbPair, …) —
   look at `gallery/sheet.png` first; the parts are the vocabulary.
2. `descenthud` + `minimap` (HUD layer).
3. `charsheet` (the reference screen; goldens first).
4. `inventory` + tooltip/compare (biggest lint surface).
5. `skilltree`, then `spellbook`.
6. `automap` (shares canvas with minimap: refactor after both look right).
7. Vendor family (vendor, identify/repair stances, crate, craftbench).
8. `stash`, `party`, `depthpicker`, `downed`.
9. Verification pass: full `make ui-preview PNG=1`, `make ui-lint` → 0,
   `make managed-test FILTER='FullyQualifiedName~SourceSharp.Tests.Ui'`,
   goldens written and diffed, every PNG of every descent screen looked at.

## 7. Out of scope here

Netstate wiring of the interfaces (Phase 8's `Descent.Client` proper),
drag-and-drop item moves (input layer follows the U-line's drag story;
slots answer hover/click now), audio, party invite networking, character
create/select (Phase 9's), the in-game command to open these
(`cs_ui_open descent.*` comes with host wiring). `tools/debug-api` screenshot
gate per panel is Phase 8's live gate, after wiring exists.
