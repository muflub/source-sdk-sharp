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
    /// One spot in stock's band, six kept, two Snipers on the team: the first takes the band's spot and the second the whole
    /// list's next, whatever either's draw (it was the band's one spot for both).
    /// </summary>
    [Fact]
    public void WithOneBandSpotTwoSnipersStartApart()
    {
        foreach (int draw in new[] { 0, 1, 2, 3, 5, 7 })
        {
            int first = TFSniperClass.FirstSpot(stock: 1, n: 6, draw: draw, rank: 0, snipers: 2);
            int second = TFSniperClass.FirstSpot(stock: 1, n: 6, draw: draw + 1, rank: 1, snipers: 2);
            Assert.Equal((0, 1), (first, second));
        }
    }

    /// <summary>A lone Sniper's first spot is drawn among the band's (two of six here), as before: never one outside it.</summary>
    [Fact]
    public void ALoneSnipersFirstSpotIsDrawnInTheBand()
    {
        int[] got = [.. Enumerable.Range(0, 8).Select(draw => TFSniperClass.FirstSpot(stock: 2, n: 6, draw: draw, rank: 0, snipers: 1))];
        Assert.Equal(new[] { 0, 1 }, got.Distinct().Order().ToArray());
    }

    /// <summary>The first spot onto the middle between the flags, with a teammate at slot <paramref name="mate"/> shown a Sniper on the scoreboard (or none).</summary>
    private static AiVector? FirstGoal(int slot, int? mate)
    {
        TFField f = new(slot: slot, seed: TFSniperPlayTests.SeedOf(TFSniperClass.Marksman), weapons: TFSniperPlayTests.Weapons,
                        mates: mate is { } m ? [m] : null);
        if (mate is { } row)
            f.Memory.Apply(AiEvent.ScoreboardRow(f.Bot, new Tick(1), new ActorId(row, 1), 0, 0, 0, TFField.Red, (int)TFClass.Sniper));
        for (int n = 0; n < 6; n++)
        {
            f.Hud = TFSniperPlayTests.Kit();
            f.StepDrawn(TFSniperPlayTests.Me(TFField.RedSpawn), TFField.Ctf());
            if (f.Decider.Doing.HasGoal && f.Decider.Doing.Verdict == "to a sniper spot")
                return f.Decider.Doing.Goal;
        }

        return null;
    }

    /// <summary>
    /// Two Snipers of one team, at slot 1 and at each of slots 2 to 7, each with the other on its scoreboard as a Sniper: they
    /// head for different spots, and the first of them for one in stock's band. A slot draw met whenever the slots' gap was a
    /// multiple of the band's spots, so some pair here met for any band of one to six.
    /// </summary>
    [Fact]
    public void TwoSnipersOfATeamHeadForDifferentSpots()
    {
        AiVector? low = FirstGoal(1, 2);
        Assert.True(low is { } l && l.DistanceTo(Middle) >= TFSniperSpots.StockRangeUnits, $"slot 1 {low}");
        for (int other = 2; other <= 7; other++)
        {
            AiVector? lower = FirstGoal(1, other), higher = FirstGoal(other, 1);
            Assert.True(lower is { } a && higher is { } b && a.DistanceTo(b) > 1f, $"slot 1 {lower}, slot {other} {higher}");
        }
    }
}
