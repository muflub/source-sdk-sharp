using SourceSharp.Ai.TF2.Senses;
using TF2.Shared;

namespace SourceSharp.Ai.TF2.Trees;

public sealed partial class TFDecider
{
    /// <summary>
    /// The Demoman's shield (research §4.3 "Demoknight", A2, A5): the charge, the second trigger with a shield worn and no
    /// launcher (TFClassSpecialSkill), begun when the HUD's meter is full and a target in sight lies along the eye at a
    /// distance the charge closes; the melee weapon swung when the charge brings the target into its reach. A knight with no
    /// launcher closes with what he holds and goes for the lone and the soft (a Sniper, a Medic, a Spy, an Engineer), never
    /// a Pyro (an airblast stops a charge) nor toward a sentry; with three heads he goes to heal sooner. The hybrid knight
    /// fights with the pipes at range and takes out the sword for a charge when the target comes into its band.
    /// </summary>
    private sealed partial class DemomanPlay
    {
        private int _chargeRow = -2;
        private Tick _chargeUntil = new(-1);
        private long _charges, _chargeSwings, _headsMost;

        private int ChargeRow => _chargeRow == -2 ? _chargeRow = D.AbilityRow(TFDemomanClass.Charge) : _chargeRow;

        /// <summary>A knight: a shield worn and no launcher of either kind.</summary>
        private bool Knight => Kit.Shield && !Kit.Pipes && !Kit.Stickies;

        /// <summary>The shield's charge meter as the HUD shows it (0..100), -1 with none.</summary>
        private float ChargeMeter => D.Kit?.Meter(TFDemomanMeters.Charge) ?? -1f;

        /// <summary>The sword's heads as the HUD shows them, 0 with none.</summary>
        private int Heads => (int)MathF.Max(0f, D.Kit?.Meter(TFDemomanMeters.Heads, 0f) ?? 0f);

        private Tick _chargeFrom;
        private float _meterSeen = -1f;
        private bool _meterFalling;

        /// <summary>
        /// Whether the bot is in its charge: begun within the charge's 1.5 s, and, past its first <see cref="TFDemomanClass.ChargeTakeSeconds"/>,
        /// the HUD's meter falling, as it drains through a charge. A charge that never began (the tap lost) or ended early
        /// (a bash, a slow-down) leaves the meter still or refilling, and the bot is no longer charging.
        /// </summary>
        private bool Charging => D._now < _chargeUntil && ((D._now - _chargeFrom) * D._tick < TFDemomanClass.ChargeTakeSeconds || _meterFalling);

        /// <summary>Each decide: whether the HUD's meter fell since the last.</summary>
        private void NoteMeter()
        {
            float m = ChargeMeter;
            _meterFalling = _meterSeen >= 0f && m >= 0f && m < _meterSeen;
            _meterSeen = m;
        }

        /// <summary>
        /// The band a charge is begun in: from far enough that the meter has drained to a crit (40 or under, 0.9 s of 750 u/s
        /// and the swing's 0.2 s) to <see cref="TFDemomanClass.ChargeFar"/>; a Tide Turner never crits (TFShieldCharge.GrantCrit,
        /// the review's D3), so its band is the mini-crit's (75 or under after 0.375 s: about 560 u).
        /// </summary>
        private (float Near, float Far) ChargeBand => Kit.TideTurner ? (TFDemomanClass.ChargeNear, TFDemomanClass.TideTurnerFar)
                                                                      : (TFDemomanClass.ChargeNear, TFDemomanClass.ChargeFar);

        /// <summary>
        /// How far off the eye a target may be charged: <see cref="TFDemomanClass.ChargeAimDeg"/>, times the kit's turn control
        /// (the Tide Turner and the Booties steer the charge further: TFChargeCap), at most <see cref="TFDemomanClass.ChargeAimMostDeg"/>.
        /// </summary>
        private float ChargeAimDeg => MathF.Min(TFDemomanClass.ChargeAimMostDeg, TFDemomanClass.ChargeAimDeg * Kit.TurnControl);

        /// <summary>Whether the target in sight is one a charge goes at now: not a Pyro, not near a sentry the bot remembers.</summary>
        private bool ChargeTarget()
        {
            if (!D._targetSighted || D._target is null || !D._view.TryActor(D._target.Id, out ActorFacts f))
                return false;
            if (f.Class == (int)TFClass.Pyro || (f.Conditions & ActorConditions.Invulnerable) != 0)
                return false;
            // Never into a spun Heavy (round 2 §5, the guide's counter): his minigun turning, as every client sees it.
            if (f.Class == (int)TFClass.HeavyWeapons && (f.Conditions & ActorConditions.Aiming) != 0)
                return false;
            foreach (SeenSentry s in D.Sentries)
            {
                if ((D._now - s.Last) * D._tick < SentryShySeconds && s.At.DistanceTo(D._targetPos) < Knowledge.TFKnowledge.SentryRange)
                    return false;
            }

            return true;
        }

        /// <summary>
        /// The charge (row <see cref="TFDemomanClass.Charge"/>), over the fire: the meter full, the melee weapon in hand, a
        /// <see cref="ChargeTarget"/> in the band and within <see cref="TFDemomanClass.ChargeAimDeg"/> of the eye (the charge
        /// steers little: TFMovementRules' yaw cap).
        /// </summary>
        private void ChargeShot()
        {
            if (!Kit.Shield || Kit.Stickies || Charging || !D.HoldingMelee || ChargeMeter < TFDemomanClass.ChargeFull || ChargeRow < 0 || !ChargeTarget())
                return;
            (float near, float far) = ChargeBand;
            if (D._targetDist < near || D._targetDist > far)
                return;
            AiVector to = D._targetPos - D._self.Origin;
            var flat = new AiVector(to.X, to.Y, 0f);
            AiVector eye = VisionMath.Forward(D._self.Eye);
            var eyeFlat = new AiVector(eye.X, eye.Y, 0f);
            if (flat.Length < 1f || eyeFlat.Length < 0.01f
                || flat.Normalised().Dot(eyeFlat.Normalised()) < MathF.Cos(ChargeAimDeg * MathF.PI / 180f))
                return;
            D._action = new ActionIntent(ActionKind.Ability, FireStyle.Tap, AbilityCall.Pack(ChargeRow, 0), ++D._oneShot);
            D._verdict = "charge";
            (_chargeFrom, _chargeUntil) = (D._now, D._now + (int)(TFDemomanClass.ChargeSeconds / D._tick));
            _charges++;
        }

        private AiVector _climbFrom;
        private bool _climbKnown;
        private int _climbHeld;
        private Tick _trimpAt = new(-1);
        private float _trimpFromZ;
        private bool _trimpRose;
        private long _trimps, _trimpLaunches;

        /// <summary>
        /// The trimp (round 2 §5): a knight in a lull climbing a slope steep enough that the charge launches him charges up it.
        /// The port's movement carries stock's slope launch: a charge runs at 750 u/s (TFMaxSpeed.MaxChargeSpeed), the ground
        /// clips it onto the slope, and a rise past TF's 250 u/s (CategorizePosition's rise velocity, TFMovementRules) takes
        /// the player off the ground, keeping the charge's 750 in the air (its air speed cap, TFMovementRules.AirSpeedCap).
        /// The bot feels the slope as its own climb, held over <see cref="TFDemomanClass.TrimpClimbs"/> decides in a row (its feet
        /// rising over each decide's run by more than <see cref="TFDemomanClass.TrimpSlope"/>), on the ground, moving the way it
        /// looks: a single step-up rises once and does not count. A flight of stairs climbs as a ramp does between decides and
        /// is taken for one (the port's stairs give no launch: a step move, no clip onto a slope).
        /// </summary>
        private void TrimpShot()
        {
            SelfState self = D._self;
            AiVector from = _climbFrom;
            bool known = _climbKnown;
            (_climbFrom, _climbKnown) = (self.Origin, (self.Flags & SelfFlags.Grounded) != 0);
            NoteTrimp();
            AiVector step = self.Origin - from;
            float run = new AiVector(step.X, step.Y, 0f).Length;
            // A ramp is a climb held: steep over each of the last TrimpClimbs decides, both ends on the ground. A step-up (a
            // curb, one stair) rises once and runs flat after; it gives no launch.
            _climbHeld = known && _climbKnown && run >= TFDemomanClass.TrimpRunUnits && step.Z / run >= TFDemomanClass.TrimpSlope ? _climbHeld + 1 : 0;
            if (_climbHeld < TFDemomanClass.TrimpClimbs || !Knight || Charging || D._targetSighted || ChargeMeter < TFDemomanClass.ChargeFull || ChargeRow < 0)
                return;
            AiVector eye = VisionMath.Forward(self.Eye);
            var eyeFlat = new AiVector(eye.X, eye.Y, 0f);
            if (eyeFlat.Length < 0.01f || new AiVector(step.X, step.Y, 0f).Normalised().Dot(eyeFlat.Normalised()) < MathF.Cos(TFDemomanClass.ChargeAimDeg * MathF.PI / 180f))
                return;
            D._action = new ActionIntent(ActionKind.Ability, FireStyle.Tap, AbilityCall.Pack(ChargeRow, 0), ++D._oneShot);
            D._verdict = "trimp";
            (_chargeFrom, _chargeUntil) = (D._now, D._now + (int)(TFDemomanClass.ChargeSeconds / D._tick));
            (_trimpAt, _trimpFromZ, _trimpRose) = (D._now, self.Origin.Z, false);
            _charges++;
            _trimps++;
        }

        /// <summary>A trimp launched: within its charge the bot left the ground and rose <see cref="TFDemomanClass.TrimpRiseUnits"/> over where it charged.</summary>
        private void NoteTrimp()
        {
            if (_trimpAt.Value < 0 || _trimpRose || (D._now - _trimpAt) * D._tick > TFDemomanClass.ChargeSeconds)
                return;
            if ((D._self.Flags & SelfFlags.Grounded) == 0 && D._self.Origin.Z - _trimpFromZ >= TFDemomanClass.TrimpRiseUnits)
                (_trimpRose, _trimpLaunches) = (true, _trimpLaunches + 1);
        }

        /// <summary>In the charge, the swing goes when the target comes within the sword's charging reach and the 0.2 s swing's run.</summary>
        private void ChargeSwing()
        {
            if (!Charging || !D._targetSighted || !D.HoldingMelee)
                return;
            if (D._targetDist > TFDemomanClass.ChargeSwingReach)
                return;
            D._action = new ActionIntent(ActionKind.Fire, FireStyle.Spray, 0, 0);
            _chargeSwings++;
        }

        /// <summary>A knight (a shield worn: the Demoknight, the hybrid knight) flanks: the guide's "stay off teammates and hang on flank routes".</summary>
        public override bool Flanks => Kit.Shield;

        /// <summary>A knight's target bonus: the lone and the soft he is there for (research: Sniper, Medic, Spy, Engineer).</summary>
        public override float TargetBonus(KnownActor target, bool sighted, float distance)
            => (Kit.Shield && target.ClassBelieved is (int)TFClass.Sniper or (int)TFClass.Medic or (int)TFClass.Spy or (int)TFClass.Engineer)
                ? TFDemomanClass.KnightTargetBonus : 0f;

        /// <summary>With three heads or more a sword's bearer heals sooner (research: "risky if you die").</summary>
        public override float HurtShare => Kit.Sword && Heads >= 3 ? TFDemomanClass.HeadsHurtShare : TFDecider.HurtShare;

        private void NoteHeads()
        {
            _headsMost = Math.Max(_headsMost, Heads);
            NoteMeter();
        }
    }
}
