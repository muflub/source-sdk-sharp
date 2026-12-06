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
        /// A teleporter's swing reach: it is 12 u tall, and aimed at from 60 u the swing's hull, 18 u under its line's end 48 u
        /// out of a 68 u eye, passes 15 u over it; from 40 u it reaches (review r3pyr, question 4).
        /// </summary>
        public const float TeleporterSwingReach = 40f;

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

            AiVector eye = D.OwnEye;
            AiVector spot = _nestAt + new AiVector(0f, 0f, 24f);
            return eye.DistanceTo(spot) < NestGoneNear && VisionMath.InCone(eye, Forward(D._self.Eye), spot, NestGoneFovDeg);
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

        /// <summary>Where on building <paramref name="id"/> the swing aims: 24 u up, a teleporter's 6.</summary>
        private float SapperAimHeight(int id) => IsTeleporter(id) ? 6f : 24f;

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
        /// <see cref="SapperHoldSeconds"/> ago at most.
        /// </summary>
        private bool HeldSapper(out KnownBuilding b)
        {
            b = default;
            if (_sapperId < 0)
                return false;
            foreach (KnownBuilding k in D.FriendlyBuildings)
            {
                if (k.Id == _sapperId && (k.Flags & (int)TFBuildingFlags.Sapped) != 0 && D.SecondsSince(k.Last) <= SapperHoldSeconds)
                {
                    b = k;
                    return true;
                }
            }

            return false;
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
                if (D._self.Origin.DistanceTo(at) > SwingReachOf(id))
                {
                    D.GoTo(at, MoveSpeed.Run);
                    D._verdict = "to the sapper";
                    return true;
                }

                // A teleporter is 12 u tall: the hull clears it at the sentry's 24 u, so aim at its top.
                D._look = new LookIntent(LookKind.Point, at + new AiVector(0f, 0f, SapperAimHeight(id)), ActorId.None, AimPoint.Body, 0f, 0);
                D._verdict = "off the sapper";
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
