using SourceSharp.Ai.TF2.Senses;
using TF2.Shared;

namespace SourceSharp.Ai.TF2.Trees;

public sealed partial class TFDecider
{
    /// <summary>
    /// Round 2's Spy styles (round2.md §5 "Spy": the guide has none, so they come from round 1's research, spy.md §2), each
    /// read off the bot's own kit so a pinned item plays its way whatever the archetype's name:
    /// <list type="bullet">
    /// <item><b>Conniver's Kunai</b> (356: <c>sanguisuge</c>, 70 health): found out and not over its base health, it does not
    /// duel with the revolver; it runs for its spawn and cloaks (a stab's stolen health, up to 210, lets it fight on).</item>
    /// <item><b>Your Eternal Reward</b> (225: <c>set_disguise_on_backstab</c>, <c>mod_disguise_consumes_cloak</c>): a disguise
    /// by hand needs and spends a full meter, so it asks one only at 100 and never cloaks to cross undisguised; after a stab
    /// the game dresses it as the victim, and it walks off as him, no cloak for <see cref="YerWalkOffSeconds"/>.</item>
    /// <item><b>The Cloak and Dagger</b> (60: <c>set_weapon_mode</c> 2, the motion cloak, which refills standing still): it
    /// cloaks from <see cref="DaggerCloakFrom"/>, stays cloaked with nobody near, and with the meter under that stands still
    /// cloaked until <see cref="DaggerRestUntil"/> (research §4.3 A4) rather than walk out of the cloak.</item>
    /// </list>
    /// The numbers not stock's are the lane's, to measure.
    /// </summary>
    internal sealed partial class SpyPlay
    {
        /// <summary>The Kunai's base health is 70 (<c>add_maxhealth</c> -55); over the Spy's own 125 it holds a stab's stolen health and fights on.</summary>
        public const int KunaiFightsOver = 125;

        /// <summary>Found out for the Kunai: hurt within <see cref="BlownSeconds"/>, or undisguised with an enemy facing it this near.</summary>
        public const float KunaiSeenNear = 600f;

        /// <summary>The cloak the Kunai presses to get away needs this much meter.</summary>
        public const float KunaiCloakFrom = 20f;

        /// <summary>YER's disguise by hand needs a full meter (<c>mod_disguise_consumes_cloak</c>, TFSpy's disguise run).</summary>
        public const float YerDressMeter = 100f;

        /// <summary>After a YER stab the Spy wears the victim and walks off: no cloak this long.</summary>
        public const float YerWalkOffSeconds = 5f;

        /// <summary>The Cloak and Dagger cloaks from this meter, and under it stands still cloaked until <see cref="DaggerRestUntil"/>.</summary>
        public const float DaggerCloakFrom = 25f, DaggerRestUntil = 80f;

        private int _kunaiFlees, _yerDressWaits, _yerWalkOffs, _daggerStill;
        private bool _daggerResting;

        /// <summary>The knife in the kit steals the victim's health (the Kunai's <c>sanguisuge</c>).</summary>
        private bool KunaiKnife => KnifeHas("sanguisuge");

        /// <summary>The knife in the kit dresses the Spy as its victim (Your Eternal Reward's <c>set_disguise_on_backstab</c>).</summary>
        private bool YerKnife => KnifeHas("set_disguise_on_backstab");

        /// <summary>The watch in the kit is the motion cloak (the Cloak and Dagger's <c>set_weapon_mode</c> 2).</summary>
        private bool DaggerWatch => D.Kit is { } kit && kit.TryItem(TFLoadoutSlot.Pda2, out TFKitItem w) && Mode(w) == 2;

        private bool KnifeHas(string attribute)
        {
            if (D.Kit is not { } kit || !kit.TryItem(TFLoadoutSlot.Melee, out TFKitItem knife))
                return false;
            foreach (global::TF2.Server.Econ.TFOwnKitAttribute a in knife.Attributes)
            {
                if (a.Class == attribute && a.Value != 0f)
                    return true;
            }

            return false;
        }

        private bool HurtRecently => D._memory.Board.LastAttackTick.Value > 0 && (D._now - D._memory.Board.LastAttackTick) * D._tick < BlownSeconds;

        /// <summary>The Kunai found out, at no more than its own health: it gets away (the move, and the cloak when it can).</summary>
        private bool KunaiGetsAway
            => KunaiKnife && D._self.Health <= KunaiFightsOver && (HurtRecently || (!Disguised && !Cloaked && EnemyWithin(KunaiSeenNear, facing: true)));

        /// <summary>The fight weighs little while the Kunai gets away, so the tree's other branches take it elsewhere.</summary>
        private float StyleWeigh(string branch) => branch == TFDecider.Fight && KunaiGetsAway ? LetGoWeight : 1f;

        /// <summary>
        /// The styles' moves, every decide after the tree: the Kunai found out runs for its spawn; the Cloak and Dagger, cloaked
        /// under <see cref="DaggerCloakFrom"/>, stands still until <see cref="DaggerRestUntil"/> (unless just hurt).
        /// </summary>
        private void StyleMoves()
        {
            if (KunaiGetsAway)
            {
                _kunaiFlees++;
                Flee();
                D._verdict = "found out, getting away";
                return;
            }

            if (!DaggerWatch || !Cloaked)
            {
                _daggerResting = false;
                return;
            }

            if (CloakLeft < DaggerCloakFrom)
                _daggerResting = true;
            else if (CloakLeft >= DaggerRestUntil)
                _daggerResting = false;
            if (!_daggerResting || HurtRecently)
                return;
            _daggerStill++;
            D._move = MoveIntent.Hold;
            D._verdict = "still in the cloak, refilling";
        }

        /// <summary>Whether the YER Spy holds back a disguise by hand: only at a full meter, which it spends.</summary>
        private bool YerHoldsDress()
        {
            if (!YerKnife || CloakLeft >= YerDressMeter)
                return false;
            _yerDressWaits++;
            return true;
        }

        /// <summary>
        /// Whether a style holds back the press that would cloak the Spy: YER undisguised keeps its meter for the disguise, and
        /// after a stab walks off as the victim; the Kunai getting away cloaks from <see cref="KunaiCloakFrom"/>, which the
        /// general rule's 40 does not ask.
        /// </summary>
        private bool StyleHoldsCloak()
        {
            if (!YerKnife)
                return false;
            if (!Disguised)
                return true;
            if (_stabbedAt.Value > 0 && (D._now - _stabbedAt) * D._tick < YerWalkOffSeconds)
            {
                _yerWalkOffs++;
                return true;
            }

            return false;
        }

        /// <summary>The Kunai's cloak to get away: pressed with the meter it has, once a fade.</summary>
        private bool KunaiCloak()
        {
            if (!KunaiGetsAway || Cloaked || CloakLeft < KunaiCloakFrom || D._now < _cloakAt || !Send(Row(ref _cloakRow, TFSpyClass.Cloak)))
                return false;
            _cloaks++;
            _cloakAt = D._now + (int)(CloakEverySeconds / D._tick);
            return true;
        }

        /// <summary>
        /// The Cloak and Dagger's watch: pressed from <see cref="DaggerCloakFrom"/> with an enemy within <see cref="CloakNear"/>;
        /// cloaked, pressed again only short of the victim or the sap target (never for want of an enemy, never at a low
        /// meter: standing still refills it).
        /// </summary>
        private bool DaggerCloak()
        {
            if (D._now < _cloakAt)
                return false;
            bool near = (D._targetSighted && D._targetDist < DecloakShort) || SapTargetWithin(DecloakShort);
            bool press = Cloaked ? near : CloakLeft >= DaggerCloakFrom && EnemyWithin(CloakNear, facing: false) && !near && !Disguising;
            if (!press || !Send(Row(ref _cloakRow, TFSpyClass.Cloak)))
                return false;
            if (Cloaked)
                _decloaks++;
            else
                _cloaks++;
            _cloakAt = D._now + (int)(CloakEverySeconds / D._tick);
            return true;
        }

        private void CountStyles(List<KeyValuePair<string, long>> into)
        {
            into.Add(new("spy.kunai_flees", _kunaiFlees));
            into.Add(new("spy.yer_dress_waits", _yerDressWaits));
            into.Add(new("spy.yer_walk_offs", _yerWalkOffs));
            into.Add(new("spy.dagger_still", _daggerStill));
        }
    }
}
