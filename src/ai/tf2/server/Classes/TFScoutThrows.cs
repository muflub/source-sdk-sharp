using SourceSharp.Abi;
using SourceSharp.Ai.TF2.Knowledge;
using SourceSharp.Ai.TF2.Senses;
using TF2.Server.Projectiles;
using TF2.Shared;

namespace SourceSharp.Ai.TF2.Trees;

/// <summary>Which flight a Scout bot aims its cleaver by (<see cref="TFDecider.ScoutCleaverAim"/>): the measured A/B's switch.</summary>
[ConVar("ai_tf_scout_cleaver_aim", "1", Help = "1: a Scout bot aims its cleaver by the physics' flight (2,000 u/s, the measured drag); 0: by the launch's (3,000 u/s, no drag); for bots added afterwards", Flags = ConVarFlags.Cheat)]
public sealed class TFScoutCleaverAimConVar : IntConVar { }

public sealed partial class TFDecider
{
    /// <summary>
    /// Which flight a Scout's cleaver is aimed by (<c>ai_tf_scout_cleaver_aim</c>, a cheat, read at the bot's add): 1 the
    /// physics' (the 2,000 u/s cap and the measured drag), 0 the launch's (3,000 u/s along ten forward to one up, no drag).
    /// The A/B the coordinator asked for (fix round 2) runs the two on one build.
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
        /// <summary>The milk's reach for a group (the Sniper's jar's band), a burning mate's, and the cleaver's.</summary>
        public const float MilkNear = 300f, MilkFar = 1000f, MilkMateReach = 600f, CleaverNear = 300f, CleaverFar = 1500f;

        /// <summary>How long the secondary may take to come out, the aim's settle, and the least time between two throws.</summary>
        public const float ThrowDeployMost = 1.5f, ThrowAimSeconds = 0.2f, ThrowEverySeconds = 3f;

        /// <summary>A teammate put out: no longer burning within this of the milk thrown at him.</summary>
        public const float PutOutSeconds = 2f;

        private int _scoutThrowPhase;
        private Tick _scoutThrowPhaseAt, _scoutThrowNextAt;
        private AiVector _scoutThrowAt;
        private readonly List<ActorId> _scoutThrowOn = [];
        private ActorId _scoutBurningMate = ActorId.None;
        private Tick _scoutBurningMateAt;
        private long _scoutMilkThrows, _scoutMilkMates, _scoutMilkPutOut, _scoutMilkSpies, _scoutCleaverThrows;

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
                    D._action = new ActionIntent(ActionKind.Fire, FireStyle.Tap, 0, 0);
                    if (milk)
                        _scoutMilkThrows++;
                    else
                        _scoutCleaverThrows++;
                    (_scoutThrowPhase, _scoutThrowPhaseAt) = (3, D._now);
                    return true;
                default:
                    if (BarMeter < 1f || D._self.ActiveWeapon != kind || SecondsSince(_scoutThrowPhaseAt) > ThrowDeployMost)
                        EndThrow();
                    else
                        D._action = new ActionIntent(ActionKind.Fire, FireStyle.Tap, 0, 0);
                    return true;
            }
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

            (float speed, float up, float drag) = milk
                ? (TFProjectileDefs.JarSpeed, TFProjectileDefs.PipeLaunchUp, 0f)
                : D.ScoutCleaverAim == 0
                    ? (TFProjectileDefs.CleaverSpeed * TFProjectileDefs.CleaverAimForward / CleaverLaunchNorm, TFProjectileDefs.CleaverSpeed / CleaverLaunchNorm, 0f)
                    : (TFKnowledge.CleaverFlightSpeed * TFProjectileDefs.CleaverAimForward / CleaverLaunchNorm, TFKnowledge.CleaverFlightSpeed / CleaverLaunchNorm,
                       TFKnowledge.CleaverDrag);
            if (seen > 0)
            {
                now *= 1f / seen;
                run *= 1f / seen;
                float flight = FlightSeconds(new AiVector(now.X - eye.X, now.Y - eye.Y, 0f).Length, speed, drag);
                _scoutThrowAt = now + new AiVector(run.X, run.Y, 0f) * (flight * D.LeadNow);
            }

            // The cleaver strikes the body (its touch is the hit), the milk splashes at the feet.
            var at = new AiVector(_scoutThrowAt.X, _scoutThrowAt.Y, _scoutThrowAt.Z + (milk ? TFKnowledge.FeetAim : 40f));
            AiVector aim = AimLead.LobLaunchDragged(eye, at, speed, TFKnowledge.ProjectileGravity(milk ? TFProjectile.JarMilk : TFProjectile.Cleaver), up, drag) ?? at;
            D._look = new LookIntent(LookKind.Point, aim, ActorId.None, AimPoint.Feet, 0f, 0);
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

        /// <summary>Where the cleaver goes now, if anywhere: the target in sight, a player, at 300-1,500 u.</summary>
        private bool CleaverMark(out AiVector at)
        {
            at = default;
            if (D._target is not { } t || !D._targetSighted || D._targetDist < CleaverNear || D._targetDist > CleaverFar
                || !D._view.TryActor(t.Id, out ActorFacts f))
                return false;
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
        }

        private void ThrowDied()
        {
            _scoutThrowPhase = 0;
            _scoutBurningMate = ActorId.None;
        }
    }
}
