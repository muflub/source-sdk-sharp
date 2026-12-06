//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using System.Collections.Immutable;
using TF2.Shared;

namespace SourceSharp.Ai.TF2.Trees;

/// <summary>
/// The Heavy's own (plan_bots_teams_tf2 C.3, C.3.1, P7): its play (<see cref="TFDecider.ClassPlay"/>'s members it
/// overrides), its ability rows, its archetypes and whether the composition may field it. The Heavy lane's file:
/// another class's lane never edits it, and it never edits another's.
/// </summary>
public static partial class TFHeavyClass
{
    /// <summary>
    /// Whether the composition fields the Heavy (C.4): yes. Re-measured in round 2's third wave (c892348ea3, 6 runs of 300 s
    /// per arm, 8 bots all pinned: two Standard Heavies and two stock Soldiers a team, against eight stock Soldiers on the same
    /// names). cp_granary: the Heavies' slots first on the objective at a median 40.5 s against the same slots' Soldiers'
    /// 40.5 s (the whole team, the harness's first arrival: 38.0 s against 39.5 s). ctf_2fort: by slot 72.5 s against 75.0 s,
    /// but by the harness's first arrival 72.5 s against 61.5 s, and the first flag pickup 102.5 s against 91.5 s; the gap
    /// between the two measures is one control run (63 s by the team, 111 s by the slots), the control spanning 48-111 s. Not
    /// told apart at six runs: Ready stands on cp_granary's level and 2fort's spread.
    /// </summary>
    public const bool Ready = true;

    /// <summary>
    /// The Heavy's ability rows, appended in its own block of the one table (<see cref="TFClassSpecs.BlockOf"/>): a row
    /// added here moves no other row, so recordings keep their meaning. Add at the end only. None: the spin is the second
    /// trigger held from the hands, the eat a select and a press.
    /// </summary>
    public static ImmutableArray<AbilityRow> Abilities() => [];

    /// <summary>The stock Heavy's archetype's name (the plan's "Pocketed").</summary>
    public const string Standard = "Standard";

    /// <summary>The Tomislav's (silent, quicker spin-up), Natascha's (the slow) and the Brass Beast's (the hold) archetypes' names.</summary>
    public const string Ambusher = "Ambusher", Anchor = "Anchor", Siege = "Siege";

    /// <summary>
    /// The Heavy's archetypes (C.3.1; research heavy.md §2, §4.4, ship order A-D), drawn by the bot's seed and weight (the
    /// research's attack weights 4/3/2/1). Standard: the stock Minigun (15, standing for its reskins), the Sandvich (42), the
    /// Fists (5). Ambusher: the Tomislav (424), the Sandvich, the Killing Gloves of Boxing (43). Anchor: Natascha (41), the
    /// Shotgun (11), the Fists. Siege: the Brass Beast (312), the Shotgun, the Fists.
    /// </summary>
    public static TFArchetypeTable Archetypes() => new(TFClass.HeavyWeapons,
    [
        new TFArchetype(Standard, 4f, [new(TFLoadoutSlot.Primary, [15]), new(TFLoadoutSlot.Secondary, [42]), new(TFLoadoutSlot.Melee, [5])]),
        new TFArchetype(Ambusher, 3f, [new(TFLoadoutSlot.Primary, [424]), new(TFLoadoutSlot.Secondary, [42]), new(TFLoadoutSlot.Melee, [43])]),
        new TFArchetype(Anchor, 2f, [new(TFLoadoutSlot.Primary, [41]), new(TFLoadoutSlot.Secondary, [11]), new(TFLoadoutSlot.Melee, [5])]),
        new TFArchetype(Siege, 1f, [new(TFLoadoutSlot.Primary, [312]), new(TFLoadoutSlot.Secondary, [11]), new(TFLoadoutSlot.Melee, [5])]),
        // Round 2's playstyles (round2.md §5), Gimmick-tier: low weights until a measured A/B against Standard raises them.
        new TFArchetype(FatScout, FatScoutWeight, [new(TFLoadoutSlot.Primary, [Tomislav]), new(TFLoadoutSlot.Secondary, [HeavyShotgun]), new(TFLoadoutSlot.Melee, [Gru])]),
        new TFArchetype(Boxer, BoxerWeight, [new(TFLoadoutSlot.Primary, [15]), new(TFLoadoutSlot.Secondary, [Steak]), new(TFLoadoutSlot.Melee, [Kgb])]),
    ]);

    /// <summary>The Fat Scout's and the Boxer's draw weights beside Standard's 4: low, the guide's Gimmick tier (round2.md §5).</summary>
    public const float FatScoutWeight = 0.5f, BoxerWeight = 0.25f;

    /// <summary>
    /// How an archetype plays the minigun (research §4.4), each a change on Standard's numbers: the reach of fire at will, the
    /// spin's hold after a sighting, the pre-spin's reach and how long a belief keeps it, the band past which it closes (none:
    /// never closes while spun), the weight of a chase after a target out of sight, its retreat share, and its targets' factors
    /// by kind (a Scout, a target in the air or a Scout for the slow's sake).
    /// </summary>
    public readonly record struct Way(float FullReach, float SpinHold, float PreSpinReach, float PreSpinBelief, float BandFar, float ChaseWeight,
                                      float HurtShare, float ScoutFactor, float MobileFactor);

    /// <summary>The way <paramref name="archetype"/> plays (Standard's for an unknown name).</summary>
    public static Way WayOf(string archetype) => archetype switch
    {
        // Silent and quick to spin: spins at a farther belief and for longer after it, lets go sooner, fights a little further
        // out (the tighter spread), and leaves the Scouts (research: "slow targets rather than fast Scouts").
        Ambusher => new Way(1200f, 1f, 1200f, 10f, BandFar, 1f, TFDecider.HurtShare, 0.7f, 1f),
        // The slow lands at range and stops a charge: fights further out, ranks the mobile first, and with the
        // spun resistance under half health retreats later (0.3, stock's critical ratio, tf_bot_get_health.cpp:14).
        Anchor => new Way(1200f, SpinHoldSeconds, PreSpinReach, PreSpinBeliefSeconds, 900f, 1f, 0.3f, 1.4f, 1.4f),
        // A hold at 44 u/s spun: spins long, closes only to its reach of fire at will (a target further off it could neither hurt
        // nor burst at, and would stand before for ever: review finding 4), never chases a target out of sight (its fight's
        // score goes to nothing then, so another branch takes it at once).
        Siege => new Way(FullReach, 6f, PreSpinReach, PreSpinBeliefSeconds, FullReach, 0f, TFDecider.HurtShare, 1f, 1f),
        _ => new Way(FullReach, SpinHoldSeconds, PreSpinReach, PreSpinBeliefSeconds, BandFar, 1f, TFDecider.HurtShare, 1f, 1f),
    };

    /// <summary>What the foundation composes: the class, its ready flag, its rows, its archetypes.</summary>
    public static TFClassSpec Spec() => new(TFClass.HeavyWeapons, Ready, Abilities(), Archetypes());

    /// <summary>The minigun's and the lunchbox's item class, as the kit names them.</summary>
    public const string MinigunClass = "tf_weapon_minigun", LunchboxClass = "tf_weapon_lunchbox";

    /// <summary>
    /// The minigun's damage falls to its floor (50 %) at 1,024 u (stock tf_gamerules.cpp:6548-6566): inside it the Heavy fires
    /// at will; out to <see cref="BurstReach"/> only bursts at a slow target; past it, never (research §4.3).
    /// </summary>
    public const float FullReach = 1024f, BurstReach = 1600f;

    /// <summary>A burst past <see cref="FullReach"/>: this long on, out of every <see cref="BurstEverySeconds"/>; only at a target slower than <see cref="SlowTarget"/> u/s.</summary>
    public const float BurstOnSeconds = 0.5f, BurstEverySeconds = 1.5f, SlowTarget = 100f;

    /// <summary>The spin is held this long after the last enemy seen (stock tf_bot_behavior.cpp:1284-1291's <c>spinTime = 3.0f</c>).</summary>
    public const float SpinHoldSeconds = 3f;

    /// <summary>A lost target believed within this, last perceived within <see cref="PreSpinBeliefSeconds"/>, is spun for before it shows (research §4.3's pre-spin).</summary>
    public const float PreSpinReach = 800f, PreSpinBeliefSeconds = 6f;

    /// <summary>The Heavy's fight band: it closes past this, and never backs off a player for being near (stock's desired range for spray weapons is 500, tf_bot.cpp:3213).</summary>
    public const float BandFar = 550f;

    /// <summary>The minigun's pool (stock's 200 for the Heavy): under <see cref="AmmoLow"/> it holds no spin (stock's <c>!IsAmmoLow()</c>) and goes for ammo in a lull.</summary>
    public const int MinigunPool = 200, AmmoLow = 50;

    /// <summary>
    /// The ammo trip's utility (the shared errand's, TFDecider.Ammo.cs, under <see cref="AmmoLow"/>): over the run for the enemy's
    /// flag (0.7-0.9 before the attacker's drive) and a remembered target's fight, since a Heavy under a quarter of his rounds
    /// cannot hold a fight: stock's bot goes for ammo first too.
    /// </summary>
    public const float AmmoUtility = 0.95f;

    /// <summary>
    /// The eat (research §4.3): the Sandvich under this share of health, with no enemy seen for <see cref="EatQuietSeconds"/> and
    /// no target believed within <see cref="EatClearUnits"/>; never at full health (stock eats whenever it can, tf_bot.cpp:4587-4598).
    /// </summary>
    public const float EatShare = 0.55f, EatQuietSeconds = 1.5f, EatClearUnits = 600f;

    /// <summary>The chocolate lunchboxes (the Dalokohs Bar, the Fishcake) overheal, so they are eaten under this; the Second Banana heals 200, under <see cref="BananaShare"/>.</summary>
    public const float ChocolateShare = 0.85f, BananaShare = 0.5f;

    /// <summary>The eat is pressed until the taunt shows on the HUD (a voice line takes a decide's press), at most this long.</summary>
    public const float EatPressSeconds = 2f;

    /// <summary>
    /// A lunchbox taken out with nothing in it (the meter still filling), or one the game would not take out in
    /// <see cref="EatSelectSeconds"/>, is not tried again for this long.
    /// </summary>
    public const float LunchboxEmptySeconds = 15f, EatSelectSeconds = 2f;

    /// <summary>
    /// The seconds a lunchbox takes to come back after an eat: its <c>item_meter_charge_rate</c> (the Sandvich's 30, the
    /// Dalokohs Bar's 10) stretched by <c>mult_item_meter_charge_rate</c> (TFItemMeter's rule), 30 when the kit names none.
    /// </summary>
    public static float RefillSeconds(Senses.TFKitItem lunchbox)
        => lunchbox.Attribute(TFItemMeter.ChargeRateAttribute, SandvichRefillSeconds)
           * lunchbox.Attribute(TFItemMeter.ChargeRateModAttribute, 1f);

    /// <summary>The Sandvich's refill, stock's <c>item_meter_charge_rate</c> 30.</summary>
    public const float SandvichRefillSeconds = 30f;

    /// <summary>The lunchbox's modes (set_weapon_mode, TFLunchboxBehaviour): the chocolate ones overheal and are eaten sooner, the steak is no heal.</summary>
    public const int ModeChocolate = 1, ModeSteak = 2, ModeBanana = 6, ModeFishcake = 7;

    /// <summary>The attribute class that names a lunchbox's mode.</summary>
    public const string ModeAttribute = "set_weapon_mode";

    /// <summary>Stock's <c>GetThreatDanger</c> by class (tf_bot.cpp:3074-3098), for the Heavy's target bonus.</summary>
    public static float ThreatDanger(TFClass c) => c switch
    {
        TFClass.Pyro => 1f,
        TFClass.Soldier or TFClass.HeavyWeapons => 0.8f,
        TFClass.Scout or TFClass.Demoman or TFClass.Spy => 0.6f,
        TFClass.Engineer or TFClass.Sniper => 0.4f,
        TFClass.Medic => 0.2f,
        _ => 0f,
    };

    /// <summary>Hurt by another within this long, with an enemy in sight inside the reach of fire at will, the Heavy answers even on his way to an objective.</summary>
    public const float HurtAnswerSeconds = 3f;

    /// <summary>The share of <see cref="ThreatDanger"/> the target's priority gains.</summary>
    public const float DangerBonus = 0.3f;
}

public sealed partial class TFDecider
{
    /// <summary>
    /// The Heavy's play (research heavy.md §4.3, with the review's fixes): the minigun spun while an enemy was seen in the last
    /// <see cref="TFHeavyClass.SpinHoldSeconds"/> or is believed just round a corner, and let go to travel at full speed;
    /// fired at will inside its falloff, in bursts at slow targets out to <see cref="TFHeavyClass.BurstReach"/>, never past;
    /// never backing off a player; the secondary or the fists when the gun is dry; ammo fetched in a lull; the Sandvich eaten
    /// in a quiet moment, never at full health.
    /// <para>The spin goes to the applier as <see cref="FireStyle.Hold"/>, which it keeps down while the Fire waits for the eye.
    /// A switch from one Fire to the next target's would drop it (Attack alone is down while the gun fires, the next target's
    /// Fire waits for the reaction and the flick with neither trigger down, and the minigun winds down 0.2 s after its last
    /// shot, TFMinigunBehaviour); no generic applier rule can hold Attack2 there (after an HL2MP Fire it would fire an SMG
    /// grenade or both barrels), so the play sends the spin for the switch's first decide (<see cref="SwitchHold"/>).</para>
    /// </summary>
    private sealed partial class HeavyPlay(TFDecider d) : ClassPlay(d, TFClass.HeavyWeapons)
    {
        /// <summary>The doing record says "Heavy", the class menu's word, not the enum's.</summary>
        public override string Name => "Heavy";

        private Tick _heavyEnemySeen = new(-1_000_000), _heavyAnyEnemySeen = new(-1_000_000);
        private bool _heavySpun, _heavyEatPending;
        private int _heavyMinigunAmmo = -1;
        private Tick _heavyLunchboxEmptyUntil, _heavyPressedAt = new(-1), _heavySelectedAt;
        private KnownActor? _heavySightedBefore;
        private ActorId _heavyFiredAt;

        private long _spunDecides, _fireDecides, _burstDecides, _heldFire, _sightings, _sightingsSpun, _drySwaps, _eats, _eatMisses;
        private long _chaseDecides, _fireRange, _eatCalledOff, _aimingDecides, _sightingsAiming, _wantedSpun, _wantedIdle, _travelHeld, _hurtAnswers;
        private long _switchHolds, _friendGateDecides, _friendHolds;
        private double _moved;
        private AiVector _heavyLastAt;
        private bool _heavyHasLast;

        private float Seconds(Tick since) => (D._now - since) * D._tick;

        /// <summary>How this bot's archetype plays the minigun (<see cref="TFHeavyClass.WayOf"/>).</summary>
        private TFHeavyClass.Way Way
        {
            get
            {
                if (_heavyWayOf != Archetype)
                    (_heavyWay, _heavyWayOf) = (TFHeavyClass.WayOf(Archetype), Archetype);
                return _heavyWay;
            }
        }

        private TFHeavyClass.Way _heavyWay;
        private string? _heavyWayOf;

        /// <summary>Whether the weapon in hand is a minigun (by the level's table, so a replay with no kit reads it too).</summary>
        private bool HoldingMinigun => D._map.Weapons.TryGet(D._self.ActiveWeapon, out WeaponFacts w) && w.Name == TFHeavyClass.MinigunClass;

        /// <summary>The kit's wielded item in <paramref name="slot"/>, or null (no kit read).</summary>
        private Senses.TFKitItem? Item(TFLoadoutSlot slot) => D.Kit is { } kit && kit.TryWielded(slot, out Senses.TFKitItem item) ? item : null;

        private bool Holding(Senses.TFKitItem? item) => item is not null && item.WeaponKind == D._self.ActiveWeapon;

        /// <summary>
        /// Whether the bot is on its way to an objective: the run for the enemy's flag, or walking to a point or to the carrier it
        /// escorts (not standing on the point, nor beside the carrier: there his spun gun is worth most, review H1, by the tree's
        /// own stand distances, TFDecider.Points.cs GoPoints and TFDecider.Ctf.cs GoEscort). Then only a target within
        /// <see cref="TFHeavyClass.BandFar"/> is fought or spun for. Live on ctf_2fort (c387e34e2, 3 runs) the Standard
        /// Heavies on Fetch moved at 165-170 u/s against the Soldiers' 179-185, slower than 120 u/s for 24-27 % of the
        /// seconds against 17-21 %: the gun spun for targets the attacker's tree does not stop for (past 480 u).
        /// </summary>
        private bool Travelling => D._root.Chosen?.Name switch
        {
            Fetch => true,
            PointsBranch => D._pointsGoal is { } point && D._self.Origin.DistanceTo(point.Position) >= ArriveUnits + PointStandUnits,
            Escort => D._enemyFlag is { } flag && D._self.Origin.DistanceTo(flag.Position) >= EscortGap,
            _ => false,
        };

        /// <summary>
        /// The travel rule as it applies this decide: travelling, and not answering fire. Hurt by another in the last
        /// <see cref="TFHeavyClass.HurtAnswerSeconds"/> (the board's last attack, not a second <c>HurtByAnother</c>, which would eat the
        /// interrupt's edge) with an enemy in sight inside the reach of fire at will, he fights as off the way (review H4: a person
        /// shooting from 600 u at a Heavy who never turns; the attacker's tree promises "the hands firing as it goes").
        /// </summary>
        private bool TravelHeld
        {
            get
            {
                if (!Travelling)
                    return false;
                Tick hurt = D._memory.Board.LastAttackTick;
                bool answering = hurt.Value != 0 && Seconds(hurt) <= TFHeavyClass.HurtAnswerSeconds && D._targetSighted && D._targetDist <= Way.FullReach;
                if (answering && _heavyAnsweredAt != D._now)
                    (_hurtAnswers, _heavyAnsweredAt) = (_hurtAnswers + 1, D._now);
                return !answering;
            }
        }

        private Tick _heavyAnsweredAt = new(-1);

        /// <summary>Whether the bot is on a branch that hurries (the flag home, a heal, the course, an ammo trip): no spin there.</summary>
        private bool Hurrying => D._root.Chosen?.Name is Deliver or Survive or Course or ClassBranch || D.Carrying;

        public override void Engage()
        {
            D.GeneralEngage();
            if (D._action.Kind != ActionKind.Fire || !D._targetSighted)
                return;
            float dist = D._targetDist;
            if (!HoldingMinigun)
            {
                Senses.TFKitItem? secondary = Item(TFLoadoutSlot.Secondary);
                // The lunchbox is no weapon: its trigger eats (or, held, does nothing with the plate empty), so the general fire
                // never presses it and the hands (Choose) eat or put it away. The shotgun is fought at the shotgun's reach (the
                // general fire knows only the Soldier's by name).
                if (Holding(secondary) && (secondary!.ItemClass == TFHeavyClass.LunchboxClass || dist > ShotgunReach))
                    D._action = ActionIntent.None;
                return;
            }

            if (D._self.Reserve <= 0)
            {
                // A dry gun only clicks: the hands take another (Choose).
                D._action = ActionIntent.None;
                return;
            }

            if (TravelHeld && dist > TFHeavyClass.BandFar && !_heavySpun)
            {
                // On the way to the objective a target off the Heavy's band is not fought: the gun spun, he walks at 110 u/s.
                // A gun already spun (a nearer sighting) fires on at a target inside its reach: he pays the spin's speed anyway
                // (review H2).
                D._action = ActionIntent.None;
                _travelHeld++;
                return;
            }

            if (dist <= Way.FullReach)
            {
                _fireDecides++;
                _fireRange += (long)dist;
                SwitchHold();
                return;
            }

            float speed = new AiVector(D._targetVel.X, D._targetVel.Y, 0f).Length;
            float phase = D._now.Value * D._tick % TFHeavyClass.BurstEverySeconds;
            // A burst only from a gun already spun (by a nearer sighting): from cold its spin-up outlasts the burst.
            if (dist <= TFHeavyClass.BurstReach && speed < TFHeavyClass.SlowTarget && phase < TFHeavyClass.BurstOnSeconds && _heavySpun)
            {
                _fireDecides++;
                _fireRange += (long)dist;
                _burstDecides++;
                SwitchHold();
                return;
            }

            // Out of the gun's reach: the look stays on the target, the trigger is let go (the spin may be held, in the hands).
            D._action = ActionIntent.None;
            _heldFire++;
        }

        /// <summary>
        /// The friend gate let the minigun's Fire go for a teammate in the line: the spin is kept (an AltFire hold, no shot), or
        /// the gun would wind down 0.2 s later and spin up again from cold once the line is clear. Counted, with every held
        /// decide, as the gate's share of the spin's losses (review r3hvy point 1).
        /// </summary>
        public override ActionIntent HeldFire()
        {
            _friendGateDecides++;
            if (!HoldingMinigun)
                return ActionIntent.None;
            _friendHolds++;
            return new ActionIntent(ActionKind.AltFire, FireStyle.Hold, 0, 0);
        }

        /// <summary>
        /// A fire-to-fire switch of target (round 2's leftover; the Heavy review's finding 3 and A4): the last decide fired the
        /// spun gun at another actor, so this decide's Fire is a new look the applier makes wait for the reaction and the flick
        /// with neither trigger down, and the gun winds down 0.2 s after its last shot. This decide sends the spin instead
        /// (<see cref="FireStyle.Hold"/>, pressed whatever the view), which the applier keeps down while the next decide's Fire
        /// waits for the eye. No shot is lost: the new look's Fire could not go before its reaction.
        /// </summary>
        private void SwitchHold()
        {
            if (!_heavySpun || !_heavyFiredAt.IsValid || D._target is null || D._target.Id == _heavyFiredAt)
                return;
            D._action = new ActionIntent(ActionKind.AltFire, FireStyle.Hold, 0, 0);
            _switchHolds++;
        }

        public override void Hands()
        {
            NoteStyle(Item(TFLoadoutSlot.Primary), Item(TFLoadoutSlot.Secondary), Item(TFLoadoutSlot.Melee));
            if (EnemyInReach())
                _heavyEnemySeen = D._now;
            if (D.EnemyInSight())
                _heavyAnyEnemySeen = D._now;
            NoteSighting();
            NoteGun();
            NoteMoves();
            if ((D._self.Conditions & ActorConditions.Taunting) == 0)
                Choose();
            else if (_heavyEatPending)
            {
                // The taunt shows: the Sandvich is being eaten, and comes back only when its meter has filled again.
                (_heavyEatPending, _heavyPressedAt) = (false, new Tick(-1));
                _eats++;
                if (SteakInKit)
                    _steakEats++;
                if (Item(TFLoadoutSlot.Secondary) is { ItemClass: TFHeavyClass.LunchboxClass } eaten)
                    _heavyLunchboxEmptyUntil = D._now + (int)(TFHeavyClass.RefillSeconds(eaten) / D._tick);
            }
            _heavySpun = HoldingMinigun && D._action.Kind is ActionKind.Fire or ActionKind.AltFire;
            // The actor the gun fired at this decide (none when it only spun or was let go): the next decide's switch reads it.
            _heavyFiredAt = HoldingMinigun && D._action.Kind == ActionKind.Fire ? D._look.Actor : ActorId.None;
            if (_heavySpun)
                _spunDecides++;
        }

        /// <summary>The ground the bot covered (a step longer than <see cref="MovedStepMost"/> is a respawn or a teleporter, not walked), and the decides it chased: the harness's measure of how much an archetype moves.</summary>
        private void NoteMoves()
        {
            float step = _heavyHasLast ? D._self.Origin.DistanceTo(_heavyLastAt) : 0f;
            if (step < MovedStepMost)
                _moved += step;
            (_heavyLastAt, _heavyHasLast) = (D._self.Origin, true);
            if (D._leaf == "chase")
                _chaseDecides++;
        }

        /// <summary>A decide's step longer than this is not walked (TF2's fastest run, 520 u/s, covers 47 u a decide).</summary>
        private const float MovedStepMost = 200f;

        /// <summary>
        /// Whether an enemy is in sight within the gun's reach of fire at will: only such a sighting holds the spin. Stock spins
        /// for any enemy seen (tf_bot_behavior.cpp:1284-1291); live on ctf_2fort the Heavies stood spun at 110 u/s for enemies
        /// across the courtyard they could not hurt, and reached the flag 135 s in against the Soldiers' 93 s.
        /// </summary>
        private bool EnemyInReach()
        {
            float reach = TravelHeld ? MathF.Min(Way.FullReach, TFHeavyClass.BandFar) : Way.FullReach;
            foreach (ref readonly ActorFacts f in D._view.Sighted)
            {
                if (!TeamRule.Friends(D._self.Team, f.Team) && D._self.Origin.DistanceTo(f.Origin) <= reach)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// The gun's own state against what the hands asked (review finding 3), by the HUD's <see cref="TFHeavyMeters.Aiming"/>
        /// meter: decides it spun, and of the decides with a target in sight within the reach of fire at will whose last decide
        /// asked for the gun spun, those it was idle at all (the trigger let go long enough for it to wind down).
        /// </summary>
        private void NoteGun()
        {
            float aiming = D.Kit?.Meter(TFHeavyMeters.Aiming) ?? -1f;
            if (aiming < 0f)
                return;
            if (aiming > 0f)
                _aimingDecides++;
            if (!_heavySpun || !D._targetSighted || D._targetDist > Way.FullReach)
                return;
            _wantedSpun++;
            if (aiming <= 0f)
                _wantedIdle++;
        }

        /// <summary>A target newly in sight: counted, and whether the gun was already spun when it showed (the pre-spin's measure).</summary>
        private void NoteSighting()
        {
            KnownActor? now = D._targetSighted ? D._target : null;
            if (now is not null && !ReferenceEquals(now, _heavySightedBefore))
            {
                _sightings++;
                if (_heavySpun)
                    _sightingsSpun++;
                if (D.Kit?.Meter(TFHeavyMeters.Aiming) > 0f)
                    _sightingsAiming++;
            }

            _heavySightedBefore = now;
        }

        private void Choose()
        {
            if (HoldingMinigun)
                _heavyMinigunAmmo = D._self.Reserve;
            if (D.Busy)
                return;
            Senses.TFKitItem? primary = Item(TFLoadoutSlot.Primary), secondary = Item(TFLoadoutSlot.Secondary), melee = Item(TFLoadoutSlot.Melee);
            // A playstyle's change of weapon goes first, over a fire (the Boxer's fists for a Scout he is shooting at).
            if (StyleSwitch(primary, secondary, melee))
                return;
            if (D._action.Kind != ActionKind.None)
                return;
            bool lunchbox = secondary is { ItemClass: TFHeavyClass.LunchboxClass };

            if (_heavyEatPending && Holding(secondary) && lunchbox)
            {
                if (D._self.Reserve > 0 && EatSafe() && (_heavyPressedAt.Value < 0 || Seconds(_heavyPressedAt) < TFHeavyClass.EatPressSeconds))
                {
                    // Pressed each decide till the taunt shows: a voice line may take one decide's press.
                    if (_heavyPressedAt.Value < 0)
                        _heavyPressedAt = D._now;
                    D._action = new ActionIntent(ActionKind.Fire, FireStyle.Tap, 0, ++D._oneShot);
                    D._verdict = "eating";
                    return;
                }

                (_heavyEatPending, _heavyPressedAt) = (false, new Tick(-1));
                if (D._self.Reserve > 0 && !EatSafe())
                {
                    // Called off: an enemy showed while it came out. The Sandvich is still there; it is put away (below).
                    _eatCalledOff++;
                }
                else
                {
                    // Nothing in it yet (its meter fills), or the press never took: not again for a while.
                    _eatMisses++;
                    _heavyLunchboxEmptyUntil = D._now + (int)(TFHeavyClass.LunchboxEmptySeconds / D._tick);
                }
            }
            else if (_heavyEatPending && !Holding(secondary) && Seconds(_heavySelectedAt) > TFHeavyClass.EatSelectSeconds)
            {
                // The game did not take it out (stock will not deploy an empty lunchbox): not asked again for a while.
                _heavyEatPending = false;
                _eatMisses++;
                _heavyLunchboxEmptyUntil = D._now + (int)(TFHeavyClass.LunchboxEmptySeconds / D._tick);
            }

            if (D._now < D._handsAt)
                return;

            if (D._targetSighted && HoldingMinigun && D._self.Reserve <= 0)
            {
                // Dry in a fight: the shotgun when the kit has one, else the fists.
                Senses.TFKitItem? next = secondary is not null && !lunchbox ? secondary : melee;
                if (next is not null)
                {
                    D.Select(next.WeaponKind);
                    _drySwaps++;
                    return;
                }
            }

            if (lunchbox && !Holding(secondary) && !_heavyEatPending && WantsEat(secondary!))
            {
                D.Select(secondary!.WeaponKind);
                (_heavyEatPending, _heavySelectedAt) = (true, D._now);
                return;
            }

            // A playstyle keeps the hands it chose (StyleSwitch): the Fat Scout loads his shotgun, and the spin still holds on a
            // minigun it left in hand, but the Heavy's lull hands never put the minigun back for it.
            bool styled = StyleWant(primary, secondary, melee) is not null;
            if (FatLoads(secondary))
                return;
            if (HoldingMinigun && SpinWanted())
            {
                D._action = new ActionIntent(ActionKind.AltFire, FireStyle.Hold, 0, 0);
                return;
            }

            if (styled)
                return;

            if (lunchbox && Holding(secondary) && !_heavyEatPending)
            {
                // The lunchbox is no weapon: back to the gun at once, fight or not.
                if (primary is not null)
                    D.Select(primary.WeaponKind);
                return;
            }

            D.GeneralHands();
        }

        /// <summary>
        /// Whether the spin is held now: the minigun not low on ammo, the bot not hurrying, and an enemy seen in the last
        /// <see cref="TFHeavyClass.SpinHoldSeconds"/> or a lost target believed within <see cref="TFHeavyClass.PreSpinReach"/>.
        /// </summary>
        private bool SpinWanted()
        {
            if (D._self.Reserve < TFHeavyClass.AmmoLow || Hurrying)
                return false;
            if (Seconds(_heavyEnemySeen) <= Way.SpinHold)
                return true;
            // On the way to the objective the pre-spin reaches no further than the band, as the spin's own reach (review H3).
            float preSpin = TravelHeld ? MathF.Min(Way.PreSpinReach, TFHeavyClass.BandFar) : Way.PreSpinReach;
            return D._target is { } t && !D._targetSighted && D._targetDist <= preSpin
                   && Seconds(t.LastPerceivedTick) <= Way.PreSpinBelief;
        }

        /// <summary>Whether it is quiet enough to eat: nobody seen lately, no target believed near, nothing carried.</summary>
        private bool EatSafe()
            => Seconds(_heavyAnyEnemySeen) >= TFHeavyClass.EatQuietSeconds && !D.Carrying
               && (D._target is null || D._targetDist > TFHeavyClass.EatClearUnits || SteakInKit);

        /// <summary>Whether the lunchbox in the kit is the Steak: eaten for a target believed near (the Boxer's ambush), not away from one.</summary>
        private bool SteakInKit => Item(TFLoadoutSlot.Secondary) is { ItemClass: TFHeavyClass.LunchboxClass } box
                                   && (int)box.Attribute(TFHeavyClass.ModeAttribute, 0f) == TFHeavyClass.ModeSteak;

        /// <summary>Whether the bot takes the lunchbox out to eat: hurt enough for its kind, quiet, and not known empty.</summary>
        private bool WantsEat(Senses.TFKitItem lunchbox)
        {
            int mode = (int)lunchbox.Attribute(TFHeavyClass.ModeAttribute, 0f);
            if (mode == TFHeavyClass.ModeSteak)
                return D._now >= _heavyLunchboxEmptyUntil && WantsSteak();
            if (D._now < _heavyLunchboxEmptyUntil || !EatSafe())
                return false;
            float under = mode is TFHeavyClass.ModeChocolate or TFHeavyClass.ModeFishcake ? TFHeavyClass.ChocolateShare
                          : mode == TFHeavyClass.ModeBanana ? TFHeavyClass.BananaShare : TFHeavyClass.EatShare;
            return D.HealthShare < under;
        }

        /// <summary>
        /// The fight's footwork with the minigun: close on a target past <see cref="TFHeavyClass.BandFar"/>, and never back off
        /// one for being near (the launcher's self-blast rule is not the Heavy's). Another weapon in hand: the general band.
        /// </summary>
        public override bool FightInSight()
        {
            if (StyleFootwork() is { } styled)
                return styled;
            if (!HoldingMinigun)
                return D.FightAtRange();
            // A Siege Heavy closes only on a target past its reach of fire at will: spun, at 44 u/s, it holds inside it.
            float approach = D._targetDist > Way.BandFar ? 0.8f : 0f;
            if (D.Feel.Fight)
                D.FightStep(approach);
            else
                D.Strafe(approach);
            D._verdict = approach > 0f ? "closing" : "holding range";
            return true;
        }

        /// <summary>Stock's threat by class (<see cref="TFHeavyClass.ThreatDanger"/>), by the archetype's factors for a Scout and a target in the air.</summary>
        public override float TargetBonus(KnownActor target, bool sighted, float distance)
        {
            var cls = (TFClass)target.ClassBelieved;
            bool mobile = cls == TFClass.Scout || MathF.Abs(target.LastSeenVel.Z) > GroundedSpeed;
            float factor = (cls == TFClass.Scout ? Way.ScoutFactor : 1f) * (mobile ? Way.MobileFactor : 1f);
            return TFHeavyClass.DangerBonus * TFHeavyClass.ThreatDanger(cls) * factor + CounterBonus(cls);
        }

        /// <summary>A chase after a target out of sight, weighed by the archetype (a Siege Heavy keeps its ground).</summary>
        public override float Weigh(string branch)
        {
            // A drained maximum (the GRU's) is no hurt, and a Boxer under the Steak heals only under 25 % (TFHeavyStyles.cs).
            if (branch == Survive)
                return DrainedFull || SteakHolds ? 0f : 1f;
            if (branch != Fight)
                return 1f;
            // Surrounded, the Fat Scout runs: the fight's footwork (StyleFootwork) is the run, over the walk to the objective.
            if (FatScout && Surrounded && D._targetSighted)
                return TFHeavyClass.FatRunWeight;
            return !D._targetSighted && !D.SightJustLost ? Way.ChaseWeight : 1f;
        }

        /// <summary>The share of its health under which the bot goes to heal: the archetype's.</summary>
        public override float HurtShare => Way.HurtShare;

        /// <summary>The ammo trip: the shared errand (TFDecider.Ammo.cs) under <see cref="TFHeavyClass.AmmoLow"/> rounds of the minigun's pool.</summary>
        public override TFAmmoErrand Ammo => new(TFHeavyClass.AmmoLow, TFHeavyClass.AmmoUtility);

        /// <summary>The minigun's pool as last read with it in hand (-1: not yet read this life).</summary>
        public override int AmmoPool => _heavyMinigunAmmo;

        public override void Died()
        {
            _heavySpun = _heavyEatPending = false;
            _heavyPressedAt = new Tick(-1);
            _heavyMinigunAmmo = -1;
            _heavySightedBefore = null;
            _heavyFiredAt = ActorId.None;
            _heavyHasLast = false;
            Array.Fill(_dryAt, new Tick(-1));
        }

        public override void Count(List<KeyValuePair<string, long>> into)
        {
            into.Add(new("heavy.spun_decides", _spunDecides));
            into.Add(new("heavy.fire_decides", _fireDecides));
            into.Add(new("heavy.burst_decides", _burstDecides));
            into.Add(new("heavy.held_fire", _heldFire));
            into.Add(new("heavy.sightings", _sightings));
            into.Add(new("heavy.sightings_spun", _sightingsSpun));
            into.Add(new("heavy.dry_swaps", _drySwaps));
            into.Add(new("heavy.ammo_trips", D.AmmoTrips));
            into.Add(new("heavy.eats", _eats));
            into.Add(new("heavy.eat_misses", _eatMisses));
            into.Add(new("heavy.eat_called_off", _eatCalledOff));
            into.Add(new("heavy.aiming_decides", _aimingDecides));
            into.Add(new("heavy.sightings_aiming", _sightingsAiming));
            into.Add(new("heavy.wanted_spun", _wantedSpun));
            into.Add(new("heavy.wanted_idle", _wantedIdle));
            into.Add(new("heavy.travel_held", _travelHeld));
            into.Add(new("heavy.travel_hurt_answers", _hurtAnswers));
            into.Add(new("heavy.switch_holds", _switchHolds));
            into.Add(new("heavy.friend_gate_decides", _friendGateDecides));
            into.Add(new("heavy.friend_holds", _friendHolds));
            CountStyles(into);
            CountHolds(into);
            into.Add(new("heavy.chase_decides", _chaseDecides));
            into.Add(new("heavy.fire_range_sum", _fireRange));
            into.Add(new("heavy.moved_u", (long)_moved));
        }
    }
}
