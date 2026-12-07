//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using System.Collections.Immutable;
using SourceSharp.Abi;
using SourceSharp.Ai.TF2.Senses;
using TF2.Server.Projectiles;
using TF2.Shared;
using TF2.Shared.Movement;

namespace SourceSharp.Ai.TF2.Trees;

/// <summary>
/// The Demoman's own (plan_bots_teams_tf2 C.3, C.3.1, P7): its play (<see cref="TFDecider.ClassPlay"/>'s members it
/// overrides), its ability rows, its archetypes and whether the composition may field it. The Demoman lane's file:
/// another class's lane never edits it, and it never edits another's. The numbers are the P7 Demoman research's
/// (.scratch/p7-research/demoman.md §4.3), each naming its source: stock TFBot's where it has one.
/// </summary>
public static class TFDemomanClass
{
    /// <summary>
    /// Whether the composition fields the Demoman (C.4): yes. Round 2 wave 3's measure (tools/ai-tf-class at 65fd3cc42f, 8 pinned
    /// Hybrids against 8 pinned Soldiers, 300 s, six runs a map): first on the objective, median cp_granary 33.0 s against 38.0,
    /// ctf_2fort 72.5 s against 68.5 (inside the control's own 49 to 137 s, with granary clearly better: the 2026-11-22 rule).
    /// </summary>
    public const bool Ready = true;

    /// <summary>The Demoman's ability rows' names: the second trigger's two jobs, a launcher's detonation and a shield's charge; and the sticky jump's program.</summary>
    public const string Detonate = "demo_detonate", Charge = "demo_charge", StickyJump = "demo_sticky_jump";

    /// <summary>The Demoman's health, stock's 175 (tf_playerclass), read when the class table answers nothing.</summary>
    public const int MaxHealth = 175;

    /// <summary>How far under his full health a sticky jump is still paid plainly (the class plan, demoman.md:357).</summary>
    public const float JumpHealthMargin = 25f;

    /// <summary>
    /// His sticky jump's health bar (the class plan, demoman.md:357-358, the coordinator's ruling of 2026-12-05): over max − 25
    /// he jumps whatever the sticky costs (<see cref="Jump.JumpHealthRule.Above"/>); at or under it only when a heal place in
    /// reach of the landing brings him back to it (<see cref="Jump.JumpHealthRule.ByHealth"/> with this floor). Stricter than
    /// the plan's floor of 80, as one stock sticky costs 45 to 114 (wiki: "only jump at full health or overheal").
    /// </summary>
    public const float JumpHealthFloor = MaxHealth - JumpHealthMargin;

    /// <summary>
    /// How long from the sticky jump's one-shot the approach keeps the hands off before his feet say whether he flew: the
    /// rocket's (<see cref="TFDecider.RocketJumpBusySeconds"/>) and the sticky's wait on the ground from its trigger to the
    /// jump (<see cref="Jump.JumpSearchSettings.ForSticky"/>: 62 commands, 0.93 s), rounded up.
    /// </summary>
    public const float StickyJumpBusySeconds = 2.3f;

    /// <summary>
    /// The Demoman's ability rows, appended in its own block of the one table (<see cref="TFClassSpecs.BlockOf"/>): a row
    /// added here moves no other row, so recordings keep their meaning. Add at the end only. Both are the second
    /// trigger tapped (TFClassSpecialSkill: the launcher's detonation from any weapon, or with no launcher the shield's
    /// charge); two rows, so the harness counts each. The third is the sticky jump's program (round 2's S3, the binding's
    /// sticky <see cref="Jump.RocketJumpProgram"/>), which flies a sticky link's plan as the rocket's flies a rocket's.
    /// </summary>
    public static ImmutableArray<AbilityRow> Abilities() => [
        new AbilityRow(Detonate, AbilityRun.Buttons, Buttons: (int)InputButtons.Attack2, HoldTicks: 2),
        new AbilityRow(Charge, AbilityRun.Buttons, Buttons: (int)InputButtons.Attack2, HoldTicks: 2),
        new AbilityRow(StickyJump, AbilityRun.Program, HoldTicks: Knowledge.TFAbilities.RocketJumpCommands),
    ];

    /// <summary>The archetypes' names (research §2).</summary>
    public const string Hybrid = "Hybrid", Trapper = "Trapper", Demoknight = "Demoknight", HybridKnight = "HybridKnight", Loch = "Loch", Combo = "Combo",
                        TideKnight = "TideKnight";

    /// <summary>
    /// The Demoman's archetypes (C.3.1), drawn by the bot's seed and weight (research §4.2's table, its symmetric column
    /// over the rows shipped, renormalised). The stock Hybrid (Grenade Launcher 19, Stickybomb Launcher 20, Bottle 1, each
    /// standing for its reskins); the Trapper (the Scottish Resistance 130 for the stickies: fourteen out, detonated in view;
    /// the stock pipes and bottle), who defends whatever role is dealt; the Demoknight (Ali Baba's Wee Booties 405 or the
    /// Bootlegger 608, the Chargin' Targe 131, the Splendid Screen 406 or the Festive Targe 1144, the Eyelander 132 or its
    /// three same-attribute reskins, then the Claidheamh Mor 327 and the Persian Persuader 404): no launcher, the charge;
    /// the hybrid knight (the pipes 19 or the Iron Bomber 1151, the Targe, the Eyelander): pipes at range, then the charge;
    /// the Loch-n-Load 308 (its pipes shatter on the world: direct hits only, nearer, and the sentry buster's pipes); the
    /// combo (the Iron Bomber 1151, whose pipes do not roll; the Quickiebomb 1150, first, so the draw fields it, else the stock
    /// stickies): the stickies in the fight, detonated in the air, by the team; the Tide Turner knight (round 2 §5: the
    /// Booties, the Tide Turner 1099, a sword): a knight who steers his charge and never crits, at a low weight until its A/B.
    /// The hybrid knight takes the Iron Bomber 1151 first, as the guide plays it. The weights are research §4.2's symmetric column (the Loch's, 0 there,
    /// its attack column's) over the rows shipped. The combo's sticky jump waits on the jump simulator's sticky kind.
    /// </summary>
    public static TFArchetypeTable Archetypes() => new(TFClass.Demoman,
    [
        new TFArchetype(Hybrid, 0.35f, [Slot(TFLoadoutSlot.Primary, 19), Slot(TFLoadoutSlot.Secondary, 20), Slot(TFLoadoutSlot.Melee, 1)]),
        new TFArchetype(Trapper, 0.10f, [Slot(TFLoadoutSlot.Primary, 19), Slot(TFLoadoutSlot.Secondary, 130), Slot(TFLoadoutSlot.Melee, 1)]),
        new TFArchetype(Demoknight, 0.20f, [Slot(TFLoadoutSlot.Primary, 405, 608), Slot(TFLoadoutSlot.Secondary, 131, 406, 1144),
                                            Slot(TFLoadoutSlot.Melee, 132, 266, 482, 1082, 327, 404)]),
        new TFArchetype(HybridKnight, 0.05f, [Slot(TFLoadoutSlot.Primary, 1151, 19), Slot(TFLoadoutSlot.Secondary, 131), Slot(TFLoadoutSlot.Melee, 132)]),
        new TFArchetype(Loch, 0.05f, [Slot(TFLoadoutSlot.Primary, 308), Slot(TFLoadoutSlot.Secondary, 20), Slot(TFLoadoutSlot.Melee, 1)]),
        new TFArchetype(Combo, 0.30f, [Slot(TFLoadoutSlot.Primary, 1151), Slot(TFLoadoutSlot.Secondary, 1150, 20), Slot(TFLoadoutSlot.Melee, 1)]),
        new TFArchetype(TideKnight, 0.03f, [Slot(TFLoadoutSlot.Primary, 405, 608), Slot(TFLoadoutSlot.Secondary, 1099),
                                            Slot(TFLoadoutSlot.Melee, 132, 266, 482, 1082, 327, 404)]),
    ]);

    private static TFArchetypeSlot Slot(TFLoadoutSlot slot, params int[] prefer) => new(slot, [.. prefer]);

    /// <summary>What the foundation composes: the class, its ready flag, its rows, its archetypes.</summary>
    public static TFClassSpec Spec() => new(TFClass.Demoman, Ready, Abilities(), Archetypes());

    // ------------------------------------------------------------------ the numbers

    /// <summary>A target this near is fought with the stickies, laid at it as it comes (research §4.3, M); inside <see cref="PointBlank"/> no blast weapon is fired.</summary>
    public const float StickyNear = 350f, PointBlank = 180f;

    /// <summary>The fight's range bands: the pipes' (400 to 1000, research §4.3; stock's desired range 500, tf_bot.cpp:3212) and the stickies'.</summary>
    public const float PipeNear = 400f, PipeFar = 1000f, StickyBandNear = 250f, StickyBandFar = 800f;

    /// <summary>
    /// An own armed sticky within this of an enemy in sight is detonated (stock's tactical monitor, tf_bot_tactical_monitor.cpp:102:
    /// 150); never with one the game would detonate (armed by its age) within <see cref="SelfSafe"/> of the nearest point of
    /// the bot's hull, feet to head (the blast's 146, TFProjectileDefs.GrenadeJumpRadius, and a decide's travel at a
    /// Demoman's 280 u/s before the tap goes). Live, a sticky on a ledge 197 u over the bot's feet passed a guard measured from
    /// the feet and killed him.
    /// </summary>
    public const float DetonateNear = 150f, SelfSafe = 146f + 28f;

    /// <summary>How often the bot looks for an enemy by an armed sticky of his: stock's <c>RandomFloat(0.3f, 1.0f)</c> (tf_bot_tactical_monitor.cpp:62).</summary>
    public const float DetonateCheckMin = 0.3f, DetonateCheckMax = 1.0f;

    /// <summary>A sticky moving slower than this has come to rest (stuck).</summary>
    public const float StickyRestSpeed = 30f;

    /// <summary>
    /// The sentry kill (stock's <c>CTFBotDestroyEnemySentry</c> and <c>CTFBotStickybombSentrygun</c>: <see cref="TFDemomanSentryKill"/>):
    /// a sentry the bot saw within its shy time and within <see cref="SentryReach"/> is gone after while his health is over
    /// <see cref="SentryHealthShare"/>, under a fight near and the heal and over the objectives (<see cref="SentryUtility"/>);
    /// a walk that has not begun the kill in <see cref="SentryGiveUpSeconds"/> is given up (the port's: stock walks on).
    /// </summary>
    public const float SentryReach = 2500f, SentryGiveUpSeconds = 20f, SentryHealthShare = 0.4f, SentryUtility = 0.7f;

    /// <summary>What the fight weighs while the bot lays stickies at a sentry (stock's sentry kill attacks nobody else).</summary>
    public const float StandFightWeight = 0.2f;

    /// <summary>A lob at a place (a trap's spot, a sentry) goes once the view has held it this long (a reaction and a flick), the place within this of where it was.</summary>
    public const float LobSettleSeconds = 0.3f, LobSamePoint = 40f;

    /// <summary>A sentry the bot looks at, within its sight, and does not see for this long is gone (destroyed or carried).</summary>
    public const float SentryGoneSeconds = 1.5f;

    /// <summary>How long after a sentry detonation the bot looks for its sentry gone, to count a kill it saw.</summary>
    public const float SentryKillSeenSeconds = 2f;

    /// <summary>
    /// The trap (stock's CTFBotPrepareStickybombTrap, research §4.3): laid on the defending role in a lull, no enemy in
    /// sight nor known within <see cref="TrapQuietUnits"/> (stock :188), not hit within <see cref="TrapHurtSeconds"/> (:86),
    /// at the objective the enemy may take next within <see cref="TrapReach"/>; the Hybrid's <see cref="HybridTrapStickies"/>
    /// one to a spot, the Trapper's all but two of his launcher's, two to a spot, the spots <see cref="TrapSpread"/> apart.
    /// Laid from within <see cref="TrapLayFrom"/>; the Trapper watches it from <see cref="TrapWatchUnits"/> back on his side.
    /// </summary>
    public const float TrapQuietUnits = 500f, TrapHurtSeconds = 1f, TrapReach = 3000f, TrapSpread = 150f, TrapLayFrom = 900f, TrapWatchUnits = 600f,
                       TrapWatchArrive = 120f, TrapUtility = 0.7f, WatchUtility = 0.66f;

    public const int HybridTrapStickies = 4;

    /// <summary>
    /// The trap's spots round <paramref name="centre"/>, <paramref name="i"/> from 0: the objective itself, then either
    /// side of it and further out on the enemy's side (<paramref name="enemySide"/>, flat), <see cref="TrapSpread"/> apart
    /// (spread so one blast cannot clear them, the wiki).
    /// </summary>
    public static AiVector TrapSpotAt(AiVector centre, AiVector enemySide, int i)
    {
        var across = new AiVector(-enemySide.Y, enemySide.X, 0f);
        const float s = TrapSpread;
        (float along, float side) = i switch
        {
            0 => (0f, 0f),
            1 => (s, 0f),
            2 => (0f, s),
            3 => (0f, -s),
            4 => (s, s),
            5 => (s, -s),
            _ => (2f * s, 0f),
        };
        return centre + enemySide * along + across * side;
    }

    /// <summary>The in-view detonation's cone (TFProjectileEffects.AimedDot, stock ModifyPipebombsInView's 0.975).</summary>
    public const float InViewDot = 0.975f;

    /// <summary>
    /// The shield's charge (research §4.3; TFShieldCharge, TFMaxSpeed.MaxChargeSpeed 750 u/s for 1.5 s): begun with the meter
    /// at <see cref="ChargeFull"/> on a target within <see cref="ChargeAimDeg"/> of the eye, <see cref="ChargeNear"/> to
    /// <see cref="ChargeFar"/> off (a crit wants the meter at 40 or under at the swing: 0.9 s and the swing's 0.2 s at
    /// 750 u/s, about 950 u; the Tide Turner never crits, its mini-crit band ends at <see cref="TideTurnerFar"/>); the
    /// swing goes within <see cref="ChargeSwingReach"/> (the sword's 128 u while charging and 0.2 s of the charge's run).
    /// </summary>
    public const float ChargeFull = 100f, ChargeNear = 450f, ChargeFar = 1000f, TideTurnerFar = 600f, ChargeAimDeg = 8f, ChargeAimMostDeg = 30f, ChargeSeconds = 1.5f,
                       ChargeSwingReach = 128f + 0.2f * 750f;

    /// <summary>A knight's bonus to the lone and the soft (the Medic's own bonus's size, TFDecider.MedicBonus); a sword's bearer with three heads heals at this share.</summary>
    public const float KnightTargetBonus = 0.35f, HeadsHurtShare = 0.55f;

    /// <summary>
    /// The trimp's slope: a climb whose rise over its run is past tan 22° (0.40). A charge's 750 u/s clipped onto a slope of
    /// θ rises at about 750 sin θ cos θ, past TF's 250 u/s leave-the-ground rise from about 21°; the run between two decides
    /// is at least <see cref="TrimpRunUnits"/> (moving, not standing on a slope). A launch is a rise of <see cref="TrimpRiseUnits"/>
    /// off the ground within the charge.
    /// </summary>
    public const float TrimpSlope = 0.40f, TrimpRunUnits = 12f, TrimpRiseUnits = 40f;

    /// <summary>How many decides in a row the climb must hold for a ramp, not a step-up (review r3dem: a 16 u curb read 0.64).</summary>
    public const int TrimpClimbs = 2;

    /// <summary>How long after the tap a charge is taken as begun before the HUD's meter must be seen falling: two decides and the tap's ticks.</summary>
    public const float ChargeTakeSeconds = 0.25f;

    /// <summary>
    /// The Loch-n-Load's pipes break on the world (no roller, no bank: research A6), so they are fired at a body nearer:
    /// its band. A sentry it kills with them, direct, from past the range (its <c>mult_dmg_vs_buildings</c>).
    /// </summary>
    public const float LochNear = 300f, LochFar = 750f;

    /// <summary>
    /// The combo fights with the stickies further out (<see cref="ComboStickyNear"/>: the Quickiebomb's faster charge and
    /// air detonation, research A4) and detonates one in the air within <see cref="AirDetonateNear"/> of an enemy (M; the
    /// airborne blast is 85 % of the radius, TFProjectileDefs.StickyAirDetRadius). It keeps with the team: the team stance's
    /// branch weighs <see cref="ComboTeamWeight"/>, the points' <see cref="ComboPointsWeight"/> (6s: stays by his Medic).
    /// </summary>
    public const float ComboStickyNear = 650f, AirDetonateNear = 100f, ComboTeamWeight = 1.3f, ComboPointsWeight = 0.8f;

    /// <summary>The counters' names (<c>/ai/classes</c>, <c>tools/ai-tf-class</c>).</summary>
    public const string StickiesLaid = "demoman.stickies_laid", Detonations = "demoman.detonations", SentryDetonations = "demoman.sentry_detonations",
                        SentriesGone = "demoman.sentries_gone", SentryKills = "demoman.sentry_kills", LayingDecides = "demoman.sentry_laying_decides",
                        RestingSum = "demoman.sentry_resting_sum", RestingCount = "demoman.sentry_resting_count",
                        RestingNear = "demoman.sentry_resting_near", RestingFromSum = "demoman.sentry_resting_from_thrower_sum",
                        RestingShort = "demoman.sentry_resting_short", RestingLong = "demoman.sentry_resting_long",
                        SentryKillsBacked = "demoman.sentry_kills_backed", FireDecides = "demoman.fire_decides", FireRangeSum = "demoman.fire_range_sum",
                        FireNear = "demoman.fire_lt200", FireMid = "demoman.fire_200_1000", FireFar = "demoman.fire_gt1000",
                        Travel = "demoman.travel_units", AliveDecides = "demoman.alive_decides", TrapLaid = "demoman.trap_taps",
                        WatchDecides = "demoman.trap_watch_decides", InViewTurns = "demoman.inview_turns", Charges = "demoman.charges",
                        ChargeSwings = "demoman.charge_swings", HeadsMost = "demoman.heads_most", AirDetonations = "demoman.air_detonations",
                        Trimps = "demoman.trimps", TrimpLaunches = "demoman.trimp_launches";
}

/// <summary>
/// What a Demoman's kit makes of his play (research §4.2's flags): read off the bot's own kit (its HUD's
/// <see cref="TFHud.Kit"/>), so a pinned or hand-picked loadout plays right whatever its archetype's name.
/// </summary>
public sealed record TFDemomanKit(bool Pipes, bool Stickies, bool Shield, bool InViewDetonate, bool NoRoll, bool Shatter, bool Sword, bool TideTurner,
                                  int MaxStickies, float ArmSeconds, float StickyChargeSeconds = TFProjectileBehaviour.MaxChargeTime, float TurnControl = 1f)
{
    public const string GrenadeLauncher = "tf_weapon_grenadelauncher", Cannon = "tf_weapon_cannon", StickyLauncher = "tf_weapon_pipebomblauncher",
                        ShieldClass = "tf_wearable_demoshield", SwordClass = "tf_weapon_sword", KatanaClass = "tf_weapon_katana";

    /// <summary>Whether the stickies arm sooner than stock's (the Quickiebomb's <c>sticky_arm_time</c> −0.2): made to be detonated in the air.</summary>
    public bool AirDetonate => Stickies && ArmSeconds < TFProjectileDefs.StickyArmTime - 0.01f;

    /// <summary>
    /// Whether he sticky-jumps (round 2's S3): stickies that arm no later than stock's 0.8 s, as the jump's recipe lays its sticky
    /// an arm's time before the jump (<see cref="Jump.JumpSearchSettings.ForSticky"/>). The Scottish Resistance's (+0.8) would be
    /// unarmed at the jump, which stock skips (tf_weapon_pipebomblauncher.cpp:551-558): review r5-dem, finding 1.
    /// </summary>
    public bool StickyJumps => Stickies && ArmSeconds <= TFProjectileDefs.StickyArmTime + 0.01f;

    /// <summary>The stock kit's: pipes and stickies, eight out, armed in 0.8 s (TFProjectileDefs).</summary>
    public static TFDemomanKit Stock => new(true, true, false, false, false, false, false, false, TFProjectileDefs.MaxStickies, TFProjectileDefs.StickyArmTime);

    /// <summary>The kit <paramref name="hud"/> shows; the stock kit's with none (a replay of an older recording).</summary>
    public static TFDemomanKit Of(TFHud? hud)
    {
        if (hud is null)
            return Stock;
        bool pipes = hud.TryWielded(TFLoadoutSlot.Primary, out TFKitItem primary) && primary.ItemClass is GrenadeLauncher or Cannon;
        bool stickies = hud.TryWielded(TFLoadoutSlot.Secondary, out TFKitItem secondary) && secondary.ItemClass == StickyLauncher;
        bool shield = hud.TryItem(TFLoadoutSlot.Secondary, out TFKitItem worn) && worn.ItemClass == ShieldClass;
        bool sword = hud.TryWielded(TFLoadoutSlot.Melee, out TFKitItem melee) && melee.ItemClass is SwordClass or KatanaClass;
        bool inView = stickies && (int)secondary.Attribute("set_detonate_mode", 0f) == TFProjectileDefs.DetonateModeDot;
        int most = stickies ? TFProjectileDefs.MaxStickies + (int)secondary.Attribute("add_max_pipebombs", 0f) : 0;
        float arm = TFProjectileDefs.StickyArmTime + (stickies ? secondary.Attribute("sticky_arm_time", 0f) : 0f);
        // GetChargeMaxTime (tf_weapon_pipebomblauncher.cpp): 4 s through the stickybomb_charge_rate hook, an inverted
        // percentage the window is multiplied by (the Quickiebomb's 0.3: 1.2 s).
        float charge = TFProjectileBehaviour.MaxChargeTime
                       * (stickies ? secondary.Attribute(TFProjectileBehaviour.ChargeRateAttribute, 1f) : 1f);
        // The charge's steering (TFChargeCap's charge_turn_control hook): the worn shield's and boots' together (the Tide
        // Turner's, the Booties'), 1 with neither.
        float turn = (shield ? worn.Attribute(TFChargeCap.ChargeTurnControlAttrib, 1f) : 1f)
                     * (hud.TryItem(TFLoadoutSlot.Primary, out TFKitItem boots) && !boots.Wielded ? boots.Attribute(TFChargeCap.ChargeTurnControlAttrib, 1f) : 1f);
        return new TFDemomanKit(pipes, stickies, shield, inView, pipes && primary.Has("grenade_no_bounce"),
                                pipes && (int)primary.Attribute("set_detonate_mode", 0f) == TFProjectileDefs.DetonateModeAir, sword,
                                shield && worn.Has("lose_demo_charge_on_damage_when_charging"), most, MathF.Max(0.1f, arm),
                                MathF.Max(0.1f, charge), MathF.Max(1f, turn));
    }
}

public sealed partial class TFDecider
{
    /// <summary>One sticky of the bot's own it knows is out: when it left, where it is, whether it rests.</summary>
    private struct DemomanSticky
    {
        public Tick Launched;
        public AiVector At;
        public int Thing;
        public bool Resting;
    }

    /// <summary>
    /// The Demoman's play (research §4.3, the stock Hybrid first): the pipes lobbed in the fight, the stickies laid at an
    /// enemy who comes close and detonated when one stands by an armed one, the weapon by range and ammunition, an enemy
    /// sentry killed with stickies from past its range. What he knows of his own stickies is what a player knows: the ones
    /// he saw leave, where he aimed them and saw them land, and his HUD's count (<see cref="TFDemomanMeters"/>).
    /// </summary>
    private sealed partial class DemomanPlay(TFDecider d) : ClassPlay(d, TFClass.Demoman)
    {
        private TFDemomanKit _kit = TFDemomanKit.Stock;
        private TFHud? _kitOf;
        private bool _kitRead;

        private readonly DemomanSticky[] _out = new DemomanSticky[16];
        private int _outCount;

        // The other weapons' clips as last seen in hand (-1: not seen this life, full).
        private int _primaryClip = -1, _secondaryClip = -1;

        private int _detonateRow = -2;

        private bool _travelKnown;
        private AiVector _travelFrom;

        // The sentry kill.
        private int _sentryId = int.MinValue;
        private AiVector _sentryAt;
        private int _sentryLevel;
        private Tick _sentrySince, _sentryLookedSince;
        private bool _sentryLooking;
        private readonly List<(int Id, Tick Until)> _sentryGiveUps = new();

        private long _airDetonations;
        private long _laid, _detonations, _sentryDetonations, _sentriesGone, _fires, _fireRange, _fireNear, _fireMid, _fireFar, _travel, _alive;

        /// <summary>The kit's flags, worked out once per HUD.</summary>
        public TFDemomanKit Kit
        {
            get
            {
                TFHud? hud = D.Kit;
                if (!_kitRead || !ReferenceEquals(hud, _kitOf))
                    (_kit, _kitOf, _kitRead) = (TFDemomanKit.Of(hud), hud, true);
                return _kit;
            }
        }

        /// <summary>The stickies the bot knows are out.</summary>
        public int StickiesOut => _outCount;

        private int DetonateRow => _detonateRow == -2 ? _detonateRow = D.AbilityRow(TFDemomanClass.Detonate) : _detonateRow;

        private float Age(in DemomanSticky s) => (D._now - s.Launched) * D._tick;

        /// <summary>Whether the game would detonate it: past its launcher's arm time since it left (TFStickybomb.Armed, by age alone).</summary>
        private bool Armed(in DemomanSticky s) => Age(in s) >= Kit.ArmSeconds;

        private int StickyKind => Kit.Stickies ? D.SecondaryKind : -1;

        private bool HoldingStickies => StickyKind >= 0 && D._self.ActiveWeapon == StickyKind;

        // ------------------------------------------------------------------ what the bot knows of its stickies

        private Tick _readAt = new(-1);

        /// <summary>What the play reads first in a decide, once, before the tree weighs its branch (<see cref="PlaceUtility"/>) or the hands fire.</summary>
        private void Refresh()
        {
            if (_readAt == D._now)
                return;
            _readAt = D._now;
            ReadStickies();
            NoteHurt();
        }

        private readonly DemomanSticky[] _was = new DemomanSticky[16];

        /// <summary>
        /// Brings the bot's own stickies up to date, once a decide before the fire. The bot knows every sticky he launched,
        /// wherever it is, sight or no sight (the user, 2026-11-26: "a Demoman bot should know where all his own stickies are
        /// from when he launched them"): the view holds each one the game keys to him as its owner
        /// (<see cref="Senses.TFBotGameView.KnownTo"/>), where it is and whether it still moves. One first in the view is
        /// new, launched now; one gone from it (detonated, shot, airblasted away, pruned by the Scottish Resistance, fizzled at
        /// a death) is forgotten. Another player's sticky, a teammate's or an enemy's, is seen only by sight and is never his.
        /// Only a full view (it may have left one out) keeps one it did not show, until the HUD's count says it is gone.
        /// </summary>
        private void ReadStickies()
        {
            int was = _outCount;
            Array.Copy(_out, _was, was);
            _outCount = 0;
            int own = D._bot.Slot;
            foreach (ref readonly ThingFacts t in D._view.Things)
            {
                if (t.Kind != ThingKind.Projectile || t.Type != (int)TFThingType.Sticky || t.OwnerSlot != own || own <= 0 || _outCount == _out.Length)
                    continue;
                int at = -1;
                for (int i = 0; i < was; i++)
                {
                    if (_was[i].Thing == t.Id)
                    {
                        at = i;
                        break;
                    }
                }

                DemomanSticky s = at >= 0 ? _was[at] : new DemomanSticky { Launched = D._now, Thing = t.Id };
                if (at >= 0)
                    _was[at].Thing = 0;
                else
                    _laid++;
                s.At = t.Origin;
                s.Resting = t.Velocity.Length < TFDemomanClass.StickyRestSpeed;
                _out[_outCount++] = s;
            }

            if (D._view.ThingCount < D._view.ThingCapacity)
                return;
            // A full view may have left some out: those it knew stay, the oldest first gone past the HUD's count.
            float count = D.Kit?.Meter(TFDemomanMeters.Stickies) ?? -1f;
            for (int i = 0; i < was && _outCount < _out.Length && (count < 0f || _outCount < count); i++)
            {
                if (_was[i].Thing != 0)
                    _out[_outCount++] = _was[i];
            }
        }

        // ------------------------------------------------------------------ the fire

        public override void Engage()
        {
            Refresh();
            SeeSentryKill();
            SentryFedDestroyed();
            if (_sentryId != int.MinValue)
                SeeSentryGone();
            if (D.Busy)
                return;
            // The laying is a behaviour of its own: a decide whose tree went elsewhere (a fight, a carrier, an errand) for two
            // decides ends it, as stock's OnSuspend ends CTFBotStickybombSentrygun (tf_bot_stickybomb_sentrygun.cpp:305-312).
            if (_laying && D._now - _standAt > DecideSchedule.Period * 2)
                EndLaying();
            bool sentrySeen = SentryInSight(out AiVector sentry);
            LayingEnds(sentrySeen);
            if (_laying)
                _layingDecides++;
            if (_laying || (!D._targetSighted && sentrySeen))
            {
                // The sentry's own weapon, once in hand (the hands take it out): the Loch's pipes, else the stickies, laid
                // only in the kill's procedure.
                int want = SentryWeapon();
                if (want >= 0 && D._self.ActiveWeapon == want)
                {
                    if (want == StickyKind)
                    {
                        if (_laying)
                            StickyAtSentry();
                    }
                    else if (sentrySeen)
                        PipeAtSentry(sentry);
                }

                return;
            }

            if (HoldingStickies)
            {
                if (D._targetSighted && D._target is not null)
                    StickyAtTarget();
                else if (LayingTrap)
                    StickyAtSpot();
                return;
            }

            D.GeneralEngage();
            // A pipe at point blank would take the bot in its blast too: the hands change weapon instead.
            if (D._action.Kind == ActionKind.Fire && D._targetSighted && D._targetDist < TFDemomanClass.PointBlank && !D.HoldingMelee)
                D._action = ActionIntent.None;
        }

        /// <summary>
        /// A sticky at the target in sight: lobbed on the low arc at its feet (on the ground) or its body, led by the flight,
        /// tapped (an uncharged sticky, 900 u/s, lands at most about 1,060 u off on level ground);
        /// never inside <see cref="TFDemomanClass.PointBlank"/>, where
        /// the blast would take the bot too.
        /// </summary>
        private void StickyAtTarget()
        {
            if (!D.HeldFacts(out WeaponFacts own) || own.ProjectileSpeed <= 0f)
                return;
            bool feet = MathF.Abs(D._targetVel.Z) < GroundedSpeed;
            var aim = new AiVector(D._targetPos.X, D._targetPos.Y, D.AimHeight(feet));
            AiVector eye = D.OwnEye;
            AiVector led = AimLead.Point(eye, aim, D._targetVel, own.ProjectileSpeed, D.LeadNow);
            AiVector lobbed = AimLead.LobLaunch(eye, led, own.ProjectileSpeed, own.ProjectileGravity, own.LaunchUp) ?? led;
            AiVector point = lobbed + D.AimError(lobbed, feet);
            D._look = new LookIntent(LookKind.Actor, point, D._target!.Id, feet ? AimPoint.Feet : AimPoint.Body, (led - aim).Length, 0);
            if (D._targetDist < TFDemomanClass.PointBlank || D._self.Clip <= 0)
                return;
            Fire();
        }

        private AiVector _lobPoint;
        private Tick _lobSince = new(-1);

        /// <summary>
        /// Whether the view has had <see cref="TFDemomanClass.LobSettleSeconds"/> on a lob at <paramref name="point"/> (a look at a
        /// place, not a body: the applier's hands wait for the eye only on a body, BotCommandApplier.HandsWaitForTheEye). A point
        /// moved more than <see cref="TFDemomanClass.LobSamePoint"/> is a new look, and its wait starts again; so the first sticky
        /// of a trap or at a sentry goes where it is aimed, not where the view was.
        /// </summary>
        private bool LobSettled(AiVector point)
        {
            // A look not held the last decide (another branch had the view) starts again too.
            if (_lobSince.Value < 0 || point.DistanceTo(_lobPoint) > TFDemomanClass.LobSamePoint || D._now - _lobSeenAt > DecideSchedule.Period * 2)
                (_lobPoint, _lobSince) = (point, D._now);
            _lobSeenAt = D._now;
            return (D._now - _lobSince) * D._tick >= TFDemomanClass.LobSettleSeconds;
        }

        private Tick _lobSeenAt;

        /// <summary>Taps the trigger: a sticky leaves, and the next decide's view holds it as his own.</summary>
        private void Fire()
        {
            D._action = new ActionIntent(ActionKind.Fire, FireStyle.Tap, 0, 0);
            D.Shots++;
        }

        // ------------------------------------------------------------------ the detonation

        /// <summary>
        /// The detonation, over the fire: an own armed sticky within <see cref="TFDemomanClass.DetonateNear"/> of an enemy the
        /// bot sees (not one who cannot be hurt), or the sentry kill's stickies laid and at rest by it; never with an own
        /// sticky within <see cref="TFDemomanClass.SelfSafe"/> of the bot.
        /// </summary>
        public override void OneShots()
        {
            NoteHeads();
            if (Kit.StickyJumps)
            {
                if (ClearForTheJump())
                    return;
                D.StickyJump(StickyKind, _outCount);
            }

            if (!D.Busy)
            {
                ChargeSwing();
                ChargeShot();
                TrimpShot();
            }

            if (!Kit.Stickies || _outCount == 0 || D.Busy || DetonateRow < 0)
                return;
            for (int i = 0; i < _outCount; i++)
            {
                if (HullDistance(_out[i].At) < TFDemomanClass.SelfSafe && Age(in _out[i]) >= Kit.ArmSeconds)
                {
                    SelfBlastHoldsTheSet();
                    return;
                }
            }

            int due = StickyDue();
            if (due < 0)
                return;
            if (!InViewOf(_out[due].At))
            {
                // Seen and turning to it: looked at again each decide until the view is on it.
                _detonateCheckAt = D._now;
                return;
            }

            D._action = new ActionIntent(ActionKind.Ability, FireStyle.Tap, AbilityCall.Pack(DetonateRow, 0), ++D._oneShot);
            D._verdict = "detonate";
            _detonations++;
            if (_leftoverDue)
                _oldSetDetonations++;
            else if (_sentryDue)
            {
                _sentryDetonations++;
                _unseenSets++;
                CountResting();
                (_blownSentry, _blownAt, _blownUntil) = (_sentryId, _sentryAt, D._now + (int)(TFDemomanClass.SentryKillSeenSeconds / D._tick));
            }
            if (_airDue)
                _airDetonations++;
            AiVector eye = D.OwnEye, forward = VisionMath.Forward(D._self.Eye);
            int kept = 0;
            for (int i = 0; i < _outCount; i++)
            {
                AiVector to = _out[i].At - eye;
                bool goes = Armed(in _out[i]) && (!Kit.InViewDetonate || to.Length < 1f || forward.Dot(to.Normalised()) > TFDemomanClass.InViewDot);
                if (!goes)
                    _out[kept++] = _out[i];
            }

            _outCount = kept;
        }

        private bool _sentryDue, _airDue, _leftoverDue;
        private long _jumpClears;

        // A sticky jump begun and not yet seen with nothing of his out (its sticky detonates on the jump's command): one cut
        // short (a stun, a knock) leaves its sticky at the takeoff (review r5-dem round 2, finding 6).
        private bool _jumpStickyOut;
        private int _jumpsSeen;
        /// <summary>
        /// At a sticky link's start, stickies of his left out that nothing needs are set off, as they would refuse the jump
        /// (<see cref="Jump.JumpLinkRefusal.StickiesOut"/>) for the rest of the life (review r5-dem, finding 2): none being
        /// laid at a sentry or as a trap, none of the trap laid at the objective, nobody in sight, and none armed by him. The next
        /// decide finds none out and jumps. After a sticky jump cut short before its detonation, the same anywhere, once he is
        /// out of its sticky's blast (round 2, finding 6). Whether it was sent.
        /// </summary>
        private bool ClearForTheJump()
        {
            if (D.StickyJumpsBegun != _jumpsSeen)
                (_jumpsSeen, _jumpStickyOut) = (D.StickyJumpsBegun, true);
            if (_outCount == 0)
                _jumpStickyOut = false;
            // At a link's start, or, after a sticky jump cut short, wherever he is: its sticky at the takeoff would refuse that
            // link (he always stands by it there), so it goes once he is out of its blast on the walk round.
            if (_outCount == 0 || DetonateRow < 0 || D.Busy || !(D.StickyLinkAhead || _jumpStickyOut) || _laying || LayingTrap || EnemySighted())
                return false;
            bool trap = TrapCentre(out AiVector centre);
            bool armed = false;
            for (int i = 0; i < _outCount; i++)
            {
                if (HullDistance(_out[i].At) < TFDemomanClass.SelfSafe || (trap && _out[i].At.DistanceTo(centre) <= TFDemomanClass.TrapSpread * 2.5f))
                    return false;
                armed |= Armed(in _out[i]);
            }

            if (!armed)
                return false;
            D._action = new ActionIntent(ActionKind.Ability, FireStyle.Tap, AbilityCall.Pack(DetonateRow, 0), ++D._oneShot);
            D._verdict = "detonate for the jump";
            _detonations++;
            _jumpClears++;
            int kept = 0;
            for (int i = 0; i < _outCount; i++)
            {
                if (!Armed(in _out[i]))
                    _out[kept++] = _out[i];
            }

            _outCount = kept;
            return true;
        }

        /// <summary>Whether an enemy is in the bot's sight now.</summary>
        private bool EnemySighted()
        {
            foreach (ref readonly ActorFacts f in D._view.Sighted)
            {
                if (!TeamRule.Friends(D._self.Team, f.Team))
                    return true;
            }

            return false;
        }

        private int _blownSentry = int.MinValue;
        private AiVector _blownAt;
        private Tick _blownUntil;
        private long _layingDecides, _restSum, _restCount, _restNear, _restFromSum, _restShort, _restLong, _sentryKillsBacked;
        private bool _blownBacked;
        private long _sentryKills, _sentryPicks, _sentryStands, _sentryWalks, _sentryThrows, _sentryNoAim, _sentryAims, _sentryOpportunistic, _sentryHurtGiveUps, _sentryTimeGiveUps;

        /// <summary>
        /// A sentry kill seen: within <see cref="TFDemomanClass.SentryKillSeenSeconds"/> of the sentry detonation the sentry it
        /// went for is gone from a view that would show it (its place in clear sight, the view not full): he saw it blow up.
        /// </summary>
        private void SeeSentryKill()
        {
            if (_blownSentry == int.MinValue)
                return;
            if (D._now > _blownUntil)
            {
                _blownSentry = int.MinValue;
                return;
            }

            foreach (ref readonly ThingFacts t in D._view.Things)
            {
                if (t.Kind == ThingKind.Building && t.Id == _blownSentry)
                    return;
            }

            if (!PlaceInClearSight(_blownAt))
                return;
            _sentryKills++;
            if (_blownBacked)
                _sentryKillsBacked++;
            _blownSentry = int.MinValue;
        }

        /// <summary>An own sticky seen in flight, armed, within <see cref="TFDemomanClass.AirDetonateNear"/> of an enemy in sight, or -1.</summary>
        private int AirDue()
        {
            for (int i = 0; i < _outCount; i++)
            {
                if (_out[i].Resting || !Armed(in _out[i]))
                    continue;
                foreach (ref readonly ActorFacts f in D._view.Sighted)
                {
                    if (!TeamRule.Friends(D._self.Team, f.Team) && (f.Conditions & ActorConditions.Invulnerable) == 0
                        && _out[i].At.DistanceTo(f.Origin + new AiVector(0f, 0f, 36f)) <= TFDemomanClass.AirDetonateNear)
                        return i;
                }
            }

            return -1;
        }

        private Tick _detonateCheckAt;

        /// <summary>
        /// The armed sticky a detonation is due for (by an enemy in sight, or the sentry kill's laid by it), or -1. The enemy's
        /// arm is looked at as stock's tactical monitor looks (<c>MonitorArmedStickyBombs</c>, tf_bot_tactical_monitor.cpp:58-62):
        /// once every <see cref="TFDemomanClass.DetonateCheckMin"/> to <see cref="TFDemomanClass.DetonateCheckMax"/> s, a
        /// player's reaction, not every decide.
        /// </summary>
        private int StickyDue()
        {
            _sentryDue = _airDue = _leftoverDue = false;
            bool look = D._now >= _detonateCheckAt;
            if (look)
                _detonateCheckAt = D._now + (int)((TFDemomanClass.DetonateCheckMin
                                                   + (TFDemomanClass.DetonateCheckMax - TFDemomanClass.DetonateCheckMin) * D._rng.NextFloat()) / D._tick);
            foreach (ref readonly ActorFacts f in look ? D._view.Sighted : default)
            {
                if (TeamRule.Friends(D._self.Team, f.Team) || (f.Conditions & ActorConditions.Invulnerable) != 0)
                    continue;
                for (int i = 0; i < _outCount; i++)
                {
                    if (Armed(in _out[i]) && _out[i].At.DistanceTo(f.Origin) <= TFDemomanClass.DetonateNear)
                        return i;
                }
            }

            if (Kit.AirDetonate && AirDue() is >= 0 and var air)
            {
                _airDue = true;
                return air;
            }

            return SentryStickyDue();
        }

        /// <summary>How far <paramref name="at"/> is from the nearest point of the bot's hull (its box, feet to head; ducked, lower).</summary>
        private float HullDistance(AiVector at)
        {
            AiVector o = D._self.Origin;
            float half = Knowledge.TFKnowledge.BodyHalfWidth;
            float top = (D._self.Flags & SelfFlags.Ducking) != 0 ? TFViewVectors.Params.DuckHullMax.Z : TFViewVectors.Params.HullMax.Z;
            var nearest = new AiVector(Math.Clamp(at.X, o.X - half, o.X + half), Math.Clamp(at.Y, o.Y - half, o.Y + half), Math.Clamp(at.Z, o.Z, o.Z + top));
            return at.DistanceTo(nearest);
        }

        private static float Flat(AiVector v) => new AiVector(v.X, v.Y, 0f).Length;

        // ------------------------------------------------------------------ the hands

        /// <summary>
        /// The weapon by range and ammunition (research §4.3): in a fight, the stickies for a target that comes within
        /// <see cref="TFDemomanClass.StickyNear"/>, the pipes past it, the other launcher when the one in hand is dry, the
        /// melee weapon inside <see cref="TFDemomanClass.PointBlank"/>; the stickies for a sentry; in a lull, the stickies
        /// reloaded before the pipes are taken out and reloaded. At most once a <see cref="SwitchSeconds"/>.
        /// </summary>
        public override void Hands()
        {
            Note();
            // In a fight the right weapon comes before a shot from the wrong one (the fire's own, which Engage set); a
            // detonation or another one-shot stands.
            bool fireOnly = D._action.Kind == ActionKind.Fire && D._targetSighted;
            if ((D._action.Kind != ActionKind.None && !fireOnly) || D.Busy || D._now < D._handsAt)
                return;
            int primary = Kit.Pipes ? D.PrimaryKind : -1, sticky = StickyKind, active = D._self.ActiveWeapon;
            int melee = D.Kit is { } hud && hud.TryWielded(TFLoadoutSlot.Melee, out TFKitItem m) ? m.WeaponKind : -1;
            if (primary < 0 && sticky < 0)
            {
                D.GeneralHands();
                return;
            }

            if ((fireOnly || D._targetSighted) && !AtStand)
            {
                int want = FightWeapon(primary, sticky, melee);
                if (want >= 0 && want != active)
                    D.Select(want);
                return;
            }

            // At a sticky link's start (round 2's S3): the stickies out for the jump, loaded.
            if (Kit.StickyJumps && sticky >= 0 && HasAmmo(sticky) && D.StickyLinkAhead)
            {
                if (active != sticky)
                    D.Select(sticky);
                else if (D._self.Clip < TFDecider.RocketJumpRockets)
                    ReloadHeld();
                return;
            }

            if (_sentryId != int.MinValue && SentryWeapon() is >= 0 and var forSentry)
            {
                if (active != forSentry)
                    D.Select(forSentry);
                else if (D._self.Clip <= 0)
                    ReloadHeld();
                return;
            }

            if (LayingTrap && sticky >= 0 && HasAmmo(sticky))
            {
                if (active != sticky)
                    D.Select(sticky);
                else if (D._self.Clip <= 0)
                    ReloadHeld();
                return;
            }


            if (active == sticky && sticky >= 0 && ReloadHeld())
                return;
            if (primary >= 0 && active != primary)
            {
                D.Select(primary);
                return;
            }

            ReloadHeld();
        }

        /// <summary>
        /// The weapon for the target in sight at its distance: inside <see cref="TFDemomanClass.PointBlank"/> the melee
        /// weapon; within <see cref="TFDemomanClass.StickyNear"/> the stickies when loaded; else the pipes when loaded, the
        /// stickies when the pipes are dry; with both dry, the launcher in hand loads (-1: no change) or the melee weapon.
        /// </summary>
        private int FightWeapon(int primary, int sticky, int melee)
        {
            float d = D._targetDist;
            if (d < TFDemomanClass.PointBlank)
                return melee;
            // The hybrid knight: the sword out for a charge when the meter is full and the target comes into its band.
            (float near, float far) = ChargeBand;
            if (Kit.Shield && melee >= 0 && (Charging || (ChargeMeter >= TFDemomanClass.ChargeFull && d >= near && d <= far && ChargeTarget())))
                return melee;
            bool pipes = primary >= 0 && Loaded(primary), stickies = sticky >= 0 && Loaded(sticky);
            if (d < StickyNear && stickies)
                return sticky;
            if (pipes)
                return primary;
            if (stickies)
                return sticky;
            int active = D._self.ActiveWeapon;
            return (active == primary || active == sticky) && D._self.Reserve > 0 ? -1 : melee;
        }

        /// <summary>Whether the bot plays the combo (the archetype's name).</summary>
        private bool Combo => string.Equals(Archetype, TFDemomanClass.Combo, StringComparison.OrdinalIgnoreCase);

        /// <summary>How near a target is fought with the stickies: the combo's (or an air-detonating launcher's) further.</summary>
        private float StickyNear => Combo || Kit.AirDetonate ? TFDemomanClass.ComboStickyNear : TFDemomanClass.StickyNear;

        /// <summary>The combo keeps with the team (its stance's branch over the points'); the rest weigh as the general play.</summary>
        public override float Weigh(string branch)
            => (AtStand && branch == TFDecider.Fight ? TFDemomanClass.StandFightWeight : 1f)
               * (!Combo ? 1f : branch == TeamBranch ? TFDemomanClass.ComboTeamWeight : branch == PointsBranch ? TFDemomanClass.ComboPointsWeight : 1f);

        /// <summary>Whether the weapon of <paramref name="kind"/> has a shot loaded: in hand, its clip; holstered, its clip as last seen (full when not seen this life).</summary>
        private bool Loaded(int kind)
        {
            if (D._self.ActiveWeapon == kind)
                return D._self.Clip > 0;
            int seen = kind == D.PrimaryKind ? _primaryClip : kind == StickyKind ? _secondaryClip : 1;
            return seen != 0;
        }

        /// <summary>Whether the weapon of <paramref name="kind"/> has a shot to fire: loaded, or in hand with a reserve to load.</summary>
        private bool HasAmmo(int kind) => Loaded(kind) || (D._self.ActiveWeapon == kind && D._self.Reserve > 0);

        /// <summary>A lull's reload of the weapon in hand when its clip is not full; true when one was asked.</summary>
        private bool ReloadHeld()
        {
            if (!D.HeldFacts(out WeaponFacts own) || !own.HasClip || D._self.Clip >= own.ClipSize || D._self.Reserve <= 0
                || (D._self.Flags & SelfFlags.Reloading) != 0)
                return false;
            D._action = new ActionIntent(ActionKind.Reload, FireStyle.Tap, 0, ++D._oneShot);
            D._handsAt = D._now + (int)(SwitchSeconds / D._tick);
            return true;
        }

        /// <summary>What the hands note every decide before they choose: each launcher's clip as seen in hand, and the counters.</summary>
        private void Note()
        {
            SelfState self = D._self;
            if (self.ActiveWeapon == D.PrimaryKind && D.PrimaryKind >= 0)
                _primaryClip = self.Clip;
            else if (self.ActiveWeapon == StickyKind && StickyKind >= 0)
                _secondaryClip = self.Clip;
            _alive++;
            if (_travelKnown)
            {
                float step = Flat(self.Origin - _travelFrom);
                if (step < 300f)
                    _travel += (long)step;
            }

            (_travelFrom, _travelKnown) = (self.Origin, true);
            if (D._action.Kind != ActionKind.Fire || !D._targetSighted)
                return;
            float range = D._targetDist;
            _fires++;
            _fireRange += (long)range;
            if (range < 200f)
                _fireNear++;
            else if (range <= 1000f)
                _fireMid++;
            else
                _fireFar++;
        }

        // ------------------------------------------------------------------ the footwork

        /// <summary>In sight: the band of the weapon in hand, the pipes' (400 to 1000) or the stickies', the melee weapon's reach.</summary>
        public override bool FightInSight()
        {
            if (D.HoldingMelee || (!Kit.Pipes && !Kit.Stickies))
                return D.FightAtRange();
            (float near, float far) = HoldingStickies ? (TFDemomanClass.StickyBandNear, TFDemomanClass.StickyBandFar)
                                      : Kit.Shatter ? (TFDemomanClass.LochNear, TFDemomanClass.LochFar) : (TFDemomanClass.PipeNear, TFDemomanClass.PipeFar);
            float d = D._targetDist;
            float approach = d > far ? 0.8f : d < near ? -0.6f : 0f;
            if (D.Feel.Fight)
                D.FightStep(approach);
            else
                D.Strafe(approach);
            D._verdict = approach > 0f ? "closing" : approach < 0f ? "backing off" : "holding range";
            return true;
        }

        // ------------------------------------------------------------------ the sentry kill

        /// <summary>
        /// The sentry kill's score: <see cref="TFDemomanClass.SentryUtility"/> while a sentry the bot saw within its shy time
        /// stands within <see cref="TFDemomanClass.SentryReach"/>, the bot carries stickies (or pipes, with none), is not
        /// carrying the flag, and its health is over <see cref="TFDemomanClass.SentryHealthShare"/>; under a fight near and
        /// the heal, over the objectives' branches (stock picks the Demoman against a sentry, tf_bot.cpp:1212-1235; going for it before the point is this lane's).
        /// </summary>
        public override float PlaceUtility()
        {
            Refresh();
            if (!PickSentry())
                return TrapUtility();
            _sentryPicks++;
            return TFDemomanClass.SentryUtility;
        }

        /// <summary>The class's place: a sentry's kill (<see cref="GoSentry"/>), else the trap's.</summary>
        public override bool GoPlace() => _sentryId == int.MinValue ? GoTrap() : GoSentry();

        /// <summary>Chooses the sentry to kill (the nearest the rule allows), keeps it while it holds, gives it up after its time.</summary>
        private bool PickSentry()
        {
            _sentryGiveUps.RemoveAll(g => D._now >= g.Until);
            SentryFedDestroyed();
            if ((!Kit.Stickies && !Kit.Pipes) || D.Carrying || D.HealthShare <= TFDemomanClass.SentryHealthShare)
                return ForgetSentry();
            SeenSentry? best = null;
            float bestD = TFDemomanClass.SentryReach;
            foreach (SeenSentry s in D.Sentries)
            {
                if (s.Id < 0 || (D._now - s.Last) * D._tick >= SentryShySeconds || GivenUp(s.Id))
                    continue;
                float d = D._self.Origin.DistanceTo(s.At);
                if (s.Id == _sentryId)
                    d *= 0.5f;
                if (d < bestD)
                    (bestD, best) = (d, s);
            }

            if (best is not { } pick)
                return ForgetSentry();
            if (pick.Id != _sentryId)
            {
                EndLaying();
                (_sentryId, _sentrySince, _sentryLooking, _standSince) = (pick.Id, D._now, false, new Tick(-1));
            }
            (_sentryAt, _sentryLevel) = (pick.At, pick.Level);
            // Hit while laying: stock's OnInjured ends this laying only (tf_bot_stickybomb_sentrygun.cpp:316-319); nothing bars the
            // sentry, and the kill may begin again once the tactical monitor would look again (its 0.3 to 0.5 s,
            // tf_bot_tactical_monitor.cpp:293-329).
            if (AtStand && _standSince.Value >= 0 && D._memory.Board.LastDamageTick > _standSince)
            {
                _sentryHurtGiveUps++;
                EndLaying();
                // The walk's bound runs again from here: a hit late in a long errand ends the laying, never the sentry.
                (_standSince, _sentrySince) = (new Tick(-1), D._now);
                _layAgainAt = D._now + (int)((TFDemomanSentryKill.LayAgainMin + ((TFDemomanSentryKill.LayAgainMax - TFDemomanSentryKill.LayAgainMin) * D._rng.NextFloat())) / D._tick);
            }

            if (!_laying && (D._now - _sentrySince) * D._tick > TFDemomanClass.SentryGiveUpSeconds)
            {
                _sentryTimeGiveUps++;
                _sentryGiveUps.Add((pick.Id, D._now + (int)(SentryShySeconds / D._tick)));
                return ForgetSentry();
            }

            return true;
        }

        private bool GivenUp(int id)
        {
            foreach ((int Id, Tick _) g in _sentryGiveUps)
            {
                if (g.Id == id)
                    return true;
            }

            return false;
        }

        private bool ForgetSentry()
        {
            EndLaying();
            _sentryId = int.MinValue;
            _standSince = new Tick(-1);
            return false;
        }

        private Tick _standSince = new(-1), _standAt = new(-1);

        /// <summary>
        /// Whether the bot is laying stickies at a sentry (stock's <c>CTFBotStickybombSentrygun</c>), held there this decide or the
        /// last: it attacks nobody else and does not retreat (ShouldAttack NO, ShouldRetreat NO, tf_bot_stickybomb_sentrygun.cpp:323-341),
        /// so the fight weighs <see cref="TFDemomanClass.StandFightWeight"/> and the hands and the fire keep to the sentry, a
        /// target in sight or not; a hit there ends it (<see cref="PickSentry"/>).
        /// </summary>
        private bool AtStand => _sentryId != int.MinValue && _laying && _standAt.Value >= 0 && D._now - _standAt <= DecideSchedule.Period * 2;

        /// <summary>
        /// A sentry the bot looks at from within its sight range, its place in clear sight (<see cref="PlaceInClearSight"/>: no
        /// wall between, the view not full), and does not see for <see cref="TFDemomanClass.SentryGoneSeconds"/> is gone
        /// (destroyed, or carried off): the decider forgets it, so no branch keeps out of a range nothing covers.
        /// </summary>
        private void SeeSentryGone()
        {
            AiVector eye = D.OwnEye;
            AiVector to = _sentryAt + new AiVector(0f, 0f, 32f) - eye;
            float dist = to.Length;
            bool facing = dist > 1f && dist < 2000f && VisionMath.Forward(D._self.Eye).Dot(to * (1f / dist)) > 0.9f;
            if (!facing || SentryInSight(out _) || !PlaceInClearSight(_sentryAt))
            {
                _sentryLooking = false;
                return;
            }

            if (!_sentryLooking)
                (_sentryLooking, _sentryLookedSince) = (true, D._now);
            if ((D._now - _sentryLookedSince) * D._tick < TFDemomanClass.SentryGoneSeconds)
                return;
            D.DemomanForgetSentry(_sentryId);
            _sentriesGone++;
            ForgetSentry();
        }

        /// <summary>The weapon a sentry is killed with: the Loch-n-Load's pipes (direct hits, its building bonus), else the stickies, else the pipes; -1 for none with a shot.</summary>
        private int SentryWeapon()
        {
            int primary = Kit.Pipes ? D.PrimaryKind : -1, sticky = StickyKind;
            if (Kit.Shatter && primary >= 0 && HasAmmo(primary))
                return primary;
            if (sticky >= 0 && HasAmmo(sticky))
                return sticky;
            return primary >= 0 && HasAmmo(primary) ? primary : -1;
        }

        /// <summary>
        /// Whether the bot would see a building at <paramref name="at"/> now: the map's sight table says its cell sees that
        /// cell (no wall between), and its view is not full (a view of as many things as it holds may have left the building
        /// out). With no table, never: nothing is forgotten on a guess.
        /// </summary>
        private bool PlaceInClearSight(AiVector at)
        {
            if (D._graph is not { } graph || D._memory.World.Sight is not { } sight || D._view.ThingCount >= D._view.ThingCapacity
                || D._self.Origin.DistanceTo(at) > sight.Range)
                return false;
            CellId from = graph.FindCell(D._self.Origin), there = graph.FindCell(at);
            return from.IsValid && there.IsValid && sight.Visible(from.Index, there.Index);
        }

        /// <summary>Whether the sentry being killed is in the bot's sight now, and where.</summary>
        private bool SentryInSight(out AiVector at)
        {
            at = default;
            if (_sentryId == int.MinValue)
                return false;
            foreach (ref readonly ThingFacts t in D._view.Things)
            {
                if (t.Kind == ThingKind.Building && t.Id == _sentryId)
                {
                    at = t.Origin;
                    return true;
                }
            }

            return false;
        }

        /// <summary>Pipes lobbed at the sentry in sight from past its range (a kit with no stickies, or none loaded).</summary>
        private void PipeAtSentry(AiVector sentry)
        {
            if (!D.HeldFacts(out WeaponFacts own) || own.ProjectileSpeed <= 0f)
                return;
            AiVector eye = D.OwnEye;
            AiVector aim = sentry + new AiVector(0f, 0f, 24f);
            AiVector point = AimLead.LobLaunchDragged(eye, aim, own.ProjectileSpeed, own.ProjectileGravity, own.LaunchUp, Knowledge.TFKnowledge.GrenadeDrag)
                             ?? AimLead.LobLaunch(eye, aim, own.ProjectileSpeed, own.ProjectileGravity, own.LaunchUp) ?? aim;
            D._look = new LookIntent(LookKind.Point, point, ActorId.None, AimPoint.Body, 0f, 0);
            if ((own.HasClip && D._self.Clip <= 0) || Flat(eye - sentry) < Knowledge.TFKnowledge.SentryRange || !LobSettled(point))
                return;
            D._action = new ActionIntent(ActionKind.Fire, FireStyle.Spray, 0, 0);
            D.Shots++;
        }

        // ------------------------------------------------------------------ the life

        /// <summary>The batch's measure of the laying: how far from the sentry its armed stickies rest when the set goes.</summary>
        /// <remarks>
        /// Also from the thrower, and short or long of the sentry along the line to it by more than the aim's 75 u; and whether
        /// one lies within the blast's 146 u of the sentry (the set can have killed it).
        /// </remarks>
        private void CountResting()
        {
            AiVector self = D._self.Origin, toSentry = new(_sentryAt.X - self.X, _sentryAt.Y - self.Y, 0f);
            float far = toSentry.Length;
            AiVector dir = far > 1f ? toSentry * (1f / far) : default;
            _blownBacked = false;
            for (int i = 0; i < _outCount; i++)
            {
                if (!Armed(in _out[i]))
                    continue;
                float r = _out[i].At.DistanceTo(_sentryAt);
                _restSum += (long)r;
                _restCount++;
                if (r <= TFDemomanSentryKill.AimRadius)
                    _restNear++;
                _blownBacked |= r <= TFProjectileDefs.GrenadeJumpRadius;
                _restFromSum += (long)_out[i].At.DistanceTo(self);
                float along = dir.Dot(new AiVector(_out[i].At.X - self.X, _out[i].At.Y - self.Y, 0f));
                if (along < far - TFDemomanSentryKill.AimRadius)
                    _restShort++;
                else if (along > far + TFDemomanSentryKill.AimRadius)
                    _restLong++;
            }
        }

        public override void Died()
        {
            _outCount = 0;
            _oldIds.Clear();
            (_primaryClip, _secondaryClip) = (-1, -1);
            _travelKnown = false;
            _chargeUntil = new Tick(-1);
            _climbKnown = false;
            ForgetSentry();
        }

        public override void Count(List<KeyValuePair<string, long>> into)
        {
            into.Add(new(TFDemomanClass.StickiesLaid, _laid));
            into.Add(new(TFDemomanClass.Detonations, _detonations));
            into.Add(new(TFDemomanClass.SentryDetonations, _sentryDetonations));
            into.Add(new(TFDemomanClass.SentryKills, _sentryKills));
            into.Add(new("demoman.sentry_pick_decides", _sentryPicks));
            into.Add(new("demoman.sentry_stand_decides", _sentryStands));
            into.Add(new("demoman.sentry_walk_decides", _sentryWalks));
            into.Add(new("demoman.sentry_corners", _sentryCorners));
            into.Add(new("demoman.sentry_no_corners", _sentryNoCorners));
            into.Add(new("demoman.sentry_throws", _sentryThrows));
            into.Add(new("demoman.sentry_no_aim", _sentryNoAim));
            into.Add(new("demoman.sentry_aims", _sentryAims));
            into.Add(new("demoman.sentry_opportunistic", _sentryOpportunistic));
            into.Add(new("demoman.sentry_old_set_detonations", _oldSetDetonations));
            into.Add(new("demoman.sentry_dry_ends", _sentryDryEnds));
            into.Add(new("demoman.sentry_self_blast_ends", _sentrySelfBlastEnds));
            into.Add(new("demoman.sentry_idle_ends", _sentryIdleEnds));
            into.Add(new("demoman.sentry_fed_ends", _sentryFedEnds));
            into.Add(new("demoman.sentry_unseen_ends", _sentryUnseenEnds));
            into.Add(new("demoman.sentry_pipe_ends", _sentryPipeEnds));
            into.Add(new("demoman.sentry_hurt_ends", _sentryHurtGiveUps));
            into.Add(new("demoman.sentry_time_give_ups", _sentryTimeGiveUps));
            into.Add(new("demoman.sticky_jumps", D.StickyJumpsBegun));
            into.Add(new("demoman.sticky_jump_clears", _jumpClears));
            into.Add(new(TFDemomanClass.LayingDecides, _layingDecides));
            into.Add(new(TFDemomanClass.RestingSum, _restSum));
            into.Add(new(TFDemomanClass.RestingCount, _restCount));
            into.Add(new(TFDemomanClass.RestingNear, _restNear));
            into.Add(new(TFDemomanClass.RestingFromSum, _restFromSum));
            into.Add(new(TFDemomanClass.RestingShort, _restShort));
            into.Add(new(TFDemomanClass.RestingLong, _restLong));
            into.Add(new(TFDemomanClass.SentryKillsBacked, _sentryKillsBacked));
            into.Add(new(TFDemomanClass.SentriesGone, _sentriesGone));
            into.Add(new(TFDemomanClass.FireDecides, _fires));
            into.Add(new(TFDemomanClass.FireRangeSum, _fireRange));
            into.Add(new(TFDemomanClass.FireNear, _fireNear));
            into.Add(new(TFDemomanClass.FireMid, _fireMid));
            into.Add(new(TFDemomanClass.FireFar, _fireFar));
            into.Add(new(TFDemomanClass.Travel, _travel));
            into.Add(new(TFDemomanClass.AliveDecides, _alive));
            into.Add(new(TFDemomanClass.TrapLaid, _trapLaid));
            into.Add(new(TFDemomanClass.WatchDecides, _watchDecides));
            into.Add(new(TFDemomanClass.InViewTurns, _inViewTurns));
            into.Add(new(TFDemomanClass.Charges, _charges));
            into.Add(new(TFDemomanClass.ChargeSwings, _chargeSwings));
            into.Add(new(TFDemomanClass.HeadsMost, _headsMost));
            into.Add(new(TFDemomanClass.AirDetonations, _airDetonations));
            into.Add(new(TFDemomanClass.Trimps, _trimps));
            into.Add(new(TFDemomanClass.TrimpLaunches, _trimpLaunches));
        }
    }

    private int _stickyJumpRow = -2;

    /// <summary>Sticky jumps begun (an ability one-shot sent), for the facts and the counters.</summary>
    public int StickyJumpsBegun { get; private set; }

    /// <summary>Whether the bot's route stands at a sticky link's start on its way to this decide's goal (its follower's last word).</summary>
    private bool StickyLinkAhead
        => _hasGoal && StickyJumps?.RouteSaid(_bot.Slot, _now, _goal) is { IsLink: true, AtStart: true };

    /// <summary>
    /// The Demoman's sticky jump (round 2's S3, plan C.3.2, demoman.md's "Sticky jump"): the link his route takes, which he
    /// stands at the start of, begun under the rocket jump's link rule (<see cref="RouteLinkAdvised"/>, <see cref="PaidFor"/>:
    /// over his bar <see cref="TFDemomanClass.JumpHealthFloor"/>, or a heal place by the landing that brings him back to it): the sticky launcher in
    /// hand with two loaded, on the ground, nobody in sight, nothing carried and none of his own stickies out (the detonation
    /// would set them off). One ability one-shot carries the plan's number to the sticky program, which lays the sticky, waits
    /// for its arm, jumps and detonates. No stretch jump: only the links the route search took.
    /// </summary>
    private void StickyJump(int stickyKind, int stickiesOut)
    {
        if (StickyJumps is not { } book || stickyKind < 0)
            return;
        if (_stickyJumpRow == -2)
            _stickyJumpRow = AbilityRow(TFDemomanClass.StickyJump);
        if (_stickyJumpRow < 0)
            return;
        book.Floor(_bot, JumpFloor);
        NoteHealthJump();
        if (JumpUnderWay())
            return;
        Jump.JumpLinkRefusal why = StickyRefusalNow(stickyKind, stickiesOut), refused = why;
        if (LinkMayBegin(why) && RouteLinkAdvised(out Jump.JumpPlan? plan, out refused, out JumpPaid paid))
        {
            _action = new ActionIntent(ActionKind.Ability, FireStyle.Tap, AbilityCall.Pack(_stickyJumpRow, plan.Id), ++_oneShot);
            _jumpUntil = _now + (int)(TFDemomanClass.StickyJumpBusySeconds / _tick);
            StickyJumpsBegun++;
            JumpBegun(plan, paid);
            _verdict = "sticky jump";
            return;
        }

        book.LinkRefused(_bot.Slot, _now, _goal, refused);
    }

    /// <summary>The first part of the sticky jump's rule that fails now (the rocket's <see cref="JumpRefusalNow"/> with the sticky launcher), or none.</summary>
    private Jump.JumpLinkRefusal StickyRefusalNow(int stickyKind, int stickiesOut)
        => _self.ActiveWeapon != stickyKind ? Jump.JumpLinkRefusal.Launcher
           : _self.Clip < RocketJumpRockets ? Jump.JumpLinkRefusal.Clip
           : (_self.Flags & SelfFlags.Reloading) != 0 ? Jump.JumpLinkRefusal.Reloading
           : (_self.Flags & SelfFlags.Grounded) == 0 ? Jump.JumpLinkRefusal.Airborne
           : _targetSighted ? Jump.JumpLinkRefusal.Sighted
           : Carrying ? Jump.JumpLinkRefusal.Carrying
           : stickiesOut > 0 ? Jump.JumpLinkRefusal.StickiesOut
           : _self.Health < JumpHealthLeast ? Jump.JumpLinkRefusal.Health
           : !_hasGoal || _move.Kind != MoveKind.Follow ? Jump.JumpLinkRefusal.NoGoal
           : _glance.Holding(_now) ? Jump.JumpLinkRefusal.Glance
           : Jump.JumpLinkRefusal.None;

    /// <summary>The Demoman's: forgets the remembered sentry <paramref name="id"/>, which the bot looked for where it stood and did not see.</summary>
    private void DemomanForgetSentry(int id)
    {
        int n = 0;
        for (int i = 0; i < _sentryCount; i++)
        {
            if (_sentries[i].Id != id)
                _sentries[n++] = _sentries[i];
        }

        _sentryCount = n;
    }
}
