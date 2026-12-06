using SourceSharp.Ai.TF2.Senses;
using TF2.Shared;

namespace SourceSharp.Ai.TF2.Trees;

public sealed partial class TFDecider
{
    /// <summary>
    /// The Pyroshark (round 2 §5, the subclass guide's "Pyroshark": any flamethrower, a shotgun, the Neon Annihilator): on a
    /// map with water it waits in the water beside the enemy's way across, and strikes a wet enemy with the Neon
    /// Annihilator, which crits the wet (<c>crit_vs_wet_players</c>; round 2's S4 Wet in the view). Its water is the map's
    /// water cell (the nav graph's <see cref="NavCellFlags.Water"/>) nearest the middle of the map's objectives, within
    /// <see cref="SharkWaterReach"/> of it: on ctf_2fort the moat under the bridge, which every crossing passes. A map with
    /// none leaves it the stock Pyro's play. It waits with nothing in sight; a target in sight that is not wet it fights with
    /// fire as every Pyro (it leaves the water to fight when it must); a wet one within <see cref="SharkStrikeReach"/> it
    /// takes the sign to. A wait with nothing in sight ends after <see cref="SharkWaitSeconds"/>: it then plays the objectives as
    /// every Pyro for <see cref="SharkAwaySeconds"/> before it may wait again (review r3pyr, question 5: an uncapped wait kept a
    /// shark off the objective in 5 of 6 runs).
    /// </summary>
    private sealed partial class PyroPlay
    {
        /// <summary>The water must lie within this of the objectives' middle to be the enemy's way across.</summary>
        public const float SharkWaterReach = 1500f;

        /// <summary>The wait in the water outweighs the objectives (0.8 and under); a fight in sight takes it out.</summary>
        public const float SharkWaitUtility = 0.75f;

        /// <summary>Already in the water this near its water cell, the Pyroshark waits where it stands.</summary>
        public const float SharkWaterNear = 300f;

        /// <summary>A wet target this near gets the Neon Annihilator (its swing's reach and a few steps).</summary>
        public const float SharkStrikeReach = 300f;

        /// <summary>A wait for the water with nothing in sight lasts at most this long, its clock running from when the bot sets off for it (the walk there counts).</summary>
        public const float SharkWaitSeconds = 40f;

        /// <summary>After a wait that ran out, the Pyroshark plays the objectives this long before it waits again.</summary>
        public const float SharkAwaySeconds = 60f;

        /// <summary>The melee item attribute that crits the wet.</summary>
        public const string WetCrits = "crit_vs_wet_players";

        private NavGraph? _sharkGraph;
        private int _sharkCell = -1;
        private bool _sharkPicked;
        private long _waterDecides, _wetStrikes, _waterKills, _sharkWaits, _sharkWaitCaps;
        private Tick _sharkKillsSeen, _sharkWaitFrom, _sharkAwayUntil;

        private bool IsShark => Archetype == TFPyroClass.Pyroshark;

        /// <summary>The Pyroshark's water cell (-1 for none on this map), picked once per graph.</summary>
        private int SharkWater()
        {
            if (D._graph is not { } graph)
                return -1;
            if (ReferenceEquals(graph, _sharkGraph) && _sharkPicked)
                return _sharkCell;
            (_sharkGraph, _sharkCell) = (graph, -1);
            if (D._view.Objectives is not { } objectives || objectives.All.Length == 0)
                return -1;
            _sharkPicked = true;
            AiVector middle = default;
            foreach (Objective o in objectives.All)
                middle += o.Position;
            middle *= 1f / objectives.All.Length;
            _sharkCell = NearestWater(graph, middle, SharkWaterReach);
            return _sharkCell;
        }

        /// <summary>The water cell a body stands in nearest <paramref name="at"/> within <paramref name="reach"/>; -1 for none.</summary>
        internal static int NearestWater(NavGraph graph, AiVector at, float reach)
        {
            int best = -1;
            float bestDistance = reach;
            for (int i = 0; i < graph.CellCount; i++)
            {
                NavCell c = graph.Cell(i);
                if ((c.Flags & NavCellFlags.Water) == 0 || !c.Admits(ClearanceClass.Stand))
                    continue;
                float d = c.Centre.DistanceTo(at);
                if (d < bestDistance)
                    (best, bestDistance) = (i, d);
            }

            return best;
        }

        /// <summary>Whether the bot stands in a water cell now.</summary>
        private bool InWater
        {
            get
            {
                if (D._graph is not { } graph)
                    return false;
                CellId here = graph.FindCell(D._self.Origin + new AiVector(0f, 0f, 8f));
                return here.IsValid && (graph.Cell(here.Index).Flags & NavCellFlags.Water) != 0;
            }
        }

        /// <summary>Whether the target in sight is drawn wet.</summary>
        private bool TargetWet
            => D._target is { } t && D._view.TryActor(t.Id, out ActorFacts f) && (f.Conditions & ActorConditions.Wet) != 0;

        /// <summary>Whether the kit's melee crits the wet (the Neon Annihilator).</summary>
        private bool WetMelee(out int kind)
        {
            kind = -1;
            if (D.Kit is not { } kit || !kit.TryWielded(TFLoadoutSlot.Melee, out TFKitItem melee) || !melee.Has(WetCrits))
                return false;
            kind = melee.WeaponKind;
            return true;
        }

        /// <summary>The Pyroshark's weapon on its target in sight: the sign on a wet one within <see cref="SharkStrikeReach"/>, else none of its own (-1).</summary>
        private int SharkWeapon()
        {
            if (!IsShark || !D._targetSighted || !TargetWet || D._targetDist > SharkStrikeReach || !WetMelee(out int sign))
                return -1;
            return sign;
        }

        /// <summary>
        /// The wait in the water: with nothing in sight, on a map whose objectives have water near their middle, for
        /// <see cref="SharkWaitSeconds"/> from its start (a target in sight ends it, and the next wait starts afresh), then not
        /// for <see cref="SharkAwaySeconds"/>.
        /// </summary>
        private float SharkUtility()
        {
            if (!IsShark)
                return 0f;
            if (InWater)
                _waterDecides++;
            NoteWaterKills();
            if (D._targetSighted)
                _sharkWaitFrom = default;
            if (D._targetSighted || SharkWater() < 0 || SharkAway)
                return 0f;
            if (_sharkWaitFrom.Value != 0 && D.SecondsSince(_sharkWaitFrom) > SharkWaitSeconds)
            {
                (_sharkAwayUntil, _sharkWaitFrom) = (D._now + (int)(SharkAwaySeconds / D._tick), default);
                _sharkWaitCaps++;
                return 0f;
            }

            return SharkWaitUtility;
        }

        /// <summary>Whether a wait that ran out keeps the Pyroshark out of the water now.</summary>
        private bool SharkAway => _sharkAwayUntil.Value != 0 && D._now < _sharkAwayUntil;

        /// <summary>To the water and, there, still.</summary>
        private bool GoShark()
        {
            int cell = SharkWater();
            if (cell < 0 || D._graph is not { } graph)
                return false;
            AiVector at = graph.Cell(cell).Centre;
            _sharkWaits++;
            if (_sharkWaitFrom.Value == 0)
                _sharkWaitFrom = D._now;
            if (D._self.Origin.DistanceTo(at) > ArriveUnits && !(InWater && D._self.Origin.DistanceTo(at) <= SharkWaterNear))
            {
                D.GoTo(at, MoveSpeed.Run);
                D._verdict = "to the water";
                return true;
            }

            (D._hasGoal, D._goal) = (true, D._self.Origin);
            D._verdict = "in the water";
            return true;
        }

        /// <summary>A kill of the bot's own while it stands in the water or its target is wet.</summary>
        private void NoteWaterKills()
        {
            if (D._memory.OwnKills.Last == _sharkKillsSeen)
                return;
            _sharkKillsSeen = D._memory.OwnKills.Last;
            _waterKills += InWater ? 1 : 0;
        }

        /// <summary>The objective branches weigh <see cref="NestObjectiveWeight"/> while the Pyroshark has its water and nothing in sight.</summary>
        private float SharkWeigh(string branch)
            => IsShark && !D._targetSighted && !SharkAway && branch is (Fetch or Defend or Escort or PointsBranch or TeamBranch) && SharkWater() >= 0
                ? NestObjectiveWeight : 1f;

        private void SharkDied() => (_sharkWaitFrom, _sharkAwayUntil) = (default, default);

        private void CountShark(List<KeyValuePair<string, long>> into)
        {
            into.Add(new("pyro.water_decides", _waterDecides));
            into.Add(new("pyro.water_waits", _sharkWaits));
            into.Add(new("pyro.wet_strikes", _wetStrikes));
            into.Add(new("pyro.water_kills", _waterKills));
            into.Add(new("pyro.water_wait_caps", _sharkWaitCaps));
        }
    }
}
