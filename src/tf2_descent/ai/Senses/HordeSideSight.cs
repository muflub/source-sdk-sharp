using SourceSharp.Ai;
using TF2.Descent.Ai.Roster;

namespace TF2.Descent.Ai.Senses;

/// <summary>What a robot's sight of a robot of the other side tells (<see cref="HordeSideSight"/>): gained at <paramref name="at"/>, or lost there.</summary>
public interface IHordeSideSightSink
{
    void Gained(int body, int target, AiVector at, AiVector velocity);

    void Lost(int body, int target, AiVector at, AiVector velocity);
}

/// <summary>
/// Sight between robots of the two sides (plan_descent_logic 8.6, the coordinator's ruling of 2026-12-05): a
/// summoned ally sees the horde's robots and they see it, as <see cref="HordeVision"/> has a robot see a hero,
/// with the observer's own range, cone and recognition (<see cref="BodyEye"/>): a pair within range and the cone
/// (or within its all-round radius) is traced eye to eye (<see cref="IHordeLines.LineClear"/>), at most
/// <see cref="Budget"/> lines a tick, round-robin, a pair beyond the budget waiting at the head of the next
/// tick; clear for the observer's recognition ticks, the sight is gained; not clear for its lost-sight ticks,
/// it is lost. Robots of one side are never a pair (a pack's board tells a robot of its mates). A body with no
/// brain sees nothing and is seen by nobody; a target that goes is lost at once by everyone who held it
/// (<see cref="Drop"/>). Sized once for the pool; a tick allocates nothing.
/// </summary>
public sealed class HordeSideSight
{
    /// <summary>Lines a tick unless told otherwise: the few allies a spell summons against the bodies near them.</summary>
    public const int DefaultBudget = 16;

    private const long Never = long.MinValue;

    private readonly int _bodies;
    private readonly bool[] _candidate;
    private readonly bool[] _held;
    private readonly long[] _firstClear;
    private readonly long[] _lastClear;
    private readonly AiVector[] _lastAt;
    private readonly AiVector[] _lastVel;
    private int _cursor;

    public HordeSideSight(int budget, int bodies, bool[] candidate, bool[] held, long[] firstClear, long[] lastClear, AiVector[] lastAt,
                          AiVector[] lastVel)
    {
        Budget = budget;
        _bodies = bodies;
        _candidate = candidate;
        _held = held;
        _firstClear = firstClear;
        _lastClear = lastClear;
        _lastAt = lastAt;
        _lastVel = lastVel;
    }

    /// <summary>Sight for bodies 1 to <paramref name="lastBody"/>, at most <paramref name="budget"/> lines a tick.</summary>
    public static HordeSideSight For(int lastBody, int budget = DefaultBudget)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(budget);
        int n = lastBody + 1, pairs = n * n;
        var first = new long[pairs];
        var last = new long[pairs];
        Array.Fill(first, Never);
        Array.Fill(last, Never);
        return new HordeSideSight(budget, n, new bool[pairs], new bool[pairs], first, last, new AiVector[pairs], new AiVector[pairs]);
    }

    public int Budget { get; }

    /// <summary>Lines traced last tick, and since the level began.</summary>
    public int TracesThisTick { get; private set; }

    public long Traces { get; private set; }

    public long Gains { get; private set; }

    public long Losses { get; private set; }

    /// <summary>Whether <paramref name="body"/> holds sight of <paramref name="target"/>.</summary>
    public bool Holds(int body, int target) => (uint)body < (uint)_bodies && (uint)target < (uint)_bodies && _held[Pair(body, target)];

    /// <summary>
    /// <paramref name="body"/>'s brain is gone or new: it holds sight of nobody, and whoever held sight of it loses
    /// it now, told to <paramref name="sink"/> (none: told nobody).
    /// </summary>
    public void Drop(int body, IHordeSideSightSink? sink)
    {
        for (int o = 0; o < _bodies; o++)
        {
            int p = Pair(o, body);
            if (_held[p] && sink is not null)
            {
                Losses++;
                sink.Lost(o, body, _lastAt[p], _lastVel[p]);
            }

            Reset(p);
            Reset(Pair(body, o));
        }
    }

    /// <summary>
    /// One tick of sight: each body with an eye (<paramref name="eyes"/>, by body) against each of the other side
    /// (<paramref name="sides"/>), the target's eye its <see cref="BodyEye.Eye"/>, its feet and velocity
    /// <paramref name="feet"/> and <paramref name="velocity"/>.
    /// </summary>
    public void Run(long now, ReadOnlySpan<BodyEye> eyes, ReadOnlySpan<RobotSide> sides, ReadOnlySpan<AiVector> feet, ReadOnlySpan<AiVector> velocity,
                    IHordeLines lines, IHordeSideSightSink sink)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(sink);
        int n = Math.Min(_bodies, Math.Min(eyes.Length, Math.Min(sides.Length, Math.Min(feet.Length, velocity.Length))));
        for (int a = 1; a < n; a++)
        {
            for (int t = 1; t < n; t++)
            {
                int p = Pair(a, t);
                _candidate[p] = false;
                bool pair = a != t && eyes[a].Present && eyes[t].Present && sides[a] != sides[t];
                if (!pair)
                {
                    if (_held[p] || _firstClear[p] != Never)
                        Reset(p);
                    continue;
                }

                if (Passes(in eyes[a], eyes[t].Eye))
                    _candidate[p] = true;
                else
                    NotClear(p, a, t, now, eyes[a].LostTicks, sink);
            }
        }

        int traces = 0, pairs = n * _bodies, next = -1;
        for (int k = 0; k < pairs; k++)
        {
            int p = (_cursor + k) % pairs;
            if (!_candidate[p])
                continue;
            if (traces >= Budget)
            {
                if (next < 0)
                    next = p;
                continue;
            }

            int a = p / _bodies, t = p % _bodies;
            traces++;
            if (lines.LineClear(eyes[a].Eye, eyes[t].Eye))
                Clear(p, a, t, now, eyes[a].RecognizeTicks, feet[t], velocity[t], sink);
            else
                NotClear(p, a, t, now, eyes[a].LostTicks, sink);
        }

        if (next >= 0)
            _cursor = next;
        TracesThisTick = traces;
        Traces += traces;
    }

    private static bool Passes(in BodyEye e, AiVector target)
    {
        AiVector to = target - e.Eye;
        if (to.Length > e.Range)
            return false;
        float flat = to.Length2D;
        if (flat <= 1f || to.Length <= e.Around)
            return true;
        float yaw = e.Yaw * (MathF.PI / 180f);
        return (MathF.Cos(yaw) * to.X + MathF.Sin(yaw) * to.Y) / flat >= e.CosHalfCone;
    }

    private void Clear(int p, int a, int t, long now, int recognizeTicks, AiVector at, AiVector velocity, IHordeSideSightSink sink)
    {
        if (_firstClear[p] == Never)
            _firstClear[p] = now;
        _lastClear[p] = now;
        _lastAt[p] = at;
        _lastVel[p] = velocity;
        if (!_held[p] && now - _firstClear[p] >= recognizeTicks)
        {
            _held[p] = true;
            Gains++;
            sink.Gained(a, t, at, velocity);
        }
    }

    private void NotClear(int p, int a, int t, long now, int lostTicks, IHordeSideSightSink sink)
    {
        _firstClear[p] = Never;
        if (_held[p] && now - _lastClear[p] >= lostTicks)
        {
            _held[p] = false;
            Losses++;
            sink.Lost(a, t, _lastAt[p], _lastVel[p]);
        }
    }

    private void Reset(int p)
    {
        _candidate[p] = false;
        _held[p] = false;
        _firstClear[p] = Never;
        _lastClear[p] = Never;
    }

    private int Pair(int body, int target) => body * _bodies + target;
}
