using TF2.Shared;

namespace SourceSharp.Ai.TF2.Trees;

/// <summary>The Heavy's defending places in CTF (round2.md §5 "Heavy": he holds the intel room and the bridge on ctf_2fort).</summary>
public static partial class TFHeavyClass
{
    /// <summary>The intel room's hold: this far along the walk from his flag toward the enemy's, inside the room, facing its way out.</summary>
    public const float RoomOut = 192f;

    /// <summary>
    /// The bridge's hold: this share of the walk from his flag to the enemy's, on the dry way (no water cell), facing the way on.
    /// On ctf_2fort (the tree's nav, walked from each flag: 16,236 and 16,308 of graph cost) the dry way runs from the intel room
    /// up the stairs, down into the courtyard and over the bridge along x 72; 0.42 of it is his own half of the bridge, (72, 340,
    /// 4) for red and (72, -360, 1) for blue, the middle at 0.443 (y -40 and -24).
    /// </summary>
    public const float BridgeShare = 0.42f;

    /// <summary>A hold faces the point this far further along the walk toward the enemy's flag.</summary>
    public const float FaceAhead = 384f;
}

public sealed partial class TFDecider
{
    /// <summary>
    /// The Heavy's defending places (ClassPlay's <see cref="ClassPlay.DefendSpot"/>): a defending Heavy holds one place for his
    /// life, not a point drawn anew by the flag every 6 s. The Siege Heavy (the Brass Beast, 44 u/s spun) holds the intel room,
    /// every other the bridge, each facing the way the enemy comes. Both lie on the walk from his flag to the enemy's (the map's
    /// own graph, so a player's knowledge of the map), worked out once for the flags' places. A Heavy defends only when his
    /// team deals him Defend, the Siege too: the coordinator's ruling (2026-11-27) on review r3hvy M3, by the standing measure
    /// (a pinned Siege a team on ctf_2fort, 6 runs at 4281f1f41b: the team first to the enemy flag at a median 50.5 s against
    /// Standard's 33.0 s), and stock has no CTF defender (every Heavy fetches, tf_bot_scenario_monitor.cpp:246-251).
    /// </summary>
    private sealed partial class HeavyPlay
    {
        private (AiVector At, float Yaw)? _holdRoom, _holdBridge;
        private bool _holdsKnown;
        private AiVector _holdsFlag;
        private long _roomDecides, _bridgeDecides;
        private FlowField? _holdField;
        private HashSet<int>? _water;

        /// <summary>Whether this Heavy holds the intel room (the Siege's) rather than the bridge.</summary>
        private bool HoldsRoom => Archetype == TFHeavyClass.Siege;

        public override (AiVector At, float Yaw)? DefendSpot(AiVector flag)
        {
            if ((!_holdsKnown || _holdsFlag.DistanceTo(flag) > 1f) && !LearnHolds(flag))
                return null;
            bool room = HoldsRoom || _holdBridge is null;
            (AiVector At, float Yaw)? spot = room ? _holdRoom : _holdBridge;
            if (spot is { } s && D._self.Origin.DistanceTo(s.At) < ArriveUnits)
            {
                if (room)
                    _roomDecides++;
                else
                    _bridgeDecides++;
            }

            return spot;
        }

        /// <summary>
        /// The room's and the bridge's holds for his flag at <paramref name="flag"/>: the walk from it to the enemy's flag at home
        /// along the dry way (<see cref="FlowField"/> to the enemy's flag, water avoided). False until both flags are seen at
        /// home and the level has a graph; with no dry way both are none.
        /// </summary>
        private bool LearnHolds(AiVector flag)
        {
            if (D._graph is not { } graph || D._enemyFlag is not { State: ObjectiveState.Home } enemy)
                return false;
            (_holdsKnown, _holdsFlag, _holdRoom, _holdBridge) = (true, flag, null, null);
            var up = new AiVector(0f, 0f, 1f);
            CellId start = graph.FindCell(flag + up), goal = graph.FindCell(enemy.Position + up);
            if (!start.IsValid || !goal.IsValid)
                return true;
            if (_water is null)
            {
                _water = new HashSet<int>();
                for (int c = 0; c < graph.CellCount; c++)
                {
                    if ((graph.Cell(c).Flags & NavCellFlags.Water) != 0)
                        _water.Add(c);
                }
            }

            _holdField ??= new FlowField();
            _holdField.Build(graph, goal, ClearanceClass.Crouch, new NavObstacleState(graph.ObstacleCount), _water);
            float total = _holdField.CostAt(start.Index);
            if (!float.IsFinite(total) || total <= 0f)
                return true;
            _holdRoom = HoldAt(graph, start, total, MathF.Min(TFHeavyClass.RoomOut, total * 0.5f));
            _holdBridge = HoldAt(graph, start, total, total * TFHeavyClass.BridgeShare);
            return true;
        }

        /// <summary>The hold <paramref name="along"/> of the walk from <paramref name="start"/>, facing the walk <see cref="TFHeavyClass.FaceAhead"/> further on.</summary>
        private (AiVector At, float Yaw)? HoldAt(NavGraph graph, CellId start, float total, float along)
        {
            if (WalkTo(graph, start, total, along) is not { } at)
                return null;
            AiVector ahead = WalkTo(graph, start, total, MathF.Min(total, along + TFHeavyClass.FaceAhead)) ?? at;
            float yaw = MathF.Atan2(ahead.Y - at.Y, ahead.X - at.X) * (180f / MathF.PI);
            return (at, yaw);
        }

        /// <summary>The centre of the first cell on the walk from <paramref name="start"/> at least <paramref name="along"/> from it, or null off the field.</summary>
        private AiVector? WalkTo(NavGraph graph, CellId start, float total, float along)
        {
            CellId c = start;
            for (int steps = 0; c.IsValid && steps < graph.CellCount; steps++)
            {
                if (total - _holdField!.CostAt(c.Index) >= along)
                    return graph.Cell(c).Centre;
                c = _holdField.NextFrom(c.Index);
            }

            return null;
        }

        private void CountHolds(List<KeyValuePair<string, long>> into)
        {
            into.Add(new("heavy.defend_room_decides", _roomDecides));
            into.Add(new("heavy.defend_bridge_decides", _bridgeDecides));
        }
    }
}
