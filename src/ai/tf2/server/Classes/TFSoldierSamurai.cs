using SourceSharp.Ai.TF2.Senses;
using TF2.Shared;

namespace SourceSharp.Ai.TF2.Trees;

public sealed partial class TFDecider
{
    /// <summary>
    /// The Soldierai (round 2 §5; the subclass guide's "Soldierai": the Black Box or the Direct Hit, the Concheror, the
    /// Half-Zatoichi): rockets at range, the katana up close, the katana against a katana, the Concheror for its heal on hit.
    /// <list type="bullet">
    /// <item><b>The blade up close.</b> A target within <see cref="SamuraiDraw"/> and health over <see cref="SamuraiDrawHealth"/>:
    /// the katana comes out, loaded launcher or not.</item>
    /// <item><b>The duel.</b> An enemy in sight with a katana in his hands within <see cref="SamuraiDuelReach"/>: the katana comes
    /// out to meet him. Stock's honourbound duel (<c>CTFKatana::GetMeleeDamage</c>, tf_weapon_sword.cpp:548-571): a katana
    /// striking a holder of an honourbound blade hits for at least thrice his health, so the first blow of either decides it,
    /// and a rocket that does not kill leaves the bot to his one blow.</item>
    /// <item><b>The toll.</b> Drawn with no kill since, the blade costs 50 to put away and cannot be with 50 or less
    /// (<c>CTFWeaponBase::CanHolster</c>/<c>Holster</c>, the port's <c>TFHonorBound</c>): the bot keeps it out until it kills, or
    /// until no enemy is near and it has <see cref="SamuraiPayHealth"/> to pay.</item>
    /// <item><b>The Concheror</b> (354) is popped full with an enemy in sight and the bot hurt under <see cref="SamuraiConchShare"/>,
    /// with no teammate needed: its 35 % of the damage dealt back as health is the bot's own.</item>
    /// </list>
    /// </summary>
    private sealed partial class SoldierPlay
    {
        private int _katanaDraws, _katanaDuels, _duelsWon, _tollsPaid;
        private Tick _bladeOutAt = new(-1), _bladeKillsSeen;
        private bool _bladeOut, _bladeKilled, _lastTargetKatana;

        private bool Samurai => Is(TFSoldierClass.Soldierai);

        /// <summary>The kit's melee when it is honourbound (the Half-Zatoichi), else -1.</summary>
        private static int BladeKind(TFHud kit)
            => kit.TryWielded(TFLoadoutSlot.Melee, out TFKitItem item) && item.Has(HonorBoundAttribute) ? item.WeaponKind : -1;

        /// <summary>Whether the target in sight holds a katana, as the bot's client draws his weapon.</summary>
        private bool TargetHoldsKatana()
            => D._targetSighted && D._target is { } t && D._view.TryActor(t.Id, out ActorFacts f) && D._map.Weapons.TryGet(f.WeaponSeen, out WeaponFacts w)
               && w.Name == KatanaClass;

        /// <summary>Whether the blade in hand has killed since it came out (the toll is then paid), as the game counts it: a kill by the blade (<see cref="NoteBlade"/>).</summary>
        private bool BladeKilled => _bladeOut && _bladeKilled;

        /// <summary>
        /// The blade's stamp and its kills, each decide (the review's C6): stamped whenever the blade comes into the hands, by the
        /// Soldierai's draw or the general melee swap alike, and cleared when it leaves them; a kill counts as the blade's only with
        /// it out past its deploy and the target last fought within its reach (the game counts the weapon in hand: a rocket fired
        /// before the draw that kills after it is not the blade's).
        /// </summary>
        private void NoteBlade(bool killed, float lastTargetDist)
        {
            int blade = D.Kit is { } kit ? BladeKind(kit) : -1;
            bool held = blade >= 0 && D._self.ActiveWeapon == blade;
            if (held && !_bladeOut)
                (_bladeOut, _bladeKilled, _bladeOutAt, _bladeKillsSeen) = (true, false, D._now, D._memory.OwnKills.Last);
            else if (!held)
                (_bladeOut, _bladeKilled) = (false, false);
            if (_bladeOut && killed && D._memory.OwnKills.Last != _bladeKillsSeen && (D._now - _bladeOutAt) * D._tick >= DeploySeconds
                && lastTargetDist <= SoldierMeleeSwap)
                _bladeKilled = true;
            _bladeKillsSeen = D._memory.OwnKills.Last;
        }

        /// <summary>The Soldierai's hands in a fight with the blade out: true while it stays (until it kills, or the fight is far and the toll affordable).</summary>
        private bool SamuraiFightHands(TFHud kit, int active, float dist)
        {
            int blade = BladeKind(kit);
            if (!Samurai || blade < 0 || active != blade)
                return false;
            if (BladeKilled || (dist > SamuraiLeave && D._self.Health >= SamuraiPayHealth))
            {
                if (!BladeKilled)
                    _tollsPaid++;
                return false;
            }

            return true;
        }

        /// <summary>
        /// The Soldierai's draw, before the trigger (a launcher loaded at a target 200 u off fires every decide, and the hands
        /// would never come): the blade out for a target within <see cref="SamuraiDraw"/>, or a katana within
        /// <see cref="SamuraiDuelReach"/>. True when it drew.
        /// </summary>
        private bool SamuraiDraws(TFHud kit, int active)
        {
            int blade = BladeKind(kit);
            if (!Samurai || blade < 0 || active == blade || !D._targetSighted || D._target is null || D.Busy || D._now < D._handsAt)
                return false;
            float dist = D._targetDist;
            bool duel = TargetHoldsKatana() && dist <= SamuraiDuelReach;
            if (!duel && (dist > SamuraiDraw || D._self.Health <= SamuraiDrawHealth))
                return false;
            D.Select(blade);
            _katanaDraws++;
            if (duel)
                _katanaDuels++;
            return true;
        }

        /// <summary>In a lull with the blade out and no kill: it stays out unless the toll is affordable.</summary>
        private bool SamuraiKeepsBlade(TFHud kit, int active)
            => Samurai && BladeKind(kit) is var blade && blade >= 0 && active == blade && !BladeKilled && D._self.Health < SamuraiPayHealth;

        /// <summary>The Concheror's own arm: full, an enemy in sight, the bot hurt.</summary>
        private bool ConchDue(TFKitItem banner)
            => Samurai && banner.Defindex == ConcherorDefindex && D._targetSighted && D.HealthShare < SamuraiConchShare;

        /// <summary>A kill's tally for the duel: the target held a katana and the bot its blade.</summary>
        private void TallyDuel(bool killed)
        {
            if (killed && _lastTargetKatana && _lastTargetMelee)
                _duelsWon++;
            if (D._target is not null)
                _lastTargetKatana = TargetHoldsKatana();
        }

        private void CountSamurai(List<KeyValuePair<string, long>> into)
        {
            into.Add(new("soldier.katana_draws", _katanaDraws));
            into.Add(new("soldier.katana_duels", _katanaDuels));
            into.Add(new("soldier.duels_won", _duelsWon));
            into.Add(new("soldier.tolls_paid", _tollsPaid));
        }
    }

    /// <summary>The honourbound mark (stock's <c>honorbound</c>) and the katana's item class as a client draws it.</summary>
    internal const string HonorBoundAttribute = "honorbound", KatanaClass = "tf_weapon_katana";

    /// <summary>The Concheror's defindex.</summary>
    public const int ConcherorDefindex = 354;

    /// <summary>The Soldierai's blade: drawn within this of its target with more than this health; a katana met within this.</summary>
    public const float SamuraiDraw = 220f, SamuraiDrawHealth = 80f, SamuraiDuelReach = 600f;

    /// <summary>The blade is put away unpaid only with no enemy within this and at least this health (the toll is 50).</summary>
    public const float SamuraiLeave = 700f, SamuraiPayHealth = 150f;

    /// <summary>The Concheror's own pop: hurt under this share of health.</summary>
    public const float SamuraiConchShare = 0.6f;
}
