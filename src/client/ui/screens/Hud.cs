using SourceSharp.Client.Ui;
using SourceSharp.Client.Ui.Toolkit;

namespace SourceSharp.Client.Ui.Screens;

/// <summary>
/// The HUD (plan_client_ui §7: today's elements re-done on the toolkit), as
/// one sub-panel per element (§5.7a), each in its own full-screen layer:
/// vitals (health and suit meters) bottom left, ammo bottom right, crosshair,
/// damage vignette, a map's text, key hints, the weapon selection (top
/// centre) and the build stamp.
/// Slots: <c>hud.top-left</c>, <c>hud.top-right</c>, <c>hud.bottom-left</c>
/// (above the vitals), <c>hud.bottom-right</c> (above the ammo). A mod HUD that
/// takes <c>hud.vitals</c> or <c>hud.ammo</c> (<see cref="UiScreen.Takes"/>)
/// replaces that element, and its slot with it; so for <c>hud.kills</c>,
/// <c>hud.damage</c> and <c>hud.crosshair</c>, the kill feed, the damage
/// vignette and the crosshair.
/// </summary>
public sealed class Hud : UiScreen
{
    private readonly IPlayerLife _life;
    private readonly VitalsPanel _vitals;
    private readonly AmmoPanel _ammo;
    private readonly CrosshairPanel _crosshair;
    private readonly DamagePanel _damage;
    private readonly MapTextPanel _mapText;
    private readonly HintsPanel _hints;
    private readonly BuildStampPanel _build;
    private readonly KillFeedPanel _kills;
    private readonly VoicePanel _voice;
    private readonly WeaponSelectionPanel _selection;
    private readonly WeaponPlusPanel _plus;
    private readonly WeaponCarouselPanel _carousel;
    private readonly PickupHistoryPanel _history;
    private readonly DamageDealtPanel _dealt;
    private readonly MinimapPanel _minimap;
    private readonly WorldMarkerPanel _markers;

    /// <summary>The HUD reads only whether there is a player; each element reads its own sources.</summary>
    public Hud(IPlayerLife life, VitalsPanel vitals, AmmoPanel ammo, CrosshairPanel crosshair, DamagePanel damage,
               MapTextPanel mapText, HintsPanel hints, BuildStampPanel build, KillFeedPanel kills, VoicePanel voice,
               WeaponSelectionPanel selection, WeaponPlusPanel plus, WeaponCarouselPanel carousel, PickupHistoryPanel history,
               DamageDealtPanel dealt, MinimapPanel minimap, WorldMarkerPanel markers)
    {
        _dealt = dealt;
        _minimap = minimap;
        _markers = markers;
        _selection = selection;
        _plus = plus;
        _carousel = carousel;
        _history = history;
        _voice = voice;
        _kills = kills;
        _life = life;
        _vitals = vitals;
        _ammo = ammo;
        _crosshair = crosshair;
        _damage = damage;
        _mapText = mapText;
        _hints = hints;
        _build = build;
    }

    public override string Name => "hud";

    public override UiLayerKind Layer => UiLayerKind.Hud;

    public override void Describe(ref UiFrame ui)
    {
        // The stamp first and always: "which build is this" is asked as often
        // in the menu as in play (today's HUD keeps it the same way).
        ui.Sub("build", _build);

        // The kill feed too: stock's shows while dead and between rounds.
        if (!ui.Taken("hud.kills"))
            ui.Sub("kills", _kills);
        ui.Sub("voice", _voice);

        // A map's text and the server's HUD messages too: stock's CHudMessage has no
        // hidden bits, so it shows while dead (a death screen's line) and in the menu
        // only when a message is up, which the source answers.
        ui.Sub("maptext", _mapText);

        // No local player (the menu, between levels): nothing else, rather than
        // a zeroed HUD flashing on every level change.
        if (!_life.Alive)
            return;

        if (!ui.Taken("hud.damage"))
            ui.Sub("damage", _damage);
        if (!ui.Taken("hud.crosshair"))
            ui.Sub("crosshair", _crosshair, 5f);
        if (!ui.Taken("hud.dealt"))
            ui.Sub("dealt", _dealt);
        if (!ui.Taken("hud.minimap"))
            ui.Sub("minimap", _minimap);
        if (!ui.Taken("hud.markers"))
            ui.Sub("markers", _markers);

        // The bottom line: vitals left, hints centre, ammo right. On a narrow
        // screen (ui.Narrow) the panels are compact and the hints move above the
        // line, centred, so the line keeps to the corners.
        using (ui.Box().Size(Size.Fill, Size.Fill).Layered())
        {
            if (!ui.Narrow)
            {
                // Huge from the bottom: the build stamp is under the line's middle (the hints).
                using (ui.Row(Space.L, Align.End).At(UiAnchor.Bottom).Inset(Space.None, Space.Huge).Width(Size.Fill).Pad(Space.XXL, Space.None))
                {
                    if (!ui.Taken("hud.vitals"))
                        ui.Sub("vitals", _vitals);
                    ui.Flex();
                    ui.Sub("hints", _hints);
                    ui.Flex();
                    if (!ui.Taken("hud.ammo"))
                        ui.Sub("ammo", _ammo);
                }
            }
            else
            {
                // Huge, not XXL, from the bottom: the line spans the screen here,
                // so the build stamp under it needs the room to stay clear.
                using (ui.Column(Space.L, Align.Centre).At(UiAnchor.Bottom).Inset(Space.None, Space.Huge).Width(Size.Fill).Pad(Space.XL, Space.None))
                {
                    ui.Sub("hints", _hints);
                    using (ui.Row(Space.M, Align.End).Width(Size.Fill))
                    {
                        if (!ui.Taken("hud.vitals"))
                            ui.Sub("vitals", _vitals);
                        ui.Flex();
                        if (!ui.Taken("hud.ammo"))
                            ui.Sub("ammo", _ammo);
                    }
                }
            }
        }

        if (!ui.Taken("hud.weaponselection"))
            ui.Sub("weaponselection", _selection);
        ui.Sub("weaponplus", _plus);
        ui.Sub("weaponcarousel", _carousel);
        ui.Sub("history", _history);

        // The top corners' slots; the bottom ones sit above the vitals and the ammo, in their panels.
        using (ui.Box().Size(Size.Fill, Size.Fill).Layered())
        {
            ui.Slot("hud.top-left", Space.S).At(UiAnchor.TopLeft).Inset(Space.XXL);
            ui.Slot("hud.top-right", Space.S).At(UiAnchor.TopRight).Inset(Space.XXL);
        }
    }
}

/// <summary>
/// Health and suit, bottom left: two <see cref="HudMeter"/>s side by side, the
/// <see cref="AuxPowerPanel"/> above them while it shows, and under team play
/// the <see cref="TeamLinePanel"/> in its place while it does not.
/// </summary>
public sealed class VitalsPanel : UiPanel
{
    private readonly IPlayerHealth _healthSource;
    private readonly IPlayerArmour _armourSource;
    private readonly AuxPowerPanel _aux;
    private readonly TeamLinePanel _team;

    public VitalsPanel(IPlayerHealth health, IPlayerArmour armour, AuxPowerPanel aux, TeamLinePanel team)
    {
        _healthSource = health;
        _armourSource = armour;
        _aux = aux;
        _team = team;
    }

    private readonly HudMeter _health = new();
    private readonly HudMeter _suit = new();

    /// <summary>The meters' height, for what is placed above them; compact on a narrow screen.</summary>
    public const float HeightDu = 84, CompactHeightDu = 64;

    /// <summary>The whole stack at its tallest, the aux power with both its devices named, for what must clear it.</summary>
    public const float TallestDu = 224;

    public override void Describe(ref UiFrame ui)
    {
        var h = _healthSource;
        var a = _armourSource;
        using (ui.Column(Space.L, Align.Start))
        {
            ui.Slot("hud.bottom-left", Space.S);
            ui.Sub("aux", _aux);
            ui.Sub("team", _team);
            using (ui.Row(Space.M, Align.End))
            {
                ui.Sub("health", _health, new HudMeterProps("#SS_UI_Health", UiShape.Cross, h.Health, h.MaxHealth, h.MaxHealth / 4, Tone.Accent));
                if (a.Armour > 0)
                    ui.Sub("suit", _suit, new HudMeterProps("#SS_UI_Suit", UiShape.Shield, a.Armour, a.MaxArmour, 0, Tone.Accent));
            }
        }
    }
}

/// <summary>
/// The suit's AUX POWER (stock hud_suitpower.cpp), above the vitals: a bar of
/// ten chunks, the ones the power has left lit and the rest dim, in the danger
/// tone at a quarter or less, and a line for each device that draws on it as
/// stock lists them (OXYGEN under water, FLASHLIGHT; stock's SPRINT line asks
/// IsSprinting, which nothing sets, so it never shows). It fades in when the
/// power drops below full and out when it is full again
/// (SuitAuxPowerNotMax / SuitAuxPowerMax).
/// </summary>
public sealed class AuxPowerPanel : UiPanel
{
    private readonly IPlayerSuitPower _suit;

    public AuxPowerPanel(IPlayerSuitPower suit)
    {
        _suit = suit;
    }

    /// <summary>BarWidth / (BarChunkWidth + BarChunkGap): 92 / 9.</summary>
    public const int Chunks = 10;

    /// <summary>A chunk and the bar, at 1080 lines (stock's 6 and 4 at 480, on the 4 du grid).</summary>
    public const float ChunkDu = 12, BarDu = 8;

    /// <summary>AuxPowerDisabledAlpha against the colour's own: 70 of 220.</summary>
    public const float DimOpacity = 70f / 220f;

    /// <summary>bits_SUIT_DEVICE_FLASHLIGHT and bits_SUIT_DEVICE_BREATHER.</summary>
    public const int Flashlight = 0x2, Breather = 0x4;

    /// <summary>The chunks lit at <paramref name="power"/>: stock's rounding.</summary>
    public static int Lit(float power) => (int)(Chunks * (power / 100f) + 0.5f);

    public override void Describe(ref UiFrame ui)
    {
        float power = _suit.SuitPower;
        float shown = ui.Animate("fade", power < 100f ? 1f : 0f, Motion.Standard);
        if (shown <= 0.001f)
            return;

        int lit = Lit(power);
        var tone = lit <= Chunks / 4 ? Tone.Danger : Tone.Accent;
        UiPaint on = tone;
        UiPaint dim = ((UiPaint)tone).WithOpacity(DimOpacity);
        int devices = _suit.SuitDevices;

        using (ui.Panel(gap: Space.XS).Pad(Space.M, Space.S).Opacity(shown))
        {
            ui.Label("#SS_UI_AuxPower", tone);
            using (ui.Row(Space.XS, Align.Centre))
            {
                for (int i = 0; i < Chunks; i++)
                    ui.Rect(i < lit ? on : dim, Size.Du(ChunkDu), Size.Du(BarDu));
            }
            if ((devices & Breather) != 0)
                ui.Label("#SS_UI_Oxygen", tone);
            if ((devices & Flashlight) != 0)
                ui.Label("#SS_UI_Flashlight", tone);
        }
    }
}

/// <summary>
/// The local player's team under team play (stock HL2MP's CTeamPlayHud,
/// hl2mp_hud_team.cpp): "TEAM" and the team's name in its colour, above the
/// vitals. Stock shows it only under team play and while alive, and fades it
/// out while the suit's aux power is below full, whose bar takes its place
/// (FadeOutTeamLine / FadeInTeamLine). Under deathmatch it draws nothing.
/// </summary>
public sealed class TeamLinePanel : UiPanel
{
    private readonly IPlayerTeam _team;
    private readonly IPlayerSuitPower _suit;

    public TeamLinePanel(IPlayerTeam team, IPlayerSuitPower suit)
    {
        _team = team;
        _suit = suit;
    }

    /// <summary>Whether the line is wanted now: team play, on a playing team, the aux power full.</summary>
    public static bool Wanted(bool teamplay, int team, float suitPower) => teamplay && team >= 2 && suitPower >= 100f;

    public override void Describe(ref UiFrame ui)
    {
        int team = _team.Team;
        float shown = ui.Animate("fade", Wanted(_team.Teamplay, team, _suit.SuitPower) ? 1f : 0f, Motion.Standard);
        if (shown <= 0.001f || team < 2)
            return;

        // One line, as stock's "Team %s1".
        using (ui.Panel(gap: Space.XS).Pad(Space.M, Space.S).Opacity(shown).Name("team line"))
        using (ui.Row(Space.S, Align.Centre))
        {
            ui.Label("#SS_UI_Team");
            ui.Data(_team.TeamName, Text.Body, UiTeams.ToneOf(team, Tone.Text));
        }
    }
}

/// <summary>
/// The weapon in hand, bottom right, built like a <see cref="HudMeter"/> so the
/// two sit level: the clip big with the reserve after it, the weapon's name as
/// the label, and, when the weapon has one, the secondary ammunition beside the
/// primary block as (current, max): one pip per round up to five, "2 / 3" past
/// that, the danger tone at none. A weapon with no secondary draws nothing
/// there and reserves no room. A weapon with no ammunition (the crowbar) shows
/// its name only; an empty clip turns to the danger tone.
/// </summary>
public sealed class AmmoPanel : UiPanel
{
    private readonly IPlayerWeapon _weapon;
    private readonly IPlayerAmmo _ammo;

    public AmmoPanel(IPlayerWeapon weapon, IPlayerAmmo ammo)
    {
        _weapon = weapon;
        _ammo = ammo;
    }

    /// <summary>Up to this many, the secondary is drawn as pips; more, as numbers.</summary>
    public const int MaxPips = 5;

    public override void Describe(ref UiFrame ui)
    {
        if (!_weapon.HasWeapon)
            return;
        var p = _ammo;

        bool hasAmmo = p.Clip >= 0 || p.Reserve >= 0;
        var tone = p.Clip == 0 ? Tone.Danger : Tone.Accent;

        using (ui.Column(Space.L, Align.End))
        {
            ui.Slot("hud.bottom-right", Space.S);
            bool compact = ui.Narrow;   // as the HudMeters beside it
            // A weapon with nothing to count (the crowbar) has a panel its
            // name's size; the ammo panel's width would push the name to its far side.
            bool counts = hasAmmo || p.Secondary >= 0;
            using (ui.Panel(gap: Space.XS).MinWidth(counts ? (compact ? 176 : 232) : 0)
                     .Pad(compact ? Space.M : Space.L, compact ? Space.S : Space.M))
            {
                using (ui.Row(compact ? Space.S : Space.M, Align.Centre).Width(Size.Fill))
                {
                    if (hasAmmo)
                    {
                        ui.Icon(UiShape.Bullet, tone, compact ? 16 : 24);
                        ui.Number(p.Clip >= 0 ? p.Clip : p.Reserve, compact ? Text.Title : Text.Number, tone);
                        if (p.Clip >= 0)
                            ui.Text($"/ {p.Reserve}", Text.Body, Tone.TextMuted);
                    }
                    if (p.Secondary >= 0)
                        Secondary(ref ui, p.Secondary, p.SecondaryMax);
                    if (counts)
                        ui.Flex();
                    ui.Text(_weapon.WeaponName, Text.Label, Tone.TextMuted);
                }

                // Where a meter has its bar: kept, so the panel sits level with the vitals.
                ui.Spacer(Size.Du(1), Size.Du(4));
            }
        }
    }

    /// <summary>The secondary block: a divider, then pips (or "n / max") over an ALT label.</summary>
    private static void Secondary(ref UiFrame ui, int current, int max)
    {
        var tone = current == 0 ? Tone.Danger : Tone.Accent;
        ui.Rect(Tone.Line, Size.Du(1), Size.Du(ui.Narrow ? 32 : 40)).Name("secondary divider");
        using (ui.Column(Space.XS, Align.Start).Name("secondary"))
        {
            if (max > 0 && max <= MaxPips)
            {
                using (ui.Row(Space.XS).Height(Size.Du(16)))
                {
                    for (int i = 0; i < max; i++)
                    {
                        bool full = i < current;
                        ui.Rect(full ? (UiPaint)tone : Tone.SurfaceRaised, Size.Du(12), Size.Fill).Round(Radius.S)
                          .Border(full ? Tone.None : tone, 1).Key(i).Name(full ? "pip full" : "pip empty");
                    }
                }
            }
            else if (max > 0)
            {
                ui.Text($"{current} / {max}", Text.Label, tone).Name("secondary count");
            }
            else
            {
                ui.Number(current, Text.Label, tone).Name("secondary count");
            }
            ui.Text("#SS_UI_Alt", Text.Label, current == 0 ? Tone.Danger : Tone.TextMuted);
        }
    }
}

/// <summary>The crosshair: four ticks around a gap (props: the gap in du), outlined to read over a bright wall.</summary>
public sealed class CrosshairPanel : UiPanel<float>
{
    public override void Describe(ref UiFrame ui, in float gapDu)
        => ui.Shape(UiShape.Crosshair, ((UiPaint)Tone.Text).WithOpacity(0.85f), 32, gapDu).At(UiAnchor.Centre);
}

/// <summary>
/// The damage vignette: the danger tone glowing in from the edge the damage
/// came from (and its neighbours for a hit from a diagonal), fading over a
/// second; every edge evenly when the game does not say where from.
/// </summary>
public sealed class DamagePanel : UiPanel
{
    private readonly IPlayerDamage _damage;

    public DamagePanel(IPlayerDamage damage) => _damage = damage;

    public const double FadeSeconds = 1.0;

    public override void Describe(ref UiFrame ui)
    {
        var p = _damage;
        double since = ui.Now - p.LastDamageAt;
        if (double.IsInfinity(since) || since < 0 || since >= FadeSeconds)
            return;

        float fresh = (float)(1 - since / FadeSeconds);
        float yaw = p.LastDamageYaw;
        // Per edge: full on the side it came from, falling to nothing 90 degrees
        // away, so the opposite edge stays clear and the glow points. (It was a
        // 0.35 floor on every edge, which read as no direction: UiDamageTests.)
        float left = Edge(yaw, -90), right = Edge(yaw, 90), front = Edge(yaw, 0), back = Edge(yaw, 180);

        using (ui.Box().Size(Size.Fill, Size.Fill).Layered().Opacity(fresh))
        {
            if (front > 0f) ui.Rect(((UiPaint)Tone.Danger).WithOpacity(0.55f * front), Size.Fill, Size.Du(140)).At(UiAnchor.Top).Fade(UiFade.Vertical).Layered();
            if (back > 0f) ui.Rect(((UiPaint)Tone.Danger).WithOpacity(0.55f * back), Size.Fill, Size.Du(140)).At(UiAnchor.Bottom).Fade(UiFade.Vertical, 1f, 0f).Layered();
            if (left > 0f) ui.Rect(((UiPaint)Tone.Danger).WithOpacity(0.55f * left), Size.Du(180), Size.Fill).At(UiAnchor.Left).Fade(UiFade.Horizontal).Layered();
            if (right > 0f) ui.Rect(((UiPaint)Tone.Danger).WithOpacity(0.55f * right), Size.Du(180), Size.Fill).At(UiAnchor.Right).Fade(UiFade.Horizontal, 1f, 0f).Layered();
        }
    }

    private static float Edge(float yaw, float at)
    {
        if (float.IsNaN(yaw))
            return 0.6f;
        float d = MathF.Abs(((yaw - at) % 360 + 540) % 360 - 180);
        return MathF.Max(0f, 1f - d / 90f);
    }
}

/// <summary>A map's text (game_text, env_message) where the map placed it, each line on a pill so it reads over anything.</summary>
public sealed class MapTextPanel : UiPanel
{
    private readonly IMapTextSource _text;

    public MapTextPanel(IMapTextSource text) => _text = text;

    public override void Describe(ref UiFrame ui)
    {
        var t = _text;
        for (int i = 0; i < t.MessageCount; i++)
        {
            var m = t.Message(i);
            using (ui.Box().Size(Size.Fill, Size.Fill).Pad(Space.Huge).Layered())
            using (ui.Panel(Space.M, Space.None, Elevation.Flat).PlaceFraction(m.X, m.Y).Opacity(m.Alpha).Key(i).MaxWidth(900))
                ui.Data(m.Text, Text.Body).Color(UiPaint.FromGame(m.Color)).Wrap(860);
        }
    }
}

/// <summary>Key hints (env_hudhint) bottom centre, above the vitals' line, each with its key as a keycap.</summary>
public sealed class HintsPanel : UiPanel
{
    private readonly IKeyHintSource _hints;

    public HintsPanel(IKeyHintSource hints) => _hints = hints;

    public override void Describe(ref UiFrame ui)
    {
        var t = _hints;
        if (t.HintCount == 0)
            return;
        using (ui.Panel(Space.M, Space.S).Pad(ui.Narrow ? Space.M : Space.L, ui.Narrow ? Space.S : Space.L))   // tighter when narrow
            for (int i = 0; i < t.HintCount; i++)
                ui.KeyHintData(t.HintKey(i), t.Hint(i)).Key(i);
    }
}

/// <summary>
/// How much the local player's hits did: a number beside the crosshair, rising and
/// fading as it goes.
/// </summary>
public sealed class DamageDealtPanel(IDamageDealtSource dealt) : UiPanel
{
    /// <summary>Where a fresh number stands, as a fraction of the screen: off the crosshair to its right.</summary>
    public const float FreshX = 0.54f, FreshY = 0.46f;

    /// <summary>How far it rises over its life, as a fraction of the screen.</summary>
    public const float Rise = 0.18f;

    public override void Describe(ref UiFrame ui)
    {
        int n = dealt.NumberCount;
        if (n == 0)
            return;

        using (ui.Box().Size(Size.Fill, Size.Fill).Layered())
            for (int i = 0; i < n; i++)
            {
                DamageNumber d = dealt.Number(i);
                using (ui.Box().PlaceFraction(FreshX, FreshY - Rise * d.Age).Opacity(1f - d.Age).Key(i).Layered()
                         .Fill(Tone.Surface).Round(Radius.M).Pad(Space.S, Space.XS))
                    ui.Text($"{d.Amount}", ui.Narrow ? Text.Title : Text.Number, Tone.Text);
            }
    }
}

/// <summary>
/// The places a server is pointing this player at, drawn over the world and through its walls: a
/// small dot on the place and its name and distance on a pill. A place off the screen, or behind
/// the player, stays at the screen's edge so it can be turned towards. Fades over its last third.
/// </summary>
public sealed class WorldMarkerPanel(IWorldMarkerSource markers) : UiPanel
{
    private const float DotDu = 10f;

    /// <summary>The name and distance sit this far below the dot, as a share of the screen.</summary>
    private const float LabelDrop = 0.028f;

    public override void Describe(ref UiFrame ui)
    {
        int n = markers.MarkerCount;
        if (n == 0)
            return;

        using (ui.Box("world-markers").Size(Size.Fill, Size.Fill).Layered())
            for (int i = 0; i < n; i++)
            {
                WorldMarker m = markers.Marker(i);
                float fade = Math.Clamp((1f - m.Age) * 3f, 0f, 1f);
                ui.Shape(UiShape.Dot, ((UiPaint)Tone.Accent).WithOpacity(fade), DotDu).PlaceFraction(m.X, m.Y).Key(1000 + i).Layered();
                using (ui.Row(Space.S, Align.Centre).PlaceFraction(m.X, m.Y + LabelDrop).Opacity(fade).Key(2000 + i).Layered()
                         .Fill(Tone.Surface).Round(Radius.M).Pad(Space.S, Space.XS))
                {
                    ui.Data(m.Label, Text.Caption, Tone.Text);
                    ui.Text($"{m.Metres} m", Text.Caption, Tone.Accent);
                }
            }
    }
}

/// <summary>
/// The map from above, top left: its outline, the local player with the way they face, and
/// a dot for each other player on their screen. Nobody out of sight shows.
/// </summary>
public sealed class MinimapPanel(IMinimapSource map, IMinimapPingSource pings) : UiPanel
{
    /// <summary>The square's side.</summary>
    public const float WideDu = 240f, NarrowDu = 160f;

    private const float LineDu = 2f, DotDu = 10f, SelfDu = 8f, FacingDu = 36f, FacingSpan = 1.4f;

    /// <summary>A ping: a solid dot, and a ring opening out from it twice in its life, large enough to catch the eye on a small map.</summary>
    private const float PingDu = 12f, PingRingDu = 44f, PingPulses = 5f;

    public override void Describe(ref UiFrame ui)
    {
        float[] outline = map.Outline;
        if (outline.Length == 0)
            return;

        float size = ui.Narrow ? NarrowDu : WideDu;

        using (ui.Box("minimap").At(UiAnchor.TopLeft).Inset(Space.S).Fill(Tone.Surface).Round(Radius.M).Pad(Space.S))
        using (ui.Box().Size(Size.Du(size), Size.Du(size)))
        {
            ui.Lines(outline, Tone.TextMuted, size, LineDu).At(UiAnchor.TopLeft).Layered();

            int pingCount = pings.PingCount;
            for (int i = 0; i < pingCount; i++)
                Ping(ref ui, pings.Ping(i), size, i);

            MinimapDot self = map.Self;
            ui.Sector(((UiPaint)Tone.Accent).WithOpacity(0.35f), FacingDu, map.SelfFacing - FacingSpan / 2f, FacingSpan, 0f)
              .At(UiAnchor.TopLeft).Inset(At(self.U, size, FacingDu), At(self.V, size, FacingDu)).Layered();
            ui.Shape(UiShape.Dot, Tone.Accent, SelfDu)
              .At(UiAnchor.TopLeft).Inset(At(self.U, size, SelfDu), At(self.V, size, SelfDu)).Layered();

            int n = map.DotCount;
            for (int i = 0; i < n; i++)
            {
                MinimapDot dot = map.Dot(i);
                ui.Shape(UiShape.Dot, Tone.Danger, DotDu).Key(i)
                  .At(UiAnchor.TopLeft).Inset(At(dot.U, size, DotDu), At(dot.V, size, DotDu)).Layered();
            }
        }
    }

    /// <summary>An exact place is a dot in a ring that keeps opening; a rough area a large soft circle. Each fades over its last third.</summary>
    private static void Ping(ref UiFrame ui, in MinimapPing ping, float size, int key)
    {
        float fade = Math.Clamp((1f - ping.Age) * 3f, 0f, 1f);
        if (ping.Radius > 0f)
        {
            float across = ping.Radius * 2f * size;
            ui.Sector(((UiPaint)Tone.Accent).WithOpacity(0.28f * fade), across, 0f, 2f * MathF.PI, 0f).Key(1000 + key)
              .At(UiAnchor.TopLeft).Inset(At(ping.U, size, across), At(ping.V, size, across)).Layered();
            return;
        }

        float pulse = ping.Age * PingPulses % 1f;
        float ring = PingDu + (PingRingDu - PingDu) * pulse;
        ui.Shape(UiShape.Dot, ((UiPaint)Tone.Accent).WithOpacity(0.45f * (1f - pulse) * fade), ring).Key(1000 + key)
          .At(UiAnchor.TopLeft).Inset(At(ping.U, size, ring), At(ping.V, size, ring)).Layered();
        ui.Shape(UiShape.Dot, ((UiPaint)Tone.Accent).WithOpacity(fade), PingDu).Key(2000 + key)
          .At(UiAnchor.TopLeft).Inset(At(ping.U, size, PingDu), At(ping.V, size, PingDu)).Layered();
    }

    /// <summary>Where a mark's edge goes so its middle falls at <paramref name="fraction"/> of the square, kept on it.</summary>
    private static UiLength At(float fraction, float size, float mark)
        => new(Math.Clamp(fraction, 0f, 1f) * size - mark / 2f, false);
}

/// <summary>Which build this is, on a small pill at the bottom; the debug line (when and where) at the top right.</summary>
public sealed class BuildStampPanel : UiPanel
{
    private readonly IBuildStampSource _stamp;

    public BuildStampPanel(IBuildStampSource stamp) => _stamp = stamp;

    public override void Describe(ref UiFrame ui)
    {
        var s = _stamp;
        if (!s.Visible)
            return;
        using (ui.Box("build-stamp").At(UiAnchor.Bottom).Inset(Space.None, Space.XS).Fill(Tone.Surface).Round(Radius.M).Pad(Space.S, Space.XS))
            ui.Data(s.Line, Text.Caption, s.Stale ? Tone.Accent : Tone.TextMuted);
        if (s.DebugLine.Length > 0)
            using (ui.Box().At(UiAnchor.TopRight).Inset(Space.S).Fill(Tone.Surface).Round(Radius.M).Pad(Space.S, Space.XS))
                ui.Data(s.DebugLine, Text.Caption, Tone.TextMuted);
    }
}
