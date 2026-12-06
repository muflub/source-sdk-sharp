using SourceSharp.Ai.TF2.Senses;
using TF2.Shared;
using TF2.Shared.Player;

namespace SourceSharp.Ai.TF2.Trees;

public sealed partial class TFDecider
{
    /// <summary>
    /// Round 3's styles of the Scout (round2.md §5, §6): the Milkman's safer footwork, the Bonk Boy's hops and hype, and the
    /// counters every Scout plays (an airborne Soldier's priority, a charging knight's line).
    /// </summary>
    private sealed partial class ScoutPlay
    {
        private long _scoutHypes, _scoutHeldAlone, _scoutKnightSteps;
        private Tick _scoutHypeAt;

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

        /// <summary>Whether the target, a Soldier in sight, is in the air off a blast (S4's condition in the view).</summary>
        private bool BlastAirborne(KnownActor target)
            => D._view.TryActor(target.Id, out ActorFacts f) && (f.Conditions & ActorConditions.BlastAirborne) != 0;

        /// <summary>
        /// Out of a charging knight's line (round2.md §6): an enemy Demoman in sight within <see cref="TFScoutClass.KnightNear"/>
        /// running at the bot faster than <see cref="TFScoutClass.KnightSpeed"/> along a line within
        /// <see cref="TFScoutClass.KnightLineDegrees"/> of it is sidestepped, across his run, to the side the bot already
        /// stands of it. The Demoman lane put no shared cue for it on this base, so the rule is the Scout's own.
        /// </summary>
        private bool OutOfTheCharge()
        {
            AiVector me = D._self.Origin;
            float cos = MathF.Cos(TFScoutClass.KnightLineDegrees * MathF.PI / 180f);
            foreach (ref readonly ActorFacts a in D._view.Sighted)
            {
                if (TeamRule.Friends(D._self.Team, a.Team) || a.Class != (int)TFClass.Demoman)
                    continue;
                var run = new AiVector(a.Velocity.X, a.Velocity.Y, 0f);
                var toMe = new AiVector(me.X - a.Origin.X, me.Y - a.Origin.Y, 0f);
                float speed = run.Length, dist = toMe.Length;
                if (speed < TFScoutClass.KnightSpeed || dist > TFScoutClass.KnightNear || dist < 1f)
                    continue;
                if ((run.X * toMe.X + run.Y * toMe.Y) / (speed * dist) < cos)
                    continue;
                AiVector way = run * (1f / speed);
                var across = new AiVector(-way.Y, way.X, 0f);
                // The side of his line the bot already stands on: a step that way leaves the line soonest.
                if (across.X * toMe.X + across.Y * toMe.Y < 0f)
                    across = across * -1f;
                D._move = new MoveIntent(MoveKind.Strafe, MoveSpeed.Run, 0, default, default, default, default, across, false, 0);
                D._verdict = "out of the charge";
                _scoutKnightSteps++;
                return true;
            }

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

        private void StyleCounts(List<KeyValuePair<string, long>> into)
        {
            into.Add(new("scout.hypes", _scoutHypes));
            into.Add(new("scout.held_alone", _scoutHeldAlone));
            into.Add(new("scout.knight_steps", _scoutKnightSteps));
        }
    }
}
