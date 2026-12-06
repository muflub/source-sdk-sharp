using SourceSharp.Ai.TF2.Senses;
using TF2.Shared;
using TF2.Shared.Player;

namespace SourceSharp.Ai.TF2.Trees;

public sealed partial class TFDecider
{
    /// <summary>
    /// Round 3's styles of the Scout (round2.md §5, §6): the Milkman's safer footwork, the Bonk Boy's hops and hype. A
    /// charging knight's line is the shared rule's (TFDecider.ChargeLine.cs, lane r3dem), every class's.
    /// </summary>
    private sealed partial class ScoutPlay
    {
        private long _scoutHypes, _scoutHeldAlone;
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
        }
    }
}
