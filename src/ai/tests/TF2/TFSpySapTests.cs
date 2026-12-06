using System.Collections.Immutable;
using SourceSharp.Ai.TF2.Knowledge;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The Spy's sapper on stock's rules (tf_bot_spy_sap.cpp, tf_bot.cpp:4485-4508) and round 2's counter (round2.md §6, a Pybro
/// by a nest): a sapped building is not sapped again, the nearest goes first, its Engineer between is stabbed first, a nest
/// with a Pyro near is guarded, the Saboteur goes for its sap target and drops the cloak short of it. Each with its control.
/// </summary>
public sealed class TFSpySapTests
{
    private const int Blue = TFField.Blue;
    private static readonly AiVector Mid = new(2048f, 256f, 0f);
    private const int Knife = TFField.Shovel, Revolver = TFField.Shotgun;

    private static readonly ImmutableArray<TFKitItem> Kit =
    [
        new TFKitItem(TFLoadoutSlot.Secondary, 24, "tf_weapon_revolver", Revolver, []),
        new TFKitItem(TFLoadoutSlot.Melee, 4, "tf_weapon_knife", Knife, []),
    ];

    private static TFHud Hud(float cloak = 100f, bool cloaked = false)
        => new(Kit, [new TFMeter(TFSpyMeters.CloakMeter, cloak), new TFMeter(TFSpyMeters.Disguised, 1f), new TFMeter(TFSpyMeters.Disguising, 0f),
                     new TFMeter(TFSpyMeters.Cloaked, cloaked ? 1f : 0f), new TFMeter(TFSpyMeters.Feign, 0f)], []);

    private static SelfState Spy(AiVector at) => TFField.Self(at, health: 125, clip: 6, reserve: 24, weapon: Knife, playerClass: TFClass.Spy);

    private static TFField Field(TFHud hud, string archetype = TFSpyClass.Backstabber, string preset = "hard")
    {
        ulong seed = 1;
        while (TFSpyClass.Archetypes().Draw(seed)?.Name != archetype)
            seed++;
        return new TFField(seed: seed, preset: preset) { Hud = hud };
    }

    /// <summary>An enemy building of <paramref name="type"/> built by the player in slot 9, at <paramref name="at"/>.</summary>
    private static ThingFacts Building(int id, TFThingType type, AiVector at, bool sapped = false)
        => new(id, ThingKind.Building, (int)type, at, default, Blue, 9, 1, -1, sapped ? (int)TFBuildingFlags.Sapped : 0);

    private static ActorFacts Enemy(int slot, AiVector at, TFClass c, float yaw = 0f)
        => new(new ActorId(slot, 1), at, AiVector.Zero, TFField.Shotgun, ActorActivity.None, 1f, Blue, (int)c, NameSlot: slot, Facing: new AiAngles(0f, yaw, 0f));

    private static string? AbilityOf(in IntentCommand i)
        => i.Action.Kind == ActionKind.Ability && TFAbilities.Table().TryGet(AbilityCall.Row(i.Action.WeaponSlot), out AbilityRow row) ? row.Name : null;

    /// <summary>
    /// The decides of a look over what is in sight (SapLookSeconds: a building is sapped only after the Spy has had it in
    /// view for its recognition and 0.1 s, under 0.9 s for a hard bot): ten decides, 0.9 s; the first that sent the sap, else the last.
    /// </summary>
    private static IntentCommand Look(TFField f, ThingFacts[] things, params ActorFacts[] sighted)
    {
        IntentCommand last = default;
        for (int n = 0; n < 10; n++)
        {
            last = f.StepSeeing(Spy(Mid), TFField.Ctf(), things, null, sighted);
            if (AbilityOf(last) == TFSpyClass.Sap)
                return last;
        }

        return last;
    }

    private static long Counter(TFField f, string name) => f.Decider.ClassCounters().Single(c => c.Key == name).Value;

    /// <summary>Stock's sappable target has no sapper (tf_bot.cpp:4496): a sapped sentry in reach gets no sap; the control: unsapped, it does.</summary>
    [Fact]
    public void ASappedBuildingIsNotSappedAgain()
    {
        ThingFacts sentry = Building(40, TFThingType.Sentry, Mid + new AiVector(100f, 0f, 0f));
        Assert.NotEqual(TFSpyClass.Sap, AbilityOf(Look(Field(Hud()), [sentry with { Flags = (int)TFBuildingFlags.Sapped }])));
        Assert.Equal(TFSpyClass.Sap, AbilityOf(Look(Field(Hud()), [sentry])));
    }

    /// <summary>
    /// Stock's sap retargets every update to the nearest unsapped building within 500 u, whatever its kind
    /// (tf_bot_spy_sap.cpp:40-47, tf_bot.cpp:4485-4508): a dispenser 80 u off is sapped before a sentry 120 u off. The
    /// control: the sentry nearer, it is the one sapped.
    /// </summary>
    [Theory]
    [InlineData(80f, 120f, true)]
    [InlineData(120f, 80f, false)]
    public void TheNearestBuildingIsSappedWhateverItsKind(float dispenserAway, float sentryAway, bool dispenserFirst)
    {
        AiVector sentryAt = Mid + new AiVector(0f, sentryAway, 0f), dispenserAt = Mid + new AiVector(dispenserAway, 0f, 0f);
        IntentCommand i = Look(Field(Hud()), [Building(41, TFThingType.Dispenser, dispenserAt), Building(40, TFThingType.Sentry, sentryAt)]);
        Assert.Equal(TFSpyClass.Sap, AbilityOf(i));
        Assert.True(i.Look.Point.DistanceTo(dispenserFirst ? dispenserAt : sentryAt) < 30f);
    }

    /// <summary>
    /// The Saboteur's place is the same nearest building, not a sentry farther in: a dispenser 300 u off over a sentry 450 u
    /// off. The control: the dispenser gone, it goes to the sentry.
    /// </summary>
    [Fact]
    public void TheSaboteurGoesToTheNearestBuildingNotTheSentry()
    {
        AiVector dispenserAt = Mid + new AiVector(300f, 0f, 0f), sentryAt = Mid + new AiVector(0f, 450f, 0f);
        TFField both = Field(Hud(), TFSpyClass.Saboteur);
        both.StepSeeing(Spy(Mid), TFField.Ctf(), [Building(41, TFThingType.Dispenser, dispenserAt), Building(40, TFThingType.Sentry, sentryAt)]);
        both.StepDrawn(Spy(Mid), TFField.Ctf());
        Assert.Equal("to the sap target", both.Decider.Doing.Verdict);
        Assert.True(both.Decider.Doing.Goal.DistanceTo(dispenserAt) < 80f);

        TFField sentryOnly = Field(Hud(), TFSpyClass.Saboteur);
        sentryOnly.StepSeeing(Spy(Mid), TFField.Ctf(), [Building(40, TFThingType.Sentry, sentryAt)]);
        sentryOnly.StepDrawn(Spy(Mid), TFField.Ctf());
        Assert.True(sentryOnly.Decider.Doing.Goal.DistanceTo(sentryAt) < 80f);
    }

    /// <summary>
    /// With nothing within 500 u the Saboteur's target is the sentry it knows of at any distance (the sap stock's
    /// infiltrate starts, tf_bot_spy_infiltrate.cpp:75-79), and a dispenser as far gives it no place. The control: the same
    /// sentry, so it goes.
    /// </summary>
    [Theory]
    [InlineData(TFThingType.Sentry, true)]
    [InlineData(TFThingType.Dispenser, false)]
    public void AFarSentryIsTheSaboteursTargetAndAFarDispenserIsNot(TFThingType type, bool goes)
    {
        TFField saboteur = Field(Hud(), TFSpyClass.Saboteur);
        saboteur.StepSeeing(Spy(Mid), TFField.Ctf(), [Building(40, type, Mid + new AiVector(900f, 0f, 0f))]);
        saboteur.StepDrawn(Spy(Mid), TFField.Ctf());
        Assert.Equal(goes, saboteur.Decider.Doing.Verdict == "to the sap target");
    }

    /// <summary>
    /// Stock :70-78: the building's Engineer within 150 u and between the Spy and it is stabbed before the sap: no sap, and
    /// he is the target. The control: the same Engineer off to the side (not between), the sap goes on.
    /// </summary>
    [Fact]
    public void TheEngineerBetweenIsStabbedFirst()
    {
        ThingFacts sentry = Building(40, TFThingType.Sentry, Mid + new AiVector(130f, 0f, 0f));
        TFField between = Field(Hud());
        IntentCommand i = Look(between, [sentry], Enemy(9, Mid + new AiVector(60f, 5f, 0f), TFClass.Engineer, yaw: 180f));
        Assert.NotEqual(TFSpyClass.Sap, AbilityOf(i));
        Assert.Equal(new ActorId(9, 1), between.Decider.Doing.Target);
        Assert.Equal(10 - DecidesToLook(between), Counter(between, "spy.engineer_first"));   // every decide past the look

        TFField aside = Field(Hud());
        Assert.Equal(TFSpyClass.Sap, AbilityOf(Look(aside, [sentry], Enemy(9, Mid + new AiVector(0f, -120f, 0f), TFClass.Engineer, yaw: 90f))));
    }

    /// <summary>
    /// Review r3-spy's hold (todo r3spy): stock's Engineer-first is a suspend into <c>CTFBotSpyAttack</c> (tf_bot_spy_sap.cpp:70-78),
    /// and the attack is the Spy's fight here. The port's stall rule ends the hold: once the stall watch lets that Engineer go
    /// (facing the Spy, no swing for twice <see cref="TFDecider.SpyPlay.StallSeconds"/>), the sap goes on with him alive. A
    /// divergence: stock's attack has no stall exit (docs/divergences.md, coordinator ruling 2026-12-05). Before, the hold
    /// stood for as long as he stood there. The control: before the let-go, no sap.
    /// </summary>
    [Fact]
    public void TheEngineerFirstHoldEndsWithTheLetGo()
    {
        ThingFacts sentry = Building(40, TFThingType.Sentry, Mid + new AiVector(130f, 0f, 0f));
        ActorFacts engineer = Enemy(9, Mid + new AiVector(60f, 5f, 0f), TFClass.Engineer, yaw: 180f);
        TFField f = Field(Hud());
        int sapAt = -1;
        for (int n = 0; n < 90 && sapAt < 0; n++)
        {
            if (AbilityOf(f.StepSeeing(Spy(Mid), TFField.Ctf(), [sentry], null, engineer)) == TFSpyClass.Sap)
                sapAt = n;
            if (sapAt < 0 && Counter(f, "spy.let_gos") == 0)
                Assert.Equal(new ActorId(9, 1), f.Decider.Doing.Target);   // the hold: he is the fight's victim until the let-go
        }

        Assert.Equal(1, Counter(f, "spy.let_gos"));
        // The field's decide is DecideSchedule.Period ticks of 0.015 s: the sap comes with the let-go, 4 s in, not before.
        Assert.InRange(sapAt * DecideSchedule.Period * 0.015f, 2f * TFDecider.SpyPlay.StallSeconds, 2f * TFDecider.SpyPlay.StallSeconds + 1f);
    }

    /// <summary>
    /// Review r5-spy-2 F3: the hold ends only for the Engineer the Spy let go, not for anyone standing where its let-go victim
    /// stood. A Heavy facing the Spy is let go after the stall; then the building's Engineer, between, in the Heavy's place,
    /// is still stabbed first: no sap, and spy.engineer_first rises. (TheEngineerFirstHoldEndsWithTheLetGo is the control,
    /// the Engineer himself let go.)
    /// </summary>
    [Fact]
    public void ALetGoOfAnotherAtTheEngineersPlaceKeepsTheHold()
    {
        AiVector spot = Mid + new AiVector(60f, 5f, 0f);
        TFField f = Field(Hud());
        ActorFacts heavy = Enemy(7, spot, TFClass.HeavyWeapons, yaw: 180f);
        for (int n = 0; n < 90; n++)
        {
            f.StepSeeing(Spy(Mid), TFField.Ctf(), [], null, heavy);
            if (Counter(f, "spy.let_gos") > 0)
                break;
        }

        Assert.Equal(1, Counter(f, "spy.let_gos"));
        ThingFacts sentry = Building(40, TFThingType.Sentry, Mid + new AiVector(130f, 0f, 0f));
        IntentCommand i = Look(f, [sentry], Enemy(9, spot, TFClass.Engineer, yaw: 180f));
        Assert.NotEqual(TFSpyClass.Sap, AbilityOf(i));
        Assert.True(Counter(f, "spy.engineer_first") > 0);
    }

    /// <summary>Round 2's counter: a nest with an enemy Pyro by it is guarded and no Spy saps it; the control: the Pyro far off, the sap goes on.</summary>
    [Fact]
    public void ANestWithAPyroByItIsGuarded()
    {
        ThingFacts sentry = Building(40, TFThingType.Sentry, Mid + new AiVector(100f, 0f, 0f));
        TFField guarded = Field(Hud());
        Assert.NotEqual(TFSpyClass.Sap, AbilityOf(Look(guarded, [sentry], Enemy(7, Mid + new AiVector(250f, 150f, 0f), TFClass.Pyro))));
        Assert.Equal(10, Counter(guarded, "spy.guarded_decides"));   // every decide of the look
        TFField open = Field(Hud());
        Assert.Equal(TFSpyClass.Sap, AbilityOf(Look(open, [sentry], Enemy(7, Mid + new AiVector(900f, 150f, 0f), TFClass.Pyro))));
    }

    /// <summary>
    /// No cloak inside 650 u of the sap target (the press would only be dropped again short of it): a sentry in sight 400 u
    /// off holds the press back, with an enemy near that would ask it. The controls: the sentry 900 u off; and the sentry
    /// last seen 2 s ago, behind something now, holds nothing back (review r3-spy point 8).
    /// </summary>
    [Theory]
    [InlineData(400f, 0, false)]
    [InlineData(900f, 0, true)]
    [InlineData(400f, 22, true)]
    public void NoCloakIsPressedInsideTheSapTargetsReach(float sentryAway, int decidesUnseen, bool cloaks)
    {
        TFField f = Field(Hud(cloak: 100f));
        ThingFacts sentry = Building(40, TFThingType.Sentry, Mid + new AiVector(sentryAway, 0f, 0f));
        ActorFacts enemy = Enemy(5, Mid + new AiVector(-1000f, 0f, 0f), TFClass.Soldier);
        IntentCommand i = Look(f, [sentry]);
        for (int n = 0; n < decidesUnseen; n++)
            i = f.StepDrawn(Spy(Mid), TFField.Ctf());
        i = decidesUnseen > 0 ? f.StepDrawn(Spy(Mid), TFField.Ctf(), enemy) : f.StepSeeing(Spy(Mid), TFField.Ctf(), [sentry], null, enemy);
        Assert.Equal(cloaks, AbilityOf(i) == TFSpyClass.Cloak);
    }

    /// <summary>
    /// The building memory forgets: unseen 2 s with the Spy standing within 300 u it is gone (a sapped one counted
    /// spy.sapped_gone), so the Saboteur has no place for it; the control, the same building 450 u off, is still its place.
    /// </summary>
    [Theory]
    [InlineData(250f, false)]
    [InlineData(450f, true)]
    public void ABuildingUnseenTwoSecondsWithTheSpyByItIsGone(float away, bool goes)
    {
        TFField f = Field(Hud(), TFSpyClass.Saboteur);
        f.StepSeeing(Spy(Mid), TFField.Ctf(), [Building(41, TFThingType.Dispenser, Mid + new AiVector(away, 0f, 0f))]);
        for (int n = 0; n < 25; n++)
            f.StepDrawn(Spy(Mid), TFField.Ctf());
        bool went = false;
        for (int n = 0; n < 30; n++)
        {
            f.StepDrawn(Spy(Mid), TFField.Ctf());
            went |= f.Decider.Doing.Verdict == "to the sap target";
        }

        Assert.Equal(goes, went);
    }

    /// <summary>Unseen a minute, a building is forgotten (a dispenser, which the decider's sentry list does not hold); the control: at 30 s it is still the place.</summary>
    [Theory]
    [InlineData(30f, true)]
    [InlineData(61f, false)]
    public void ABuildingUnseenAMinuteIsForgotten(float seconds, bool goes)
    {
        TFField f = Field(Hud(), TFSpyClass.Saboteur);
        f.StepSeeing(Spy(Mid), TFField.Ctf(), [Building(41, TFThingType.Dispenser, Mid + new AiVector(450f, 0f, 0f))]);
        int decides = (int)(seconds / (DecideSchedule.Period * 0.015f));
        for (int n = 0; n < decides; n++)
            f.StepDrawn(Spy(Mid), TFField.Ctf());
        bool went = false;
        for (int n = 0; n < 30; n++)
        {
            f.StepDrawn(Spy(Mid), TFField.Ctf());
            went |= f.Decider.Doing.Verdict == "to the sap target";
        }

        Assert.Equal(goes, went);
    }

    /// <summary>
    /// The Engineer-first hold is for the building's own Engineer (the builder's name its target ID shows, stock's
    /// <c>GetOwner() == victim</c>, tf_bot_spy_sap.cpp:73): another Engineer standing between holds no sap. The control is
    /// TheEngineerBetweenIsStabbedFirst, the builder in the same place.
    /// </summary>
    [Fact]
    public void AnotherEngineerBetweenHoldsNoSap()
    {
        ThingFacts sentry = Building(40, TFThingType.Sentry, Mid + new AiVector(130f, 0f, 0f));
        TFField f = Field(Hud());
        IntentCommand i = Look(f, [sentry], Enemy(8, Mid + new AiVector(60f, 5f, 0f), TFClass.Engineer, yaw: 180f));
        Assert.Equal(TFSpyClass.Sap, AbilityOf(i));
        Assert.Equal(0, Counter(f, "spy.engineer_first"));
    }

    /// <summary>
    /// Review r3-spy finding 4: the guard holds on the building until the Spy sees it again with no Pyro by it, not for 3 s.
    /// The Saboteur that saw a Pyro at the sentry has no place for it after 5 s of seeing neither; seen again alone, the
    /// sentry is its place.
    /// </summary>
    [Fact]
    public void TheGuardHoldsUntilTheNestIsSeenWithNoPyro()
    {
        ThingFacts sentry = Building(40, TFThingType.Sentry, Mid + new AiVector(450f, 0f, 0f));
        TFField f = Field(Hud(), TFSpyClass.Saboteur);
        f.StepSeeing(Spy(Mid), TFField.Ctf(), [sentry], null, Enemy(7, Mid + new AiVector(550f, 100f, 0f), TFClass.Pyro));
        for (int n = 0; n < 60; n++)
            f.StepDrawn(Spy(Mid), TFField.Ctf());
        Assert.NotEqual("to the sap target", f.Decider.Doing.Verdict);
        Look(f, [sentry]);   // seen alone for a look over it: the guard opens
        f.StepDrawn(Spy(Mid), TFField.Ctf());
        Assert.Equal("to the sap target", f.Decider.Doing.Verdict);
    }

    /// <summary>
    /// The guard's trace (fix round 2): a building is seen at once and a Pyro beside it only once the eyes take him in, so the
    /// Spy saps, and opens a guarded nest, only after a look over it (its recognition and 0.1 s). A sentry in reach seen for one decide is not
    /// sapped; seen on for the look, it is. A guarded nest seen alone for one decide stays guarded; seen on, it opens.
    /// </summary>
    [Fact]
    public void TheSapAndTheGuardsOpeningWaitForALookOverTheNest()
    {
        ThingFacts sentry = Building(40, TFThingType.Sentry, Mid + new AiVector(100f, 0f, 0f));
        TFField f = Field(Hud());
        Assert.NotEqual(TFSpyClass.Sap, AbilityOf(f.StepSeeing(Spy(Mid), TFField.Ctf(), [sentry])));
        Assert.Equal(TFSpyClass.Sap, AbilityOf(Look(f, [sentry])));

        ThingFacts far = Building(41, TFThingType.Sentry, Mid + new AiVector(450f, 0f, 0f));
        TFField g = Field(Hud(), TFSpyClass.Saboteur);
        g.StepSeeing(Spy(Mid), TFField.Ctf(), [far], null, Enemy(7, Mid + new AiVector(550f, 100f, 0f), TFClass.Pyro));
        for (int n = 0; n < 40; n++)
            g.StepDrawn(Spy(Mid), TFField.Ctf());
        g.StepSeeing(Spy(Mid), TFField.Ctf(), [far]);   // a glance with no Pyro in it
        for (int n = 0; n < 40; n++)
        {
            g.StepDrawn(Spy(Mid), TFField.Ctf());
            Assert.NotEqual("to the sap target", g.Decider.Doing.Verdict);
        }
    }

    /// <summary>The decides a look over a building takes this bot: the first whose time since the first sighting reaches its recognition and the margin.</summary>
    private static int DecidesToLook(TFField f)
    {
        float look = f.Params.RecognizeSeconds + TFDecider.SpyPlay.SapLookMargin, decide = DecideSchedule.Period * 0.015f;
        int n = 0;
        while (n * decide < look)
            n++;
        return n;
    }

    /// <summary>The decides from a sentry in reach first seen to its sap, a bot of <paramref name="preset"/>; -1 for none in 30.</summary>
    private static int DecidesToSap(string preset)
    {
        TFField f = Field(Hud(), preset: preset);
        ThingFacts sentry = Building(40, TFThingType.Sentry, Mid + new AiVector(100f, 0f, 0f));
        for (int n = 0; n < 30; n++)
            if (AbilityOf(f.StepSeeing(Spy(Mid), TFField.Ctf(), [sentry])) == TFSpyClass.Sap)
                return n;
        return -1;
    }

    /// <summary>
    /// The look over a nest is the bot's own recognition and 0.1 s (batch 14's ruling, in place of the lane's fixed 0.75 s,
    /// the easiest bot's eyes): a hard bot saps a sentry in reach sooner than an easy one, each when its look is over.
    /// </summary>
    [Fact]
    public void AHardBotSapsSoonerThanAnEasyOne()
    {
        int hard = DecidesToSap("hard"), easy = DecidesToSap("easy");
        Assert.True(hard >= 0 && easy >= 0, $"hard {hard}, easy {easy}: both sap");
        Assert.True(hard < easy, $"hard {hard}, easy {easy}");
        Assert.Equal(DecidesToLook(Field(Hud(), preset: "hard")), hard);
        Assert.Equal(DecidesToLook(Field(Hud(), preset: "easy")), easy);
    }

    /// <summary>
    /// The shorter look still waits for the eyes: a nest seen at once whose Pyro, posted by it, the eyes take in only once
    /// they recognise him (the bot's own recognition after the nest came into view) is guarded and not sapped, for a hard bot
    /// and an easy one. The control: the same nest with no Pyro is sapped in the same decides.
    /// </summary>
    [Theory]
    [InlineData("hard", true)]
    [InlineData("hard", false)]
    [InlineData("easy", true)]
    [InlineData("easy", false)]
    public void ANestWhosePyroIsRecognisedAfterItIsStillGuarded(string preset, bool pyro)
    {
        TFField f = Field(Hud(), preset: preset);
        ThingFacts sentry = Building(40, TFThingType.Sentry, Mid + new AiVector(100f, 0f, 0f));
        ActorFacts pybro = Enemy(7, Mid + new AiVector(250f, 150f, 0f), TFClass.Pyro);
        float decide = DecideSchedule.Period * 0.015f;
        bool sapped = false;
        for (int n = 0; n < 30; n++)
        {
            bool recognised = pyro && n * decide >= f.Params.RecognizeSeconds;
            sapped |= AbilityOf(recognised ? f.StepSeeing(Spy(Mid), TFField.Ctf(), [sentry], null, pybro) : f.StepSeeing(Spy(Mid), TFField.Ctf(), [sentry])) == TFSpyClass.Sap;
        }

        Assert.Equal(!pyro, sapped);
    }

    /// <summary>
    /// The guard's trace counters, for the batch: a sapper placed on a building once guarded counts spy.placed_once_guarded,
    /// and a sap sent where a Pyro was seen before counts spy.saps_pyro_seen_before. The control: a nest never seen with a
    /// Pyro counts spy.saps_pyro_never and nothing once guarded.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheGuardsTraceIsCounted(bool pyroSeen)
    {
        ThingFacts sentry = Building(40, TFThingType.Sentry, Mid + new AiVector(100f, 0f, 0f));
        TFField f = Field(Hud());
        if (pyroSeen)
            f.StepSeeing(Spy(Mid), TFField.Ctf(), [sentry], null, Enemy(7, Mid + new AiVector(250f, 150f, 0f), TFClass.Pyro));
        // The sentry in view alone: the guard holds while the Pyro's sighting is under 3 s old, then a look over it opens it.
        bool sent = false;
        for (int n = 0; n < 45 && !sent; n++)
            sent = AbilityOf(f.StepSeeing(Spy(Mid), TFField.Ctf(), [sentry])) == TFSpyClass.Sap;
        Assert.True(sent);
        f.StepSeeing(Spy(Mid), TFField.Ctf(), [sentry with { Flags = (int)TFBuildingFlags.Sapped }]);
        Assert.Equal((pyroSeen ? 1 : 0, pyroSeen ? 1 : 0, pyroSeen ? 0 : 1),
                     (Counter(f, "spy.placed_once_guarded"), Counter(f, "spy.saps_pyro_seen_before"), Counter(f, "spy.saps_pyro_never")));
    }

    /// <summary>
    /// A building the kill feed names destroyed (object_destroyed, BuildingDestroyed) leaves the Spy's memory: the Saboteur
    /// has no place for it and counts spy.feed_gone. The control: the feed names another building, and its place stays.
    /// </summary>
    [Theory]
    [InlineData(40, false)]
    [InlineData(99, true)]
    public void ABuildingTheFeedNamesDestroyedIsForgotten(int fedId, bool goes)
    {
        TFField f = Field(Hud(), TFSpyClass.Saboteur);
        f.StepSeeing(Spy(Mid), TFField.Ctf(), [Building(40, TFThingType.Dispenser, Mid + new AiVector(450f, 0f, 0f))]);
        f.StepHearing(Spy(Mid), TFField.Ctf(), [AiEvent.BuildingDestroyed(f.Bot, new Tick(f.Tick + 1), fedId, ActorId.None)]);
        bool went = false;
        for (int n = 0; n < 40; n++)
        {
            f.StepDrawn(Spy(Mid), TFField.Ctf());
            went |= f.Decider.Doing.Verdict == "to the sap target";
        }

        Assert.Equal(goes, went);
        Assert.Equal(goes ? 0 : 1, Counter(f, "spy.feed_gone"));
        Assert.Equal(1, f.Decider.ClassCounters().Single(c => c.Key == "shared.buildings_fed").Value);   // the feed's line, counted live
    }

    /// <summary>
    /// The Pyros are kept one entry a Pyro: one seen by a nest is still by it after another Pyro, elsewhere, was seen for
    /// nine decides (eight entries a sighting would have lost the first), so the nest first seen a moment later is guarded, and stays so unseen.
    /// The control: no Pyro by it, the nest is the Saboteur's place.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void TheGuardIsKeptPerPyro(bool pyroByIt, bool goes)
    {
        AiVector nest = Mid + new AiVector(450f, 0f, 0f);
        TFField f = Field(Hud(), TFSpyClass.Saboteur);
        if (pyroByIt)
            f.StepDrawn(Spy(Mid), TFField.Ctf(), Enemy(7, nest + new AiVector(100f, 100f, 0f), TFClass.Pyro));
        ActorFacts other = Enemy(8, Mid + new AiVector(-1500f, 0f, 0f), TFClass.Pyro);
        for (int n = 0; n < 9; n++)
            f.StepDrawn(Spy(Mid), TFField.Ctf(), other);
        // The other Pyro killed, so no chase of him takes the Spy elsewhere.
        f.StepSeeing(Spy(Mid), TFField.Ctf(), [Building(40, TFThingType.Sentry, nest)],
                     [AiEvent.SightLost(f.Bot, new Tick(f.Tick + 1), other.Id, other.Origin, default), AiEvent.KillFeed(f.Bot, new Tick(f.Tick + 1), other.Id, new ActorId(3, 1))]);
        // Over the next 3.6 s (the tree leaves the flag run only after its commitment): whether the nest is ever its place.
        bool went = false;
        for (int n = 0; n < 40; n++)
        {
            f.StepDrawn(Spy(Mid), TFField.Ctf());
            went |= f.Decider.Doing.Verdict == "to the sap target";
        }

        Assert.Equal(goes, went);
    }

    /// <summary>
    /// The Saboteur's place is its sap target (the sentry it saw): it goes there. The control: the Backstabber seeing the same
    /// sentry does not, and once the Saboteur reads it sapped the pull is gone.
    /// </summary>
    [Fact]
    public void TheSaboteurGoesForTheSentryItSawUntilItIsSapped()
    {
        ThingFacts sentry = Building(40, TFThingType.Sentry, Mid + new AiVector(450f, 0f, 0f));
        TFField saboteur = Field(Hud(), TFSpyClass.Saboteur);
        saboteur.StepSeeing(Spy(Mid), TFField.Ctf(), [sentry]);
        saboteur.StepDrawn(Spy(Mid), TFField.Ctf());
        Assert.Equal("to the sap target", saboteur.Decider.Doing.Verdict);

        TFField stabber = Field(Hud());
        stabber.StepSeeing(Spy(Mid), TFField.Ctf(), [sentry]);
        stabber.StepDrawn(Spy(Mid), TFField.Ctf());
        Assert.NotEqual("to the sap target", stabber.Decider.Doing.Verdict);

        saboteur.StepSeeing(Spy(Mid), TFField.Ctf(), [sentry with { Flags = (int)TFBuildingFlags.Sapped }]);
        saboteur.StepDrawn(Spy(Mid), TFField.Ctf());
        Assert.NotEqual("to the sap target", saboteur.Decider.Doing.Verdict);
    }

    /// <summary>
    /// A cloaked Spy presses the watch's key short of its sap target (stock uncloaks to sap, tf_bot_spy_sap.cpp:93-96), as
    /// short of a victim; the control: the target far, an enemy near (so the cloak is not dropped for want of one), no press.
    /// </summary>
    [Theory]
    [InlineData(500f, true)]
    [InlineData(1100f, false)]
    public void ACloakedSpyDropsTheCloakShortOfItsSapTarget(float sentryAway, bool presses)
    {
        TFField f = Field(Hud(cloak: 80f, cloaked: true), TFSpyClass.Saboteur);
        IntentCommand i = f.StepSeeing(Spy(Mid), TFField.Ctf(), [Building(40, TFThingType.Sentry, Mid + new AiVector(sentryAway, 0f, 0f))], null,
                                       Enemy(5, Mid + new AiVector(-1000f, 0f, 0f), TFClass.Soldier));
        Assert.Equal(presses, AbilityOf(i) == TFSpyClass.Cloak);
    }

    /// <summary>
    /// A sapper placed is counted when the building the Spy sent its sap at reads sapped within 2 s; then, nothing near
    /// left to sap, the Engineer by it is the victim over a Medic (stock :128-140). The control: a building sapped by
    /// another (no send) counts nothing and moves no victim.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASapperPlacedCountsAndItsEngineerIsTheNextVictim(bool sent)
    {
        AiVector at = Mid + new AiVector(100f, 0f, 0f);
        ThingFacts sentry = Building(40, TFThingType.Sentry, at);
        TFField f = Field(Hud());
        if (sent)
            Assert.Equal(TFSpyClass.Sap, AbilityOf(Look(f, [sentry])));
        // Both past the close range (400 u, where the nearest is taken whatever its worth), the Medic the nearer.
        ActorFacts engineer = Enemy(9, Mid + new AiVector(380f, 250f, 0f), TFClass.Engineer, yaw: 90f), medic = Enemy(6, Mid + new AiVector(0f, -440f, 0f), TFClass.Medic, yaw: 270f);
        f.StepSeeing(Spy(Mid), TFField.Ctf(), [sentry with { Flags = (int)TFBuildingFlags.Sapped }]);
        f.StepSeeing(Spy(Mid), TFField.Ctf(), [sentry with { Flags = (int)TFBuildingFlags.Sapped }], null, engineer, medic);
        Assert.Equal(sent ? 1 : 0, Counter(f, "spy.sappers_placed"));
        Assert.Equal(sent ? engineer.Id : medic.Id, f.Decider.Doing.Target);
    }

    /// <summary>
    /// spy.sapped_fed: a building the Spy sapped that the kill feed then names destroyed (review r3-spy: spy.sapped_gone,
    /// a sapped building unseen 2 s nearby, is no count of buildings destroyed). The line names the Spy as its killer, as
    /// the game's credit does for a sapper's drain (TFBaseObject.CreditKill scores the sapper's builder; review r5-spy-2
    /// F1: the memory dropped a feed line naming the bot itself, so this never counted live). Controls: the same building
    /// sapped by another (no sap sent), and the Spy's sapped building with the feed naming another, count nothing.
    /// </summary>
    [Theory]
    [InlineData(true, 40, 1)]
    [InlineData(false, 40, 0)]
    [InlineData(true, 99, 0)]
    public void ASappedBuildingTheFeedNamesIsTheSpysTally(bool sent, int fedId, int tallied)
    {
        ThingFacts sentry = Building(40, TFThingType.Sentry, Mid + new AiVector(100f, 0f, 0f));
        TFField f = Field(Hud());
        if (sent)
            Assert.Equal(TFSpyClass.Sap, AbilityOf(Look(f, [sentry])));
        f.StepSeeing(Spy(Mid), TFField.Ctf(), [sentry with { Flags = (int)TFBuildingFlags.Sapped }]);
        Assert.Equal(sent ? 1 : 0, Counter(f, "spy.sappers_placed"));
        f.StepHearing(Spy(Mid), TFField.Ctf(), [AiEvent.BuildingDestroyed(f.Bot, new Tick(f.Tick + 1), fedId, f.Bot)]);
        for (int n = 0; n < 3; n++)
            f.StepDrawn(Spy(Mid), TFField.Ctf());
        Assert.Equal(tallied, Counter(f, "spy.sapped_fed"));
        Assert.Equal(fedId == 40 ? 1 : 0, Counter(f, "spy.feed_gone"));
    }
}
