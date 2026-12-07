//========= Copyright Valve Corporation, All rights reserved. ============//
//
// Inspired by and based on the Half-Life 2 Source SDK 2013 by Valve:
// https://github.com/ValveSoftware/source-sdk-2013
//
//=============================================================================//

using SourceSharp.Ai.TF2.Senses;
using TF2.Shared;

namespace SourceSharp.Ai.TF2.Trees;

/// <summary>
/// The Pocket (round2.md §5 Soldier "From research"; medic.md §1.1 "A primary patient"; soldier.md §2 B, §4.3 B): the Medic and
/// the Soldier he keeps alive as a pair.
/// <list type="bullet">
/// <item><b>The Medic's side.</b> Stock's primary patient (<c>CSelectPrimaryPatient</c>, tf_bot_medic_heal.cpp:45-240) is the
/// pocket: chosen by class (Heavy = Soldier = Pyro, then Demoman) and kept while he lives, across the Medic's decides and his
/// lives (stock keeps the patient for one life of its heal action: ours goes back to him after a respawn, his place shown by
/// the respawn glow). A teammate of the same rank nearer does not take his place; a better rank in sight within stock's 750 u
/// does (SelectPreferred, :198-208). A call, the flag carrier and the momentary heal target are answered as before, and the
/// beam goes back to the pocket after; but a charge ready on a patient who is a good Über target stays on him, a caller too (stock's
/// SelectPatient, :266-269; the Fable review's C3, ruled as stock).</item>
/// <item><b>The Soldier's side</b> (the <see cref="Archetype"/> archetype, stock's launcher, shotgun and shovel): with a Medic's beam on
/// him (his HUD's healer, <see cref="TFMedigunMeters.HealedBy"/>) he is the pair's front. He does not leave for a health pack under
/// the beam; with the Medic's charge ready (the healer's charge on his HUD) or the Über on him, he pushes for the objective; he
/// does not rocket-jump where the Medic cannot follow (a landing beyond the beam's 450 u of the Medic); when a beam he had held
/// <see cref="BondSeconds"/> is lost he goes back to the Medic for <see cref="LatchSeconds"/> (with the Medic not in view, to where he was
/// beamed, where he looks about for him <see cref="LookForSeconds"/> and then lets him go); an enemy near the Medic is worth more to him (soldier.md §4.3 B:
/// he peels for the Medic). With no Medic on him he plays as the stock Soldier.</item>
/// </list>
/// </summary>
public static class TFMedicPocket
{
    /// <summary>The Pocket Soldier's archetype name.</summary>
    public const string Archetype = "Pocket";

    /// <summary>The beam's reach (TFMedigunWeapon's connect range, stock's 450 u): a jump that lands further from the Medic leaves him behind.</summary>
    public const float BeamReach = 450f;

    /// <summary>After the beam is lost the Soldier goes back to his Medic this long; the Medic's place is his memory's if seen this recently, else where the Soldier stood beamed.</summary>
    public const float LatchSeconds = 5f, MedicSeenSeconds = 2f;

    /// <summary>
    /// A beam held on him this long without a break makes the Medic his (the pair): only then is a lost beam gone back for. Live at
    /// f1d522fce8 (cp_granary, 5 runs) every Soldier the Medic topped up for a moment went back to him: 1,018 decides a run of
    /// "back to my Medic" over seven Soldiers, the first arrival 69 s against the stock Soldiers' 46.5.
    /// </summary>
    public const float BondSeconds = 3f;

    /// <summary>
    /// At his own last beamed place with his Medic not in view (not seen within <see cref="MedicSeenSeconds"/>), he looks about for him
    /// this long, a whole turn of the rally's look (<see cref="TFDecider.LookAboutDegreesPerSecond"/>), and then lets him go: the Fable
    /// review's C1 (live at b1e5873f50 on cp_granary, 393 return decides a run held at that place looking along the path).
    /// </summary>
    public const float LookForSeconds = TFDecider.RallySeenSeconds;

    /// <summary>The branch factors under the beam: Survive (the beam heals him), and the objective's branches while the charge is ready or running.</summary>
    public const float SurviveFactor = 0.3f, PushFactor = 1.25f;

    /// <summary>Going back to a lost beam: over a far fight (0.6) and the objective's branches, under a near fight (0.8) and Survive.</summary>
    public const float ReturnUtility = 0.7f;

    /// <summary>The Soldier peels for his Medic (soldier.md §4.3 B): an enemy within this of the Medic, and his bonus.</summary>
    public const float PeelReach = 500f, PeelBonus = 0.5f;

    /// <summary>A full bar (the healer's charge on the patient's HUD) is a charge ready.</summary>
    public const float ChargeReady = 0.999f;

    /// <summary>Whether the objective's branch <paramref name="branch"/> is pushed by a pocket whose Medic's charge is ready or running.</summary>
    public static bool Pushes(string branch)
        => branch is TFDecider.Course or TFDecider.PointsBranch or TFDecider.Fetch or TFDecider.Escort;

    /// <summary>
    /// The pocket's branch factor (<see cref="SurviveFactor"/>, <see cref="PushFactor"/>): <paramref name="beamed"/> now, with the charge
    /// <paramref name="pushing"/> (ready or the Über on him); 1 off the beam.
    /// </summary>
    public static float BranchFactor(string branch, bool beamed, bool pushing)
    {
        if (!beamed)
            return 1f;
        if (branch == TFDecider.Survive)
            return pushing ? 0f : SurviveFactor;
        return pushing && Pushes(branch) ? PushFactor : 1f;
    }

    /// <summary>
    /// The jump floor a Pocket with his Medic (the beam on him, or lost within the latch) tells his route planner: over any health a
    /// Soldier holds (300 overhealed), so the route plans no blast link and walks where the Medic can follow (the Fable review's C2: the
    /// hold refused the route's link at its takeoff after the planner had chosen it, and the route was never told).
    /// </summary>
    public const float NoLinkFloor = 1000f;

    /// <summary>Whether a rocket jump landing at <paramref name="touch"/> leaves the Medic at <paramref name="medic"/> behind.</summary>
    public static bool LeavesTheMedic(AiVector touch, AiVector medic) => touch.DistanceTo(medic) > BeamReach;
}

public sealed partial class TFDecider
{
    /// <summary>Whether the Pocket holds back rocket jump <paramref name="plan"/> (its landing beyond the beam's reach of his Medic).</summary>
    private bool PocketHoldsJump(Jump.JumpPlan plan) => _classPlay is SoldierPlay soldier && soldier.PocketHoldsJump(plan);

    /// <summary>The floor the bot tells its route planner: <paramref name="floor"/>, or a Pocket's with his Medic (<see cref="TFMedicPocket.NoLinkFloor"/>).</summary>
    private float PocketRouteFloor(float floor) => _classPlay is SoldierPlay soldier ? soldier.PocketRouteFloor(floor) : floor;

    private sealed partial class MedicPlay
    {
        /// <summary>The primary patient, kept while he lives across the Medic's decides and lives; <see cref="ActorId.None"/> for none.</summary>
        private ActorId _pocket;

        private bool _pocketDiedWith, _pocketDead;
        private long _pocketDecides, _pocketNear, _pocketChanges, _pocketLives, _pocketDeaths, _diedOverKeep;

        /// <summary>
        /// The pocket, alive by the Medic's memory (the kill feed), and a teammate; released otherwise. Outlined by the Medic's own respawn
        /// glow he is alive whatever the feed showed (the Fable review's C4: the feed's mark clears only on sight; live at 8b36e9ea8b a
        /// respawned pocket the glow showed was released and taken again every decide, 57 releases a cp_granary run for 6 deaths).
        /// </summary>
        private bool PocketAlive()
        {
            if (!_pocket.IsValid)
                return false;
            if (D.GlowPlace(_pocket.Slot) is not null)
                return true;
            if (D._memory.Board.Of(_pocket, make: false) is { Known: true, Dead: false } a && D._memory.IsFriend(a))
                return true;
            if (D._memory.Board.Of(_pocket, make: false) is { Dead: true })
                _pocketDeaths++;
            _pocket = ActorId.None;
            return false;
        }

        /// <summary>
        /// Stock's pick with a pocket (SelectPreferred, :176-217): the pocket, in the mates (seen, remembered, or outlined by the respawn
        /// glow), is kept over the same rank; a better rank in sight within <see cref="BetterRankReach"/> takes his place. A pocket out of
        /// sight gives way, for now, to a teammate in sight within the beam's reach (the Fable review's C1: a stale place must not hold the
        /// beam off a Soldier in plain sight), and one in sight beyond it (beyond <see cref="BeamHold"/> while he is the patient) to stock's
        /// pick (its 300 u tolerance) with a teammate within it; he stays the pocket,
        /// taken again once in reach. False with no pocket taken or the pocket given way: stock's pick runs as before.
        /// </summary>
        private bool PocketPick(out Mate chosen)
        {
            chosen = default;
            if (!PocketAlive() || !TryMate(_pocket, out Mate pocket) || !MayBePrimary(pocket.Class))
                return false;
            // Another player's beam on him (stock's another-Medic rule, tf_bot_medic_heal.cpp:110-127): stock's pick decides, for now.
            if ((pocket.Conditions & ActorConditions.HealedByAnother) != 0)
                return false;
            // Out of the beam's reach (or out of sight: C1), the pocket gives way for now to stock's pick when a teammate in sight is within
            // it: stock's same-rank tolerance then decides between them. Live at 8b36e9ea8b (one cp_granary run) the Medic kept on a
            // pocket out of reach and beamed 28 % of his life (wave 2's stock pick: 49 %).
            // Taken (the patient now), he is held to the beam's stick reach (BeamHold, 540 u), not given way at its 450 u connect reach (the
            // Fable review's C4: a pocket at 451 u flipped against a teammate in reach and back at 449 u, each flip a patient change).
            // Keyed on the HUD's beam on him (a beam that connected), not on the patient chosen.
            float pocketAt = DistanceTo(pocket), reach = _beamSlot == _pocket.Slot ? BeamHold : BeamReach;
            if (!pocket.Sighted || pocketAt > reach)
            {
                for (int i = 0; i < _mateCount; i++)
                {
                    ref readonly Mate m = ref _mates[i];
                    if (m.Id != _pocket && m.Sighted && MayBePrimary(m.Class) && DistanceTo(m) <= BeamReach)
                        return false;
                }
            }

            chosen = pocket;
            for (int i = 0; i < _mateCount; i++)
            {
                ref readonly Mate m = ref _mates[i];
                if (m.Sighted && MayBePrimary(m.Class) && RankFor(m.Class) < RankFor(chosen.Class) && DistanceTo(m) < BetterRankReach)
                    chosen = m;
            }

            return true;
        }

        /// <summary>The primary patient stock's pick chose this decide becomes the pocket when there is none alive, or a better rank took his place.</summary>
        private void NotePocket(in Mate chosen, bool fromPocket)
        {
            if (!chosen.Known || !MayBePrimary(chosen.Class) || chosen.Class == TFClass.Undefined)
                return;
            if (_pocket.IsValid && (_pocket == chosen.Id || !fromPocket && PocketAlive()))
                return;
            _pocket = chosen.Id;
            _pocketChanges++;
        }

        /// <summary>The pocket's decides: the patient is the pocket; he is within the beam's reach.</summary>
        private void CountPocket()
        {
            if (!_pocket.IsValid || !_patient.Known || _patient.Id != _pocket)
                return;
            _pocketDecides++;
            _pocketNear += DistanceTo(_patient) <= BeamReach ? 1 : 0;
        }

        /// <summary>A life's end, once a death (the decider tells every dead decide): the pocket is kept (a living one is gone back to); a charge lost over the class keep's line is counted.</summary>
        private void PocketDied(bool died)
        {
            if (_pocketDead)
                return;
            _pocketDead = true;
            _diedOverKeep += died && TFMedicClassKeep.Keeps(medigunInHand: true, _charge) ? 1 : 0;
            _pocketDiedWith = _pocket.IsValid;
        }

        /// <summary>A new life with the pocket still alive: counted once.</summary>
        private void PocketRespawned()
        {
            if (_pocketDiedWith && PocketAlive())
                _pocketLives++;
            (_pocketDiedWith, _pocketDead) = (false, false);
        }

        private void CountPocketInto(List<KeyValuePair<string, long>> into)
        {
            into.Add(new("medic.pocket_decides", _pocketDecides));
            into.Add(new("medic.pocket_near", _pocketNear));
            into.Add(new("medic.pocket_changes", _pocketChanges));
            into.Add(new("medic.pocket_lives", _pocketLives));
            into.Add(new("medic.pocket_deaths", _pocketDeaths));
            into.Add(new("medic.died_over_keep", _diedOverKeep));
        }
    }

    private sealed partial class SoldierPlay
    {
        private Tick _pocketReadAt = new(-1), _pocketBeamAt = new(-100000), _pocketBeamSince, _pocketLookSince = new(-1);
        private int _pocketMedic;
        private bool _pocketBeamed, _pocketPushing, _pocketBonded;
        private AiVector _pocketBeamPlace;
        private long _pocketBeamedDecides, _pocketPushDecides, _pocketReturnDecides, _pocketJumpHolds, _pocketPeels, _pocketLooks, _pocketLetGo;

        private bool IsPocket => Is(TFMedicPocket.Archetype);

        /// <summary>This decide's HUD: the healer on him, his charge, the Über on him; the latch on the last Medic for <see cref="TFMedicPocket.LatchSeconds"/>.</summary>
        private void PocketRead()
        {
            if (_pocketReadAt == D._now)
                return;
            _pocketReadAt = D._now;
            bool beamedLast = _pocketBeamed;
            (_pocketBeamed, _pocketPushing) = (false, false);
            if (!IsPocket || D.Kit is not { } hud)
            {
                _pocketMedic = 0;
                return;
            }

            int by = (int)hud.Meter(TFMedigunMeters.HealedBy, 0f);
            if (by > 0)
            {
                if (!beamedLast || by != _pocketMedic)
                    (_pocketBeamSince, _pocketBonded) = (D._now, _pocketBonded && by == _pocketMedic);
                (_pocketMedic, _pocketBeamAt, _pocketBeamPlace, _pocketBeamed, _pocketLookSince) = (by, D._now, D._self.Origin, true, new Tick(-1));
                _pocketBonded |= (D._now - _pocketBeamSince) * D._tick >= TFMedicPocket.BondSeconds;
                bool uber = (D._self.Conditions & ActorConditions.Invulnerable) != 0;
                _pocketPushing = uber || hud.Meter(TFMedigunMeters.HealerCharge, 0f) >= TFMedicPocket.ChargeReady;
                _pocketBeamedDecides++;
                _pocketPushDecides += _pocketPushing ? 1 : 0;
                return;
            }

            if (_pocketMedic != 0 && (!_pocketBonded || (D._now - _pocketBeamAt) * D._tick > TFMedicPocket.LatchSeconds || MedicDead()))
                (_pocketMedic, _pocketBonded) = (0, false);
        }

        private bool MedicDead() => (uint)_pocketMedic < (uint)D._memory.Board.Slots && D._memory.Board.Actor(_pocketMedic) is { Known: true, Dead: true };

        /// <summary>Where his Medic is: his memory's if seen within <see cref="TFMedicPocket.MedicSeenSeconds"/>, else where he stood under the beam.</summary>
        private AiVector MedicPlace()
        {
            MedicInView(out AiVector at);
            return at;
        }

        /// <summary>Whether his Medic was seen within <see cref="TFMedicPocket.MedicSeenSeconds"/>, and <paramref name="at"/> where he is (<see cref="MedicPlace"/>).</summary>
        private bool MedicInView(out AiVector at)
        {
            if ((uint)_pocketMedic < (uint)D._memory.Board.Slots && D._memory.Board.Actor(_pocketMedic) is { Known: true, Dead: false } a && a.EverSeen
                && (D._now - a.LastSeenTick) * D._tick <= TFMedicPocket.MedicSeenSeconds)
            {
                at = a.BelievedAt(D._graph);
                return true;
            }

            at = _pocketBeamPlace;
            return false;
        }

        /// <summary>The pocket's factor on root branch <paramref name="branch"/> (<see cref="TFMedicPocket.BranchFactor"/>).</summary>
        private float PocketWeigh(string branch)
        {
            PocketRead();
            return TFMedicPocket.BranchFactor(branch, _pocketBeamed, _pocketPushing);
        }

        /// <summary>The beam lost within the latch, the Medic alive: going back to him.</summary>
        private bool PocketReturns()
        {
            PocketRead();
            return _pocketMedic != 0 && !_pocketBeamed && !D.Carrying;
        }

        private float PocketPlaceUtility() => PocketReturns() ? TFMedicPocket.ReturnUtility : 0f;

        /// <summary>
        /// Back to his Medic: to where he is, or with him not in view to where he was beamed. Come to that place with the Medic still
        /// not in view, he looks about for him (<see cref="TFDecider.LookAbout"/>) for <see cref="TFMedicPocket.LookForSeconds"/>, and then
        /// lets him go (the latch is over: he plays as the stock Soldier until a beam is on him again).
        /// </summary>
        private bool GoPocketPlace()
        {
            if (!PocketReturns())
                return false;
            bool inView = MedicInView(out AiVector at);
            if (D._self.Origin.DistanceTo(at) > ArriveUnits || inView)
            {
                _pocketLookSince = new Tick(-1);
                _pocketReturnDecides++;
                if (D._self.Origin.DistanceTo(at) <= ArriveUnits)
                    D._move = MoveIntent.Hold;
                else
                    D.GoTo(at, MoveSpeed.Run);
                D._verdict = "back to my Medic";
                return true;
            }

            if (_pocketLookSince.Value < 0)
                _pocketLookSince = D._now;
            if ((D._now - _pocketLookSince) * D._tick >= TFMedicPocket.LookForSeconds)
            {
                (_pocketMedic, _pocketBonded, _pocketLookSince) = (0, false, new Tick(-1));
                _pocketLetGo++;
                return false;
            }

            _pocketLooks++;
            D._move = MoveIntent.Hold;
            D.LookAbout();
            D._verdict = "looking for my Medic";
            return true;
        }

        /// <summary>
        /// Whether <paramref name="plan"/> lands beyond the beam's reach of his Medic, bonded (the beam held
        /// <see cref="TFMedicPocket.BondSeconds"/>, on him or lost within the latch), as his route floor is (<see cref="PocketRouteFloor"/>):
        /// the book's jump for the stretch ahead, or a link of a route planned before the bond (his floor now plans none), told to the book
        /// as a refusal at its takeoff. A top-up's beam holds no jump (the Fable review of r5med4, finding 5: the floor let the planner route
        /// a link the takeoff then refused).
        /// </summary>
        public bool PocketHoldsJump(Jump.JumpPlan plan)
        {
            PocketRead();
            if (_pocketMedic == 0 || !_pocketBonded)
                return false;
            var touch = new AiVector(plan.Touch.X, plan.Touch.Y, plan.Touch.Z);
            if (!TFMedicPocket.LeavesTheMedic(touch, MedicPlace()))
                return false;
            _pocketJumpHolds++;
            D.Jumps?.LinkRefused(D._bot.Slot, D._now, D._goal, Jump.JumpLinkRefusal.Pocket);
            return true;
        }

        /// <summary>
        /// A life's end (<see cref="SoldierPlay.Died"/>): the latch on his Medic, the bond and the look are let go, and his route planner is
        /// told his own floor again, so his next life's first route may take blast links (the Fable review of r5med, finding 6: a Pocket
        /// who died under the beam left the 1000 floor in his slot through the death).
        /// </summary>
        private void PocketLifeEnded()
        {
            (_pocketMedic, _pocketBonded, _pocketBeamed, _pocketPushing, _pocketLookSince, _pocketReadAt) = (0, false, false, false, new Tick(-1), new Tick(-1));
            D.Jumps?.Floor(D._bot, JumpFloor);
        }

        /// <summary>
        /// The floor his route planner is told: <see cref="TFMedicPocket.NoLinkFloor"/> with a Medic bonded (the beam held
        /// <see cref="TFMedicPocket.BondSeconds"/>, on him or lost within the latch), else <paramref name="floor"/>: a top-up's beam does not
        /// shut his blast links.
        /// </summary>
        public float PocketRouteFloor(float floor)
        {
            PocketRead();
            return _pocketMedic != 0 && _pocketBonded ? TFMedicPocket.NoLinkFloor : floor;
        }

        /// <summary>An enemy within <see cref="TFMedicPocket.PeelReach"/> of his Medic is worth <see cref="TFMedicPocket.PeelBonus"/> more.</summary>
        private float PocketTargetBonus(KnownActor target)
        {
            PocketRead();
            if (_pocketMedic == 0 || target.BelievedAt(D._graph).DistanceTo(MedicPlace()) > TFMedicPocket.PeelReach)
                return 0f;
            _pocketPeels++;
            return TFMedicPocket.PeelBonus;
        }

        private void CountPocket(List<KeyValuePair<string, long>> into)
        {
            into.Add(new("soldier.pocket_beamed", _pocketBeamedDecides));
            into.Add(new("soldier.pocket_pushes", _pocketPushDecides));
            into.Add(new("soldier.pocket_returns", _pocketReturnDecides));
            into.Add(new("soldier.pocket_jump_holds", _pocketJumpHolds));
            into.Add(new("soldier.pocket_peels", _pocketPeels));
            into.Add(new("soldier.pocket_looks", _pocketLooks));
            into.Add(new("soldier.pocket_let_go", _pocketLetGo));
        }
    }
}
