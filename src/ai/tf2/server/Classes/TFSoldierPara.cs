using SourceSharp.Abi;
using SourceSharp.Ai.TF2.Knowledge;
using SourceSharp.Ai.TF2.Senses;
using TF2.Server.Projectiles;
using TF2.Shared;
using TF2.Shared.Movement;

namespace SourceSharp.Ai.TF2.Trees;

public sealed partial class TFDecider
{
    /// <summary>
    /// The Paratrooper (round 2 §5; the subclass guide's "Paratrooper": Air Strike 1104, B.A.S.E. Jumper 1101, the Market
    /// Gardener): it keeps the high ground longer than a Soldier, opens the parachute after a jump, picks Scouts and Medics
    /// from a safe range and keeps off Heavies and Snipers, which shut it down.
    /// <list type="bullet">
    /// <item><b>Fire from the air.</b> In a rocket jump's flight, its blast felt (round 2's S1 lends the hands), with the
    /// launcher out and the target in sight below it, the look goes to where the general aim led him and the trigger is
    /// held: the Air Strike fires faster while blast-jumping (<c>rocketjump_attackrate_bonus</c>).</item>
    /// <item><b>The chute over a target.</b> Past the apex with that target in sight below, the B.A.S.E. Jumper opens
    /// whatever the landing (the general rule opens it only over a far landing or a gap): it floats at 100 u/s over him,
    /// firing.</item>
    /// <item><b>Range.</b> It holds the band <see cref="ParaNear"/> to <see cref="ParaFar"/> (its splash is 0.85 of stock's), and
    /// backs off a Heavy in sight within <see cref="ParaHeavyReach"/>.</item>
    /// <item><b>Targets.</b> A Scout is worth more at any range, a Medic more; a Heavy and a Sniper less.</item>
    /// </list>
    /// The tallies every Soldier keeps (so the stock control has them too): the decides with a target in sight and those
    /// spent above it, the kills by the class of the target last in sight, the deaths by the class of the enemy last in sight.
    /// </summary>
    private sealed partial class SoldierPlay
    {
        private int _airShots, _paraChutes, _targetDecides, _aboveDecides, _heavyBackOffs;
        private readonly int[] _killsOf = new int[(int)TFClass.Engineer + 1], _deathsFacing = new int[(int)TFClass.Engineer + 1];
        private Tick _killsSeen;
        private int _lastTargetClass;
        private bool _lastTargetMelee, _deathTallied;
        private float _lastTargetDist = float.MaxValue;
        private int _meleeKills;

        private bool Paratrooper => Is(TFSoldierClass.Paratrooper);

        /// <summary>The target in sight below the bot, by a rocket's way: under it by <see cref="ParaBelow"/> and past its own blast.</summary>
        private bool TargetBelow()
            => D._targetSighted && D._target is not null && D._self.Origin.Z - D._targetPos.Z >= ParaBelow && D._targetDist > SelfBlastUnits;

        /// <summary>The Paratrooper's ask in flight: the trigger held and the point to look at (the target's led feet, a stimulus), with the launcher out; false for none.</summary>
        private bool AirFire(out AiVector at, ref int hold)
        {
            at = default;
            if (!Paratrooper || D._self.ActiveWeapon != LauncherKind || D._self.Clip <= 0 || !TargetBelow() || D._target is not { } target)
                return false;
            // The general aim's led feet when this decide made one; else his feet led by the rocket's flight (the trigger is
            // the jump's in its approach, and the tree's aim waits on it).
            at = D._look.Kind == LookKind.Actor && D._look.Actor == target.Id
                ? D._look.Point
                : D._targetPos + target.LastSeenVel * (D._targetDist / TFProjectileDefs.RocketSpeed) + new AiVector(0f, 0f, TFKnowledge.FeetAim);
            hold |= GameMovement.InAttack;
            _airShots++;
            return true;
        }

        /// <summary>The Paratrooper's chute: past the apex, a target in sight below.</summary>
        private bool ParaChuteDue() => Paratrooper && D._self.Velocity.Z < 0f && TargetBelow();

        /// <summary>The Paratrooper's footwork with the launcher out: back off a Heavy near, else hold its band; false for another archetype.</summary>
        private bool ParaFootwork()
        {
            if (!Paratrooper || !D._targetSighted || D._target is null)
                return false;
            float approach;
            if ((TFClass)D._target.ClassBelieved == TFClass.HeavyWeapons && D._targetDist < ParaHeavyReach)
            {
                approach = -0.8f;
                _heavyBackOffs++;
            }
            else
                approach = D._targetDist > ParaFar ? 0.8f : D._targetDist < ParaNear ? -0.6f : 0f;
            if (D.Feel.Fight)
                D.FightStep(approach);
            else
                D.Strafe(approach);
            D._verdict = approach > 0f ? "closing" : approach < 0f ? "backing off" : "holding range";
            return true;
        }

        /// <summary>The Paratrooper's say on a target (added to the Soldier's): Scouts and Medics worth more, Heavies and Snipers less.</summary>
        private float ParaBonus(TFClass cls, float distance) => !Paratrooper ? 0f : cls switch
        {
            TFClass.Scout => ParaScoutBonus + (distance > SoldierScoutChase ? ScoutFarDiscount : 0f),
            TFClass.Medic => ParaMedicBonus,
            TFClass.HeavyWeapons => -ParaHeavyDiscount,
            TFClass.Sniper => -ParaSniperDiscount - SniperBonus,
            _ => 0f,
        };

        /// <summary>Each decide's tallies: the target in sight and above it, a new kill by its target's class and the weapon in hand.</summary>
        private void Tally()
        {
            _deathTallied = false;
            bool killed = D._memory.OwnKills.Last != _killsSeen;
            NoteBlade(killed, _lastTargetDist);
            TallyDuel(killed);
            if (killed)
            {
                _killsSeen = D._memory.OwnKills.Last;
                if ((uint)_lastTargetClass < (uint)_killsOf.Length)
                    _killsOf[_lastTargetClass]++;
                if (_lastTargetMelee)
                    _meleeKills++;
            }

            if (D._target is { } t)
            {
                _lastTargetClass = t.ClassBelieved;
                _lastTargetDist = D._targetDist;
                _lastTargetMelee = D.Kit is { } kit && MeleeKind(kit) is var melee && melee >= 0 && D._self.ActiveWeapon == melee;
            }

            if (!D._targetSighted || D._target is null)
                return;
            _targetDecides++;
            if (D._self.Origin.Z - D._targetPos.Z >= ParaAbove)
                _aboveDecides++;
        }

        /// <summary>A death, by the class of the enemy last in sight (the target the bot fought): once a death, though the tree is told it is dead at every decide till it respawns.</summary>
        private void TallyDeath(bool died)
        {
            // The blade's stamp goes with every life's end; the death is tallied only for a death, once (a class changed alive is none:
            // the Fable review of r5med, third round, finding 4).
            _bladeOut = _bladeKilled = false;
            if (!died || _deathTallied)
                return;
            _deathTallied = true;
            if ((uint)_lastTargetClass < (uint)_deathsFacing.Length && _lastTargetClass != 0)
                _deathsFacing[_lastTargetClass]++;
        }

        private void CountPara(List<KeyValuePair<string, long>> into)
        {
            into.Add(new("soldier.air_shots", _airShots));
            into.Add(new("soldier.para_chutes", _paraChutes));
            into.Add(new("soldier.target_decides", _targetDecides));
            into.Add(new("soldier.above_decides", _aboveDecides));
            into.Add(new("soldier.heavy_backoffs", _heavyBackOffs));
            into.Add(new("soldier.melee_kills", _meleeKills));
            for (int c = 1; c < _killsOf.Length; c++)
            {
                into.Add(new("soldier.kills_" + TFClassNames.Raw((TFClass)c), _killsOf[c]));
                into.Add(new("soldier.deaths_facing_" + TFClassNames.Raw((TFClass)c), _deathsFacing[c]));
            }
        }
    }

    /// <summary>A target this far under the bot is below it for the air fire and the chute; one this far under it is one the bot is above.</summary>
    public const float ParaBelow = 96f, ParaAbove = 64f;

    /// <summary>The Paratrooper's band, and how near a Heavy in sight it backs off from.</summary>
    public const float ParaNear = 600f, ParaFar = 1400f, ParaHeavyReach = 1000f;

    /// <summary>The Paratrooper's target bonuses: a Scout (at any range), a Medic; a Heavy and a Sniper less.</summary>
    public const float ParaScoutBonus = 0.3f, ParaMedicBonus = 0.3f, ParaHeavyDiscount = 0.3f, ParaSniperDiscount = 0.25f;
}
