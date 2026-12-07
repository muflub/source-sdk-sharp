//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Ai.TF2.Knowledge;
using SourceSharp.Ai.TF2.Senses;
using TF2.Server.Econ;
using TF2.Shared;

namespace SourceSharp.Ai.TF2.Trees;

/// <summary>
/// The Medic's heal (plan_bots_teams_tf2 C.3, P7; medic.md §4.4 with the Fable review's fixes), on stock's
/// <c>CTFBotMedicHeal</c> (tf_bot_medic_heal.cpp) with only what a player has:
/// <list type="bullet">
/// <item>The patient: a teammate who called "Medic!" within <see cref="CallReach"/> first (any teammate's call, the
/// review's fix 4); else the flag carrier; else the best by class (Heavy = Soldier = Pyro, then Demoman; never a Medic,
/// Sniper, Engineer or Spy as the primary), keeping the one it has unless the other is much nearer (stock's
/// <c>SelectPreferred</c>, :176-217); while the charge runs or is ready on a good Über target, kept (:260-269).</item>
/// <item>A momentary heal target while the patient is stable (:589-604): a burning teammate within 0.9 of the beam's
/// reach first, else, out of a fight, one the HUD shows calling (at or under 75 %) or the target ID shows hurt. Stable
/// is read off the heal-target panel: full health, unhurt for <see cref="StableSeconds"/>, not burning.</item>
/// <item>The beam held on the heal target; when the medigun is on someone else, the trigger let go one decide in 1 to
/// 2 s to retarget (:609-629).</item>
/// <item>The medigun out, unless no charge is ready, the beam is on nobody and an enemy in sight is nearer than the
/// patient, the patient is beyond 1.1 x 600 u, or out of sight (:735-756): then the primary at the enemy.</item>
/// <item>The place (:758-782, :902-1047): with the charge ready or running, or the beam not on whom it wants, within
/// <see cref="StopFollow"/> and sight of the patient; else, unseen by any enemy in its sight, held near the patient
/// (behind him when he has been quiet 5 s and the bot stands before him), and seen, the nearest point on rings round the
/// patient no enemy it sees can see.</item>
/// <item>The pop (:631-701): the patient under half health and not already invulnerable, the bot under
/// <see cref="SelfSaveHealth"/> and hurt in the last second, or under <see cref="LastHealth"/>; and P7's push (the
/// review's fix 5): the patient firing with two or more enemies in sight within <see cref="PushReach"/> of him, for the stock
/// gun only in the team's push with his Über leading the enemy's (medic.md's pop, "Ours"; the Kritzkrieg pops on the fight alone); and the
/// trade: an enemy seen invulnerable within <see cref="TradeReach"/>. Never in setup, never for a flag carrier patient
/// unless to save the bot, after the bot's reaction time.</item>
/// </list>
/// Exact health is read only for the beam's patient (the HUD's heal-target panel) and the player under the crosshair
/// (the target ID, <see cref="TFTargetIdMeters"/>); a caller is a flag and a place (the coordinator's ruling,
/// 2026-11-20).
/// </summary>
public sealed partial class TFDecider
{
    private sealed partial class MedicPlay
    {
        /// <summary>Stock's follow ranges and heal range (tf_bot_medic_heal.cpp:21-24): close to 75 u, follow from 250 u, heal to 600 u.</summary>
        public const float StopFollow = 75f, StartFollow = 250f, MaxHealRange = 600f;

        /// <summary>A "Medic!" call is answered within this (stock's tf_bot_medic_max_call_response_range) and for this long.</summary>
        public const float CallReach = 1000f, CallKeepSeconds = 8f;

        /// <summary>The medigun's beam connects at 450 u and holds to 1.2 x that (TFMedigunWeapon's stick rule).</summary>
        public const float BeamReach = 450f, BeamHold = 540f;

        /// <summary>Stock's preference tolerances (SelectPreferred): same rank, switch only to one 300 u nearer; better rank, only within 750 u.</summary>
        public const float SameRankTolerance = 300f, BetterRankReach = 750f;

        /// <summary>A patient unhurt this long at full health and not burning is stable (stock's IsStable, :302-321).</summary>
        public const float StableSeconds = 3f;

        /// <summary>A patient who has not fired in this long is quiet: the bot goes behind him (:937-947).</summary>
        public const float QuietSeconds = 5f;

        /// <summary>The pop's health lines (stock's GetUberHealthThreshold 50, "about to die" 25) and the patient's share (0.5).</summary>
        public const int SelfSaveHealth = 50, LastHealth = 25;

        public const float PatientLowShare = 0.5f;

        /// <summary>P7's push trigger: two or more enemies in sight within this of a firing patient; the trade: an Über seen within this.</summary>
        public const float PushReach = 900f, TradeReach = 1500f;

        /// <summary>
        /// An enemy Über seen this lately leaves his Medic's bar under 90 %: 0.9 of a stock medigun's 40 s build at the base rate
        /// (<c>weapon_medigun_charge_rate</c>), so the stock gun's push pop has the lead medic.md asks for.
        /// </summary>
        public const float EnemyRebuildSeconds = 36f;

        /// <summary>
        /// The advance's push (the user's ruling, 2026-12-05): an enemy within 60° of the patient's heading (cos 0.5), with the team around
        /// him within this (stock's better-rank reach, the Medic's own idea of near).
        /// </summary>
        public const float AdvanceConeCos = 0.5f, TeamAroundUnits = 750f;

        /// <summary>The advance's enemy ahead: known (seen or heard) within this long, within this of the patient.</summary>
        public const float EnemyAheadSeconds = 5f, EnemyAheadUnits = 1500f;

        /// <summary>
        /// The team save (the user's ruling, 2026-12-05): teammates dead within <see cref="TeamSaveReach"/> (stock's call-response reach,
        /// tf_bot_medic_max_call_response_range 1,000) in the last <see cref="TeamSaveSeconds"/> (medic.md's "the last teammate in sight
        /// died within 3 s"); two dead, or one dead with callers making three lost, is the team being wiped.
        /// </summary>
        public const float TeamSaveReach = 1000f, TeamSaveSeconds = 3f;

        public const int TeamSaveDeaths = 2, TeamSaveLost = 3;

        /// <summary>The cover search's rings (stock's, :958-1047): from the stop range by 100 u to 600 u, 250 u when the patient runs or the charge is ready, 16 ways.</summary>
        public const float CoverStep = 100f, CoverFar = 600f, CoverNear = 250f;

        public const int CoverWays = 16;

        /// <summary>Teammates remembered this long after last seen are still candidates.</summary>
        public const float RememberSeconds = 4f;

        /// <summary>The patient out of sight is still gone after, to where he was last seen or heard, for this long, unless that place is reached first without seeing him (<see cref="LastPlaceReach"/>).</summary>
        public const float PatientMemorySeconds = 8f;

        /// <summary>A patient moving faster than this is walked after, behind him, not waited for (live, ctf_2fort 2026-11-21: a Medic that held within 250 u lost a walking Soldier round corners).</summary>
        public const float PatientMovingSpeed = 60f;

        /// <summary>The place branch's score with a patient: above the fight's 0.8, below delivering a flag; with none, going to find one (below a near fight).</summary>
        public const float PatientUtility = 0.85f, SeekUtility = 0.7f;


        /// <summary>A patient moved this far from where he stood is on the move for <see cref="RunningSeconds"/> (:526-532).</summary>
        public const float AnchorRadius = 200f, RunningSeconds = 3f;

        private const string MedigunClass = "tf_weapon_medigun";

        /// <summary>A teammate as the bot knows him this decide.</summary>
        private struct Mate
        {
            public ActorId Id;
            public AiVector At;
            public AiVector Velocity;
            public TFClass Class;
            public bool Sighted;
            public Tick SeenTick;
            public ActorConditions Conditions;
            public ActorActivity Activity;
            public AiAngles Facing;

            public readonly bool Known => Id.IsValid;
        }

        private readonly Mate[] _mates = new Mate[33];
        private int _mateCount;
        private Mate _patient, _heal;
        private Tick _refreshedAt = new(-1);
        private bool _active;
        private AiRandom? _medRng;

        // The HUD this decide.
        private float _charge, _minCharge = 1f;
        private bool _releasing, _ready, _setup;
        private int _beamSlot, _medigun = -1, _chargeType;
        private int _patientHealth = -1, _patientMost = -1;

        // What outlives a decide.
        private int _lastSelfHealth = -1, _lastPatientHealth = -1, _lastPatientSlot;
        private Tick _selfHurtAt = new(-100000), _patientHurtAt = new(-100000), _patientFiredAt = new(-100000);
        private Tick _retargetUntil, _coverAt, _popDueAt, _runningUntil, _callUntil;
        private bool _popDue, _readyWas;
        private ActorId _caller;
        private Tick _callTick;
        private ActorId _callSpeaker;
        private AiVector _anchor, _followGoal;
        private int _popRow = -2, _readyRow = -2, _bubbleRow = -2, _dropRow = -2;

        /// <summary>The flag goes to a teammate this near, in sight, who is no Medic; a hand-off waits out the drop's own 3 s (no re-take).</summary>
        public const float HandOffReach = 300f;

        /// <summary>
        /// One hand-off a carry: a Medic carrying again this soon after one keeps the flag (the Fable review, C2: dropped, taken back after
        /// the owner's 3 s and dropped again, it looped with the announcer's line each time).
        /// </summary>
        public const float HandOffAgainSeconds = 10f;

        /// <summary>The flag he dropped still lies dropped this long after: nobody took it, and he may fetch it again (C2).</summary>
        public const float UntakenSeconds = 4f, UntakenKeepSeconds = 30f;

        /// <summary>The class branch's score for going back to a handed-off flag nobody took: the fetch's own near score.</summary>
        public const float UntakenUtility = 0.9f;

        private Tick _handOffAt = new(-100000);
        private bool _handedTaken;
        private long _handOffs;

        /// <summary>
        /// Carrying the enemy's flag (picked up on the way: a Medic never fetches it while a teammate lives), the Medic drops it
        /// (<c>dropitem</c>) beside a teammate in sight within <see cref="HandOffReach"/> who is no Medic, for him to carry: a carrier takes no
        /// charge. Not with his own capture zone nearer than twice that teammate (he caps it himself), and once a carry
        /// (<see cref="HandOffAgainSeconds"/>). With none near he carries it home, as stock's bot does with any flag it holds
        /// (tf_bot_scenario_monitor.cpp).
        /// </summary>
        private bool HandOff()
        {
            NoteHandedFlag();
            if (_dropRow < 0 || D._enemyFlag is not { State: ObjectiveState.Carried } flag || flag.CarrierSlot != D._bot.Slot
                || Seconds(_handOffAt) < HandOffAgainSeconds)
                return false;
            float zone = D._ownZone is { } z ? D._self.Origin.DistanceTo(z.Position) : float.MaxValue;
            for (int i = 0; i < _mateCount; i++)
            {
                ref readonly Mate m = ref _mates[i];
                if (m.Sighted && m.Class != TFClass.Medic && DistanceTo(m) <= HandOffReach && zone >= 2f * DistanceTo(m))
                {
                    D._action = new ActionIntent(ActionKind.Ability, FireStyle.Tap, AbilityCall.Pack(_dropRow, 0), ++D._oneShot);
                    (_handOffAt, _handOffs, _handedTaken) = (D._now, _handOffs + 1, false);
                    return true;
                }
            }

            return false;
        }

        /// <summary>Whether another took the flag since his hand-off (its HUD shows it carried by someone else).</summary>
        private void NoteHandedFlag()
        {
            if (D._enemyFlag is { State: ObjectiveState.Carried } f && f.CarrierSlot != D._bot.Slot)
                _handedTaken = true;
        }

        /// <summary>The flag he handed off lies dropped and nobody took it in <see cref="UntakenSeconds"/>: his to fetch again (C2).</summary>
        private bool HandedFlagUntaken
            => _handOffs > 0 && !_handedTaken && D._enemyFlag is { State: ObjectiveState.Dropped } && Seconds(_handOffAt) >= UntakenSeconds
               && Seconds(_handOffAt) < UntakenKeepSeconds;

        // The counters.
        private long _pushHeld;
        private bool _chargedToPush;
        private readonly bool[] _mateDead = new bool[65];
        private readonly Tick[] _mateDeathTicks = new Tick[4];
        private int _mateDeathNext;

        private long _peakCharge, _beamOnDecides, _popSends, _beamDrops, _beamOneShots, _glowDecides, _bubbles, _beamPlain, _beamLostPlain;
        private int _beamSlotLast;
        private bool _beamedLast;

        private long _ubers, _dropped, _beamDecides, _aliveDecides, _patientChanges, _callsAnswered, _readySaid, _nearDecides;

        /// <summary>Reads this decide's HUD and picks the patient, once a decide; false when the bot carries no medigun its kit shows (the general play then).</summary>
        private bool Refresh()
        {
            if (_refreshedAt == D._now)
                return _active;
            _refreshedAt = D._now;
            _medRng ??= new AiRandom(D._seed ^ 0x4D45_4443UL);
            _active = false;
            if (D.Kit is not { } hud || !hud.TryWielded(TFLoadoutSlot.Secondary, out TFKitItem gun) || gun.ItemClass != MedigunClass)
                return false;
            _active = true;
            _aliveDecides++;
            if (!_spawnSet || InOwnRespawnRoom())
                (_spawnedAt, _spawnSet) = (D._self.Origin, true);
            _medigun = gun.WeaponKind;
            _chargeType = (int)gun.Attribute("set_charge_type", 0f);
            _minCharge = _chargeType == 3 ? 0.25f : 1f;
            ReadKit(hud);
            _charge = hud.Meter(TFMedigunMeters.Charge, 0f);
            _peakCharge = Math.Max(_peakCharge, (long)(_charge * 100f));
            bool releasing = hud.Meter(TFMedigunMeters.Releasing, 0f) > 0.5f;
            // An Über is counted when the HUD shows the charge going, not when the pop is sent (a refused release is no Über).
            _ubers += releasing && !_releasing ? 1 : 0;
            _releasing = releasing;
            _beamSlot = (int)hud.Meter(TFMedigunMeters.Patient, 0f);
            _beamOnDecides += _beamSlot != 0 ? 1 : 0;
            // A one-shot sent while the beam was held (the pop, a voice line, a resist press): the applier keeps the trigger down through it
            // (round 2's S9). Measured off the HUD: a drop is a beam that was on someone when the one-shot went and is on nobody, or on
            // another, at the next decide, him still in sight within the beam's hold (not dead, not run off: below, once the mates are
            // gathered). The Fable review's C5 was 3 to 6 commands of no beam after every one-shot.
            int shotKind = SentKind();
            bool beamedLast = _beamedLast, oneShot = _beamedLast && shotKind >= 0;
            _beamOneShots += oneShot ? 1 : 0;
            _kindShots[Math.Max(0, shotKind)] += oneShot ? 1 : 0;
            int beamedBefore = _beamSlotLast;
            (_beamedLast, _oneShotSent, _beamSlotLast) = (false, false, _beamSlot);
            // The Vaccinator's resist its HUD shows (-1 for another medigun), and a bubble seen as the bar falling by a chunk.
            float resistShown = hud.Meter(TFTargetIdMeters.Resist, -1f);
            _resist = resistShown < 0f ? -1 : (int)resistShown;
            _bubbles += _chargeType == ResistCharge && _chargeWas - _charge >= 0.2f ? 1 : 0;
            _chargeWas = _charge;
            ReadBattle(hud);
            _setup = false;
            if (D._view.Objectives is { } objectives)
            {
                foreach (Objective o in objectives.All)
                    _setup |= o.Setup;
            }

            _ready = _charge >= _minCharge - 0.001f && !_setup;
            if (_lastSelfHealth >= 0 && D._self.Health < _lastSelfHealth)
                _selfHurtAt = D._now;
            _lastSelfHealth = D._self.Health;

            GatherMates();
            _glowDecides += _glowing > 0 ? 1 : 0;
            // The control: the same loss after a beamed decide that sent no one-shot (the beam lost for any other reason: knockback, the
            // eye off him), so a drop rate after one-shots is read against the rate without.
            bool lost = beamedBefore != 0 && _beamSlot != beamedBefore && TryMateAt(beamedBefore, out Mate was) && was.Sighted && DistanceTo(was) <= BeamHold;
            _beamDrops += oneShot && lost ? 1 : 0;
            _kindDrops[Math.Max(0, shotKind)] += oneShot && lost ? 1 : 0;
            _beamPlain += beamedLast && !oneShot && beamedBefore != 0 ? 1 : 0;
            _beamLostPlain += beamedLast && !oneShot && lost ? 1 : 0;
            CountResist();
            PocketRespawned();
            ChoosePatient(hud);
            if (!_patient.Known)
                (_unpatientDecides, _unpatient) = (_unpatientDecides + 1, true);
            else if (_unpatient)
                (_patientFinds, _unpatient) = (_patientFinds + 1, false);
            CountPocket();
            ReadPatient(hud);
            ChooseHealTarget(hud);
            return true;
        }

        private float Seconds(Tick since) => (D._now - since) * D._tick;

        /// <summary>The teammates the bot sees, and those it saw within <see cref="RememberSeconds"/>, as its client draws them.</summary>
        private void GatherMates()
        {
            (_mateCount, _glowing) = (0, 0);
            foreach (ref readonly ActorFacts f in D._view.Sighted)
            {
                if (_mateCount < _mates.Length && f.Id != D._bot && TeamRule.IsGameTeam(f.Team) && TeamRule.Friends(D._self.Team, f.Team))
                {
                    _mates[_mateCount++] = new Mate
                    {
                        Id = f.Id, At = f.Origin, Velocity = f.Velocity, Class = (TFClass)f.Class, Sighted = true, Conditions = f.Conditions, Activity = f.Activity, Facing = f.Facing,
                    };
                }
            }

            Blackboard board = D._memory.Board;
            for (int s = 0; s < board.Slots && _mateCount < _mates.Length; s++)
            {
                KnownActor a = board.Actor(s);
                if (!a.Known || D._view.TryActor(a.Id, out _) || a.Id == D._bot || !D._memory.IsFriend(a))
                    continue;
                // Outlined by the bot's own respawn glow (round 2's S11): where he is now, through walls, seen or not before; a place, no
                // number. A Medic just spawned goes to his team this way instead of asking the team's way. Tested before the memory's
                // death: the kill feed's mark clears only on sight, and an outline is proof of life (the Fable review, C4).
                if (D.GlowPlace(a.Id.Slot) is { } glow)
                {
                    _mates[_mateCount++] = new Mate { Id = a.Id, At = glow, Class = (TFClass)a.ClassBelieved, SeenTick = D._now };
                    _glowing++;
                    continue;
                }

                bool followed = (_patient.Known && a.Id == _patient.Id) || a.Id == _pocket;
                float keep = followed ? PatientMemorySeconds : RememberSeconds;
                if (a.Dead || !a.EverSeen || Seconds(a.LastSeenTick) > keep)
                    continue;
                // Out of sight: where he was last seen or heard (a teammate has no predictor, so BelievedAt answers that place, a fixed
                // point). Reached without seeing him, the place is spent: he is no candidate until he is seen again (the Fable review, C1).
                AiVector place = followed ? WentOn(a) : a.BelievedAt(D._graph);
                if (Spent(a.Id, a.LastPerceivedTick) || D._self.Origin.DistanceTo(place) < LastPlaceReach)
                {
                    Spend(a.Id, a.LastPerceivedTick);
                    continue;
                }

                _mates[_mateCount++] = new Mate { Id = a.Id, At = place, Velocity = a.LastSeenVel, Class = (TFClass)a.ClassBelieved, SeenTick = a.LastPerceivedTick };
            }
        }

        /// <summary>The kinds of one-shot the drop measure tells apart: an ability's buttons (the pop, the bubble), an ability's command (a voice line), a reload press (the resist).</summary>
        public const int ShotButtons = 0, ShotCommand = 1, ShotReload = 2;

        private int[] _usesWas = [];
        private readonly long[] _kindShots = new long[3], _kindDrops = new long[3];

        /// <summary>The kind of one-shot the last decide sent (by the ability uses that grew since, or the Medic's own reload press), or -1.</summary>
        private int SentKind()
        {
            ReadOnlySpan<int> uses = D.AbilityUses;
            int kind = _oneShotSent ? ShotReload : -1;
            if (_usesWas.Length == uses.Length)
            {
                for (int r = 0; r < uses.Length; r++)
                {
                    if (uses[r] > _usesWas[r] && D._map.Abilities.TryGet(r, out AbilityRow row))
                        kind = row.Run == AbilityRun.Buttons ? ShotButtons : ShotCommand;
                }
            }
            else
            {
                _usesWas = new int[uses.Length];
            }

            uses.CopyTo(_usesWas);
            return kind;
        }

        private int _glowing;
        private bool _oneShotSent;
        private float _chargeWas;

        /// <summary>A patient last seen walking is guessed this long along the way he went, at most.</summary>
        public const float WentOnSeconds = 2f;

        /// <summary>
        /// Where the patient out of sight is looked for: where he was last seen, or, if he was walking, that place carried on along his
        /// last seen velocity for the time since (at most <see cref="WentOnSeconds"/>) when the floor is there (a player expects him to have
        /// kept going round the corner). A teammate has no predictor in the memory: this guess is the Medic's own. Live, at be160b7909 the
        /// Medic spent 22 % (cp_granary) and 31 % (ctf_2fort) of his life finding a teammate, in episodes of 2-3 s, with the nearest
        /// teammate a median 775-872 u off and 35 % of the time within 600 u.
        /// </summary>
        private AiVector WentOn(KnownActor a)
        {
            AiVector last = a.BelievedAt(D._graph);
            var flat = new AiVector(a.LastSeenVel.X, a.LastSeenVel.Y, 0f);
            if (!a.EverSeen || flat.Length <= PatientMovingSpeed || D._graph is not { } graph)
                return last;
            AiVector ahead = last + flat * MathF.Min(Seconds(a.LastSeenTick), WentOnSeconds);
            return graph.FindCell(ahead + new AiVector(0f, 0f, 32f)).IsValid ? ahead : last;
        }

        /// <summary>Whether a teammate lives that the Medic knows of (the scoreboard's rows, the memory of each).</summary>
        private bool MateAlive()
        {
            Blackboard board = D._memory.Board;
            for (int s = 0; s < board.Slots; s++)
            {
                KnownActor a = board.Actor(s);
                if (a.Known && !a.Dead && a.Id != D._bot && D._memory.IsFriend(a))
                    return true;
            }

            return false;
        }

        /// <summary>A teammate's last place within this of the Medic, him not in sight, is spent: going there found nobody.</summary>
        public const float LastPlaceReach = 150f;

        private readonly Tick[] _spentAt = new Tick[33];

        /// <summary>Whether teammate <paramref name="id"/>'s place of <paramref name="seen"/> was reached already without finding him.</summary>
        private bool Spent(ActorId id, Tick seen) => (uint)id.Slot < (uint)_spentAt.Length && _spentAt[id.Slot] == seen && seen.Value > 0;

        private void Spend(ActorId id, Tick seen)
        {
            if ((uint)id.Slot < (uint)_spentAt.Length)
                _spentAt[id.Slot] = seen;
        }

        private bool TryMate(ActorId id, out Mate mate)
        {
            for (int i = 0; i < _mateCount; i++)
            {
                if (_mates[i].Id == id)
                {
                    mate = _mates[i];
                    return true;
                }
            }

            mate = default;
            return false;
        }

        private bool TryMateAt(int slot, out Mate mate)
        {
            for (int i = 0; i < _mateCount; i++)
            {
                if (_mates[i].Id.Slot == slot)
                {
                    mate = _mates[i];
                    return true;
                }
            }

            mate = default;
            return false;
        }

        private float DistanceTo(in Mate m) => D._self.Origin.DistanceTo(m.At);

        /// <summary>Whether <paramref name="m"/> carries the enemy's flag (the HUD's objectives name the carrier).</summary>
        private bool Carries(in Mate m) => D._enemyFlag is { State: ObjectiveState.Carried } flag && flag.CarrierSlot == m.Id.Slot && m.Id.Slot != 0;

        /// <summary>Stock's class rank for a primary patient (SelectPreferred): Heavy, Soldier, Pyro 0, Demoman 3; any other none (999).</summary>
        public static int Rank(TFClass c) => c switch
        {
            TFClass.HeavyWeapons or TFClass.Soldier or TFClass.Pyro => 0,
            TFClass.Demoman => 3,
            _ => 999,
        };

        /// <summary>Whether <paramref name="c"/> may be the primary patient (stock's Inspect, :224-233): never a Medic, Sniper, Engineer or Spy, unless carrying the flag.</summary>
        public static bool MayBePrimary(TFClass c) => c is not (TFClass.Medic or TFClass.Sniper or TFClass.Engineer or TFClass.Spy);

        /// <summary>Whether a charge on <paramref name="c"/> does its job (the wiki's rule; stock's IsGoodUberTarget returns false for all, the review's fix 6).</summary>
        public static bool GoodUberTarget(TFClass c) => c is not (TFClass.Medic or TFClass.Sniper or TFClass.Engineer or TFClass.Scout or TFClass.Spy);

        /// <summary>Stock's SelectPreferred: the contender over the current one when another player's beam is on the current one, never one such a beam is on, else when nearer by <see cref="SameRankTolerance"/> at the same rank, or within <see cref="BetterRankReach"/> at a better one.</summary>
        private bool Prefer(in Mate current, in Mate contender)
        {
            // Stock's another-Medic rule (:110-127): a current patient another player's beam is on gives way to the contender; a
            // contender another player's beam is on is passed over. The beams are drawn for every client (ActorConditions.HealedByAnother).
            if ((current.Conditions & ActorConditions.HealedByAnother) != 0)
                return true;
            if ((contender.Conditions & ActorConditions.HealedByAnother) != 0)
                return false;
            // A teammate in sight always beats one only remembered (the Fable review, C1): a stale place must not hold the beam off a
            // Soldier in plain sight.
            if (current.Sighted != contender.Sighted)
                return contender.Sighted;
            int was = RankFor(current.Class), now = RankFor(contender.Class);
            if (was == now)
                return DistanceTo(current) - DistanceTo(contender) > SameRankTolerance;
            return was > now && DistanceTo(contender) < BetterRankReach;
        }

        /// <summary>The patient: kept while the charge runs or is ready on a good target; a caller; the flag carrier; else the best by class.</summary>
        private void ChoosePatient(TFHud hud)
        {
            Mate current = default;
            bool held = _patient.Known && TryMate(_patient.Id, out current);
            if (!held && _beamSlot > 0 && TryMateAt(_beamSlot, out Mate beamed))
                (current, held) = (beamed, true);
            if (held && (_releasing || (_ready && GoodTarget(current.Class) && !Carries(current))))
            {
                Take(current);
                return;
            }

            if (Called(out Mate caller))
            {
                Take(caller);
                return;
            }

            // The flag carrier first, but not with the charge ready: he gets nothing from it, so the Über goes on his escort (medic.md §1.2,
            // the Fable review's C7).
            for (int i = 0; i < _mateCount && !_ready; i++)
            {
                if (Carries(_mates[i]))
                {
                    Take(_mates[i]);
                    return;
                }
            }

            // The pocket (TFMedicPocket.cs): kept over the same rank while he lives; with none in the mates, stock's pick.
            bool fromPocket = PocketPick(out Mate chosen);
            if (!fromPocket)
            {
                chosen = held && MayBePrimary(current.Class) ? current : default;
                for (int i = 0; i < _mateCount; i++)
                {
                    ref readonly Mate m = ref _mates[i];
                    if (!MayBePrimary(m.Class))
                        continue;
                    if (!chosen.Known || Prefer(chosen, m))
                        chosen = m;
                }
            }

            NotePocket(chosen, fromPocket);

            // None of the preferred classes known: the nearest teammate in sight who is no Medic, rather than nobody (stock retreats to spawn).
            if (!chosen.Known)
            {
                float best = float.MaxValue;
                for (int i = 0; i < _mateCount; i++)
                {
                    ref readonly Mate m = ref _mates[i];
                    if (m.Sighted && m.Class != TFClass.Medic && DistanceTo(m) < best)
                        (best, chosen) = (DistanceTo(m), m);
                }
            }

            Take(chosen);
        }

        private void Take(in Mate m)
        {
            if (m.Known && (!_patient.Known || _patient.Id != m.Id))
            {
                _patientChanges++;
                // A new patient's anchor is where he stands: he is not "on the move" for having been taken; his follow place is worked
                // out now, not at the old patient's timer (a Medic back from a respawn kept the place by his pocket of a life ago).
                (_anchor, _coverAt) = (m.At, D._now);
            }

            _patient = m;
        }

        private AiVector _seekAt;

        /// <summary>Where this life began, or where he last stood in his own respawn room (stock's retreat goes back there); the decides with no patient, and the patients found after them.</summary>
        private AiVector _spawnedAt;

        private bool _spawnSet, _unpatient;

        /// <summary>Whether he stands in a respawn room of his own team (a round's restart respawns him there without a death).</summary>
        private bool InOwnRespawnRoom()
        {
            foreach (TeamZone z in D._map.TeamZones)
            {
                if (z.Kind == ZoneKind.RespawnRoom && z.Team == D._self.Team && z.Contains(D._self.Origin))
                    return true;
            }

            return false;
        }
        private long _unpatientDecides, _patientFinds;

        /// <summary>
        /// Where to find a patient with none known (stock retreats to spawn for one; ours goes to the team), held for
        /// <see cref="SeekCommitSeconds"/> once chosen or until reached (the Fable review, C2: re-asked each decide, the 250 u test on a
        /// sighting flipped the root against the objective branch 30-55 times a cp_granary run). In order: the nearest teammate its HUD
        /// shows calling (a place through walls); the teammate it
        /// perceived last within <see cref="SeekSeenSeconds"/>, where it did, unless that place is spent; then the team's way: the
        /// teammate carrying the enemy's flag, the points' goal, the enemy's flag.
        /// </summary>
        private bool Seek(out AiVector at)
        {
            // Stock's retreat (ai_tf_medic_seek 0; CTFBotMedicRetreat, tf_bot_medic_retreat.cpp:20-105): back to where this life began,
            // until a teammate is known.
            if (!D.MedicSeeksTeam)
            {
                at = _spawnedAt;
                return _spawnSet && D._self.Origin.DistanceTo(_spawnedAt) > ArriveUnits;
            }

            if (_seekHeld && D._now < _seekUntil && D._self.Origin.DistanceTo(_seekGoal) > ArriveUnits)
            {
                at = _seekGoal;
                return true;
            }

            if (_seekHeld && _seekFrom.IsValid)
                Spend(_seekFrom, _seekFromTick);
            _seekHeld = false;
            // A teammate to go to; with none, look round first (LookingForTeam), and only then the team's way.
            if (!SeekPlace(out at, out _seekFrom, out _seekFromTick, teamWay: false)
                && (LookingForTeam || !SeekPlace(out at, out _seekFrom, out _seekFromTick, teamWay: true)))
                return false;
            (_seekHeld, _seekGoal, _seekUntil) = (true, at, D._now + (int)(SeekCommitSeconds / D._tick));
            _seekPicks++;
            return true;
        }

        /// <summary>How long a seek goal is held once chosen (reached first, it is let go).</summary>
        public const float SeekCommitSeconds = 4f;

        /// <summary>A teammate perceived this long ago is still sought where he was.</summary>
        public const float SeekSeenSeconds = 15f;

        private bool _seekHeld;
        private AiVector _seekGoal;
        private Tick _seekUntil, _seekFromTick;
        private ActorId _seekFrom;
        private long _seekPicks;

        private bool SeekPlace(out AiVector at, out ActorId from, out Tick fromTick, bool teamWay)
        {
            (at, from, fromTick) = (default, default, default);
            if (teamWay)
                return TeamWay(out at);
            float best = float.MaxValue;
            if (D.Kit is { } hud)
            {
                foreach (TFMateHealth m in hud.Mates)
                {
                    float d = D._self.Origin.DistanceTo(m.At);
                    if ((m.Why & TFMateSeen.Calling) != 0 && d < best && d > LastPlaceReach)
                        (at, best) = (m.At, d);
                }
            }

            if (best < float.MaxValue)
                return true;

            Blackboard board = D._memory.Board;
            Tick latest = new(-1);
            for (int s = 0; s < board.Slots; s++)
            {
                KnownActor a = board.Actor(s);
                if (!a.Known || a.Dead || !(a.EverSeen || a.EverHeard) || a.Id == D._bot || !D._memory.IsFriend(a) || a.LastPerceivedTick <= latest
                    || Seconds(a.LastPerceivedTick) > SeekSeenSeconds || Spent(a.Id, a.LastPerceivedTick))
                    continue;
                AiVector place = a.BelievedAt(D._graph);
                if (D._self.Origin.DistanceTo(place) > LastPlaceReach)
                    (latest, at, from, fromTick) = (a.LastPerceivedTick, place, a.Id, a.LastPerceivedTick);
            }

            return latest.Value >= 0;
        }

        /// <summary>The team's way when no teammate is known: its flag carrier, the points' goal, the enemy's flag.</summary>
        private bool TeamWay(out AiVector at)
        {
            at = default;
            // The team's way: its flag carrier, the points' goal (5CP, A/D), the enemy's flag (CTF, where the attack goes).
            if (D._enemyFlag is { State: ObjectiveState.Carried } carried && carried.CarrierSlot != D._bot.Slot && Far(carried.Position))
                at = carried.Position;
            else if (D._pointsGoal is { } goal && Far(goal.Position))
                at = goal.Position;
            else if (D._enemyFlag is { } flag && flag.State != ObjectiveState.Carried && Far(flag.Position))
                at = flag.Position;
            else
                return false;
            return true;
        }

        private bool Far(AiVector at) => D._self.Origin.DistanceTo(at) > ArriveUnits;

        /// <summary>The place branch's score: with a patient his place; with none, finding one.</summary>
        private float PlaceScore()
        {
            // The flag he dropped for a teammate and nobody took is his again, whatever his role's fetch (the Fable review, C2: a defender
            // weighs the fetch 0.15, and it lay there till its timer).
            if (HandedFlagUntaken)
                return UntakenUtility;
            if (_patient.Known)
            {
                _lookingSince = default;
                return PatientUtility;
            }

            return Seek(out _seekAt) || LookingForTeam ? SeekUtility : 0f;
        }

        /// <summary>
        /// With nothing known of any teammate, the Medic stands and looks round for <see cref="LookForTeamSeconds"/> (a player at his
        /// spawn turns to find his team; live, ctf_2fort 2026-11-21: a Medic that ran ahead of its slower Soldiers never saw one and
        /// healed nobody in 300 s). Past that, the general play.
        /// </summary>
        private bool LookingForTeam
        {
            get
            {
                if (_lookingSince == default)
                    (_lookingSince, _lookingYaw) = (D._now, D._self.Eye.Yaw);
                return Seconds(_lookingSince) < LookForTeamSeconds;
            }
        }

        /// <summary>How long a Medic with no teammate known looks round for one, and how long each look lasts.</summary>
        public const float LookForTeamSeconds = 6f, LookTurnSeconds = 0.75f;

        private Tick _lookingSince;

        /// <summary>Goes to the patient, or with none to where one may be found, or stands and looks round for one.</summary>
        private bool GoHealPlace()
        {
            if (HandedFlagUntaken && D._enemyFlag is { } lying)
            {
                D.GoTo(lying.Position, MoveSpeed.Run);
                D._verdict = TFMedicClass.UntakenVerdict;
                return true;
            }

            if (_patient.Known)
                return FollowPatient();
            if (Seek(out _seekAt))
            {
                D.GoTo(_seekAt, MoveSpeed.Run);
                D._verdict = "to the team";
                return true;
            }

            if (!LookingForTeam)
                return false;
            D._move = MoveIntent.Hold;
            int turn = (int)(Seconds(_lookingSince) / LookTurnSeconds);
            float yaw = (_lookingYaw + 90f * (turn + 1)) * (MathF.PI / 180f);
            var at = D._self.Origin + new AiVector(MathF.Cos(yaw) * 400f, MathF.Sin(yaw) * 400f, 64f);
            D._look = new LookIntent(LookKind.Glance, at, ActorId.None, AimPoint.Body, 0f, 0);
            D._verdict = "looking for the team";
            return true;
        }

        private float _lookingYaw;

        /// <summary>
        /// A teammate's "Medic!" (any teammate's, a bot's too: the review's fix 4) heard within <see cref="CallReach"/>: he is the
        /// patient for <see cref="CallKeepSeconds"/> or until the heal-target panel shows him whole, wherever he was heard.
        /// </summary>
        private bool Called(out Mate caller)
        {
            caller = default;
            BotMemory.HeardCallout call = D._memory.LastHelpCall;
            if (call.Kind == CalloutKind.Help && call.Count == 1 && call.Speaker != D._bot && call.Speaker.IsValid && Seconds(call.Tick) < 1f
                && D._self.Origin.DistanceTo(call.Place) <= CallReach && (call.Tick != _callTick || call.Speaker != _callSpeaker))
            {
                // Keyed on the call (its tick and its caller), not on the caller alone: a call answered (its caller healed whole) is not
                // taken again in its second, and another teammate's call on the same tick is still his own.
                (_caller, _callUntil, _callTick, _callSpeaker) = (call.Speaker, D._now + (int)(CallKeepSeconds / D._tick), call.Tick, call.Speaker);
                _callsAnswered++;
            }

            if (!_caller.IsValid || D._now >= _callUntil)
            {
                _caller = default;
                return false;
            }

            if (_patient.Known && _patient.Id == _caller && _patientMost > 0 && _patientHealth >= _patientMost)
            {
                // Healed: the call is answered.
                _caller = default;
                return false;
            }

            if (TryMate(_caller, out caller))
                return true;
            // Not seen: where he was heard.
            if (D._memory.Board.Of(_caller, make: false) is { Dead: true })
            {
                _caller = default;
                return false;
            }

            caller = new Mate { Id = _caller, At = call.Speaker == _caller ? call.Place : _patient.At, Class = TFClass.Undefined };
            return true;
        }

        /// <summary>The patient's health off the heal-target panel when the beam is on him; whether he was just hurt; whether he fired; whether he runs.</summary>
        private void ReadPatient(TFHud hud)
        {
            (_patientHealth, _patientMost) = (-1, -1);
            if (!_patient.Known)
                return;
            bool shown = hud.TryMate(_patient.Id.Slot, out TFMateHealth m);
            if (shown && (m.Why & TFMateSeen.HealTarget) != 0 && m.MaxHealth > 0)
            {
                (_patientHealth, _patientMost) = (m.Health, m.MaxHealth);
                (_panelSlot, _panelHealth, _panelMost, _panelAt) = (_patient.Id.Slot, m.Health, m.MaxHealth, D._now);
            }
            else if (TargetIdOf(hud, _patient.Id.Slot, out int health, out int most))
            {
                (_patientHealth, _patientMost) = (health, most);
            }
            else if (_panelSlot == _patient.Id.Slot && Seconds(_panelAt) < PanelKeepSeconds && (_patient.Conditions & ActorConditions.Burning) == 0
                     && !(shown && (m.Why & TFMateSeen.Calling) != 0))
            {
                // The beam is away on a momentary target: the panel's last reading stands until a sign a player has says otherwise (he
                // burns, the HUD flags him calling) or it is old (the Fable review, C4: stock's IsStable reads the patient wherever the beam is).
                (_patientHealth, _patientMost) = (_panelHealth, _panelMost);
            }
            if (_patientHealth >= 0 && _lastPatientSlot == _patient.Id.Slot && _lastPatientHealth >= 0 && _patientHealth < _lastPatientHealth && !OverhealDrain())
                _patientHurtAt = D._now;
            (_lastPatientSlot, _lastPatientHealth, _lastPatientAt) = (_patient.Id.Slot, _patientHealth, D._now);
            if ((_patient.Activity & ActorActivity.Firing) != 0)
                _patientFiredAt = D._now;
            if (_patient.At.DistanceTo(_anchor) > AnchorRadius)
                (_anchor, _runningUntil) = (_patient.At, D._now + (int)(RunningSeconds / D._tick));
        }

        /// <summary>
        /// Whether the patient's fall since the last reading is his overheal draining (stock's injury is a hit, GetTimeSinceLastInjury; the
        /// drain is no hurt): over his most before and after, by no more than twice the drain allows in the time between
        /// (tf_player_shared.cpp:2706-2712: the buffed half of his most over <see cref="OverhealDrainSeconds"/>), and a point.
        /// </summary>
        private bool OverhealDrain()
        {
            if (_patientMost <= 0 || _lastPatientHealth <= _patientMost || _patientHealth < _patientMost)
                return false;
            float most = OverhealShare * _patientMost / OverhealDrainSeconds * Seconds(_lastPatientAt) * 2f + 1f;
            return _lastPatientHealth - _patientHealth <= most;
        }

        /// <summary>Stock's overheal: the buffed share over the most (1.5 x, tf_player_shared.cpp's GetMaxBuffedHealth) and its drain time (<c>tf_boost_drain_time</c> 15).</summary>
        public const float OverhealShare = 0.5f, OverhealDrainSeconds = 15f;

        private Tick _lastPatientAt;

        /// <summary>The crosshair's target ID (<see cref="TFTargetIdMeters"/>) when it shows player <paramref name="slot"/>: his health and most.</summary>
        private static bool TargetIdOf(TFHud hud, int slot, out int health, out int most)
        {
            (health, most) = (-1, -1);
            if ((int)hud.Meter(TFTargetIdMeters.Slot, 0f) != slot || slot == 0)
                return false;
            (health, most) = ((int)hud.Meter(TFTargetIdMeters.Health, -1f), (int)hud.Meter(TFTargetIdMeters.Most, -1f));
            return most > 0;
        }

        /// <summary>The patient is stable (stock's IsStable): the panel shows him whole, unhurt for <see cref="StableSeconds"/>, not burning.</summary>
        private bool PatientStable
            => _patient.Known && _patientMost > 0 && _patientHealth >= _patientMost && Seconds(_patientHurtAt) >= StableSeconds
               && (_patient.Conditions & ActorConditions.Burning) == 0;

        /// <summary>
        /// The momentary heal target (stock's :589-604 over CFindMostInjuredNeighbor with a player's reads): with the patient stable and
        /// no charge running, a teammate in sight within 0.9 of the beam's reach who burns, else, out of a fight, one the HUD shows calling
        /// or the target ID shows under his most; the nearest.
        /// </summary>
        private void ChooseHealTarget(TFHud hud)
        {
            _heal = _patient;
            if (!_patient.Known || _releasing || !PatientStable)
            {
                _momentary = default;
                return;
            }

            // The momentary target keeps the beam until the panel shows him whole and he burns no more (the Fable review, C4).
            float keepReach = 0.9f * BeamReach;
            if (_momentary.IsValid && _momentary != _patient.Id && TryMate(_momentary, out Mate kept) && kept.Sighted && DistanceTo(kept) <= keepReach
                && !Whole(hud, kept))
            {
                _heal = kept;
                return;
            }

            _momentary = default;
            bool fighting = Seconds(_patientFiredAt) < 1f;
            float reach = 0.9f * BeamReach, best = float.MaxValue;
            bool bestBurns = false;
            for (int i = 0; i < _mateCount; i++)
            {
                ref readonly Mate m = ref _mates[i];
                if (!m.Sighted || m.Id == _patient.Id || DistanceTo(m) > reach)
                    continue;
                bool burns = (m.Conditions & ActorConditions.Burning) != 0;
                bool hurt = (hud.TryMate(m.Id.Slot, out TFMateHealth shown) && (shown.Why & TFMateSeen.Calling) != 0)
                            || (TargetIdOf(hud, m.Id.Slot, out int health, out int most) && health < most);
                if (!burns && (fighting || !hurt))
                    continue;
                if ((burns && !bestBurns) || (burns == bestBurns && DistanceTo(m) < best))
                    (_heal, best, bestBurns) = (m, DistanceTo(m), burns);
            }

            if (_heal.Id != _patient.Id)
                _momentary = _heal.Id;
        }

        /// <summary>Whether the heal-target panel shows <paramref name="m"/> at his most, and he does not burn.</summary>
        private static bool Whole(TFHud hud, in Mate m)
            => (m.Conditions & ActorConditions.Burning) == 0 && hud.TryMate(m.Id.Slot, out TFMateHealth shown) && (shown.Why & TFMateSeen.HealTarget) != 0
               && shown.MaxHealth > 0 && shown.Health >= shown.MaxHealth;

        /// <summary>The patient's last panel reading stands this long while the beam is away.</summary>
        public const float PanelKeepSeconds = 5f;

        private ActorId _momentary;
        private int _panelSlot, _panelHealth, _panelMost;
        private Tick _panelAt;

        private bool HoldingMedigun => _medigun >= 0 && D._self.ActiveWeapon == _medigun;

        /// <summary>Whether the beam is on whom the bot wants, or on nobody yet (stock: only then is the trigger held, :609-614).</summary>
        private bool BeamOnWanted => _beamSlot == 0 || (_heal.Known && _beamSlot == _heal.Id.Slot);

        private AiVector BodyOf(in Mate m) => m.At + new AiVector(0f, 0f, TFKnowledge.AimHeight(AimPoint.Body, m.Class).Standing);

        /// <summary>The beam on the heal target; with the primary or melee out and an enemy in sight, the general fire.</summary>
        private void MedicEngage()
        {
            // Another weapon wanted than the one in hand (the medigun back for a patient in reach, the primary for a nearer enemy): no shot
            // and no beam this decide, so the hands may switch (the Fable review, C3: the general fire held the action and the hands never
            // asked, the syringe sprayed its clip dry first).
            if (WantWeapon() != D._self.ActiveWeapon)
                return;
            if (!HoldingMedigun)
            {
                if (!BoltAtMate())
                {
                    D.GeneralEngage();
                    CountSwing();
                    _battleDecides += _battle && D._action.Kind == ActionKind.Fire ? 1 : 0;
                }

                return;
            }

            // The Ubersaw at an enemy in reach: the beam is let go so the hands may take it out.
            if (SawWanted)
                return;
            if (!_heal.Known || !_heal.Sighted || DistanceTo(_heal) > BeamHold)
            {
                if (_heal.Known && _heal.Sighted)
                    D._look = new LookIntent(LookKind.Actor, BodyOf(_heal), _heal.Id, AimPoint.Body, 0f, 0);
                return;
            }

            if (!BeamOnWanted && D._now >= _retargetUntil)
            {
                // Let go for one decide so the medigun picks again, then hold again for 1 to 2 s (stock's change-patient timer).
                _retargetUntil = D._now + (int)((1f + _medRng!.NextFloat()) / D._tick);
                D._look = new LookIntent(LookKind.Actor, BodyOf(_heal), _heal.Id, AimPoint.Body, 0f, 0);
                return;
            }

            FireAtFriend(_heal.Id, BodyOf(_heal));
            _beamDecides++;
            _beamedLast = true;
        }

        /// <summary>The medigun out, unless the bot must fight (stock's :735-756): no charge ready, not invulnerable, the beam on nobody, and an enemy in sight nearer than the patient, or the patient beyond 1.1 x 600 u or out of sight.</summary>
        private void MedicHands()
        {
            if (D._action.Kind != ActionKind.None || D.Busy || D._now < D._handsAt)
                return;
            int want = WantWeapon();
            if (D._self.ActiveWeapon != want)
                D.Select(want);
        }

        /// <summary>The weapon the Medic wants in hand now (<see cref="MedicHands"/>'s rule and the kit's).</summary>
        private int WantWeapon()
        {
            bool invulnerable = (D._self.Conditions & ActorConditions.Invulnerable) != 0;
            bool healing = _beamSlot != 0;
            bool threatened = D._targetSighted && (!_heal.Known || D._targetDist < DistanceTo(_heal));
            bool far = !_heal.Known || DistanceTo(_heal) > 1.1f * MaxHealRange;
            bool obscured = !_heal.Known || !_heal.Sighted;
            int primary = D.PrimaryKind;
            bool fight = (D._targetSighted && primary >= 0 && !_ready && !invulnerable && !healing && (threatened || far || obscured)) || BattleFight(primary);
            int want = fight ? primary : _medigun;
            if (KitWeapon() is >= 0 and var kit)
                want = kit;
            return want;
        }

        /// <summary>
        /// The root's branches as a Medic weighs them: with a patient, his place first; the fight and the points much less; going to heal
        /// less while beaming. The flag's errands (fetching the enemy's, guarding or chasing after his own) are no Medic's while any
        /// teammate lives or is known: he finds one instead (the coordinator, 2026-11-24; live, ctf_2fort at be160b7909: 13 % of the Medic's
        /// life guarding or chasing a carrier between patients, and one 18 s carry).
        /// </summary>
        private float MedicWeigh(string branch)
        {
            if (branch is Fetch or Guard or ChaseCarrier && MateAlive())
                return 0f;
            // Alone: a Medic still never goes for the flag first (it takes no charge while carrying, and stock's never does).
            if (!_patient.Known)
                return branch == Fetch ? 0.2f : 1f;
            return branch switch
            {
                Fetch => 0.2f,
                Fight when _battle => 1f,
                Fight or Defend or Search or Course or PointsBranch or TeamBranch or ChaseCarrier or Guard or Escort => 0.5f,
                Survive => _beamSlot != 0 ? 0.4f : 1f,
                _ => 1f,
            };
        }

        /// <summary>Goes where the Medic heals from (stock's :758-782): close and in sight with the charge ready or running or the beam on another; else the follow place, worked out again every 0.5 to 1 s or when seen.</summary>
        private bool FollowPatient()
        {
            if (!_patient.Known)
                return false;
            float dist = DistanceTo(_patient);
            if (dist <= BeamReach)
                _nearDecides++;
            bool invulnerable = (D._self.Conditions & ActorConditions.Invulnerable) != 0;
            if (invulnerable || _ready || !BeamOnWanted)
            {
                if (dist > StopRange || !_patient.Sighted)
                    D.GoTo(_patient.At, MoveSpeed.Run);
                else
                    D._move = MoveIntent.Hold;
                D._verdict = "close on patient";
                return true;
            }

            bool exposed = Exposed();
            if (D._now >= _coverAt || exposed)
            {
                _coverAt = D._now + (int)((0.5f + 0.5f * _medRng!.NextFloat()) / D._tick);
                _followGoal = FollowPlace(exposed);
            }

            if (D._self.Origin.DistanceTo(_followGoal) < 24f)
                D._move = MoveIntent.Hold;
            else
                D.GoTo(_followGoal, MoveSpeed.Run);
            D._verdict = exposed ? "patient, cover" : "patient";
            return true;
        }

        /// <summary>Whether an enemy the bot sees could see it: an enemy in its sight.</summary>
        private bool Exposed()
        {
            foreach (ref readonly ActorFacts f in D._view.Sighted)
            {
                if (TeamRule.IsGameTeam(f.Team) && !TeamRule.Friends(D._self.Team, f.Team))
                    return true;
            }

            return false;
        }

        /// <summary>Stock's ComputeFollowPosition (:902-1047) over what the bot sees.</summary>
        private AiVector FollowPlace(bool exposed)
        {
            bool near = DistanceTo(_patient) < StartRange && _patient.Sighted;
            if (!exposed)
            {
                if (!near)
                    return _patient.At;
                float yaw = _patient.Facing.Yaw * (MathF.PI / 180f);
                var forward = new AiVector(MathF.Cos(yaw), MathF.Sin(yaw), 0f);
                AiVector to = _patient.At - D._self.Origin;
                if (!_setup && Seconds(_patientFiredAt) > QuietSeconds && forward.X * to.X + forward.Y * to.Y < 0f)
                    return _patient.At - forward * StopRange;
                var flat = new AiVector(_patient.Velocity.X, _patient.Velocity.Y, 0f);
                if (flat.Length > PatientMovingSpeed)
                    return _patient.At - flat.Normalised() * StopRange;
                return D._self.Origin;
            }

            return CoverNearPatient() ?? Behind();
        }

        /// <summary>The nearest point to the bot on rings round the patient whose cell no enemy in sight sees (the level's cell sight), or null.</summary>
        private AiVector? CoverNearPatient()
        {
            NavGraph? graph = D._graph;
            ICellSight? sight = D._memory.World.Sight;
            if (graph is null || sight is null)
                return null;
            Span<int> eyes = stackalloc int[16];
            int n = 0;
            foreach (ref readonly ActorFacts f in D._view.Sighted)
            {
                if (n < eyes.Length && TeamRule.IsGameTeam(f.Team) && !TeamRule.Friends(D._self.Team, f.Team) && graph.FindCell(f.Origin + new AiVector(0f, 0f, 8f)) is { IsValid: true } c)
                    eyes[n++] = c.Index;
            }

            float far = _ready || D._now < _runningUntil ? CoverNear : CoverFar;
            // A cover spot keeps a line to the patient (stock traces out from his centre and stops at the wall, :1000-1020): the next
            // room is no cover to heal from (the Fable review, C6). With nothing unseen, the Medic stays where it is, as stock's does.
            CellId from = graph.FindCell(_patient.At + new AiVector(0f, 0f, 32f));
            AiVector? best = null;
            float bestDist = float.MaxValue;
            for (float r = StopRange + CoverStep * _medRng!.NextFloat(); r <= far; r += CoverStep)
            {
                for (int w = 0; w < CoverWays; w++)
                {
                    float a = w * (2f * MathF.PI / CoverWays);
                    AiVector p = _patient.At + new AiVector(MathF.Cos(a) * r, MathF.Sin(a) * r, 0f);
                    CellId cell = graph.FindCell(p + new AiVector(0f, 0f, 32f));
                    if (!cell.IsValid)
                        continue;
                    bool seen = false;
                    for (int e = 0; e < n && !seen; e++)
                        seen = sight.Visible(eyes[e], cell.Index);
                    float d = D._self.Origin.DistanceTo(p);
                    if (!seen && d < bestDist && (!from.IsValid || sight.Visible(from.Index, cell.Index)))
                        (best, bestDist) = (p, d);
                }
            }

            return best ?? D._self.Origin;
        }

        /// <summary>With no cell sight: behind the patient, away from the enemies in sight, at the stop range.</summary>
        private AiVector Behind()
        {
            AiVector sum = default;
            int n = 0;
            foreach (ref readonly ActorFacts f in D._view.Sighted)
            {
                if (TeamRule.IsGameTeam(f.Team) && !TeamRule.Friends(D._self.Team, f.Team))
                    (sum, n) = (sum + f.Origin, n + 1);
            }

            if (n == 0)
                return _patient.At;
            AiVector away = new AiVector(_patient.At.X - sum.X / n, _patient.At.Y - sum.Y / n, 0f).Normalised();
            return _patient.At + away * (StopRange * 2f);
        }

        /// <summary>The pop when it is wanted (after the bot's reaction), else "ÜberCharge ready!" once a charge.</summary>
        private void MedicOneShots()
        {
            if (_popRow == -2)
                (_popRow, _readyRow) = (D.AbilityRow(TFMedicClass.Pop), D.AbilityRow(TFMedicClass.VoiceUberReady));
            if (_bubbleRow == -2)
                (_bubbleRow, _dropRow) = (D.AbilityRow(TFMedicClass.Bubble), D.AbilityRow(TFMedicClass.DropFlag));
            if (HandOff())
                return;
            // "ÜberCharge ready!" once a full bar: the Vaccinator is ready at every quarter, but a player says it at the full bar only
            // (the Fable review, C6: 10 lines a run, one after every bubble's refill).
            bool full = _ready && (_chargeType != ResistCharge || _charge >= 1f - 0.001f);
            bool newlyReady = full && !_readyWas;
            _readyWas = full;
            // The Vaccinator's resist matched to the threat first: a press this decide, the bubble (if wanted) on a later one.
            if (CycleResist())
            {
                _oneShotSent = true;
                return;
            }

            // C.6.1's charged push: the stock gun's full bar leading the enemy's, the patient in the beam (the coordinator's ruling,
            // 2026-12-06), for the team stance's next decide at a rally.
            _chargedToPush = _ready && !_releasing && _chargeType == UberCharge && InBeam() && UberLeads();
            if ((_charge >= TraceCharge || D.MedicTraceEvery) && D.MedicTrace is { } trace)
                trace(PopTrace());
            if (_ready && !_releasing && HoldingMedigun && PopWanted())
            {
                // A save goes at once, as stock's every pop does (GetUberDeployDelayDuration is -1 without the bot attribute, tf_bot.cpp:4981-4991):
                // live at 4f2eeb4125 (cp_granary, ai_tf_medic_trace) a stock-gun Medic at 46 health with a full bar died inside the reaction's
                // wait. A push waits the bot's reaction.
                if (!_popDue)
                    (_popDue, _popDueAt) = (true, D._now + (_popWhy is PopSave or PopTeamSave ? 0 : (int)(D._p.ReactionMs / 1000f / D._tick)));
                else if (_popWhy is PopSave or PopTeamSave)
                    _popDueAt = D._now;
                int row = _chargeType == ResistCharge ? _bubbleRow : _popRow;
                if (D._now >= _popDueAt && row >= 0)
                {
                    D._action = new ActionIntent(ActionKind.Ability, FireStyle.Tap, AbilityCall.Pack(row, 0), ++D._oneShot);
                    _popDue = false;
                    _popSends++;
                    _popsBy[_popWhy]++;
                    if (_chargeType == ResistCharge)
                        _bubbleAt = D._now;
                }

                return;
            }

            // Stock's delay timer keeps running once started (m_delayUberTimer is let go only by the pop): a patient hovering at half health
            // does not start the wait again (the Fable review, C7). Without a charge to pop, the wait is over.
            if (!_ready || _releasing)
                _popDue = false;
            if (newlyReady && _readyRow >= 0 && D._action.Kind is ActionKind.None or ActionKind.Fire)
            {
                D._action = new ActionIntent(ActionKind.Ability, FireStyle.Tap, AbilityCall.Pack(_readyRow, 0), ++D._oneShot);
                _readySaid++;
            }
        }

        /// <summary>Whether the Über should go now (stock's :648-673 and P7's push and trade): the stock gun's rule; the Kritzkrieg's and the Quick-Fix's are their own (TFMedicKits.cs).</summary>
        /// <summary>Why the pop is wanted, counted when it is sent (the user's ruling, 2026-12-05: the push and the save, read live): <see cref="PopSave"/> for stock's saves (the Medic's, the patient's, the Vaccinator's injury), <see cref="PopOther"/> for the trade and the Kritzkrieg's push.</summary>
        public const int PopOther = 0, PopTeamSave = 1, PopRallyPush = 2, PopAdvancePush = 3, PopSave = 4, PopFightPush = 5;

        private readonly long[] _popsBy = new long[6];
        private int _popWhy;

        private bool PopWanted()
        {
            _popWhy = PopOther;
            return ChargePopWanted();
        }

        private bool ChargePopWanted() => _chargeType switch
        {
            KritzCharge => KritzPopWanted(),
            MegahealCharge => QuickFixPopWanted(),
            ResistCharge => VaccinatorPopWanted(),
            _ => UberPopWanted(),
        };

        /// <summary>Stock's saves (tf_bot_medic_heal.cpp:648-672): the Medic under 50 and hurt in the last second, or under 25; the patient, not invulnerable nor carrying the flag, under half health.</summary>
        private bool StockSave()
        {
            if ((D._self.Health < SelfSaveHealth && Seconds(_selfHurtAt) < 1f) || D._self.Health < LastHealth)
                return true;
            return _patient.Known && !Carries(_patient) && (_patient.Conditions & ActorConditions.Invulnerable) == 0 && _patientMost > 0
                   && _patientHealth < PatientLowShare * _patientMost;
        }

        private bool UberPopWanted()
        {
            if (StockSave())
            {
                _popWhy = PopSave;
                return true;
            }

            if (!_patient.Known || Carries(_patient))
                return Held(HeldPatient, false);
            bool covered = (_patient.Conditions & ActorConditions.Invulnerable) != 0;
            if (!covered && TeamWiped())
            {
                _popWhy = PopTeamSave;
                return true;
            }

            // The push (the user's ruling): the patient's fight (two enemies near him as he fires), his advance on an enemy ahead, or the
            // team's called push with an enemy known near him; each on a good Über target in the beam, with the team around him and the
            // Über leading (the Fable review of r5med, second round, findings 1 and 2: else the charge goes on the Medic alone, or a Scout).
            if (!GoodTarget(_patient.Class))
                return Held(HeldTarget, Trade());
            if (!InBeam())
                return Held(HeldBeam, Trade());
            bool near = EnemyAhead(AiVector.Zero), rally = RallyPushes() && near, fight = Push();
            if (!fight && !Advance() && !rally)
                return Held(near ? HeldNoPush : HeldNoEnemy, Trade());
            bool team = TeamAround();
            if (team && UberLeads())
            {
                _popWhy = rally ? PopRallyPush : fight ? PopFightPush : PopAdvancePush;
                return true;
            }

            _pushHeld++;
            return Held(team ? HeldLead : HeldTeam, Trade());
        }

        /// <summary>
        /// The first of the stock gun's push gates that said no on a ready decide, counted when nothing else pops the charge (lane r5med4:
        /// which gate holds the push live): no patient (or a carrier), not a good Über target, not in the beam, no enemy known near him
        /// (<see cref="EnemyAhead"/> in any direction), an enemy near but no fight, advance or called push, the team not around him, the lead.
        /// </summary>
        public const int HeldPatient = 0, HeldTarget = 1, HeldBeam = 2, HeldNoEnemy = 3, HeldNoPush = 4, HeldTeam = 5, HeldLead = 6;

        private readonly long[] _heldBy = new long[7];

        private bool Held(int gate, bool pops)
        {
            if (!pops)
                _heldBy[gate]++;
            return pops;
        }

        /// <summary>The rally's push: his own push in the team stance, or a push a teammate called within the push's join time.</summary>
        private bool RallyPushes()
            => D.TeamPlay == TFTeamPlay.Push
               || (D._memory.LastPush is { Kind: CalloutKind.Push } heard && Seconds(heard.Tick) <= TFDecider.PushJoinSeconds);

        /// <summary>
        /// The patient's advance (the user's ruling, 2026-12-05: "Medic uber should be used to push"; the coordinator's rule of 2026-12-06):
        /// the patient in sight moving faster than <see cref="PatientMovingSpeed"/> with an enemy known ahead of him (<see cref="EnemyAhead"/>),
        /// on any level. The objective is not asked: an enemy along his way is the contested ground he heads into.
        /// </summary>
        private bool Advance(bool inSight = false)
        {
            if (!_patient.Sighted)
                return false;
            var v = new AiVector(_patient.Velocity.X, _patient.Velocity.Y, 0f);
            return v.Length >= PatientMovingSpeed && (inSight ? EnemyInSightAhead(v.Normalised()) : EnemyAhead(v.Normalised()));
        }

        /// <summary>
        /// The Kritzkrieg's advance (the coordinator's ruling on the Fable review's finding 4, 2026-12-06): an enemy in sight within
        /// <see cref="PushReach"/> of the patient and within <see cref="AdvanceConeCos"/> of his heading, not one only remembered.
        /// </summary>
        private bool EnemyInSightAhead(AiVector way)
        {
            foreach (ref readonly ActorFacts f in D._view.Sighted)
            {
                if (TeamRule.IsGameTeam(f.Team) && !TeamRule.Friends(D._self.Team, f.Team) && f.Origin.DistanceTo(_patient.At) <= PushReach && Toward(way, f.Origin))
                    return true;
            }

            return false;
        }

        /// <summary>The patient in the beam: the HUD shows the beam on him, or he is in sight within <see cref="BeamReach"/>.</summary>
        private bool InBeam() => _patient.Known && (_beamSlot == _patient.Id.Slot || (_patient.Sighted && DistanceTo(_patient) <= BeamReach));

        /// <summary>
        /// Whether an enemy is known along <paramref name="way"/>: alive on the memory's board, seen or heard within
        /// <see cref="EnemyAheadSeconds"/>, last placed within <see cref="EnemyAheadUnits"/> of the patient and within
        /// <see cref="AdvanceConeCos"/> of his heading (a zero <paramref name="way"/>: in any direction).
        /// </summary>
        private bool EnemyAhead(AiVector way)
        {
            Blackboard board = D._memory.Board;
            for (int slot = 0; slot < board.Slots; slot++)
            {
                KnownActor a = board.Actor(slot);
                if (!a.Known || a.Dead || !TeamRule.IsGameTeam(a.Team) || D._memory.IsFriend(a))
                    continue;
                bool seenLast = a.LastSeenTick.Value >= a.LastHeardTick.Value;
                Tick at = seenLast ? a.LastSeenTick : a.LastHeardTick;
                AiVector place = seenLast ? a.LastSeenPos : a.LastHeardPos;
                if (at.Value > 0 && Seconds(at) <= EnemyAheadSeconds && place.DistanceTo(_patient.At) <= EnemyAheadUnits
                    && (way.Length < 0.5f || Toward(way, place)))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// The team around the patient: <see cref="TFDecider.RallyLeast"/> teammates within <see cref="TeamAroundUnits"/> of him, the Medic
        /// counted as one (the coordinator's ruling, 2026-12-06: "a pair plus one"; live at 2dfa4b804d, two besides the Medic held on 5 of
        /// 1,828 full-bar decides on cp_granary).
        /// </summary>
        private bool TeamAround()
        {
            int around = 0;
            for (int i = 0; i < _mateCount; i++)
            {
                ref readonly Mate m = ref _mates[i];
                if (m.Id != _patient.Id && m.At.DistanceTo(_patient.At) <= TeamAroundUnits)
                    around++;
            }

            return around + 1 >= TFDecider.RallyLeast;
        }

        /// <summary>Whether <paramref name="way"/> (a unit flat heading of the patient's) points within <see cref="AdvanceConeCos"/> of <paramref name="at"/>.</summary>
        private bool Toward(AiVector way, AiVector at)
        {
            var to = new AiVector(at.X - _patient.At.X, at.Y - _patient.At.Y, 0f);
            return to.Length > 1f && (way.X * to.X + way.Y * to.Y) / to.Length >= AdvanceConeCos;
        }

        /// <summary>
        /// The team being wiped (the user's ruling, 2026-12-05: "save the team from dying"), read from what the Medic sees and hears: an
        /// enemy in sight, and in the last <see cref="TeamSaveSeconds"/> at least <see cref="TeamSaveDeaths"/> teammates dead within
        /// <see cref="TeamSaveReach"/> of him (the kill feed and the death's place); or one dead and teammates calling (his HUD's
        /// auto-callers, at or under 75 % within 1,000 u, stock's tf_weapon_medigun.cpp:2487-2562) making <see cref="TeamSaveLost"/>.
        /// </summary>
        private bool TeamWiped()
        {
            bool fire = false;
            foreach (ref readonly ActorFacts f in D._view.Sighted)
            {
                if (TeamRule.IsGameTeam(f.Team) && !TeamRule.Friends(D._self.Team, f.Team))
                {
                    fire = true;
                    break;
                }
            }

            if (!fire)
                return false;
            int dead = 0;
            foreach (Tick at in _mateDeathTicks)
                dead += at.Value > 0 && Seconds(at) <= TeamSaveSeconds ? 1 : 0;
            if (dead >= TeamSaveDeaths)
                return true;
            if (dead == 0 || D.Kit is not { } hud)
                return false;
            int low = 0;
            foreach (TFMateHealth m in hud.Mates)
                low += (m.Why & TFMateSeen.Calling) != 0 && m.At.DistanceTo(D._self.Origin) <= TeamSaveReach ? 1 : 0;
            return dead + low >= TeamSaveLost;
        }

        /// <summary>Teammates' deaths placed within <see cref="TeamSaveReach"/> of him, the last few (the team save's memory), once a death.</summary>
        private void NoteMateDeaths()
        {
            Blackboard board = D._memory.Board;
            for (int slot = 0; slot < board.Slots && slot < _mateDead.Length; slot++)
            {
                KnownActor a = board.Actor(slot);
                bool dead = a.Known && a.Dead && D._memory.IsFriend(a) && a.Id != D._bot;
                if (dead && !_mateDead[slot] && D.DeathPlace(a, out AiVector where) && where.DistanceTo(D._self.Origin) <= TeamSaveReach)
                {
                    _mateDeathTicks[_mateDeathNext] = D._now;
                    _mateDeathNext = (_mateDeathNext + 1) % _mateDeathTicks.Length;
                }

                _mateDead[slot] = dead;
            }
        }

        /// <summary>
        /// Whether his Über leads the enemy's (medic.md's pop, "Ours": by 10 % or more, or the enemy has no live Medic): an enemy Über seen
        /// within <see cref="EnemyRebuildSeconds"/>, or every enemy Medic known dead in the kill feed within it (medic.md's estimate is 0 at
        /// his death or a seen pop, and he is to be assumed charged about 40 s on [W1]: his bar cannot be back over 90 % since). An enemy
        /// Medic known with no death that recent, alive or dead longer ago, is taken as charged: no lead. No enemy Medic known: the lead.
        /// </summary>
        private bool UberLeads()
        {
            if (Seconds(_enemyUberAt) <= EnemyRebuildSeconds)
                return true;
            Blackboard board = D._memory.Board;
            for (int slot = 0; slot < board.Slots; slot++)
            {
                if (board.Actor(slot) is not { Known: true } a || !TeamRule.IsGameTeam(a.Team) || D._memory.IsFriend(a) || a.ClassBelieved != (int)TFClass.Medic)
                    continue;
                // Each enemy Medic by his own last death in the kill feed (the Fable review of r5med, third round, finding 1: a second
                // death, unseen between, set no stamp off the board's dead flag, which a sighting alone clears).
                if (a.DiedTick.Value > 0 && Seconds(a.DiedTick) <= EnemyRebuildSeconds)
                    continue;
                return false;
            }

            return true;
        }

        /// <summary>P7's push (the review's fix 5): the patient in sight firing, with two or more enemies in sight within <see cref="PushReach"/> of him.</summary>
        private bool Push()
        {
            if (!_patient.Sighted || Seconds(_patientFiredAt) > 1f || !GoodTarget(_patient.Class))
                return false;
            int n = 0;
            foreach (ref readonly ActorFacts f in D._view.Sighted)
            {
                if (TeamRule.IsGameTeam(f.Team) && !TeamRule.Friends(D._self.Team, f.Team) && f.Origin.DistanceTo(_patient.At) <= PushReach)
                    n++;
            }

            return n >= 2;
        }

        /// <summary>The pop trace's bar: a line each decide from 90 % of a charge, so a bar that never reads ready shows why.</summary>
        public const float TraceCharge = 0.9f;

        /// <summary>
        /// The pop trace's line (<see cref="TFDecider.MedicTrace"/>): what the pop is decided on this decide, and each of the stock gun's gates
        /// asked without side effects, so a full bar that is not popped names the gate that said no.
        /// </summary>
        private string PopTrace()
        {
            int foes = 0, foesNearPatient = 0, matesNearPatient = 0;
            foreach (ref readonly ActorFacts f in D._view.Sighted)
            {
                if (!TeamRule.IsGameTeam(f.Team) || TeamRule.Friends(D._self.Team, f.Team))
                    continue;
                foes++;
                foesNearPatient += _patient.Known && f.Origin.DistanceTo(_patient.At) <= PushReach ? 1 : 0;
            }

            for (int i = 0; i < _mateCount; i++)
                matesNearPatient += _patient.Known && _mates[i].Id != _patient.Id && _mates[i].At.DistanceTo(_patient.At) <= TeamAroundUnits ? 1 : 0;
            bool selfSave = (D._self.Health < SelfSaveHealth && Seconds(_selfHurtAt) < 1f) || D._self.Health < LastHealth;
            bool patientLow = _patientMost > 0 && _patientHealth < PatientLowShare * _patientMost;
            bool covered = (_patient.Conditions & ActorConditions.Invulnerable) != 0;
            return string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"[SourceSharp/Ai] medic-pop t={D._now.Value} bot={D._bot.Slot} team={D._self.Team} why={_popWhy} type={_chargeType} charge={_charge:F2} ready={(_ready ? 1 : 0)} beam={_beamSlot} gun={(HoldingMedigun ? 1 : 0)} weapon={D._self.ActiveWeapon} releasing={(_releasing ? 1 : 0)} setup={(_setup ? 1 : 0)} due={(_popDue ? 1 : 0)} row={(_chargeType == ResistCharge ? _bubbleRow : _popRow)} " +
                $"self={D._self.Health} self_hurt_s={Math.Min(99f, Seconds(_selfHurtAt)):F1} patient={(_patient.Known ? _patient.Id.Slot : 0)} class={(int)_patient.Class} sighted={(_patient.Sighted ? 1 : 0)} dist={(_patient.Known ? DistanceTo(_patient) : -1f):F0} " +
                $"phealth={_patientHealth}/{_patientMost} phurt_s={Math.Min(99f, Seconds(_patientHurtAt)):F1} pfired_s={Math.Min(99f, Seconds(_patientFiredAt)):F1} pspeed={new AiVector(_patient.Velocity.X, _patient.Velocity.Y, 0f).Length:F0} carries={(_patient.Known && Carries(_patient) ? 1 : 0)} covered={(covered ? 1 : 0)} " +
                $"foes={foes} foes_near_patient={foesNearPatient} mates_near_patient={matesNearPatient} lead={(UberLeads() ? 1 : 0)} " +
                $"g_self={(selfSave ? 1 : 0)} g_patient_low={(patientLow ? 1 : 0)} g_team_wiped={(TeamWiped() ? 1 : 0)} g_push={(Push() ? 1 : 0)} g_rally={(RallyPushes() ? 1 : 0)} g_advance={(Advance() ? 1 : 0)} g_team={(TeamAround() ? 1 : 0)} g_beam={(InBeam() ? 1 : 0)} g_trade={(Trade() ? 1 : 0)}\n");
        }

        /// <summary>The trade: an enemy seen invulnerable within <see cref="TradeReach"/>, so both charges fade together.</summary>
        private bool Trade()
        {
            foreach (ref readonly ActorFacts f in D._view.Sighted)
            {
                if (TeamRule.IsGameTeam(f.Team) && !TeamRule.Friends(D._self.Team, f.Team) && (f.Conditions & ActorConditions.Invulnerable) != 0
                    && f.Origin.DistanceTo(D._self.Origin) <= TradeReach)
                    return true;
            }

            return false;
        }

        /// <summary>What a life's end forgets; a charge of 0.9 or more lost is a dropped Über.</summary>
        private void MedicDied(bool died)
        {
            PocketDied(died);
            (_seekHeld, _spawnSet) = (false, false);
            if (_charge >= 0.9f && died)
                _dropped++;
            (_patient, _heal, _caller, _charge, _readyWas, _popDue, _chargedToPush) = (default, default, default, 0f, false, false, false);
            (_lastSelfHealth, _lastPatientHealth, _lastPatientSlot, _lookingSince) = (-1, -1, 0, default);
            // The next life's bar starts empty: no bubble is counted for the fall from this life's last reading (the Fable review, C7).
            _chargeWas = 0f;
        }
    }
}
