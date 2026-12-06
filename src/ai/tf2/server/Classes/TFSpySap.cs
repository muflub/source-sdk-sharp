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
    /// The Spy's sapper (stock <c>CTFBotSpySap::Update</c>, tf_bot_spy_sap.cpp:40-150, and <c>CTFBot::GetNearestKnownSappableTarget</c>,
    /// tf_bot.cpp:4485-4508), on what the Spy's own client draws: the enemy buildings it saw, where and as it saw them (a
    /// sapper on one is a model every client draws, round 2's S7), kept here and nowhere else.
    /// <list type="bullet">
    /// <item>The target: the nearest unsapped enemy building within <see cref="SapTargetRange"/>, whatever its kind, as stock's
    /// sap retargets every update (tf_bot_spy_sap.cpp:40-47); with none so near, the enemy sentry it knows of, unsapped, at
    /// any distance (the sap stock's infiltrate starts at <c>GetEnemySentry</c>, tf_bot_spy_infiltrate.cpp:75-79).</item>
    /// <item>The building's Engineer within <see cref="EngineerFirstRange"/> and between the Spy and it is stabbed first
    /// (stock :70-78); with everything near sapped, a nearby Engineer is the victim (stock :128-140).</item>
    /// <item>Round 2's counter (round2.md §6, "a Pybro by a nest"): a building with an enemy Pyro seen near it is guarded
    /// until the Spy sees it again with no Pyro by it; no Spy goes to sap it, and none saps it in reach.</item>
    /// </list>
    /// </summary>
    internal sealed partial class SpyPlay
    {
        /// <summary>Stock's sappable-target reach (<c>GetNearestKnownSappableTarget</c>'s 500 u, tf_bot.cpp:4491).</summary>
        public const float SapTargetRange = 500f;

        /// <summary>Stock's Engineer-first reach (tf_bot_spy_sap.cpp:72: <c>nearbyRange</c> 150).</summary>
        public const float EngineerFirstRange = 150f;

        /// <summary>How near the line to the building an Engineer stands to be "between" (the cosine of the angle off it, about 45°).</summary>
        public const float BetweenCosine = 0.7f;

        /// <summary>
        /// The counter: an enemy Pyro seen this near a building guards it (the lane's rule, to measure). A Pyro seen within
        /// <see cref="GuardSeconds"/> counts as by it still: a building and its Pyro are not always in one view.
        /// </summary>
        public const float GuardReach = 400f, GuardSeconds = 3f;

        /// <summary>A remembered building unseen this long while the Spy stands within <see cref="ForgetNear"/> of it is gone; unseen <see cref="ForgetSeconds"/>, forgotten.</summary>
        public const float ForgetNear = 300f, ForgetUnseenSeconds = 2f, ForgetSeconds = 60f;

        /// <summary>
        /// A look over the nest (the guard's trace, review r3-spy-2 finding 2): the Spy saps a building, and opens a guarded one,
        /// only once it has had it in sight without a break for its own eyes' recognition of a body in view (its Alertness's or
        /// its streak's, VisionCurves) and this margin. A building is seen at once and a Pyro beside it only after the eyes take
        /// him in: in the traced guard arm (fix round 2) both Spies sapped a nest with its Pyro posted 66 u off, never having
        /// seen a Pyro there. The lane's fixed 0.75 s (the slowest recognition, 0.72 s) held every bot to the easiest's eyes
        /// (batch 14 ruling, 2026-11-27).
        /// </summary>
        public const float SapLookMargin = 0.1f;

        /// <summary>The look over a building this bot needs now: its recognition and <see cref="SapLookMargin"/>.</summary>
        private float SapLookSeconds => D.RecognizeNow + SapLookMargin;

        /// <summary>A sighting broken longer than this starts the look again.</summary>
        public const float SightBreakSeconds = 0.25f;

        private bool LookedOver(in EnemyBuilding b) => b.Last == D._now && (D._now - b.SeenSince) * D._tick >= SapLookSeconds;

        /// <summary>A sap sent at a building that reads sapped within this long was the Spy's.</summary>
        public const float PlacedSeconds = 2f;

        /// <summary>With nothing left to sap near, an Engineer within this of a building the Spy sapped is its victim (stock takes any Engineer it knows of).</summary>
        public const float EngineerNearSapped = 500f;

        /// <summary>
        /// What the Engineer by a sapped building weighs over the pub order (a priority is at most 2.5). The Engineer between the
        /// Spy and its target needs none: within 150 u he is inside the close range, where the nearest is the target.
        /// </summary>
        public const float EngineerAfterBonus = 3f;

        /// <summary>The buildings the Spy remembers at once: four for each of three Engineers.</summary>
        public const int RememberedEnemyBuildings = 12;

        private struct EnemyBuilding
        {
            public int Id, Type, Owner, Flags;
            public AiVector At;
            public Tick Last, SentAt;

            /// <summary>When the Spy's present unbroken sighting of it began: a look over the nest is <see cref="SapLookSeconds"/> of it.</summary>
            public Tick SeenSince;
            public bool Mine;

            /// <summary>An enemy Pyro was by it, and the Spy has not seen it since with none by it (review r3-spy finding 4: a 3 s guard yo-yoed).</summary>
            public bool Guarded;

            /// <summary>It was guarded at some time since the Spy first saw it: the batch's "sapped once guarded".</summary>
            public bool EverGuarded;
        }

        private readonly EnemyBuilding[] _enemyBuildings = new EnemyBuilding[RememberedEnemyBuildings];
        private int _enemyBuildingCount;
        // The enemy Pyros seen, one entry a Pyro (by the actor the Spy saw), the latest sighting each.
        private readonly (ActorId Id, AiVector At, Tick Last)[] _pyros = new (ActorId, AiVector, Tick)[8];
        private int _sappersPlaced, _sappedGone, _guardedSkips, _engineerFirst, _placedOnceGuarded, _sapsPyroSeenBefore, _sapsPyroNever, _feedGone, _sappedFed;

        private bool IsSapped(in EnemyBuilding b) => (b.Flags & (int)TFBuildingFlags.Sapped) != 0;

        /// <summary>
        /// Reads this decide's view into the Spy's memory of enemy buildings and of the enemy Pyros it saw. Once a decide, in
        /// OneShots, before the sapper; the target choice and the tree run before OneShots, so TargetBonus, PlaceUtility and
        /// GoPlace read the previous decide's memory (review r3-spy: one decide late, harmless).
        /// </summary>
        internal void SeeEnemyBuildings()
        {
            foreach (ref readonly ActorFacts f in D._view.Sighted)
            {
                if (f.Class != (int)TFClass.Pyro || TeamRule.Friends(D._self.Team, f.Team))
                    continue;
                int slot = 0;
                for (int i = 0; i < _pyros.Length; i++)
                {
                    if (_pyros[i].Id == f.Id)
                    {
                        slot = i;
                        break;
                    }

                    if (_pyros[i].Last < _pyros[slot].Last)
                        slot = i;
                }

                _pyros[slot] = (f.Id, f.Origin, D._now);
            }

            foreach (ref readonly ThingFacts t in D._view.Things)
            {
                if (t.Kind != ThingKind.Building || !TeamRule.IsGameTeam(t.Team) || t.Team == D._self.Team)
                    continue;
                int at = Find(t.Id);
                if (at < 0)
                    at = Free();
                ref EnemyBuilding b = ref _enemyBuildings[at];
                bool wasSapped = b.Id == t.Id && IsSapped(in b);
                if (b.Id != t.Id)
                    b = new EnemyBuilding { Id = t.Id };
                if (b.SeenSince.Value == 0 || (D._now - b.Last) * D._tick > SightBreakSeconds)
                    b.SeenSince = D._now;
                (b.Type, b.Owner, b.Flags, b.At, b.Last) = (t.Type, t.OwnerSlot, t.Flags, t.Origin, D._now);
                if (!wasSapped && IsSapped(in b) && b.SentAt.Value > 0 && (D._now - b.SentAt) * D._tick <= PlacedSeconds)
                {
                    b.Mine = true;
                    _sappersPlaced++;
                    if (b.EverGuarded)
                        _placedOnceGuarded++;
                }
            }

            // The guard: a Pyro by a building guards it; seen with none by it, it is open again; unseen, it stays as it was.
            for (int i = 0; i < _enemyBuildingCount; i++)
            {
                ref EnemyBuilding b = ref _enemyBuildings[i];
                bool pyro = PyroNear(b.At);
                if (pyro)
                    b.Guarded = true;
                else if (b.Last == D._now && LookedOver(in b))
                    b.Guarded = false;
                b.EverGuarded |= b.Guarded;
            }

            // Destroyed in the kill feed (object_destroyed, every client's feed): gone, whatever the Spy last saw of it.
            foreach ((int thing, Tick when) in D._memory.BuildingsFed)
            {
                int fed = when.Value > 0 ? Find(thing) : -1;
                if (fed < 0)
                    continue;
                _feedGone++;
                // A building the Spy sapped and the feed names destroyed: the sap's own tally (review r3-spy: spy.sapped_gone
                // counts a sapped building unseen 2 s nearby, which a Spy turning to its Engineer also is).
                if (_enemyBuildings[fed].Mine && IsSapped(in _enemyBuildings[fed]))
                    _sappedFed++;
                _enemyBuildings[fed] = _enemyBuildings[--_enemyBuildingCount];
            }

            // Gone: unseen a while though the Spy stands by it; forgotten: unseen long.
            for (int i = _enemyBuildingCount - 1; i >= 0; i--)
            {
                ref EnemyBuilding b = ref _enemyBuildings[i];
                float unseen = (D._now - b.Last) * D._tick;
                bool gone = unseen >= ForgetUnseenSeconds && D._self.Origin.DistanceTo(b.At) <= ForgetNear;
                if (!gone && unseen < ForgetSeconds)
                    continue;
                if (gone && b.Mine && IsSapped(in b))
                    _sappedGone++;
                _enemyBuildings[i] = _enemyBuildings[--_enemyBuildingCount];
            }
        }

        private int Find(int id)
        {
            for (int i = 0; i < _enemyBuildingCount; i++)
            {
                if (_enemyBuildings[i].Id == id)
                    return i;
            }

            return -1;
        }

        private int Free()
        {
            if (_enemyBuildingCount < _enemyBuildings.Length)
            {
                _enemyBuildings[_enemyBuildingCount] = default;
                return _enemyBuildingCount++;
            }

            int oldest = 0;
            for (int i = 1; i < _enemyBuildingCount; i++)
            {
                if (_enemyBuildings[i].Last < _enemyBuildings[oldest].Last)
                    oldest = i;
            }

            return oldest;
        }

        /// <summary>Whether an enemy Pyro was ever seen within <see cref="GuardReach"/> of <paramref name="at"/> (his latest sighting).</summary>
        private bool PyroEverNear(AiVector at)
        {
            foreach ((ActorId id, AiVector p, Tick last) in _pyros)
            {
                if (id.IsValid && last.Value > 0 && p.DistanceTo(at) <= GuardReach)
                    return true;
            }

            return false;
        }

        /// <summary>Whether an enemy Pyro was seen within <see cref="GuardReach"/> of <paramref name="at"/> in the last <see cref="GuardSeconds"/>.</summary>
        internal bool PyroNear(AiVector at)
        {
            foreach ((ActorId _, AiVector p, Tick last) in _pyros)
            {
                if (last.Value > 0 && (D._now - last) * D._tick <= GuardSeconds && p.DistanceTo(at) <= GuardReach)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// The building to sap (stock's order): the nearest unsapped enemy building within <see cref="SapTargetRange"/>, else the
        /// nearest unsapped enemy sentry it remembers at any distance; never a guarded one. False for none.
        /// </summary>
        private bool SapTarget(out int index) => SapTarget(out index, SapTargetRange, inSight: false);

        /// <summary>
        /// The nearest over the buildings in sight now within <paramref name="range"/> (<paramref name="inSight"/>), or over every
        /// one remembered, with the far sentry after them.
        /// </summary>
        private bool SapTarget(out int index, float range, bool inSight)
        {
            index = -1;
            float bestSentry = float.MaxValue, best = range;
            int sentry = -1;
            for (int i = 0; i < _enemyBuildingCount; i++)
            {
                ref EnemyBuilding b = ref _enemyBuildings[i];
                if (IsSapped(in b) || (inSight && b.Last != D._now) || b.Guarded)
                    continue;
                float d = D._self.Origin.DistanceTo(b.At);
                if (!inSight && b.Type == (int)TFThingType.Sentry && d < bestSentry)
                    (bestSentry, sentry) = (d, i);
                if (d < best)
                    (best, index) = (d, i);
            }

            if (index < 0)
                index = sentry;
            return index >= 0;
        }

        /// <summary>
        /// The building's own Engineer in sight within <see cref="EngineerFirstRange"/>, between the Spy and the building
        /// (stock :70-78): his actor, to stab before the sap. The owner is the name the building's target ID shows. Stock
        /// suspends the sap into <c>CTFBotSpyAttack</c>, the Spy's fight here. The port's own stall rule ends the hold: the
        /// Engineer that fight let go (<see cref="LetGoActor"/>, that actor only: facing the Spy, no swing for twice
        /// <see cref="StallSeconds"/>) holds the sap no longer, and the sap goes on with him alive. Stock's attack has no stall
        /// exit and would suspend the sap again (docs/divergences.md; coordinator ruling 2026-12-05: without it the Spy held
        /// for good where the port's attack stalls).
        /// </summary>
        private bool EngineerFirst(int index, out ActorId engineer)
        {
            engineer = ActorId.None;
            ref EnemyBuilding b = ref _enemyBuildings[index];
            AiVector toBuilding = b.At - D._self.Origin;
            foreach (ref readonly ActorFacts f in D._view.Sighted)
            {
                if (f.Class != (int)TFClass.Engineer || TeamRule.Friends(D._self.Team, f.Team) || (b.Owner > 0 && f.NameSlot != b.Owner)
                    || LetGoActor(f.Id))
                    continue;
                AiVector toEngineer = f.Origin - D._self.Origin;
                if (toEngineer.Length > EngineerFirstRange || toEngineer.Length >= toBuilding.Length
                    || toEngineer.Normalised().Dot(toBuilding.Normalised()) < BetweenCosine)
                    continue;
                engineer = f.Id;
                return true;
            }

            return false;
        }

        /// <summary>What the sapper's rules add to a victim: with nothing left to sap near, an Engineer by a building the Spy sapped (stock :128-140).</summary>
        private float SapperVictimBonus(KnownActor target)
        {
            if (target.ClassBelieved != (int)TFClass.Engineer || SapTarget(out _) || !D._view.TryActor(target.Id, out ActorFacts f))
                return 0f;
            for (int i = 0; i < _enemyBuildingCount; i++)
            {
                if (_enemyBuildings[i].Mine && IsSapped(in _enemyBuildings[i]) && _enemyBuildings[i].At.DistanceTo(f.Origin) <= EngineerNearSapped)
                    return EngineerAfterBonus;
            }

            return 0f;
        }

        /// <summary>
        /// The sapper in reach (every Spy, stock's infiltrate saps what it meets): the sap target in sight inside
        /// <see cref="SapReach"/>, looked at, gets the <c>sap</c> verb; not while its Engineer stands between (he is stabbed
        /// first), not a sapped or guarded building.
        /// </summary>
        private bool Sap()
        {
            if (D._now < _sapAt || Cloaked || !SapTarget(out int index, SapReach, inSight: true))
                return false;
            ref EnemyBuilding b = ref _enemyBuildings[index];
            if (!LookedOver(in b))
                return false;
            if (EngineerFirst(index, out _))
            {
                _engineerFirst++;
                return false;
            }

            D._look = new LookIntent(LookKind.Point, b.At + new AiVector(0f, 0f, 20f), ActorId.None, AimPoint.Body, 0f, 0);
            if (!Send(Row(ref _sapRow, TFSpyClass.Sap)))
                return false;
            _saps++;
            b.SentAt = D._now;
            // Why this building was open, for the guard's trace: a Pyro the Spy saw by it before (older than the guard's 3 s), or none ever.
            if (PyroEverNear(b.At))
                _sapsPyroSeenBefore++;
            else
                _sapsPyroNever++;
            _sapAt = D._now + (int)(1f / D._tick);
            return true;
        }

        /// <summary>
        /// The Saboteur's place: its sap target; else a sentry the bot knows of only from the decider's list (a teammate's
        /// call), not where it saw a sapped building and not guarded.
        /// </summary>
        private bool SaboteurPlace(out AiVector at)
        {
            at = default;
            if (SapTarget(out int index))
            {
                at = _enemyBuildings[index].At;
                return true;
            }

            float best = float.MaxValue;
            foreach (SeenSentry s in D.Sentries)
            {
                float dist = D._self.Origin.DistanceTo(s.At);
                if (dist < best && !GuardedAt(s.At) && !SappedNear(s.At))
                    (best, at) = (dist, s.At);
            }

            return best < float.MaxValue;
        }

        /// <summary>A sentry the decider knows of is guarded when a remembered building there is, or a Pyro was seen by it of late.</summary>
        private bool GuardedAt(AiVector at)
        {
            for (int i = 0; i < _enemyBuildingCount; i++)
            {
                if (_enemyBuildings[i].Guarded && _enemyBuildings[i].At.DistanceTo(at) <= 64f)
                    return true;
            }

            return PyroNear(at);
        }

        private bool SappedNear(AiVector at)
        {
            for (int i = 0; i < _enemyBuildingCount; i++)
            {
                if (IsSapped(in _enemyBuildings[i]) && _enemyBuildings[i].At.DistanceTo(at) <= 64f)
                    return true;
            }

            return false;
        }

        /// <summary>Whether an unsapped building the Spy remembers within <see cref="SapTargetRange"/> is guarded now: the counter's decides.</summary>
        private bool GuardedNear()
        {
            for (int i = 0; i < _enemyBuildingCount; i++)
            {
                ref EnemyBuilding b = ref _enemyBuildings[i];
                if (!IsSapped(in b) && D._self.Origin.DistanceTo(b.At) <= SapTargetRange && b.Guarded)
                    return true;
            }

            return false;
        }

        /// <summary>Whether the sap target is within <paramref name="range"/>: the cloak drops short of it.</summary>
        /// <remarks>
        /// Only a target the Spy saw in the last <see cref="SapSightSeconds"/> (review r3-spy point 8): one remembered behind a
        /// wall or on a floor above, up to a minute old, held every archetype's cloak off for 650 u around it.
        /// </remarks>
        private bool SapTargetWithin(float range)
            => SapTarget(out int index) && (D._now - _enemyBuildings[index].Last) * D._tick <= SapSightSeconds
               && D._self.Origin.DistanceTo(_enemyBuildings[index].At) <= range;

        /// <summary>The sap target counts for the cloak's rule while the Spy saw it this recently.</summary>
        public const float SapSightSeconds = 1f;

        private void CountSapper(List<KeyValuePair<string, long>> into)
        {
            into.Add(new("spy.sappers_placed", _sappersPlaced));
            into.Add(new("spy.sapped_gone", _sappedGone));
            into.Add(new("spy.guarded_decides", _guardedSkips));
            into.Add(new("spy.engineer_first", _engineerFirst));
            into.Add(new("spy.placed_once_guarded", _placedOnceGuarded));
            into.Add(new("spy.saps_pyro_seen_before", _sapsPyroSeenBefore));
            into.Add(new("spy.saps_pyro_never", _sapsPyroNever));
            into.Add(new("spy.feed_gone", _feedGone));
            into.Add(new("spy.sapped_fed", _sappedFed));
        }
    }
}
