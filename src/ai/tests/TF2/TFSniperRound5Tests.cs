using SourceSharp.Ai.Server;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using SourceSharp.Shared;
using TF2.Server.Econ;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The Sniper's wave 5 (batch 13's open rows): a team's Snipers start apart when stock's band has fewer spots than there are
/// Snipers; the Bushwacka's jar reaches no further than its swing, and the bot closes behind its crit jar.
/// </summary>
public sealed class TFSniperRound5Tests
{
    private static readonly AiVector Middle = new(2048f, 256f, 0f);
    private static readonly ActorId A = new(5, 0x4000_0001);

    private static TFKitItem Item(TFLoadoutSlot slot, int defindex, string itemClass, int kind, params TFOwnKitAttribute[] attributes)
        => new(slot, defindex, itemClass, kind, [.. attributes]);

    /// <summary>The Jarate kit with the Bushwacka (its minicrits_become_crits).</summary>
    private static TFHud Bushwacka(float jarMeter)
        => new([Item(TFLoadoutSlot.Primary, 14, "tf_weapon_sniperrifle", TFSniperPlayTests.Rifle),
                Item(TFLoadoutSlot.Secondary, 58, "tf_weapon_jar", TFSniperPlayTests.JarKind),
                Item(TFLoadoutSlot.Melee, 232, "tf_weapon_club", TFSniperPlayTests.Kukri, new TFOwnKitAttribute("minicrits_become_crits", 1f))],
               [new TFMeter(TFSniperMeters.Zoomed, 0f), new TFMeter(TFSniperMeters.Charge, 0f), new TFMeter(TFSniperMeters.Jar, jarMeter)], []);

    private static TFField Jarate() => new(seed: TFSniperPlayTests.SeedOf(TFSniperClass.Jarate), weapons: TFSniperPlayTests.Weapons);

    private static ActorFacts Soldier(float distance) => TFSniperPlayTests.Drawn(A, Middle + new AiVector(distance, 0f, 0f), TFClass.Soldier);

    private static IntentCommand Step(TFField f, int weapon, float jarMeter, float distance)
    {
        f.Hud = Bushwacka(jarMeter);
        return f.StepDrawn(TFSniperPlayTests.Me(Middle, weapon), TFField.Ctf(), Soldier(distance));
    }

    private static bool Takes(in IntentCommand i, int kind) => i.Action.Kind == ActionKind.SelectWeapon && i.Action.WeaponSlot == EngineBotSelf.ByKind + kind;

    private static bool Closes(in IntentCommand i) => i.Move.Kind != MoveKind.Hold && i.Move.Direction.X > 0f;

    // ------------------------------------------------------------------ the Bushwacka's footwork

    /// <summary>
    /// A lone enemy 350 u off, the jar ready: no crit jar, for the swing is taken only within 300 u (the jar reached 450 u, so
    /// a man soaked at 300 to 450 u was never swung at); at 250 u the jar comes out.
    /// </summary>
    [Fact]
    public void TheCritJarReachesNoFurtherThanTheSwing()
    {
        bool Jars(float distance)
        {
            TFField f = Jarate();
            return Enumerable.Range(0, 6).Select(_ => Step(f, TFSniperPlayTests.Rifle, 1f, distance)).Any(i => Takes(in i, TFSniperPlayTests.JarKind));
        }

        Assert.Equal((false, true), (Jars(350f), Jars(250f)));
    }

    /// <summary>
    /// A lone enemy 250 u off, the jar ready and being taken out for the crit: the bot closes on him, where the rifle's footwork
    /// inside 400 u backs off.
    /// </summary>
    [Fact]
    public void TakingOutTheCritJarTheBotCloses()
    {
        TFField f = Jarate();
        IntentCommand first = Step(f, TFSniperPlayTests.Rifle, 1f, 250f);
        Assert.True(Takes(in first, TFSniperPlayTests.JarKind), $"{first.Action.Kind} {first.Action.WeaponSlot}");
        for (int n = 0; n < 4; n++)
        {
            IntentCommand i = Step(f, TFSniperPlayTests.Rifle, 1f, 250f);
            Assert.True(Closes(in i), $"decide {n}: {i.Move.Kind} along {i.Move.Direction} ({f.Decider.Doing.Verdict})");
        }
    }

    /// <summary>
    /// The crit jar thrown at 250 u and the hands back on the rifle, the soak not yet shown: the bot keeps closing for the jar's
    /// flight and the soak's showing (0.6 s), then backs off as the rifle does when nothing came of it.
    /// </summary>
    [Fact]
    public void AfterTheCritJarItClosesForTheFlightThenBacksOff()
    {
        TFField f = Jarate();
        bool thrown = false;
        for (int n = 0; n < 12 && !thrown; n++)
            thrown = Step(f, TFSniperPlayTests.JarKind, 1f, 250f).Action.Kind == ActionKind.Fire;
        Assert.True(thrown, "no throw");
        // The meter emptied and the rifle back: the throw ends at the first decide, and five decides of 0.09 s stay in the window.
        for (int n = 1; n <= 5; n++)
        {
            IntentCommand next = Step(f, TFSniperPlayTests.Rifle, 0f, 250f);
            Assert.True(Closes(in next), $"{n} decides after the throw: {next.Move.Kind} along {next.Move.Direction} ({f.Decider.Doing.Verdict})");
        }

        for (int n = 0; n < 8; n++)
            Step(f, TFSniperPlayTests.Rifle, 0f, 250f);
        Assert.Equal("backing off (too near)", f.Decider.Doing.Verdict);
    }

    /// <summary>
    /// The crit jar thrown at one Soldier, who is then out of sight while another, dry, stands 250 u off: the close behind the
    /// jar is for the man it went at, so the bot backs off from the other (review r5-snp2: the 0.6 s closed on whatever target
    /// was inside 350 u).
    /// </summary>
    [Fact]
    public void TheCloseBehindACritJarIsForItsMarkAlone()
    {
        TFField f = Jarate();
        bool thrown = false;
        for (int n = 0; n < 12 && !thrown; n++)
            thrown = Step(f, TFSniperPlayTests.JarKind, 1f, 250f).Action.Kind == ActionKind.Fire;
        Assert.True(thrown, "no throw");
        var other = TFSniperPlayTests.Drawn(new ActorId(6, 0x4000_0001), Middle + new AiVector(250f, 60f, 0f), TFClass.Soldier);
        for (int n = 1; n <= 5; n++)
        {
            f.Hud = Bushwacka(0f);
            f.StepDrawn(TFSniperPlayTests.Me(Middle, TFSniperPlayTests.Rifle), TFField.Ctf(), other);
            Assert.NotEqual("closing behind a crit jar", f.Decider.Doing.Verdict);
        }
    }

    /// <summary>The bow (a weapon table with it) for a pinned Huntsman with the Bushwacka.</summary>
    private static readonly WeaponKnowledge BowWeapons = new([
        .. TFSniperPlayTests.Weapons.All,
        new WeaponFacts(TFSniperBowTests.Bow, TFSniperKit.BowClass, 0, 2f, 0f, false, false, 2600f, ProjectileGravity: 80f, ChargeSeconds: 1f),
    ]);

    private static TFHud BowAndBushwacka(float draw, float jarMeter = 0f)
        => new([Item(TFLoadoutSlot.Primary, 56, TFSniperKit.BowClass, TFSniperBowTests.Bow),
                Item(TFLoadoutSlot.Secondary, 58, "tf_weapon_jar", TFSniperPlayTests.JarKind),
                Item(TFLoadoutSlot.Melee, 232, "tf_weapon_club", TFSniperPlayTests.Kukri, new TFOwnKitAttribute("minicrits_become_crits", 1f))],
               [new TFMeter(TFSniperMeters.Zoomed, 0f), new TFMeter(TFSniperMeters.Charge, 0f), new TFMeter(TFSniperMeters.Jar, jarMeter),
                new TFMeter(TFSniperMeters.Draw, draw)], []);

    /// <summary>
    /// A Huntsman with the Bushwacka throws its crit jar at a dry Soldier 250 u off, and the bow is back in hand, undrawn: for the
    /// jar's flight it closes, where the bow's footwork inside 300 u backs off (review r5-snp2 section 2.2).
    /// </summary>
    [Fact]
    public void AfterItsCritJarAHuntsmanClosesWithTheBowBackInHand()
    {
        TFField f = new(seed: TFSniperPlayTests.SeedOf(TFSniperClass.Huntsman), weapons: BowWeapons);
        var dry = TFSniperPlayTests.Drawn(A, Middle + new AiVector(250f, 0f, 0f), TFClass.Soldier);
        bool thrown = false;
        for (int n = 0; n < 12 && !thrown; n++)
        {
            f.Hud = BowAndBushwacka(0f, jarMeter: 1f);
            thrown = f.StepDrawn(TFSniperPlayTests.Me(Middle, TFSniperPlayTests.JarKind), TFField.Ctf(), dry).Action.Kind == ActionKind.Fire;
        }

        Assert.True(thrown, "no throw");
        for (int n = 1; n <= 5; n++)
        {
            f.Hud = BowAndBushwacka(0f);
            IntentCommand i = f.StepDrawn(TFSniperPlayTests.Me(Middle, TFSniperBowTests.Bow), TFField.Ctf(), dry);
            Assert.True(Closes(in i), $"{n} decides after the throw: {i.Move.Kind} along {i.Move.Direction} ({f.Decider.Doing.Verdict})");
        }
    }

    /// <summary>
    /// A Huntsman with the Bushwacka (no archetype deals it; a pin can), the bow drawn, a soaked Soldier 250 u off: the bow is
    /// kept and the feet are the draw's (still), not the crit swing's walk in (review r3-snp point 7: the closing branch ran
    /// before the bow's); with the bow not drawn it closes for the swing.
    /// </summary>
    [Fact]
    public void ADrawnBowStandsForTheDrawNotTheCritSwing()
    {
        IntentCommand Decide(float draw)
        {
            TFField f = new(seed: TFSniperPlayTests.SeedOf(TFSniperClass.Huntsman), weapons: BowWeapons);
            var soaked = TFSniperPlayTests.Drawn(A, Middle + new AiVector(250f, 0f, 0f), TFClass.Soldier, conditions: ActorConditions.Jarated);
            IntentCommand i = default;
            for (int n = 0; n < 3; n++)
            {
                f.Hud = BowAndBushwacka(draw);
                i = f.StepDrawn(TFSniperPlayTests.Me(Middle, TFSniperBowTests.Bow), TFField.Ctf(), soaked);
            }

            return i;
        }

        IntentCommand drawn = Decide(0.5f), loose = Decide(0f);
        Assert.Equal(MoveKind.Hold, drawn.Move.Kind);
        Assert.True(Closes(in loose), $"undrawn: {loose.Move.Kind} along {loose.Move.Direction}");
    }

    // ------------------------------------------------------------------ the jar's look

    /// <summary>
    /// The angle between the view and the throw's look when a group jar goes at two Soldiers 800 u off crossing at 300 u/s,
    /// the view stepped each tick by a real <see cref="HumanMotion"/> toward the sent look with the applier's own stimulus
    /// (<see cref="BotCommandApplier.StimulusOf"/>), and the jar out a decide after it is asked for; null when no jar went.
    /// </summary>
    private static float? JarViewErrorAtTheThrow()
    {
        TFField f = new(seed: TFSniperPlayTests.SeedOf(TFSniperClass.Jarate), weapons: TFSniperPlayTests.Weapons);
        var motion = new HumanMotion(MotionCurves.For(SkillPresets.TryGet("hard", out SkillProfile? p) ? p! : throw new InvalidOperationException(), f.Params),
                                     new AiRandom(99));
        var run = new AiVector(0f, 300f, 0f);
        AiVector eye = Middle + new AiVector(0f, 0f, 75f);
        int weapon = TFSniperPlayTests.Rifle;
        IntentCommand intent = default;
        for (int t = 0; t < 600; t++)
        {
            if (t % DecideSchedule.Period == 0)
            {
                float s = t * 0.015f;
                ActorFacts a = TFSniperPlayTests.Drawn(A, Middle + new AiVector(800f, -400f + run.Y * s, 0f), TFClass.Soldier) with { Velocity = run };
                ActorFacts b = TFSniperPlayTests.Drawn(new ActorId(6, 0x4000_0001), Middle + new AiVector(860f, -340f + run.Y * s, 0f), TFClass.Soldier) with { Velocity = run };
                f.Hud = TFSniperPlayTests.Kit(jar: true);
                intent = f.StepDrawn(TFSniperPlayTests.Me(Middle, weapon) with { Eye = motion.View }, TFField.Ctf(), a, b);
                if (weapon == TFSniperPlayTests.JarKind && intent.Action.Kind == ActionKind.Fire)
                {
                    AiAngles want = BotCommandApplier.AnglesTo(eye, intent.Look.Point);
                    return MathF.Max(MathF.Abs(HumanMotion.AngleDelta(motion.View.Yaw, want.Yaw)), MathF.Abs(motion.View.Pitch - want.Pitch));
                }

                if (Takes(in intent, TFSniperPlayTests.JarKind))
                    weapon = TFSniperPlayTests.JarKind;
            }

            LookIntent look = intent.Look;
            motion.Step(BotCommandApplier.AnglesTo(eye, look.Point), BotCommandApplier.StimulusOf(in look), 0.015f);
        }

        return null;
    }

    /// <summary>
    /// A group jar at two Soldiers crossing at 300 u/s, 800 u off: the view is on the throw's look (within 2 degrees) when the
    /// jar goes. The look names its mark, so the applier holds one stimulus while the point moves, and leads by the view's
    /// tracking lag (the Scout's cleaver review, r5-sct2 finding 1: a point look with no actor was a new stimulus each decide,
    /// and the view never turned).
    /// </summary>
    [Fact]
    public void TheViewIsOnTheJarsLookWhenItGoesAtACrossingPair()
    {
        float? error = JarViewErrorAtTheThrow();
        Assert.True(error is { } e && e <= 2f, $"view {error:F2} degrees off the look at the throw");
    }

    /// <summary>
    /// The jar's look at the first decide with the jar out, at two Soldiers 800 u off crossing at 300 u/s, with the view always
    /// on the last look (no motion, so both arms decide the same ticks) and a tracking lag of <paramref name="lagMs"/>.
    /// </summary>
    private static AiVector? JarLookWithLag(float lagMs)
    {
        TFField f = new(seed: TFSniperPlayTests.SeedOf(TFSniperClass.Jarate), weapons: TFSniperPlayTests.Weapons, tune: p => p with { TrackingLagMs = lagMs });
        var run = new AiVector(0f, 300f, 0f);
        int weapon = TFSniperPlayTests.Rifle;
        for (int n = 0; n < 20; n++)
        {
            float s = n * DecideSchedule.Period * 0.015f;
            ActorFacts a = TFSniperPlayTests.Drawn(A, Middle + new AiVector(800f, -400f + run.Y * s, 0f), TFClass.Soldier) with { Velocity = run };
            ActorFacts b = TFSniperPlayTests.Drawn(new ActorId(6, 0x4000_0001), Middle + new AiVector(860f, -340f + run.Y * s, 0f), TFClass.Soldier) with { Velocity = run };
            f.Hud = TFSniperPlayTests.Kit(jar: true);
            IntentCommand i = f.StepDrawn(TFSniperPlayTests.Me(Middle, weapon), TFField.Ctf(), a, b);
            if (weapon == TFSniperPlayTests.JarKind)
                return i.Look.Point;
            if (Takes(in i, TFSniperPlayTests.JarKind))
                weapon = TFSniperPlayTests.JarKind;
        }

        return null;
    }

    /// <summary>
    /// The jar's look leads a crossing pair by the view's own tracking lag: with 150 ms it is further along their run (+y) than
    /// with none, by their run times the lag scaled by the bot's lead skill (more than 10 u at 300 u/s), and no further across.
    /// </summary>
    [Fact]
    public void TheJarsLookLeadsACrossingPairByTheViewsLag()
    {
        AiVector? lagged = JarLookWithLag(150f), none = JarLookWithLag(0f);
        Assert.True(lagged is { } l && none is { } z && l.Y - z.Y > 10f && MathF.Abs(l.X - z.X) < 1f, $"lag 150 ms {lagged}, none {none}");
    }

    // ------------------------------------------------------------------ stock's band

    private static float Flat(AiVector a, AiVector b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>A spawn 656 u off the middle's line, below x 1,000: the vantages about 1,000 u down the field from the middle are from 350 to 800 u nearer it than the middle is.</summary>
    private static readonly AiVector SideSpawn = new(1000f, -400f, 0f);

    /// <summary>
    /// Stock's band is tolerance-limited when attacking (tf_bot.cpp:55, 750 u): with the spawn off to the side, a kept vantage
    /// 1,000 u or more from the objective but under 750 u nearer the spawn than the objective is not in the band, and one
    /// 750 u nearer or more is.
    /// </summary>
    [Fact]
    public void AnAttackersBandSpotIsSevenFiftyNearerItsSpawn()
    {
        var spots = TFSniperSpots.Find(TFField.Floor(), null, null, Middle, SideSpawn, attack: true);
        float objective = Flat(Middle, SideSpawn);
        bool Far(TFSniperSpot s) => s.At.DistanceTo(Middle) >= TFSniperSpots.StockRangeUnits;
        Assert.Contains(spots, s => Far(s) && Flat(s.At, SideSpawn) > objective - TFSniperSpots.StockAttackBackUnits);
        Assert.Contains(spots, s => Far(s) && Flat(s.At, SideSpawn) <= objective - TFSniperSpots.StockAttackBackUnits);
        Assert.All(spots, s => Assert.True(s.StockBand == (Far(s) && Flat(s.At, SideSpawn) <= objective - TFSniperSpots.StockAttackBackUnits),
                                           $"{s.At}: {s.At.DistanceTo(Middle):F0} u off, {objective - Flat(s.At, SideSpawn):F0} u nearer, band {s.StockBand}"));
    }

    /// <summary>A defender's band has no such tolerance: every vantage 1,000 u or more from its objective is in it, wherever its spawn.</summary>
    [Fact]
    public void ADefendersBandIsTheRangeAlone()
    {
        var spots = TFSniperSpots.Find(TFField.Floor(), null, null, Middle, SideSpawn, attack: false);
        Assert.Contains(spots, s => s.At.DistanceTo(Middle) >= TFSniperSpots.StockRangeUnits
                                    && Flat(s.At, SideSpawn) > Flat(Middle, SideSpawn) - TFSniperSpots.StockAttackBackUnits);
        Assert.All(spots, s => Assert.Equal(s.At.DistanceTo(Middle) >= TFSniperSpots.StockRangeUnits, s.StockBand));
    }

    // ------------------------------------------------------------------ the first spot

    /// <summary>
    /// One spot in stock's band, six kept, two Snipers on the team: the first takes the band's spot and the second one past it,
    /// whatever either's draw and coin (it was the band's one spot for both); the second's coin picks among the five past it.
    /// </summary>
    [Fact]
    public void WithOneBandSpotTwoSnipersStartApart()
    {
        int[] coins = [0, 1, 2, 3, 5, 7, 11, 40];
        int[] firsts = [.. coins.Select(c => TFSniperClass.FirstSpot(stock: 1, n: 6, draw: c, rank: 0, snipers: 2, coin: c))];
        int[] seconds = [.. coins.Select(c => TFSniperClass.FirstSpot(stock: 1, n: 6, draw: c + 1, rank: 1, snipers: 2, coin: c))];
        Assert.All(firsts, f => Assert.Equal(0, f));
        Assert.All(seconds, x => Assert.InRange(x, 1, 5));
        Assert.True(seconds.Distinct().Count() > 1, $"the second Sniper always took {seconds[0]}");
    }

    private static readonly int[] EightCoins = [.. Enumerable.Range(0, 8)];

    /// <summary>Four spots in stock's band, two Snipers: the first Sniper does not start at the band's first spot every time (review r5-snp2: with a team, rank % n had no coin).</summary>
    [Fact]
    public void ATeamsFirstSniperIsDrawnAmongItsBandSpots()
        => Assert.Equal(new[] { 0, 1, 2, 3 }, EightCoins.Select(c => TFSniperClass.FirstSpot(stock: 4, n: 6, draw: 0, rank: 0, snipers: 2, coin: c)).Distinct().Order().ToArray());

    /// <summary>The second Sniper keeps to the band too, under every coin.</summary>
    [Fact]
    public void ATeamsSecondSniperKeepsToTheBand()
        => Assert.All(EightCoins, c => Assert.InRange(TFSniperClass.FirstSpot(stock: 4, n: 6, draw: 0, rank: 1, snipers: 2, coin: c), 0, 3));

    /// <summary>Under every coin the two take different spots.</summary>
    [Fact]
    public void ATeamsTwoSnipersTakeDifferentBandSpots()
        => Assert.All(EightCoins, c => Assert.NotEqual(TFSniperClass.FirstSpot(4, 6, 0, rank: 0, snipers: 2, coin: c), TFSniperClass.FirstSpot(4, 6, 0, rank: 1, snipers: 2, coin: c)));

    /// <summary>
    /// Over lists of 1 to 12 spots, every band length, 2 to 6 Snipers (no more than spots) and 200 team coins: every rank's spot
    /// is in the list, no two ranks take one under a coin, and every band spot is some rank's under some coin (review b22 S4: the
    /// floored stride left band spots unused, and with a band of three the first Sniper never left spot 0).
    /// </summary>
    [Fact]
    public void ATeamsSpotsAreInRangeApartAndUseTheWholeBand()
    {
        for (int n = 1; n <= 12; n++)
        {
            for (int stock = 0; stock <= n; stock++)
            {
                for (int snipers = 2; snipers <= Math.Min(6, n); snipers++)
                {
                    string at = $"n {n}, band {stock}, {snipers} Snipers";
                    var used = new HashSet<int>();
                    for (int c = 0; c < 200; c++)
                    {
                        int[] spots = [.. Enumerable.Range(0, snipers).Select(r => TFSniperClass.FirstSpot(stock, n, 0, r, snipers, c))];
                        Assert.All(spots, i => Assert.InRange(i, 0, n - 1));
                        Assert.True(spots.Distinct().Count() == snipers, $"{at}, coin {c}: two ranks share a spot ({string.Join(",", spots)})");
                        used.UnionWith(spots);
                    }

                    Assert.True(Enumerable.Range(0, stock).All(used.Contains), $"{at}: a band spot no rank takes");
                }
            }
        }
    }

    /// <summary>
    /// Snipers who count the team differently never meet when their ranks differ (review b22 S5): three Snipers, a band of six,
    /// slot 2 knowing both others (rank 0 of 3) and slot 5 only slot 2 (rank 1 of 2), under every team coin; they met one time in
    /// six when each rank's spots were strided by its count.
    /// </summary>
    [Fact]
    public void TwoRanksCountingTheTeamDifferentlyNeverMeet()
    {
        int[] met = [.. Enumerable.Range(0, 60).Where(c => TFSniperClass.FirstSpot(6, 6, 0, rank: 0, snipers: 3, c) == TFSniperClass.FirstSpot(6, 6, 0, rank: 1, snipers: 2, c))];
        Assert.Empty(met);
    }

    /// <summary>
    /// Over lists of 1 to 12 spots, every band length and 40 team coins: any two different ranks, each under any count of 2 to 6
    /// Snipers it may hold (no more than spots), take different spots.
    /// </summary>
    [Fact]
    public void DifferentRanksNeverMeetWhateverEachCounts()
    {
        for (int n = 1; n <= 12; n++)
        {
            for (int stock = 0; stock <= n; stock++)
            {
                for (int c = 0; c < 40; c++)
                {
                    for (int ca = 2; ca <= Math.Min(6, n); ca++)
                    {
                        for (int cb = 2; cb <= Math.Min(6, n); cb++)
                        {
                            for (int ra = 0; ra < ca; ra++)
                            {
                                for (int rb = 0; rb < cb; rb++)
                                {
                                    if (ra != rb)
                                        Assert.True(TFSniperClass.FirstSpot(stock, n, 0, ra, ca, c) != TFSniperClass.FirstSpot(stock, n, 0, rb, cb, c),
                                                    $"n {n}, band {stock}, coin {c}: rank {ra} of {ca} and rank {rb} of {cb} meet");
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    /// <summary>A lone Sniper's first spot is drawn among the band's (two of six here), as before: never one outside it.</summary>
    [Fact]
    public void ALoneSnipersFirstSpotIsDrawnInTheBand()
    {
        int[] got = [.. Enumerable.Range(0, 8).Select(draw => TFSniperClass.FirstSpot(stock: 2, n: 6, draw: draw, rank: 0, snipers: 1))];
        Assert.Equal(new[] { 0, 1 }, got.Distinct().Order().ToArray());
    }

    /// <summary>
    /// The first spot onto the middle between the flags, with each of <paramref name="seen"/> drawn in sight beside the spawn on
    /// the first decide (when the spot is drawn) and then gone.
    /// </summary>
    private static AiVector? FirstGoal(int slot, params ActorFacts[] seen)
        => FirstGoal(new TFField(slot: slot, seed: TFSniperPlayTests.SeedOf(TFSniperClass.Marksman), weapons: TFSniperPlayTests.Weapons), seen);

    private static AiVector? FirstGoal(TFField f, params ActorFacts[] seen)
    {
        for (int n = 0; n < 12; n++)
        {
            f.Hud = TFSniperPlayTests.Kit();
            f.StepDrawn(TFSniperPlayTests.Me(TFField.RedSpawn), TFField.Ctf(), n == 0 ? seen : []);
            if (f.Decider.Doing.HasGoal && f.Decider.Doing.Verdict == "to a sniper spot")
                return f.Decider.Doing.Goal;
        }

        return null;
    }

    /// <summary>A teammate at <paramref name="slot"/>, drawn as <paramref name="cls"/> 128 u from the red spawn.</summary>
    private static ActorFacts Mate(int slot, TFClass cls)
        => TFSniperPlayTests.Drawn(new ActorId(slot, 1), TFField.RedSpawn + new AiVector(128f, 64f, 0f), cls, team: TFField.Red);

    /// <summary>
    /// Two Snipers of one team, at slot 1 and at each of slots 2 to 7, each having drawn the other as a Sniper: they head for
    /// different spots, and the first of them for one in stock's band. A slot draw met whenever the slots' gap was a multiple
    /// of the band's spots, so some pair here met for any band of one to six.
    /// </summary>
    [Fact]
    public void TwoSnipersOfATeamHeadForDifferentSpots()
    {
        AiVector? low = FirstGoal(1, Mate(2, TFClass.Sniper));
        Assert.True(low is { } l && l.DistanceTo(Middle) >= TFSniperSpots.StockRangeUnits, $"slot 1 {low}");
        for (int other = 2; other <= 7; other++)
        {
            AiVector? lower = FirstGoal(1, Mate(other, TFClass.Sniper)), higher = FirstGoal(other, Mate(1, TFClass.Sniper));
            Assert.True(lower is { } a && higher is { } b && a.DistanceTo(b) > 1f, $"slot 1 {lower}, slot {other} {higher}");
        }
    }

    /// <summary>
    /// The first spot onto the middle, with <paramref name="rows"/> on the bot's scoreboard as the tap tells them (each row's
    /// <c>player_team</c>, then the row with its team and class), nobody in sight.
    /// </summary>
    private static AiVector? FirstGoalByBoard(int slot, params (int Slot, TFClass Class)[] rows)
        => FirstGoalByBoard(slot, TFSniperPlayTests.SeedOf(TFSniperClass.Marksman), rows);

    private static AiVector? FirstGoalByBoard(int slot, ulong seed, params (int Slot, TFClass Class)[] rows)
    {
        TFField f = new(slot: slot, seed: seed, weapons: TFSniperPlayTests.Weapons, mates: [.. rows.Select(r => r.Slot)]);
        foreach ((int row, TFClass cls) in rows)
            f.Memory.Apply(AiEvent.ScoreboardRow(f.Bot, new Tick(1), new ActorId(row, 1), 0, 0, 0, TFField.Red, (int)cls));
        return FirstGoal(f);
    }

    /// <summary>
    /// Two Snipers of one team at a map's first spawn, neither having seen the other, each told the other's row (team and class)
    /// by the scoreboard, as the tap now sends it to a teammate: they head for different spots (review r5-snp findings 1).
    /// </summary>
    [Fact]
    public void TwoSnipersToldByTheScoreboardHeadForDifferentSpots()
    {
        for (int other = 2; other <= 7; other++)
        {
            AiVector? lower = FirstGoalByBoard(1, (other, TFClass.Sniper)), higher = FirstGoalByBoard(other, (1, TFClass.Sniper));
            Assert.True(lower is { } a && higher is { } b && a.DistanceTo(b) > 1f, $"slot 1 {lower}, slot {other} {higher}");
        }
    }

    /// <summary>
    /// Three Snipers of one team, slot 2 told of slots 5 and 7 by the scoreboard and slot 5 told of slot 2 alone (review b22 S5),
    /// over 30 seeds of each: slots 2 and 5 head for different spots. Each drew its own coin, and they met when both took spot 3.
    /// </summary>
    [Fact]
    public void SnipersCountingTheTeamDifferentlyHeadForDifferentSpots()
    {
        for (ulong seed = 1; seed <= 30; seed++)
        {
            AiVector? two = FirstGoalByBoard(2, seed, (5, TFClass.Sniper), (7, TFClass.Sniper)), five = FirstGoalByBoard(5, seed + 1000, (2, TFClass.Sniper));
            Assert.True(two is { } a && five is { } b && a.DistanceTo(b) > 1f, $"seed {seed}: slot 2 {two}, slot 5 {five}");
        }
    }

    /// <summary>
    /// A Sniper at slot 4 that drew its first spot alone is told, before it gets there, of a teammate Sniper at slot 1 (his
    /// <c>player_team</c> and his scoreboard row): it draws again, and heads for the spot of the second of two Snipers, not the
    /// first's (live, cp_granary and ctf_2fort: every Sniper drew before it knew the others at the map's first spawn, and one that
    /// kept that draw met a teammate's ranked spot).
    /// </summary>
    [Fact]
    public void ASniperToldOfAMateBeforeItsSpotDrawsAgain()
    {
        TFField f = new(slot: 4, seed: TFSniperPlayTests.SeedOf(TFSniperClass.Marksman), weapons: TFSniperPlayTests.Weapons);
        AiVector? alone = FirstGoal(f);
        f.Memory.Apply(AiEvent.ActorTeam(f.Bot, new Tick(2), new ActorId(1, 1), TFField.Red, 0));
        f.Memory.Apply(AiEvent.ScoreboardRow(f.Bot, new Tick(2), new ActorId(1, 1), 0, 0, 0, TFField.Red, (int)TFClass.Sniper));
        f.Hud = TFSniperPlayTests.Kit();
        f.StepDrawn(TFSniperPlayTests.Me(TFField.RedSpawn), TFField.Ctf());
        AiVector? redrawn = f.Decider.Doing.HasGoal ? f.Decider.Doing.Goal : null;
        AiVector? second = FirstGoalByBoard(4, (1, TFClass.Sniper)), first = FirstGoalByBoard(1, (4, TFClass.Sniper));
        Assert.True(redrawn is { } r && second is { } s2 && first is { } f1 && r.DistanceTo(s2) < 1f && r.DistanceTo(f1) > 1f,
                    $"alone {alone}, redrawn {redrawn}, second's {second}, first's {first}");
        Assert.Equal(1L, f.Decider.ClassCounters().Single(kv => kv.Key == "sniper.first_redraws").Value);
    }

    /// <summary>
    /// A Sniper already at its first spot is told of a teammate Sniper at a lower slot: it stays (no second draw once there; the
    /// first-spawn race is over by then, and a relocation goes by its own rules).
    /// </summary>
    [Fact]
    public void ASniperAtItsSpotIsNotMovedByANewMate()
    {
        TFField f = new(slot: 4, seed: TFSniperPlayTests.SeedOf(TFSniperClass.Marksman), weapons: TFSniperPlayTests.Weapons);
        AiVector spot = FirstGoal(f) ?? throw new InvalidOperationException("no spot");
        for (int n = 0; n < 3; n++)
        {
            f.Hud = TFSniperPlayTests.Kit();
            f.StepDrawn(TFSniperPlayTests.Me(spot), TFField.Ctf());
        }

        f.Memory.Apply(AiEvent.ActorTeam(f.Bot, new Tick(2), new ActorId(1, 1), TFField.Red, 0));
        f.Memory.Apply(AiEvent.ScoreboardRow(f.Bot, new Tick(2), new ActorId(1, 1), 0, 0, 0, TFField.Red, (int)TFClass.Sniper));
        for (int n = 0; n < 3; n++)
        {
            f.Hud = TFSniperPlayTests.Kit();
            f.StepDrawn(TFSniperPlayTests.Me(spot), TFField.Ctf());
        }

        Assert.Equal(0L, f.Decider.ClassCounters().Single(kv => kv.Key == "sniper.first_redraws").Value);
    }

    /// <summary>
    /// A Sniper that reached its first spot and was moved off it (a heal, a knock-back) is not redrawn by a teammate Sniper told
    /// of after: the first draw ended at its arrival (review r5-cls finding 10).
    /// </summary>
    [Fact]
    public void ASniperMovedOffItsFirstSpotIsNotRedrawnByANewMate()
    {
        TFField f = new(slot: 4, seed: TFSniperPlayTests.SeedOf(TFSniperClass.Marksman), weapons: TFSniperPlayTests.Weapons);
        AiVector spot = FirstGoal(f) ?? throw new InvalidOperationException("no spot");
        for (int n = 0; n < 3; n++)
        {
            f.Hud = TFSniperPlayTests.Kit();
            f.StepDrawn(TFSniperPlayTests.Me(spot), TFField.Ctf());
        }

        f.Hud = TFSniperPlayTests.Kit();
        f.StepDrawn(TFSniperPlayTests.Me(spot - new AiVector(600f, 0f, 0f)), TFField.Ctf());
        f.Memory.Apply(AiEvent.ActorTeam(f.Bot, new Tick(2), new ActorId(1, 1), TFField.Red, 0));
        f.Memory.Apply(AiEvent.ScoreboardRow(f.Bot, new Tick(2), new ActorId(1, 1), 0, 0, 0, TFField.Red, (int)TFClass.Sniper));
        f.Hud = TFSniperPlayTests.Kit();
        f.StepDrawn(TFSniperPlayTests.Me(spot - new AiVector(600f, 0f, 0f)), TFField.Ctf());
        Assert.Equal(0L, f.Decider.ClassCounters().Single(kv => kv.Key == "sniper.first_redraws").Value);
    }

    /// <summary>
    /// A Sniper that drew with one teammate Sniper known (slot 4, rank 0 of two) and is told of another above it (slot 9) draws no
    /// second spot: its rank and its being one of a team are what the draw reads, and neither changed (review r5-cls finding 10).
    /// </summary>
    [Fact]
    public void ACountAloneChangingDrawsNoSecondSpot()
    {
        TFField f = new(slot: 4, seed: TFSniperPlayTests.SeedOf(TFSniperClass.Marksman), weapons: TFSniperPlayTests.Weapons, mates: [7, 9]);
        f.Memory.Apply(AiEvent.ScoreboardRow(f.Bot, new Tick(1), new ActorId(7, 1), 0, 0, 0, TFField.Red, (int)TFClass.Sniper));
        _ = FirstGoal(f) ?? throw new InvalidOperationException("no spot");
        f.Memory.Apply(AiEvent.ScoreboardRow(f.Bot, new Tick(2), new ActorId(9, 1), 0, 0, 0, TFField.Red, (int)TFClass.Sniper));
        f.Hud = TFSniperPlayTests.Kit();
        f.StepDrawn(TFSniperPlayTests.Me(TFField.RedSpawn), TFField.Ctf());
        Assert.Equal(0L, f.Decider.ClassCounters().Single(kv => kv.Key == "sniper.first_redraws").Value);
    }

    /// <summary>
    /// A spot a teammate Sniper is seen standing at is taken (stock skips a hint another bot owns): slot 3, seeing a teammate
    /// Sniper at slot 9 off by the spawn, heads for one spot; seeing him standing at that spot, for another.
    /// </summary>
    [Fact]
    public void ASpotATeammateSniperIsSeenStandingAtIsTaken()
    {
        AiVector mine = FirstGoal(3, Mate(9, TFClass.Sniper)) ?? throw new InvalidOperationException("no spot");
        ActorFacts there = TFSniperPlayTests.Drawn(new ActorId(9, 1), mine, TFClass.Sniper, team: TFField.Red);
        AiVector? other = FirstGoal(3, there);
        Assert.True(other is { } o && o.DistanceTo(mine) > 96f, $"spot {mine}, with the teammate standing there {other}");
    }

    private static readonly AiVector SpotHere = new(1000f, 500f, 0f);

    /// <summary>A teammate Sniper seen 4 s ago standing on the spot takes it.</summary>
    [Fact]
    public void ATeammateSniperSeenWithinTheWindowTakesTheSpot()
        => Assert.True(TFSniperClass.Takes(dead: false, secondsSinceSeen: 4f, SpotHere, SpotHere));

    /// <summary>Seen 6 s ago, past the 5 s window, he no longer takes it: he may have gone.</summary>
    [Fact]
    public void ATeammateSniperSeenPastTheWindowDoesNotTakeTheSpot()
        => Assert.False(TFSniperClass.Takes(dead: false, secondsSinceSeen: 6f, SpotHere, SpotHere));

    /// <summary>A dead teammate seen on it a moment ago does not take it.</summary>
    [Fact]
    public void ADeadTeammateSniperDoesNotTakeTheSpot()
        => Assert.False(TFSniperClass.Takes(dead: true, secondsSinceSeen: 0f, SpotHere, SpotHere));

    /// <summary>One 100 u off on the flat, past the 96 u reach, does not take it.</summary>
    [Fact]
    public void ATeammateSniperPastTheReachDoesNotTakeTheSpot()
        => Assert.False(TFSniperClass.Takes(dead: false, secondsSinceSeen: 0f, SpotHere + new AiVector(100f, 0f, 0f), SpotHere));

    /// <summary>Every spot taken, the draw still takes one, as stock doubles up: the start's.</summary>
    [Fact]
    public void WithEverySpotTakenTheDrawStillTakesOne()
        => Assert.Equal(2, TFSniperClass.PickSpot(4, 2, -1, _ => false, _ => false, _ => true));

    /// <summary>A free spot is drawn before a taken one: from 2, with 2 taken, 3.</summary>
    [Fact]
    public void AFreeSpotIsDrawnBeforeATakenOne()
        => Assert.Equal(3, TFSniperClass.PickSpot(4, 2, -1, _ => false, _ => false, i => i == 2));

    /// <summary>A free spot near is drawn before a free one far: from 2, with 2 far, 3.</summary>
    [Fact]
    public void ANearFreeSpotIsDrawnBeforeAFarOne()
        => Assert.Equal(3, TFSniperClass.PickSpot(4, 2, -1, _ => false, i => i == 2, _ => false));

    /// <summary>
    /// A Soldier seen standing at a Sniper's spot does not take it: only a teammate Sniper does (slot 3, told of a teammate Sniper
    /// at slot 9 by the scoreboard; its spot is the same with a teammate Soldier at slot 8 standing on it).
    /// </summary>
    [Fact]
    public void ATeammateSoldierStandingAtASpotDoesNotTakeIt()
    {
        AiVector mine = FirstGoalByBoard(3, (9, TFClass.Sniper)) ?? throw new InvalidOperationException("no spot");
        TFField f = new(slot: 3, seed: TFSniperPlayTests.SeedOf(TFSniperClass.Marksman), weapons: TFSniperPlayTests.Weapons, mates: [8, 9]);
        f.Memory.Apply(AiEvent.ScoreboardRow(f.Bot, new Tick(1), new ActorId(9, 1), 0, 0, 0, TFField.Red, (int)TFClass.Sniper));
        f.Memory.Apply(AiEvent.ScoreboardRow(f.Bot, new Tick(1), new ActorId(8, 1), 0, 0, 0, TFField.Red, (int)TFClass.Soldier));
        AiVector? with = FirstGoal(f, TFSniperPlayTests.Drawn(new ActorId(8, 1), mine, TFClass.Soldier, team: TFField.Red));
        Assert.True(with is { } w && w.DistanceTo(mine) < 1f, $"spot {mine}, with a Soldier standing there {with}");
    }

    /// <summary>The team coin differs between the teams for one spot list, so red's ranks do not mirror blue's.</summary>
    [Fact]
    public void TheTeamCoinDiffersByTeam()
        => Assert.NotEqual(TFSniperClass.TeamCoin(2, [10, 20, 30]), TFSniperClass.TeamCoin(3, [10, 20, 30]));

    /// <summary>The team coin differs between spot lists for one team, so another watch turns the ranks again.</summary>
    [Fact]
    public void TheTeamCoinDiffersBySpotList()
        => Assert.NotEqual(TFSniperClass.TeamCoin(2, [10, 20, 30]), TFSniperClass.TeamCoin(2, [10, 20, 31]));

    /// <summary>
    /// A lone Sniper (slots 3 to 8) that sees an enemy Sniper (slot 2, below it) and a teammate Soldier (slot 9) draws its first
    /// spot as with nobody in sight: neither is one of its team's Snipers (review r5-snp finding 4: the friend test and the
    /// class test had no fact).
    /// </summary>
    [Fact]
    public void ALoneSniperDrawsAsAloneBesideAnEnemySniperAndAMateSoldier()
    {
        var enemy = TFSniperPlayTests.Drawn(new ActorId(2, 0x4000_0001), TFField.RedSpawn + new AiVector(2400f, 0f, 0f), TFClass.Sniper);
        for (int slot = 3; slot <= 8; slot++)
        {
            AiVector? alone = FirstGoal(slot), beside = FirstGoal(slot, enemy, Mate(9, TFClass.Soldier));
            Assert.True(alone is { } a && beside is { } b && a.DistanceTo(b) < 1f, $"slot {slot}: alone {alone}, beside {beside}");
        }
    }
}
