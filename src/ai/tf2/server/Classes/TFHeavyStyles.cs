using TF2.Shared;

namespace SourceSharp.Ai.TF2.Trees;

/// <summary>The round 2 playstyles' numbers (round2.md §5 "Heavy": the guide's Fat Scout and Boxer).</summary>
public static partial class TFHeavyClass
{
    /// <summary>The Fat Scout's (Tomislav, a shotgun, the GRU) and the Boxer's (the Steak, the Killing Gloves of Boxing) archetypes' names.</summary>
    public const string FatScout = "FatScout", Boxer = "Boxer";

    /// <summary>The Tomislav, the Shotgun, the Gloves of Running Urgently; the Buffalo Steak Sandvich, the Killing Gloves of Boxing.</summary>
    public const int Tomislav = 424, HeavyShotgun = 11, Gru = 239, Steak = 311, Kgb = 43;

    /// <summary>
    /// The Fat Scout draws his shotgun for a target in sight within this, or a lost one last perceived within
    /// <see cref="FatQuietSeconds"/> and believed within it; further off he keeps the GRU out and keeps moving. The research's
    /// Mobile switch (heavy.md §4.4 F: "at first sight or belief within 1200 u"; the GRU's holster is 50 % slower, so early).
    /// </summary>
    public const float FatDrawReach = 1200f;

    /// <summary>With nobody seen for this long the Fat Scout puts the GRU back out (research §4.4 F's 2 s quiet).</summary>
    public const float FatQuietSeconds = 2f;

    /// <summary>In a lull he first loads the shotgun, for at most this long after the last enemy seen, then takes the GRU out.</summary>
    public const float FatReloadSeconds = 5f;

    /// <summary>
    /// The minigun is the Fat Scout's last resort: the shotgun dry, or his health under this share with a target in sight
    /// within <see cref="FatCornerReach"/> (cornered: the guide's "only as a last resort").
    /// </summary>
    public const float FatLastResortShare = 0.35f, FatCornerReach = 500f;

    /// <summary>Two enemies or more in sight within this, and the Fat Scout runs (the guide: "runs when surrounded").</summary>
    public const float SurroundReach = 900f;

    /// <summary>
    /// Surrounded, the Fight branch's score is raised by this, so its footwork (the run) takes him over the walk to the
    /// objective: he runs for the nearest heal place, else straight away from his target, the GRU out (the gloves' +30 % speed,
    /// mult_player_movespeed_active 1.3).
    /// </summary>
    public const float FatRunWeight = 1.5f;

    /// <summary>
    /// The GRU drains the max health toward tf_maxhealth_drain_hp_min (100 of the Heavy's 300) while it is out, the health with
    /// it, and gives both back at the same rate once it is put away (TFPlayerResupply's drain, stock tf_player.cpp:14293-14441).
    /// With his health at this share or more of his drained maximum (his own HUD, <see cref="TFHeavyMeters.MaxHealth"/>) he is
    /// not hurt, and does not go to heal: live (cp_granary, 678c6a0a6f, 4 Fat Scouts) three of them spent 248-264 of 300 s on
    /// Survive, "hurt" at 100 of 300, healing at packs that could not raise a drained maximum.
    /// </summary>
    public const float DrainedFullShare = 0.9f;

    /// <summary>
    /// A gun the HUD showed dry (clip and pool empty, the last time it was in hand) is taken out again in a lull this long after,
    /// so the HUD reads it once more: a pack or the cabinet may have filled it, and only the gun in hand shows its rounds.
    /// </summary>
    public const float DryRecheckSeconds = 15f;

    /// <summary>The Fat Scout's shotgun band: he closes on a target past this, and never backs off one (no blast of his own to keep clear of).</summary>
    public const float FatShotgunBand = 450f;

    /// <summary>The Boxer swings at a light class in sight within this (he closes at 230 u/s), at any class within <see cref="BoxerMeleeReach"/>; else the minigun.</summary>
    public const float BoxerChaseReach = 700f, BoxerMeleeReach = 200f;

    /// <summary>
    /// The Boxer eats the Steak for a light class believed within this, out of sight and last perceived within
    /// <see cref="PreSpinBeliefSeconds"/>: the ambush (research §4.4 E: "a target believed within 900 u"), with nobody seen for
    /// <see cref="EatQuietSeconds"/> (the taunt leaves him defenceless) and never for a Heavy.
    /// </summary>
    public const float BoxerSteakReach = 900f;

    /// <summary>Under the Steak (16 s of mini-crits, melee only) the Boxer goes to heal only under this share (research §4.4 E).</summary>
    public const float SteakHurtShare = 0.25f;

    /// <summary>The Boxer's bonus to a light class's priority (125-150 health: the Scout, Engineer, Medic, Sniper, Spy).</summary>
    public const float LightBonus = 0.2f;

    /// <summary>Whether <paramref name="c"/> is a light class (stock's 125 or 150 health).</summary>
    public static bool Light(TFClass c) => c is TFClass.Scout or TFClass.Engineer or TFClass.Medic or TFClass.Sniper or TFClass.Spy;

    /// <summary>
    /// Every Heavy's bonus to an enemy in sight thrown into the air by a blast (round2.md §6: "hitscan classes raise an airborne
    /// Soldier's priority"): he cannot change his course in the air, and the minigun's bullets meet him at once.
    /// </summary>
    public const float AirborneBonus = 0.15f;
}

public sealed partial class TFDecider
{
    /// <summary>
    /// The Heavy's round 2 playstyles (round2.md §5): the Fat Scout (travels on the GRU, fights with the shotgun, the minigun only
    /// as a last resort, runs when surrounded) and the Boxer (melee first at light classes, the Steak eaten for an ambush); and
    /// every Heavy's counter (§6: an airborne blast jumper first).
    /// </summary>
    private sealed partial class HeavyPlay
    {
        private bool FatScout => Archetype == TFHeavyClass.FatScout;

        /// <summary>The doing record's verdict while the Fat Scout runs from two enemies or more.</summary>
        public const string RunVerdict = "surrounded: running";

        private bool Boxer => Archetype == TFHeavyClass.Boxer;

        /// <summary>When each slot's gun was last in hand showing no rounds at all (-1: not known dry), by <see cref="TFLoadoutSlot"/>.</summary>
        private readonly Tick[] _dryAt = [new(-1), new(-1), new(-1)];
        private long _aliveDecides, _meleeDecides, _secondaryDecides, _primaryDecides, _lastResortDecides, _surroundedDecides;
        private long _boxerSwingDecides, _steakEats, _steakLockedDecides, _steakOffMelee, _styleSelects;

        /// <summary>Whether the Steak's melee lock is on him (his own HUD, <see cref="TFHeavyMeters.SteakLock"/>).</summary>
        private bool SteakLocked => (D.Kit?.Meter(TFHeavyMeters.SteakLock, 0f) ?? 0f) > 0.5f;

        /// <summary>Whether two enemies or more are in sight within <see cref="TFHeavyClass.SurroundReach"/> (as his client draws them).</summary>
        private bool Surrounded
        {
            get
            {
                int near = 0;
                foreach (ref readonly ActorFacts f in D._view.Sighted)
                {
                    if (!TeamRule.Friends(D._self.Team, f.Team) && D._self.Origin.DistanceTo(f.Origin) <= TFHeavyClass.SurroundReach && ++near >= 2)
                        return true;
                }

                return false;
            }
        }

        /// <summary>The weapons in hand this life, by slot, and the Steak's lock: the styles' measure (round2.md §5).</summary>
        private void NoteStyle(Senses.TFKitItem? primary, Senses.TFKitItem? secondary, Senses.TFKitItem? melee)
        {
            _aliveDecides++;
            NoteDry(primary);
            NoteDry(secondary);
            if (FatScout)
            {
                if (Surrounded)
                    _surroundedDecides++;
                else if (FatTargetNear && LastResort(secondary))
                    _lastResortDecides++;
            }

            if (Boxer && BoxerSwings)
                _boxerSwingDecides++;
            if (Holding(melee))
                _meleeDecides++;
            else if (Holding(secondary))
                _secondaryDecides++;
            else if (Holding(primary))
                _primaryDecides++;
            if (!SteakLocked)
                return;
            _steakLockedDecides++;
            // The lock comes on at the bite, mid-taunt, with the Steak still in hand: off the melee only once the taunt is over
            // (TFSteakMeleeSwitch puts him to it then) would be the lock failing.
            if (!Holding(melee) && (D._self.Conditions & ActorConditions.Taunting) == 0)
                _steakOffMelee++;
        }

        /// <summary>
        /// The weapon a playstyle (the Fat Scout, the Boxer) wants in hand now, or null when it leaves the hands to the Heavy's
        /// own. The item in hand when it keeps what it holds (a fight just ended, a shotgun being loaded).
        /// </summary>
        private Senses.TFKitItem? StyleWant(Senses.TFKitItem? primary, Senses.TFKitItem? secondary, Senses.TFKitItem? melee)
        {
            if (FatScout)
                return FatWant(primary, secondary, melee);
            if (Boxer)
                return BoxerWant(primary, melee);
            return null;
        }

        /// <summary>The kit's item in hand among <paramref name="items"/>, or null.</summary>
        private Senses.TFKitItem? InHand(params Senses.TFKitItem?[] items)
        {
            foreach (Senses.TFKitItem? item in items)
            {
                if (Holding(item))
                    return item;
            }

            return null;
        }

        /// <summary>The gun in hand read off the HUD: dry (no clip and no pool: a minigun's clip reads -1) from now, or not dry.</summary>
        private void NoteDry(Senses.TFKitItem? gun)
        {
            if (gun is null || (uint)gun.Slot >= (uint)_dryAt.Length || !Holding(gun))
                return;
            _dryAt[(int)gun.Slot] = D._self.Clip <= 0 && D._self.Reserve <= 0 ? D._now : new Tick(-1);
        }

        /// <summary>Whether <paramref name="gun"/> was dry the last time it was in hand.</summary>
        private bool KnownDry(Senses.TFKitItem? gun) => gun is not null && (uint)gun.Slot < (uint)_dryAt.Length && _dryAt[(int)gun.Slot].Value >= 0;

        /// <summary>A gun known dry for <see cref="TFHeavyClass.DryRecheckSeconds"/> or more, to take out in a lull and read again; else null.</summary>
        private Senses.TFKitItem? DryRecheck(params Senses.TFKitItem?[] guns)
        {
            foreach (Senses.TFKitItem? gun in guns)
            {
                if (KnownDry(gun) && Seconds(_dryAt[(int)gun!.Slot]) >= TFHeavyClass.DryRecheckSeconds)
                    return gun;
            }

            return null;
        }

        /// <summary>Whether the Fat Scout's minigun is his last resort now: the shotgun dry (or none), or cornered under <see cref="TFHeavyClass.FatLastResortShare"/>.</summary>
        private bool LastResort(Senses.TFKitItem? secondary)
            => KnownDry(secondary) || secondary is null
               || (OwnShare < TFHeavyClass.FatLastResortShare && D._targetSighted && D._targetDist <= TFHeavyClass.FatCornerReach);

        /// <summary>
        /// His health over his own maximum as his HUD draws it (<see cref="TFHeavyMeters.MaxHealth"/>: the GRU's drain included),
        /// the class's maximum when the HUD shows none or more: at 100 of a drained 100 he is whole, not at a third.
        /// </summary>
        private float OwnShare
        {
            get
            {
                float max = D.Kit?.Meter(TFHeavyMeters.MaxHealth) ?? -1f;
                return max > 0f && max < D.MaxHealth ? Math.Clamp(D._self.Health / max, 0f, 1f) : D.HealthShare;
            }
        }

        /// <summary>Whether a target is in sight within the Fat Scout's draw reach, or was perceived there within his quiet seconds.</summary>
        private bool FatTargetNear
            => D._target is { } t && D._targetDist <= TFHeavyClass.FatDrawReach
               && (D._targetSighted || Seconds(t.LastPerceivedTick) <= TFHeavyClass.FatQuietSeconds);

        private Senses.TFKitItem? FatWant(Senses.TFKitItem? primary, Senses.TFKitItem? secondary, Senses.TFKitItem? melee)
        {
            if (Surrounded)
                return melee ?? secondary;
            if (FatTargetNear)
                // The minigun dry, the last resort is the shotgun still if it has rounds (cornered, review r3hvy-2 F1); both
                // guns dry: the gloves, not a swap back and forth between two empty guns (review r3hvy L5).
                return !LastResort(secondary) ? secondary : !KnownDry(primary) ? primary : KnownDry(secondary) ? melee : secondary ?? melee;
            if (Seconds(_heavyAnyEnemySeen) < TFHeavyClass.FatQuietSeconds)
                return InHand(primary, secondary, melee);
            if (Holding(secondary) && Seconds(_heavyAnyEnemySeen) < TFHeavyClass.FatReloadSeconds && ClipShort())
                return secondary;
            if (KnownDry(InHand(primary, secondary)) && Seconds(_heavyAnyEnemySeen) < TFHeavyClass.FatReloadSeconds)
                // The dry gun just taken out to be read again: its HUD has spoken, back to the gloves next.
                return InHand(primary, secondary);
            return DryRecheck(secondary, primary) ?? melee;
        }

        private Senses.TFKitItem? BoxerWant(Senses.TFKitItem? primary, Senses.TFKitItem? melee)
        {
            if (SteakLocked)
                // Under the lock the game keeps the melee in hand (TFMeleeBehaviour.CanHolster): he asks for no other.
                return InHand(primary, melee) ?? melee;
            if (D._targetSighted)
                // A dry minigun is no answer: the fists, not a swap back and forth (review r3hvy L5).
                return BoxerSwings || KnownDry(primary) ? melee : primary;
            if (Seconds(_heavyAnyEnemySeen) < TFHeavyClass.FatQuietSeconds)
                return InHand(primary, melee);
            // In a lull the fists are out: ready for the ambush (a dry minigun taken out once in a while to be read again).
            return DryRecheck(primary) ?? melee;
        }

        /// <summary>Whether the Boxer swings at the target in sight: any within <see cref="TFHeavyClass.BoxerMeleeReach"/>, a light class within <see cref="TFHeavyClass.BoxerChaseReach"/>.</summary>
        private bool BoxerSwings
            => D._targetSighted && (D._targetDist <= TFHeavyClass.BoxerMeleeReach
                                    || (TFHeavyClass.Light((TFClass)D._target!.ClassBelieved) && D._targetDist <= TFHeavyClass.BoxerChaseReach));

        /// <summary>
        /// A playstyle's change of weapon, asked before anything else of the hands (over a fire the general hands set: the Boxer
        /// takes his fists to a Scout he is shooting at): true when it selected. Not while an eat is under way.
        /// </summary>
        private bool StyleSwitch(Senses.TFKitItem? primary, Senses.TFKitItem? secondary, Senses.TFKitItem? melee)
        {
            if (_heavyEatPending || D._now < D._handsAt || StyleWant(primary, secondary, melee) is not { } want || Holding(want))
                return false;
            D.Select(want.WeaponKind);
            _styleSelects++;
            return true;
        }

        /// <summary>Whether the weapon in hand has a clip short of full and rounds to load it from.</summary>
        private bool ClipShort()
            => D.HeldFacts(out WeaponFacts own) && own.HasClip && D._self.Clip < own.ClipSize && D._self.Reserve > 0;

        /// <summary>
        /// The Fat Scout's shotgun loaded: empty in a fight, or short of full in a lull (the general hands load only the primary).
        /// True when he loads (or is loading).
        /// </summary>
        private bool FatLoads(Senses.TFKitItem? secondary)
        {
            if (!FatScout || !Holding(secondary) || !ClipShort() || (D._targetSighted && D._self.Clip > 0))
                return false;
            if ((D._self.Flags & SelfFlags.Reloading) == 0)
            {
                D._action = new ActionIntent(ActionKind.Reload, FireStyle.Tap, 0, ++D._oneShot);
                D._handsAt = D._now + (int)(D.SwitchSeconds / D._tick);
            }

            return true;
        }

        /// <summary>
        /// Whether the Boxer takes the Steak out now: not under its lock, its meter not known empty, nobody seen for
        /// <see cref="TFHeavyClass.EatQuietSeconds"/>, and a light class (never a Heavy) believed within
        /// <see cref="TFHeavyClass.BoxerSteakReach"/> out of sight and lately perceived.
        /// </summary>
        private bool WantsSteak()
            => Boxer && !SteakLocked && !D.Carrying && Seconds(_heavyAnyEnemySeen) >= TFHeavyClass.EatQuietSeconds
               && D._target is { } t && !D._targetSighted && D._targetDist <= TFHeavyClass.BoxerSteakReach
               && TFHeavyClass.Light((TFClass)t.ClassBelieved) && Seconds(t.LastPerceivedTick) <= TFHeavyClass.PreSpinBeliefSeconds;

        /// <summary>
        /// Whether the Boxer under the Steak's lock is above <see cref="TFHeavyClass.SteakHurtShare"/> of his own maximum: then he
        /// does not go to heal (the Survive branch weighs nothing). A weight, not a hurt share: with the skills' retreat rule on,
        /// the share a class names is read only in a lull and never under it (TFDecider.Feel.cs WantsHealth; review r3hvy L2).
        /// </summary>
        private bool SteakHolds => Boxer && SteakLocked && OwnShare >= TFHeavyClass.SteakHurtShare;

        /// <summary>
        /// Whether his health is low only for a drained maximum (the GRU's, or another item's mod_maxhealth_drain_rate): his own
        /// HUD's maximum under his class's, and his health at <see cref="TFHeavyClass.DrainedFullShare"/> of it or more.
        /// </summary>
        private bool DrainedFull
        {
            get
            {
                float max = D.Kit?.Meter(TFHeavyMeters.MaxHealth) ?? -1f;
                return max > 0f && max < D.MaxHealth && D._self.Health >= max * TFHeavyClass.DrainedFullShare;
            }
        }

        /// <summary>The Fat Scout's footwork with a weapon not the minigun: surrounded he runs; with the shotgun he closes past its band and never backs off.</summary>
        private bool? StyleFootwork()
        {
            if (!FatScout || HoldingMinigun)
                return null;
            if (Surrounded)
            {
                // The run, the GRU out: to the nearest heal place (his team's side), else straight away from the target.
                if (D.HealPlace(out AiVector heal))
                    D.GoTo(heal, MoveSpeed.Run);
                else
                    D.Strafe(-1f);
                D._verdict = RunVerdict;
                return true;
            }

            if (!Holding(Item(TFLoadoutSlot.Secondary)))
                return null;
            float approach = D._targetDist > TFHeavyClass.FatShotgunBand ? 0.8f : 0f;
            if (D.Feel.Fight)
                D.FightStep(approach);
            else
                D.Strafe(approach);
            D._verdict = approach > 0f ? "closing" : "holding range";
            return true;
        }

        /// <summary>The Boxer's light classes first (each read off the target's class as his scoreboard and client draw it).</summary>
        private float CounterBonus(TFClass cls) => Boxer && TFHeavyClass.Light(cls) ? TFHeavyClass.LightBonus : 0f;

        /// <summary>
        /// Every Heavy's counter (round2.md §6), through the shared hook: a target thrown into the air by a blast, while the minigun
        /// is in hand (the hitscan the rule is for: the fists or a shotgun are no answer, review r3hvy L5).
        /// </summary>
        public override float AirborneBonus(KnownActor target, in ActorFacts drawn) => HoldingMinigun ? TFHeavyClass.AirborneBonus : 0f;

        private void CountStyles(List<KeyValuePair<string, long>> into)
        {
            into.Add(new("heavy.alive_decides", _aliveDecides));
            into.Add(new("heavy.melee_decides", _meleeDecides));
            into.Add(new("heavy.secondary_decides", _secondaryDecides));
            into.Add(new("heavy.primary_decides", _primaryDecides));
            into.Add(new("heavy.last_resort_decides", _lastResortDecides));
            into.Add(new("heavy.surrounded_decides", _surroundedDecides));
            into.Add(new("heavy.boxer_swing_decides", _boxerSwingDecides));
            into.Add(new("heavy.steak_eats", _steakEats));
            into.Add(new("heavy.steak_locked_decides", _steakLockedDecides));
            into.Add(new("heavy.steak_off_melee", _steakOffMelee));
            into.Add(new("heavy.style_selects", _styleSelects));
        }
    }
}
