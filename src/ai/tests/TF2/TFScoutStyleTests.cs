using SourceSharp.Ai.Server;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using TF2.Server.Econ;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The Scout's round 3 (round2.md §5, §6; scout.md §2 D, F, H): the thrown secondaries (Mad Milk, the Flying Guillotine),
/// the Milkman's and the Bonk Boy's play, and the counters every Scout plays.
/// </summary>
public sealed class TFScoutStyleTests
{
    private static readonly ActorId Enemy = new(5, 0x4000_0001), Second = new(6, 0x4000_0002), Mate = new(1, 1);
    private static readonly AiVector Mid = new(2048f, 256f, 0f);

    private const int Scattergun = 20, Bat = 22, Milk = 26, Cleaver = 27, Shortstop = 28, Popper = 29, Winger = 30, Atomizer = 31;

    private static readonly WeaponKnowledge Weapons = new([
        .. TFField.Weapons.All,
        new WeaponFacts(Scattergun, "tf_weapon_scattergun", 6, 0.625f, 3f, true, true, 0f),
        new WeaponFacts(Bat, "tf_weapon_bat", 0, 0.5f, 0f, false, false, 0f),
        new WeaponFacts(Milk, "tf_weapon_jar_milk", 0, 0.5f, 0f, false, false, 0f),
        new WeaponFacts(Cleaver, "tf_weapon_cleaver", 0, 0.5f, 0f, false, false, 0f),
        new WeaponFacts(Shortstop, "tf_weapon_handgun_scout_primary", 4, 0.36f, 1f, true, false, 0f),
        new WeaponFacts(Popper, "tf_weapon_soda_popper", 2, 0.3125f, 3f, true, true, 0f),
        new WeaponFacts(Winger, "tf_weapon_handgun_scout_secondary", 5, 0.17f, 1f, true, false, 0f),
        new WeaponFacts(Atomizer, "tf_weapon_bat", 0, 0.5f, 0f, false, false, 0f),
    ]);

    private static TFKitItem Item(TFLoadoutSlot slot, int defindex, string itemClass, int kind) => new(slot, defindex, itemClass, kind, []);

    private static readonly TFKitItem Gun = Item(TFLoadoutSlot.Primary, 13, "tf_weapon_scattergun", Scattergun);
    private static readonly TFKitItem StockBat = Item(TFLoadoutSlot.Melee, 0, "tf_weapon_bat", Bat);

    private static TFHud Harasser(float bar) => new([Gun, Item(TFLoadoutSlot.Secondary, 812, "tf_weapon_cleaver", Cleaver), StockBat],
                                                    [new TFMeter(TFScoutMeters.Bar, bar)], []);

    private static TFHud Milkman(float bar) => new([Item(TFLoadoutSlot.Primary, 220, "tf_weapon_handgun_scout_primary", Shortstop),
                                                    Item(TFLoadoutSlot.Secondary, 222, "tf_weapon_jar_milk", Milk), StockBat],
                                                   [new TFMeter(TFScoutMeters.Bar, bar)], []);

    private static TFHud BonkBoy(float hype = 0f) => new([Item(TFLoadoutSlot.Primary, 448, "tf_weapon_soda_popper", Popper),
                                                          Item(TFLoadoutSlot.Secondary, 449, "tf_weapon_handgun_scout_secondary", Winger),
                                                          Item(TFLoadoutSlot.Melee, 450, "tf_weapon_bat", Atomizer)],
                                                         [new TFMeter(TFScoutMeters.Hype, hype)], []);

    private static TFHud Flanker() => new([Gun, Item(TFLoadoutSlot.Secondary, 23, "tf_weapon_pistol", 21), StockBat], [], []);

    private static ulong SeedFor(string name)
    {
        TFArchetypeTable table = TFScoutClass.Archetypes();
        for (ulong seed = 1; seed < 100_000; seed++)
        {
            if (table.Draw(seed)?.Name == name)
                return seed;
        }

        throw new InvalidOperationException($"no seed draws {name}");
    }

    private static TFField Scout(TFHud hud, string archetype)
        => new(slot: 3, mates: [1, 2], seed: SeedFor(archetype), weapons: Weapons) { Hud = hud };

    private static SelfState Self(int weapon, AiVector? at = null, int clip = 4)
        => TFField.Self(at ?? Mid, health: 125, clip: clip, reserve: 32, weapon: weapon, playerClass: TFClass.Scout);

    private static ActorFacts Foe(ActorId id, AiVector off, TFClass cls = TFClass.Soldier, ActorConditions conds = ActorConditions.None, AiVector velocity = default,
                                  AiAngles facing = default)
        => new(id, Mid + off, velocity, Scattergun, ActorActivity.None, 1f, TFField.Blue, (int)cls, conds, Facing: facing);

    private static ActorFacts Friend(ActorId id, AiVector off, ActorConditions conds = ActorConditions.None)
        => new(id, Mid + off, default, Scattergun, ActorActivity.None, 1f, TFField.Red, (int)TFClass.Soldier, conds);

    private static bool Selects(IntentCommand c, int kind) => c.Action.Kind == ActionKind.SelectWeapon && c.Action.WeaponSlot == EngineBotSelf.ByKind + kind;

    private static long Counter(TFField f, string name) => f.Decider.ClassCounters().Where(kv => kv.Key == name).Select(kv => kv.Value).DefaultIfEmpty(0).Single();

    // ------------------------------------------------------------------ the cleaver

    /// <summary>A full bar and a target in sight at 600 u: the cleaver comes out (scout.md §2 H: 300-1,500 u).</summary>
    [Fact]
    public void AFullBarAndATargetAt600TakesOutTheCleaver()
        => Assert.True(Selects(Scout(Harasser(1f), TFScoutClass.Harasser).StepDrawn(Self(Scattergun), TFField.Ctf(), Foe(Enemy, new(600f, 0f, 0f))), Cleaver));

    /// <summary>Inside 300 u the Scattergun's two shots are the fight: no cleaver.</summary>
    [Fact]
    public void ATargetAt200DrawsNoCleaver()
        => Assert.False(Selects(Scout(Harasser(1f), TFScoutClass.Harasser).StepDrawn(Self(Scattergun), TFField.Ctf(), Foe(Enemy, new(200f, 0f, 0f))), Cleaver));

    /// <summary>A bar not yet full (0.9) throws nothing.</summary>
    [Fact]
    public void ABarShortOfFullDrawsNoCleaver()
        => Assert.False(Selects(Scout(Harasser(0.9f), TFScoutClass.Harasser).StepDrawn(Self(Scattergun), TFField.Ctf(), Foe(Enemy, new(600f, 0f, 0f))), Cleaver));

    /// <summary>
    /// The throw: taken out, then in the hands the aim settles, then one press of the trigger, counted; the look takes the
    /// launch's lift off its arc, under the target's body at 1,000 u.
    /// </summary>
    [Fact]
    public void TheCleaverIsThrownOnceUpItsArc()
    {
        TFField f = Scout(Harasser(1f), TFScoutClass.Harasser);
        ActorFacts foe = Foe(Enemy, new(1000f, 0f, 0f));
        Assert.True(Selects(f.StepDrawn(Self(Scattergun), TFField.Ctf(), foe), Cleaver));
        IntentCommand fired = default;
        for (int i = 0; i < 40 && fired.Action.Kind != ActionKind.Fire; i++)
            fired = f.StepDrawn(Self(Cleaver), TFField.Ctf(), foe);
        Assert.Equal(ActionKind.Fire, fired.Action.Kind);
        Assert.Equal(1, Counter(f, "scout.cleaver_throws"));
        // The throw leaves 5.7 degrees over the look (ten forward parts to one up), more than its fall over 1,000 u: the look is
        // under the body, as a player's (the TSV's evidence: "aimed level it flies over a heavy at 300 u, 10 degrees down it hits").
        Assert.Equal(LookKind.Point, fired.Look.Kind);
        Assert.True(fired.Look.Point.Z < foe.Origin.Z, $"aimed at z {fired.Look.Point.Z} for a body standing at {foe.Origin.Z}");
    }

    /// <summary>The Harasser with its cleaver just taken out at a target 1,000 u off: the first decide, and the field.</summary>
    private static (TFField F, ActorFacts Foe) TakenOut()
    {
        TFField f = Scout(Harasser(1f), TFScoutClass.Harasser);
        ActorFacts foe = Foe(Enemy, new(1000f, 0f, 0f));
        Assert.True(Selects(f.StepDrawn(Self(Scattergun), TFField.Ctf(), foe), Cleaver), "the cleaver was not taken out");
        return (f, foe);
    }

    /// <summary>Seconds since <paramref name="tick"/> on the field's clock (a step is a decide, several ticks).</summary>
    private static float Since(TFField f, int tick) => (f.Tick - tick) * 0.015f;

    /// <summary>Until the cleaver is in the hands nothing is pressed: a second (under the 1.5 s give-up) with the Scattergun still out, no fire.</summary>
    [Fact]
    public void TheCleaverWaitsToBeInHand()
    {
        var (f, foe) = TakenOut();
        int start = f.Tick, fires = 0;
        while (Since(f, start) < 1f)
            fires += f.StepDrawn(Self(Scattergun), TFField.Ctf(), foe).Action.Kind == ActionKind.Fire ? 1 : 0;
        Assert.Equal(0, fires);
    }

    /// <summary>In hand, the aim settles 0.2 s before the press: the fire comes no sooner than 0.2 s after the first decide with it held.</summary>
    [Fact]
    public void TheAimSettlesBeforeThePress()
    {
        var (f, foe) = TakenOut();
        f.StepDrawn(Self(Cleaver), TFField.Ctf(), foe);
        int inHand = f.Tick;
        for (int i = 0; f.StepDrawn(Self(Cleaver), TFField.Ctf(), foe).Action.Kind != ActionKind.Fire; i++)
            Assert.True(i < 100, "never thrown");
        Assert.True(Since(f, inHand) >= ScoutThrowSettle - 0.001f, $"thrown {Since(f, inHand):F3} s after it came to hand");
    }

    /// <summary>The settle as the play states it (TFScoutThrows' ThrowAimSeconds).</summary>
    private const float ScoutThrowSettle = 0.2f;

    /// <summary>Throws the cleaver: taken out, in hand, the press; answers the field with the bar then emptied (the throw spent it).</summary>
    private static (TFField F, ActorFacts Foe) Thrown()
    {
        var (f, foe) = TakenOut();
        for (int i = 0; f.StepDrawn(Self(Cleaver), TFField.Ctf(), foe).Action.Kind != ActionKind.Fire; i++)
            Assert.True(i < 100, "never thrown");
        return (f, foe);
    }

    /// <summary>
    /// One throw, then 3 s before the next: with the bar spent and the Scattergun back, a bar full again at once draws no
    /// cleaver for 2.9 s, and does within a second after.
    /// </summary>
    [Fact]
    public void AThrowIsOneThenThreeSecondsApart()
    {
        var (f, foe) = Thrown();
        f.Hud = Harasser(0f);
        f.StepDrawn(Self(Cleaver), TFField.Ctf(), foe);
        int ended = f.Tick;
        f.Hud = Harasser(1f);
        int soon = 0;
        bool later = false;
        while (Since(f, ended) < 4f)
        {
            bool took = Selects(f.StepDrawn(Self(Scattergun), TFField.Ctf(), foe), Cleaver);
            if (Since(f, ended) < 2.9f)
                soon += took ? 1 : 0;
            else
                later |= took;
        }

        Assert.Equal((0, true), (soon, later));
        Assert.Equal(1, Counter(f, "scout.cleaver_throws"));
    }

    /// <summary>Pressed and still in hand with the bar full (the throw did not go): the press is held again, and the throw gives up after 1.5 s.</summary>
    [Fact]
    public void AThrowThatDidNotGoIsPressedAgainThenGivenUp()
    {
        var (f, foe) = Thrown();
        int pressed = f.Tick, early = 0, decides = 0;
        while (Since(f, pressed) < 1.4f)
        {
            decides++;
            early += f.StepDrawn(Self(Cleaver), TFField.Ctf(), foe).Action.Kind == ActionKind.Fire ? 1 : 0;
        }

        Assert.True(early == decides && decides > 5, $"{early} of {decides} decides in the first 1.4 s pressed again");
        while (Since(f, pressed) < 1.7f)
            f.StepDrawn(Self(Cleaver), TFField.Ctf(), foe);
        Assert.NotEqual("cleaver", f.Decider.Doing.Verdict);
    }

    /// <summary>The hands back on the Scattergun after the press end the throw at once: the next decide's verdict is no longer the throw's.</summary>
    [Fact]
    public void TheHandsBackEndTheThrow()
    {
        var (f, foe) = Thrown();
        f.StepDrawn(Self(Scattergun), TFField.Ctf(), foe);
        f.StepDrawn(Self(Scattergun), TFField.Ctf(), foe);
        Assert.NotEqual("cleaver", f.Decider.Doing.Verdict);
    }

    // ------------------------------------------------------------------ the milk

    /// <summary>Two enemies within the milk's 200 u splash at 600 u: the milk comes out.</summary>
    [Fact]
    public void TwoEnemiesInTheSplashTakeOutTheMilk()
        => Assert.True(Selects(Scout(Milkman(1f), TFScoutClass.Milkman).StepDrawn(Self(Shortstop), TFField.Ctf(), Foe(Enemy, new(600f, 0f, 0f)),
                                                                                  Foe(Second, new(650f, 60f, 0f))), Milk));

    /// <summary>One enemy alone at 600 u is no milk's mark.</summary>
    [Fact]
    public void ALoneEnemyDrawsNoMilk()
        => Assert.False(Selects(Scout(Milkman(1f), TFScoutClass.Milkman).StepDrawn(Self(Shortstop), TFField.Ctf(), Foe(Enemy, new(600f, 0f, 0f))), Milk));

    /// <summary>A pair already milked (S4's condition in the view) draws no second milk.</summary>
    [Fact]
    public void AMilkedPairDrawsNoMilk()
        => Assert.False(Selects(Scout(Milkman(1f), TFScoutClass.Milkman).StepDrawn(Self(Shortstop), TFField.Ctf(),
                                                                                   Foe(Enemy, new(600f, 0f, 0f), conds: ActorConditions.Milked),
                                                                                   Foe(Second, new(650f, 60f, 0f), conds: ActorConditions.Milked)), Milk));

    /// <summary>A pair of which one is milked already is one fresh enemy: no milk.</summary>
    [Fact]
    public void AHalfMilkedPairDrawsNoMilk()
        => Assert.False(Selects(Scout(Milkman(1f), TFScoutClass.Milkman).StepDrawn(Self(Shortstop), TFField.Ctf(), Foe(Enemy, new(600f, 0f, 0f)),
                                                                                   Foe(Second, new(650f, 60f, 0f), conds: ActorConditions.Milked)), Milk));

    /// <summary>A burning teammate at 400 u: the milk comes out for him (it puts him out), and the throw counts as a mate's.</summary>
    [Fact]
    public void ABurningTeammateTakesOutTheMilk()
    {
        TFField f = Scout(Milkman(1f), TFScoutClass.Milkman);
        Assert.True(Selects(f.StepDrawn(Self(Shortstop), TFField.Ctf(), Friend(Mate, new(400f, 0f, 0f), ActorConditions.Burning)), Milk));
        Assert.Equal(1, Counter(f, "scout.milk_mates"));
    }

    /// <summary>The control: the same teammate not burning draws no milk.</summary>
    [Fact]
    public void ATeammateNotBurningDrawsNoMilk()
        => Assert.False(Selects(Scout(Milkman(1f), TFScoutClass.Milkman).StepDrawn(Self(Shortstop), TFField.Ctf(), Friend(Mate, new(400f, 0f, 0f))), Milk));

    /// <summary>
    /// A teammate the bot has unmasked as a Spy (the bump cue on a disguise's alias row): the milk comes out for him. The
    /// control: the same drawn teammate, never bumped, draws none.
    /// </summary>
    [Fact]
    public void AnUnmaskedSpyDrawsTheMilk()
    {
        bool Milks(bool bump)
        {
            TFField f = Scout(Milkman(1f), TFScoutClass.Milkman);
            var drawn = new ActorFacts(ActorId.Alias(6, 1), Mid + new AiVector(400f, 0f, 0f), default, Scattergun, ActorActivity.None, 1f, TFField.Red,
                                       (int)TFClass.Medic, NameSlot: 6);
            f.StepHearing(Self(Shortstop), TFField.Ctf(), [AiEvent.SightGained(f.Bot, new Tick(f.Tick + 1), drawn.Id, drawn.Origin, default, 1f)], drawn);
            bool took = bump && Selects(f.StepHearing(Self(Shortstop), TFField.Ctf(), [AiEvent.Bumped(f.Bot, new Tick(f.Tick + 1), drawn.Id, drawn.Origin)], drawn), Milk);
            for (int i = 0; i < 3; i++)
                took |= Selects(f.StepDrawn(Self(Shortstop), TFField.Ctf(), drawn), Milk);
            return took;
        }

        Assert.Equal((false, true), (Milks(bump: false), Milks(bump: true)));
    }

    // ------------------------------------------------------------------ the Milkman and the Bonk Boy

    /// <summary>The Milkman at 900 u from his target with no teammate in sight holds his range; with one 300 u off he closes.</summary>
    [Fact]
    public void TheMilkmanClosesOnlyWithATeammateNear()
    {
        TFField alone = Scout(Milkman(0f), TFScoutClass.Milkman), backed = Scout(Milkman(0f), TFScoutClass.Milkman);
        alone.StepDrawn(Self(Shortstop), TFField.Ctf(), Foe(Enemy, new(900f, 0f, 0f)));
        backed.StepDrawn(Self(Shortstop), TFField.Ctf(), Foe(Enemy, new(900f, 0f, 0f)), Friend(Mate, new(-300f, 0f, 0f)));
        Assert.Equal(("holding range", "closing"), (alone.Decider.Doing.Verdict, backed.Decider.Doing.Verdict));
    }

    /// <summary>The control: a Flanker alone closes on the same target (its band's far edge 350 u).</summary>
    [Fact]
    public void AFlankerAloneCloses()
    {
        TFField f = Scout(Flanker(), TFScoutClass.Flanker);
        f.StepDrawn(Self(Scattergun), TFField.Ctf(), Foe(Enemy, new(900f, 0f, 0f)));
        Assert.Equal("closing", f.Decider.Doing.Verdict);
    }

    /// <summary>Runs a watched fight at <paramref name="dist"/> u and answers the hops on the ground and the second jumps in the air.</summary>
    private static (int Ground, int Air) FightJumps(TFField f, int weapon, float dist, int decides, TFClass cls = TFClass.Pyro)
    {
        int ground = 0, air = 0, airborne = 0;
        for (int i = 0; i < decides; i++)
        {
            SelfState self = Self(weapon);
            if (airborne > 0)
                self = self with { Flags = SelfFlags.Alive, Origin = self.Origin + new AiVector(0f, 0f, 40f) };
            IntentCommand c = f.StepDrawn(self, TFField.Ctf(), Foe(Enemy, new(dist, 0f, 0f), cls, facing: new AiAngles(0f, 180f, 0f)));
            bool jumped = c.Move.Kind == MoveKind.Jump;
            if (jumped && airborne > 0)
                air++;
            else if (jumped)
                ground++;
            airborne = jumped && airborne == 0 ? 2 : Math.Max(0, airborne - 1);
        }

        return (ground, air);
    }

    /// <summary>The Bonk Boy hops more in a close fight than a Flanker on the same seedless rhythm count (scout.md §2 F: "jumps much more").</summary>
    [Fact]
    public void TheBonkBoyHopsMoreThanTheFlanker()
    {
        int boy = FightJumps(Scout(BonkBoy(), TFScoutClass.BonkBoy), Popper, 200f, 2000).Ground;
        int flanker = FightJumps(Scout(Flanker(), TFScoutClass.Flanker), Scattergun, 200f, 2000).Ground;
        Assert.True(boy > flanker * 1.2f, $"{boy} hops against the Flanker's {flanker}");
    }

    /// <summary>Against a Soldier close in the Bonk Boy still doubles its hops (it fights airborne); the Flanker never does.</summary>
    [Fact]
    public void TheBonkBoyDoublesItsHopsAgainstASoldier()
        => Assert.True(FightJumps(Scout(BonkBoy(), TFScoutClass.BonkBoy), Popper, 200f, 1000, TFClass.Soldier).Air > 0);

    /// <summary>The Soda Popper in hand with its hype full and a target at 500 u: the alt-fire drinks it; at 99 it does not.</summary>
    [Fact]
    public void AFullHypeIsDrunkWithATargetNear()
    {
        IntentCommand full = Scout(BonkBoy(100f), TFScoutClass.BonkBoy).StepDrawn(Self(Popper), TFField.Ctf(), Foe(Enemy, new(500f, 0f, 0f)));
        IntentCommand short_ = Scout(BonkBoy(99f), TFScoutClass.BonkBoy).StepDrawn(Self(Popper), TFField.Ctf(), Foe(Enemy, new(500f, 0f, 0f)));
        Assert.Equal((ActionKind.AltFire, false), (full.Action.Kind, short_.Action.Kind == ActionKind.AltFire));
    }

    /// <summary>The Bonk Boy takes a Soldier at 900 u over a Heavy at 700 u (its counter: it avoids Heavies); the Flanker the Heavy.</summary>
    [Fact]
    public void TheBonkBoyPassesOverAHeavy()
    {
        ActorFacts heavy = Foe(Enemy, new(700f, 0f, 0f), TFClass.HeavyWeapons), soldier = Foe(Second, new(900f, 100f, 0f));
        TFField boy = Scout(BonkBoy(), TFScoutClass.BonkBoy), flanker = Scout(Flanker(), TFScoutClass.Flanker);
        boy.StepDrawn(Self(Popper), TFField.Ctf(), heavy, soldier);
        flanker.StepDrawn(Self(Scattergun), TFField.Ctf(), heavy, soldier);
        Assert.Equal((Second, Enemy), (boy.Decider.Doing.Target, flanker.Decider.Doing.Target));
    }

    // ------------------------------------------------------------------ counters (round2.md §6)

    /// <summary>A Soldier in the air off a blast at 700 u is taken over a grounded one at 600 u (hitscan answers the Paratrooper); grounded both, the nearer.</summary>
    [Fact]
    public void AnAirborneSoldierIsTakenFirst()
    {
        ActorId Picks(ActorConditions far)
        {
            TFField f = Scout(Flanker(), TFScoutClass.Flanker);
            f.StepDrawn(Self(Scattergun), TFField.Ctf(), Foe(Enemy, new(600f, 0f, 0f)), Foe(Second, new(700f, 100f, 0f), conds: far));
            return f.Decider.Doing.Target;
        }

        Assert.Equal((Second, Enemy), (Picks(ActorConditions.BlastAirborne), Picks(ActorConditions.None)));
    }

    /// <summary>A Demoman charging at the bot (750 u/s, 600 u off, the bot 40 u to one side of his run): the Scout steps across his run, to the side it stands; walking at it (280 u/s), no.</summary>
    [Fact]
    public void AChargingKnightIsSteppedAside()
    {
        string Verdict(float speed, out IntentCommand c)
        {
            TFField f = Scout(Flanker(), TFScoutClass.Flanker);
            c = f.StepDrawn(Self(Scattergun), TFField.Ctf(), Foe(Enemy, new(600f, -40f, 0f), TFClass.Demoman, velocity: new AiVector(-speed, 0f, 0f)));
            return f.Decider.Doing.Verdict;
        }

        string charged = Verdict(750f, out IntentCommand step), walked = Verdict(280f, out _);
        Assert.Equal("out of the charge", charged);
        Assert.NotEqual("out of the charge", walked);
        // The bot stands 40 u to +y of his line: the step across it goes on that way, out of it soonest.
        Assert.True(MathF.Abs(step.Move.Direction.X) < 0.1f && step.Move.Direction.Y > 0.9f, $"stepped {step.Move.Direction}");
    }
}
