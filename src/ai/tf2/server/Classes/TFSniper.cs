//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using System.Collections.Immutable;
using SourceSharp.Abi;
using SourceSharp.Ai.TF2.Knowledge;
using TF2.Shared;

namespace SourceSharp.Ai.TF2.Trees;

/// <summary>
/// The Sniper's own (plan_bots_teams_tf2 C.3, C.3.1, P7): its play (<see cref="TFDecider.ClassPlay"/>'s members it
/// overrides), its ability rows, its archetypes and whether the composition may field it. The Sniper lane's file:
/// another class's lane never edits it, and it never edits another's.
/// </summary>
public static class TFSniperClass
{
    /// <summary>Whether the composition fields the Sniper (C.4): false until the Sniper lane says its play is ready: until then the composition fields no Sniper (a pin still may).</summary>
    public const bool Ready = false;

    /// <summary>The rifle's scope as a one-shot: the second trigger pressed for two commands, so the rifle toggles once (it re-arms after 0.3 s).</summary>
    public const string Zoom = "sniper_zoom";

    /// <summary>The bow lowered: the second trigger with the first still down for two commands, so the draw is dropped and no arrow goes (stock's LowerBow).</summary>
    public const string BowLower = "sniper_bow_lower";

    /// <summary>
    /// The Sniper's ability rows, appended in its own block of the one table (<see cref="TFClassSpecs.BlockOf"/>): a row
    /// added here moves no other row, so recordings keep their meaning. Add at the end only.
    /// </summary>
    public static ImmutableArray<AbilityRow> Abilities() => [
        new AbilityRow(Zoom, AbilityRun.Buttons, Buttons: (int)InputButtons.Attack2, HoldTicks: 2),
        new AbilityRow(BowLower, AbilityRun.Buttons, Buttons: (int)(InputButtons.Attack | InputButtons.Attack2), HoldTicks: 2),
    ];

    /// <summary>The stock Sniper's archetype (rifle, SMG, Kukri), the pub one with Jarate and the Bushwacka, the one with a Razorback against Spies, and the bow's.</summary>
    public const string Marksman = "Marksman", Jarate = "Jarate", Guarded = "Guarded", Huntsman = "Huntsman";

    /// <summary>
    /// The Sniper's archetypes (C.3.1; the research's ship order A, B, D, C, its weights 40, 30, 10, 10), drawn by the bot's
    /// seed and weight. Each names its primary, its secondary and its melee: the stock Sniper Rifle 14, the Huntsman 56, the SMG
    /// 16, Jarate 58, the Razorback 57, the Kukri 3 (each standing for its reskins: the Huntsman for 1005 and 1092), the Bushwacka
    /// 232 (Jarate's partner: it crits what the jar makes mini-crit).
    /// </summary>
    public static TFArchetypeTable Archetypes() => new(TFClass.Sniper,
    [
        new TFArchetype(Marksman, 40f, [new(TFLoadoutSlot.Primary, [14]), new(TFLoadoutSlot.Secondary, [16]), new(TFLoadoutSlot.Melee, [3])]),
        new TFArchetype(Jarate, 30f, [new(TFLoadoutSlot.Primary, [14]), new(TFLoadoutSlot.Secondary, [58]), new(TFLoadoutSlot.Melee, [232])]),
        new TFArchetype(Guarded, 10f, [new(TFLoadoutSlot.Primary, [14]), new(TFLoadoutSlot.Secondary, [57]), new(TFLoadoutSlot.Melee, [3])]),
        new TFArchetype(Huntsman, 10f, [new(TFLoadoutSlot.Primary, [56]), new(TFLoadoutSlot.Secondary, [58]), new(TFLoadoutSlot.Melee, [3])]),
    ]);

    /// <summary>What the foundation composes: the class, its ready flag, its rows, its archetypes.</summary>
    public static TFClassSpec Spec() => new(TFClass.Sniper, Ready, Abilities(), Archetypes());

    /// <summary>
    /// The least rifle charge (damage points before the ×3 headshot) a headshot needs to kill a body of
    /// <paramref name="maxHealth"/>, overhealed by half when a Medic is seen by it: a shot does max(charge, 50), a headshot
    /// three times that (TFSniperRifleBehaviour.DamageAt, TFDamageLayer's headshot crit), so a 125 needs none, a Soldier's 200
    /// needs 67, a Heavy's 300 needs 100 and an overhealed Heavy the whole 150.
    /// </summary>
    public static float ChargeToKill(int maxHealth, bool medicNear)
    {
        float health = maxHealth * (medicNear ? OverhealGuess : 1f);
        float need = MathF.Ceiling(health / 3f);
        return need <= TFSniperRifleBehaviour.DamageMin ? 0f : MathF.Min(need, TFSniperRifleBehaviour.DamageMax);
    }

    /// <summary>
    /// The index of a watch's first spot (stock's band leads the list, <paramref name="stock"/> long, of <paramref name="n"/>).
    /// A lone Sniper's is drawn by <paramref name="draw"/> (its slot and a coin) among the band, else among the list. With more
    /// Snipers on the team, by the bot's <paramref name="rank"/> among them alone, never by how many it counts: a rank under
    /// the band's length takes the band's spot that far on from the team's <paramref name="coin"/>, a later rank the list past
    /// the band likewise. The coin is the team's (<see cref="TeamCoin"/>: every Sniper of a team draws the same), so two ranks
    /// never meet whatever each counts (review b22 S5: three Snipers and a band of six, slot 2 counting three and slot 5 two,
    /// met one time in six when each rank's spots were strided by its count and picked by a coin of its own), and the band's
    /// first rank does not start at its first spot for every team and objective (review r5-snp2; the r3 review's finding 4:
    /// with one band spot, every Sniper of a team drew it).
    /// </summary>
    public static int FirstSpot(int stock, int n, int draw, int rank, int snipers, int coin = 0)
    {
        if (n <= 0)
            return 0;
        if (snipers <= 1)
            return draw % (stock > 0 ? stock : n);
        if (rank < stock)
            return (rank + coin) % stock;
        int past = n - stock;
        return past <= 0 ? (rank + coin) % n : stock + (rank - stock + coin) % past;
    }

    /// <summary>A teammate Sniper seen this recently, this near a spot on the flat, takes it (<see cref="Takes"/>; ours: two arrivals' slack, half the spots' separation).</summary>
    public const float TakenSeenSeconds = 5f, TakenReach = 96f;

    /// <summary>
    /// Whether a teammate Sniper takes a spot: alive (not <paramref name="dead"/>), seen <paramref name="secondsSinceSeen"/> ago,
    /// no more than <see cref="TakenSeenSeconds"/>, at <paramref name="seenAt"/>, within <see cref="TakenReach"/> of
    /// <paramref name="spot"/> on the flat.
    /// </summary>
    public static bool Takes(bool dead, float secondsSinceSeen, AiVector seenAt, AiVector spot)
        => !dead && secondsSinceSeen <= TakenSeenSeconds
           && (seenAt.X - spot.X) * (seenAt.X - spot.X) + (seenAt.Y - spot.Y) * (seenAt.Y - spot.Y) <= TakenReach * TakenReach;

    /// <summary>
    /// The spot drawn among <paramref name="n"/>, from <paramref name="start"/> on, in stock's order (tf_bot_sniper_lurk.cpp:321-400):
    /// a free spot near, then a free spot anywhere, then any, the last one taken too (stock's doubling up, :381-384); never the
    /// one held (<paramref name="was"/>, unless it is the only one) or one <paramref name="skip"/> rules out. A spot is
    /// <paramref name="far"/> past the near reach and <paramref name="taken"/> where a teammate Sniper stands (stock: a hint
    /// another bot owns). -1 when none is left.
    /// </summary>
    public static int PickSpot(int n, int start, int was, Func<int, bool> skip, Func<int, bool> far, Func<int, bool> taken)
    {
        for (int pass = 0; pass < 3; pass++)
        {
            for (int k = 0; k < n; k++)
            {
                int i = (start + k) % n;
                if ((i == was && n > 1) || skip(i) || (pass == 0 && far(i)) || (pass < 2 && taken(i)))
                    continue;
                return i;
            }
        }

        return -1;
    }

    /// <summary>The first spots of the team's other ranks (every rank under <paramref name="snipers"/> but <paramref name="rank"/>), under the team's <paramref name="coin"/>.</summary>
    public static int[] OthersFirstSpots(int stock, int n, int rank, int snipers, int coin)
        => [.. Enumerable.Range(0, Math.Max(snipers, 0)).Where(r => r != rank).Select(r => FirstSpot(stock, n, 0, r, snipers, coin))];

    /// <summary>
    /// A first draw whose rank's own spot (<paramref name="start"/>) was given up on this level: a spot no other rank's first draw
    /// owns, not the next index, which is the next rank's (review r5-cls round 2, finding 2). -1 when the rank's spot stands, the
    /// bot is a lone Sniper, or no such spot is left (the caller then draws as ever).
    /// </summary>
    public static int FirstDrawPastGivenUp(int stock, int n, int start, int rank, int snipers, int coin, Func<int, bool> skip, Func<int, bool> far,
                                           Func<int, bool> taken)
    {
        if (snipers <= 1 || n <= 0 || !skip(start))
            return -1;
        int[] owned = OthersFirstSpots(stock, n, rank, snipers, coin);
        return PickSpot(n, start, -1, i => skip(i) || Array.IndexOf(owned, i) >= 0, far, taken);
    }

    /// <summary>
    /// The first-spot coin a team's Snipers share (<see cref="FirstSpot"/>), drawn from the team and the spot list's cells, which
    /// each of them works out alike from the level and the watched objective: it rests on nothing one of them knows and another
    /// may not. Never negative.
    /// </summary>
    public static int TeamCoin(int team, ReadOnlySpan<int> cells)
    {
        ulong h = (ulong)(uint)team * 0x9E3779B97F4A7C15UL;
        foreach (int c in cells)
        {
            h ^= (ulong)(uint)c * 0xBF58476D1CE4E5B9UL;
            h = (h << 27 | h >> 37) * 0x94D049BB133111EBUL;
        }

        h ^= h >> 31;
        return (int)(h % 65536UL);
    }

    /// <summary>A body with a Medic beside it is guessed overhealed by this much (ours: stock's overheal is +50 %).</summary>
    public const float OverhealGuess = 1.5f;
}

public sealed partial class TFDecider
{
    /// <summary>
    /// The Sniper's play (the research's §4.3, lane A of the review's split; the aim stays on today's motion model): it goes
    /// to a spot that holds a sight line onto the objective in play (<see cref="TFSniperSpots"/>), scopes there and parks its
    /// aim on the line, charges until a headshot kills the class it sees (<see cref="TFSniperClass.ChargeToKill"/>), leaves
    /// after a kill, when nothing comes, or when hit from range, glances behind now and then, and keeps the scope off anyone
    /// near: the SMG within 750 u, backing off within 400 u, the Kukri within 200 u (stock's tf_bot.cpp:3394-3398,
    /// tf_bot_sniper_attack.cpp:19, tf_bot_sniper_lurk.cpp:117-121). The Jarate archetype throws its jar into a group or
    /// onto a burning teammate; the Guarded one glances behind a third as often.
    /// </summary>
    private sealed partial class SniperPlay(TFDecider d) : ClassPlay(d, TFClass.Sniper)
    {
        /// <summary>Stock's ranges: the SMG within, the retreat within, the melee within and its give-up past.</summary>
        public const float SmgRange = 750f, FleeRange = 400f, MeleeRange = 200f, MeleeGiveUp = 250f;

        /// <summary>How near a spot is reached on the floor (stock's 25 u, tf_bot_sniper_lurk.cpp:161, widened by a cell's slack), and in height.</summary>
        public const float SpotArrive = 48f, SpotArriveHeight = 72f;

        /// <summary>
        /// A walk to a spot on which the bot moves less than this in this long gives the spot up for the level (ours); one that
        /// moves but gets no nearer by it for <see cref="SpotDetourPatience"/> too (a route round, 2fort's stairs, first leads away).
        /// </summary>
        public const float SpotProgressUnits = 64f, SpotWalkPatience = 8f, SpotDetourPatience = 30f;

        /// <summary>A walk not stepped for this long (another branch had the bot) starts its clocks again.</summary>
        public const float WalkGapSeconds = 0.5f;

        /// <summary>A watched objective is held at least this long before another one moves the spots (ours, the code review's C6).</summary>
        public const float WatchHoldSeconds = 15f;

        /// <summary>A teammate within this of an own point being taken is on it (twice the points' 256 u stand).</summary>
        public const float UnattendedReach = 512f;

        /// <summary>No enemy seen this long at a spot: another one (stock's patience, tf_bot_sniper_lurk.cpp:29,39, ×U(0.9,1.1)).</summary>
        public const float BoredSeconds = 10f;

        /// <summary>After a kill the bot leaves within U(2,8) s (ours: the freezecam shows the killer's spot).</summary>
        public const float AfterKillLeast = 2f, AfterKillMost = 8f;

        /// <summary>The headshot's gate is 0.2 s of zoom (TFSniperRifleBehaviour.NoCritAfterZoomTime): waited, plus a decide's slack.</summary>
        public const float ZoomSettleSeconds = 0.3f;

        /// <summary>After a scoped shot the rifle unzooms in 0.5 s and rezooms 0.9 s later: no zoom press over that, or it cancels the rezoom.</summary>
        public const float AfterShotSeconds = 1.6f;

        /// <summary>The least time between two zoom presses: the rifle re-arms after 0.3 s, and the HUD must show the change first.</summary>
        public const float ZoomEverySeconds = 0.5f;

        /// <summary>A glance behind every U(6,14) s at a spot (ours), held this long; the Guarded archetype a third as often.</summary>
        public const float BehindLeast = 6f, BehindMost = 14f, BehindHold = 0.7f, GuardedBehindScale = 1f / 0.3f;

        /// <summary>The parked aim moves to another place on the watched line every U(3,8) s (ours): never jittering, never frozen.</summary>
        public const float ParkLeast = 3f, ParkMost = 8f;

        /// <summary>The class branch's weight: over the points' and the team's (0.5), under a fight in sight and a heal.</summary>
        public const float PlaceWeight = 0.55f;

        /// <summary>A Medic within this of a target is guessed to be overhealing it.</summary>
        public const float MedicNearUnits = 450f;

        /// <summary>An enemy facing the bot this squarely (cos) is aiming at it (stock's 0.8, tf_bot_sniper_attack.cpp:161-226).</summary>
        public const float AimedAtCos = 0.8f;

        /// <summary>Target bonuses over the general score (the research's tiers, ours): a Sniper, a Medic (on the general 0.35), a Demoman, a Heavy; a Scout far off is worth less.</summary>
        public const float SniperBonus = 0.5f, MedicExtra = 0.05f, DemoBonus = 0.25f, HeavyBonus = 0.25f, FarScoutMalus = -0.3f;

        /// <summary>While scoped, the target is held this long over a rival (stock's tf_bot_sniper_choose_target_interval 3 s, tf_bot_vision.cpp:16).</summary>
        public const float HoldTargetSeconds = 3f, HoldTargetBonus = 2f;

        /// <summary>Jarate (archetype B): a group is at least two enemies within the splash of a point 300-1,000 u off; a burning teammate within 600 u.</summary>
        public const float JarSplash = 200f, JarNear = 300f, JarFar = 1000f, JarMateReach = 600f, JarSpeed = 1000f, JarUpSpeed = 200f;

        /// <summary>A throw: the jar's deploy is waited at most this long, aimed this long, and the next not before this.</summary>
        public const float JarDeployMost = 1.5f, JarAimSeconds = 0.25f, JarEverySeconds = 3f;

        /// <summary>
        /// A melee that crits what would mini-crit (the Bushwacka's minicrits_become_crits, items_game 232; the game's
        /// TFDamageModifyRules turns the mini-crit a Jarated or marked victim takes into a crit: 65 to 195). With it, a near enemy
        /// the bot fights is jarred when the jar is ready (within <see cref="CritJarReach"/>, no further than the swing is taken, so
        /// the one soaked is one the bot swings at), and a soaked or marked one in reach is swung at (the melee taken within
        /// <see cref="CritSwingReach"/>, kept to <see cref="CritGiveUp"/>): no long walk to melee. While that jar is out, and for
        /// <see cref="CritJarSoakSeconds"/> after it leaves (its flight at the reach and the soak showing), the bot closes rather
        /// than backs off (the r3 review's finding 3: it backed out of the swing's reach during its own throw).
        /// </summary>
        public const float CritSwingReach = 300f, CritGiveUp = 350f, CritJarReach = CritSwingReach, CritJarSoakSeconds = 0.6f;

        /// <summary>The attribute class of a melee that crits what would mini-crit.</summary>
        public const string MiniCritsBecomeCrits = "minicrits_become_crits";

        /// <summary>A crit swing is counted at most once a club's swing (the Kukri's and the Bushwacka's 0.8 s), and a kill as the melee's within this of one.</summary>
        public const float SwingSeconds = 0.8f, MeleeKillSeconds = 1.5f;

        /// <summary>
        /// An enemy thrown into the air by a blast (a rocket or sticky jumper) is worth this over its class (round2.md §6: a hitscan
        /// class answers a jumper): his arc is gravity's, so the scoped shot leads him along it.
        /// </summary>
        public const float AirborneJumperBonus = 0.3f;

        /// <summary>Stock's aim error (tf_bot_behavior.cpp:36, 0.01 rad), the Sniper's floor until human sessions show a tighter scoped hand.</summary>
        public const float StockErrorFloorDeg = 0.573f;

        private readonly AiRandom _rng = new(d._seed ^ 0x534E_4950UL);
        private int _zoomRow = -2;
        private Tick _readAt = new(-1);

        // The spot.
        private readonly Dictionary<(int, int, int, bool), ImmutableArray<TFSniperSpot>> _spotCache = new();

        // Spots whose walk was given up, kept for the level, not the life (the decider, and this play with it, is made again at a
        // level's start and at a navigation change): a team's ranks are placed by a coin the team shares (TeamCoin), so a rank's
        // spot is the same every life, and one the walk cannot reach would cost every life its give-up (review r5-cls finding 4:
        // cp_granary's two spots 384 u up, walked to for 45 s in every run).
        private readonly HashSet<int> _unreachable = new();
        private Tick _watchSince, _walkSince, _walkMovedAt, _walkLastAt = new(-100000);
        private AiVector _walkAnchor;
        private float _walkBest = float.PositiveInfinity;
        private ImmutableArray<TFSniperSpot> _spots = [];
        private AiVector _spotsFor;
        private bool _spotsAttack, _spotsMade;
        private int _spotPick = -1;

        // What the watch's first spot was drawn by (the rank, and whether the bot knew a team of Snipers: what FirstSpot reads of
        // the count), and whether the bot is still on its way to that first spot.
        private (int Rank, bool Team) _drawnFor;
        private bool _firstDraw;
        private long _firstRedraws;
        private bool _atSpot;
        private Tick _lastEnemyAt, _leaveAt;
        private bool _spotHadTargets;
        private AiVector _park;
        private Tick _parkUntil;
        private Tick _behindAt, _behindUntil;
        private AiVector _behindPoint;
        private bool _boredDrawn;
        private float _bored;

        // The rifle.
        private bool _zoomed;
        private Tick _zoomedAt, _zoomPressAt = new(-100000), _shotAt = new(-100000);
        private Tick _seenKill, _seenAttack;
        private int _reserveSeen = -1;
        private Tick _hurtAt = new(-100000);
        private bool _askedCharged;
        private KnownActor? _held;
        private Tick _heldSince;

        // The jar.
        private int _jarPhase;
        private Tick _jarPhaseAt, _jarNextAt;
        private AiVector _jarAt;
        private readonly List<ActorId> _jarOn = new();
        private bool _jarForCrit;

        // The crit melee.
        private Tick _critSwingAt = new(-100000), _critJarAt = new(-100000);
        // Whom the crit jar went for: the close behind it is for him alone.
        private ActorId _critJarOn = ActorId.None;
        private long _critJars, _critSwings, _meleeKills, _critKills, _critJarCloses;

        // The airborne counter: the scoped aim on a jumper, the shots that went at one, their hits.
        private bool _aimAirborne, _shotAirborne;
        private long _airborneDecides, _airborneShots, _airborneHits;

        // Counters.
        private long _zooms, _rifleShots, _scopedShots, _chargedShots, _relocations, _spotDecides, _aliveDecides, _jarThrows, _behind, _smgPicks, _meleePicks, _smgReloads, _rifleHits;

        private float Seconds(Tick from) => (D._now - from) * D._tick;

        private Tick After(float seconds) => D._now + (int)(seconds / D._tick);

        private int ZoomRow => _zoomRow == -2 ? _zoomRow = D.AbilityRow(TFSniperClass.Zoom) : _zoomRow;

        private int RifleKind => D.Kit is { } kit && kit.TryWielded(TFLoadoutSlot.Primary, out Senses.TFKitItem i) && TFSniperKit.IsRifle(i.ItemClass) ? i.WeaponKind : -1;

        private int SmgKind => D.Kit is { } kit && kit.TryWielded(TFLoadoutSlot.Secondary, out Senses.TFKitItem i) && TFSniperKit.IsSmg(i.ItemClass) ? i.WeaponKind : -1;

        private int JarKind => D.Kit is { } kit && kit.TryWielded(TFLoadoutSlot.Secondary, out Senses.TFKitItem i) && i.ItemClass == TFSniperKit.JarClass ? i.WeaponKind : -1;

        private int MeleeKind => D.Kit is { } kit && kit.TryWielded(TFLoadoutSlot.Melee, out Senses.TFKitItem i) ? i.WeaponKind : -1;

        private bool HoldingRifle => RifleKind >= 0 && D._self.ActiveWeapon == RifleKind;

        /// <summary>Whether the kit's melee crits what would mini-crit (its item's own attribute, as the loadout shows it).</summary>
        private bool MeleeCrits => D.Kit is { } kit && kit.TryWielded(TFLoadoutSlot.Melee, out Senses.TFKitItem i) && i.Attribute(MiniCritsBecomeCrits, 0f) == 1f;

        /// <summary>Whether the target in sight shows what makes a hit on him a mini-crit (the jar's drips, the mark over his head), as his client draws him.</summary>
        private bool TargetSoaked => D._targetSighted && D._target is { } t && D._view.TryActor(t.Id, out ActorFacts f) && (f.Conditions & MiniCritConditions) != 0;

        /// <summary>
        /// A crit jar out for the target (taken out, aimed, thrown), or thrown within <see cref="CritJarSoakSeconds"/>, with the
        /// target still inside the swing's give-up: the bot then closes for the swing that follows.
        /// </summary>
        private bool CritJarPending(float dist)
            => MeleeKind >= 0 && MeleeCrits && dist < CritGiveUp && D._target is { } t && t.Id == _critJarOn
               && ((_jarPhase > 0 && _jarForCrit) || Seconds(_critJarAt) < CritJarSoakSeconds);

        /// <summary>Whether the melee goes to the target now for its crit: a crit melee, the target soaked or marked, in reach.</summary>
        private bool CritSwingWanted(float dist)
            => MeleeKind >= 0 && MeleeCrits && TargetSoaked && (dist < CritSwingReach || (D._self.ActiveWeapon == MeleeKind && dist < CritGiveUp));

        /// <summary>
        /// A jumper a blast threw, in sight (round2.md §6): the hitscan answer to a Soldier or Demoman coming in on a blast, with
        /// the rifle or the SMG in hand, in the shared airborne bonus.
        /// </summary>
        public override float AirborneBonus(KnownActor target, in ActorFacts drawn)
            => HoldingRifle || (SmgKind >= 0 && D._self.ActiveWeapon == SmgKind) ? AirborneJumperBonus : 0f;

        private float Charge => D.Kit?.Meter(TFSniperMeters.Charge, 0f) ?? 0f;

        private float JarMeter => D.Kit?.Meter(TFSniperMeters.Jar, 0f) ?? 0f;

        /// <summary>Whether the bot's own scope is up, as its HUD shows it.</summary>
        public bool Zoomed => _zoomed;

        /// <summary>Whether the bot stands at its spot holding the line.</summary>
        public bool AtSpot => _atSpot;

        /// <summary>The spot the bot goes to or holds, if it has one.</summary>
        public TFSniperSpot? Spot => _spotPick >= 0 && _spotPick < _spots.Length ? _spots[_spotPick] : null;

        public override string Name => "Sniper";

        /// <summary>Spot searches run (a watch not searched before this life), spots given up on the walk, decides given to an unattended objective.</summary>
        public int SpotSearches { get; private set; }

        public int SpotsGivenUp { get; private set; }

        public int YieldedDecides { get; private set; }

        // ------------------------------------------------------------------ the decide's reads

        /// <summary>Once a decide, before the tree's branch is weighed: the HUD's scope, the kill feed's last kill, a hit, the counters.</summary>
        private void Read()
        {
            if (D._now == _readAt)
                return;
            _readAt = D._now;
            _aliveDecides++;
            if (_atSpot)
                _spotDecides++;
            // A shot went when the rifle's own ammunition counter fell, not when the trigger was asked for: the hands hold a fire
            // through the reaction and the flick of first sight (the code review's C1), so an asked shot is asked again until it goes.
            if (HoldingRifle)
            {
                if (_reserveSeen >= 0 && D._self.Reserve < _reserveSeen)
                {
                    (_shotAt, _shotHit, _shotAirborne) = (D._now, false, _aimAirborne);
                    _rifleShots++;
                    if (_aimAirborne)
                        _airborneShots++;
                    if (_zoomed)
                        _scopedShots++;
                    if (_askedCharged)
                        _chargedShots++;
                }

                _reserveSeen = D._self.Reserve;
            }
            else
            {
                _reserveSeen = -1;
            }

            // A rifle shot that hurt someone (the HUD's damage numbers: an enemy's engagement count rose) shortly after it went.
            int engaged = Engagements();
            bool hurtSomeone = engaged > _engagedSeen;
            if (hurtSomeone && !_shotHit && Seconds(_shotAt) <= HitWindowSeconds && HoldingRifle)
            {
                (_shotHit, _rifleHits) = (true, _rifleHits + 1);
                if (_shotAirborne)
                    _airborneHits++;
            }
            _engagedSeen = engaged;

            ReadBow(hurtSomeone);
            bool zoomed = (D.Kit?.Meter(TFSniperMeters.Zoomed, 0f) ?? 0f) >= 0.5f;
            if (zoomed && !_zoomed)
                _zoomedAt = D._now;
            _zoomed = zoomed;
            if (D._targetSighted)
            {
                _lastEnemyAt = D._now;
                if (_atSpot)
                    _spotHadTargets = true;
            }

            // A kill of the bot's own (the kill feed): at a spot, leave it after a short hold.
            if (D._memory.OwnKills.Last != _seenKill)
            {
                _seenKill = D._memory.OwnKills.Last;
                // The kill feed names the bot; the melee in hand, it was the melee's (a crit swing's when one went just now).
                if (D.HoldingMelee)
                {
                    _meleeKills++;
                    if (Seconds(_critSwingAt) <= MeleeKillSeconds)
                        _critKills++;
                }

                if (_atSpot && _leaveAt.Value == 0)
                    _leaveAt = After(AfterKillLeast + _rng.NextFloat() * (AfterKillMost - AfterKillLeast));
            }

            // Hit by someone it does not see (a Sniper's shot, a far rocket), or by a Sniper it sees: off this line at once. The
            // attacker is the one the HUD names (whose damage on the bot rose), not the bot's target (the code review's C7).
            Tick attack = D._memory.Board.LastAttackTick;
            bool hitFrom = HitFromRange(out bool named);
            if (attack != _seenAttack)
            {
                (_seenAttack, _hurtAt) = (attack, D._now);
                bool unseen = named ? hitFrom : !D._targetSighted || D._target is { ClassBelieved: (int)TFClass.Sniper };
                if (_atSpot && unseen)
                    Relocate(near: false);
            }
        }

        private readonly Dictionary<ActorId, float> _takenFrom = new();
        private int _engagedSeen;
        private bool _shotHit;

        /// <summary>A hit is the rifle's when its damage shows within this of the shot (hitscan: the same decide or the next).</summary>
        public const float HitWindowSeconds = 0.3f;

        /// <summary>Scoped, the shot goes with the view this near its point, or nearer for a head that subtends less (ours: the scope's crosshair on the head).</summary>
        public const float ScopedOnAimDeg = 0.6f, HeadRadiusUnits = 6f;

        private int Engagements()
        {
            Blackboard board = D._memory.Board;
            int sum = 0;
            for (int s = 0; s < board.Slots; s++)
                sum += board.Actor(s).TimesEngaged;
            return sum;
        }

        /// <summary>
        /// Whether the attacker whose damage on the bot rose since the last decide is out of sight or a Sniper; <paramref name="named"/>
        /// says whether one rose at all (the HUD names the attacker of a hit: the board's <see cref="KnownActor.DamageTakenFrom"/>).
        /// </summary>
        private bool HitFromRange(out bool named)
        {
            Blackboard board = D._memory.Board;
            bool far = false;
            named = false;
            for (int s = 0; s < board.Slots; s++)
            {
                KnownActor a = board.Actor(s);
                if (!a.Known)
                    continue;
                float was = _takenFrom.GetValueOrDefault(a.Id);
                if (a.DamageTakenFrom > was)
                {
                    named = true;
                    far |= !a.InSight || a.ClassBelieved == (int)TFClass.Sniper;
                }

                if (a.DamageTakenFrom != was)
                    _takenFrom[a.Id] = a.DamageTakenFrom;
            }

            return far;
        }

        // ------------------------------------------------------------------ the place

        /// <summary>The objectives' say: a Sniper with a scoped rifle holds lines rather than runs the objectives; with none (a bow, no kit read) the general play's.</summary>
        public override float Weigh(string branch) => RifleKind < 0 ? 1f : branch switch
        {
            // A remembered enemy is not chased off the line: only one in sight, or just lost, is fought.
            Fight when !D._targetSighted && !D.SightJustLost => 0.4f,
            Fetch or ChaseCarrier or Guard or Escort or Defend => 0.55f,
            PointsBranch or TeamBranch or Course or Search => 0.8f,
            _ => 1f,
        };

        /// <summary>Watches of an own point a Sniper not on offense defends (<c>sniper.defend_watches</c>).</summary>
        private long _defendWatches;

        public override float PlaceUtility()
        {
            Read();
            return RifleKind < 0 || SpotNow() is null ? 0f : PlaceWeight;
        }

        /// <summary>The objective the Sniper watches: an own point to defend when not on offense, the point in play, the middle between the flags, else the enemy's spawn.</summary>
        private bool Watched(out AiVector watch, out bool attack)
        {
            attack = D.Role == TFTeamRole.Attack;
            // Stock's GetMyControlPoint for a Sniper not on offense (tf_bot.cpp:1988-1996, review N4): a point to defend
            // comes first, drawn from those the enemy may take (SelectPointToDefend), and the lurk is about it
            // (tf_bot_sniper_lurk.cpp:469).
            if (D._onPoints && !D.OnOffense && D.NextOwnPoint() is { } own)
            {
                (watch, attack) = (own.Position, false);
                _defendWatches++;
                return true;
            }

            if (D._onPoints && D._pointsGoal is { } goal)
            {
                (watch, attack) = (goal.Position, !D._pointsGoalOwn);
                return true;
            }

            // CTF has no stock goal (tf_bot.cpp:2321-2325). The flags lie deep in the bases, past the reach of a line, so the
            // line is the middle the carriers must cross (2fort's bridge), held from the team's own side in either role: the
            // middle of the flags' homes, which do not move when a flag is carried or dropped (the code review's C2).
            if (FlagHomes(out AiVector ourHome, out AiVector theirHome))
            {
                (watch, attack) = ((ourHome + theirHome) * 0.5f, true);
                return true;
            }

            foreach (TeamSpawn s in D._map.TeamSpawns)
            {
                if (TeamRule.IsGameTeam(s.Team) && s.Team != D._self.Team)
                {
                    watch = s.Position;
                    return true;
                }
            }

            watch = default;
            return false;
        }

        private readonly Dictionary<int, AiVector> _flagHomes = new();

        /// <summary>
        /// The homes of the bot's flag and the enemy's: where the HUD last showed each at home, else its team's capture zone
        /// (a flag's home stands by it); false outside CTF.
        /// </summary>
        private bool FlagHomes(out AiVector ours, out AiVector theirs)
        {
            ours = theirs = default;
            if (D._view.Objectives is not { } all)
                return false;
            int enemy = -1;
            foreach (Objective o in all.All)
            {
                if (o.Kind != ObjectiveKind.Carry)
                    continue;
                if (o.State == ObjectiveState.Home)
                    _flagHomes[o.OwnerTeam] = o.Position;
                if (o.OwnerTeam != D._self.Team && TeamRule.IsGameTeam(o.OwnerTeam))
                    enemy = o.OwnerTeam;
            }

            return enemy >= 0 && HomeOf(all, D._self.Team, out ours) && HomeOf(all, enemy, out theirs);
        }

        private bool HomeOf(ObjectiveKnowledge all, int team, out AiVector home)
        {
            if (_flagHomes.TryGetValue(team, out home))
                return true;
            foreach (Objective o in all.All)
            {
                if (o.Kind == ObjectiveKind.Deliver && o.OwnerTeam == team)
                {
                    home = o.Position;
                    return true;
                }
            }

            return false;
        }

        private AiVector OwnSpawn()
        {
            AiVector sum = default;
            int n = 0;
            foreach (TeamSpawn s in D._map.TeamSpawns)
            {
                if (s.Team == D._self.Team)
                    (sum, n) = (sum + s.Position, n + 1);
            }

            return n > 0 ? sum * (1f / n) : D._self.Origin;
        }

        /// <summary>The spot to hold now: the spots onto the watched objective, worked out again when it moves; one drawn by the bot's slot.</summary>
        private TFSniperSpot? SpotNow()
        {
            if (!Watched(out AiVector watch, out bool attack))
                return null;
            bool moved = !_spotsMade || attack != _spotsAttack || watch.DistanceTo(_spotsFor) > 256f;
            // A watch is held a while (the code review's C6): an enemy seen on an own point flips the points' goal and back, and
            // each flip used to throw the spot away.
            if (moved && (!_spotsMade || Seconds(_watchSince) >= WatchHoldSeconds))
            {
                var key = ((int)MathF.Round(watch.X / 128f), (int)MathF.Round(watch.Y / 128f), (int)MathF.Round(watch.Z / 128f), attack);
                if (!_spotCache.TryGetValue(key, out ImmutableArray<TFSniperSpot> spots))
                {
                    int other = D._self.Team == (int)TFTeam.Red ? (int)TFTeam.Blue : (int)TFTeam.Red;
                    spots = TFSniperSpots.Find(D._graph, D._memory.World.Sight, D._memory.World.Chokes?.Map, watch, OwnSpawn(), attack,
                                               at => D.InEnemyRoom(at, other), D._self.Origin);
                    _spotCache[key] = spots;
                    SpotSearches++;
                }

                (_spots, _spotsFor, _spotsAttack, _spotsMade, _watchSince) = (spots, watch, attack, true, D._now);
                _spotPick = -1;
                PickSpot(near: null);
                _atSpot = false;
                _leaveAt = default;
            }
            else if (_firstDraw && DrawnBy() != _drawnFor)
            {
                // The team's Snipers changed before this one reached its first spot (a teammate joined, or his row or his body
                // showed his class): the first spot is drawn again for them. At a map's first spawn every Sniper draws before the
                // scoreboard tells it of the others (live: each redrew at least once in every run), and one that kept such a
                // draw met a teammate's ranked spot (cp_granary, three Snipers a team: 1 of 24 teams at 87da5e9965).
                _spotPick = -1;
                PickSpot(near: null);
                _firstRedraws++;
            }

            return Spot;
        }

        /// <summary>Another spot: one within 500 u of this one when this one had targets (stock's tf_bot_sniper_lurk.cpp:321-347), else any other.</summary>
        private void Relocate(bool near)
        {
            _atSpot = false;
            _leaveAt = default;
            if (Spot is not { } was)
                return;
            PickSpot(near ? was.At : null);
            _relocations++;
        }

        /// <summary>
        /// Draws the spot to go to: another than the one held, not one given up on this level, within 500 u of <paramref name="near"/>
        /// when it is given and one is; the first draw of a watch by <see cref="TFSniperClass.FirstSpot"/>, so a team's Snipers start apart.
        /// </summary>
        private void PickSpot(AiVector? near)
        {
            int was = _spotPick, best = -1, n = _spots.Length, stock = 0;
            foreach (TFSniperSpot s in _spots)
                stock += s.StockBand ? 1 : 0;
            int start;
            Func<int, bool> skip = i => _unreachable.Contains(_spots[i].Cell);
            Func<int, bool> far = i => near is { } at && _spots[i].At.DistanceTo(at) > 500f, taken = i => Taken(_spots[i].At);
            best = -1;
            if (was < 0)
            {
                (int rank, int snipers) = TeamSnipers();
                _drawnFor = (rank, snipers > 1);
                int draw = D._bot.Slot + _rng.NextInt(2), coin = snipers > 1 ? TeamCoin() : 0;
                start = TFSniperClass.FirstSpot(stock, n, draw, rank, snipers, coin);
                best = TFSniperClass.FirstDrawPastGivenUp(stock, n, start, rank, snipers, coin, skip, far, taken);
            }
            else
            {
                start = _rng.NextInt(Math.Max(1, n));
            }

            _firstDraw = was < 0;

            if (best < 0)
                best = TFSniperClass.PickSpot(n, start, was, skip, far, taken);
            _spotPick = best;
            (_walkBest, _walkSince, _walkMovedAt, _walkAnchor) = (float.PositiveInfinity, D._now, D._now, D._self.Origin);
        }

        /// <summary>
        /// Whether a teammate Sniper stands at <paramref name="spot"/>: one alive, seen in the last <see cref="TFSniperClass.TakenSeenSeconds"/>
        /// within <see cref="TFSniperClass.TakenReach"/> of it on the flat (<see cref="TFSniperClass.Takes"/>). Stock skips a hint another bot owns; ours has no owner to read, so
        /// a teammate seen holding the spot is what takes it (live: a relocation drew the spot a teammate held, the most of the
        /// shared spots in r5cls's batch).
        /// </summary>
        private bool Taken(AiVector spot)
        {
            Blackboard board = D._memory.Board;
            for (int s = 0; s < board.Slots; s++)
            {
                KnownActor a = board.Actor(s);
                if (!a.Known || a.Id == D._bot || !D._memory.IsFriend(a) || a.ClassBelieved != (int)TFClass.Sniper || !a.EverSeen)
                    continue;
                if (TFSniperClass.Takes(a.Dead, Seconds(a.LastSeenTick), a.LastSeenPos, spot))
                    return true;
            }

            return false;
        }

        /// <summary>What <see cref="TFSniperClass.FirstSpot"/> reads of the team's Snipers: the bot's rank, and whether it knows a team of them.</summary>
        private (int Rank, bool Team) DrawnBy()
        {
            (int rank, int snipers) = TeamSnipers();
            return (rank, snipers > 1);
        }

        /// <summary>The team's first-spot coin over the spot list (<see cref="TFSniperClass.TeamCoin"/>).</summary>
        private int TeamCoin()
        {
            Span<int> cells = stackalloc int[_spots.Length];
            for (int i = 0; i < cells.Length; i++)
                cells[i] = _spots[i].Cell;
            return TFSniperClass.TeamCoin(D._self.Team, cells);
        }

        /// <summary>
        /// The bot's rank among its team's Snipers by slot, and how many there are: itself and each teammate it has drawn as a
        /// Sniper or whose scoreboard row shows one (<see cref="KnownActor.ClassBelieved"/>; the tap tells a teammate's class).
        /// </summary>
        private (int Rank, int Snipers) TeamSnipers()
        {
            Blackboard board = D._memory.Board;
            int rank = 0, snipers = 1;
            for (int s = 0; s < board.Slots; s++)
            {
                KnownActor a = board.Actor(s);
                if (!a.Known || a.Id == D._bot || !D._memory.IsFriend(a) || a.ClassBelieved != (int)TFClass.Sniper)
                    continue;
                snipers++;
                if (a.Id.Slot < D._bot.Slot)
                    rank++;
            }

            return (rank, snipers);
        }

        /// <summary>Whether the spot is reached: within a cell's slack of it on the floor, and on its floor (the follower's own arrival is 16 u flat).</summary>
        private bool Reached(AiVector at)
        {
            AiVector me = D._self.Origin;
            float flat = MathF.Sqrt((me.X - at.X) * (me.X - at.X) + (me.Y - at.Y) * (me.Y - at.Y));
            return flat <= SpotArrive && MathF.Abs(me.Z - at.Z) <= SpotArriveHeight;
        }

        /// <summary>
        /// The class branch gives way to an objective nobody else is on (the code review's C5): the bot is the last of its team
        /// alive it knows of, or an own point is being taken and no teammate it knows the place of stands within reach of it.
        /// </summary>
        private bool ObjectiveUnattended()
        {
            if (!D._onPoints || D._pointsGoal is not { } goal)
                return false;
            Blackboard board = D._memory.Board;
            int alive = 0, near = 0;
            for (int s = 0; s < board.Slots; s++)
            {
                KnownActor a = board.Actor(s);
                if (!a.Known || a.Dead || a.Id == D._bot || !D._memory.IsFriend(a))
                    continue;
                alive++;
                AiVector? at = D._view.TryActor(a.Id, out ActorFacts drawn) ? drawn.Origin : a.EverSeen ? a.LastSeenPos : null;
                if (at is { } p && p.DistanceTo(goal.Position) <= UnattendedReach)
                    near++;
            }

            return alive == 0 || (D._pointsGoalOwn && goal.State == ObjectiveState.Capturing && near == 0);
        }

        public override bool GoPlace()
        {
            if (Spot is not { } spot)
                return false;
            if (ObjectiveUnattended())
            {
                // Nobody else to take or hold it: onto the point, as the points branch goes.
                _atSpot = false;
                YieldedDecides++;
                return D.GoPoints();
            }

            // Moved off the spot (a heal, a knock-back, a respawn without a death): it is not held until it is reached again.
            if (_atSpot && !Reached(spot.At) && D._self.Origin.DistanceTo(spot.At) > SpotArrive * 2f)
                _atSpot = false;
            if (!_atSpot && !Reached(spot.At))
            {
                // A walk that gets no nearer for a while gives the spot up for the level (the code review's C4). The walk's clocks
                // run only while it walks: back from a fight or a heal, they start again, or the fight's time counted as a stall.
                float d = D._self.Origin.DistanceTo(spot.At);
                // A walk held by the round (frozen, or a setup on the HUD: the gates shut) is no walk: its clocks start when it is let go,
                // so nothing is given up, nor kept for the level, behind a shut gate (review r5-cls round 2, finding 2).
                if (Seconds(_walkLastAt) > WalkGapSeconds || D.RoundHeld)
                    (_walkBest, _walkSince, _walkMovedAt, _walkAnchor) = (d, D._now, D._now, D._self.Origin);
                _walkLastAt = D._now;
                if (d < _walkBest - SpotProgressUnits)
                    (_walkBest, _walkSince) = (d, D._now);
                if (D._self.Origin.DistanceTo(_walkAnchor) >= SpotProgressUnits)
                    (_walkAnchor, _walkMovedAt) = (D._self.Origin, D._now);
                // Given up on a stall (the bot does not move: the code review's C4), or on a detour that never comes nearer.
                if (Seconds(_walkMovedAt) > SpotWalkPatience || Seconds(_walkSince) > SpotDetourPatience)
                {
                    _unreachable.Add(spot.Cell);
                    // Never every spot: with all of them given up, the level's memory starts again.
                    if (_spots.All(x => _unreachable.Contains(x.Cell)))
                        _unreachable.Clear();
                    SpotsGivenUp++;
                    Relocate(near: false);
                    if (Spot is not { } next)
                        return false;
                    spot = next;
                }

                D.GoTo(spot.At, MoveSpeed.Run);
                D._verdict = "to a sniper spot";
                return true;
            }

            if (!_atSpot)
            {
                (_atSpot, _lastEnemyAt, _spotHadTargets, _boredDrawn) = (true, D._now, false, false);
                // Arrived: the first draw is over, and a teammate Sniper's coming or going no longer moves the bot off its spot
                // (review r5-cls finding 10: a heal or a knock-back that took it off left the redraw armed for the life).
                _firstDraw = false;
                (_park, _parkUntil, _behindAt) = (spot.Watch, D._now, After(BehindDelay()));
            }

            if (!_boredDrawn)
                (_bored, _boredDrawn) = (BoredSeconds * (0.9f + 0.2f * _rng.NextFloat()), true);
            if ((_leaveAt.Value > 0 && D._now >= _leaveAt) || Seconds(_lastEnemyAt) > _bored)
            {
                Relocate(near: _spotHadTargets);
                D.GoTo(Spot?.At ?? spot.At, MoveSpeed.Run);
                D._verdict = "leaving the spot";
                return true;
            }

            D._move = MoveIntent.Hold;
            HoldLook(spot);
            D._verdict = "holding a sight line";
            return true;
        }

        private float BehindDelay()
            => (BehindLeast + _rng.NextFloat() * (BehindMost - BehindLeast)) * (Archetype == TFSniperClass.Guarded ? GuardedBehindScale : 1f);

        private bool Glancing => D._now < _behindUntil;

        /// <summary>At the spot: the aim parked on the watched line at a body's height, moved now and then; a glance behind every so often.</summary>
        private void HoldLook(TFSniperSpot spot)
        {
            float body = TFKnowledge.AimHeight(AimPoint.Body, TFClass.Undefined).Standing;
            if (D._now >= _behindAt && !Glancing)
            {
                AiVector away = D._self.Origin - (spot.Watch - D._self.Origin).Normalised() * 400f;
                (_behindPoint, _behindUntil, _behindAt) = (new AiVector(away.X, away.Y, D._self.Origin.Z + body), After(BehindHold), After(BehindHold + BehindDelay()));
                _behind++;
            }

            if (Glancing)
            {
                D._look = new LookIntent(LookKind.Glance, _behindPoint, ActorId.None, AimPoint.Body, 0f, 0);
                return;
            }

            if (D._now >= _parkUntil)
            {
                // A place on the watched line's width: the watch itself, or beside it.
                AiVector to = spot.Watch - spot.At;
                AiVector across = new AiVector(-to.Y, to.X, 0f).Normalised();
                _park = spot.Watch + across * ((_rng.NextFloat() * 2f - 1f) * 160f);
                _parkUntil = After(ParkLeast + _rng.NextFloat() * (ParkMost - ParkLeast));
            }

            D._look = new LookIntent(LookKind.Point, new AiVector(_park.X, _park.Y, _park.Z + body), ActorId.None, AimPoint.Body, 0f, 0);
        }

        // ------------------------------------------------------------------ the fight

        public override float TargetBonus(KnownActor target, bool sighted, float distance)
        {
            if (BowKind >= 0)
                return BowBonus(target);
            float bonus = target.ClassBelieved switch
            {
                (int)TFClass.Sniper => SniperBonus,
                (int)TFClass.Medic => MedicExtra,
                (int)TFClass.Demoman => DemoBonus,
                (int)TFClass.HeavyWeapons => HeavyBonus,
                (int)TFClass.Scout when distance > SmgRange => FarScoutMalus,
                _ => 0f,
            };

            // Scoped, the target is not swapped for a slightly better one inside its hold, unless the bot was just hit.
            if (_zoomed && sighted && ReferenceEquals(target, _held) && Seconds(_heldSince) < HoldTargetSeconds && Seconds(_hurtAt) > 0.5f)
                bonus += HoldTargetBonus;
            return bonus;
        }

        public override bool FightInSight()
        {
            float dist = D._targetDist;
            // A drawn bow is not put away for the swing (WantedWithBow keeps it), so the feet stay the draw's.
            if (!BowDrawn && CritSwingWanted(dist))
            {
                // The soaked target in reach: in for the crit swing, the melee out or coming out (never backing off from it).
                if (D.HoldingMelee)
                    return D.FightAtRange();
                if (D.Feel.Fight)
                    D.FightStep(0.8f);
                else
                    D.Strafe(0.8f);
                D._verdict = "closing for a crit swing";
                return true;
            }

            if (D.HoldingMelee && dist < MeleeGiveUp)
                return D.FightAtRange();
            if (HoldingBow && BowDrawn)
                return BowFootwork();
            // Behind a crit jar the feet close, with the bow back in hand too (a Huntsman with the Bushwacka backed off at the
            // bow's -0.6 during the jar's flight: review r5-snp2 section 2.2).
            if (CritJarPending(dist))
            {
                // The jar out for the crit, or just thrown: in toward the swing's reach, not out of it.
                if (D.Feel.Fight)
                    D.FightStep(0.8f);
                else
                    D.Strafe(0.8f);
                _critJarCloses++;
                D._verdict = "closing behind a crit jar";
                return true;
            }

            if (HoldingBow)
                return BowFootwork();

            if (dist < FleeRange)
            {
                // Too near to scope: back off to cover, fighting with what is in hand.
                if (D.Feel.Fight)
                    D.LoadInCover();
                else
                    D.Strafe(-0.8f);
                D._verdict = "backing off (too near)";
                return true;
            }

            if (HoldingRifle)
            {
                // A rifle is held still: scoped walking is a crawl and spoils the aim.
                D._move = MoveIntent.Hold;
                D._verdict = _zoomed ? "scoped" : "taking aim";
                return true;
            }

            return D.FightAtRange();
        }

        public override void Engage()
        {
            Read();
            if (_jarPhase > 0)
            {
                JarEngage();
                return;
            }

            if (HoldingBow)
            {
                BowEngage();
                return;
            }

            // The jar out of its own throw (a deploy still under way): nothing fires it; the hands take the primary back.
            if (JarKind >= 0 && D._self.ActiveWeapon == JarKind)
                return;

            _aimAirborne = false;
            if (!HoldingRifle)
            {
                D.GeneralEngage();
                if (D.HoldingMelee && D._action.Kind == ActionKind.Fire && MeleeCrits && TargetSoaked && Seconds(_critSwingAt) >= SwingSeconds)
                    (_critSwingAt, _critSwings) = (D._now, _critSwings + 1);
                return;
            }

            if (!D._targetSighted || D._target is not { } target)
                return;
            if (!ReferenceEquals(target, _held))
                (_held, _heldSince) = (target, D._now);
            int cls = target.ClassBelieved;
            bool drawn = D._view.TryActor(target.Id, out ActorFacts f);
            if (drawn)
                cls = f.Class;
            bool crouched = drawn && (f.Activity & ActorActivity.Crouched) != 0;
            // The head scoped, the body unscoped; the error is today's, never under stock's 0.01 rad (§4.7's floor).
            AimPoint point = _zoomed ? AimPoint.Head : AimPoint.Body;
            float z = point == AimPoint.Head ? HeadZ(target.Id, cls, crouched)
                : D._targetPos.Z + TFKnowledge.AimHeight(point, TFClass.Undefined).At(crouched);
            var aim = new AiVector(D._targetPos.X, D._targetPos.Y, z);
            AiVector error = D.AimError(aim, feet: false);
            float size = D.AimErrorNow;
            if (size > 0f && size < StockErrorFloorDeg)
                error *= StockErrorFloorDeg / size;
            // Scoped, the look leads a moving target by the view's own lag behind its point (the tracking lag and a decide), as a
            // player tracks a crosser ahead of his crosshair, by the bot's lead skill, so the lagging view stands on him; the shot
            // waits for the view on the point he is at (the review's M4: on the led point the view was always behind, and on a
            // walking crosser the shot never went).
            // A blast jumper's arc is gravity's (round2.md §6): led along it, his rise or fall and the pull over the lag, not the floor's walk.
            float lag = D._p.TrackingLagMs / 1000f + DecideSchedule.Period * D._tick;
            _aimAirborne = drawn && (f.Conditions & ActorConditions.BlastAirborne) != 0;
            if (_aimAirborne)
                _airborneDecides++;
            AiVector lead = !_zoomed ? default
                : _aimAirborne ? (D._targetVel * lag + new AiVector(0f, 0f, -0.5f * TFKnowledge.Gravity * lag * lag)) * D.LeadNow
                : new AiVector(D._targetVel.X, D._targetVel.Y, 0f) * (lag * D.LeadNow);
            D._look = new LookIntent(LookKind.Actor, aim + error + lead, target.Id, point, 0f, 0);

            if (!_zoomed)
            {
                // Unscoped (no SMG in the kit, someone near): the rifle's body shot.
                if (D._targetDist < SmgRange && Seconds(_shotAt) > AfterShotSeconds)
                    Fire(charged: false);
                return;
            }

            if (Seconds(_zoomedAt) < ZoomSettleSeconds || Seconds(_shotAt) < AfterShotSeconds)
                return;
            float need = TFSniperClass.ChargeToKill(MaxHealthOf(cls), MedicNear(target.Id, D._targetPos));
            // The shot waits for the crosshair on its point: a view still turning onto the head is a miss (the eye's own wait
            // lets a shot go 70 % through a flick).
            float onAim = MathF.Max(ScopedOnAimDeg, MathF.Atan2(HeadRadiusUnits, MathF.Max(1f, D._targetDist)) * (180f / MathF.PI));
            if ((Charge >= need || (drawn && AimsAtMe(in f))) && OffAim(D.OwnEye, aim + error) <= onAim)
                Fire(charged: need > 0f);
        }

        private AimHeightHold? _headHold;
        private ActorId _headOf;
        private Tick _headAt;

        /// <summary>
        /// The world height of the target's head, held as the body's aim is (AimHeightHold, the code review's H4): a crouch-peek is
        /// re-aimed at after the bot's reaction, not followed the decide it is drawn.
        /// </summary>
        private float HeadZ(ActorId target, int cls, bool crouched)
        {
            _headHold ??= new AimHeightHold(new AiRandom(D._seed ^ 0x534E_4844UL));
            bool fresh = target != _headOf || D._now - _headAt > DecideSchedule.Period;
            (_headOf, _headAt) = (target, D._now);
            return _headHold.Hold(fresh, sighted: true, D._targetPos.Z, TFKnowledge.AimHeight(AimPoint.Head, (TFClass)cls), crouched, rise: 0f,
                                  D._streaks.ReAimSeconds(in D._p), D._p.FlickOvershootPct, D._targetDist, DecideSchedule.Period * D._tick);
        }

        /// <summary>Asks for a rifle shot this decide; it is counted, and the next one waited for, when the HUD shows it went (<see cref="Read"/>).</summary>
        private void Fire(bool charged)
        {
            D._action = new ActionIntent(ActionKind.Fire, FireStyle.Tap, 0, 0);
            D.Shots++;
            _askedCharged = charged;
        }

        /// <summary>The class's spawn health from the class table (never the target's own number: a player is not shown it).</summary>
        private int MaxHealthOf(int cls)
        {
            foreach (TFClassFacts c in D._classes)
            {
                if ((int)c.Class == cls && c.MaxHealth > 0)
                    return c.MaxHealth;
            }

            return SoldierHealth;
        }

        /// <summary>Whether an enemy Medic is seen within <see cref="MedicNearUnits"/> of the target.</summary>
        private bool MedicNear(ActorId target, AiVector at)
        {
            foreach (ref readonly ActorFacts a in D._view.Sighted)
            {
                if (a.Id != target && a.Class == (int)TFClass.Medic && !TeamRule.Friends(D._self.Team, a.Team) && a.Origin.DistanceTo(at) <= MedicNearUnits)
                    return true;
            }

            return false;
        }

        /// <summary>Whether a sighted enemy Sniper's facing points at the bot: cos over <see cref="AimedAtCos"/>.</summary>
        private bool AimsAtMe(in ActorFacts f) => f.Class == (int)TFClass.Sniper && FacingCos(in f, D._self.Origin) > AimedAtCos;

        private static float FacingCos(in ActorFacts f, AiVector at)
        {
            float yaw = f.Facing.Yaw * (MathF.PI / 180f), pitch = f.Facing.Pitch * (MathF.PI / 180f);
            var forward = new AiVector(MathF.Cos(pitch) * MathF.Cos(yaw), MathF.Cos(pitch) * MathF.Sin(yaw), -MathF.Sin(pitch));
            AiVector to = (at - f.Origin).Normalised();
            return forward.X * to.X + forward.Y * to.Y + forward.Z * to.Z;
        }

        // ------------------------------------------------------------------ the hands and the scope

        public override void Hands()
        {
            // A fire with the wrong weapon for the range gives way to the change (a rifle shot at 150 u, an SMG at 1,200 u).
            if (_jarPhase > 0 || D._action.Kind is not (ActionKind.None or ActionKind.Fire) || D._now < D._handsAt)
                return;
            int want = WantedWeapon();
            if (D._action.Kind == ActionKind.Fire && (want < 0 || want == D._self.ActiveWeapon))
                return;
            if (want < 0)
            {
                D.GeneralHands();
                return;
            }

            if (D._self.ActiveWeapon == want)
                return;
            // In a lull the SMG in hand is filled before the rifle comes back (the code review's C10): its clip shows only while held.
            if (!D._targetSighted && !D.SightJustLost && D._self.ActiveWeapon == SmgKind && SmgKind >= 0 && D.HeldFacts(out WeaponFacts smg)
                && smg.HasClip && D._self.Clip < smg.ClipSize && D._self.Reserve > 0)
            {
                if ((D._self.Flags & SelfFlags.Reloading) == 0)
                {
                    D._action = new ActionIntent(ActionKind.Reload, FireStyle.Tap, 0, ++D._oneShot);
                    D._handsAt = D._now + (int)(SwitchSeconds / D._tick);
                    _smgReloads++;
                }

                return;
            }

            if (want == SmgKind)
                _smgPicks++;
            else if (want == MeleeKind)
                _meleePicks++;
            D.Select(want);
        }

        /// <summary>The weapon for now: the Kukri within 200 u (kept to 250), the SMG within 750 u, else the rifle; in a lull the rifle.</summary>
        private int WantedWeapon()
        {
            int rifle = RifleKind;
            if (rifle < 0)
                return BowKind is >= 0 and var bow ? WantedWithBow(bow) : -1;
            if (!D._targetSighted)
                return D.SightJustLost ? D._self.ActiveWeapon : rifle;
            float dist = D._targetDist;
            int melee = MeleeKind, smg = SmgKind;
            if (CritSwingWanted(dist))
                return melee;
            if (melee >= 0 && (dist < MeleeRange || (D._self.ActiveWeapon == melee && dist < MeleeGiveUp)))
                return melee;
            if (dist < SmgRange)
                return smg >= 0 ? smg : rifle;
            return rifle;
        }

        /// <summary>
        /// With the bow (the review's H1): the Kukri within 200 u (kept to 250), else the bow, whatever its clip (an arrow nocks
        /// itself a second after the loose); never the jar here, which goes only by its own rule (<see cref="JarOneShot"/>).
        /// </summary>
        private int WantedWithBow(int bow)
        {
            if (!D._targetSighted)
                return D.SightJustLost && D._self.ActiveWeapon != JarKind ? D._self.ActiveWeapon : bow;
            int melee = MeleeKind;
            float dist = D._targetDist;
            if (!BowDrawn && CritSwingWanted(dist))
                return melee;
            if (melee >= 0 && !BowDrawn && (dist < MeleeRange || (D._self.ActiveWeapon == melee && dist < MeleeGiveUp)))
                return melee;
            return bow;
        }

        /// <summary>Whether the scope should be up: the rifle in hand, on the ground, held still at a spot or on a far target; never with anyone near or on the move.</summary>
        private bool WantZoom()
        {
            if (!HoldingRifle || _jarPhase > 0 || Glancing || (D._self.Flags & SelfFlags.Grounded) == 0)
                return false;
            // A far target is scoped only standing still: a walk to the spot keeps the scope down, or it crawls there at 80 u/s
            // (the code review's C9).
            if (D._targetSighted)
                return D._targetDist >= SmgRange && D._move.Kind == MoveKind.Hold;
            if (D.SightJustLost)
                return _zoomed;
            return _atSpot;
        }

        public override void OneShots()
        {
            // A drawn bow is not put away for the jar: the draw would be lost.
            if (BowDrawn ? BowOneShot() : JarOneShot())
                return;
            bool want = WantZoom();
            if (want == _zoomed || ZoomRow < 0 || Seconds(_zoomPressAt) < ZoomEverySeconds || Seconds(_shotAt) < AfterShotSeconds)
                return;
            D._action = new ActionIntent(ActionKind.Ability, FireStyle.Tap, AbilityCall.Pack(ZoomRow, 0), ++D._oneShot);
            _zoomPressAt = D._now;
            if (want)
                _zooms++;
        }

        // ------------------------------------------------------------------ the jar (archetype B)

        /// <summary>
        /// Jarate (§4.4 B): with the jar's meter full, a throw at the middle of two or more enemies within the splash of a
        /// point 300-1,000 u off, or at a burning teammate within 600 u (it puts him out). Never at a Pyro facing the bot
        /// (the airblast sends it back). The jar is taken out, aimed up its arc, thrown once, and the hands go back.
        /// </summary>
        private bool JarOneShot()
        {
            int jar = JarKind;
            if (jar < 0)
            {
                _jarPhase = 0;
                return false;
            }

            switch (_jarPhase)
            {
                case 0:
                    if (D._now < _jarNextAt || JarMeter < 1f || D._now < D._handsAt || !JarTarget(out _jarAt))
                        return false;
                    D.Select(jar);
                    (_jarPhase, _jarPhaseAt) = (1, D._now);
                    JarEngage();
                    return true;
                case 1:
                    if (D._self.ActiveWeapon != jar)
                    {
                        if (Seconds(_jarPhaseAt) > JarDeployMost)
                            EndJar();
                        return false;
                    }

                    (_jarPhase, _jarPhaseAt) = (2, D._now);
                    return false;
                case 2:
                    if (Seconds(_jarPhaseAt) < JarAimSeconds)
                        return false;
                    D._action = new ActionIntent(ActionKind.Fire, FireStyle.Tap, 0, 0);
                    _jarThrows++;
                    if (_jarForCrit)
                        (_critJars, _critJarAt) = (_critJars + 1, D._now);
                    (_jarPhase, _jarPhaseAt) = (3, D._now);
                    return true;
                default:
                    // Thrown when the meter emptied or the hands went back; given up after a while either way.
                    if (JarMeter < 1f || D._self.ActiveWeapon != jar || Seconds(_jarPhaseAt) > JarDeployMost)
                        EndJar();
                    else
                        D._action = new ActionIntent(ActionKind.Fire, FireStyle.Tap, 0, 0);
                    return true;
            }
        }

        private void EndJar() => (_jarPhase, _jarNextAt) = (0, After(JarEverySeconds));

        /// <summary>
        /// The look while the jar is out: up the arc that lands it where the ones it was taken out for will be when it comes
        /// down (the jar leaves with 200 u/s of lift). Their place is read again each decide and led by their run over the
        /// flight (the re-review: fixed at the take-out, a walking pair was past the splash by the landing).
        /// </summary>
        private void JarEngage()
        {
            AiVector eye = D.OwnEye;
            AiVector now = _jarAt, run = default;
            int seen = 0;
            foreach (ref readonly ActorFacts a in D._view.Sighted)
            {
                if (_jarOn.Contains(a.Id))
                    (now, run, seen) = (seen == 0 ? a.Origin : now + a.Origin, run + a.Velocity, seen + 1);
            }

            if (seen > 0)
            {
                now *= 1f / seen;
                run *= 1f / seen;
                float flight = new AiVector(now.X - eye.X, now.Y - eye.Y, 0f).Length / JarSpeed;
                _jarAt = now + new AiVector(run.X, run.Y, 0f) * (flight * D.LeadNow);
            }

            var at = new AiVector(_jarAt.X, _jarAt.Y, _jarAt.Z + TFKnowledge.FeetAim);
            float flat = new AiVector(at.X - eye.X, at.Y - eye.Y, 0f).Length;
            // The arc under the pull the jar flies by (0.4 of the world's, a grenade's): the whole pull put throws 196 u long at
            // 400 u and 994 u long at 800 u, past the 200 u splash (the r2s4 review's section 3).
            AiVector aim = AimLead.Lob(eye, at, JarSpeed, TFKnowledge.ProjectileGravity(TFProjectile.Jar)) ?? at;
            // The look names the jar's mark, so the applier answers it as one stimulus while its point moves (with no actor a
            // moving point was a new stimulus each decide and the view never turned: the Scout's cleaver review, r5-sct2
            // finding 1), and leads by the view's own lag, as HL2MP's fight look does (Hl2mpDecider: the view runs
            // TrackingLagMs behind the point, which is half a decide old on average).
            float allow = D._p.TrackingLagMs / 1000f + (DecideSchedule.Period * 0.5f + 1f) * D._tick;
            AiVector lag = (new AiVector(run.X, run.Y, 0f) * D.LeadNow - new AiVector(D._self.Velocity.X, D._self.Velocity.Y, 0f)) * allow;
            AiVector point = new AiVector(aim.X, aim.Y, aim.Z - JarUpSpeed * flat / JarSpeed) + lag;
            D._look = new LookIntent(LookKind.Point, point, _jarOn.Count > 0 ? _jarOn[0] : ActorId.None, AimPoint.Feet, 0f, 0);
            D._verdict = "jarate";
        }

        /// <summary>Where a jar goes now, if anywhere: the near enemy a crit melee would swing at, a burning teammate, or the middle of a group of enemies in its splash.</summary>
        private bool JarTarget(out AiVector at)
        {
            at = default;
            AiVector me = D._self.Origin;
            _jarForCrit = false;
            // With a crit melee (the Bushwacka), the near enemy the bot fights is soaked for the swing that follows; not one already
            // soaked or marked, nor a Pyro facing the bot (the airblast sends it back).
            if (MeleeKind >= 0 && MeleeCrits && D._targetSighted && D._target is { } fought && D._view.TryActor(fought.Id, out ActorFacts near)
                && (near.Conditions & MiniCritConditions) == 0 && near.Origin.DistanceTo(me) is > 64f and <= CritJarReach
                && !(near.Class == (int)TFClass.Pyro && FacingCos(in near, me) > AimedAtCos))
            {
                (at, _jarForCrit, _critJarOn) = (near.Origin, true, near.Id);
                _jarOn.Clear();
                _jarOn.Add(near.Id);
                return true;
            }

            foreach (ref readonly ActorFacts a in D._view.Sighted)
            {
                bool friend = TeamRule.Friends(D._self.Team, a.Team);
                float d = a.Origin.DistanceTo(me);
                if (friend && (a.Conditions & ActorConditions.Burning) != 0 && d <= JarMateReach && d > 64f)
                {
                    at = a.Origin;
                    _jarOn.Clear();
                    _jarOn.Add(a.Id);
                    return true;
                }

                if (friend || d < JarNear || d > JarFar || (a.Class == (int)TFClass.Pyro && FacingCos(in a, me) > AimedAtCos))
                    continue;
                int group = 0;
                AiVector sum = default;
                foreach (ref readonly ActorFacts b in D._view.Sighted)
                {
                    // A Pyro facing the bot anywhere in the splash would send the jar back (the code review's C8): no throw at all.
                    if (!TeamRule.Friends(D._self.Team, b.Team) && b.Origin.DistanceTo(a.Origin) <= JarSplash)
                    {
                        if (b.Class == (int)TFClass.Pyro && FacingCos(in b, me) > AimedAtCos)
                        {
                            group = int.MinValue;
                            break;
                        }

                        (group, sum) = (group + 1, sum + b.Origin);
                    }
                }

                if (group >= 2)
                {
                    at = sum * (1f / group);
                    _jarOn.Clear();
                    foreach (ref readonly ActorFacts b in D._view.Sighted)
                    {
                        if (!TeamRule.Friends(D._self.Team, b.Team) && b.Origin.DistanceTo(a.Origin) <= JarSplash)
                            _jarOn.Add(b.Id);
                    }

                    return true;
                }
            }

            return false;
        }

        // ------------------------------------------------------------------ a life and the counters

        public override void LifeEnded(bool died)
        {
            (_atSpot, _zoomed, _jarPhase, _held, _leaveAt, _behindUntil, _reserveSeen) = (false, false, 0, null, default, default, -1);
            (_critJarAt, _critJarOn) = (new(-100000), ActorId.None);
            (_jarForCrit, _aimAirborne) = (false, false);
            _spotsMade = false;
            _spotCache.Clear();
            BowDied(died);
            // A slot cleared and made again between two decides must not hide the next hit's attacker (the review's L8).
            _takenFrom.Clear();
        }

        public override void Count(List<KeyValuePair<string, long>> into)
        {
            into.Add(new("sniper.zooms", _zooms));
            into.Add(new("sniper.defend_watches", _defendWatches));
            into.Add(new("sniper.rifle_shots", _rifleShots));
            into.Add(new("sniper.scoped_shots", _scopedShots));
            into.Add(new("sniper.charged_shots", _chargedShots));
            into.Add(new("sniper.relocations", _relocations));
            into.Add(new("sniper.spot_decides", _spotDecides));
            into.Add(new("sniper.alive_decides", _aliveDecides));
            into.Add(new("sniper.jar_throws", _jarThrows));
            into.Add(new("sniper.behind_glances", _behind));
            into.Add(new("sniper.smg_picks", _smgPicks));
            into.Add(new("sniper.melee_picks", _meleePicks));
            into.Add(new("sniper.smg_reloads", _smgReloads));
            into.Add(new("sniper.rifle_hits", _rifleHits));
            into.Add(new("sniper.spot_searches", SpotSearches));
            into.Add(new("sniper.spots_given_up", SpotsGivenUp));
            into.Add(new("sniper.yielded_decides", YieldedDecides));
            into.Add(new("sniper.crit_jars", _critJars));
            into.Add(new("sniper.crit_swings", _critSwings));
            into.Add(new("sniper.crit_jar_closes", _critJarCloses));
            into.Add(new("sniper.first_redraws", _firstRedraws));
            into.Add(new("sniper.melee_kills", _meleeKills));
            into.Add(new("sniper.crit_kills", _critKills));
            into.Add(new("sniper.airborne_decides", _airborneDecides));
            into.Add(new("sniper.airborne_shots", _airborneShots));
            into.Add(new("sniper.airborne_hits", _airborneHits));
            BowCount(into);
        }
    }
}
