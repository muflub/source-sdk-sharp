using SourceSharp.Ai.TF2.Knowledge;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using TF2.Server.Econ;
using TF2.Shared;
using Xunit;
using static SourceSharp.Ai.Tests.TF2.TFPyroTests;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The Pybro (round 2 §5): a Pyro keeping a teammate Engineer's nest. Back to it past 400 u, by it with nothing in sight,
/// a flame puff at a teammate near it once each 10 s (the Spy check), the Homewrecker on a sapper.
/// </summary>
public sealed class TFPyroPybroTests
{
    private const int SentryId = 70;
    private const int Homewrecker = 53;

    private static readonly ActorId Engineer = new(6, 0x4000_0001);

    private static TFHud PybroKit(bool homewrecker = true)
        => new([Item(TFLoadoutSlot.Primary, 21, TFPyroClass.FlamethrowerClass, Flamer), Item(TFLoadoutSlot.Secondary, 12, "tf_weapon_shotgun", PyroShotgun),
                homewrecker
                    ? Item(TFLoadoutSlot.Melee, 153, "tf_weapon_fireaxe", Homewrecker, new TFOwnKitAttribute("set_dmg_apply_to_sapper", 1f))
                    : Item(TFLoadoutSlot.Melee, 2, "tf_weapon_fireaxe", Axe)], [], []);

    private static readonly WeaponKnowledge PybroWeapons = new([
        .. Weapons.All,
        new WeaponFacts(Homewrecker, "tf_weapon_fireaxe", 0, 0.8f, 0f, false, false, 0f),
    ]);

    private static TFField Pybro(string archetype = TFPyroClass.Pybro, bool homewrecker = true)
        => new(seed: SeedOf(archetype), weapons: PybroWeapons, tune: Never) { Hud = PybroKit(homewrecker) };

    private static ThingFacts Sentry(AiVector at, bool sapped = false)
        => new(SentryId, ThingKind.Building, (int)TFThingType.Sentry, at, default, TFField.Red, Engineer.Slot, 1,
               Flags: sapped ? (int)TFBuildingFlags.Sapped : 0);

    private static long Counter(TFField f, string name) => f.Decider.ClassCounters().Where(c => c.Key == name).Sum(c => c.Value);

    private static IntentCommand Steps(TFField f, int decides, SelfState self, ThingFacts[] things, ObjectiveKnowledge? objectives = null, params ActorFacts[] sighted)
    {
        IntentCommand last = default;
        for (int n = 0; n < decides; n++)
            last = f.StepSeeing(self, objectives, things, null, sighted);
        return last;
    }

    [Fact]
    public void ThePybroGoesBackToANestPastTheLeash()
    {
        TFField f = Pybro();
        Steps(f, 5, Pyro(Mid), [Sentry(Mid + new AiVector(800f, 0f, 0f))], TFField.Ctf());
        Assert.Equal("back to the nest", f.Decider.Doing.Verdict);
    }

    /// <summary>By its nest with nothing in sight, the objectives let go (CTF's fetch and defend weigh 0.3 while it keeps one).</summary>
    [Fact]
    public void ThePybroStandsByItsNestWithNothingInSight()
    {
        TFField f = Pybro();
        Steps(f, 5, Pyro(Mid), [Sentry(Mid + new AiVector(200f, 0f, 0f))], TFField.Ctf());
        Assert.Equal("by the nest", f.Decider.Doing.Verdict);
    }

    /// <summary>By the nest with nothing in sight it watches the sentry's middle, where a Spy's sapper sits (not the path's look).</summary>
    [Fact]
    public void ByTheNestWithNothingInSightThePybroWatchesTheNest()
    {
        TFField f = Pybro();
        AiVector sentry = Mid + new AiVector(200f, 0f, 0f);
        IntentCommand last = Steps(f, 5, Pyro(Mid), [Sentry(sentry)], TFField.Ctf());
        Assert.Equal("by the nest", f.Decider.Doing.Verdict);
        Assert.Equal(LookKind.Watch, last.Look.Kind);
        Assert.True(last.Look.Point.DistanceTo(sentry + new AiVector(0f, 0f, 24f)) < 1f, $"watched {last.Look.Point}");
    }

    /// <summary>A sapper seen a moment ago still draws the Pybro while the building is out of view (the decider's 3 s hold).</summary>
    [Fact]
    public void ASapperSeenAMomentAgoStillDrawsThePybro()
    {
        TFField f = Pybro();
        AiVector at = Mid + new AiVector(700f, 0f, 0f);
        Steps(f, 2, Pyro(Mid), [Sentry(at, sapped: true)], TFField.Ctf());
        Steps(f, 5, Pyro(Mid), [], TFField.Ctf());
        Assert.Equal("to the sapper", f.Decider.Doing.Verdict);
    }

    /// <summary>Decides in <paramref name="seconds"/> of game time.</summary>
    private static int Decides(float seconds) => (int)MathF.Ceiling(seconds / (DecideSchedule.Period * 0.015f));

    /// <summary>
    /// The sapper the Pybro answers is held 9 s out of sight (no building outlives a sapper longer: 216 health at 25 a second),
    /// past the decider's 3 s: 6 s after it last saw the sapped sentry, 700 u off, it still goes to it.
    /// </summary>
    [Fact]
    public void ASapperOutOfSightIsHeldPastTheDecidersHold()
    {
        TFField f = Pybro();
        AiVector at = Mid + new AiVector(700f, 0f, 0f);
        Steps(f, 2, Pyro(Mid), [Sentry(at, sapped: true)], TFField.Ctf());
        Steps(f, Decides(TFDecider.SappedHoldSeconds + 3f), Pyro(Mid), [], TFField.Ctf());
        Assert.Equal("to the sapper", f.Decider.Doing.Verdict);
    }

    /// <summary>A sapper not seen for longer than the Pybro's 9 s hold is let go.</summary>
    [Fact]
    public void ASapperNotSeenPastTheHoldIsLetGo()
    {
        TFField f = Pybro();
        AiVector at = Mid + new AiVector(700f, 0f, 0f);
        Steps(f, 2, Pyro(Mid), [Sentry(at, sapped: true)], TFField.Ctf());
        Steps(f, Decides(9.5f), Pyro(Mid), [], TFField.Ctf());
        Assert.NotEqual("to the sapper", f.Decider.Doing.Verdict);
    }

    /// <summary>
    /// A sapped sentry that dies stays in the memory; its spot seen empty (near, in the view, nothing drawn) is let go, not
    /// swung at for the rest of the 9 s hold (review r5pyr, finding 3): 200 u ahead, 4 s after it was last drawn, no sapper
    /// draws the Pybro.
    /// </summary>
    [Fact]
    public void ASapperWhoseSpotIsSeenEmptyIsLetGo()
    {
        TFField f = Pybro();
        AiVector at = Mid + new AiVector(200f, 0f, 0f);
        Steps(f, 2, Pyro(Mid), [Sentry(at, sapped: true)], TFField.Ctf());
        Steps(f, Decides(TFDecider.SappedHoldSeconds + 1f), Pyro(Mid), [], TFField.Ctf());
        Assert.False(f.Decider.Doing.Verdict is "to the sapper" or "off the sapper", f.Decider.Doing.Verdict);
    }

    /// <summary>
    /// A sapped teleporter the bot now stands in, at its base 3 u off its middle (the sapper finished it under him and he dropped
    /// onto its spot), is let go past the decider's hold: a teleporter stops every player, so it is gone, though the spot under
    /// his feet is never in his view (live, ss_ai_tf_jump at db97847f36: 95 to 106 swings at the empty spot).
    /// </summary>
    [Fact]
    public void ASappedTeleporterTheBotStandsInIsLetGo()
    {
        TFField f = Pybro();
        AiVector at = Mid + new AiVector(60f, 0f, 0f);
        Steps(f, 2, Pyro(Mid, weapon: Homewrecker), [SappedTeleporter(at)], TFField.Ctf());
        Steps(f, Decides(TFDecider.SappedHoldSeconds + 1f), Pyro(at - new AiVector(3f, 0f, 0f), weapon: Homewrecker), [], TFField.Ctf());
        Assert.False(f.Decider.Doing.Verdict is "to the sapper" or "off the sapper", f.Decider.Doing.Verdict);
    }

    /// <summary>
    /// On its 12 u top the bot is not standing in it: a sapped teleporter under his feet, out of his view, is still swung at past
    /// the decider's hold, within the Pybro's own.
    /// </summary>
    [Fact]
    public void ASappedTeleporterTheBotStandsOnIsKept()
    {
        TFField f = Pybro();
        AiVector at = Mid + new AiVector(60f, 0f, 0f);
        Steps(f, 2, Pyro(Mid, weapon: Homewrecker), [SappedTeleporter(at)], TFField.Ctf());
        Steps(f, Decides(TFDecider.SappedHoldSeconds + 1f), Pyro(at + new AiVector(-3f, 0f, 12f), weapon: Homewrecker), [], TFField.Ctf());
        Assert.True(f.Decider.Doing.Verdict is "to the sapper" or "off the sapper", f.Decider.Doing.Verdict);
    }

    /// <summary>
    /// A sapped teleporter held from memory, not drawn for 1.5 s, is walked to at its origin, not its standoff: the standoff lies
    /// on the line to the bot, and only a teleporter in view on his floor puts it there (review r5pyr2, finding 3: across a
    /// wall it lay in the far room).
    /// </summary>
    [Fact]
    public void ASappedTeleporterNotDrawnLatelyIsWalkedToItsOrigin()
    {
        TFField f = Pybro();
        AiVector at = Mid + new AiVector(200f, 0f, 0f);
        Steps(f, 2, Pyro(Mid, weapon: Homewrecker), [SappedTeleporter(at)], TFField.Ctf());
        Steps(f, Decides(1.5f), Pyro(Mid, weapon: Homewrecker), [], TFField.Ctf());
        Assert.Equal(("to the sapper", at), (f.Decider.Doing.Verdict, f.Decider.Doing.Goal));
    }

    /// <summary>
    /// A sapped teleporter 64 u under the bot, within the swing's 66 u in all, is walked to and not swung at: from a ledge 40 u
    /// over it the crouched swing's hull ends 10 u over its top (review r5pyr2, finding 3). Its height band is its 12 u and a step.
    /// </summary>
    [Fact]
    public void ASappedTeleporterFarBelowIsWalkedToAndNotSwungAt()
    {
        TFField f = Pybro();
        AiVector at = Mid + new AiVector(60f, 0f, 0f);
        IntentCommand i = Steps(f, 3, Pyro(at + new AiVector(-10f, 0f, 64f), weapon: Homewrecker), [SappedTeleporter(at)], TFField.Ctf());
        Assert.Equal(("to the sapper", 0L, false), (f.Decider.Doing.Verdict, Counter(f, "pyro.sapper_swings"), i.Move.CrouchOn));
    }

    /// <summary>A sentry seen with its sapper off is let go at once, whatever the hold.</summary>
    [Fact]
    public void ASapperSeenOffIsLetGo()
    {
        TFField f = Pybro();
        AiVector at = Mid + new AiVector(700f, 0f, 0f);
        Steps(f, 2, Pyro(Mid), [Sentry(at, sapped: true)], TFField.Ctf());
        Steps(f, 1, Pyro(Mid), [Sentry(at)], TFField.Ctf());
        Steps(f, 2, Pyro(Mid), [], TFField.Ctf());
        Assert.NotEqual("to the sapper", f.Decider.Doing.Verdict);
    }

    [Fact]
    public void AStockPyroLetsTheNestBe()
    {
        TFField f = Pybro(TFPyroClass.Stock);
        Steps(f, 5, Pyro(Mid), [Sentry(Mid + new AiVector(200f, 0f, 0f))], TFField.Ctf());
        Assert.NotEqual("by the nest", f.Decider.Doing.Verdict);
        Assert.Equal(0, Counter(f, "pyro.nest_decides"));
    }

    /// <summary>A nest whose spot the Pybro looks at and sees empty for three decides (destroyed) is let go.</summary>
    [Fact]
    public void ANestNoLongerSeenWhereItStoodIsLetGo()
    {
        TFField f = Pybro();
        Steps(f, 3, Pyro(Mid), [Sentry(Mid + new AiVector(200f, 0f, 0f))], TFField.Ctf());
        Steps(f, 3, Pyro(Mid), [], TFField.Ctf());
        long kept = Counter(f, "pyro.nest_decides");
        Steps(f, 5, Pyro(Mid), [], TFField.Ctf());
        Assert.Equal(kept, Counter(f, "pyro.nest_decides"));
        Assert.NotEqual("by the nest", f.Decider.Doing.Verdict);
    }

    /// <summary>Two decides of its spot seen empty are not yet a gone nest (a draw can miss a decide).</summary>
    [Fact]
    public void ANestMissedForTwoDecidesIsKept()
    {
        TFField f = Pybro();
        Steps(f, 3, Pyro(Mid), [Sentry(Mid + new AiVector(200f, 0f, 0f))], TFField.Ctf());
        Steps(f, 2, Pyro(Mid), [], TFField.Ctf());
        long kept = Counter(f, "pyro.nest_decides");
        Steps(f, 1, Pyro(Mid), [Sentry(Mid + new AiVector(200f, 0f, 0f))], TFField.Ctf());
        Assert.Equal(kept + 1, Counter(f, "pyro.nest_decides"));
    }

    /// <summary>A nest behind the Pybro (it looks away, at the choke) is out of its view, not gone (review r3pyr B1).</summary>
    [Fact]
    public void ANestOutOfViewIsKept()
    {
        TFField f = Pybro();
        Steps(f, 3, Pyro(Mid), [Sentry(Mid + new AiVector(-200f, 0f, 0f))], TFField.Ctf());
        long seen = Counter(f, "pyro.nest_decides");
        Steps(f, 10, Pyro(Mid), [], TFField.Ctf());
        Assert.Equal(seen + 10, Counter(f, "pyro.nest_decides"));
    }

    /// <summary>A nest let go is let go for a life: dead and back, the same sentry seen again is its nest once more.</summary>
    [Fact]
    public void ADeathForgetsTheLetGoNest()
    {
        TFField f = Pybro();
        ThingFacts[] nest = [Sentry(Mid + new AiVector(200f, 0f, 0f))];
        Steps(f, 3, Pyro(Mid), nest, TFField.Ctf());
        Steps(f, 4, Pyro(Mid), [], TFField.Ctf());
        Steps(f, 2, Pyro(Mid) with { Flags = SelfFlags.Grounded }, [], TFField.Ctf());
        long before = Counter(f, "pyro.nest_decides");
        Steps(f, 3, Pyro(Mid), nest, TFField.Ctf());
        Assert.True(Counter(f, "pyro.nest_decides") > before);
    }

    /// <summary>A sapped sentry 80 u off is walked to: the Homewrecker's swing reaches from 60 u, not 90 (its 48 u line and 18 u hull).</summary>
    [Fact]
    public void ASapperOutOfTheSwingsReachIsWalkedCloser()
    {
        TFField f = Pybro();
        Steps(f, 3, Pyro(Mid, weapon: Homewrecker), [Sentry(Mid + new AiVector(80f, 0f, 0f), sapped: true)], TFField.Ctf());
        Assert.Equal(0, Counter(f, "pyro.sapper_swings"));
        Assert.Equal("to the sapper", f.Decider.Doing.Verdict);
    }

    private static ThingFacts SappedTeleporter(AiVector at)
        => new(SentryId + 1, ThingKind.Building, (int)TFThingType.TeleporterEntrance, at, default, TFField.Red, Engineer.Slot, 1,
               Flags: (int)TFBuildingFlags.Sapped);

    /// <summary>
    /// A sapped teleporter 70 u off is walked closer, to its standoff on the bot's side 50 u off its origin, not to the origin: a
    /// run at the origin carried the bot up the 12 u step onto it, where the swing passes over its top (live, ss_ai_tf_jump).
    /// </summary>
    [Fact]
    public void ASappedTeleporterOutOfItsReachIsWalkedToItsStandoff()
    {
        TFField f = Pybro();
        AiVector at = Mid + new AiVector(70f, 0f, 0f);
        IntentCommand near = Steps(f, 3, Pyro(Mid, weapon: Homewrecker), [SappedTeleporter(at)], TFField.Ctf());
        Assert.Equal((0L, "to the sapper"), (Counter(f, "pyro.sapper_swings"), f.Decider.Doing.Verdict));
        Assert.True(f.Decider.Doing.Goal.DistanceTo(at - new AiVector(50f, 0f, 0f)) < 1f, $"{f.Decider.Doing.Goal}");

        // Walked in the last 120 u, so the run does not carry it past the spot; run from farther.
        TFField far = Pybro();
        IntentCommand away = Steps(far, 3, Pyro(Mid, weapon: Homewrecker), [SappedTeleporter(Mid + new AiVector(300f, 0f, 0f))], TFField.Ctf());
        Assert.Equal((MoveSpeed.Walk, MoveSpeed.Run), (near.Move.Speed, away.Move.Speed));
    }

    /// <summary>
    /// The swing at a sapped teleporter is crouched, from the floor at the far end of its reach (64 u, the standoff and the move's
    /// 16 u) and from on top of it (feet 12 u over its origin): the 45 u eye brings the 48 u swing down onto its 12 u
    /// (TFSapperUseTests: standing on it the hull passes over its top).
    /// </summary>
    [Fact]
    public void ASappedTeleporterIsSwungAtCrouchedFromTheFloorAndFromOnTop()
    {
        IntentCommand Swing(AiVector feetOff)
        {
            TFField f = Pybro();
            AiVector at = Mid + new AiVector(80f, 0f, 0f);
            return Steps(f, 3, Pyro(at + feetOff, weapon: Homewrecker), [SappedTeleporter(at)], TFField.Ctf());
        }

        IntentCommand floor = Swing(new AiVector(-64f, 0f, 0f)), top = Swing(new AiVector(-10f, 0f, 12f));
        Assert.Equal((ActionKind.Fire, true, ActionKind.Fire, true), (floor.Action.Kind, floor.Move.CrouchOn, top.Action.Kind, top.Move.CrouchOn));
    }

    /// <summary>
    /// A sapped teleporter (12 u tall, 24 u a side) 52 u off, the bot on the floor at its edge as the game lets it stand, gets
    /// the swing at its near top edge, 24 u towards the bot and 12 u up (review r5pyr, finding 1: from its middle 6 u up the
    /// hull passed over it).
    /// </summary>
    [Fact]
    public void ASappedTeleporterIsSwungAtItsNearTopEdgeFromTheFloor()
    {
        TFField f = Pybro();
        AiVector at = Mid + new AiVector(52f, 0f, 0f);
        IntentCommand i = Steps(f, 3, Pyro(Mid, weapon: Homewrecker), [SappedTeleporter(at)], TFField.Ctf());
        Assert.Equal(ActionKind.Fire, i.Action.Kind);
        Assert.True(i.Look.Point.DistanceTo(at + new AiVector(-24f, 0f, 12f)) < 1f, $"{i.Look.Point}");
    }

    /// <summary>A teammate by the nest gets one puff of flame (the trigger held at him), and none again within 10 s.</summary>
    [Fact]
    public void ATeammateByTheNestIsPuffedOnce()
    {
        TFField f = Pybro();
        ActorFacts mate = Drawn(Mate, Mid + new AiVector(150f, 0f, 0f), TFField.Red, TFClass.Engineer);
        IntentCommand first = default;
        for (int n = 0; n < 40; n++)
        {
            IntentCommand i = f.StepSeeing(Pyro(Mid), TFField.Ctf(), [Sentry(Mid + new AiVector(200f, 0f, 0f))], null, mate);
            if (i.Action.Kind == ActionKind.Fire && first.Action.Kind == ActionKind.None)
                first = i;
        }

        Assert.Equal(ActionKind.Fire, first.Action.Kind);
        Assert.True(first.HoldsAtFriend);
        Assert.Equal(Mate, first.Look.Actor);
        Assert.Equal(1, Counter(f, "pyro.spy_checks"));
    }

    [Fact]
    public void ATeammateFarFromTheNestIsNotPuffed()
    {
        TFField f = Pybro();
        ActorFacts mate = Drawn(Mate, Mid + new AiVector(-150f, 0f, 0f), TFField.Red, TFClass.Engineer);
        Steps(f, 20, Pyro(Mid), [Sentry(Mid + new AiVector(300f, 0f, 0f))], TFField.Ctf(), mate);
        Assert.Equal(0, Counter(f, "pyro.spy_checks"));
    }

    [Fact]
    public void ASappedSentryInReachBringsTheHomewreckerOut()
    {
        TFField f = Pybro();
        IntentCommand i = Steps(f, 1, Pyro(Mid), [Sentry(Mid + new AiVector(50f, 0f, 0f), sapped: true)], TFField.Ctf());
        Assert.Equal(ActionKind.SelectWeapon, i.Action.Kind);
        Assert.Equal(SourceSharp.Ai.Server.EngineBotSelf.ByKind + Homewrecker, i.Action.WeaponSlot);
    }

    [Fact]
    public void TheHomewreckerSwingsAtTheSappedSentry()
    {
        TFField f = Pybro();
        AiVector at = Mid + new AiVector(50f, 0f, 0f);
        IntentCommand i = Steps(f, 3, Pyro(Mid, weapon: Homewrecker), [Sentry(at, sapped: true)], TFField.Ctf());
        Assert.Equal(ActionKind.Fire, i.Action.Kind);
        Assert.True(i.HoldsAtFriend);
        Assert.True(Counter(f, "pyro.sapper_swings") > 0);
        Assert.Equal("off the sapper", f.Decider.Doing.Verdict);
    }

    [Fact]
    public void AFarSapperIsWalkedTo()
    {
        TFField f = Pybro();
        Steps(f, 3, Pyro(Mid), [Sentry(Mid + new AiVector(700f, 0f, 0f), sapped: true)], TFField.Ctf());
        Assert.Equal("to the sapper", f.Decider.Doing.Verdict);
    }

    [Fact]
    public void WithoutAHomewreckerTheSapperIsNotTheClassesPlace()
    {
        TFField f = Pybro(homewrecker: false);
        Steps(f, 3, Pyro(Mid, weapon: Axe), [Sentry(Mid + new AiVector(50f, 0f, 0f), sapped: true)], TFField.Ctf());
        Assert.Equal(0, Counter(f, "pyro.sapper_swings"));
        Assert.NotEqual("off the sapper", f.Decider.Doing.Verdict);
    }

    [Fact]
    public void ASapperSwungAtAndSeenGoneCountsAsRemoved()
    {
        TFField f = Pybro();
        AiVector at = Mid + new AiVector(50f, 0f, 0f);
        Steps(f, 3, Pyro(Mid, weapon: Homewrecker), [Sentry(at, sapped: true)], TFField.Ctf());
        Assert.Equal(0, Counter(f, "pyro.sappers_removed"));
        Steps(f, 2, Pyro(Mid, weapon: Homewrecker), [Sentry(at)], TFField.Ctf());
        Assert.Equal(1, Counter(f, "pyro.sappers_removed"));
    }

    /// <summary>A sapper the Pybro walked to but never swung at, seen gone (someone else's wrench), is not his removal.</summary>
    [Fact]
    public void ASapperGoneBeforeTheSwingIsNotCountedRemoved()
    {
        TFField f = Pybro();
        AiVector at = Mid + new AiVector(700f, 0f, 0f);
        Steps(f, 3, Pyro(Mid), [Sentry(at, sapped: true)], TFField.Ctf());
        Assert.Equal("to the sapper", f.Decider.Doing.Verdict);
        Steps(f, 2, Pyro(Mid), [Sentry(at)], TFField.Ctf());
        Assert.Equal(0, Counter(f, "pyro.sappers_removed"));
    }

    /// <summary>One sapped building answered over several decides is one sapper read.</summary>
    [Fact]
    public void ASapperAnsweredOverManyDecidesIsReadOnce()
    {
        TFField f = Pybro();
        Steps(f, 5, Pyro(Mid), [Sentry(Mid + new AiVector(700f, 0f, 0f), sapped: true)], TFField.Ctf());
        Assert.Equal(1, Counter(f, "pyro.sappers_read"));
    }

    /// <summary>The Pybro's own kill of a Spy by its nest is counted; the same kill far from the nest is not.</summary>
    [Fact]
    public void ASpyKilledByTheNestIsCounted()
    {
        Assert.Equal(1, SpyKill(Mid + new AiVector(250f, 0f, 0f)));
        Assert.Equal(0, SpyKill(Mid + new AiVector(-900f, 0f, 0f)));
    }

    private static long SpyKill(AiVector spyAt)
    {
        TFField f = Pybro();
        ThingFacts[] nest = [Sentry(Mid + new AiVector(200f, 0f, 0f))];
        ActorFacts spy = Drawn(Enemy, spyAt, TFField.Blue, TFClass.Spy);
        Steps(f, 4, Pyro(Mid), nest, TFField.Ctf(), spy);
        var tick = new Tick(f.Memory.Board.Of(Enemy, make: false)?.LastSeenTick.Value + 1 ?? 1);
        f.StepSeeing(Pyro(Mid), TFField.Ctf(), nest, [AiEvent.KillFeed(f.Bot, tick, Enemy, f.Bot)]);
        f.StepSeeing(Pyro(Mid), TFField.Ctf(), nest, null);
        return Counter(f, "pyro.nest_spy_kills");
    }

    /// <summary>No sentry seen yet: the Pybro keeps by a teammate Engineer in sight, back to him past the leash.</summary>
    [Fact]
    public void WithNoNestSeenThePybroKeepsByATeammateEngineer()
    {
        TFField f = Pybro();
        ActorFacts engineer = Drawn(Engineer, Mid + new AiVector(800f, 0f, 0f), TFField.Red, TFClass.Engineer);
        Steps(f, 5, Pyro(Mid), [], TFField.Ctf(), engineer);
        Assert.Equal("back to the nest", f.Decider.Doing.Verdict);
        Assert.True(Counter(f, "pyro.engineer_decides") > 0);
    }

    /// <summary>A teammate of another class is no Engineer to keep by.</summary>
    [Fact]
    public void ATeammateHeavyIsNoNest()
    {
        TFField f = Pybro();
        Steps(f, 5, Pyro(Mid), [], TFField.Ctf(), Drawn(Engineer, Mid + new AiVector(800f, 0f, 0f), TFField.Red, TFClass.HeavyWeapons));
        Assert.Equal(0, Counter(f, "pyro.engineer_decides"));
    }

    /// <summary>Once his sentry is seen the nest is the sentry, not the Engineer.</summary>
    [Fact]
    public void ASentrySeenTakesOverFromTheEngineer()
    {
        TFField f = Pybro();
        ActorFacts engineer = Drawn(Engineer, Mid + new AiVector(800f, 0f, 0f), TFField.Red, TFClass.Engineer);
        Steps(f, 3, Pyro(Mid), [], TFField.Ctf(), engineer);
        long following = Counter(f, "pyro.engineer_decides");
        Steps(f, 5, Pyro(Mid), [Sentry(Mid + new AiVector(200f, 0f, 0f))], TFField.Ctf(), engineer);
        Assert.Equal(following, Counter(f, "pyro.engineer_decides"));
        Assert.Equal("by the nest", f.Decider.Doing.Verdict);
    }

    /// <summary>An Engineer out of sight is kept 5 s, then let go.</summary>
    [Fact]
    public void AnEngineerOutOfSightIsLetGo()
    {
        TFField f = Pybro();
        Steps(f, 3, Pyro(Mid), [], TFField.Ctf(), Drawn(Engineer, Mid + new AiVector(800f, 0f, 0f), TFField.Red, TFClass.Engineer));
        Steps(f, 20, Pyro(Mid), [], TFField.Ctf());
        long kept = Counter(f, "pyro.engineer_decides");
        Assert.True(kept > 3, $"kept {kept}");
        Steps(f, 80, Pyro(Mid), [], TFField.Ctf());
        Assert.True(Counter(f, "pyro.engineer_decides") < kept + 40, $"still {Counter(f, "pyro.engineer_decides")}");
    }
}
