using SourceSharp.Ai.TF2.Senses;
using TF2.Shared;
using TF2.Shared.Player;

namespace SourceSharp.Ai.TF2.Trees;

public sealed partial class TFDecider
{
    /// <summary>
    /// Round 3's styles of the Scout (round2.md §5, §6): the Milkman's safer footwork, the Bonk Boy's hops and hype; and wave
    /// 5's Shortstop poker (scout.md §2 G): its 200-600 band, its shove, its sentry chip. A charging knight's line is the shared
    /// rule's (TFDecider.ChargeLine.cs, lane r3dem), every class's.
    /// </summary>
    private sealed partial class ScoutPlay
    {
        private long _scoutHypes, _scoutHeldAlone, _scoutShoves, _scoutBackOffs, _scoutChipShots, _scoutCapperCloses;
        private Tick _scoutHypeAt, _scoutShoveAt;

        /// <summary>The least time between two hype presses: the press lands on the next command, the meter then drains.</summary>
        public const float HypeEverySeconds = 1f;

        /// <summary>The Bonk Boy's lift on the dodge's hop chance; 1 for every other Scout.</summary>
        private float HopLift => Archetype == TFScoutClass.BonkBoy ? TFScoutClass.BonkBoyHopLift : 1f;

        /// <summary>
        /// Whether the fight may close on its target: always, but for the Milkman with no teammate in sight within
        /// <see cref="TFScoutClass.MilkmanMateNear"/>, who holds his range instead (the guide: left behind, he dies).
        /// </summary>
        private bool ClosesAlone()
        {
            if (Archetype != TFScoutClass.Milkman)
                return true;
            AiVector me = D._self.Origin;
            foreach (ref readonly ActorFacts a in D._view.Sighted)
            {
                if (a.Id != D._bot && TeamRule.Friends(D._self.Team, a.Team) && a.Origin.DistanceTo(me) <= TFScoutClass.MilkmanMateNear)
                    return true;
            }

            _scoutHeldAlone++;
            return false;
        }

        /// <summary>
        /// The Soda Popper's hype (scout.md §2 F, round2.md §5's Bonk Boy): with the gun in hand, its meter full
        /// (<see cref="TFHype.FullMeter"/>, the HUD's hype bar) and a target in sight within <see cref="TFScoutClass.HypeNear"/>,
        /// the alt-fire drinks it (CTFSodaPopper::SecondaryAttack): five air jumps while it lasts.
        /// </summary>
        private bool HypeOneShot()
        {
            if (!HoldingPrimary || Item(TFLoadoutSlot.Primary)?.ItemClass != "tf_weapon_soda_popper" || !D._targetSighted
                || D._targetDist > TFScoutClass.HypeNear || (D.Kit?.Meter(TFScoutMeters.Hype, 0f) ?? 0f) < TFHype.FullMeter
                || D._action.Kind is not (ActionKind.None or ActionKind.Fire) || (_scoutHypeAt.Value > 0 && SecondsSince(_scoutHypeAt) < HypeEverySeconds))
                return false;
            D._action = new ActionIntent(ActionKind.AltFire, FireStyle.Tap, 0, ++D._oneShot);
            _scoutHypeAt = D._now;
            _scoutHypes++;
            return true;
        }

        /// <summary>Whether the bot is the Shortstop poker with its Shortstop in hand.</summary>
        private bool PokerHoldingShortstop => Archetype == TFScoutClass.Poker && HoldingPrimary && PrimaryIsShortstop;

        /// <summary>Whether the bot stands on a point in play (one its team may capture now, or its own the enemy may).</summary>
        private bool OnPointInPlay(AiVector at) => D._view.Objectives is not null && D.OnPointInPlay(at);

        /// <summary>
        /// The poker's band (scout.md §4.3 G): with the Shortstop out it backs off a target in sight inside
        /// <see cref="TFScoutClass.ShortstopNear"/>, where every other Scout holds (a Scattergun never backs off); never off a
        /// point in play it stands on (its double cap, and the objective the measure times), nor while a shove it pressed is yet
        /// to push (<see cref="TFWeaponBehaviour.ShoveDelay"/>: stepping away then carries the target past the sweep). Counted per
        /// decide that backs off.
        /// </summary>
        private bool PokerBacksOff()
        {
            if (!PokerHoldingShortstop || !D._targetSighted || D._targetDist >= TFScoutClass.ShortstopNear || OnPointInPlay(D._self.Origin)
                || ShovePending)
                return false;
            _scoutBackOffs++;
            return true;
        }

        /// <summary>
        /// The poker on a point in play closes on a target in sight standing on it too, to shove him off
        /// (<see cref="ShoveOneShot"/>): to within <see cref="TFScoutClass.ShovePress"/>. Counted per decide that closes.
        /// </summary>
        private bool PokerClosesOnCapper()
        {
            if (!PokerHoldingShortstop || !D._targetSighted || D._targetDist <= TFScoutClass.ShovePress || !OnPointInPlay(D._self.Origin)
                || !OnPointInPlay(D._targetPos))
                return false;
            _scoutCapperCloses++;
            return true;
        }

        /// <summary>
        /// The poker's shove (scout.md §4.3 G; <c>CTFPistol_ScoutPrimary::SecondaryAttack</c>): the Shortstop's alt-fire at the
        /// target in sight when it is a Pyro (out of his flames' reach) or stands on a point in play (off it), no sooner than the
        /// shove's own refire (<see cref="TFWeaponBehaviour.ShoveRefire"/>) after the last. The push lands
        /// <see cref="TFWeaponBehaviour.ShoveDelay"/> after the press, along the view then: pressed when the two, each on its run,
        /// will be within <see cref="TFScoutClass.ShovePress"/> at the push (review r5-sct2 finding 5: pressed at up to 90 u while
        /// backing off, 7 shoves in 28 met anyone).
        /// </summary>
        private bool ShoveOneShot()
        {
            if (!PokerHoldingShortstop || !D._targetSighted || ShoveGapAtPush() > TFScoutClass.ShovePress || D._target is not { } t
                || D._action.Kind is not (ActionKind.None or ActionKind.Fire) || (_scoutShoveAt.Value > 0 && SecondsSince(_scoutShoveAt) < TFWeaponBehaviour.ShoveRefire))
                return false;
            bool onPoint = OnPointInPlay(D._targetPos);
            if (t.ClassBelieved != (int)TFClass.Pyro && !onPoint)
                return false;
            D._action = new ActionIntent(ActionKind.AltFire, FireStyle.Tap, 0, ++D._oneShot);
            _scoutShoveAt = D._now;
            _scoutShoves++;
            return true;
        }

        /// <summary>The distance between the bot and its target at the push, each carried along its run for the shove's delay.</summary>
        private float ShoveGapAtPush()
            => (D._targetPos + D._targetVel * TFWeaponBehaviour.ShoveDelay - D._self.Origin - D._self.Velocity * TFWeaponBehaviour.ShoveDelay).Length;

        /// <summary>Whether a shove the bot pressed is yet to push.</summary>
        private bool ShovePending => _scoutShoveAt.Value > 0 && SecondsSince(_scoutShoveAt) < TFWeaponBehaviour.ShoveDelay;

        /// <summary>
        /// The sentry the poker chips (<see cref="TFScoutClass.ChipEngineerSeconds"/>), if any: an enemy sentry in sight past its
        /// range and within the gun's reach, no enemy in sight, the gun usable, and no enemy Engineer seen lately.
        /// </summary>
        private bool ChipSight(out AiVector sentry)
        {
            sentry = default;
            if (Archetype != TFScoutClass.Poker || D._targetSighted || !GunUsable || D.Carrying || D.Busy)
                return false;
            AiVector eye = D.OwnEye;
            bool seen = false;
            float nearest = float.MaxValue;
            foreach (ref readonly ThingFacts th in D._view.Things)
            {
                if (th.Kind != ThingKind.Building || (TFThingType)th.Type != TFThingType.Sentry || !TeamRule.IsGameTeam(th.Team) || th.Team == D._self.Team)
                    continue;
                float d = eye.DistanceTo(th.Origin);
                if (d < nearest)
                    (nearest, sentry, seen) = (d, th.Origin, true);
            }

            if (!seen || nearest <= Knowledge.TFKnowledge.SentryRange || nearest > TFScoutClass.PistolReach)
                return false;
            Blackboard board = D._memory.Board;
            for (int s = 0; s < board.Slots; s++)
            {
                KnownActor a = board.Actor(s);
                if (a.Known && !D._memory.IsFriend(a) && a.ClassBelieved == (int)TFClass.Engineer && a.EverSeen
                    && (D._now - a.LastSeenTick) * D._tick < TFScoutClass.ChipEngineerSeconds)
                    return false;
            }

            return true;
        }

        /// <summary>The poker's sentry chip with the gun in hand: the look on the sentry's middle and the trigger held.</summary>
        private bool ChipSentry()
        {
            if (!HoldingGun || !ChipSight(out AiVector sentry))
                return false;
            D._look = new LookIntent(LookKind.Point, sentry + new AiVector(0f, 0f, TFScoutClass.ChipAimUp), ActorId.None, AimPoint.Body, 0f, 0);
            if (D._self.Clip > 0)
            {
                D._action = new ActionIntent(ActionKind.Fire, FireStyle.Spray, 0, 0);
                _scoutChipShots++;
            }

            D._verdict = "chipping a sentry";
            return true;
        }

        private void StyleCounts(List<KeyValuePair<string, long>> into)
        {
            into.Add(new("scout.hypes", _scoutHypes));
            into.Add(new("scout.held_alone", _scoutHeldAlone));
            into.Add(new("scout.shoves", _scoutShoves));
            into.Add(new("scout.poker_backoffs", _scoutBackOffs));
            into.Add(new("scout.chip_decides", _scoutChipShots));
            into.Add(new("scout.capper_closes", _scoutCapperCloses));
        }
    }
}
