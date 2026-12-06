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
    /// A Pocket under a Medic's beam does not rocket-jump 1,390 u from where the Medic beams him; off the beam he takes the same jump,
    /// as the stock Soldier does under a beam (the rule is the Pocket's).
    /// </summary>
    [Fact]
    public void ABeamedPocketDoesNotJumpAwayFromHisMedic()
    {
        int Jumps(string archetype, TFHud hud)
        {
            TFField f = SoldierAs(archetype, hud, new TFJumpAdvice());
            return Enumerable.Range(0, 20).Select(_ => f.Step(TFField.Self(new AiVector(300f, 256f, 0f), velocity: new AiVector(240f, 0f, 0f)), TFField.Ctf()))
                             .Count(i => f.BeginsJump(i));
        }

        Assert.Equal((0, 1, 1), (Jumps(TFMedicPocket.Archetype, SoldierHud(healer: MedicSlot)), Jumps(TFMedicPocket.Archetype, SoldierHud()),
                                 Jumps(TFSoldierClass.Stock, SoldierHud(healer: MedicSlot))));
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
