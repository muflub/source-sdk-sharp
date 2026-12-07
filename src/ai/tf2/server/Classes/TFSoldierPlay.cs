//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Ai.TF2.Knowledge;
using SourceSharp.Ai.TF2.Senses;
using TF2.Shared;

namespace SourceSharp.Ai.TF2.Trees;

public sealed partial class TFDecider
{
    /// <summary>
    /// The Soldier's play (plan_bots_teams_tf2 C.3, P7; research p7-research/soldier.md §4.3, the review's fixes): the
    /// rocket jump on the general play, and the hands by the bot's own kit, whatever launcher, secondary and melee it
    /// carries:
    /// <list type="bullet">
    /// <item><b>Point blank.</b> A target so near that the rocket's blast would not leave the Soldier alive by
    /// <see cref="CloseRocketEstimateMargin"/> (<see cref="CloseRocketPays"/>; the user's rulings of 2026-11-27, which replaced the
    /// fixed 160 u, and 2026-12-05, survival in place of a 50 floor) is not held fire at: the secondary gun if it is loaded, else the melee weapon at its reach (research
    /// mistake 1).</item>
    /// <item><b>Dry.</b> A launcher empty with the target inside stock's <see cref="SoldierDrySwap"/>
    /// (<c>tf_bot.cpp:3377-3390</c>): the secondary gun if loaded, else the melee weapon when the target is within
    /// <see cref="SoldierMeleeSwap"/>, else the tree backs off to load. A banner or the Gunboats is no gun.</item>
    /// <item><b>Back.</b> The secondary gun gives way to the launcher once the target is past <see cref="FightNear"/> and the
    /// gun has been out <see cref="SoldierGunSeconds"/>, or at once when the gun is dry; the melee weapon past
    /// <see cref="SoldierMeleeLeave"/>. A weapon's clip is remembered from when it was last in hand (a holstered weapon
    /// does not reload).</item>
    /// <item><b>Banners.</b> A full rage meter (<see cref="TFSoldierMeters.Rage"/>) is popped, never carrying the flag
    /// (stock's gate, <c>tf_bot.cpp:4567</c>), with a teammate in sight within the buff's reach and an enemy in sight
    /// within stock's desired attack range, or full for <see cref="SoldierBannerHoldSeconds"/> with a teammate near. The press
    /// goes through the friend gate; a banner that does not pop in <see cref="SoldierBannerPressSeconds"/> gives way to the
    /// launcher.</item>
    /// <item><b>The Direct Hit</b> (its 44 u blast misses at the feet): a grounded target is shot at the body, but one
    /// level with the bot within <see cref="SoldierDirectFeet"/>.</item>
    /// <item><b>Sentries.</b> An enemy sentry remembered and recent, with the launcher and its health over half: shelled
    /// from between 1.1 and 1.5 times its range (stock <c>tf_bot_destroy_enemy_sentry.cpp:244,304,325</c>).</item>
    /// <item><b>Targets.</b> A Sniper or an Engineer is worth more, a Scout far off less (research [W2]'s order).</item>
    /// <item><b>The archetypes</b> (research §4.3 C, D, E): a roamer jumps to a lower floor, leaves for health later, goes
    /// ahead of its team and hunts the Medic and the Sniper; a banner Soldier stays with its team; a Direct Hit
    /// Soldier holds a longer band, prizes a target in the air and weighs a sentry to shell more.</item>
    /// </list>
    /// </summary>
    private sealed partial class SoldierPlay(TFDecider d) : ClassPlay(d, TFClass.Soldier)
    {
        private readonly Dictionary<int, int> _clips = [], _reserves = [];
        private Tick _gunSince, _fullSince, _foughtAt, _bannerOutSince, _bannerRestUntil;
        private bool _wasFull, _bannerOut;
        private float _lastRage = -1f;
        private int _reflectHolds, _pointBlankSwaps, _drySwaps, _meleeSwaps, _bannerPops, _sentryShots, _shellDecides, _shellGiveUps, _gunLoads, _pyroFeetShots;

        /// <summary>The Soldier's rocket jump (TFDecider.Soldier.cs, TFDecider.Jump.cs): the Soldier's alone.</summary>
        public override void OneShots()
        {
            WatchSentries();
            D.RocketJump();
        }

        public override void LifeEnded(bool died)
        {
            TallyDeath(died);
            PocketLifeEnded();
            _clips.Clear();
            _reserves.Clear();
            _wasFull = _bannerOut = false;
            _lastRage = -1f;
            _shellId = int.MinValue; // a respawn asks the spot again from where he stands (review r5-sol5 B1)
            DropCorner();
            _gunSince = _fullSince = _foughtAt = _bannerOutSince = _bannerRestUntil = default;
        }

        public override void Count(List<KeyValuePair<string, long>> into)
        {
            into.Add(new("soldier.point_blank_swaps", _pointBlankSwaps));
            into.Add(new("soldier.reflect_holds", _reflectHolds));
            into.Add(new("soldier.dry_swaps", _drySwaps));
            into.Add(new("soldier.melee_swaps", _meleeSwaps));
            into.Add(new("soldier.banner_pops", _bannerPops));
            into.Add(new("soldier.sentry_shots", _sentryShots));
            into.Add(new("soldier.shell_decides", _shellDecides));
            into.Add(new("soldier.shell_give_ups", _shellGiveUps));
            into.Add(new("soldier.shell_spots_seeing", _shellSpotsSeeing));
            into.Add(new("soldier.shell_spots_blind", _shellSpotsBlind));
            into.Add(new("soldier.shell_no_spot", _shellNoSpot));
            into.Add(new("soldier.shell_no_spot_off_graph", _shellMisses[(int)ShellSpotMiss.GunOffGraph]));
            into.Add(new("soldier.shell_no_spot_unseen", _shellMisses[(int)ShellSpotMiss.Unseen]));
            into.Add(new("soldier.shell_no_spot_past_band", _shellMisses[(int)ShellSpotMiss.PastBand]));
            into.Add(new("soldier.shell_no_spot_not_walked", _shellMisses[(int)ShellSpotMiss.NotWalked]));
            into.Add(new("soldier.shell_no_spot_refused", _shellMisses[(int)ShellSpotMiss.Refused]));
            into.Add(new("soldier.corner_stands", _cornerStands));
            into.Add(new("soldier.corner_none", _cornerNone));
            into.Add(new("soldier.corner_peeks", _cornerPeeks));
            into.Add(new("soldier.corner_peeks_seeing", _cornerPeeksSeeing));
            into.Add(new("soldier.corner_peeks_reached", _cornerPeeksReached));
            into.Add(new("soldier.corner_peeks_stepped_on", _cornerPeeksSteppedOn));
            into.Add(new("soldier.corner_blind_give_ups", _cornerBlindGiveUps));
            into.Add(new("soldier.corner_seen_give_ups", _cornerSeenGiveUps));
            into.Add(new("soldier.corner_peek_rockets", _cornerPeekRockets));
            into.Add(new("soldier.shell_walk_give_ups", _shellWalkGiveUps));
            into.Add(new("soldier.gun_loads", _gunLoads));
            into.Add(new("soldier.pyro_feet_shots", _pyroFeetShots));
            into.Add(new("soldier.rocket_jumps", D.RocketJumps));
            CountAir(into);
            CountSplash(into);
            CountPara(into);
            CountSamurai(into);
            CountPocket(into);
        }

        // ------------------------------------------------------------------ the kit

        private int LauncherKind => D.PrimaryKind;

        /// <summary>The secondary when it is a gun (a shotgun); -1 for a banner, the B.A.S.E. Jumper (wielded, but no gun: the review's C4), the Gunboats (worn), none.</summary>
        private int GunKind(TFHud kit)
            => kit.TryWielded(TFLoadoutSlot.Secondary, out TFKitItem item) && !IsBanner(item) && !item.Has(ParachuteAttribute) ? item.WeaponKind : -1;

        private static int MeleeKind(TFHud kit) => kit.TryWielded(TFLoadoutSlot.Melee, out TFKitItem item) ? item.WeaponKind : -1;

        private static bool IsBanner(TFKitItem item) => item.ItemClass == BannerClass;

        private static bool Banner(TFHud kit, out TFKitItem banner) => kit.TryWielded(TFLoadoutSlot.Secondary, out banner) && IsBanner(banner);

        private static bool LauncherHas(TFHud kit, string attribute) => kit.TryWielded(TFLoadoutSlot.Primary, out TFKitItem item) && item.Has(attribute);

        private static bool DirectHit(TFHud kit)
            => kit.TryWielded(TFLoadoutSlot.Primary, out TFKitItem item) && item.ItemClass == DirectHitClass;

        private int ClipOf(int kind) => kind == D._self.ActiveWeapon ? D._self.Clip : _clips.TryGetValue(kind, out int c) ? c : 1;

        // ------------------------------------------------------------------ the hands

        public override void Hands()
        {
            Tally();
            // A round's start (its freeze, as his own HUD shows it) begins a new take: a gun in the same place under the same id is
            // shelled on a new clock, and its corner worked out again.
            if (D.HeldStill && !_heldStill)
            {
                _shellId = int.MinValue;
                DropCorner();
            }

            _heldStill = D.HeldStill;

            if (D.Kit is not { } kit)
            {
                D.GeneralHands();
                return;
            }

            int active = D._self.ActiveWeapon;
            if (D._targetSighted)
                _foughtAt = D._now;
            else if (_clips.Count > 0 && (D._now - _foughtAt) * D._tick > SoldierClipMemorySeconds)
            {
                _clips.Clear(); // a long lull: a cabinet or a respawn may have filled what was empty
                _reserves.Clear();
            }

            _clips[active] = D._self.Clip;
            _reserves[active] = D._self.Reserve;
            if (D._action.Kind != ActionKind.None || D.Busy || D._now < D._handsAt)
                return;
            int launcher = LauncherKind, gun = GunKind(kit), melee = MeleeKind(kit);
            if (Banner(kit, out TFKitItem held) && held.WeaponKind == active && !BannerFull(kit))
            {
                // A banner out with nothing to pop (spent, or the pop came to nothing): back to the launcher.
                if (launcher >= 0)
                    D.Select(launcher);
                return;
            }

            if (D._targetSighted)
            {
                FightHands(kit, active, launcher, gun, melee);
                return;
            }

            // The gun out in a lull to be loaded (the review's C8: a holstered weapon does not reload, so a shotgun emptied in a
            // fight stayed empty for the life): it stays out while it loads, and gives way to the launcher once full.
            if (active == gun && gun >= 0 && !(launcher >= 0 && Short(launcher)) && LullLoads())
                return;
            if (SamuraiKeepsBlade(kit, active))
                return;
            if (launcher >= 0 && active != launcher && !(Banner(kit, out TFKitItem b) && b.WeaponKind == active))
            {
                D.Select(launcher);
                return;
            }

            // A lull's reload: the launcher's, then a gun left short in the last fight.
            if (LullLoads())
                return;
            if (gun >= 0 && active == launcher && Short(gun))
            {
                D.Select(gun);
                _gunLoads++;
            }
        }

        /// <summary>A lull's reload of the weapon in hand: true while it loads or is told to.</summary>
        private bool LullLoads()
        {
            if (!D.HeldFacts(out WeaponFacts own) || !own.HasClip || D._self.Clip >= own.ClipSize || D._self.Reserve <= 0)
                return false;
            if ((D._self.Flags & SelfFlags.Reloading) == 0)
            {
                D._action = new ActionIntent(ActionKind.Reload, FireStyle.Tap, 0, ++D._oneShot);
                D._handsAt = D._now + (int)(SwitchSeconds / D._tick);
            }

            return true;
        }

        /// <summary>
        /// Whether weapon <paramref name="kind"/> was left with fewer rounds than its clip holds, and rounds in reserve to load, when it
        /// was last in hand: a short clip with none to load is no reason to swap (the review's C5: a launcher at 1 of 4 with no
        /// rockets left and a short shotgun swapped the hands back and forth, and the shotgun was never loaded).
        /// </summary>
        private bool Short(int kind)
        {
            if (!_clips.TryGetValue(kind, out int clip) || !_reserves.TryGetValue(kind, out int reserve) || reserve <= 0
                || !D._map.Weapons.TryGet(kind, out WeaponFacts facts))
                return false;
            if (D.Kit is { } kit)
            {
                foreach (TFKitItem item in kit.Kit)
                {
                    if (item.WeaponKind == kind)
                        facts = TFItemFacts.Apply(in facts, item); // a Black Box's clip of three
                }
            }

            return facts.HasClip && clip < facts.ClipSize;
        }

        private void FightHands(TFHud kit, int active, int launcher, int gun, int melee)
        {
            float dist = D._targetDist;
            if (SamuraiFightHands(kit, active, dist))
                return;
            if (active == launcher)
            {
                bool dry = D._self.Clip <= 0;
                // Point blank is where the rocket would take too much off him (the user's ruling of 2026-11-27), not a fixed range:
                // tested at the point the engage aimed at, as the engage's own hold tests it (review r4-hit).
                bool near = !D.CloseRocketPays(D.EngageAim, CloseRocketShotMargin) || PyroCanReflect();
                if (!near && !(dry && dist < SoldierDrySwap))
                    return;
                if (gun >= 0 && ClipOf(gun) > 0)
                {
                    SelectGun(gun);
                    if (near)
                        _pointBlankSwaps++;
                    else
                        _drySwaps++;
                    return;
                }

                if (melee >= 0 && dist < SoldierMeleeSwap)
                {
                    D.Select(melee);
                    _meleeSwaps++;
                }

                return;
            }

            if (active == gun && gun >= 0)
            {
                if (D._self.Clip <= 0)
                {
                    if (melee >= 0 && dist < SoldierMeleeSwap)
                    {
                        D.Select(melee);
                        _meleeSwaps++;
                    }
                    else if (launcher >= 0)
                        D.Select(launcher);
                    return;
                }

                if (launcher >= 0 && dist > FightNear && ClipOf(launcher) > 0 && (D._now - _gunSince) * D._tick >= SoldierGunSeconds)
                    D.Select(launcher);
                return;
            }

            if (active == melee && melee >= 0)
            {
                if (dist <= SoldierMeleeLeave)
                    return;
                if (launcher >= 0 && ClipOf(launcher) > 0)
                    D.Select(launcher);
                else if (gun >= 0 && ClipOf(gun) > 0)
                    SelectGun(gun);
                else if (launcher >= 0)
                    D.Select(launcher);
                return;
            }

            // Something else in hand (a banner with nothing to pop): the launcher.
            if (launcher >= 0 && !(Banner(kit, out TFKitItem b) && b.WeaponKind == active))
                D.Select(launcher);
        }

        private void SelectGun(int gun)
        {
            D.Select(gun);
            _gunSince = D._now;
        }

        // ------------------------------------------------------------------ the Pyro

        /// <summary>
        /// Whether the target is a Pyro, as the bot's client draws it, facing the bot within <see cref="PyroFacingDegrees"/> and
        /// near enough to send a rocket back (research §4.3: its deflection reach, 128 u, <c>TFFlameEffects.cs:631</c>, and a
        /// rocket's flight at 1,100 u/s over one reaction, 256 u).
        /// </summary>
        private bool PyroCanReflect()
        {
            if (!D._targetSighted || D._target is null || D._targetDist > PyroReflectReach || !D._view.TryActor(D._target.Id, out ActorFacts f)
                || f.Class != (int)TFClass.Pyro)
                return false;
            float yaw = f.Facing.Yaw * (MathF.PI / 180f);
            var facing = new AiVector(MathF.Cos(yaw), MathF.Sin(yaw), 0f);
            AiVector toBot = new AiVector(D._self.Origin.X - f.Origin.X, D._self.Origin.Y - f.Origin.Y, 0f).Normalised();
            return facing.Dot(toBot) >= MathF.Cos(PyroFacingDegrees * (MathF.PI / 180f));
        }

        /// <summary>With the launcher out and a Pyro able to reflect it, the bot backs off past its reach; else the general footwork.</summary>
        public override bool FightInSight()
        {
            if (D._self.ActiveWeapon != LauncherKind)
                return D.FightAtRange();
            if (!PyroCanReflect())
                return ParaFootwork() || (Is(TFSoldierClass.DirectHitter) ? DirectHitBand() : D.FightAtRange());
            if (D.Feel.Fight)
                D.FightStep(-0.6f);
            else
                D.Strafe(-0.6f);
            D._verdict = "backing off a Pyro";
            return true;
        }

        /// <summary>A Direct Hit holds a longer band (research §4.3 E: 500 to 1,500, stock's desired range 1,250): its rockets fly 1,980 u/s and its blast is small.</summary>
        private bool DirectHitBand()
        {
            float approach = D._targetDist > DirectFar ? 0.8f : D._targetDist < DirectNear ? -0.6f : 0f;
            if (D.Feel.Fight)
                D.FightStep(approach);
            else
                D.Strafe(approach);
            D._verdict = approach > 0f ? "closing" : approach < 0f ? "backing off" : "holding range";
            return true;
        }

        // ------------------------------------------------------------------ banners

        private static bool BannerFull(TFHud kit) => kit.Meter(TFSoldierMeters.Rage, 0f) >= RageFull;

        /// <summary>Whether the bot's banner is due to be popped now, and its weapon kind (research §4.3 D; stock's full-meter and flag gate).</summary>
        private bool BannerDue(TFHud kit, out int banner)
        {
            banner = -1;
            if (!Banner(kit, out TFKitItem item) || item.WeaponKind < 0)
            {
                _wasFull = false;
                return false;
            }

            banner = item.WeaponKind;
            if (D._now < _bannerRestUntil)
                return false;
            bool full = BannerFull(kit);
            if (full && !_wasFull)
                _fullSince = D._now;
            _wasFull = full;
            if (!full || D.Carrying)
                return false;
            if (ConchDue(item))
                return true;
            bool mate = MateWithin(BannerReach);
            if (!mate)
                return false;
            bool enemy = D._targetSighted && D._targetDist <= SoldierAttackRange;
            bool waited = (D._now - _fullSince) * D._tick >= SoldierBannerHoldSeconds;
            return enemy || waited;
        }

        /// <summary>Whether a teammate the bot sees stands within <paramref name="reach"/> of it.</summary>
        private bool MateWithin(float reach)
        {
            foreach (ref readonly ActorFacts f in D._view.Sighted)
            {
                if (f.Id != D._bot && TeamRule.Friends(D._self.Team, f.Team) && D._self.Origin.DistanceTo(f.Origin) <= reach)
                    return true;
            }

            return false;
        }

        // ------------------------------------------------------------------ the trigger

        public override void Engage()
        {
            CountSplashRockets();
            if (D.Kit is not { } kit)
            {
                D.GeneralEngage();
                return;
            }

            int active = D._self.ActiveWeapon;
            CountPops(kit);
            if (Banner(kit, out TFKitItem banner) && banner.WeaponKind == active)
            {
                if (!_bannerOut)
                    (_bannerOut, _bannerOutSince) = (true, D._now);
                if (BannerFull(kit) && (D._now - _bannerOutSince) * D._tick > SoldierBannerPressSeconds)
                {
                    // Out and pressed this long with the meter still full: the pop is not happening; the launcher, and no
                    // banner again for a while (a fight is not stood through with the banner in hand).
                    _bannerRestUntil = D._now + (int)(SoldierBannerRestSeconds / D._tick);
                    if (LauncherKind >= 0)
                        D.Select(LauncherKind);
                    return;
                }

                // The banner is out to be popped: the trigger deploys it, and the game hands the launcher back. The press is
                // no shot at anyone, so the friend gate lets it go with a teammate in the view's line (the banner is due
                // exactly when one is near).
                if (BannerFull(kit) && !D.Busy)
                {
                    D._action = new ActionIntent(ActionKind.Fire, FireStyle.Spray, 0, 0);
                    D._friendFire = true;
                }

                return;
            }

            _bannerOut = false;
            // A banner due is taken out before any shot: the fire would keep the hands from it for the whole fight.
            if (!D.Busy && D._now >= D._handsAt && BannerDue(kit, out int due) && active != due)
            {
                D.Select(due);
                return;
            }

            // The Soldierai's blade comes out before any shot (TFSoldierSamurai.cs).
            if (SamuraiDraws(kit, active))
                return;

            D.GeneralEngage();
            if (!D._targetSighted || D._target is null || D.Busy)
            {
                Shell();
                return;
            }

            if (active != LauncherKind)
            {
                // Other hands out at the sentry's Engineer and not firing them (the launcher coming out): the Direct Hit's look goes
                // to the gun ahead of its shot (TFSoldierSplash.cs, LeadDirectHit). Not with the melee out: it is kept to swing at
                // him, and its look on him is the one the swing waits for (review r5-sol3 finding 2).
                if (D._action.Kind != ActionKind.Fire && !D.HoldingMelee && D._view.TryActor(D._target.Id, out ActorFacts engineer) && engineer.Class == (int)TFClass.Engineer
                    && Scene(engineer.Origin, out SplashScene scene))
                    LeadDirectHit(scene.Sentry);
                return;
            }

            if (PyroCanReflect())
            {
                // A rocket into a Pyro's airblast comes back (research mistake 2): held while a loaded gun is there to take out.
                // With none (a banner, the Gunboats, a dry gun) the rocket goes at his feet as the bot backs off (research §4.3,
                // the review's C7): held, nothing fired until the melee's reach.
                if (GunKind(kit) is var gun && gun >= 0 && ClipOf(gun) > 0)
                {
                    if (D._action.Kind == ActionKind.Fire)
                        D._action = ActionIntent.None;
                    _reflectHolds++;
                    return;
                }

                if (D._action.Kind == ActionKind.Fire)
                    _pyroFeetShots++;
            }

            // The sentry's Engineer in sight: the rocket at the floor between him and his sentry (TFSoldierSplash.cs).
            if (D._view.TryActor(D._target.Id, out ActorFacts target) && target.Class == (int)TFClass.Engineer && SplashAim(kit, target.Origin, sighted: true))
                return;
            if (DirectHit(kit))
                DirectHitAim();
        }

        /// <summary>A pop is the game's deploy, seen as the meter falling from full while the bot lives (it drains over the buff's 10 s).</summary>
        private void CountPops(TFHud kit)
        {
            float rage = kit.Meter(TFSoldierMeters.Rage, -1f);
            if (rage < 0f)
                return;
            if (_lastRage >= RageFull && rage < RageFull)
                _bannerPops++;
            _lastRage = rage;
        }

        /// <summary>The Direct Hit's aim: the body of a grounded target, unless it stands level with the bot and near (its blast is 44 u: a feet shot misses).</summary>
        private void DirectHitAim()
        {
            if (D._look.Kind != LookKind.Actor || D._look.Aim != AimPoint.Feet)
                return;
            if (D._targetDist < SoldierDirectFeet && MathF.Abs(D._targetPos.Z - D._self.Origin.Z) < SoldierDirectLevel)
                return;
            float rise = TFKnowledge.AimHeight(AimPoint.Body, TFClass.Undefined).Standing - TFKnowledge.FeetAim;
            D._look = D._look with { Point = D._look.Point + new AiVector(0f, 0f, rise), Aim = AimPoint.Body };
        }

        // ------------------------------------------------------------------ sentries

        private int _shellId = int.MinValue, _shellSpotFor = int.MinValue, _skipNext;
        private Tick _shellSince, _shellAtSpotSince;

        /// <summary>
        /// The sentries given up, each until its time (lane r5sol: one slot let two sentries no spot saw take turns, given up and
        /// taken back every decide).
        /// </summary>
        private readonly (int Id, Tick Until)[] _skips = [.. Enumerable.Repeat((int.MinValue, default(Tick)), ShellSkipsKept)];
        private bool _shellHolding, _shellAtSpot;
        private AiVector? _shellSpot;
        private AiVector _shellGunAt;
        private AiRandom? _cornerRng;
        private bool _heldStill; // the last decide's freeze: a freeze's first decide alone begins a new take

        /// <summary>The corner's draw (stock's <c>RandomInt</c>), a stream of its own so the other draws keep theirs.</summary>
        private AiRandom CornerRng => _cornerRng ??= new AiRandom(D._seed ^ 0x534F_4352UL);
        private int _shellSpotsSeeing, _shellSpotsBlind, _shellNoSpot, _shellWalkGiveUps;

        // The table's "no spot" by why (ShellSpotMiss), counted when the table answers it (once a take).
        private readonly int[] _shellMisses = new int[Enum.GetValues<ShellSpotMiss>().Length];
        private Tick _shellWalkSince;
        private float _shellSetOff;

        /// <summary>Spots found blind, by gun (lane r5sol, review r5-sol5 B3): left out when that gun's spot is asked again.</summary>
        private readonly (int Gun, AiVector At)[] _blindSpots = [.. Enumerable.Repeat((int.MinValue, default(AiVector)), BlindSpotsKept)];
        private int _blindNext;

        /// <summary>
        /// The sentry to shell (the review's C2): the nearest the bot saw itself (a teammate's call places none exactly), within
        /// <see cref="SoldierShellMemorySeconds"/> and <see cref="SoldierShellReach"/>, not one it gave up on; and only one that
        /// covers the bot's objective (within its range of the point it goes for, or the flag): an objective the sentry does
        /// not guard is gone for instead.
        /// </summary>
        private bool ShellTarget(out SeenSentry sentry)
        {
            sentry = default;
            float best = float.MaxValue;
            bool objective = ObjectiveAt(out AiVector goal);
            foreach (SeenSentry s in D.Sentries)
            {
                if (s.Id < 0 || (D._now - s.Last) * D._tick > SoldierShellMemorySeconds || Skipped(s.Id))
                    continue;
                float dist = D._self.Origin.DistanceTo(s.At);
                if (dist > SoldierShellReach || (objective && goal.DistanceTo(s.At) > TFKnowledge.SentryRange + SentryMargin))
                    continue;
                if (dist < best)
                    (best, sentry) = (dist, s);
            }

            return best < float.MaxValue;
        }

        /// <summary>Where the bot's objective is: the point it goes for, else the enemy's flag; false for none known.</summary>
        private bool ObjectiveAt(out AiVector at)
        {
            at = D._pointsGoal is { } point ? point.Position : D._enemyFlag is { } flag ? flag.Position : default;
            return D._pointsGoal is not null || D._enemyFlag is not null;
        }

        /// <summary>Whether sentry <paramref name="id"/> was given up and its time has not run out.</summary>
        private bool Skipped(int id)
        {
            foreach ((int skip, Tick until) in _skips)
            {
                if (skip == id && D._now < until)
                    return true;
            }

            return false;
        }

        /// <summary>Gives the sentry being shelled up for <see cref="SoldierShellMemorySeconds"/>.</summary>
        private void GiveUp(SeenSentry sentry, string why)
        {
            _skips[_skipNext] = (sentry.Id, D._now + (int)(SoldierShellMemorySeconds / D._tick));
            (_skipNext, _shellId) = ((_skipNext + 1) % _skips.Length, int.MinValue);
            _shellGiveUps++;
            D._verdict = why;
        }

        /// <summary>Whether the bot is fit to shell a sentry: a launcher in its kit (read live: with none, a replay, the general play's edge), health over half, nothing carried.</summary>
        private bool MayShell => D.Kit is not null && LauncherKind >= 0 && D.HealthShare > SoldierShellHealth && !D.Carrying;

        public override float PlaceUtility() => Math.Max(PocketPlaceUtility(), MayShell && ShellTarget(out _) ? SoldierShellUtility * ShellWeight : 0f);

        /// <summary>
        /// The Direct Hit's weight on a sentry to shell (<see cref="DirectShellWeight"/>): its shelling outweighs the points and the
        /// course, so a Direct Hit Soldier who has seen an enemy sentry guarding his objective goes to a spot in the band for it
        /// (the class plan's E, "sentry shelling weight x1.5", and its shelling rule, "weigh it over Course/Points while the
        /// sentry is the thing between the bot and the objective"; the user, 2026-11-26: "direct hit should focus on sentry").
        /// Lane r5sol's A/B found the focus seldom reached: two runs of six never came to a sentry. Any other launcher, 1.
        /// </summary>
        private float ShellWeight => D.Kit is { } kit && DirectHit(kit) ? DirectShellWeight : 1f;

        public override bool GoPlace()
        {
            if (GoPocketPlace())
                return true;
            if (!MayShell || !ShellTarget(out SeenSentry sentry))
                return false;

            // A new take: another sentry, or one under the same id that stands elsewhere (hauled, rebuilt).
            if (sentry.Id != _shellId || sentry.At.DistanceTo(_shellGunAt) > MovedGunUnits)
            {
                (_shellId, _shellGunAt, _shellHolding, _shellAtSpot, _shellSpotFor) = (sentry.Id, sentry.At, false, false, int.MinValue);
                (_shellWalkSince, _shellSetOff) = (D._now, D._self.Origin.DistanceTo(sentry.At));
                DropCorner();
            }
            else if (D._now - _shellRunStamp > DecideSchedule.Period)
            {
                // A return to the take after a way out: the walk's clock starts again, and so does the look at a spot, the port's
                // stock abandon timer (2 s in position not attacking, :711-713, invalidated by OnResume, :803). The shelling time
                // runs on: stock has none to restart.
                (_shellWalkSince, _shellSetOff, _shellAtSpot) = (D._now, D._self.Origin.DistanceTo(sentry.At), false);
            }

            _shellRunStamp = D._now;

            float range = TFKnowledge.SentryRange, dist = D._self.Origin.DistanceTo(sentry.At);
            _shellDecides++;
            bool inBand = dist >= range * SoldierShellNear && dist <= range * SoldierShellFar;
            if ((inBand || AtShellSpot(sentry)) && SentryInView(sentry, out _))
            {
                // In the band with the sentry in view: hold here, the trigger the hands'. Its 15 s run from here, not from when
                // the bot set out (lane r5sol: the walk to a spot the sight table picked can take longer than that).
                if (!_shellHolding)
                {
                    (_shellHolding, _shellSince) = (true, D._now);
                    _shellSpotsSeeing++;
                }

                if ((D._now - _shellSince) * D._tick > SoldierShellGiveUpSeconds)
                {
                    // Stock's research note: rockets from 1,200 u do not kill a tended nest; past this the objective is worth more.
                    GiveUp(sentry, "gave up on a sentry");
                    return false;
                }

                D._move = MoveIntent.Hold;
                D._verdict = "shelling a sentry";
                return true;
            }

            if (!_shellHolding && (D._now - _shellWalkSince) * D._tick > SoldierShellGiveUpSeconds + _shellSetOff / ShellWalkSpeed)
            {
                // The walk has a clock of its own (review r5-sol5 B1): a spot never reached (held at the range's edge, a gun
                // walked at) is given up as the base gave up a sentry, and counted.
                _shellWalkGiveUps++;
                GiveUp(sentry, "never reached a shelling spot");
                return false;
            }

            if (ShellSpot(sentry) is not { } spot)
            {
                if (_shellSpotFor != sentry.Id)
                {
                    // Not answered now (he stands on no cell: in the air): toward the sentry this decide, and asked again.
                    D.GoTo(sentry.At, MoveSpeed.Run);
                    D._verdict = "to shell a sentry";
                    return true;
                }

                // The sight table says no place out of its range the bot walks to sees it: a corner in its range, out of its
                // sight, to peek from (stock's corner stand), else it is given up.
                if (Corner(sentry))
                    return GoCorner(sentry);
                _shellNoSpot++;
                GiveUp(sentry, "no spot sees a sentry");
                return false;
            }

            if (D._self.Origin.DistanceTo(spot) <= ArriveUnits)
            {
                // At the spot: look at the gun a moment, and with no sight of it then there is no line of fire from here (stock's
                // IsLineOfFireClear for its spot, tf_bot_destroy_enemy_sentry.cpp:242, which the bot can only learn by looking).
                if (!_shellAtSpot)
                    (_shellAtSpot, _shellAtSpotSince) = (true, D._now);
                if ((D._now - _shellAtSpotSince) * D._tick > SoldierShellLookSeconds)
                {
                    _shellSpotsBlind++;
                    _blindSpots[_blindNext] = (sentry.Id, spot);
                    _blindNext = (_blindNext + 1) % _blindSpots.Length;
                    GiveUp(sentry, "no line of fire to a sentry");
                    return false;
                }

                D._move = MoveIntent.Hold;
                D._look = new LookIntent(LookKind.Point, sentry.At + new AiVector(0f, 0f, SentryBody), ActorId.None, AimPoint.Body, 0f, 0);
                D._verdict = "looking for a sentry";
                return true;
            }

            _shellAtSpot = false; // left the spot: a return looks again (review r5-sol5 B5)
            D.GoTo(spot, MoveSpeed.Run);
            D._verdict = "to shell a sentry";
            return true;
        }

        /// <summary>Whether he stands at the spot picked for <paramref name="sentry"/>, where his view and not the band decides (review r5-sol5 B2).</summary>
        private bool AtShellSpot(SeenSentry sentry)
            => _shellSpotFor == sentry.Id && _shellSpot is { } p && D._self.Origin.DistanceTo(p) <= ArriveUnits;

        /// <summary>Whether <paramref name="at"/> is a place a shelling spot may not be: the enemy's respawn room, or one found blind for this gun.</summary>
        private bool ShellSpotRefused(int gun, AiVector at)
        {
            int other = D._self.Team == (int)TFTeam.Red ? (int)TFTeam.Blue : (int)TFTeam.Red;
            if (D.InEnemyRoom(at, other))
                return true;
            foreach ((int g, AiVector blind) in _blindSpots)
            {
                if (g == gun && blind.DistanceTo(at) <= BlindSpotReach)
                    return true;
            }

            return false;
        }

        // ------------------------------------------------------------------ the corner (a nest seen from nowhere out of its range)

        private int _cornerFor = int.MinValue, _cornerGun = -1, _cornerPeekClip, _cornerLastClip, _cornerBlindPeeks;
        private AiVector? _corner;
        private AiVector _cornerPeek;
        private readonly List<int> _cornerRoute = new();
        private bool _cornerPeeking, _cornerPeekSaw, _cornerPeekOn, _cornerReturning;
        private Tick _cornerPeekSince, _cornerRestUntil, _cornerWalkStamp = new(-1_000_000), _cornerAtStamp = new(-1_000_000), _cornerRunStamp = new(-1_000_000);
        private Tick _cornerReturnSince, _cornerRouteAt, _shellRunStamp = new(-1_000_000);
        private AiVector _cornerPeekAim, _cornerBackAim;
        private int _cornerCell = -1, _cornerSeenGiveUps;
        private int _cornerStands, _cornerNone, _cornerPeeks, _cornerPeeksSeeing, _cornerPeeksReached, _cornerPeeksSteppedOn, _cornerBlindGiveUps, _cornerPeekRockets;

        /// <summary>
        /// He keeps out of sentries' ranges (the reflex that runs him out of a gun's sight, the objectives weighed inside one) but on a
        /// decide straight after one he spent at his corner or in a peek. Hurt to half, he keeps out again.
        /// </summary>
        public override bool AvoidsSentries => !(MayShell && D._now - _cornerAtStamp <= DecideSchedule.Period);

        /// <summary>
        /// On the walk to his corner he does not stop at the range's edge (the corner is in the range), but walks the corner search's
        /// way, out of the gun's sight, and a gun that sees him still runs him out (<see cref="AvoidsSentries"/>; the walk
        /// stands for stock's <c>SAFEST_ROUTE</c>, tf_bot_destroy_enemy_sentry.cpp:649).
        /// </summary>
        public override bool HoldsAtSentryEdges => AvoidsSentries && !(MayShell && D._now - _cornerWalkStamp <= DecideSchedule.Period);

        /// <summary>The flag branches weigh a place in a sentry's range shy throughout: the corner's leave is the corner play's alone.</summary>
        public override bool ShiesFromSentryObjectives => true;

        /// <summary>Whether <paramref name="sentry"/> is shelled from a corner.</summary>
        private bool Cornering(SeenSentry sentry) => _cornerFor == sentry.Id && _corner is not null;

        /// <summary>The corner play's state let go (a new take, a death).</summary>
        private void DropCorner() => (_cornerFor, _corner, _cornerPeeking, _cornerReturning) = (int.MinValue, null, false, false);

        /// <summary>
        /// The corner to shell <paramref name="sentry"/> from when no place out of its range sees it, worked out once a take: stock's
        /// corner stand (<c>ComputeCornerAttackSpot</c>, tf_bot_destroy_enemy_sentry.cpp:451-523, the Demoman's in stock,
        /// <see cref="TFDemomanSentryKill.CornerStand"/>): a cell out of the gun's sight the bot walks to without crossing its fire, by
        /// walking edges only, beside a cell in it, the peek; not in the enemy's respawn room nor at a corner found blind for this gun
        /// (the band spot's rules). The gun's facing is not in a bot's view (<c>ThingFacts</c> has no angles), so the peek is the
        /// step into its sight whatever way it looks. The Direct Hit's alone (the user's ruling, 2026-11-26: "direct hit should
        /// focus on sentry"; two of its rockets kill a sentry of any level unrepaired, two stock rockets do not: the A/B measured only
        /// it). False for none, and for a peek onto the gun's own cell (a table where the gun sees nothing round it).
        /// </summary>
        private bool Corner(SeenSentry sentry)
        {
            // Kept while the play runs decide on decide; a return to it after any way out (another branch, the sentry no longer his
            // target) works it out again from where he stands, as stock's OnResume does (tf_bot_destroy_enemy_sentry.cpp:799-815).
            bool resumed = D._now - _cornerRunStamp > DecideSchedule.Period;
            _cornerRunStamp = D._now;
            if (_cornerFor == sentry.Id && !resumed)
                return _corner is not null;
            bool fresh = _cornerFor != sentry.Id; // a resume keeps the take's blind peeks and is not counted a stand
            if (!fresh && _corner is not null && RouteAgain(sentry))
            {
                // A decide away keeps the corner while a way to it stands; the peek in hand is let go.
                (_cornerPeeking, _cornerReturning) = (false, false);
                return true;
            }

            (_cornerFor, _corner, _cornerPeeking, _cornerReturning, _cornerRestUntil) = (sentry.Id, null, false, false, D._now);
            if (fresh)
                _cornerBlindPeeks = 0;
            if (D.Kit is not { } kit || !DirectHit(kit))
                return false;
            if (D._graph is { } graph && D._memory.World.Sight is { } sight)
            {
                CellId from = graph.FindCell(D._self.Origin + new AiVector(0f, 0f, 1f));
                int gun = TFSoldierShellSpots.GunCell(graph, sentry.At), id = sentry.Id;
                if (from.Index >= 0 && gun >= 0
                    && TFDemomanSentryKill.CornerStand(graph, sight, from.Index, gun, sentry.At, TFKnowledge.SentryRange, out int peek,
                                                       c => !graph.Cell(c).Admits(ClearanceClass.Stand) || ShellSpotRefused(id, graph.Cell(c).Centre), walkOnly: true,
                                                       _cornerRoute, CornerRng.NextInt, peekNotGun: true) is >= 0 and var corner)
                {
                    (_corner, _cornerPeek, _cornerGun, _cornerCell, _cornerRouteAt) = (graph.Cell(corner).Centre, graph.Cell(peek).Centre, gun, corner, D._now);
                    // The follower stops short of a goal: the peek is aimed past the peek cell's middle, into the fire, and the way back
                    // past the corner's, out of it, where the floor there is the cell's own.
                    (_cornerPeekAim, _cornerBackAim) = (TFDemomanSentryKill.OverAim(graph, peek, _corner.Value), TFDemomanSentryKill.OverAim(graph, corner, _cornerPeek));
                    _cornerStands += fresh ? 1 : 0;
                    return true;
                }
            }

            _cornerNone += fresh ? 1 : 0;
            return false;
        }

        /// <summary>Whether he stands in the gun's fire by the table (his cell seen from the gun's within its range).</summary>
        private bool InCornerFire(SeenSentry sentry)
        {
            if (D._graph is not { } graph || D._memory.World.Sight is not { } sight || _cornerGun < 0)
                return false;
            CellId at = graph.FindCell(D._self.Origin + new AiVector(0f, 0f, 1f));
            return at.Index >= 0 && TFDemomanSentryKill.InFire(graph, sight, _cornerGun, sentry.At, TFKnowledge.SentryRange, at.Index);
        }

        /// <summary>The walk's way worked out again from where he stands, to the corner taken (stock's repath, :647-649); kept when none is found.</summary>
        private bool RouteAgain(SeenSentry sentry)
        {
            _cornerRouteAt = D._now;
            if (D._graph is not { } graph || D._memory.World.Sight is not { } sight || _cornerCell < 0 || _cornerGun < 0)
                return false;
            CellId from = graph.FindCell(D._self.Origin + new AiVector(0f, 0f, 1f));
            if (from.Index < 0)
                return false;
            var way = new List<int>();
            if (TFDemomanSentryKill.CornerStand(graph, sight, from.Index, _cornerGun, sentry.At, TFKnowledge.SentryRange, out _, walkOnly: true, route: way,
                                                target: _cornerCell) < 0)
                return false;
            _cornerRoute.Clear();
            _cornerRoute.AddRange(way);
            return true;
        }

        /// <summary>
        /// The walk's next goal: the corner search's way, <see cref="CornerRouteLead"/> on from its cell nearest him; at its end the
        /// aim past the corner, so the follower's stop is on the corner, whichever side he comes from.
        /// </summary>
        private AiVector CornerWalkGoal()
            => D._graph is { } graph ? TFDemomanSentryKill.RouteGoal(graph, _cornerRoute, D._self.Origin, CornerRouteLead, _cornerBackAim) : _cornerBackAim;

        /// <summary>
        /// The corner play: to the corner along the search's way; there, with <see cref="CornerPeekRockets"/> loaded in the launcher and
        /// rested, a peek, the step into the gun's sight with the look on its place (reached once he stands in its fire by the table,
        /// then on toward the gun within <see cref="CornerPeekReach"/> of the corner while the view does not show it), held where the
        /// view first shows it while the hands fire (<see cref="Shell"/>, inside the range only in a peek), and back to the corner
        /// once the peek's rockets are out or <see cref="CornerPeekSeconds"/> pass. Its shelling time runs from the first peek that
        /// showed the gun; <see cref="CornerBlindPeeks"/> peeks in a row that never did give it up, and the corner is not taken again.
        /// </summary>
        private bool GoCorner(SeenSentry sentry)
        {
            AiVector corner = _corner!.Value, self = D._self.Origin;
            bool seen = SentryInView(sentry, out _);
            bool inFire = InCornerFire(sentry);
            var look = new LookIntent(LookKind.Point, sentry.At + new AiVector(0f, 0f, SentryBody), ActorId.None, AimPoint.Body, 0f, 0);
            if (_shellHolding && (D._now - _shellSince) * D._tick > SoldierShellGiveUpSeconds)
            {
                GiveUp(sentry, "gave up on a sentry");
                return false;
            }

            if (_cornerPeeking)
            {
                _cornerAtStamp = D._now;
                if (seen && !_cornerPeekSaw)
                {
                    (_cornerPeekSaw, _cornerBlindPeeks) = (true, 0);
                    _cornerPeeksSeeing++;
                    if (!_shellHolding)
                        (_shellHolding, _shellSince) = (true, D._now);
                }

                // Rockets are the launcher's clip falling while it is out: another weapon's clip is not read.
                if (D.HoldingLauncher)
                {
                    _cornerPeekRockets += _cornerLastClip >= 0 ? Math.Max(0, _cornerLastClip - D._self.Clip) : 0;
                    _cornerLastClip = D._self.Clip;
                }
                else
                {
                    _cornerLastClip = -1;
                }

                bool spent = D.HoldingLauncher && D._self.Clip <= Math.Max(0, _cornerPeekClip - CornerPeekRockets);
                if (!spent && (D._now - _cornerPeekSince) * D._tick <= CornerPeekSeconds)
                {
                    if (!_cornerPeekOn && inFire)
                    {
                        // Where he stands is in the gun's fire by the table (the aim past the peek cell's middle brings the follower
                        // onto it). The table's sight is a 128 u node's, so the eye here may not see the gun.
                        // Not seen, he steps on toward it until the view shows it, within CornerPeekReach of the corner.
                        _cornerPeekOn = true;
                        _cornerPeeksReached++;
                        _cornerPeeksSteppedOn += seen ? 0 : 1;
                    }

                    if (seen || (_cornerPeekOn && self.DistanceTo(corner) >= CornerPeekReach))
                        D._move = MoveIntent.Hold;
                    else
                        D.GoTo(_cornerPeekOn ? sentry.At : _cornerPeekAim, MoveSpeed.Run);
                    D._look = look;
                    D._verdict = "peeking at a sentry";
                    return true;
                }

                (_cornerPeeking, _cornerReturning, _cornerReturnSince, _cornerRestUntil) = (false, true, D._now, D._now + (int)(CornerRestSeconds / D._tick));
                if (!_cornerPeekSaw && ++_cornerBlindPeeks >= CornerBlindPeeks)
                {
                    _cornerBlindGiveUps++;
                    _blindSpots[_blindNext] = (sentry.Id, corner);
                    _blindNext = (_blindNext + 1) % _blindSpots.Length;
                    GiveUp(sentry, "no line of fire from a corner");
                    return false;
                }
            }

            if (_cornerReturning && (D._now - _cornerReturnSince) * D._tick <= CornerReturnSeconds
                && self.DistanceTo(_cornerBackAim) > Server.Nav.NavFollower.ArriveRadius)
            {
                // Back from a peek, in or by the gun's sight, until he is at rest at the corner (the follower's stop short of the aim
                // past it): not run out of the range, and not asked whether the gun sees the corner on the way.
                _cornerAtStamp = D._now;
                D.GoTo(_cornerBackAim, MoveSpeed.Run);
                D._look = look;
                D._verdict = "to a sentry's corner";
                return true;
            }

            _cornerReturning = false;
            bool atCorner = !inFire && self.DistanceTo(corner) <= CornerArriveUnits;
            if (!atCorner)
            {
                _cornerWalkStamp = D._now;
                if ((D._now - _cornerRouteAt) * D._tick >= CornerRepathSeconds)
                    RouteAgain(sentry);
                D.GoTo(CornerWalkGoal(), MoveSpeed.Run);
                D._verdict = "to a sentry's corner";
                return true;
            }

            if (seen && !_cornerPeeking)
            {
                // The table calls the corner out of the gun's sight and his eye sees the gun: no place to wait out a reload in.
                // It is left blind, as a corner whose peeks never showed the gun.
                _cornerSeenGiveUps++;
                _blindSpots[_blindNext] = (sentry.Id, corner);
                _blindNext = (_blindNext + 1) % _blindSpots.Length;
                GiveUp(sentry, "a corner the gun sees");
                return false;
            }

            (_cornerReturning, _cornerAtStamp) = (false, D._now);
            if (D._now >= _cornerRestUntil && D.HoldingLauncher && D._self.Clip >= CornerPeekRockets)
            {
                (_cornerPeeking, _cornerPeekSaw, _cornerPeekOn, _cornerPeekSince, _cornerPeekClip, _cornerLastClip) = (true, false, false, D._now, D._self.Clip, D._self.Clip);
                _cornerPeeks++;
                D.GoTo(_cornerPeekAim, MoveSpeed.Run);
                D._look = look;
                D._verdict = "peeking at a sentry";
                return true;
            }

            D._move = MoveIntent.Hold;
            D._look = look;
            D._verdict = "at a sentry's corner";
            return true;
        }

        /// <summary>
        /// Where to shell <paramref name="sentry"/> from, picked once a sentry: a place the map's sight table says sees it, in the
        /// band (the Direct Hit's out to its <see cref="DirectFar"/>), walked to, nearest the bot (<see cref="TFSoldierShellSpots"/>);
        /// with no graph or table, the middle of the band on the line from the sentry to the bot, as before; null when the table
        /// finds none.
        /// </summary>
        private AiVector? ShellSpot(SeenSentry sentry)
        {
            if (_shellSpotFor == sentry.Id)
                return _shellSpot;
            float range = TFKnowledge.SentryRange, far = D.Kit is { } kit && DirectHit(kit) ? MathF.Min(DirectFar, range * SoldierShellFar) : range * SoldierShellFar;
            // A table that reaches the band (the long-line pass, or a near table that long): with none, the line spot below.
            if (D._memory.World.Sight is { } sight && D._graph is { } graph && (sight is Server.Nav.ILongSight || sight.Range >= range * SoldierShellNear))
            {
                int gun = sentry.Id;
                AiVector? found = TFSoldierShellSpots.Find(graph, sight, sentry.At, D._self.Origin, range * SoldierShellNear, far, FireReach, out bool asked,
                                                           out ShellSpotMiss miss, at => ShellSpotRefused(gun, at));
                if (asked)
                {
                    (_shellSpotFor, _shellSpot) = (sentry.Id, found);
                    if (found is null)
                        _shellMisses[(int)miss]++;
                }

                return found;
            }

            _shellSpotFor = sentry.Id;
            AiVector away = new AiVector(D._self.Origin.X - sentry.At.X, D._self.Origin.Y - sentry.At.Y, 0f).Normalised();
            if (away.Length < 0.5f)
                away = new AiVector(1f, 0f, 0f);
            return _shellSpot = sentry.At + away * (range * (SoldierShellNear + SoldierShellFar) * 0.5f);
        }

        /// <summary>Whether the view shows the remembered sentry (an enemy sentry within a short way of where it was remembered).</summary>
        private bool SentryInView(SeenSentry sentry, out AiVector at)
        {
            at = default;
            foreach (ref readonly ThingFacts t in D._view.Things)
            {
                if (t.Kind == ThingKind.Building && (TFThingType)t.Type == TFThingType.Sentry && t.Team != D._self.Team
                    && TeamRule.IsGameTeam(t.Team) && t.Origin.DistanceTo(sentry.At) < 64f)
                {
                    at = t.Origin;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Nobody else to find (review r5-sol3 finding 1): no sound being looked into, and no enemy known but the gun's own Engineer
        /// by it. A lead held through a known enemy out of sight would keep the view on the gun while the fight turns him to that
        /// enemy's place, and the glances that would find him want the path's look.
        /// </summary>
        private bool LeadFree(AiVector sentry)
            => D._root.Chosen?.Name != TFDecider.Search
               && (D._target is null
                   || (D._target.ClassBelieved == (int)TFClass.Engineer && D._targetPos.DistanceTo(sentry) <= SplashSceneReach));

        /// <summary>
        /// With no player in sight: a sentry in view within the band is fired at, at its body, the launcher loaded. Out of the band,
        /// reloading or with other hands out, the Direct Hit's look is led onto the gun (<see cref="LeadDirectHit"/>).
        /// </summary>
        private void Shell()
        {
            if (D._targetSighted || D.Busy || !MayShell || !ShellTarget(out SeenSentry sentry) || !SentryInView(sentry, out AiVector at))
                return;
            float dist = D._self.Origin.DistanceTo(at);
            // Inside the range only in a peek this decide's play ran.
            bool corner = Cornering(sentry) && _cornerPeeking && _cornerAtStamp == D._now;
            if (!D.HoldingLauncher || D._self.Clip <= 0 || (dist < TFKnowledge.SentryRange * SoldierShellNear && !corner) || dist > FireReach)
            {
                if (LeadFree(at))
                    LeadDirectHit(at);
                return;
            }

            // Its Engineer known beside it: the splash's floor point instead (TFSoldierSplash.cs); the Direct Hit, the body.
            if (D.Kit is { } kit && SplashAim(kit, at, sighted: false))
            {
                // A shot, not a decide the Direct Hit held for its view (review r5-sol finding 2).
                _sentryShots += D._action.Kind == ActionKind.Fire ? 1 : 0;
                return;
            }

            var body = new AiVector(at.X, at.Y, at.Z + SentryBody);
            D._look = new LookIntent(LookKind.Point, body, ActorId.None, AimPoint.Body, 0f, 0);
            D._action = new ActionIntent(ActionKind.Fire, FireStyle.Spray, 0, 0);
            _sentryShots++;
        }

        // ------------------------------------------------------------------ targets

        public override float TargetBonus(KnownActor target, bool sighted, float distance)
        {
            float bonus = (TFClass)target.ClassBelieved switch
            {
                TFClass.Sniper => SniperBonus + (Is(TFSoldierClass.Roamer) ? RoamerSniperBonus : 0f),
                TFClass.Medic => Is(TFSoldierClass.Roamer) ? RoamerMedicBonus : 0f,
                TFClass.Engineer => EngineerBonus,
                TFClass.Scout when distance > SoldierScoutChase => -ScoutFarDiscount,
                _ => 0f,
            };
            bonus += ParaBonus((TFClass)target.ClassBelieved, distance);
            // The Direct Hit's airshot: a target in the air (research §4.3 E).
            if (Is(TFSoldierClass.DirectHitter) && sighted && MathF.Abs(target.LastSeenVel.Z) > AirborneSpeed)
                bonus += AirshotBonus;
            return bonus + PocketTargetBonus(target);
        }

        // ------------------------------------------------------------------ the archetypes (research §4.3 C, D, E)

        /// <summary>Whether the bot plays <paramref name="archetype"/>: only with its kit read live (with none, a replay or a fact with no HUD, the general play as before P7).</summary>
        private bool Is(string archetype) => D.Kit is not null && string.Equals(Archetype, archetype, StringComparison.OrdinalIgnoreCase);

        /// <summary>The health a jump leaves the bot with at least: a roamer's is lower (research §4.3 C), every other's the floor.</summary>
        public float JumpFloor => Is(TFSoldierClass.Roamer) ? RoamerJumpFloor : RocketJumpHealthFloor;

        /// <summary>A roamer leaves for health later (research §4.3 C: 35 %, 30 % with the Black Box's heal on a hit).</summary>
        public override float HurtShare
            => !Is(TFSoldierClass.Roamer) ? TFDecider.HurtShare
               : D.Kit is { } kit && LauncherHas(kit, BlackBoxHeal) ? RoamerBlackBoxShare : RoamerHurtShare;

        /// <summary>The archetype's factor on a root branch (<see cref="TFSoldierClass.BranchFactor"/>), with its kit read live.</summary>
        public override float Weigh(string branch) => D.Kit is null ? 1f : TFSoldierClass.BranchFactor(Archetype, branch) * PocketWeigh(branch);
    }

    /// <summary>The kit's item classes and attributes the Soldier's hands read.</summary>
    internal const string BannerClass = "tf_weapon_buff_item", DirectHitClass = "tf_weapon_rocketlauncher_directhit";

    /// <summary>A full rage meter (<c>TFRageMeter.FullMeter</c>) and a banner's reach (<c>TFRageMeter.BuffRadius</c>).</summary>
    public const float RageFull = 100f, BannerReach = 450f;

    /// <summary>Stock's dry swap range (<c>closeSoldierRange</c>, tf_bot.cpp:3384) and the melee's: inside the first a dry launcher is swapped for the gun, inside the second for the melee weapon.</summary>
    public const float SoldierDrySwap = 500f, SoldierMeleeSwap = 150f, SoldierMeleeLeave = 220f;

    /// <summary>How long the secondary gun stays out before the launcher comes back with the target past <see cref="FightNear"/>.</summary>
    public const float SoldierGunSeconds = 1.5f;

    /// <summary>A holstered weapon's clip is remembered from when it was last in hand for this long out of a fight.</summary>
    public const float SoldierClipMemorySeconds = 20f;

    /// <summary>Stock's desired attack range for a Soldier (tf_bot.cpp:3207-3210): an enemy within it makes a banner worth popping.</summary>
    public const float SoldierAttackRange = 1250f;

    /// <summary>A full banner with a teammate near is popped after this long whatever is in sight.</summary>
    public const float SoldierBannerHoldSeconds = 30f;

    /// <summary>A banner out this long with the meter still full is given up for the launcher (its deploy and a press take well under it), and not taken out again for this long.</summary>
    public const float SoldierBannerPressSeconds = 1.5f, SoldierBannerRestSeconds = 10f;

    /// <summary>The Direct Hit aims at the feet only of a target within this and within this height of the bot.</summary>
    public const float SoldierDirectFeet = 400f, SoldierDirectLevel = 30f;

    /// <summary>Sentry shelling: the band as a share of the sentry's range (stock 1.1-1.5), a sentry remembered this long, the health share over which, the branch's score (under the points' 0.50 until a run against an Engineer's nest shows it pays: the review's C2), and the sentry's body's height.</summary>
    public const float SoldierShellNear = 1.1f, SoldierShellFar = 1.5f, SoldierShellMemorySeconds = 45f, SoldierShellHealth = 0.5f, SoldierShellUtility = 0.45f,
                       SentryBody = 32f;

    /// <summary>Sentry shelling's reach (stock's most a Soldier attacks from, tf_bot.cpp:3164-3166) and how long one sentry is shelled before the bot gives it up (research §4.3: 15 s).</summary>
    public const float SoldierShellReach = 3000f, SoldierShellGiveUpSeconds = 15f;

    /// <summary>How long a Soldier at his shelling spot looks for the gun before he takes it for no line of fire (lane r5sol).</summary>
    public const float SoldierShellLookSeconds = 1f;

    /// <summary>How many sentries a Soldier keeps given up at once.</summary>
    public const int ShellSkipsKept = 4;

    /// <summary>
    /// The walk to a shelling spot's clock: the shelling time and the set-off distance at this speed (a run's 240 u/s less the
    /// way round), past which a spot never reached is given up (review r5-sol5 B1).
    /// </summary>
    public const float ShellWalkSpeed = 150f;

    /// <summary>The blind shelling spots kept, and how near one a later spot is left out (review r5-sol5 B3).</summary>
    public const int BlindSpotsKept = 8;

    public const float BlindSpotReach = 128f;

    /// <summary>
    /// The corner play (a nest no place out of its range sees, lane r5sol6): the rockets a peek fires (two Direct Hit rockets
    /// kill a sentry of any level unrepaired: 2 x 112 over its 216), how long a peek lasts at most, the rest at the corner between
    /// peeks, how near the corner and the peek count as reached, and the peeks that never show the gun before it is given up.
    /// </summary>
    public const int CornerPeekRockets = 2, CornerBlindPeeks = 2;

    public const float CornerPeekSeconds = 3f, CornerRestSeconds = 0.5f, CornerArriveUnits = 32f;

    /// <summary>
    /// How long a way back from a peek may take before he is walked out as on the way in (a return held in the fire), and how
    /// often the walk to the corner is worked out again from where he stands (stock repaths every second, :647-649).
    /// </summary>
    public const float CornerReturnSeconds = 2f, CornerRepathSeconds = 1f;

    /// <summary>How far along the corner search's way the walk's next goal lies (a few of a map's 16 u cells, so the planner keeps to the way).</summary>
    public const float CornerRouteLead = 128f;

    /// <summary>A remembered sentry this far from where its take began is another gun under the same id (hauled, or rebuilt).</summary>
    public const float MovedGunUnits = 64f;

    /// <summary>
    /// How far from the corner a peek that reached its cell blind steps on toward the gun (lane r5sol6: a peek showed the gun one time
    /// in four, the table's sight being a 128 u node's): two nodes, toward the gun as stock's Soldier with no safe spot walks at it
    /// (tf_bot_destroy_enemy_sentry.cpp:775-777).
    /// </summary>
    public const float CornerPeekReach = 256f;

    /// <summary>A Pyro facing the bot within this, and within this reach (its deflection 128 u and a rocket's 256 u of flight over a reaction), would send a rocket back.</summary>
    public const float PyroFacingDegrees = 30f, PyroReflectReach = 384f;

    /// <summary>The Soldier's target bonuses (research [W2]'s order): a Sniper, an Engineer; a Scout past this far is worth less (don't chase it).</summary>
    public const float SniperBonus = 0.25f, EngineerBonus = 0.2f, ScoutFarDiscount = 0.15f, SoldierScoutChase = 600f;

    /// <summary>The Black Box's heal on a hit, which lets a roamer stay in longer.</summary>
    internal const string BlackBoxHeal = "add_health_on_radius_damage";

    /// <summary>The roamer's numbers (research §4.3 C): its jump floor, its health shares, its say in the team and fight branches, its extra on a Medic and a Sniper (over the general Medic bonus and the Soldier's Sniper bonus).</summary>
    public const float RoamerJumpFloor = 70f, RoamerHurtShare = 0.35f, RoamerBlackBoxShare = 0.3f, RoamerTeamWeight = 0.85f,
                       RoamerMedicBonus = 0.25f, RoamerSniperBonus = 0.15f;

    /// <summary>The banner Soldier's say in the team branch (research §4.3 D: it stays with its team, where its rage fills and its pop reaches them).</summary>
    public const float BannerTeamWeight = 1.3f;

    /// <summary>The Direct Hit's band, its weight on shelling a sentry, its airshot bonus and the vertical speed of a target in the air (research §4.3 E).</summary>
    public const float DirectNear = 500f, DirectFar = 1500f, DirectShellWeight = 1.5f, AirshotBonus = 0.3f, AirborneSpeed = 200f;
}
