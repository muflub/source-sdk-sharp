using SourceSharp.Ai.TF2.Knowledge;
using SourceSharp.Ai.TF2.Senses;
using TF2.Shared;

namespace SourceSharp.Ai.TF2.Trees;

public sealed partial class TFDecider
{
    /// <summary>
    /// The Pybro (round 2 §5, the subclass guide's "Pybro": Flame Thrower or Degreaser, Scorch Shot or a shotgun, Homewrecker):
    /// a Pyro who keeps a teammate Engineer's nest. It picks the nearest friendly sentry it has seen
    /// (<see cref="FriendlyBuildings"/>), stays within <see cref="NestLeash"/> of it (back to it past that, by it while
    /// nothing is in sight), and there:
    /// <list type="bullet">
    /// <item>puffs flame at a teammate who comes near the nest (<see cref="SpyCheckNear"/>), once each
    /// <see cref="SpyCheckEverySeconds"/>: friendly fire is off, so a real teammate takes nothing and a Spy disguised as one
    /// burns, which unmasks him to the bot's memory (its own hit on a "teammate", stock's <c>RealizeSpy</c>) and makes him a
    /// target;</item>
    /// <item>takes a sapper off a friendly building with its Homewrecker (a melee item whose hits reach sappers,
    /// <see cref="SapperHits"/>): to the building, the melee out, the swing at it (round 2's S7 sapped flag);</item>
    /// <item>puts out a burning teammate and reflects, as every Pyro does (TFPyro.Airblast.cs);</item>
    /// <item>lets a target go further than <see cref="NestChase"/> from the nest, and lets the objectives go while it keeps one.</item>
    /// </list>
    /// </summary>
    private sealed partial class PyroPlay
    {
        /// <summary>The Pybro keeps within this of its nest (round 2 §5: "stays within about 400 u of it").</summary>
        public const float NestLeash = 400f;

        /// <summary>By the nest it stands within this of the sentry, apart from its teammates.</summary>
        public const float NestStand = 160f;

        /// <summary>By the nest it watches this high over the nest's spot: a sentry's middle, where a sapper sits.</summary>
        public const float NestWatchHeight = 24f;

        /// <summary>A friendly sentry seen this recently and within this of the bot is a nest to keep.</summary>
        public const float NestPickReach = 3000f, NestForgetSeconds = 30f;

        /// <summary>
        /// A nest is gone (destroyed, or moved by its Engineer) when its spot, this near, lies inside this view cone (the middle
        /// of the bots' 90 degree sight) with no sentry drawn there for <see cref="NestGoneDecides"/> decides running.
        /// </summary>
        public const float NestGoneNear = 250f, NestGoneFovDeg = 60f;

        /// <summary>Decides running the nest's spot must be seen empty before the nest is let go.</summary>
        public const int NestGoneDecides = 3;

        /// <summary>A target further than this from the nest weighs little: the nest first (as the Guard's charge, research A2's 600 u).</summary>
        public const float NestChase = 600f;

        /// <summary>The way back past the leash outweighs the objectives and a fight; by the nest it outweighs the objectives the Pybro lets go.</summary>
        public const float NestPlaceUtility = 0.85f, NestStandUtility = 0.6f;

        /// <summary>The objective branches weigh this while the Pybro keeps a nest.</summary>
        public const float NestObjectiveWeight = 0.3f;

        /// <summary>A teammate within this of the nest and of the bot's flame (<see cref="FlameReach"/> less a margin) is puffed.</summary>
        public const float SpyCheckNear = 350f, SpyCheckReach = 200f;

        /// <summary>A teammate puffed is not puffed again for this long.</summary>
        public const float SpyCheckEverySeconds = 10f;

        /// <summary>
        /// A sapped friendly building this near draws the Pybro to it; the melee swings within <see cref="SapperSwingReach"/> of
        /// its origin. The swing is a 48 u line with an 18 u hull from the eye (TFSapperUse.cs:85, 343-357), so from 90 u it
        /// ends about 61 u out, short of a sentry's face at about 70 u (review r3pyr, question 4); from 60 u it reaches.
        /// </summary>
        public const float SapperReach = 1000f, SapperSwingReach = 60f, SapperMeleeNear = 300f;

        /// <summary>
        /// A teleporter's swing reach: its standoff (<see cref="TeleporterStandoff"/>) and the 16 u within which the bot's move
        /// counts its spot reached (BotCommandApplier.CornerReached), so the bot that stops short of its spot still swings. The
        /// swing is crouched: from the floor 66 u off, the 45 u eye's 48 u line ends 15 u up and
        /// its 18 u hull overlaps the teleporter's near 13 u; from 57 u the line reaches its near top edge itself. At a 56 u
        /// reach the bot that stopped 57 u off walked on and hardly swung (live at 27e021612c: 1 to 4 swings, 0 of 9 sappers off).
        /// </summary>
        public const float TeleporterSwingReach = 66f;

        /// <summary>A teleporter's near top edge, the swing's aim: its half width and its height (TELEPORTER_MINS/MAXS, tf_obj_teleporter.cpp:34-35; TFObjectModels).</summary>
        public const float TeleporterHalfWidth = 24f, TeleporterHeight = 12f;

        /// <summary>
        /// Where on the floor the bot goes to swing at a teleporter: this far off its origin on the bot's side, just outside its
        /// 24 u and the bot's 24 u. The bot is not sent at the origin: a teleporter is a 12 u step, and a run at its origin carried
        /// the bot onto it (live, ss_ai_tf_jump at c3f1e73487: eye 80 u over the origin, 14 to 44 u off its middle across the floor,
        /// pitched 70 to 88 degrees down).
        /// </summary>
        public const float TeleporterStandoff = 50f;

        /// <summary>
        /// The standoff and the swing ask for a teleporter drawn this lately, and feet within this of its origin's height (its 12 u
        /// and a step: on its floor or on its top).
        /// </summary>
        public const float TeleporterDrawnSeconds = 1f, TeleporterBand = TeleporterHeight + StepRise;

        /// <summary>Feet this near a teleporter's origin height stand at its base, not on its 12 u top.</summary>
        public const float InTeleporterRise = 6f;

        /// <summary>The walk in to a teleporter's standoff starts this near, so the bot does not run past its spot onto the step.</summary>
        public const float TeleporterWalkNear = 120f;

        /// <summary>
        /// A sapper the Pybro answers is believed on the building this long after the bot last saw it there, unless seen off:
        /// a sapper drains 25 health a second (<c>obj_sapper_amount</c>, tf_obj_sapper.cpp:43) and no building has more than
        /// 216, so none stands sapped longer than 8.6 s. The decider's own hold (<see cref="SappedHoldSeconds"/>, 3 s) lets go
        /// of a building the Pybro is still walking to out of sight.
        /// </summary>
        public const float SapperHoldSeconds = 9f;

        /// <summary>The sapper answer outweighs everything but the Survive branch.</summary>
        public const float SapperUtility = 0.95f;

        /// <summary>The melee item attribute whose hits reach a sapper (the Homewrecker's, the Maul's, the Neon Annihilator's).</summary>
        public const string SapperHits = "set_dmg_apply_to_sapper";

        /// <summary>A Spy killed this near the nest counts for the harness.</summary>
        public const float NestSpyKillNear = 600f;

        private int _nestId = -1, _nestSeenEmpty;
        private NavGraph? _nestGraph;
        private ActorId _engineer = ActorId.None;
        private AiVector _engineerAt;
        private Tick _engineerSeen;
        private long _engineerDecides;

        /// <summary>A teammate Engineer followed out of sight is let go after this long.</summary>
        public const float EngineerForgetSeconds = 5f;
        private Tick _nestPickedAt;
        private AiVector _nestAt;
        private int _forgottenNest = -1;
        private int _sapperId = -1;
        private AiVector _sapperAt;
        private bool _sapperWork, _swungAtSapper;
        private readonly int[] _checkedIds = new int[8];
        private readonly Tick[] _checkedAt = new Tick[8];
        private int _checkedNext;
        private long _nestDecides, _nestNearDecides, _spyChecks, _sappersRead, _sapperSwings, _sappersRemoved, _nestSpyKills;
        private Tick _killsSeen;
        private bool _targetSpy;
        private AiVector _targetSpyAt;

        private bool IsPybro => Archetype == TFPyroClass.Pybro;

        /// <summary>Whether the Pybro keeps a nest now.</summary>
        private bool HasNest => _nestId >= 0 || _engineer != ActorId.None;

        /// <summary>Picks (or keeps, or forgets) the nest: the remembered friendly sentry nearest the bot, seen within <see cref="NestForgetSeconds"/>.</summary>
        private void PickNest()
        {
            if (!IsPybro || _nestPickedAt == D._now)
                return;
            _nestPickedAt = D._now;
            // A new level (its own graph): nothing the bot knew of the last one's buildings stands.
            if (!ReferenceEquals(D._graph, _nestGraph))
                (_nestGraph, _forgottenNest, _nestId, _nestSeenEmpty) = (D._graph, -1, -1, 0);
            int best = -1;
            float bestDistance = NestPickReach;
            AiVector at = default;
            foreach (KnownBuilding b in D.FriendlyBuildings)
            {
                if (b.Type != TFThingType.Sentry || b.Id == _forgottenNest || D.SecondsSince(b.Last) > NestForgetSeconds)
                    continue;
                float d = D._self.Origin.DistanceTo(b.At) - (b.Id == _nestId ? NestLeash : 0f);
                if (d < bestDistance)
                    (best, bestDistance, at) = (b.Id, d, b.At);
            }

            (_nestId, _nestAt) = (best, at);
            if (_nestId < 0)
            {
                // No sentry seen yet (the Engineer builds where the Pybro has not been): it keeps by a teammate Engineer in
                // sight until his nest shows, and goes where it saw him last for a few seconds after (live, cp_granary: a
                // Pybro that waited to see a sentry kept a nest 13 s of 300).
                FollowEngineer();
                if (_engineer == ActorId.None)
                    return;
                _nestAt = _engineerAt;
                _engineerDecides++;
            }
            else
            {
                _engineer = ActorId.None;
            }
            // Gone only when the bot looks at where it stood and sees nothing there (review r3pyr B1): the spot near, well
            // inside the view, and no sentry drawn there for NestGoneDecides decides running. A glance away keeps it.
            if (_nestId >= 0 && NestSpotSeenEmpty())
            {
                if (++_nestSeenEmpty >= NestGoneDecides)
                {
                    (_forgottenNest, _nestId, _nestSeenEmpty) = (_nestId, -1, 0);
                    return;
                }
            }
            else
            {
                _nestSeenEmpty = 0;
            }

            _nestDecides++;
            if (D._self.Origin.DistanceTo(_nestAt) <= NestLeash)
                _nestNearDecides++;
        }

        /// <summary>Whether the nest's spot is near and well inside the bot's view (the sight cone's middle) with no sentry drawn there this decide.</summary>
        private bool NestSpotSeenEmpty()
        {
            foreach (KnownBuilding b in D.FriendlyBuildings)
            {
                if (b.Id == _nestId && b.Last == D._now)
                    return false;
            }

            return SpotSeenEmpty(_nestAt);
        }

        /// <summary>The teammate Engineer the Pybro keeps by while it knows no nest: the one in sight nearest it, else the one it had, for <see cref="EngineerForgetSeconds"/>.</summary>
        private void FollowEngineer()
        {
            float best = NestPickReach;
            ActorId found = ActorId.None;
            AiVector at = default;
            foreach (ref readonly ActorFacts f in D._view.Sighted)
            {
                if (!TeamRule.Friends(D._self.Team, f.Team) || f.Id == D._bot || (TFClass)f.Class != TFClass.Engineer)
                    continue;
                float d = D._self.Origin.DistanceTo(f.Origin) - (f.Id == _engineer ? NestLeash : 0f);
                if (d < best)
                    (best, found, at) = (d, f.Id, f.Origin);
            }

            if (found != ActorId.None)
                (_engineer, _engineerAt, _engineerSeen) = (found, at, D._now);
            else if (_engineer != ActorId.None && D.SecondsSince(_engineerSeen) > EngineerForgetSeconds)
                _engineer = ActorId.None;
        }

        /// <summary>
        /// Where on building <paramref name="id"/> at <paramref name="at"/> the swing aims: 24 u up its middle, a teleporter's
        /// near top edge (<see cref="TeleporterSwingReach"/>).
        /// </summary>
        private AiVector SapperAim(int id, AiVector at)
        {
            if (!IsTeleporter(id))
                return at + new AiVector(0f, 0f, 24f);
            AiVector toMe = new AiVector(D._self.Origin.X - at.X, D._self.Origin.Y - at.Y, 0f).Normalised();
            return at + toMe * TeleporterHalfWidth + new AiVector(0f, 0f, TeleporterHeight);
        }

        /// <summary>
        /// The way to sapped teleporter <paramref name="id"/> at <paramref name="at"/>. To its origin while it is not drawn within
        /// <see cref="TeleporterDrawnSeconds"/> or the bot's feet are more than <see cref="TeleporterBand"/> off its height: the
        /// standoff is a point on the line to the bot, and only a teleporter in view on the bot's own floor puts it on that floor
        /// (one held from memory across a wall, or under a ledge, put it in the far room or in the air; review r5pyr2, finding 3).
        /// Else to its standoff (<see cref="TeleporterStandoff"/>, walked in the last <see cref="TeleporterWalkNear"/>) while out
        /// of the swing's reach. False within reach on its floor: the swing.
        /// </summary>
        private bool TeleporterStep(int id, AiVector at)
        {
            AiVector feet = D._self.Origin, across = new(feet.X - at.X, feet.Y - at.Y, 0f);
            if (!TeleporterDrawnLately(id) || MathF.Abs(feet.Z - at.Z) > TeleporterBand)
            {
                D.GoTo(at, MoveSpeed.Run);
                D._verdict = "to the sapper";
                return true;
            }

            if (feet.DistanceTo(at) <= TeleporterSwingReach)
                return false;
            float apart = across.Length2D;
            AiVector side = apart > 1f ? across * (1f / apart) : new AiVector(1f, 0f, 0f);
            D.GoTo(at + side * TeleporterStandoff, apart < TeleporterWalkNear ? MoveSpeed.Walk : MoveSpeed.Run);
            D._verdict = "to the sapper";
            return true;
        }

        /// <summary>Whether building <paramref name="id"/> was drawn within <see cref="TeleporterDrawnSeconds"/>.</summary>
        private bool TeleporterDrawnLately(int id)
        {
            foreach (KnownBuilding k in D.FriendlyBuildings)
            {
                if (k.Id == id)
                    return D.SecondsSince(k.Last) <= TeleporterDrawnSeconds;
            }

            return false;
        }

        /// <summary>How near building <paramref name="id"/> the swing is pressed: <see cref="SapperSwingReach"/>, a teleporter's <see cref="TeleporterSwingReach"/>.</summary>
        private float SwingReachOf(int id) => IsTeleporter(id) ? TeleporterSwingReach : SapperSwingReach;

        private bool IsTeleporter(int id)
        {
            foreach (KnownBuilding b in D.FriendlyBuildings)
            {
                if (b.Id == id)
                    return b.Type is TFThingType.TeleporterEntrance or TFThingType.TeleporterExit;
            }

            return false;
        }

        /// <summary>
        /// The nearest friendly building the bot believes sapped within <see cref="SapperReach"/>: the decider's
        /// <see cref="SappedBuilding"/>, which keeps a sapper seen <see cref="SappedHoldSeconds"/> while the bot
        /// turns or walks to it out of sight (live, cp_granary at 577acd68d3: an in-view-only read answered 1 of 19 saps).
        /// </summary>
        private bool SappedNear(out int id, out AiVector at)
        {
            bool found = (D.SappedBuilding(out KnownBuilding b) || HeldSapper(out b)) && D._self.Origin.DistanceTo(b.At) < SapperReach;
            (id, at) = found ? (b.Id, b.At) : (-1, default);
            return found;
        }

        /// <summary>
        /// The sapper the Pybro answers, still believed on its building (<paramref name="b"/>): the building last seen with it on,
        /// <see cref="SapperHoldSeconds"/> ago at most, and its spot not seen empty since (a building the sapper killed stays in
        /// the memory: near, well inside the view and no building drawn there is let go at once, as a nest is; review r5pyr,
        /// finding 3).
        /// </summary>
        private bool HeldSapper(out KnownBuilding b)
        {
            b = default;
            if (_sapperId < 0)
                return false;
            foreach (KnownBuilding k in D.FriendlyBuildings)
            {
                if (k.Id != _sapperId || (k.Flags & (int)TFBuildingFlags.Sapped) == 0 || D.SecondsSince(k.Last) > SapperHoldSeconds)
                    continue;
                if (k.Last != D._now && (SpotSeenEmpty(k.At) || StandsInTeleporter(k)))
                {
                    (_sapperId, _swungAtSapper) = (-1, false);
                    return false;
                }

                b = k;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Whether the bot's feet stand inside teleporter <paramref name="k"/>'s footprint at its base (within its half width across the
        /// floor and <see cref="InTeleporterRise"/> of its origin's height): a teleporter stops every player's movement, so one standing
        /// there means it is gone. The spot under the feet is never in the view's cone (live, ss_ai_tf_jump at db97847f36: a teleporter
        /// the sapper finished under the crouched Pybro dropped him onto its spot, and he swung at it 95 to 106 times for the hold).
        /// A sentry or dispenser is not asked: a teammate walks through his team's.
        /// </summary>
        private bool StandsInTeleporter(in KnownBuilding k)
        {
            AiVector feet = D._self.Origin;
            return k.Type is TFThingType.TeleporterEntrance or TFThingType.TeleporterExit
                && new AiVector(feet.X - k.At.X, feet.Y - k.At.Y, 0f).Length2D < TeleporterHalfWidth
                && MathF.Abs(feet.Z - k.At.Z) < InTeleporterRise;
        }

        /// <summary>Whether a building's spot <paramref name="at"/> is near and well inside the view (<see cref="NestGoneNear"/>, <see cref="NestGoneFovDeg"/>) this decide.</summary>
        private bool SpotSeenEmpty(AiVector at)
        {
            AiVector eye = D.OwnEye, spot = at + new AiVector(0f, 0f, 24f);
            return eye.DistanceTo(spot) < NestGoneNear && VisionMath.InCone(eye, Forward(D._self.Eye), spot, NestGoneFovDeg);
        }

        /// <summary>Whether the kit's melee reaches sappers (the Homewrecker's family).</summary>
        private bool SapperMelee(out int kind)
        {
            kind = -1;
            if (D.Kit is not { } kit || !kit.TryWielded(TFLoadoutSlot.Melee, out TFKitItem melee) || !melee.Has(SapperHits))
                return false;
            kind = melee.WeaponKind;
            return true;
        }

        /// <summary>The Pybro's place: a sapper first, then back to the nest past the leash, then by the nest with nothing in sight.</summary>
        private float PybroUtility()
        {
            _sapperWork = false;
            PickNest();
            NoteSapperGone();
            if (SapperMelee(out _) && SappedNear(out _, out _))
                return SapperUtility;
            if (!HasNest)
                return 0f;
            if (D._self.Origin.DistanceTo(_nestAt) > NestLeash)
                return NestPlaceUtility;
            return D._targetSighted ? 0f : NestStandUtility;
        }

        /// <summary>To the sapped building and the swing at it; else back to the nest, or by it.</summary>
        private bool GoPybro()
        {
            if (SapperMelee(out _) && SappedNear(out int id, out AiVector at))
            {
                // A sapper read: counted once a building (a new one, or the same one sapped again after its sapper came off).
                if (id != _sapperId)
                    (_sappersRead, _swungAtSapper) = (_sappersRead + 1, false);
                (_sapperId, _sapperAt, _sapperWork) = (id, at, true);
                if (IsTeleporter(id) && TeleporterStep(id, at))
                    return true;
                if (D._self.Origin.DistanceTo(at) > SwingReachOf(id))
                {
                    D.GoTo(at, MoveSpeed.Run);
                    D._verdict = "to the sapper";
                    return true;
                }

                // A teleporter is 12 u tall: aimed at its near top edge from the floor (SapperAim), as a sentry at 24 u up.
                D._look = new LookIntent(LookKind.Point, SapperAim(id, at), ActorId.None, AimPoint.Body, 0f, 0);
                D._verdict = "off the sapper";
                // A teleporter's swing is crouched: the 45 u eye brings the 48 u swing down onto its 12 u from the floor anywhere
                // in its reach and from on top of it (eye 57 u over its origin, the line ending 9 u up, inside its box). Standing
                // on it the hull passed 3 u over its top (live, ss_ai_tf_jump at c3f1e73487: 1 of 13 sappers off).
                if (IsTeleporter(id))
                    D._move = MoveIntent.Hold with { Kind = MoveKind.Crouch, CrouchOn = true };
                if (D.HoldingMelee)
                {
                    D._action = new ActionIntent(ActionKind.Fire, FireStyle.Spray, 0, 0);
                    D._friendFire = true;
                    _sapperSwings++;
                    _swungAtSapper = true;
                }

                return true;
            }

            if (!HasNest)
                return false;
            if (D._self.Origin.DistanceTo(_nestAt) > NestLeash)
            {
                D.GoTo(_nestAt, MoveSpeed.Run);
                D._verdict = "back to the nest";
                return true;
            }

            D.StandApart(_nestAt, NestStand);
            // By the nest with nothing in sight it watches the nest, where a Spy comes to sap (live, cp_granary at
            // 577acd68d3: a Pybro left to the path's look saw its own buildings in a median 44.5 decides a game, of about
            // 3,000, and read 1 of 19 saps). The Watch names the nest (Ticks), so its sway is one stimulus.
            if (!D._targetSighted)
                D._look = new LookIntent(LookKind.Watch, _nestAt + new AiVector(0f, 0f, NestWatchHeight), ActorId.None, AimPoint.Body, 0f, _nestId + 2);
            D._verdict = "by the nest";
            return true;
        }

        /// <summary>A sapper the Pybro swung at, now seen off the building that still stands: one sapper removed.</summary>
        private void NoteSapperGone()
        {
            if (_sapperId < 0)
                return;
            foreach (KnownBuilding b in D.FriendlyBuildings)
            {
                if (b.Id != _sapperId || b.Last != D._now)
                    continue;
                if ((b.Flags & (int)TFBuildingFlags.Sapped) == 0)
                {
                    _sappersRemoved += _swungAtSapper ? 1 : 0;
                    (_sapperId, _swungAtSapper) = (-1, false);
                }

                return;
            }
        }

        /// <summary>The melee out for the sapper (the hands' own, in place of the general lull's).</summary>
        private bool PybroHands()
        {
            if (!_sapperWork || !SapperMelee(out int melee) || D._self.Origin.DistanceTo(_sapperAt) > SapperMeleeNear)
                return false;
            if (melee != D._self.ActiveWeapon && !D.Busy && D._now >= D._handsAt && D._action.Kind == ActionKind.None)
                D.Select(melee);
            return true;
        }

        /// <summary>
        /// The spy check: with nothing in sight and the flamethrower out, a teammate within <see cref="SpyCheckNear"/> of the
        /// nest and <see cref="SpyCheckReach"/> of the bot, not puffed in the last <see cref="SpyCheckEverySeconds"/>, gets a
        /// puff (the trigger held at him this decide). True when it puffed.
        /// </summary>
        private bool SpyCheck()
        {
            if (!IsPybro || !HasNest || D._targetSighted || D.Busy || !HoldingFlamethrower || D._action.Kind != ActionKind.None)
                return false;
            foreach (ref readonly ActorFacts f in D._view.Sighted)
            {
                if (!TeamRule.Friends(D._self.Team, f.Team) || f.Id == D._bot || f.Origin.DistanceTo(_nestAt) > SpyCheckNear
                    || D._self.Origin.DistanceTo(f.Origin) > SpyCheckReach || CheckedLately(f.Id.Slot))
                    continue;
                FireAtFriend(f.Id, f.Origin + new AiVector(0f, 0f, 40f));
                (_checkedIds[_checkedNext], _checkedAt[_checkedNext]) = (f.Id.Slot, D._now);
                _checkedNext = (_checkedNext + 1) % _checkedIds.Length;
                _spyChecks++;
                return true;
            }

            return false;
        }

        private bool CheckedLately(int slot)
        {
            for (int i = 0; i < _checkedIds.Length; i++)
            {
                if (_checkedIds[i] == slot && _checkedAt[i].Value != 0 && D.SecondsSince(_checkedAt[i]) < SpyCheckEverySeconds)
                    return true;
            }

            return false;
        }

        /// <summary>Counts a kill of a Spy near the nest: the bot's own kill while its target was a Spy (drawn so, or unmasked) by the nest.</summary>
        private void NoteNestKills()
        {
            if (!IsPybro)
                return;
            if (D._memory.OwnKills.Last != _killsSeen)
            {
                _killsSeen = D._memory.OwnKills.Last;
                if (_targetSpy && HasNest && _targetSpyAt.DistanceTo(_nestAt) <= NestSpyKillNear)
                    _nestSpyKills++;
            }

            if (D._target is { } t && D._targetSighted)
                (_targetSpy, _targetSpyAt) = (TargetClass == TFClass.Spy || t.Unmasked(D._now, D._tick), D._targetPos);
            else if (D._target is null)
                _targetSpy = false;
        }

        /// <summary>The Pybro's weights: the objectives low while it keeps a nest, a fight far from the nest low.</summary>
        private float PybroWeigh(string branch)
        {
            // The weights are asked before the class branch's score: the nest is picked for this decide here as well.
            PickNest();
            if (!IsPybro || !HasNest)
                return 1f;
            if (branch is Fetch or Defend or Escort or PointsBranch or TeamBranch)
                return NestObjectiveWeight;
            return branch == Fight && D._target is not null && D._targetPos.DistanceTo(_nestAt) > NestChase ? 0.3f : 1f;
        }

        private void CountPybro(List<KeyValuePair<string, long>> into)
        {
            into.Add(new("pyro.nest_decides", _nestDecides));
            into.Add(new("pyro.engineer_decides", _engineerDecides));
            into.Add(new("pyro.nest_near_decides", _nestNearDecides));
            into.Add(new("pyro.spy_checks", _spyChecks));
            into.Add(new("pyro.sappers_read", _sappersRead));
            into.Add(new("pyro.sapper_swings", _sapperSwings));
            into.Add(new("pyro.sappers_removed", _sappersRemoved));
            into.Add(new("pyro.nest_spy_kills", _nestSpyKills));
        }

        private void PybroDied()
        {
            (_nestId, _sapperId, _sapperWork, _swungAtSapper, _targetSpy, _forgottenNest, _nestSeenEmpty) = (-1, -1, false, false, false, -1, 0);
            _engineer = ActorId.None;
        }
    }
}
