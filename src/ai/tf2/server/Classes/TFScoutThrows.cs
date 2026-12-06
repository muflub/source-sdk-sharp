using SourceSharp.Abi;
using SourceSharp.Ai.TF2.Knowledge;
using SourceSharp.Ai.TF2.Senses;
using TF2.Server.Projectiles;
using TF2.Shared;

namespace SourceSharp.Ai.TF2.Trees;

/// <summary>Which flight a Scout bot aims its cleaver by (<see cref="TFDecider.ScoutCleaverAim"/>): the measured A/B's switch.</summary>
[ConVar("ai_tf_scout_cleaver_aim", "1", Help = "1: a Scout bot aims and leads its cleaver by the physics' flight (2,000 u/s, the measured drag); 0: both by the launch's (3,000 u/s, no drag); 2: aims by the physics' flight, leads by the launch's; for bots added afterwards", Flags = ConVarFlags.Cheat)]
public sealed class TFScoutCleaverAimConVar : IntConVar { }

public sealed partial class TFDecider
{
    /// <summary>
    /// Which flight a Scout's cleaver is aimed and led by (<c>ai_tf_scout_cleaver_aim</c>, a cheat, read at the bot's add): 1
    /// the physics' (the 2,000 u/s cap and the measured drag) for both, 0 the launch's (3,000 u/s along ten forward to one up,
    /// no drag) for both, 2 the physics' arc with the launch's lead. The A/B the coordinator asked for (fix round 2; the lead
    /// apart from the arc, lane r5sct) runs the three on one build.
    /// </summary>
    public int ScoutCleaverAim { get; set; } = 1;

    /// <summary>A Scout's cleaver's flight over <paramref name="flat"/> units (the play's lead), for the facts.</summary>
    internal static float ScoutCleaverFlightSeconds(float flat) => ScoutPlay.CleaverFlightSeconds(flat);

    /// <summary>
    /// The Scout's thrown secondaries (round 3): Mad Milk (222) and the Flying Guillotine (812). Each is taken out with its bar
    /// full (<see cref="TFScoutMeters.Bar"/>), aimed up its arc at where its mark will be when it lands, thrown once, and the
    /// hands go back, as the Sniper's jar is (<c>TFSniper.JarOneShot</c>).
    /// <list type="bullet">
    /// <item><b>Milk</b> (scout.md §2 D, round2.md §5 Milkman): into two or more enemies inside its 200 u splash
    /// (<see cref="TFProjectileDefs.JarRadius"/>) at 300-1,000 u, none of them milked already (S4's condition in the view);
    /// onto a burning teammate within 600 u, which puts him out (stock's jar extinguishes, tf_weapon_jar.cpp); and at a
    /// teammate the bot has unmasked as a Spy (a bump or a hit: the disguise's alias row), whom the milk marks.</item>
    /// <item><b>The cleaver</b> (scout.md §2 H): at an enemy player in sight at 300-1,500 u (50 and a bleed at any range).
    /// Never at a building (the cleaver passes them, stock's CTFProjectile_Cleaver).</item>
    /// </list>
    /// </summary>
    private sealed partial class ScoutPlay
    {
        /// <summary>
        /// The milk's reach for a group (the Sniper's jar's band), a burning mate's, and the cleaver's: its far end inside the
        /// dragged flight's own reach (<see cref="DraggedArc"/>: about 2,100 u level, 2,000 u at 128 u up).
        /// </summary>
        public const float MilkNear = 300f, MilkFar = 1000f, MilkMateReach = 600f, CleaverNear = 300f, CleaverFar = 1500f;

        /// <summary>How long the secondary may take to come out, the aim's settle, and the least time between two throws.</summary>
        public const float ThrowDeployMost = 1.5f, ThrowAimSeconds = 0.2f, ThrowEverySeconds = 3f;

        /// <summary>
        /// After the settle, how long the throw waits for the view to come onto the look before it gives up (lane r5sct: a
        /// quarter of the cleavers of a 300 s run left with a level look, pressed on the settle's timer alone); and how near
        /// the look the view must be: the mark's body (16 u) as seen from the eye, never under <see cref="OnLookLeastDegrees"/>.
        /// </summary>
        public const float ThrowOnLookMost = 1f, OnLookLeastDegrees = 0.6f, OnLookBodyUnits = 16f;

        /// <summary>A mark no throw reaches is asked again no sooner than this (each refusal flies the pitch search).</summary>
        public const float RefusedAgainSeconds = 0.5f;

        /// <summary>A teammate put out: no longer burning within this of the milk thrown at him.</summary>
        public const float PutOutSeconds = 2f;

        private int _scoutThrowPhase;
        private Tick _scoutThrowPhaseAt, _scoutThrowNextAt;
        private AiVector _scoutThrowAt;

        /// <summary>The throw's look as this decide's arc puts it, before the view's lead: what the press compares the view with.</summary>
        private AiVector _scoutThrowLook;

        /// <summary>Whether this decide's view had a mark of the throw in sight (the look is not a remembered place).</summary>
        private bool _scoutThrowSeen;
        private readonly List<ActorId> _scoutThrowOn = [];
        private ActorId _scoutBurningMate = ActorId.None;
        private Tick _scoutBurningMateAt;
        private long _scoutMilkThrows, _scoutMilkMates, _scoutMilkPutOut, _scoutMilkSpies, _scoutCleaverThrows, _scoutCleaverOutOfReach, _scoutThrowsUnaimed, _scoutThrowsLostMark;

        /// <summary>Where on its mark the cleaver is aimed: the body, 40 u over the feet (its touch is the hit).</summary>
        public const float CleaverBodyAim = 40f;

        /// <summary>The secondary's kind when it is a thrown one (the milk, the cleaver), and which; -1 otherwise.</summary>
        private (int Kind, bool Milk) ThrownKind
            => Item(TFLoadoutSlot.Secondary) is { ItemClass: TFScoutMeters.MilkClass or TFScoutMeters.CleaverClass } t
                ? (t.WeaponKind, t.ItemClass == TFScoutMeters.MilkClass)
                : (-1, false);

        private float BarMeter => D.Kit?.Meter(TFScoutMeters.Bar, 0f) ?? 0f;

        private float SecondsSince(Tick at) => (D._now - at) * D._tick;

        /// <summary>Whether a throw is under way: the hands and the aim are the throw's until it ends.</summary>
        private bool Throwing => _scoutThrowPhase > 0;

        /// <summary>
        /// The throw's one-shot, every decide: phase 0 picks a mark and takes the secondary out; 1 waits for it in the hands; 2
        /// settles the aim, then fires once; 3 waits for the bar to empty or the hands to go back.
        /// </summary>
        private bool ThrowOneShot()
        {
            NotePutOut();
            (int kind, bool milk) = ThrownKind;
            if (kind < 0)
            {
                _scoutThrowPhase = 0;
                return false;
            }

            switch (_scoutThrowPhase)
            {
                case 0:
                    if (D._now < _scoutThrowNextAt || BarMeter < 1f || D.Busy || D.Carrying || _scoutDrinking
                        || D._action.Kind is not (ActionKind.None or ActionKind.Fire) || !(milk ? MilkMark(out _scoutThrowAt) : CleaverMark(out _scoutThrowAt)))
                        return false;
                    D.Select(kind);
                    (_scoutThrowPhase, _scoutThrowPhaseAt) = (1, D._now);
                    ThrowAim(milk);
                    return true;
                case 1:
                    if (D._self.ActiveWeapon != kind)
                    {
                        if (SecondsSince(_scoutThrowPhaseAt) > ThrowDeployMost)
                            EndThrow();
                        return false;
                    }

                    (_scoutThrowPhase, _scoutThrowPhaseAt) = (2, D._now);
                    return false;
                case 2:
                    if (SecondsSince(_scoutThrowPhaseAt) < ThrowAimSeconds)
                        return false;
                    // A cleaver goes only at a mark in sight: one gone behind cover leaves a place standing still, which the view
                    // settles on (186 cleavers thrown with no mark in sight struck 4 % over 18 runs). The milk at a group's place keeps it.
                    bool lost = !milk && !_scoutThrowSeen;
                    if (D.Busy || lost || !OnTheLook())
                    {
                        // The view is not on the throw's look (still turning, or a program has the body), or the mark is out of
                        // sight: no press yet.
                        if (SecondsSince(_scoutThrowPhaseAt) > ThrowAimSeconds + ThrowOnLookMost)
                        {
                            if (lost)
                                _scoutThrowsLostMark++;
                            else
                                _scoutThrowsUnaimed++;
                            EndThrow();
                        }

                        return false;
                    }

                    D._action = new ActionIntent(ActionKind.Fire, FireStyle.Tap, 0, 0);
                    if (milk)
                        _scoutMilkThrows++;
                    (_scoutThrowPhase, _scoutThrowPhaseAt) = (3, D._now);
                    return true;
                default:
                    if (BarMeter < 1f || D._self.ActiveWeapon != kind || SecondsSince(_scoutThrowPhaseAt) > ThrowDeployMost)
                    {
                        // A cleaver is counted when it has left: its bar emptied (the press spends it, as stock's FireJar does).
                        // A press the game refused throws nothing, whether it times out with the cleaver in hand or the hands
                        // change for another reason (counting presses ran 387 against 368 logged throws over 18 runs).
                        if (!milk && BarMeter < 1f)
                            _scoutCleaverThrows++;
                        EndThrow();
                    }
                    else if (!D.Busy && (milk || _scoutThrowSeen) && OnTheLook())
                        D._action = new ActionIntent(ActionKind.Fire, FireStyle.Tap, 0, 0);
                    return true;
            }
        }

        /// <summary>
        /// Whether the bot's view (its eye angles as its last command left them) is on this decide's arc point
        /// (<see cref="_scoutThrowLook"/>, the look before its lead: the view runs that lead behind the look sent), within the
        /// mark's body seen from the eye (<see cref="OnLookBodyUnits"/>) or <see cref="OnLookLeastDegrees"/>.
        /// </summary>
        private bool OnTheLook()
        {
            if (D._look.Kind != LookKind.Point)
                return false;
            AiVector eye = D.OwnEye, d = _scoutThrowLook - eye;
            float yaw = MathF.Atan2(d.Y, d.X) * (180f / MathF.PI), pitch = -MathF.Atan2(d.Z, d.Length2D) * (180f / MathF.PI);
            float dy = HumanMotion.AngleDelta(D._self.Eye.Yaw, yaw), dp = pitch - D._self.Eye.Pitch;
            float mark = new AiVector(_scoutThrowAt.X - eye.X, _scoutThrowAt.Y - eye.Y, 0f).Length;
            float within = MathF.Max(OnLookLeastDegrees, MathF.Atan2(OnLookBodyUnits, MathF.Max(1f, mark)) * (180f / MathF.PI));
            return MathF.Sqrt(dy * dy + dp * dp) <= within;
        }

        private void EndThrow() => (_scoutThrowPhase, _scoutThrowNextAt) = (0, D._now + (int)(ThrowEverySeconds / D._tick));

        /// <summary>
        /// The look while the secondary is out: up the arc that lands it where its marks will be (their place read again each
        /// decide, led by their run over the flight). The milk leaves at 1,000 u/s with 200 of lift (the jar's launch). The
        /// cleaver's 3,000 along ten forward parts to one up (CTFCleaver::GetVelocityVector) flies at the physics cap's 2,000
        /// (<see cref="TFKnowledge.CleaverFlightSpeed"/>): 1,990 and 199 of lift, slowed by its drag
        /// (<see cref="TFKnowledge.CleaverDrag"/>), which the arc and the lead both take (the review's finding 2).
        /// </summary>
        private void ThrowAim(bool milk)
        {
            AiVector eye = D.OwnEye;
            AiVector now = _scoutThrowAt, run = default;
            int seen = 0;
            foreach (ref readonly ActorFacts a in D._view.Sighted)
            {
                if (_scoutThrowOn.Contains(a.Id))
                    (now, run, seen) = (seen == 0 ? a.Origin : now + a.Origin, run + a.Velocity, seen + 1);
            }

            _scoutThrowSeen = seen > 0;
            (float speed, float up, float drag) = milk ? (TFProjectileDefs.JarSpeed, TFProjectileDefs.PipeLaunchUp, 0f) : CleaverLaunch(D.ScoutCleaverAim);
            if (seen > 0)
            {
                now *= 1f / seen;
                run *= 1f / seen;
                (float leadSpeed, float leadDrag) = milk ? (speed, drag) : CleaverLead(D.ScoutCleaverAim);
                float flight = FlightSeconds(new AiVector(now.X - eye.X, now.Y - eye.Y, 0f).Length, leadSpeed, leadDrag);
                _scoutThrowAt = now + new AiVector(run.X, run.Y, 0f) * (flight * D.LeadNow);
            }

            // The cleaver strikes the body (its touch is the hit), the milk splashes at the feet.
            var at = new AiVector(_scoutThrowAt.X, _scoutThrowAt.Y, _scoutThrowAt.Z + (milk ? TFKnowledge.FeetAim : CleaverBodyAim));
            AiVector? arc = milk ? AimLead.LobLaunch(eye, at, speed, TFKnowledge.ProjectileGravity(TFProjectile.JarMilk), up) : CleaverArc(eye, at, D.ScoutCleaverAim);
            if (arc is null && !milk && _scoutThrowPhase < 3)
            {
                // The mark has gone where no throw reaches (up a height, or away): not thrown, and the hands go back.
                _scoutCleaverOutOfReach++;
                EndThrow();
            }

            // The look names its mark, so its point moving with him each decide is one stimulus to the view, not a new one that
            // restarts the reaction (BotCommandApplier.StimulusOf: an unnamed point keyed by 8 u cells froze the view on any mark
            // running over about 90 u/s). The point sent is led by the view's own lag as HL2MP's
            // fight look is (Hl2mpDecider.LookAtTarget): the view runs the tracking lag behind it and the point is half a decide
            // old, so the view stands on the arc point as the press reads it.
            _scoutThrowLook = arc ?? at;
            AiVector sent = _scoutThrowLook;
            if (seen > 0)
            {
                float allow = D._p.TrackingLagMs / 1000f + (DecideSchedule.Period * 0.5f + 1f) * D._tick;
                sent += (new AiVector(run.X, run.Y, 0f) * D.LeadNow - new AiVector(D._self.Velocity.X, D._self.Velocity.Y, 0f)) * allow;
            }

            D._look = new LookIntent(LookKind.Point, sent, _scoutThrowOn.Count > 0 ? _scoutThrowOn[0] : ActorId.None, AimPoint.Feet, 0f, 0);
            D._verdict = milk ? "milk" : "cleaver";
        }

        /// <summary>
        /// The seconds a throw takes over <paramref name="flat"/> units at <paramref name="speed"/> under <paramref name="drag"/>:
        /// with <c>dv/dt = -drag v²</c> the run is <c>ln(1 + drag v t) / drag</c>, so <c>t = (e^(drag d) - 1) / (drag v)</c>; with
        /// no drag, <c>d / v</c>.
        /// </summary>
        public static float FlightSeconds(float flat, float speed, float drag)
            => drag <= 0f ? flat / speed : (MathF.Exp(drag * flat) - 1f) / (drag * speed);

        /// <summary>A cleaver's flight over <paramref name="flat"/> units, as the aim leads it.</summary>
        public static float CleaverFlightSeconds(float flat)
            => FlightSeconds(flat, TFKnowledge.CleaverFlightSpeed * TFProjectileDefs.CleaverAimForward / CleaverLaunchNorm, TFKnowledge.CleaverDrag);

        /// <summary>
        /// The cleaver's launch as the aim <paramref name="aim"/> flies it, forward and up along the look and the drag: 0 the
        /// launch's 3,000 u/s and no drag; otherwise the physics cap's 2,000 under the measured drag.
        /// </summary>
        private static (float Forward, float Up, float Drag) CleaverLaunch(int aim) => aim == 0
            ? (TFProjectileDefs.CleaverSpeed * TFProjectileDefs.CleaverAimForward / CleaverLaunchNorm, TFProjectileDefs.CleaverSpeed / CleaverLaunchNorm, 0f)
            : (TFKnowledge.CleaverFlightSpeed * TFProjectileDefs.CleaverAimForward / CleaverLaunchNorm, TFKnowledge.CleaverFlightSpeed / CleaverLaunchNorm, TFKnowledge.CleaverDrag);

        /// <summary>The flight the aim <paramref name="aim"/> leads its mark over: the physics' for 1, the launch's for 0 and 2.</summary>
        private static (float Forward, float Drag) CleaverLead(int aim)
        {
            (float forward, _, float drag) = CleaverLaunch(aim == 2 ? 0 : aim);
            return (forward, drag);
        }

        /// <summary>The look that throws a cleaver from <paramref name="eye"/> onto <paramref name="body"/> by the aim <paramref name="aim"/>'s flight (<see cref="CleaverLaunch"/>), or none.</summary>
        public static AiVector? CleaverArc(AiVector eye, AiVector body, int aim)
        {
            (float forward, float up, float drag) = CleaverLaunch(aim);
            float gravity = TFKnowledge.ProjectileGravity(TFProjectile.Cleaver);
            return aim == 0 ? AimLead.LobLaunch(eye, body, forward, gravity, up) : DraggedArc(eye, body, forward, gravity, up, drag);
        }

        /// <summary>The pitches the flown search tries (degrees): from well under the level to near the vertical, in steps.</summary>
        public const float PitchLeast = -80f, PitchMost = 80f, PitchStep = 2.5f;

        /// <summary>
        /// The look that puts a throw through <paramref name="at"/>: the lowest pitch whose flight (forward at <paramref name="speed"/>
        /// plus <paramref name="up"/> along the look's up, falling at <paramref name="gravity"/> under quadratic <paramref name="drag"/>)
        /// is at <paramref name="at"/>'s height or over it where it passes <paramref name="at"/>'s distance (<see cref="HeightAt"/>),
        /// found by stepping the pitch up from <see cref="PitchLeast"/> and halving the step that crosses; null when no flight gets
        /// there (no throw). The flight passes a distance once, rising or falling, so a raised mark is struck on the way up.
        /// <see cref="AimLead.LobLaunchDragged"/> moves its aim along the ground and asks where the flight comes down: it has no
        /// answer for a body 128 u up at 600 u (the flat arc there never comes down through its height) nor at 1,400 u level (its
        /// moves overshoot), where a cleaver reaches about 2,100 u level and 1,316 u straight up.
        /// </summary>
        public static AiVector? DraggedArc(AiVector eye, AiVector at, float speed, float gravity, float up, float drag)
        {
            float d = new AiVector(at.X - eye.X, at.Y - eye.Y, 0f).Length, rise = at.Z - eye.Z;
            if (d < 1f)
                return at;
            AiVector Look(float pitch) => new(at.X, at.Y, eye.Z + MathF.Tan(pitch * (MathF.PI / 180f)) * d);
            float best = float.MinValue, below = PitchLeast;
            for (float pitch = PitchLeast; pitch <= PitchMost; pitch += PitchStep)
            {
                // A flight steeply down may not get that far; once one has, past the flights' highest pass at that distance
                // (or none gets that far again) every steeper one passes lower.
                float? passes = HeightAt(pitch, d, speed, gravity, up, drag);
                if (passes is null && best == float.MinValue)
                {
                    below = pitch;
                    continue;
                }

                if (passes is not { } height || height < best)
                    return null;
                if (height >= rise)
                {
                    if (pitch == PitchLeast)
                        return Look(pitch);
                    float lo = below, hi = pitch;
                    for (int i = 0; i < 14; i++)
                    {
                        float mid = 0.5f * (lo + hi);
                        if (HeightAt(mid, d, speed, gravity, up, drag) is { } h && h >= rise)
                            hi = mid;
                        else
                            lo = mid;
                    }

                    return Look(hi);
                }

                (best, below) = (height, pitch);
            }

            return null;
        }

        /// <summary>
        /// The height over its launch a throw pitched <paramref name="pitch"/> degrees has as it passes <paramref name="flat"/> units
        /// out (forward at <paramref name="speed"/>, <paramref name="up"/> along the look's up, <c>a = -drag |v| v</c> and
        /// <paramref name="gravity"/>), flown at 100 Hz as <see cref="AimLead.LandsAt"/> flies it; null when 5 s of flight do not get
        /// that far.
        /// </summary>
        public static float? HeightAt(float pitch, float flat, float speed, float gravity, float up, float drag)
        {
            float r = pitch * (MathF.PI / 180f), c = MathF.Cos(r), s = MathF.Sin(r);
            float vx = speed * c - up * s, vz = speed * s + up * c, x = 0f, z = 0f;
            const float dt = 0.01f;
            for (int i = 0; i < 500; i++)
            {
                float nx = x + vx * dt, nz = z + vz * dt;
                if (nx >= flat)
                    return z + (nz - z) * (flat - x) / MathF.Max(1e-4f, nx - x);
                float v = MathF.Sqrt(vx * vx + vz * vz);
                vx -= drag * v * vx * dt;
                vz -= gravity * dt + drag * v * vz * dt;
                (x, z) = (nx, nz);
            }

            return null;
        }

        /// <summary>The cleaver's launch, normalised: |10 forward + 1 up| (CTFCleaver::GetVelocityVector, tf_weapon_jar.cpp:906-916).</summary>
        public const float CleaverLaunchNorm = 10.0498756f; // sqrt(10² + 1²), the lane's fact holds it to the game's constant

        /// <summary>Where the milk goes now, if anywhere: an unmasked Spy, a burning teammate, or the middle of an unmilked group.</summary>
        private bool MilkMark(out AiVector at)
        {
            at = default;
            AiVector me = D._self.Origin;
            // A teammate the bot has seen through (the disguise's alias row a cue unmasked: TFDecider.ChooseTarget's second pass).
            if (D._target is { } t && t.Unmasked(D._now, D._tick) && D._targetSighted && D._targetDist <= MilkFar && D._view.TryActor(t.Id, out ActorFacts spy)
                && (spy.Conditions & ActorConditions.Milked) == 0)
            {
                at = spy.Origin;
                Mark(spy.Id);
                _scoutMilkSpies++;
                return true;
            }

            foreach (ref readonly ActorFacts a in D._view.Sighted)
            {
                float d = a.Origin.DistanceTo(me);
                if (TeamRule.Friends(D._self.Team, a.Team) && (a.Conditions & ActorConditions.Burning) != 0 && d <= MilkMateReach && d > 64f)
                {
                    at = a.Origin;
                    Mark(a.Id);
                    (_scoutBurningMate, _scoutBurningMateAt) = (a.Id, D._now);
                    _scoutMilkMates++;
                    return true;
                }
            }

            foreach (ref readonly ActorFacts a in D._view.Sighted)
            {
                float d = a.Origin.DistanceTo(me);
                if (TeamRule.Friends(D._self.Team, a.Team) || d < MilkNear || d > MilkFar)
                    continue;
                int group = 0;
                AiVector sum = default;
                foreach (ref readonly ActorFacts b in D._view.Sighted)
                {
                    if (!TeamRule.Friends(D._self.Team, b.Team) && (b.Conditions & ActorConditions.Milked) == 0 && b.Origin.DistanceTo(a.Origin) <= TFProjectileDefs.JarRadius)
                        (group, sum) = (group + 1, sum + b.Origin);
                }

                if (group < 2)
                    continue;
                at = sum * (1f / group);
                _scoutThrowOn.Clear();
                foreach (ref readonly ActorFacts b in D._view.Sighted)
                {
                    if (!TeamRule.Friends(D._self.Team, b.Team) && b.Origin.DistanceTo(a.Origin) <= TFProjectileDefs.JarRadius)
                        _scoutThrowOn.Add(b.Id);
                }

                return true;
            }

            return false;
        }

        /// <summary>Where the cleaver goes now, if anywhere: the target in sight, a player, at 300-1,500 u, that a throw reaches.</summary>
        private bool CleaverMark(out AiVector at)
        {
            at = default;
            if (D._target is not { } t || !D._targetSighted || D._targetDist < CleaverNear || D._targetDist > CleaverFar
                || !D._view.TryActor(t.Id, out ActorFacts f))
                return false;
            if (CleaverArc(D.OwnEye, f.Origin + new AiVector(0f, 0f, CleaverBodyAim), D.ScoutCleaverAim) is null)
            {
                // Refused: asked again in a moment, so the count is of refusals and the search is not flown every decide.
                _scoutCleaverOutOfReach++;
                _scoutThrowNextAt = D._now + (int)(RefusedAgainSeconds / D._tick);
                return false;
            }

            at = f.Origin;
            Mark(f.Id);
            return true;
        }

        private void Mark(ActorId id)
        {
            _scoutThrowOn.Clear();
            _scoutThrowOn.Add(id);
        }

        /// <summary>A burning teammate milked: counted put out when the bot sees him no longer burning within <see cref="PutOutSeconds"/>.</summary>
        private void NotePutOut()
        {
            if (!_scoutBurningMate.IsValid)
                return;
            if (SecondsSince(_scoutBurningMateAt) > PutOutSeconds)
            {
                _scoutBurningMate = ActorId.None;
                return;
            }

            if (_scoutThrowPhase == 0 && D._view.TryActor(_scoutBurningMate, out ActorFacts mate) && (mate.Conditions & ActorConditions.Burning) == 0)
            {
                _scoutMilkPutOut++;
                _scoutBurningMate = ActorId.None;
            }
        }

        private void ThrowCounts(List<KeyValuePair<string, long>> into)
        {
            into.Add(new("scout.milk_throws", _scoutMilkThrows));
            into.Add(new("scout.milk_mates", _scoutMilkMates));
            into.Add(new("scout.milk_put_out", _scoutMilkPutOut));
            into.Add(new("scout.milk_spies", _scoutMilkSpies));
            into.Add(new("scout.cleaver_throws", _scoutCleaverThrows));
            into.Add(new("scout.cleaver_out_of_reach", _scoutCleaverOutOfReach));
            into.Add(new("scout.throws_unaimed", _scoutThrowsUnaimed));
            into.Add(new("scout.throws_lost_mark", _scoutThrowsLostMark));
        }

        private void ThrowDied()
        {
            // A life's throws are its own: the wait between two throws and a refusal's pause end with it (the bar refills at
            // the respawn).
            (_scoutThrowPhase, _scoutThrowNextAt) = (0, default);
            _scoutBurningMate = ActorId.None;
        }
    }
}
