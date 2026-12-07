using SourceSharp.Client.Ui;
using SourceSharp.Client.Ui.Toolkit;

namespace TF2.Descent.Client.Ui.Parts;

// The descent UI's shared vocabulary (docs/plans/descent_ui.md §3): the parts
// every panel is assembled from, each gallery-tested so it looks right before
// anything places it. ItemSlot, the orbs, the belt, party pills, number
// plates, rank pips, the XP bar. Strings on props are view-model-built (the
// 2i projection shape); Describe never builds one. HUD surfaces are opaque
// (the core Hud's rule): text over the world needs the theme's contrast, not
// a translucent scrim.

/// <summary>What an <see cref="ItemSlot"/> shows. The inspect triple is
/// optional (defaulted so every existing positional construction stands):
/// <see cref="Inspectable"/> cells answer their own corner button, opening
/// the modal for <see cref="InspectCell"/> (the host's owner-screen keying)
/// through <see cref="InspectActions"/>.</summary>
public readonly record struct ItemSlotProps(
    DescentItemView? Item,        // null: empty
    bool Locked,                  // unearned equipment slot: Lock outline
    bool WithdrawOnly,            // 2d's overflow: dimmed, a lock chip
    bool Equipped,                // accent frame instead of the rarity edge
    bool Hovered,
    bool Inspectable = false,     // the corner button opens the inspect modal
    int InspectCell = -1,         // the owner screen's cell key for the button
    IDescentInspectActions? InspectActions = null,
    float WidthDu = ItemSlot.SizeDu,   // a wide cell (the doll's, a grid item two cells wide) runs the name over two lines
    float HeightDu = ItemSlot.SizeDu); // a grid item's height: its rows of cells and the gaps between them

/// <summary>
/// One item's well (a doll slot, or a grid item spanning its size's cells): a recessed well, the item's base name
/// along the top in a rarity-coloured edge (D5), a durability hairline along
/// the bottom, and chips — Star for Unusual/Australium,
/// <see cref="UiShape.Cross45"/> for broken, Lock for withdraw-only, "?" for
/// unidentified (D22: the view carries no affixes at all). An item with a picture
/// (plan_descent_logic L31: TF2's own backpack icon) draws it fitted into the
/// well, its aspect kept and centred: a cell two wide and two tall names it
/// small above the picture, a smaller one (a one-wide cell, the doll's) shows
/// the picture alone and the hover tooltip names it. An item whose
/// picture binds nothing draws its name as before.
/// </summary>
public sealed class ItemSlot : UiPanel<ItemSlotProps>
{
    public const float SizeDu = 48;

    /// <summary>A bottom-row chip: three fill the cell between the rail and the corner inset.</summary>
    private const float ChipDu = 14;

    /// <summary>The inspect button's drawn chip, in the bottom-left corner of its 32-du target.</summary>
    private const float InspectChipDu = 20;

    /// <summary>The picture's inset from the well's edge.</summary>
    private const float ArtInsetDu = (float)Space.XS;

    /// <summary>The name's band over a tall cell's picture: one caption line and its inset.</summary>
    private const float NameBandDu = 24;

    private readonly IUiTextureLibrary _textures;

    public ItemSlot(IUiTextureLibrary textures) => _textures = textures;

    public override void Describe(ref UiFrame ui, in ItemSlotProps p)
    {
        var frame = p.Hovered ? ((UiPaint)Tone.Accent).WithOpacity(0.9f)
                  : p.Equipped ? (UiPaint)Tone.Accent
                  : (UiPaint)Tone.Line;
        var box = ui.Box().Size(Size.Du(p.WidthDu), Size.Du(p.HeightDu)).Round(Radius.M)
                    .Fill(Tone.SurfaceRaised).Border(frame, p.Hovered ? 2 : 1);
        using (box)
        {
            if (p.Locked)
            {
                ui.Shape(UiShape.Lock, Tone.TextMuted, 20).At(UiAnchor.Centre);
                return;
            }
            if (p.Item is not { } item)
                return;

            var paint = DescentPaints.Of(item.Rarity);
            // The rail is an accent under the cell's content, so it is an
            // intended layer (the durability meter's precedent): the alignment
            // and overlap rules read free elements only, and the rail-vs-name
            // pair was the inventory lane's 44 findings - at small scales the
            // 8-du name inset is under 3 px from the rail's flush edge, which
            // reads as near-misaligned. Inset the rail instead and it overlaps
            // the name row: 435 findings. Layered is the honest state.
            ui.Rect(paint, Size.Du(2), Size.Fill).At(UiAnchor.Left).Layered();
            if (item.Icon.Length > 0 && _textures.About(item.Icon) is { } art)
            {
                Pictured(ref ui, p, item, art, paint);
                InspectButton(ref ui, p);
                return;
            }
            if (!item.Identified)
            {
                // D22: an unidentified item carries no affixes, so it shows as "?" only
                // — a mark beside the name, not a title (the HUD/sheet type budget is 4).
                ui.Data("?", Text.Caption, Tone.Text).At(UiAnchor.Centre).Layered();
                if (p.WithdrawOnly)
                    ui.Shape(UiShape.Lock, Tone.Warning, 16).At(UiAnchor.TopRight).Inset(Space.XS, Space.XS).Layered();
                InspectButton(ref ui, p);
                return;
            }
            // The name runs the cell's full label width (the plan's Elide
            // budget, descent_ui.md 2.4); the chips share one bottom row under
            // it. A lock inside the name's row collapsed "Medigun" to "M...",
            // and a centred broken X ran 6 du into the name's band (the
            // restarted review). The row runs from the bottom-right corner,
            // so the Unusual star keeps its corner; three 14-du chips fill the
            // 42 du between the rail (x 2) and the corner inset (x 44) exactly.
            // A wide cell (the doll's) wraps the name over its two lines: the
            // one-word cut of a 48-du cell read "Rock..." and "Shotg..." live.
            // A name of one word stays on one line, elided: wrapped, a word wider than the
            // well broke mid-word ("Flamethrowe r" in a two-cell grid item).
            if (item.BaseName.Length > 0 && p.WidthDu > SizeDu && item.BaseName.Contains(' '))
                ui.Data(item.BaseName, Text.Caption, Tone.Text).Wrap(p.WidthDu - (float)Space.M).Elide().Width(Size.Fill)
                  .At(UiAnchor.Top).Inset(Space.S, Space.XS);
            else if (item.BaseName.Length > 0)
                ui.Data(item.BaseName, Text.Caption, Tone.Text).Width(Size.Fill).Elide()
                  .At(UiAnchor.Top).Inset(p.WidthDu > SizeDu ? Space.S : Space.XS, Space.XS);
            Chips(ref ui, p, item, paint);
            InspectButton(ref ui, p);
        }
    }

    /// <summary>
    /// The inspect button: a 32-du click target at the well's bottom-left,
    /// drawn as a small opaque chip in that corner, under the name's band:
    /// the name along the top stays clear on every cell, the one-cell
    /// 40-du vendor cells included (a 32-du chip at the top-right covered
    /// "Shovel" and "Knife"), and the chips keep the bottom-right. The
    /// target is transparent: it only answers the pointer. Layered: an
    /// intended badge over the well (the SkillCard's + badge's language),
    /// drawn last so it sits over the item's picture (L31).
    /// Only for inspectable cells, and only when the host wired the
    /// inspect subject: a screen without it draws no button.
    /// </summary>
    private static void InspectButton(ref UiFrame ui, in ItemSlotProps p)
    {
        if (!p.Inspectable || p.InspectActions is not { } inspect)
            return;
        var btn = ui.Box("inspect").Size(Size.Du(32), Size.Du(32)).At(UiAnchor.BottomLeft).Layered();
        var btnHit = ui.Interact(btn);
        float btnHover = ui.Animate(btn, btnHit.Hovered ? 1f : 0f, Motion.Quick);
        using (btn)
        {
            // Opaque Window at rest (a translucent wash over the busy world reads
            // 1.9:1, the lint says); the accent wash and frame are the hover state.
            using (ui.Box().Size(Size.Du(InspectChipDu), Size.Du(InspectChipDu)).Round(Radius.S)
                     .At(UiAnchor.BottomLeft).Inset(Space.XS, Space.XS)
                     .Border(btnHit.Hovered ? Tone.Accent : Tone.Line, 1)
                     .Fill(btnHover > 0.5f
                           ? ((UiPaint)Tone.Accent).WithOpacity(0.14f + 0.21f * btnHover)
                           : (UiPaint)Tone.Window))
                ui.Shape(UiShape.Crosshair, btnHit.Hovered ? Tone.Text : Tone.TextMuted, 12)
                  .At(UiAnchor.Centre);
        }
        if (btnHit.Clicked) inspect.OpenInspect(p.InspectCell);
    }

    /// <summary>
    /// The item's picture fitted into the well, its aspect kept and centred (stock's item panel
    /// fits its inventory image whole the same way, item_model_panel.cpp:792-799). A cell wider
    /// than one and two tall names its item in one small line above the picture; a smaller cell
    /// (one wide, or the doll's short one) shows the picture alone.
    /// An unidentified item (D22) keeps its picture and wears the "?" in the top-left corner.
    /// </summary>
    private void Pictured(ref UiFrame ui, in ItemSlotProps p, in DescentItemView item, UiTextureInfo art, UiPaint paint)
    {
        // Named only where the name has a line of its own over a picture still worth seeing: a cell
        // two wide and two tall. The doll's short wide cell beside its picture left the name 56 du,
        // which broke "Launcher" mid-word; it shows the picture alone, as a one-wide cell does.
        bool named = item.Identified && item.BaseName.Length > 0 && p.WidthDu > SizeDu && p.HeightDu >= 2 * SizeDu;
        float boxX = ArtInsetDu, boxY = ArtInsetDu;
        float boxW = p.WidthDu - 2 * ArtInsetDu, boxH = p.HeightDu - 2 * ArtInsetDu;
        if (named)
        {
            boxY = NameBandDu;
            boxH = p.HeightDu - NameBandDu - ArtInsetDu;
            ui.Data(item.BaseName, Text.Caption, Tone.Text).Width(Size.Fill).Elide()
              .At(UiAnchor.Top).Inset(Space.S, Space.XS);
        }

        float wide = art.Wide > 0 ? art.Wide : 1f, tall = art.Tall > 0 ? art.Tall : 1f;
        float fit = MathF.Min(boxW / wide, boxH / tall);
        float w = wide * fit, h = tall * fit;
        // The picture is the well's backdrop: the rail, the chips and the meter sit over it.
        ui.Texture(art.Handle, Size.Du(w), Size.Du(h)).At(UiAnchor.TopLeft)
          .Inset(new UiLength(boxX + (boxW - w) / 2, false), new UiLength(boxY + (boxH - h) / 2, false))
          .Layered().Opacity(item.Identified ? 1f : 0.6f);

        if (!item.Identified)
            using (ui.Box().Fill(Tone.Window).Round(Radius.S).Pad(Space.XS, Space.None)
                     .At(UiAnchor.TopLeft).Inset(Space.XS, Space.XS).Layered())
                ui.Data("?", Text.Caption, Tone.Text);
        Chips(ref ui, p, item, paint);
    }

    /// <summary>The bottom row's chips (withdraw-only, broken, Unusual) and the durability hairline.</summary>
    private static void Chips(ref UiFrame ui, in ItemSlotProps p, in DescentItemView item, UiPaint paint)
    {
        if (p.WithdrawOnly || item.Broken || item.HasUnusual)
            using (ui.Row(Space.None, Align.Centre).At(UiAnchor.BottomRight).Inset(Space.XS, Space.XS))
            {
                if (p.WithdrawOnly)
                    ui.Shape(UiShape.Lock, Tone.Warning, ChipDu);
                if (item.Broken)
                    ui.Shape(UiShape.Cross45, Tone.Danger, ChipDu);
                if (item.HasUnusual)
                    ui.Shape(UiShape.Star, paint, ChipDu);
            }
        if (item.MaxDurability > 0)
        {
            float f = System.Math.Clamp(item.Durability / (float)item.MaxDurability, 0f, 1f);
            // The hairline rides over the rarity rail's corner: an intended layer.
            ui.Meter(f, f <= 0.25f ? Tone.Danger : Tone.Line, Size.Fill, 2).At(UiAnchor.Bottom).Layered();
        }
    }
}

/// <summary>The rarity dot beside a name: colour alone is the ladder (D5).</summary>
public sealed class RarityChip : UiPanel<DescentRarity>
{
    public override void Describe(ref UiFrame ui, in DescentRarity rarity)
        => ui.Shape(UiShape.Dot, DescentPaints.Of(rarity), 12);
}

/// <summary>Where a <see cref="NumberPlate"/> shows its value.</summary>
public readonly record struct NumberPlateProps(string Value, UiPaint Paint, Text Role, float WidthDu);

/// <summary>A Diablo-style number plate: a recessed field, the value right-aligned (C.1's [ 45 ] cells).</summary>
public sealed class NumberPlate : UiPanel<NumberPlateProps>
{
    public override void Describe(ref UiFrame ui, in NumberPlateProps p)
    {
        using (ui.Box().Size(Size.Du(p.WidthDu), Size.Du(32)).Fill(Tone.Surface).Border(Tone.Line, 1)
                 .Round(Radius.S).Pad(Space.S, Space.None))
            ui.Data(p.Value, p.Role).Color(p.Paint).At(UiAnchor.Right).Size(Size.Fill, Size.Fill).TextAlign(Align.End).Elide();
    }
}

/// <summary>
/// Life and mana as the twin orbs, Diablo's bottom-left: an opaque disc that
/// drains from the bottom with the value, the label as a chip at its top, the
/// big number over the maximum at its centre. Under a quarter life the ring
/// reads danger; the number keeps its contrast on the disc.
/// </summary>
public sealed class OrbPair : UiPanel
{
    private readonly IDescentVitals _vitals;

    public OrbPair(IDescentVitals vitals) => _vitals = vitals;

    public override void Describe(ref UiFrame ui)
    {
        // No hero yet (the party screen's join, the first spawn): the orbs have
        // no numbers to show, so the HUD's vitals corner stays empty.
        if (!_vitals.HasHero)
            return;
        float du = ui.Narrow ? 76 : 96;
        using (ui.Row(Space.S, Align.End).Key("orbs"))
        {
            Orb(ref ui, 0, "life", _vitals.Life, _vitals.LifeMax, DescentPaints.LifeOrb, du, "#Descent_Hud_Life");
            Orb(ref ui, 1, "mana", _vitals.Mana, _vitals.ManaMax, DescentPaints.ManaOrb, du, "#Descent_Hud_Mana");
        }
    }

    private static void Orb(ref UiFrame ui, int slot, string key, int cur, int max, UiPaint body, float du, string labelToken)
    {
        bool low = max > 0 && cur * 4 <= max;                       // under 25 %: the ring reads danger
        float target = max > 0 ? System.Math.Clamp(cur / (float)max, 0f, 1f) : 0f;
        float fill = ui.Animate(key, target, Motion.Standard);

        using (ui.Column(Space.XS, Align.Centre).Key(slot))
        {
            var orb = ui.Box().Size(Size.Du(du), Size.Du(du)).Round(Radius.L)
                        .Fill(Tone.SurfaceRaised).Border(low ? Tone.Danger : Tone.Line, low ? 2 : 1);
            using (orb)
            {
                // Keys are numeric and orb-scoped: the two orbs share this panel's scope,
                // and two keyed elements with one id would share state (lint `ids`).
                // The liquid is the disc's background layer: the number and caption
                // sit over it on purpose (.Layered(), lint `overlap`).
                using (ui.Box().Size(Size.Fill, Size.Fill).Clip().Round(Radius.L).Layered().Key(20 + slot * 4))
                    ui.Rect(body, Size.Fill, Size.Percent(100 * fill)).At(UiAnchor.Bottom).Layered().Key(21 + slot * 4);
                // The value stacked over the disc: Text on the coloured disc. The
                // max caption sits end-aligned under the number, so their left edges
                // never "nearly align" (lint `alignment`), and the stack is a
                // full-size layer over the liquid (.Layered(), lint `overlap`).
                // The low ring already marks danger; the number stays Text so it
                // keeps its contrast on the coloured liquid.
                using (ui.Column(Space.None, Align.End).Size(Size.Du(du), Size.Du(du)).Align(Align.Centre, Align.End).Layered().Key(22 + slot * 4))
                {
                    ui.Number(cur, Text.Number, Tone.Text);
                    ui.Text($"/ {max}", Text.Caption, Tone.Text);
                }
            }
            // The label is a chip on the opaque window tone: the gallery previews
            // an orb pair over the world itself, where a translucent surface or
            // muted Text would have nothing solid behind it (lint `contrast`).
            using (ui.Box().Fill(Tone.Window).Round(Radius.S).Pad(Space.XS, Space.None))
                ui.Label(labelToken, Tone.TextMuted);
        }
    }
}

/// <summary>
/// The potion belt: four keycaps with counts, and the shared-cooldown wipe
/// (D16). The keycap sits in a fixed chip at the slot's top-left so the
/// number row aligns across slots; the name takes the rest of the top row.
/// Two columns of two (2 x 112 + 8 du): beside the orbs in the HUD's corner,
/// as tall as they are, and inside the narrow column's fixed width, where one
/// row of four hung 224 du past the panel. A potion with a picture (L31) draws it at the slot's
/// left, keycap and count on its corners (<see cref="Pictured"/>). With <see cref="BeltStripProps.OnSlot"/> (the
/// inventory's move mode) every slot is a click target wearing the accent, and the picked one
/// a heavier frame.
/// </summary>
public sealed class BeltStrip : UiPanel<BeltStripProps>
{
    public const float SlotDu = 112;

    /// <summary>The potion's picture, square at the slot's left (its 48 du less the slot's padding).</summary>
    private const float ArtDu = 40;

    private readonly IDescentBelt _belt;
    private readonly IUiTextureLibrary _textures;
    private readonly UiSize[] _pair = [Size.Du(SlotDu), Size.Du(SlotDu)];

    public BeltStrip(IDescentBelt belt, IUiTextureLibrary textures) => (_belt, _textures) = (belt, textures);

    public override void Describe(ref UiFrame ui, in BeltStripProps p)
    {
        using (ui.Grid(_pair, Space.S, Space.S).Key("belt"))
        {
            for (int i = 0; i < _belt.SlotCount; i++)
            {
                bool armed = p.OnSlot is not null;
                var cell = ui.Box().Size(Size.Du(SlotDu), Size.Du(48)).Fill(Tone.SurfaceRaised).Round(Radius.M)
                             .Border(armed || _belt.SlotReady ? Tone.Accent : Tone.Line, armed && p.Picked == i ? 2 : 1).Key(i);
                // Dragging (the inventory's): a filled slot drags off to the bag, a bag potion drops on a slot.
                if (p.DragKind != 0 && _belt.SlotName(i).Length > 0)
                    ui.DragSource(cell, p.DragKind, i);
                var slotDrop = p.OnDrop is null ? default : ui.DropTarget(cell);
                if (slotDrop.Over && slotDrop.Payload.Kind != p.DragKind)
                    cell.Border(Tone.Accent, 2);
                var hit = armed ? ui.Interact(cell) : default;
                using (cell)
                {
                    if (!_belt.SlotReady)
                        ui.Rect(Tone.Scrim, Size.Fill, Size.Fill).Layered();   // the shared-cooldown wipe
                    string name = _belt.SlotName(i);
                    string icon = _belt.SlotIcon(i);
                    int art = name.Length > 0 && icon.Length > 0 ? _textures.Find(icon) : 0;
                    if (art != 0)
                        Pictured(ref ui, i, art, name);
                    else
                        using (ui.Column(Space.None, Align.Start).Size(Size.Fill, Size.Fill).Pad(Space.XS, Space.XS))
                        {
                            using (ui.Row(Space.XS, Align.Centre))
                            {
                                Keycap(ref ui, i);
                                if (name.Length > 0)
                                    ui.Data(name, Text.Caption, Tone.Text).Elide().Width(Size.Fill);
                            }
                            if (name.Length > 0)
                                using (ui.Row(Space.None, Align.End))
                                    ui.Number(_belt.SlotCountOf(i), Text.Label);
                        }
                }
                if (hit.Clicked)
                    p.OnSlot?.Invoke(i);
                if (slotDrop.Dropped && slotDrop.Payload.Kind != p.DragKind)
                    p.OnDrop?.Invoke(slotDrop.Payload.Kind, slotDrop.Payload.Value, i);
            }
        }
    }

    /// <summary>
    /// A slot with its potion's picture (L31), the way an ARPG belt reads: the picture at the left
    /// with the keycap on its top-left corner and the count on its bottom-right, the name beside
    /// it over two lines (the sizes of one potion share a picture, so the name tells them apart).
    /// </summary>
    private void Pictured(ref UiFrame ui, int i, int art, string name)
    {
        using (ui.Row(Space.XS, Align.Centre).Size(Size.Fill, Size.Fill).Pad(Space.XS, Space.XS))
        {
            using (ui.Box().Size(Size.Du(ArtDu), Size.Du(ArtDu)))
            {
                ui.Texture(art, Size.Du(ArtDu), Size.Du(ArtDu)).At(UiAnchor.Centre).Layered();
                Keycap(ref ui, i, layered: true);
                using (ui.Box().Fill(Tone.Window).Round(Radius.S).Pad(Space.XS, Space.None)
                         .At(UiAnchor.BottomRight).Layered())
                    ui.Number(_belt.SlotCountOf(i), Text.Caption);
            }
            ui.Data(name, Text.Caption, Tone.Text).Wrap(SlotDu - ArtDu - 3 * (float)Space.XS).Elide().Width(Size.Fill);
        }
    }

    /// <summary>The slot's key (1 to 4) in its fixed chip.</summary>
    private static void Keycap(ref UiFrame ui, int i, bool layered = false)
    {
        var chip = ui.Box().Size(Size.Du(16), Size.Du(16)).Fill(Tone.Surface).Round(Radius.S);
        if (layered)
            chip = chip.At(UiAnchor.TopLeft).Layered();
        using (chip)
            ui.Text($"{i + 1}", Text.Caption, Tone.TextMuted).Size(Size.Fill, Size.Fill).TextAlign(Align.Centre);
    }
}

/// <summary>
/// What a <see cref="BeltStrip"/> does: with <see cref="OnSlot"/> a click on a slot reports it
/// (0-based) and <see cref="Picked"/> is framed; without, it only shows (the HUD; a
/// <c>default</c> props reads Picked 0, which only an armed strip frames).
/// </summary>
public readonly record struct BeltStripProps(Action<int>? OnSlot = null, int Picked = -1,
                                             int DragKind = 0,                      // non-zero: a filled slot drags off carrying (DragKind, slot)
                                             Action<int, int, int>? OnDrop = null); // a drag dropped on a slot: (kind, value, slot)

/// <summary>
/// What a <see cref="SkillSlotsStrip"/> does: when <see cref="Armed"/> (a learned skill is
/// picked in the skill window) every slot wears the accent and a click on one reports it
/// through <see cref="OnSlot"/> (0-based); otherwise it only shows.
/// </summary>
public readonly record struct SkillSlotsProps(bool Armed = false, Action<int>? OnSlot = null, bool Compact = false);

/// <summary>
/// The hero's six skill-bar slots (HE6), the belt's family: three columns of two rows of
/// 112 x 48 cells (compact, in the HUD's narrow column: one row of six keys with their
/// cooldowns and no names, the column's width), each with its key (4 to 9) in the belt's keycap chip, the skill's name,
/// the cooldown as a scrim that drains from the top as it runs out, and an accent frame on
/// the slot whose key is held on a charge. The HUD shows it; the skill window shows it as
/// the bar it assigns into.
/// </summary>
public sealed class SkillSlotsStrip : UiPanel<SkillSlotsProps>
{
    public const float SlotDu = BeltStrip.SlotDu;
    public const float CellDu = 48;

    /// <summary>The strip's width: three slots and their two gaps.</summary>
    public const float WidthDu = 3 * SlotDu + 2 * (float)Space.S;

    /// <summary>The key of the first slot (the client's key actions bind 4 to 9).</summary>
    public const int FirstKey = 4;

    private readonly IDescentSkillSlots _slots;
    private readonly UiSize[] _three = [Size.Du(SlotDu), Size.Du(SlotDu), Size.Du(SlotDu)];
    private readonly UiSize[] _six = [Size.Du(CompactDu), Size.Du(CompactDu), Size.Du(CompactDu), Size.Du(CompactDu), Size.Du(CompactDu), Size.Du(CompactDu)];

    /// <summary>A compact cell's side: six and their gaps fit the HUD's narrow column.</summary>
    public const float CompactDu = 36;

    public SkillSlotsStrip(IDescentSkillSlots slots) => _slots = slots;

    public override void Describe(ref UiFrame ui, in SkillSlotsProps p)
    {
        using (ui.Grid(p.Compact ? _six : _three, Space.S, Space.S).Key("skills"))
        {
            for (int i = 0; i < _slots.SlotCount; i++)
            {
                bool charging = _slots.SlotCharging(i);
                float left = Math.Clamp(_slots.SlotCooldown(i), 0f, 1f);
                float w = p.Compact ? CompactDu : SlotDu, h = p.Compact ? CompactDu : CellDu;
                var cell = ui.Box().Size(Size.Du(w), Size.Du(h)).Fill(Tone.SurfaceRaised).Round(Radius.M)
                             .Border(p.Armed || charging ? Tone.Accent : Tone.Line, p.Armed || charging ? 2 : 1).Key(i);
                var hit = p.OnSlot is null ? default : ui.Interact(cell);
                using (cell)
                {
                    if (left > 0f)
                    {
                        // The cooldown, draining: a scrim the height of what is left, and
                        // a warning rail along the bottom as long (the scrim alone read as
                        // barely darker on the HUD's dark panel, live).
                        ui.Rect(Tone.Scrim, Size.Fill, Size.Du(h * left)).At(UiAnchor.Bottom).Layered();
                        ui.Rect(Tone.Warning, Size.Du(w * left), Size.Du(4)).At(UiAnchor.BottomLeft).Layered();
                    }
                    string name = _slots.SlotNameToken(i);
                    using (ui.Row(Space.XS, Align.Centre).Size(Size.Fill, Size.Fill).Pad(Space.XS, Space.XS))
                    {
                        using (ui.Box().Size(Size.Du(16), Size.Du(16)).Fill(Tone.Surface).Round(Radius.S))
                            ui.Text($"{FirstKey + i}", Text.Caption, Tone.TextMuted).Size(Size.Fill, Size.Fill).TextAlign(Align.Centre);
                        if (name.Length > 0 && !p.Compact)
                            ui.Text(name, Text.Caption, Tone.Text).Wrap(SlotDu - 32).Elide().Width(Size.Fill);
                    }
                }
                if (hit.Clicked)
                    p.OnSlot?.Invoke(i);
            }
        }
    }
}

/// <summary>
/// An open window's status line (<see cref="IDescentWindowStatus"/>): the last notice the
/// server sent, in the warning ink with its mark, for as long as the source shows it; a row
/// of the same height with nothing in it otherwise, so the window does not jump.
/// </summary>
public sealed class StatusRow(IDescentWindowStatus status) : UiPanel
{
    public const float HeightDu = 24;

    public override void Describe(ref UiFrame ui)
    {
        bool showing = status.Showing && status.Text.Length > 0;
        using (ui.Row(Space.S, Align.Centre).Size(Size.Fill, Size.Du(HeightDu)).Key("status")
                 .Fill(showing ? Tone.Surface : Tone.None).Round(Radius.S))
        {
            if (!showing)
                return;
            ui.Icon(UiShape.Cross45, Tone.Warning, 16);
            ui.Data(status.Text, Text.Caption, Tone.Warning).Elide().Width(Size.Fill);
        }
    }
}

/// <summary>What one <see cref="PartyPill"/> shows.</summary>
public readonly record struct PartyPillProps(DescentPartyMember Member, bool Focus, bool Reviving);

/// <summary>
/// A party frame (R26): person glyph, name, life meter; a downed member turns
/// to the danger tone with the dead mark and a distance caption; the member
/// doing the reviving answers with an accent check. The HUD's left column
/// (compact) and the party window (Focus) share it.
/// </summary>
public sealed class PartyPill : UiPanel<PartyPillProps>
{
    public override void Describe(ref UiFrame ui, in PartyPillProps p)
    {
        var m = p.Member;
        var tone = m.Downed ? Tone.Danger : Tone.TeamA;
        bool compact = ui.Narrow && !p.Focus;

        using (ui.Row(Space.S, Align.Centre))
        {
            ui.Icon(m.Downed ? UiShape.Cross45 : UiShape.Person, tone, compact ? 12 : 16);
            ui.Data(m.Name, compact ? Text.Caption : Text.Body).Elide().Width(Size.Du(compact ? 96 : 160));
            if (m.Hardcore)
                // Warning, not Danger: Danger measures 4.4:1 on an opaque
                // SurfaceRaised (the downed lane's measurement), and HC is a
                // mode flag, not an alert — Danger stays with the downed icon.
                ui.Text("#Descent_Hardcore_Chip", Text.Caption, Tone.Warning);
            if (m.Downed)
            {
                ui.Text($"{m.DistanceUnits}u", Text.Caption, Tone.Warning);
            }
            else
            {
                float f = m.LifeMax > 0 ? System.Math.Clamp(m.Life / (float)m.LifeMax, 0f, 1f) : 1f;
                ui.Meter(ui.Animate("m", f, Motion.Standard), f <= 0.25f ? Tone.Danger : tone, Size.Du(compact ? 48 : 96), 4);
            }
            if (p.Reviving)
                ui.Shape(UiShape.Check, Tone.Accent, 16);
        }
    }
}

/// <summary>Rank dots beside a skill or spell name: filled, hollow, and item-bonus in warning.</summary>
public readonly record struct RankPipsProps(int Rank, int MaxRank, int BonusRanks);

public sealed class RankPips : UiPanel<RankPipsProps>
{
    public override void Describe(ref UiFrame ui, in RankPipsProps p)
    {
        using (ui.Row(Space.S, Align.Centre).Key("pips"))
        {
            for (int i = 0; i < p.MaxRank; i++)
            {
                bool bonus = i >= p.Rank && i < p.Rank + p.BonusRanks;
                var t = i < p.Rank ? Tone.Accent : bonus ? Tone.Warning : Tone.Line;
                ui.Shape(UiShape.Dot, t, 8);
            }
            ui.Text($"{p.Rank + p.BonusRanks} / {p.MaxRank}", Text.Caption, Tone.TextMuted);
        }
    }
}

/// <summary>
/// The level-up flourish's timing: the XP bar beats (its frame and level chip
/// lit, then dimmed, eased with <see cref="Motion.Quick"/>) for
/// <see cref="BeatsSeconds"/>, stays lit, and fades out with
/// <see cref="Motion.Slow"/> once <see cref="Seconds"/> have passed; the
/// banner shows as long, in and out with <see cref="Motion.Standard"/>.
/// </summary>
public static class LevelUpFlourish
{
    /// <summary>How long the flourish lasts after the level-up, in seconds.</summary>
    public const float Seconds = 4f;

    /// <summary>How long the bar beats, in seconds: three beats of two halves.</summary>
    public const float BeatsSeconds = 1.5f;

    /// <summary>Half a beat, in seconds: lit, then dimmed.</summary>
    public const float HalfBeatSeconds = 0.25f;

    /// <summary>How lit a dimmed half-beat stays.</summary>
    public const float Dimmed = 0.25f;

    /// <summary>Whether a level-up <paramref name="since"/> seconds ago is still flourishing (a negative since is none).</summary>
    public static bool Showing(float since) => since >= 0f && since < Seconds;

    /// <summary>How lit the bar should be <paramref name="since"/> seconds after a level-up: 0 to 1.</summary>
    public static float Lit(float since)
    {
        if (!Showing(since))
            return 0f;
        if (since >= BeatsSeconds)
            return 1f;
        return ((int)(since / HalfBeatSeconds) & 1) == 0 ? 1f : Dimmed;
    }

    /// <summary>The easing towards <see cref="Lit"/>: quick while beating, slow as it fades.</summary>
    public static Motion Easing(float since) => since >= 0f && since < BeatsSeconds ? Motion.Quick : Motion.Slow;
}

/// <summary>
/// The XP bar across the top of the HUD (plan_descent_logic L5): the level
/// chip, the bar, and the level-up hint while points wait to be spent, on its
/// own panel. A level-up lights it (<see cref="LevelUpFlourish"/>): an accent
/// frame and an accent level chip that beat, hold and fade. Level 0 is no
/// hero yet: the bar draws nothing.
/// </summary>
public sealed class XpBar : UiPanel
{
    private readonly IDescentXp _xp;
    private readonly IDescentLevelUp _levelUp;
    private readonly LevelUpHint _hint;

    /// <summary>The bar's width, du: on a narrow screen, under <see cref="WideFromDu"/>, and wider.</summary>
    public const float NarrowBarDu = 240, MidBarDu = 400, WideBarDu = 480;

    /// <summary>The design width from which the bar takes its whole <see cref="WideBarDu"/>.</summary>
    public const float WideFromDu = 1600;

    public XpBar(IDescentXp xp, IDescentLevelUp levelUp, LevelUpHint hint)
    {
        _xp = xp;
        _levelUp = levelUp;
        _hint = hint;
    }

    public override void Describe(ref UiFrame ui)
    {
        if (_xp.Level <= 0)
            return;
        float f = _xp.XpToNext > 0 ? System.Math.Clamp(_xp.Xp / (float)_xp.XpToNext, 0f, 1f) : 1f;
        float since = _levelUp.SinceLevelUp;
        float lit = ui.Animate("levelup", LevelUpFlourish.Lit(since), LevelUpFlourish.Easing(since));
        var panel = ui.Row(Space.S, Align.Centre).Fill(Tone.Surface).Round(Radius.M).Pad(Space.S, Space.XS).Key("xp");
        if (lit > 0.01f)
            panel.Border(((UiPaint)Tone.Accent).WithOpacity(lit), 2);
        using (panel)
        {
            // The level reads as a chip: over the world (a gallery, a bare HUD
            // corner) muted Text would have nothing behind it. Lit, its frame
            // and its number take the accent (the HUD's six tones hold no
            // OnAccent to spare for an accent fill).
            bool chipLit = lit > 0.5f;
            var chip = ui.Box().Fill(Tone.SurfaceRaised).Round(Radius.S).Pad(Space.XS, Space.None).Key("level");
            if (chipLit)
                chip.Border(Tone.Accent, 1);
            using (chip)
                ui.Text($"Lv {_xp.Level}", Text.Caption, chipLit ? Tone.Accent : Tone.TextMuted);
            // Under WideFromDu the bar gives up a little, so with the hint
            // beside it the panel clears the party frames top-left (1024x768).
            float barDu = ui.Narrow ? NarrowBarDu : ui.DesignWidth < WideFromDu ? MidBarDu : WideBarDu;
            ui.Meter(ui.Animate("xp", f, Motion.Standard), Tone.Accent, Size.Du(barDu), 8);
            ui.Sub("hint", _hint);
        }
    }
}

/// <summary>
/// The level-up hint, at the XP bar's end while points wait to be spent: "Level
/// up!", then the stat points with the key that opens the character sheet and
/// the skill points with the key that opens the skill tree (each only while it
/// has points; an unbound window shows no keycap). Spent, it is gone.
/// </summary>
public sealed class LevelUpHint(IDescentXp xp, IDescentHeroKeys keys) : UiPanel
{
    public override void Describe(ref UiFrame ui)
    {
        int stats = xp.AttributePoints, skills = xp.SkillPoints;
        if (stats <= 0 && skills <= 0)
            return;
        using (ui.Row(Space.S, Align.Centre).Fill(Tone.SurfaceRaised).Border(Tone.Accent, 1).Round(Radius.S).Pad(Space.S, Space.XS).Key("levelhint"))
        {
            ui.Text("#Descent_Hud_LevelUpReady", Text.Caption, Tone.Accent);
            if (stats > 0)
                Points(ref ui, "stats", keys.CharSheetKey, "#Descent_Hud_StatPoints", stats);
            if (skills > 0)
                Points(ref ui, "skills", keys.SkillTreeKey, "#Descent_Hud_SkillPoints", skills);
        }
    }

    private static void Points(ref UiFrame ui, string key, string keycap, string token, int points)
    {
        using (ui.Row(Space.XS, Align.Centre).Key(key))
        {
            if (keycap.Length > 0)
                using (ui.Box().Fill(Tone.Surface).Border(Tone.TextMuted, 1).Round(Radius.S).Pad(Space.XS, Space.None).MinWidth(16))
                    ui.Data(keycap, Text.Caption, Tone.Text).TextAlign(Align.Centre);
            ui.Text(token, Text.Caption, Tone.Text);
            ui.Text($"{points}", Text.Caption, Tone.Accent);
        }
    }
}

/// <summary>
/// The level-up banner (<see cref="LevelUpFlourish"/>): "LEVEL UP" and the
/// level reached, on an accent-framed panel under the XP bar and the boss
/// bar's place, faded in and out with <see cref="Motion.Standard"/>.
/// </summary>
public sealed class LevelUpBanner(IDescentLevelUp levelUp) : UiPanel
{
    /// <summary>How far down the banner hangs, du: past the XP bar and the boss bar under it (48 + 56 du).</summary>
    public const float TopDu = 128;

    public override void Describe(ref UiFrame ui)
    {
        float since = levelUp.SinceLevelUp;
        float shown = ui.Animate("banner", LevelUpFlourish.Showing(since) ? 1f : 0f, Motion.Standard);
        if (shown <= 0.01f)
            return;
        using (ui.Box().At(UiAnchor.Top).Inset(Space.None, new UiLength(TopDu, false))
                 .Fill(Tone.Surface).Border(Tone.Accent, 2).Round(Radius.M).Pad(Space.L, Space.S).Opacity(shown).Key("levelup"))
            using (ui.Row(Space.M, Align.Centre))
            {
                ui.Text("#Descent_Hud_LevelUp", Text.Heading, Tone.Accent);
                ui.Number(levelUp.LevelReached, Text.Number, Tone.Text);
            }
    }
}

/// <summary>
/// What an <see cref="ItemGrid"/> shows: whose items, how big a cell is, and the owner's
/// callbacks. Every index the grid reports is a key in the source's keying: an item's top-left
/// cell, or with <see cref="UseEmpty"/> a free cell (or, an item being moved, the cell its
/// top-left would go to).
/// </summary>
public readonly record struct ItemGridProps(
    IDescentItemGridSource? Grid,                 // the backpack, the stash or a vendor's wares, by shape
    Action<int>? OnHover,                         // the item's key, when the pointer rests on it
    Action<int>? OnUse,                           // the item's key on a click (see UseEmpty)
    IDescentInspectActions? InspectActions = null,   // the slot's button opens the modal
    int Picked = -1,                              // an item picked up for a move: framed in the accent, its drop previewed
    bool UseEmpty = false,                        // an empty cell's click reaches OnUse too (a move's target)
    float CellDu = ItemSlot.SizeDu,               // a cell's side; at least 36 du keeps a cell a click target
    int Selected = -1,                            // an item chosen for the owner's action: framed in the accent
    int DragKind = 0,                             // non-zero: an item dragged off this grid carries (DragKind, its key)
    Func<int, int, GridDropSize>? DropSize = null,    // what a drag of another kind (kind, value) would put here; Width 0: not taken
    Action<int, int, int>? OnDrop = null,         // a drag dropped here: (kind, value, the top-left cell it goes to)
    bool MoveByDrag = true);                      // an item of this grid dropped back on it moves (false: no such move; the stash's)

/// <summary>
/// What a drag of another kind would put on an <see cref="ItemGrid"/>: the footprint it takes in
/// cells (0 wide: this grid takes no such drag), whether the owner allows it (a ware the purse
/// covers), and the item, drawn under the pointer while it is dragged (null: nothing drawn).
/// </summary>
public readonly record struct GridDropSize(int Width, int Height, bool Allowed, DescentItemView? Item = null);

/// <summary>
/// The item grid (plan_descent_logic, 2026-12-06; Diablo's backpack): a fixed-width grid of
/// wells where each item is drawn once, an <see cref="ItemSlot"/> spanning its size's cells.
/// Free cells are empty wells; the rows past the source's capacity are the withdraw-only tail
/// (2d), dimmed, where an item keyed off the grid is shown on a strip of its own. The pointer
/// is read over the whole grid (one target: the cell under it), so a hovered item is its whole
/// footprint, framed. With an item picked up, the cells it would cover at the pointer are
/// tinted: the accent where it fits (free cells, or one item that fits back where the picked
/// one came from: a swap), danger where it is refused; the server decides either way. One panel
/// instance can serve two grids (the stash screen's): each <c>ui.Sub</c> key keeps its ids apart.
///
/// <para>Dragging (the vendor's buy and sell by drag, 2026-12-06): with a <see cref="ItemGridProps.DragKind"/>
/// an item can be dragged off the grid, drawn under the pointer; dropped back on its grid it is a
/// move to where its footprint is previewed (as a pick and place by clicks, which still works);
/// dropped elsewhere it is that target's. A drag of another kind the owner sizes
/// (<see cref="ItemGridProps.DropSize"/>) is previewed at the cell under the pointer, or where it
/// would land at the first fit when it does not fit there: the accent when it would be taken,
/// danger when not; its drop reports the cell, and the server decides.</para>
/// </summary>
public sealed class ItemGrid : UiPanel<ItemGridProps>
{
    /// <summary>The smallest cell a screen may ask for: still a 32 du click target with its gaps.</summary>
    public const float MinCellDu = 36;

    /// <summary>The gap between two cells.</summary>
    public const float GapDu = (float)Space.XS;

    private readonly ItemSlot _slot;
    private int[] _owner = [];                     // item index per shown cell, -1 for a free one
    private int[] _shown = [];                     // each item's shown key (an off-grid item's strip place)
    private int _rows;                             // the grid's rows (capacity / columns)
    private int _shownRows;                        // the rows drawn: the grid, what reaches past it, the strip
    private int _forced = -1;                      // a cell the pointer is held on (a sample's drop preview)
    private UiDragPayload _previewDrag;            // a drag held over that cell (a sample's drag in flight)
    private UiBox _hoveredBox;                     // the item under the pointer, drawn this frame
    private long _hoveredFrame = -1;               // the frame it was drawn in

    public ItemGrid(ItemSlot slot) => _slot = slot;

    /// <summary>A grid's width in du for <paramref name="columns"/> cells of <paramref name="cellDu"/>.</summary>
    public static float WidthOf(int columns, float cellDu = ItemSlot.SizeDu) => columns * cellDu + (columns - 1) * GapDu;

    /// <summary>The cell side that fits <paramref name="columns"/> into <paramref name="widthDu"/>, between <see cref="MinCellDu"/> and <see cref="ItemSlot.SizeDu"/>.</summary>
    public static float CellFor(int columns, float widthDu) =>
        Math.Clamp(MathF.Floor((widthDu - (columns - 1) * GapDu) / Math.Max(1, columns)), MinCellDu, ItemSlot.SizeDu);

    /// <summary>Holds the pointer on <paramref name="cell"/> while none is over the grid (the samples' drop preview); -1 lets go.</summary>
    public void Point(int cell) => _forced = cell;

    /// <summary>Holds a drag of (<paramref name="kind"/>, <paramref name="value"/>) over the <see cref="Point"/> cell while no real drag is under way (the samples' drag in flight); kind 0 lets go.</summary>
    public void PreviewDrag(int kind, int value) => _previewDrag = new UiDragPayload(kind, value);

    /// <summary>
    /// The box of the item under the pointer as this frame drew it: what an item tooltip hangs
    /// from (flipping to its other side at the screen's edge, so it never slides over the item);
    /// false when none was drawn this frame. Named <c>hovered-item</c> for the tooltip facts.
    /// </summary>
    public bool TryHovered(ref UiFrame ui, out UiBox box)
    {
        box = _hoveredBox;
        return _hoveredFrame == ui.FrameNumber;
    }

    public override void Describe(ref UiFrame ui, in ItemGridProps p)
    {
        if (p.Grid is not { } grid || grid.Columns < 1)
            return;
        int cols = grid.Columns;
        Layout(grid);
        float cell = p.CellDu, pitch = cell + GapDu;
        var area = ui.Box().Key("grid").Size(Size.Du(WidthOf(cols, cell)), Size.Du(_shownRows * pitch - GapDu));
        var hit = p.OnUse is null && p.OnHover is null ? default : ui.Interact(area);
        int at = _forced;
        if (hit.Hovered && ui.TryLastRect(area, out var rect))
        {
            float px = pitch * ui.PixelScale;
            int col = (int)MathF.Floor((ui.MouseX - rect.X) / px);
            int row = (int)MathF.Floor((ui.MouseDu.Y * ui.PixelScale - rect.Y) / px);
            at = col >= 0 && col < cols && row >= 0 && row < _shownRows ? row * cols + col : -1;
        }
        // A drag over the grid or released on it: the cell its ghost's top-left is nearest, read
        // from where the drag is and how the hand holds it (the user's ruling of 2026-12-06: the
        // item keeps the spot it was grabbed by), whatever slot part sits under it.
        var drop = p.OnDrop is null && p.DragKind == 0 ? default : ui.DropTarget(area);
        if ((drop.Over || drop.Dropped) && ui.TryLastRect(area, out var dropRect))
        {
            float ppx = pitch * ui.PixelScale;
            var (gx, gy) = GhostCorner(drop.Payload, drop.X, drop.Y, ppx);
            int col = Math.Clamp((int)MathF.Floor((gx + ppx / 2 - dropRect.X) / ppx), 0, cols - 1);
            int row = Math.Clamp((int)MathF.Floor((gy + ppx / 2 - dropRect.Y) / ppx), 0, _shownRows - 1);
            at = row * cols + col;
        }
        bool previewing = !ui.Dragging && !drop.Dropped && _previewDrag.Kind != 0 && _forced >= 0;
        if (previewing)
            drop = new UiDropState(true, false, _previewDrag, 0f, 0f);
        bool dragging = ui.Dragging || previewing;
        int hovered = at >= 0 && !dragging && !drop.Dropped ? _owner[at] : -1;
        if (p.DragKind != 0 && hovered >= 0 && !dragging)
        {
            // The item under the pointer, as last laid out: the drag's grab is measured from its top-left.
            if (ui.TryLastRect(area, out var heldIn))
            {
                float ppx = pitch * ui.PixelScale;
                var it = grid.Item(hovered);
                int k = _shown[hovered];
                ui.DragSource(area, p.DragKind, it.Key,
                              new UiRect(heldIn.X + k % cols * ppx, heldIn.Y + k / cols * ppx,
                                         it.Width * ppx - GapDu * ui.PixelScale, it.Height * ppx - GapDu * ui.PixelScale));
            }
            else
                ui.DragSource(area, p.DragKind, grid.Item(hovered).Key);
        }

        // What is moving: an item picked up by a click, or one of this grid's being dragged.
        var dragged = drop.Dropped || previewing ? drop.Payload : ui.DragPayload;
        bool mine = p.DragKind != 0 && (dragging || drop.Dropped) && dragged.Kind == p.DragKind;
        bool ownDrag = mine && p.MoveByDrag;
        int picked = ownDrag ? IndexOf(grid, dragged.Value) : IndexOf(grid, p.Picked);
        int target = picked >= 0 && at >= 0 ? Target(grid, picked, at) : -1;
        if (ownDrag && !drop.Over && !drop.Dropped)
            target = -1;   // dragged off the grid: nothing to preview here

        // A drag of another kind the owner sizes: where it would land, and whether it is taken.
        var foreign = !ownDrag && (drop.Over || drop.Dropped) && p.DropSize is { } sizeOf
            ? sizeOf(dragged.Kind, dragged.Value) : default;
        int foreignAt = foreign.Width > 0 && at >= 0 ? Place(cols, foreign.Width, foreign.Height, at) : -1;
        bool foreignHere = foreignAt >= 0 && Free(cols, foreignAt, foreign.Width, foreign.Height);
        int foreignShown = foreignHere ? foreignAt : foreign.Width > 0 && foreignAt >= 0 ? FirstFree(cols, foreign.Width, foreign.Height) : -1;

        using (area)
        {
            // The free wells first, then each item once over its cells (they never share a cell).
            for (int c = 0; c < _shownRows * cols; c++)
            {
                if (_owner[c] >= 0)
                    continue;
                // Past the grid (2d's withdraw-only tail) a well is hollow, its edge in the warning tone.
                bool tail = c / cols >= _rows;
                ui.Rect(tail ? (UiPaint)Tone.None : (UiPaint)Tone.Surface, Size.Du(cell), Size.Du(cell))
                  .Key(c).Round(Radius.M).Border(tail ? ((UiPaint)Tone.Warning).WithOpacity(0.4f) : (UiPaint)Tone.Line, 1).At(UiAnchor.TopLeft)
                  .Inset(new UiLength(c % cols * pitch, false), new UiLength(c / cols * pitch, false));
            }
            for (int i = 0; i < grid.ItemCount; i++)
            {
                var it = grid.Item(i);
                int key = _shown[i];
                float w = it.Width * pitch - GapDu, h = it.Height * pitch - GapDu;
                var itemBox = ui.Box().Key(-100_000 - i).Size(Size.Du(w), Size.Du(h)).At(UiAnchor.TopLeft)
                                .Inset(new UiLength(key % cols * pitch, false), new UiLength(key / cols * pitch, false));
                if (i == hovered)
                {
                    _hoveredBox = itemBox.Name("hovered-item");
                    _hoveredFrame = ui.FrameNumber;
                }
                using (itemBox)
                    ui.Sub(-1 - i, _slot,
                           new ItemSlotProps(it.Item, false, it.WithdrawOnly, it.Key == p.Picked || it.Key == p.Selected,
                                             i == hovered && picked < 0, p.InspectActions is not null, it.Key,
                                             p.InspectActions, w, h));
            }
            // A foreign drag's footprint: at the pointer when it fits there, else where the first fit
            // would put it, in the accent when the owner allows it; danger at the pointer otherwise.
            if (foreign.Width > 0 && foreignAt >= 0)
            {
                bool taken = foreign.Allowed && foreignShown >= 0;
                int shownAt = taken ? foreignShown : foreignAt;
                ui.Rect(((UiPaint)(taken ? Tone.Accent : Tone.Danger)).WithOpacity(0.3f),
                        Size.Du(foreign.Width * pitch - GapDu), Size.Du(foreign.Height * pitch - GapDu))
                  .Key("drop-in").Name(taken ? "drop-in" : "drop-in-refused").Round(Radius.M).Border(taken ? Tone.Accent : Tone.Danger, 2).At(UiAnchor.TopLeft)
                  .Inset(new UiLength(shownAt % cols * pitch, false), new UiLength(shownAt / cols * pitch, false))
                  .Layered();
            }
            // The drop preview: the picked item's footprint where it would go, over what is there.
            if (target >= 0)
            {
                var size = grid.Item(picked);
                bool fits = Fits(grid, picked, target);
                ui.Rect(((UiPaint)(fits ? Tone.Accent : Tone.Danger)).WithOpacity(0.3f),
                        Size.Du(size.Width * pitch - GapDu), Size.Du(size.Height * pitch - GapDu))
                  .Key("drop").Round(Radius.M).Border(fits ? Tone.Accent : Tone.Danger, 2).At(UiAnchor.TopLeft)
                  .Inset(new UiLength(target % cols * pitch, false), new UiLength(target / cols * pitch, false))
                  .Layered();
            }
        }

        // This grid's own item, dragged: drawn under the pointer, its footprint's size.
        if (mine && ui.Dragging && IndexOf(grid, dragged.Value) is var g and >= 0)
            Ghost(ref ui, _slot, grid.Item(g).Item, grid.Item(g).Width, grid.Item(g).Height, cell);

        if (drop.Dropped && p.OnDrop is { } dropped)
        {
            if (ownDrag && target >= 0)
                dropped(dragged.Kind, dragged.Value, target);
            else if (!ownDrag && foreign.Width > 0 && foreignAt >= 0)
                dropped(dragged.Kind, dragged.Value, foreignAt);
            return;
        }
        if (hovered >= 0 && picked < 0 && p.OnHover is { } hv)
            hv(grid.Item(hovered).Key);
        if (!hit.Clicked || p.OnUse is not { } use || at < 0)
            return;
        if (picked >= 0)
        {
            if (target >= 0)
                use(target);
        }
        else if (hovered >= 0)
            use(grid.Item(hovered).Key);
        else if (p.UseEmpty && at / cols < _rows)
            use(at);
    }

    /// <summary>
    /// Where each item is shown and which shown cell it covers: an item keyed on the grid at its
    /// key; an item keyed off it on a strip below the grid and whatever reaches past it, packed
    /// left to right a shelf at a time. Not a describe method: the buffers grow here, never per frame.
    /// </summary>
    private void Layout(IDescentItemGridSource grid)
    {
        int cols = grid.Columns, n = grid.ItemCount;
        _rows = Math.Max(0, grid.Capacity / cols);
        int tail = _rows;
        for (int i = 0; i < n; i++)
        {
            var it = grid.Item(i);
            if (it.Key >= 0 && it.Key < _rows * cols)
                tail = Math.Max(tail, it.Key / cols + it.Height);
        }
        if (_shown.Length < n)
            _shown = new int[n];
        int x = 0, shelf = tail, shelfH = 0;
        for (int i = 0; i < n; i++)
        {
            var it = grid.Item(i);
            if (it.Key >= 0 && it.Key < _rows * cols)
            {
                _shown[i] = it.Key;
                continue;
            }
            int w = Math.Min(it.Width, cols);
            if (x + w > cols)
            {
                shelf += shelfH;
                x = 0;
                shelfH = 0;
            }
            _shown[i] = shelf * cols + x;
            x += w;
            shelfH = Math.Max(shelfH, it.Height);
        }
        _shownRows = Math.Max(1, Math.Max(tail, shelf + shelfH));
        int cells = _shownRows * cols;
        if (_owner.Length < cells)
            _owner = new int[cells];
        Array.Fill(_owner, -1, 0, cells);
        for (int i = 0; i < n; i++)
        {
            var it = grid.Item(i);
            int key = _shown[i], row = key / cols, col = key % cols;
            for (int r = row; r < Math.Min(_shownRows, row + it.Height); r++)
                for (int c = col; c < Math.Min(cols, col + it.Width); c++)
                    if (_owner[r * cols + c] < 0)
                        _owner[r * cols + c] = i;
        }
    }

    /// <summary>
    /// An item being dragged, drawn under the pointer in an overlay of its own at its footprint's
    /// size (<paramref name="width"/> x <paramref name="height"/> cells of <paramref name="cellDu"/>):
    /// what every screen's drag draws, a grid's own items and a vendor's wares alike, in the
    /// caller's <paramref name="slot"/> part.
    /// </summary>
    public static void Ghost(ref UiFrame ui, ItemSlot slot, DescentItemView item, int width, int height, float cellDu)
    {
        float pitch = cellDu + GapDu, w = width * pitch - GapDu, h = height * pitch - GapDu;
        float s = ui.PixelScale;
        var (left, top) = GhostCorner(ui.DragPayload, ui.MouseX, ui.MouseDu.Y * s, pitch * s);
        using (ui.Overlay("drag-ghost"))
        using (ui.Box().Size(Size.Du(w), Size.Du(h)).At(UiAnchor.TopLeft).Name("ghost")
                 .Inset(new UiLength(left / s, false), new UiLength(top / s, false)).Opacity(0.85f))
            ui.Sub("ghost", slot, new ItemSlotProps(item, false, false, true, false, WidthDu: w, HeightDu: h));
    }

    /// <summary>
    /// Where a dragged thing's top-left is, px, with the pointer at (<paramref name="x"/>,
    /// <paramref name="y"/>): the pointer less the grab, so it moves rigidly with the hand as it
    /// was taken (the user's ruling of 2026-12-06); with no grab (a ware row: no footprint to
    /// take it by), the pointer on its top-left cell's centre.
    /// </summary>
    public static (float X, float Y) GhostCorner(UiDragPayload payload, float x, float y, float pitchPx) =>
        payload.Grabbed ? (x - payload.GrabX, y - payload.GrabY) : (x - pitchPx / 2, y - pitchPx / 2);

    /// <summary>The cell under (<paramref name="x"/>, <paramref name="y"/>) pixels in a grid laid out at <paramref name="rect"/>; -1 off it.</summary>
    private int CellAt(UiRect rect, float x, float y, float pitchPx, int cols)
    {
        int col = (int)MathF.Floor((x - rect.X) / pitchPx);
        int row = (int)MathF.Floor((y - rect.Y) / pitchPx);
        return col >= 0 && col < cols && row >= 0 && row < _shownRows ? row * cols + col : -1;
    }

    /// <summary>Where a footprint's top-left goes with the pointer on <paramref name="cell"/>: moved in so it stays on the grid; -1 when it cannot.</summary>
    private int Place(int cols, int width, int height, int cell)
    {
        if (width > cols || height > _rows || cell / cols >= _rows)
            return -1;
        return Math.Min(cell / cols, _rows - height) * cols + Math.Min(cell % cols, cols - width);
    }

    /// <summary>Whether every cell of a footprint at <paramref name="at"/> is free and on the grid.</summary>
    private bool Free(int cols, int at, int width, int height)
    {
        int row = at / cols, col = at % cols;
        if (col + width > cols || row + height > _rows)
            return false;
        for (int r = row; r < row + height; r++)
            for (int c = col; c < col + width; c++)
                if (_owner[r * cols + c] >= 0)
                    return false;
        return true;
    }

    /// <summary>The first place a footprint fits, down each column then to the next (the rules' first fit); -1 for none.</summary>
    private int FirstFree(int cols, int width, int height)
    {
        for (int c = 0; c + width <= cols; c++)
            for (int r = 0; r + height <= _rows; r++)
                if (Free(cols, r * cols + c, width, height))
                    return r * cols + c;
        return -1;
    }

    /// <summary>The index of the item keyed <paramref name="key"/>; -1 for none.</summary>
    private static int IndexOf(IDescentItemGridSource grid, int key)
    {
        if (key < 0)
            return -1;
        for (int i = 0; i < grid.ItemCount; i++)
            if (grid.Item(i).Key == key)
                return i;
        return -1;
    }

    /// <summary>Where the picked item's top-left goes with the pointer on <paramref name="cell"/>: the cell, moved in so the footprint stays on the grid; -1 off it.</summary>
    private int Target(IDescentItemGridSource grid, int picked, int cell)
    {
        int cols = grid.Columns;
        var it = grid.Item(picked);
        if (it.Width > cols || it.Height > _rows || cell / cols >= _rows)
            return -1;
        int col = Math.Min(cell % cols, cols - it.Width), row = Math.Min(cell / cols, _rows - it.Height);
        return row * cols + col;
    }

    /// <summary>
    /// Whether the server would take the move (the rules' <c>Move</c>, previewed): onto free cells,
    /// or onto one item that then fits where the picked one came from. Only a preview: the server
    /// decides.
    /// </summary>
    private bool Fits(IDescentItemGridSource grid, int picked, int target)
    {
        int cols = grid.Columns;
        var it = grid.Item(picked);
        int other = -1;
        for (int r = target / cols; r < target / cols + it.Height; r++)
            for (int c = target % cols; c < target % cols + it.Width; c++)
            {
                int o = _owner[r * cols + c];
                if (o < 0 || o == picked || o == other)
                    continue;
                if (other >= 0)
                    return false;
                other = o;
            }
        if (other < 0)
            return true;
        if (it.WithdrawOnly)
            return false;
        // The other item at the picked one's key, beside the picked one at the target.
        var o2 = grid.Item(other);
        int from = it.Key, fr = from / cols, fc = from % cols;
        if (fc + o2.Width > cols || fr + o2.Height > _rows)
            return false;
        for (int r = fr; r < fr + o2.Height; r++)
            for (int c = fc; c < fc + o2.Width; c++)
            {
                int o = _owner[r * cols + c];
                bool underTarget = r >= target / cols && r < target / cols + it.Height && c >= target % cols && c < target % cols + it.Width;
                if (underTarget || (o >= 0 && o != picked && o != other))
                    return false;
            }
        return true;
    }
}

/// <summary>
/// The item tooltip (R17/D22), one compact panel as an ARPG's: the name in its rarity
/// colour; the item level and family small; the affix lines at body size, each "+8 Aim" on
/// one row with the value tinted (green, a curse red, R28); the durability line; the
/// requirement; the broken/inactive banners; the item's model turning in the engine's view
/// (<see cref="IDescentItemPreview"/>); what equipping it would do to the hero's own sheet
/// (<see cref="StatChanges"/>), or without the preview the compare block against the
/// equipped item; and a vendor's price as a small footer line. Values are never drawn in
/// <see cref="Text.Number"/>: that is a plate's figure, too big for a line of copy.
/// The parent places it in a <c>ui.Overlay</c> anchored like a dropdown.
/// </summary>
public sealed class ItemTooltip : UiPanel
{
    private readonly IDescentItemHover _hover;
    private readonly RarityChip _chip = new();
    private readonly ItemModelViewport? _view;
    private readonly StatChanges? _changes;

    public ItemTooltip(IDescentItemHover hover, IDescentItemPreview? preview = null)
    {
        _hover = hover;
        if (preview is not null)
        {
            _view = new ItemModelViewport(preview);
            _changes = new StatChanges(preview);
        }
    }

    public override void Describe(ref UiFrame ui)
    {
        if (!_hover.Hovering)
            return;
        var item = _hover.Item;
        // The HintTip's treatment: an Accent edge, since the tooltip also
        // floats over the world backdrop at portrait scales. Its content
        // stays a left-aligned table: affix rows are scanned, not read as
        // one block.
        using (ui.Box().Fill(Tone.Window).Border(Tone.Accent, 1).Round(Radius.M)
                 .Pad(Space.S, Space.M).Size(Size.Du(300), Size.Auto).Clip())
        {
            using (ui.Column(Space.XS, Align.Start).Width(Size.Fill))
            {
                using (ui.Row(Space.S, Align.Centre).Width(Size.Fill))
                {
                    ui.Sub("chip", _chip, item.Rarity);
                    ui.Data(item.BaseName, Text.Heading).Color(DescentPaints.Of(item.Rarity)).Elide().Width(Size.Fill);
                }
                if (item.HasUnusual && item.Identified && _hover.UnusualEffect.Length > 0)
                    ui.Data(_hover.UnusualEffect, Text.Caption).Color(DescentPaints.Unusual).Elide();
                ui.Text($"ilvl {_hover.Item.ItemLevel} {_hover.Family}", Text.Caption, Tone.TextMuted).Elide();
                if (!item.Identified)
                {
                    // D22: the view carries no affixes; "?" and the caption are all it may say.
                    ui.Text("#Descent_Tip_Unidentified", Text.Caption, Tone.Warning).Wrap(268);
                }
                else
                {
                    for (int i = 0; i < _hover.AffixLineCount; i++)
                        Line(ref ui, i, _hover.AffixLine(i));
                }
                if (item.Broken)
                    ui.Text("#Descent_Tip_Broken", Text.Caption, Tone.Danger);
                else if (item.Inactive)
                    ui.Text("#Descent_Tip_Inactive", Text.Caption, Tone.Warning);
                if (item.MaxDurability > 0)
                {
                    float f = Math.Clamp(item.Durability / (float)item.MaxDurability, 0f, 1f);
                    using (ui.Row(Space.S, Align.Centre))
                    {
                        ui.Text("#Descent_Tip_Durability", Text.Caption, Tone.TextMuted);
                        ui.Text($"{item.Durability} / {item.MaxDurability}", Text.Caption, Tone.TextMuted);
                        ui.Meter(f, f <= 0.25f ? Tone.Danger : Tone.Line, Size.Du(96), 4);
                    }
                }
                if (_hover.RequirementToken.Length > 0)
                    ui.Text(_hover.RequirementToken, Text.Caption,
                        _hover.RequirementMet ? Tone.TextMuted : Tone.Danger);
                if (_view is not null)
                    ui.Sub("view", _view);
                // The hero's own sheet before and after says what the affix-by-affix
                // compare said, and more: with the preview showing, it takes its place.
                if (_hover.CompareHas && _changes is null)
                {
                    ui.Divider();
                    // Name the compare target: the delta rows below read as a
                    // diff only once you see what they are a diff against (R17).
                    // Token and name are separate elements: one interpolated
                    // string would ask the localiser for a key that never exists.
                    using (ui.Row(Space.XS, Align.Centre))
                    {
                        ui.Text("#Descent_Tip_Compare", Text.Caption, Tone.TextMuted);
                        ui.Data(_hover.CompareItem.BaseName, Text.Caption, Tone.Text).Elide();
                    }
                    for (int i = 0; i < _hover.CompareAffixCount; i++)
                    {
                        var mine = _hover.AffixLine(i);
                        var theirs = _hover.CompareAffix(i);
                        int delta = mine.Value - theirs.Value;
                        if (delta == 0) continue;
                        using (ui.Row(Space.XS, Align.Centre).Width(Size.Fill))
                        {
                            ui.Text($"{(delta > 0 ? "+" : "")}{delta}", Text.Body)
                              .Color(delta > 0 ? (UiPaint)Tone.Positive : DescentPaints.Lowered);
                            Name(ref ui, mine);
                        }
                    }
                }
                if (_changes is not null)
                    ui.Sub("changes", _changes);
                // A vendor's price: a small footer line, the Australium dot, the figure (red when
                // the purse is short) and the word.
                if (_hover.Price > 0)
                {
                    ui.Divider();
                    using (ui.Row(Space.XS, Align.Centre))
                    {
                        ui.Shape(UiShape.Dot, DescentPaints.Australium, 8);
                        ui.Number((int)Math.Min(_hover.Price, int.MaxValue), Text.Caption,
                                  _hover.PriceCovered ? Tone.Text : Tone.Danger);
                        ui.Text("#Descent_Tip_Australium", Text.Caption, Tone.TextMuted);
                    }
                }
            }
        }
    }

    /// <summary>
    /// One affix line, "+8 Aim": the value first, tinted (green; a curse red), then the stat it
    /// moves, both at body size. A line with no stat (a fake's) reads its value then its name, the
    /// value red when negative.
    /// </summary>
    private static void Line(ref UiFrame ui, int key, DescentAffixLine a)
    {
        using (ui.Row(Space.XS, Align.Centre).Width(Size.Fill).Key(key))
        {
            if (a.StatToken.Length > 0)
            {
                if (a.Shown.Length > 0)
                    ui.Data(a.Shown, Text.Body).Color(a.Cursed ? DescentPaints.Lowered : (UiPaint)Tone.Positive);
            }
            else
                ui.Number(a.Value, Text.Body).Color(a.Value < 0 ? DescentPaints.Lowered : (UiPaint)Tone.Positive);
            Name(ref ui, a);
        }
    }

    /// <summary>A line's name: the stat's token, else the affix's name as data.</summary>
    private static void Name(ref UiFrame ui, DescentAffixLine a)
    {
        if (a.StatToken.Length > 0)
            ui.Text(a.StatToken, Text.Body).Color(a.Cursed ? DescentPaints.Lowered : (UiPaint)Tone.Text).Elide().Width(Size.Fill);
        else
            ui.Data(a.Name, Text.Body).Elide().Width(Size.Fill);
    }
}

/// <summary>What an <see cref="AttributeRow"/> shows, plus the sheet's staged-plus callback.</summary>
public readonly record struct AttributeRowProps(
    int Index, DescentAttribute Attr, bool ShowPlus, Action<int, int>? OnPlus);

/// <summary>
/// One attribute row of the sheet (C.1): label, the <c>[base][now]</c> pair as
/// two number plates — Now blue above base, red below, Base gold at cap —
/// and the <c>+</c> button only while points remain (the parent decides
/// <c>ShowPlus</c>; shift-click is the parent's ×5 rule).
/// </summary>
public sealed class AttributeRow : UiPanel<AttributeRowProps>
{
    public override void Describe(ref UiFrame ui, in AttributeRowProps p)
    {
        var a = p.Attr;
        var nowPaint = a.Now > a.Base ? DescentPaints.Raised
                     : a.Now < a.Base ? DescentPaints.Lowered : (UiPaint)Tone.Text;
        var basePaint = a.Base >= a.Cap ? DescentPaints.Capped : (UiPaint)Tone.TextMuted;
        using (ui.Row(Space.S, Align.Centre))
        {
            ui.Text(a.NameToken, Text.Body).Width(Size.Du(120));
            // The plates are drawn, not subbed: a plate's value is a pre-built
            // string, and these values are live numbers (ui.Number formats without one).
            Plate(ref ui, 0, a.Base, basePaint);
            Plate(ref ui, 1, a.Now, nowPaint);
            if (p.ShowPlus)
            {
                var plus = ui.Box().Key(p.Index).Size(Size.Du(40), Size.Du(40))
                               .Fill(Tone.SurfaceRaised).Border(Tone.Line, 1).Round(Radius.M);
                var hit = ui.Interact(plus);
                using (plus)
                    ui.Shape(UiShape.Cross, Tone.Accent, 16).At(UiAnchor.Centre);
                if (hit.Clicked) p.OnPlus?.Invoke(p.Index, 1);
            }
        }
    }
    /// <summary>A [base][now] plate: the same recessed field as <see cref="NumberPlate"/>,
    /// holding a live number instead of a view-model string.</summary>
    private static void Plate(ref UiFrame ui, int key, int value, UiPaint ink)
    {
        using (ui.Box().Key(key).Size(Size.Du(72), Size.Du(32)).Fill(Tone.Surface).Border(Tone.Line, 1)
                 .Round(Radius.S).Pad(Space.S, Space.None))
            ui.Number(value, Text.Number).Color(ink).At(UiAnchor.Right).Size(Size.Fill, Size.Fill).TextAlign(Align.End);
    }
}

/// <summary>What a <see cref="ResistRow"/> shows.</summary>
public readonly record struct ResistRowProps(string LabelToken, int Percent, int Cap);

/// <summary>A resistance row (C.1): label, meter, percent — gold at the cap.</summary>
public sealed class ResistRow : UiPanel<ResistRowProps>
{
    public override void Describe(ref UiFrame ui, in ResistRowProps p)
    {
        bool capped = p.Percent >= p.Cap;
        using (ui.Row(Space.S, Align.Centre))
        {
            ui.Text(p.LabelToken, Text.Body).Width(Size.Du(120));
            ui.Meter(Math.Clamp(p.Percent / 100f, 0f, 1f), capped ? DescentPaints.Capped : Tone.Accent, Size.Du(88), 4);
            ui.Text($"{p.Percent} %", Text.Number).Color(capped ? DescentPaints.Capped : (UiPaint)Tone.Text).TextAlign(Align.End);
        }
    }
}

/// <summary>What a <see cref="NumberField"/> shows.</summary>
public readonly record struct NumberFieldProps(string LabelToken, string Value, UiPaint Paint);

/// <summary>The Diablo plate row: a caption at the left, the value in a recessed plate at the right (C.1, the vendor's fee).</summary>
public sealed class NumberField : UiPanel<NumberFieldProps>
{
    private readonly NumberPlate _plate = new();

    public override void Describe(ref UiFrame ui, in NumberFieldProps p)
    {
        using (ui.Row(Space.S, Align.Centre))
        {
            ui.Text(p.LabelToken, Text.Body, Tone.TextMuted).Width(Size.Du(160));
            ui.Sub(p.LabelToken, _plate, new NumberPlateProps(p.Value, p.Paint, Text.Number, 96));
        }
    }
}

/// <summary>What a <see cref="SkillCard"/> shows and what its owner answers with.</summary>
public readonly record struct SkillCardProps(
    DescentSkill Skill, Action<int>? OnBuy, Action<int>? OnHover,
    Action<int>? OnPick = null,   // a click on the card's body picks it to assign to the skill bar
    bool Picked = false);         // the card picked: framed in the positive ink

/// <summary>
/// One skill on the tier ladder (Appendix A): the name in Heading, the rank as
/// pips and <c>n / max</c>, the kind caption, the mana/cooldown copy; the
/// family tag (an accent dot, then the family) for family upgrades. A buyable card wears an accent frame and
/// a <c>+</c>; a card locked by prerequisite dims with a <see cref="UiShape.Lock"/>,
/// a card locked by tier says the level it wants.
/// </summary>
public sealed class SkillCard : UiPanel<SkillCardProps>
{
    private readonly RankPips _pips = new();

    private const float CardDu = 200;

    /// <summary>The buy badge: the inspect chip's size, inset like it.</summary>
    private const float BadgeDu = 32;

    /// <summary>
    /// How wide a copy row may run while the badge shows: from the left padding
    /// to a gap before the badge. The badge is an intended layer (the lint does
    /// not read it), and the family row ran under it, cutting "Bullet Family"
    /// to "Bullet Famil" (the restarted review).
    /// </summary>
    private const float BadgeClearDu = CardDu - (float)Space.S - (float)Space.XS - BadgeDu - (float)Space.S;

    public override void Describe(ref UiFrame ui, in SkillCardProps p)
    {
        var s = p.Skill;
        bool buyable = s.Buyable;
        bool badge = buyable && s.Unlocked && s.PrereqMet;
        var rowW = badge ? Size.Du(BadgeClearDu) : Size.Auto;
        var card = ui.Box().Key(s.Id).Size(Size.Du(CardDu), Size.Du(ui.Narrow ? 116 : 124))
                     .Fill(Tone.Surface).Round(Radius.M)
                     .Border(p.Picked ? Tone.Positive : buyable ? Tone.Accent : Tone.Line, p.Picked || buyable ? 2 : 1)
                     .Pad(Space.S, Space.S);
        var hit = ui.Interact(card);
        if (hit.Hovered) p.OnHover?.Invoke(s.Id);
        if (hit.Clicked) p.OnPick?.Invoke(s.Id);
        using (card)
        {
            using (ui.Column(Space.S, Align.Start))
            {
                ui.Text(s.NameToken, Text.Heading, s.Unlocked ? Tone.Text : Tone.TextMuted).Elide();
                using (ui.Row(Space.S, Align.Centre))
                    ui.Sub("pips", _pips, new RankPipsProps(s.Rank, s.MaxRank, s.BonusRanks));
                using (ui.Row(Space.XS, Align.Centre).Width(rowW))   // XS: a separator dot sits tight
                {
                    ui.Text(KindToken(s.Kind), Text.Caption, Tone.TextMuted);
                    if (s.FamilyTag.Length > 0)
                    {
                        // A drawn dot: the plan's U+25C6 is in no shipped face and
                        // drew as the missing-glyph box (UiGlyphCoverageTests).
                        ui.Shape(UiShape.Dot, Tone.Accent, 8);
                        ui.Text(s.FamilyTag, Text.Caption, Tone.Accent).Elide().Width(badge ? Size.Fill : Size.Auto);
                    }
                }
                if (s.ManaCost.Length > 0 || s.Cooldown.Length > 0)
                    ui.Text($"{s.ManaCost}{(s.ManaCost.Length > 0 && s.Cooldown.Length > 0 ? " · " : "")}{s.Cooldown}",
                        Text.Caption, Tone.TextMuted).Elide().Width(rowW);
                if (!s.Unlocked)
                    ui.Text($"Lv {s.TierUnlockLevel}", Text.Caption, Tone.Text).Elide();   // locked by tier
                else if (!s.PrereqMet)
                    ui.Shape(UiShape.Lock, Tone.TextMuted, 16);                           // locked by prereq
            }
            if (badge)
            {
                // A + badge in the card's corner (drawn, not ui.Button: the key
                // would need a per-skill string, and the Cross icon needs no token).
                var plus = ui.Box().Key(-1 - s.Id).Size(Size.Du(BadgeDu), Size.Du(BadgeDu))
                               .Fill(Tone.Accent).Round(Radius.M)
                               .At(UiAnchor.BottomRight).Inset(Space.XS, Space.XS).Layered();
                var hitPlus = ui.Interact(plus);
                using (plus)
                    ui.Shape(UiShape.Cross, Tone.Text, 16).At(UiAnchor.Centre);
                if (hitPlus.Clicked) p.OnBuy?.Invoke(s.Id);
            }
        }
    }

    private static string KindToken(DescentSkillKind kind) => kind switch
    {
        DescentSkillKind.Action => "#Descent_Kind_Action",
        DescentSkillKind.Upgrade => "#Descent_Kind_Upgrade",
        DescentSkillKind.UpgradeFamily => "#Descent_Kind_Family",
        DescentSkillKind.UpgradeTriggered => "#Descent_Kind_Triggered",
        DescentSkillKind.Toggle => "#Descent_Kind_Toggle",
        DescentSkillKind.Capstone => "#Descent_Kind_Capstone",
        _ => "#Descent_Kind_Utility",
    };
}

/// <summary>What <see cref="MetalPockets"/> shows: the Engineer's three stacks (D24).</summary>
public readonly record struct MetalPocketsProps(int Scrap, int Reclaimed, int Refined);

/// <summary>The crafting metal pockets: three stacks of metal, each a number over its label.</summary>
public sealed class MetalPockets : UiPanel<MetalPocketsProps>
{
    public override void Describe(ref UiFrame ui, in MetalPocketsProps p)
    {
        using (ui.Row(Space.M, Align.Centre))
        {
            Stack(ref ui, 0, "#Descent_Craft_Scrap", p.Scrap, Tone.TextMuted);
            Stack(ref ui, 1, "#Descent_Craft_Reclaimed", p.Reclaimed, Tone.Warning);
            Stack(ref ui, 2, "#Descent_Craft_Refined", p.Refined, DescentPaints.Capped);
        }
    }

    private static void Stack(ref UiFrame ui, int key, string labelToken, int count, UiPaint ink)
    {
        using (ui.Box().Fill(Tone.Surface).Border(Tone.Line, 1).Round(Radius.M).Pad(Space.S, Space.S).Key(key))
        {
            using (ui.Column(Space.XS, Align.Centre))
            {
                using (ui.Row(Space.XS, Align.Centre))
                {
                    ui.Shape(UiShape.Dot, ink, 12);
                    ui.Number(count, Text.Number);
                }
                ui.Text(labelToken, Text.Caption, Tone.TextMuted);
            }
        }
    }
}

/// <summary>What a <see cref="CoinLabel"/> shows.</summary>
public readonly record struct CoinLabelProps(long Amount, bool Short);

/// <summary>The Australium amount (D12): a gold coin dot, the number, red when the player is short.</summary>
public sealed class CoinLabel : UiPanel<CoinLabelProps>
{
    public override void Describe(ref UiFrame ui, in CoinLabelProps p)
    {
        using (ui.Row(Space.XS, Align.Centre).Key("coin"))
        {
            ui.Shape(UiShape.Dot, DescentPaints.Australium, 12);
            ui.Number((int)p.Amount, Text.Number).Color(p.Short ? DescentPaints.Lowered : (UiPaint)Tone.Text);
        }
    }
}

/// <summary>
/// The small hover popup (docs/plans/descent_ui.md §3): the raised panel a
/// stat, skill or spell name wears when the pointer rests on it. Narrower
/// than <see cref="ItemTooltip"/>, one row taller than wide: a title with a
/// muted subtitle beside it, then copy lines with values pinned right, then
/// the emphasised value line. Content is the host's view-model through
/// <see cref="IDescentHintTip"/> — the part never decides what a row means,
/// and draws nothing while the tip is inactive. Screens open it in an
/// overlay anchored to the hovered row (the Inventory's tooltip pattern).
/// </summary>
public sealed class HintTip : UiPanel
{
    private readonly IDescentHintTip _tip;

    public HintTip(IDescentHintTip tip) => _tip = tip;

    public override void Describe(ref UiFrame ui)
    {
        if (!_tip.Active)
            return;
        // 300, the ItemTooltip's width: the same kind of popup, and the
        // value row (Text.Number) needs the panel to fit its largest
        // figure — "90 Australium" elides at 264. Copy wraps to the inner
        // width below.
        // Tone.Accent, not the Tone.Line hairline: the popup floats over the
        // world backdrop as well as the window, and one amber hairline is
        // what separates its dark panel from a bright wall (the toolkit's
        // own dialogs edge with the house colour).
        using (ui.Box().Fill(Tone.Window).Border(Tone.Accent, 1).Round(Radius.M)
                 .Pad(Space.S, Space.M).Size(Size.Du(300), Size.Auto).Clip())
        {
            // Width(Fill) clamps the column to the panel: an Auto column
            // shrinks to its widest child's natural width, the Fill texts
            // then measure at that natural width, and long copy overflows
            // the clip (and the window, onto the backdrop, at portrait
            // scales) instead of eliding. The Inventory's tooltip rows rely
            // on the same clamp. Centre: a popup is read as one block, not
            // scanned as a table, like Diablo's hint boxes.
            using (ui.Column(Space.XS, Align.Centre).Width(Size.Fill))
            {
                using (ui.Row(Space.S, Align.Centre))
                {
                    // Wrap, not Fill: a Fill title would eat the row and
                    // pin the subtitle to the right edge, splitting the
                    // "Fireball  rank 2 / 3" pair. Capped at 240 the title
                    // wraps (a long skill name) and the pair centres together.
                    if (_tip.TitleToken.Length > 0)
                        ui.Text(_tip.TitleToken, Text.Heading).Wrap(240).Elide().TextAlign(Align.Centre);
                    else
                        ui.Data(_tip.TitleData, Text.Heading).Wrap(240).Elide().TextAlign(Align.Centre);
                    if (_tip.SubtitleData is { Length: > 0 } sub)
                        ui.Data(sub, Text.Caption, Tone.TextMuted);
                }
                // Copy wraps, like the ItemTooltip's unidentified caption:
                // the hint exists to explain, so eliding its line would
                // lose the message. 284 = the 300 panel minus the Space.S
                // side padding. Width(Fill) is still required: a natural-
                // width copy plus a pinned value measures wider than the
                // panel and the clip cuts the value (the lint's clipped
                // rule). Fill + Wrap centres each run within that width.
                // Elide stays as the guard for a word longer than the wrap
                // width. Titles and values are short: they elide.
                for (int i = 0; i < _tip.LineCount; i++)
                {
                    using (ui.Box().Width(Size.Fill))
                    {
                        if (_tip.LineToken(i) is { Length: > 0 } lt)
                            ui.Text(lt, Text.Body).Wrap(284).Elide().Width(Size.Fill).TextAlign(Align.Centre);
                        else
                            ui.Data(_tip.LineData(i), Text.Body).Wrap(284).Elide().Width(Size.Fill).TextAlign(Align.Centre);
                    }
                    // The line's pinned value is its own centred row, not a
                    // sibling in the copy's row: wrapped copy at full
                    // measure plus a natural-width value measured wider
                    // than the panel and the clip cut the value (the lint's
                    // clipped rule), and the figure reads better big and
                    // centred under its sentence than pinned at the edge.
                    // Green better, red worse: the house rule every change reads by.
                    if (_tip.LineGood(i) is { Length: > 0 } v)
                        ui.Data(v, Text.Number).Width(Size.Fill).TextAlign(Align.Centre)
                          .Color(_tip.LineGoodNegative(i) ? DescentPaints.Lowered : (UiPaint)Tone.Positive);
                }
                bool valueLine = _tip.ValueToken(0) is { Length: > 0 } || _tip.ValueData(0) is { Length: > 0 };
                if (valueLine)
                {
                    if (_tip.LineCount > 0)
                        ui.Divider();
                    if (_tip.ValueToken(0) is { Length: > 0 } vt)
                        ui.Text(vt, Text.Number).Color(_tip.ValueGood(0) ? Tone.Positive : (UiPaint)Tone.Text)
                          .Width(Size.Fill).TextAlign(Align.Centre).Elide();
                    else
                        ui.Data(_tip.ValueData(0), Text.Number).Color(_tip.ValueGood(0) ? Tone.Positive : (UiPaint)Tone.Text)
                          .Width(Size.Fill).TextAlign(Align.Centre).Elide();
                }
            }
        }
    }
}

/// <summary>A town window's status line: the server's word on the hero's last verb (UI4).</summary>
public readonly record struct TownStatusProps(string Token, string Data, bool Error);

/// <summary>
/// The status line a town window draws above its footer (plan_descent_logic UI4): a dot in the
/// accent for what was done, in the warning tone for a refusal (a tone every town window
/// already wears, so the line adds none to a screen's budget), the server's copy, and its data (an item's
/// name, a price, an unworded code) muted after it. Drawn inside the window because a HUD notice
/// hides under an open one. An empty token draws nothing and takes no room.
/// </summary>
public sealed class TownStatusLine : UiPanel<TownStatusProps>
{
    public override void Describe(ref UiFrame ui, in TownStatusProps p)
    {
        if (p.Token.Length == 0)
            return;
        using (ui.Box().Size(Size.Fill, Size.Auto).Fill(Tone.SurfaceRaised).Round(Radius.M).Pad(Space.S, Space.M).Key("status"))
        using (ui.Row(Space.S, Align.Centre).Width(Size.Fill))
        {
            ui.Shape(UiShape.Dot, p.Error ? Tone.Warning : Tone.Accent, 12);
            ui.Text(p.Token, Text.Body, Tone.Text);
            if (p.Data.Length > 0)
                ui.Data(p.Data, Text.Body, Tone.TextMuted).Width(Size.Fill).Elide();
        }
    }
}
