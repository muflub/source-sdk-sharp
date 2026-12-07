using SourceSharp.Ai.Server;
using SourceSharp.Ai.TF2.Knowledge;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using TF2.Server.Econ;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The Pocket (TFMedicPocket.cs): the Medic keeps one primary patient across decides and lives while he lives, answering others
/// around him; the Pocket Soldier under a Medic's beam is the pair's front. Each fact holds a control beside the rule.
/// </summary>
public sealed class TFMedicPocketTests
{
    private static readonly AiVector Mid = new(2048f, 256f, 0f);
    private static readonly ActorId Soldier = new(4, 0x4000_0001), Soldier2 = new(5, 0x4000_0001), Demo = new(6, 0x4000_0001),
                                    Heavy = new(7, 0x4000_0001), Enemy = new(9, 0x4000_0001), Enemy2 = new(10, 0x4000_0001);

    private static AiVector East(float d) => Mid + new AiVector(d, 0f, 0f);

    private static SelfState Medic(AiVector at) => TFMedicTests.Me(at);

    private static TFField MedicField(TFMateHealth[]? mates = null) => TFMedicTests.Field(TFMedicTests.Hud(mates: mates));

    private static long Counter(TFField f, string key) => f.Decider.ClassCounters().Single(c => c.Key == key).Value;

    // ------------------------------------------------------------------ the Medic's side

    /// <summary>
    /// The pocket is kept over a teammate of his rank much nearer: a Soldier taken at 400 u stays the patient when a Heavy (the same
    /// rank) stands 350 u nearer, where stock's pick alone (the pocket forgotten, out of the Medic's memory) takes the Heavy.
    /// </summary>
    [Fact]
    public void ThePocketIsKeptOverANearerTeammateOfHisRank()
    {
        TFField f = MedicField();
        f.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier, East(400f), TFClass.Soldier));
        IntentCommand kept = f.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier, East(450f), TFClass.Soldier),
                                         TFMedicTests.Mate(Heavy, East(-100f), TFClass.HeavyWeapons));
        Assert.Equal(Soldier, kept.Look.Actor);

        // The control: a Medic whose pocket is the Heavy's rank but who has never seen the Soldier takes the nearer of the two.
        TFField g = MedicField();
        IntentCommand c = g.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Heavy, East(-100f), TFClass.HeavyWeapons),
                                      TFMedicTests.Mate(Soldier, East(450f), TFClass.Soldier));
        Assert.Equal(Heavy, c.Look.Actor);
    }

    /// <summary>
    /// A pocket in sight beyond the beam's reach gives way for now to a teammate of his rank in reach and 300 u nearer: the Heavy 100 u
    /// off is beamed while the Soldier pocket stands 800 u off, and the Soldier is beamed again once back within reach; the pocket is
    /// not changed. A Heavy 200 u nearer than a pocket 500 u off does not take the beam.
    /// </summary>
    [Fact]
    public void APocketOutOfReachGivesWayForNowToATeammateInReach()
    {
        TFField f = MedicField();
        f.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier, East(300f), TFClass.Soldier));
        IntentCommand away = f.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier, East(800f), TFClass.Soldier),
                                         TFMedicTests.Mate(Heavy, East(-100f), TFClass.HeavyWeapons));
        IntentCommand back = f.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier, East(350f), TFClass.Soldier),
                                         TFMedicTests.Mate(Heavy, East(-100f), TFClass.HeavyWeapons));
        Assert.Equal((Heavy, Soldier, 1L), (away.Look.Actor, back.Look.Actor, Counter(f, "medic.pocket_changes")));

        TFField g = MedicField();
        g.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier, East(300f), TFClass.Soldier));
        g.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier, East(500f), TFClass.Soldier), TFMedicTests.Mate(Heavy, East(-300f), TFClass.HeavyWeapons));
        Assert.Equal("patient", g.Decider.Doing.Verdict);
        Assert.True(g.Decider.Doing.Goal.X > Mid.X, $"goal {g.Decider.Doing.Goal}");
    }

    /// <summary>
    /// The beam's hysteresis (the Fable review's C4): a pocket the HUD shows beamed is held to the beam's 540 u stick reach, so at 500 u he
    /// keeps the beam over a Heavy 100 u off (stock's tolerance alone would switch: 400 u nearer); the control is
    /// <see cref="APocketGivenWayIsTakenBackOnlyWithinTheConnectReach"/>.
    /// </summary>
    [Fact]
    public void ATakenPocketIsHeldToTheBeamsStickReach()
    {
        TFField f = TFMedicTests.Field(TFMedicTests.Hud(beam: Soldier.Slot));
        f.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier, East(300f), TFClass.Soldier));
        IntentCommand held = f.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier, East(500f), TFClass.Soldier),
                                         TFMedicTests.Mate(Heavy, East(-100f), TFClass.HeavyWeapons));
        Assert.Equal(Soldier, held.Look.Actor);
    }

    /// <summary>
    /// The stick reach's control: the pocket 800 u off gives way to a Heavy 100 u off, the HUD then beaming the Heavy; back at 500 u,
    /// unbeamed, the pocket is held to the 450 u connect reach and not taken back.
    /// </summary>
    [Fact]
    public void APocketGivenWayIsTakenBackOnlyWithinTheConnectReach()
    {
        TFField g = TFMedicTests.Field(TFMedicTests.Hud(beam: Soldier.Slot));
        g.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier, East(300f), TFClass.Soldier));
        g.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier, East(800f), TFClass.Soldier), TFMedicTests.Mate(Heavy, East(-100f), TFClass.HeavyWeapons));
        g.Hud = TFMedicTests.Hud(beam: Heavy.Slot);
        IntentCommand notBack = g.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier, East(500f), TFClass.Soldier),
                                            TFMedicTests.Mate(Heavy, East(-100f), TFClass.HeavyWeapons));
        Assert.Equal(Heavy, notBack.Look.Actor);
    }

    /// <summary>
    /// The stick reach is the connected beam's (docs/todo.md's r5med row: it keyed on the chosen patient): a pocket chosen but not
    /// beamed (the HUD's beam on nobody) at 500 u gives way, as any pocket beyond the 450 u connect reach does, to a Heavy 100 u off;
    /// the same pocket the HUD shows beamed keeps it (<see cref="ATakenPocketIsHeldToTheBeamsStickReach"/>).
    /// </summary>
    [Fact]
    public void AnUnbeamedPocketIsNotHeldToTheStickReach()
    {
        Assert.Equal((Heavy, Soldier), (Beamed(0), Beamed(Soldier.Slot)));

        static ActorId Beamed(int beam)
        {
            TFField f = TFMedicTests.Field(TFMedicTests.Hud(beam: beam));
            f.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier, East(300f), TFClass.Soldier));
            return f.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier, East(500f), TFClass.Soldier),
                               TFMedicTests.Mate(Heavy, East(-100f), TFClass.HeavyWeapons)).Look.Actor;
        }
    }

    /// <summary>A better rank in sight within stock's 750 u takes the pocket's place (SelectPreferred): a Demoman pocket gives way to a Heavy 500 u off.</summary>
    [Fact]
    public void ABetterRankNearTakesThePocketsPlace()
    {
        TFField f = MedicField();
        f.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Demo, East(150f), TFClass.Demoman));
        IntentCommand i = f.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Demo, East(150f), TFClass.Demoman),
                                      TFMedicTests.Mate(Heavy, East(-500f), TFClass.HeavyWeapons));
        Assert.Equal(Heavy, i.Look.Actor);
        Assert.Equal(2L, Counter(f, "medic.pocket_changes"));
    }

    /// <summary>
    /// After the Medic's own death and respawn the living pocket is gone back to, his place shown by the respawn glow 1,500 u off, over
    /// another Soldier in sight 700 u off, beyond the beam; the control, a Medic with no pocket, goes to the Soldier in sight. The new life
    /// is counted.
    /// </summary>
    [Fact]
    public void AfterARespawnTheMedicGoesBackToHisLivingPocket()
    {
        AiVector there = East(1500f);
        TFField f = MedicField();
        f.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier, East(300f), TFClass.Soldier));
        f.StepDrawn(Medic(Mid) with { Flags = SelfFlags.None, Health = 0 }, TFField.Ctf());
        f.Hud = TFMedicTests.Hud(mates: [new TFMateHealth(Soldier.Slot, -1, -1, TFMateSeen.Glowing, there)]);
        f.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier2, East(-700f), TFClass.Soldier));
        Assert.Equal("patient", f.Decider.Doing.Verdict);
        Assert.True(f.Decider.Doing.Goal.DistanceTo(there) < 64f, $"goal {f.Decider.Doing.Goal}");
        Assert.Equal(1L, Counter(f, "medic.pocket_lives"));

        TFField g = MedicField([new TFMateHealth(Soldier.Slot, -1, -1, TFMateSeen.Glowing, there)]);
        g.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier2, East(-700f), TFClass.Soldier));
        Assert.True(g.Decider.Doing.Goal.X < Mid.X, $"control goal {g.Decider.Doing.Goal}");
    }

    /// <summary>A pocket the kill feed shows dead is let go: the Medic takes the Soldier in sight, and the death is counted; the control, alive, is kept.</summary>
    [Fact]
    public void APocketWhoDiedIsLetGo()
    {
        (ActorId Beamed, long Deaths) Run(bool dies)
        {
            TFField f = MedicField();
            f.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier, East(300f), TFClass.Soldier));
            ActorId row = f.Memory.Board.Actor(Soldier.Slot).Id;
            f.StepHearing(Medic(Mid), TFField.Ctf(), dies ? [AiEvent.KillFeed(f.Bot, new Tick(f.Tick + 1), row, Enemy)] : [],
                          TFMedicTests.Mate(Soldier2, East(-250f), TFClass.Soldier));
            IntentCommand i = f.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier2, East(-250f), TFClass.Soldier));
            return (i.Look.Actor, Counter(f, "medic.pocket_deaths"));
        }

        Assert.Equal((Soldier2, 1L), Run(dies: true));
        Assert.Equal(0L, Run(dies: false).Deaths);
    }

    /// <summary>
    /// A pocket who died and is outlined again by the Medic's respawn glow (respawned, not yet seen: the feed's mark stands) is one death
    /// and one new pick, not a release and a pick every decide.
    /// </summary>
    [Fact]
    public void AGlowingPocketTheFeedShowedDeadIsReleasedOnce()
    {
        TFField f = MedicField();
        f.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier, East(300f), TFClass.Soldier));
        ActorId row = f.Memory.Board.Actor(Soldier.Slot).Id;
        f.StepHearing(Medic(Mid), TFField.Ctf(), [AiEvent.KillFeed(f.Bot, new Tick(f.Tick + 1), row, Enemy)]);
        f.Hud = TFMedicTests.Hud(mates: [new TFMateHealth(Soldier.Slot, -1, -1, TFMateSeen.Glowing, East(1500f))]);
        for (int k = 0; k < 4; k++)
            f.StepDrawn(Medic(Mid), TFField.Ctf());
        Assert.Equal((1L, 2L), (Counter(f, "medic.pocket_deaths"), Counter(f, "medic.pocket_changes")));
        Assert.Equal("patient", f.Decider.Doing.Verdict);
    }

    /// <summary>
    /// A teammate's call is answered over the pocket, and the beam goes back to the pocket once the caller's panel shows him whole: the
    /// pocket is not changed by the call.
    /// </summary>
    [Fact]
    public void ACallIsAnsweredAndTheBeamGoesBackToThePocket()
    {
        var sniper = new ActorId(8, 0x4000_0001);
        TFField f = MedicField();
        f.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier, East(300f), TFClass.Soldier));
        IntentCommand called = f.StepHearing(Medic(Mid), TFField.Ctf(), [TFMedicTests.MedicCall(sniper, East(-200f), f.Tick + 1)],
                                             TFMedicTests.Mate(Soldier, East(300f), TFClass.Soldier), TFMedicTests.Mate(sniper, East(-200f), TFClass.Sniper));
        Assert.Equal(sniper, called.Look.Actor);
        f.Hud = TFMedicTests.Hud(beam: sniper.Slot, mates: [TFMedicTests.Panel(sniper, 125, 125, East(-200f))]);
        // The panel is read after the pick: one decide shows the caller whole, the next goes back.
        f.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier, East(300f), TFClass.Soldier), TFMedicTests.Mate(sniper, East(-200f), TFClass.Sniper));
        IntentCommand back = f.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier, East(300f), TFClass.Soldier),
                                         TFMedicTests.Mate(sniper, East(-200f), TFClass.Sniper));
        Assert.Equal(Soldier, back.Look.Actor);
        Assert.Equal(1L, Counter(f, "medic.pocket_changes"));
    }

    /// <summary>
    /// The review's C3, ruled as stock: a charge ready on a caller who is a good Über target stays on him (SelectPatient,
    /// tf_bot_medic_heal.cpp:266-269: "don't change targets if we're ready to uber and we have a good target"), so a caller who called and
    /// is whole keeps the beam over the pocket with the bar full: a Demoman, whom stock's ranks put below the Soldier pocket. The controls:
    /// the same Demoman with the bar at half, and a Sniper caller (no good Über target) with the bar full, give the beam back to the pocket.
    /// </summary>
    [Fact]
    public void AChargeReadyOnAGoodUberTargetCallerStaysOnHim()
    {
        ActorId BeamAfterTheCall(TFClass callerClass, float charge)
        {
            var caller = new ActorId(8, 0x4000_0001);
            TFField f = MedicField();
            f.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier, East(300f), TFClass.Soldier));
            f.StepHearing(Medic(Mid), TFField.Ctf(), [TFMedicTests.MedicCall(caller, East(-200f), f.Tick + 1)],
                          TFMedicTests.Mate(Soldier, East(300f), TFClass.Soldier), TFMedicTests.Mate(caller, East(-200f), callerClass));
            f.Hud = TFMedicTests.Hud(charge: charge, beam: caller.Slot, mates: [TFMedicTests.Panel(caller, 175, 175, East(-200f))]);
            // Past the call's second, so the heard call is not answered again (the decides come every DecideSchedule.Period ticks).
            IntentCommand last = default;
            for (int k = 0; k < 20; k++)
                last = f.StepDrawn(Medic(Mid), TFField.Ctf(), TFMedicTests.Mate(Soldier, East(300f), TFClass.Soldier), TFMedicTests.Mate(caller, East(-200f), callerClass));
            return last.Look.Actor;
        }

        var callerId = new ActorId(8, 0x4000_0001);
        Assert.Equal(callerId, BeamAfterTheCall(TFClass.Demoman, 1f));
        Assert.Equal(Soldier, BeamAfterTheCall(TFClass.Demoman, 0.5f));
        Assert.Equal(Soldier, BeamAfterTheCall(TFClass.Sniper, 1f));
    }

    /// <summary>
    /// Stock's another-Medic rule (tf_bot_medic_heal.cpp:110-127): a teammate another player's beam is on gives way, as the current pick
    /// (a Soldier 100 u off under another beam loses to a Heavy 300 u off) and as a contender (a Soldier 100 u off under another beam does
    /// not take the beam from a Heavy 500 u off, where 400 u nearer would); and a pocket another beam comes onto gives way to the Heavy.
    /// The controls, with no other beam: the Soldier both times, and the pocket kept.
    /// </summary>
    [Fact]
    public void ATeammateAnotherMedicHealsIsPassedOver()
    {
        ActorFacts Sol(float at, bool other) => TFMedicTests.Mate(Soldier, East(at), TFClass.Soldier,
                                                                   other ? ActorConditions.Healed | ActorConditions.HealedByAnother : ActorConditions.None);
        ActorFacts Hvy(float at) => TFMedicTests.Mate(Heavy, East(-at), TFClass.HeavyWeapons);
        ActorId First(params ActorFacts[] seen) => MedicField().StepDrawn(Medic(Mid), TFField.Ctf(), seen).Look.Actor;

        Assert.Equal((Heavy, Soldier), (First(Sol(100f, true), Hvy(300f)), First(Sol(100f, false), Hvy(300f))));
        Assert.Equal((Heavy, Soldier), (First(Hvy(500f), Sol(100f, true)), First(Hvy(500f), Sol(100f, false))));

        ActorId PocketAfter(bool other)
        {
            TFField f = MedicField();
            f.StepDrawn(Medic(Mid), TFField.Ctf(), Sol(200f, false));
            return f.StepDrawn(Medic(Mid), TFField.Ctf(), Sol(200f, other), Hvy(300f)).Look.Actor;
        }

        Assert.Equal((Heavy, Soldier), (PocketAfter(true), PocketAfter(false)));
    }

    // ------------------------------------------------------------------ the Soldier's side

    private static TFKitItem Item(TFLoadoutSlot slot, int defindex, string itemClass, int kind) => new(slot, defindex, itemClass, kind, []);

    private const int MedicSlot = 3;

    /// <summary>The stock kit, and the healer his HUD shows (<paramref name="healer"/>, 0 for none) with that Medic's charge.</summary>
    private static TFHud SoldierHud(int healer = 0, float charge = 0f)
        => new([Item(TFLoadoutSlot.Primary, 18, "tf_weapon_rocketlauncher", TFField.Launcher), Item(TFLoadoutSlot.Secondary, 10, "tf_weapon_shotgun", TFField.Shotgun),
                Item(TFLoadoutSlot.Melee, 6, "tf_weapon_shovel", TFField.Shovel)],
               healer > 0 ? [new TFMeter(TFMedigunMeters.HealedBy, healer), new TFMeter(TFMedigunMeters.HealerCharge, charge)] : [], []);

    /// <summary>The first seed whose draw is <paramref name="archetype"/>; 1 for a pin-only one (weight 0: the Pocket), which <see cref="SoldierAs"/> pins.</summary>
    private static ulong SeedOf(string archetype)
        => TFSoldierClass.Archetypes().Named(archetype) is not { Weight: > 0f }
            ? 1UL
            : (ulong)Enumerable.Range(1, 5000).First(s => TFSoldierClass.Archetypes().Draw((ulong)s)!.Name == archetype);

    /// <summary>The field with a Soldier playing <paramref name="archetype"/>: drawn by its seed, or pinned as <c>ai_bot_add ... archetype=</c> does.</summary>
    private static TFField SoldierAs(string archetype, TFHud hud, SourceSharp.Ai.TF2.Jump.IJumpAdvisor? jumps = null)
    {
        bool pinned = TFSoldierClass.Archetypes().Named(archetype) is not { Weight: > 0f };
        return new TFField(seed: SeedOf(archetype), jumps: jumps, tune: p => p with { GlanceRate = 0f },
                           pin: pinned ? (TFClass.Soldier, archetype) : null) { Hud = hud };
    }

    /// <summary>The Pocket is pin-only until a controlled measure (coordinator, 2026-11-27): no seed draws him; he carries the stock Soldier's kit.</summary>
    [Fact]
    public void ThePocketIsPinOnlyWithTheStockKit()
    {
        TFArchetypeTable table = TFSoldierClass.Archetypes();
        TFArchetype pocket = table.Named(TFMedicPocket.Archetype)!;
        for (ulong seed = 1; seed <= 2000; seed++)
            Assert.NotEqual(TFMedicPocket.Archetype, table.Draw(seed)?.Name);
        foreach (TFLoadoutSlot slot in new[] { TFLoadoutSlot.Primary, TFLoadoutSlot.Secondary, TFLoadoutSlot.Melee })
            Assert.Equal(table.Named(TFSoldierClass.Stock)!.Prefer(slot).ToArray(), pocket.Prefer(slot).ToArray());
    }

    /// <summary>A Pocket at 37 % health under a Medic's beam does not leave for a health pack; off the beam he does, as the stock Soldier.</summary>
    [Fact]
    public void ABeamedPocketDoesNotLeaveForHealth()
    {
        string BranchAt(TFHud hud)
        {
            TFField f = SoldierAs(TFMedicPocket.Archetype, hud);
            f.Step(TFField.Self(Mid, health: 75), TFField.Ctf());
            return f.Branch;
        }

        Assert.NotEqual(TFDecider.Survive, BranchAt(SoldierHud(healer: MedicSlot)));
        Assert.Equal(TFDecider.Survive, BranchAt(SoldierHud()));
    }

    /// <summary>
    /// A Pocket under a Medic's beam (held 4 s first, standing back at x = 100: bonded) does not rocket-jump 1,390 u from where the Medic
    /// beams him; off the beam he takes the same jump, as the stock Soldier does under a beam (the rule is the Pocket's).
    /// </summary>
    [Fact]
    public void ABeamedPocketDoesNotJumpAwayFromHisMedic()
    {
        int Jumps(string archetype, TFHud hud)
        {
            TFField f = SoldierAs(archetype, hud, new TFJumpAdvice());
            int start = f.Tick;
            do
                f.Step(TFField.Self(new AiVector(100f, 256f, 0f)), TFField.Ctf());
            while ((f.Tick - start) * 0.015f < 4f);
            return Enumerable.Range(0, 20).Select(_ => f.Step(TFField.Self(new AiVector(300f, 256f, 0f), velocity: new AiVector(240f, 0f, 0f)), TFField.Ctf()))
                             .Count(i => f.BeginsJump(i));
        }

        Assert.Equal((0, 1, 1), (Jumps(TFMedicPocket.Archetype, SoldierHud(healer: MedicSlot)), Jumps(TFMedicPocket.Archetype, SoldierHud()),
                                 Jumps(TFSoldierClass.Stock, SoldierHud(healer: MedicSlot))));
    }

    /// <summary>
    /// The jump hold is the bonded Pocket's, as his route floor is (the Fable review of r5med4, finding 5): under a beam of under a second
    /// (a top-up, under <see cref="TFMedicPocket.BondSeconds"/>) the Pocket takes the book's jump 1,390 u from where he is beamed, and the
    /// takeoff refuses nothing for the Pocket.
    /// </summary>
    [Fact]
    public void ATopUpsBeamHoldsNoJump()
    {
        var ear = new RouteEar();
        TFField f = SoldierAs(TFMedicPocket.Archetype, SoldierHud(healer: MedicSlot), ear);
        int start = f.Tick, jumps = 0;
        do
            jumps += f.BeginsJump(f.Step(TFField.Self(new AiVector(300f, 256f, 0f), velocity: new AiVector(240f, 0f, 0f)), TFField.Ctf())) ? 1 : 0;
        while ((f.Tick - start) * 0.015f < 1f);
        Assert.Equal((true, 0), (jumps > 0, ear.Refused.Count(r => r == SourceSharp.Ai.TF2.Jump.JumpLinkRefusal.Pocket)));
    }

    /// <summary>What the tree tells the route of its jumps: the floor it last said, and its refusals at a takeoff; the book's one plan east.</summary>
    private sealed class RouteEar : SourceSharp.Ai.TF2.Jump.IJumpAdvisor
    {
        public float Floor { get; private set; } = -1f;

        public List<SourceSharp.Ai.TF2.Jump.JumpLinkRefusal> Refused { get; } = [];

        public SourceSharp.Ai.TF2.Jump.JumpPlan? Advise(in SourceSharp.Ai.TF2.Jump.JumpStretchAsk ask) => TFJumpAdvice.Plan();

        void SourceSharp.Ai.TF2.Jump.IJumpAdvisor.Floor(ActorId bot, float floor) => Floor = floor;

        void SourceSharp.Ai.TF2.Jump.IJumpAdvisor.LinkRefused(int slot, Tick tick, AiVector goal, SourceSharp.Ai.TF2.Jump.JumpLinkRefusal why) => Refused.Add(why);
    }

    /// <summary>
    /// The Pocket's jump hold tells the route (the Fable review's C2): beamed 4 s standing back (bonded), then on his way, he tells his route planner a floor no blast link
    /// passes (<see cref="TFMedicPocket.NoLinkFloor"/>), and the book's jump he holds back is a refusal for the Pocket at its takeoff. Off the
    /// beam, and the stock Soldier under the same beam, tell the Soldier's floor (90) and refuse nothing for the Pocket.
    /// </summary>
    [Fact]
    public void ABeamedPocketTellsHisRouteNoBlastLink()
    {
        (float Floor, int Pocket) Run(string archetype, TFHud hud)
        {
            var ear = new RouteEar();
            TFField f = SoldierAs(archetype, hud, ear);
            int start = f.Tick;
            do
                f.Step(TFField.Self(new AiVector(100f, 256f, 0f)), TFField.Ctf());
            while ((f.Tick - start) * 0.015f < 4f);
            for (int k = 0; k < 20; k++)
                f.Step(TFField.Self(new AiVector(300f, 256f, 0f), velocity: new AiVector(240f, 0f, 0f)), TFField.Ctf());
            return (ear.Floor, ear.Refused.Count(r => r == SourceSharp.Ai.TF2.Jump.JumpLinkRefusal.Pocket));
        }

        (float floor, int refused) = Run(TFMedicPocket.Archetype, SoldierHud(healer: MedicSlot));
        Assert.Equal(TFMedicPocket.NoLinkFloor, floor);
        Assert.True(refused > 0, "the held jump is told");
        Assert.Equal((TFDecider.RocketJumpHealthFloor, 0), Run(TFMedicPocket.Archetype, SoldierHud()));
        Assert.Equal((TFDecider.RocketJumpHealthFloor, 0), Run(TFSoldierClass.Stock, SoldierHud(healer: MedicSlot)));
    }

    /// <summary>
    /// The no-link floor is the bonded Pocket's (docs/todo.md's r5med row: it acted on any beam): a beam of a moment (1 s, a top-up, under
    /// <see cref="TFMedicPocket.BondSeconds"/>) leaves his route the Soldier's own floor; held 4 s, the floor plans no blast link.
    /// </summary>
    [Fact]
    public void OnlyABondedPocketTellsHisRouteNoBlastLink()
    {
        Assert.Equal((TFDecider.RocketJumpHealthFloor, TFMedicPocket.NoLinkFloor), (FloorAfter(1f), FloorAfter(4f)));

        static float FloorAfter(float seconds)
        {
            var ear = new RouteEar();
            TFField f = SoldierAs(TFMedicPocket.Archetype, SoldierHud(healer: MedicSlot), ear);
            int start = f.Tick;
            do
                f.Step(TFField.Self(Mid), TFField.Ctf());
            while ((f.Tick - start) * 0.015f < seconds);
            return ear.Floor;
        }
    }

    /// <summary>
    /// A Pocket who dies under the beam tells his route his own floor at his death (the Fable review of r5med, finding 6), not the 1000
    /// that plans no link, and his next life does not go back to that Medic. The control: beamed and alive, he tells 1000.
    /// </summary>
    [Fact]
    public void APocketWhoDiesTellsHisRouteHisOwnFloor()
    {
        var ear = new RouteEar();
        TFField f = SoldierAs(TFMedicPocket.Archetype, SoldierHud(healer: MedicSlot), ear);
        int start = f.Tick;
        do
            f.Step(TFField.Self(Mid), TFField.Ctf());
        while ((f.Tick - start) * 0.015f < 4f);
        Assert.Equal(TFMedicPocket.NoLinkFloor, ear.Floor);
        f.Hud = SoldierHud();
        f.Step(TFField.Self(Mid) with { Flags = SelfFlags.None }, TFField.Ctf());
        Assert.Equal(TFDecider.RocketJumpHealthFloor, ear.Floor);
        for (int k = 0; k < 10; k++)
            f.Step(TFField.Self(East(700f)), null);
        Assert.NotEqual("back to my Medic", f.Decider.Doing.Verdict);
    }

    /// <summary>
    /// A beam held 4 s lost, the Pocket goes back to where his Medic beamed him; the stock Soldier, the same beam lost, does not; nor
    /// does the Pocket after a beam of a moment (a top-up: the Medic is not his).
    /// </summary>
    [Fact]
    public void ALostBeamTakesThePocketBackToHisMedic()
    {
        (string Verdict, AiVector Goal) Run(string archetype, float beamSeconds = 4f)
        {
            TFField f = SoldierAs(archetype, SoldierHud(healer: MedicSlot));
            int start = f.Tick;
            do
                f.Step(TFField.Self(Mid), null);
            while ((f.Tick - start) * 0.015f < beamSeconds);
            f.Hud = SoldierHud();
            // Past the first decide's branch commitment (a second), well inside the latch (5 s).
            for (int k = 0; k < 20 && f.Decider.Doing.Verdict != "back to my Medic"; k++)
                f.Step(TFField.Self(East(700f)), null);
            return (f.Decider.Doing.Verdict, f.Decider.Doing.Goal);
        }

        (string verdict, AiVector goal) = Run(TFMedicPocket.Archetype);
        Assert.Equal("back to my Medic", verdict);
        Assert.True(goal.DistanceTo(Mid) < 64f, $"goal {goal}");
        Assert.NotEqual("back to my Medic", Run(TFSoldierClass.Stock).Verdict);
        Assert.NotEqual("back to my Medic", Run(TFMedicPocket.Archetype, beamSeconds: 0f).Verdict);
    }

    /// <summary>
    /// A beam held 4 s lost with the Medic never in view, the Pocket at the place he was beamed does not stand there for the latch: he
    /// looks about for the Medic (a point turning round him, not along his path) and after a whole turn lets him go, once. The control:
    /// the Medic in view 60 u off (within the arrival's reach, so at the same place), he holds by him and does not let go.
    /// </summary>
    [Fact]
    public void APocketWithHisMedicOutOfViewLooksForHimThenLetsGo()
    {
        var medic = new ActorId(MedicSlot, 0x4000_0001);
        (List<string> Verdicts, long LetGo, bool TurnedAbout) Run(bool medicInView)
        {
            TFField f = SoldierAs(TFMedicPocket.Archetype, SoldierHud(healer: MedicSlot));
            ActorFacts[] seen = medicInView ? [TFMedicTests.Mate(medic, East(-60f), TFClass.Medic)] : [];
            int start = f.Tick;
            do
                f.StepDrawn(TFField.Self(Mid), null, seen);
            while ((f.Tick - start) * 0.015f < 4f);
            f.Hud = SoldierHud();
            var verdicts = new List<string>();
            var looks = new HashSet<(int, int)>();
            start = f.Tick;
            while ((f.Tick - start) * 0.015f < 4.8f)
            {
                IntentCommand i = f.StepDrawn(TFField.Self(Mid), null, seen);
                verdicts.Add(f.Decider.Doing.Verdict);
                if (f.Decider.Doing.Verdict == "looking for my Medic" && i.Look.Kind == LookKind.Point)
                    looks.Add(((int)MathF.Round(i.Look.Point.X), (int)MathF.Round(i.Look.Point.Y)));
            }

            return (verdicts, Counter(f, "soldier.pocket_let_go"), looks.Count >= 3);
        }

        (List<string> lost, long letGo, bool turned) = Run(medicInView: false);
        Assert.Contains("looking for my Medic", lost);
        Assert.True(turned, "the look turned about");
        Assert.Equal(1L, letGo);
        Assert.NotEqual("looking for my Medic", lost[^1]);
        Assert.NotEqual("back to my Medic", lost[^1]);

        (List<string> found, long foundLetGo, _) = Run(medicInView: true);
        Assert.Contains("back to my Medic", found);
        Assert.DoesNotContain("looking for my Medic", found);
        Assert.Equal(0L, foundLetGo);
    }

    /// <summary>
    /// The push's HUD read (the review's §3): beamed with his healer's charge full on his HUD, the Pocket counts push decides; beamed
    /// with the charge at half, none.
    /// </summary>
    [Fact]
    public void TheHealersFullChargeOnHisHudIsAPush()
    {
        long Pushes(float charge)
        {
            TFField f = SoldierAs(TFMedicPocket.Archetype, SoldierHud(healer: MedicSlot, charge: charge));
            for (int k = 0; k < 10; k++)
                f.Step(TFField.Self(Mid), TFField.Ctf());
            return Counter(f, "soldier.pocket_pushes");
        }

        Assert.True(Pushes(1f) > 0, "a full charge pushes");
        Assert.Equal(0L, Pushes(0.5f));
    }

    /// <summary>
    /// The latch's end (the review's §3): a beam held 4 s lost, the Pocket 700 u from where he was beamed goes back while the latch's
    /// 5 s last, and not after them.
    /// </summary>
    [Fact]
    public void TheReturnEndsWithTheLatch()
    {
        TFField f = SoldierAs(TFMedicPocket.Archetype, SoldierHud(healer: MedicSlot));
        int start = f.Tick;
        do
            f.Step(TFField.Self(Mid), null);
        while ((f.Tick - start) * 0.015f < 4f);
        f.Hud = SoldierHud();
        var early = new List<string>();
        var late = new List<string>();
        start = f.Tick;
        while ((f.Tick - start) * 0.015f < 7f)
        {
            f.Step(TFField.Self(East(700f)), null);
            float t = (f.Tick - start) * 0.015f;
            (t < 4.5f ? early : late).Add(f.Decider.Doing.Verdict);
        }

        Assert.Contains("back to my Medic", early);
        Assert.DoesNotContain("back to my Medic", late.Skip(late.Count / 2));
    }

    /// <summary>
    /// The dead Medic's release (the review's §3): a beam held 4 s lost and his Medic then killed in the feed, the Pocket does not go back
    /// to him; the control, the same loss with no death, goes back.
    /// </summary>
    [Fact]
    public void ADeadMedicIsNotGoneBackTo()
    {
        var medic = new ActorId(MedicSlot, 0x4000_0001);
        bool GoesBack(bool medicDies)
        {
            TFField f = SoldierAs(TFMedicPocket.Archetype, SoldierHud(healer: MedicSlot));
            int start = f.Tick;
            do
                f.StepDrawn(TFField.Self(Mid), null, TFMedicTests.Mate(medic, East(-60f), TFClass.Medic));
            while ((f.Tick - start) * 0.015f < 4f);
            f.Hud = SoldierHud();
            if (medicDies)
                f.StepHearing(TFField.Self(East(700f)), null, [AiEvent.KillFeed(f.Bot, new Tick(f.Tick + 1), f.Memory.Board.Actor(MedicSlot).Id, Enemy)]);
            for (int k = 0; k < 20; k++)
            {
                f.Step(TFField.Self(East(700f)), null);
                if (f.Decider.Doing.Verdict == "back to my Medic")
                    return true;
            }

            return false;
        }

        Assert.Equal((false, true), (GoesBack(medicDies: true), GoesBack(medicDies: false)));
    }

    /// <summary>
    /// The Pocket peels for his Medic: of two Soldiers in sight, the one 300 u from the Medic he last saw is his target over one a
    /// little nearer to him; the stock Soldier, beamed the same, takes the nearer.
    /// </summary>
    [Fact]
    public void ThePocketPeelsForHisMedic()
    {
        var medic = new ActorId(MedicSlot, 0x4000_0001);
        ActorId TargetOf(string archetype)
        {
            TFField f = SoldierAs(archetype, SoldierHud(healer: MedicSlot));
            IntentCommand i = f.StepDrawn(TFField.Self(Mid), TFField.Ctf(),
                                          TFMedicTests.Mate(medic, East(-300f), TFClass.Medic),
                                          new ActorFacts(Enemy, East(700f), AiVector.Zero, TFField.Launcher, ActorActivity.None, 1f, TFField.Blue, Class: (int)TFClass.Soldier),
                                          new ActorFacts(Enemy2, East(-750f), AiVector.Zero, TFField.Launcher, ActorActivity.None, 1f, TFField.Blue,
                                                         Class: (int)TFClass.Soldier));
            return f.Decider.Doing.Target;
        }

        Assert.Equal(Enemy2, TargetOf(TFMedicPocket.Archetype));
        Assert.Equal(Enemy, TargetOf(TFSoldierClass.Stock));
    }

    /// <summary>The push: under the beam with the Medic's charge ready (or the Über on him) the objective's branches weigh more and Survive nothing; off it, as the stock Soldier.</summary>
    [Fact]
    public void TheChargeReadyPushesTheObjective()
    {
        Assert.Equal((TFMedicPocket.PushFactor, 1f, 1f), (TFMedicPocket.BranchFactor(TFDecider.Course, beamed: true, pushing: true),
                                                           TFMedicPocket.BranchFactor(TFDecider.Course, beamed: true, pushing: false),
                                                           TFMedicPocket.BranchFactor(TFDecider.Course, beamed: false, pushing: true)));
        Assert.Equal((0f, TFMedicPocket.SurviveFactor), (TFMedicPocket.BranchFactor(TFDecider.Survive, beamed: true, pushing: true),
                                                         TFMedicPocket.BranchFactor(TFDecider.Survive, beamed: true, pushing: false)));
    }
}
