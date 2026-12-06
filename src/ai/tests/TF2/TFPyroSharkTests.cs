using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using TF2.Server.Econ;
using TF2.Shared;
using Xunit;
using static SourceSharp.Ai.Tests.TF2.TFPyroTests;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The Pyroshark (round 2 §5): in the water nearest the objectives' middle with nothing in sight; the Neon Annihilator to a
/// wet target within 300 u; fire at one that is not wet (out of the water to fight).
/// </summary>
public sealed class TFPyroSharkTests
{
    private const int Sign = 54;

    private static readonly WeaponKnowledge SharkWeapons = new([
        .. Weapons.All,
        new WeaponFacts(Sign, "tf_weapon_breakable_sign", 0, 0.8f, 0f, false, false, 0f),
    ]);

    private static TFHud SharkKit()
        => new([Item(TFLoadoutSlot.Primary, 21, TFPyroClass.FlamethrowerClass, Flamer), Item(TFLoadoutSlot.Secondary, 12, "tf_weapon_shotgun", PyroShotgun),
                Item(TFLoadoutSlot.Melee, 813, "tf_weapon_breakable_sign", Sign, new TFOwnKitAttribute("crit_vs_wet_players", 1f),
                     new TFOwnKitAttribute("set_dmg_apply_to_sapper", 1f))], [], []);

    /// <summary>The field's floor with the cells whose centre x lies in [<paramref name="fromX"/>, <paramref name="toX"/>) under water.</summary>
    private static NavGraph Floor(float fromX, float toX)
    {
        NavGraph dry = TFField.Floor();
        var b = new NavGraphBuilder();
        var ids = new CellId[dry.CellCount];
        for (int i = 0; i < dry.CellCount; i++)
        {
            NavCell c = dry.Cell(i);
            bool wet = c.Centre.X >= fromX && c.Centre.X < toX;
            ids[i] = b.AddCell(c with { Flags = wet ? NavCellFlags.Water : NavCellFlags.None });
        }

        for (int i = 0; i < dry.CellCount; i++)
        {
            foreach (NavEdge e in dry.EdgesFrom(i))
                b.AddEdge(ids[i], ids[e.To], e.Type);
        }

        return b.Build();
    }

    private static TFField Shark(NavGraph? floor = null, string archetype = TFPyroClass.Pyroshark)
        => new(seed: 7, weapons: SharkWeapons, tune: Never, floor: floor ?? Floor(1984f, 2112f), pin: (TFClass.Pyro, archetype)) { Hud = SharkKit() };

    private static IntentCommand Steps(TFField f, int decides, SelfState self, params ActorFacts[] sighted)
    {
        IntentCommand last = default;
        for (int n = 0; n < decides; n++)
            last = f.StepDrawn(self, TFField.Ctf(), sighted);
        return last;
    }

    /// <summary>The CTF field's objectives' middle is x 2048: the water there is where the Pyroshark goes, with nothing in sight.</summary>
    [Fact]
    public void ThePyrosharkGoesToTheWaterByTheObjectivesMiddle()
    {
        TFField f = Shark();
        Steps(f, 4, Pyro(new AiVector(1200f, 256f, 0f)));
        Assert.Equal("to the water", f.Decider.Doing.Verdict);
    }

    [Fact]
    public void InTheWaterItWaits()
    {
        TFField f = Shark();
        Steps(f, 4, Pyro(new AiVector(2048f, 256f, 0f)));
        Assert.Equal("in the water", f.Decider.Doing.Verdict);
        Assert.True(f.Decider.ClassCounters().Single(c => c.Key == "pyro.water_decides").Value > 0);
    }

    [Fact]
    public void WaterFarFromTheMiddleIsNoPlaceOfIts()
    {
        TFField f = Shark(Floor(0f, 200f));
        Steps(f, 4, Pyro(new AiVector(1200f, 256f, 0f)));
        Assert.DoesNotContain("water", f.Decider.Doing.Verdict);
    }

    [Fact]
    public void AStockPyroStaysOutOfTheWater()
    {
        TFField f = Shark(archetype: TFPyroClass.Stock);
        Steps(f, 4, Pyro(new AiVector(1200f, 256f, 0f)));
        Assert.DoesNotContain("water", f.Decider.Doing.Verdict);
    }

    [Fact]
    public void AWetTargetNearGetsTheSign()
    {
        TFField f = Shark();
        ActorFacts wet = Drawn(Enemy, new AiVector(2248f, 256f, 0f), TFField.Blue, TFClass.Soldier, ActorConditions.Wet);
        IntentCommand i = Steps(f, 1, Pyro(new AiVector(2048f, 256f, 0f)), wet);
        Assert.Equal(ActionKind.SelectWeapon, i.Action.Kind);
        Assert.Equal(SourceSharp.Ai.Server.EngineBotSelf.ByKind + Sign, i.Action.WeaponSlot);
    }

    [Fact]
    public void ADryTargetIsFoughtWithFire()
    {
        TFField f = Shark();
        ActorFacts dry = Drawn(Enemy, new AiVector(2248f, 256f, 0f), TFField.Blue, TFClass.Soldier);
        IntentCommand i = Steps(f, 1, Pyro(new AiVector(2048f, 256f, 0f), weapon: Sign), dry);
        Assert.Equal(ActionKind.SelectWeapon, i.Action.Kind);
        Assert.Equal(SourceSharp.Ai.Server.EngineBotSelf.ByKind + Flamer, i.Action.WeaponSlot);
    }

    /// <summary>
    /// A dry enemy in sight far off (1200 u) for a bot whose fight drive is low (the fight then scores under the wait): the
    /// wait still gives way, since it holds only with nothing in sight.
    /// </summary>
    [Fact]
    public void ATargetInSightTakesItOutOfTheWait()
    {
        TFField f = new(seed: 7, weapons: SharkWeapons, tune: p => Never(p) with { FightDrive = 0.5f },
                        floor: Floor(1984f, 2112f), pin: (TFClass.Pyro, TFPyroClass.Pyroshark)) { Hud = SharkKit() };
        ActorFacts dry = Drawn(Enemy, new AiVector(3248f, 256f, 0f), TFField.Blue, TFClass.Soldier);
        Steps(f, 4, Pyro(new AiVector(2048f, 256f, 0f)), dry);
        Assert.DoesNotContain("water", f.Decider.Doing.Verdict);
    }

    /// <summary>The Pyroshark's wait cap and its time away after one (PyroPlay.SharkWaitSeconds, SharkAwaySeconds).</summary>
    private const float WaitCap = 40f, AwayTime = 60f;

    /// <summary>Decides in <paramref name="seconds"/> of game time (a decide each <see cref="DecideSchedule.Period"/> ticks).</summary>
    private static int Decides(float seconds) => (int)MathF.Ceiling(seconds / (DecideSchedule.Period * 0.015f));

    private static long Counter(TFField f, string name) => f.Decider.ClassCounters().Single(c => c.Key == name).Value;

    /// <summary>
    /// A wait in the water with nothing in sight ends after 40 s (review r3pyr, question 5):
    /// 36 s in it still waits; at 41 s it has left the water's wait, once.
    /// </summary>
    [Fact]
    public void AWaitWithNothingInSightEndsAtItsCap()
    {
        TFField f = Shark();
        SelfState inWater = Pyro(new AiVector(2048f, 256f, 0f));
        Steps(f, Decides(WaitCap - 4f), inWater);
        Assert.Equal(("in the water", 0L), (f.Decider.Doing.Verdict, Counter(f, "pyro.water_wait_caps")));
        Steps(f, Decides(5f), inWater);
        Assert.DoesNotContain("water", f.Decider.Doing.Verdict);
        Assert.Equal(1L, Counter(f, "pyro.water_wait_caps"));
    }

    /// <summary>After a wait that ran out it plays the objectives for 60 s, then waits again.</summary>
    [Fact]
    public void AfterItsTimeAwayItWaitsAgain()
    {
        TFField f = Shark();
        SelfState inWater = Pyro(new AiVector(2048f, 256f, 0f));
        Steps(f, Decides(WaitCap + 1f), inWater);
        Steps(f, Decides(AwayTime - 5f), inWater);
        Assert.DoesNotContain("water", f.Decider.Doing.Verdict);
        Steps(f, Decides(6f), inWater);
        Assert.Equal("in the water", f.Decider.Doing.Verdict);
    }

    /// <summary>A target in sight ends the wait, and the next wait starts afresh: 30 s, a fight, 30 s more and it still waits.</summary>
    [Fact]
    public void ATargetInSightStartsTheWaitAfresh()
    {
        TFField f = Shark();
        SelfState inWater = Pyro(new AiVector(2048f, 256f, 0f));
        ActorFacts dry = Drawn(Enemy, new AiVector(3248f, 256f, 0f), TFField.Blue, TFClass.Soldier);
        Steps(f, Decides(30f), inWater);
        Steps(f, 2, inWater, dry);
        Steps(f, Decides(30f), inWater);
        Assert.Equal(("in the water", 0L), (f.Decider.Doing.Verdict, Counter(f, "pyro.water_wait_caps")));
    }

    /// <summary>A death ends the time away: back alive, it goes to the water at once.</summary>
    [Fact]
    public void ADeathEndsTheTimeAway()
    {
        TFField f = Shark();
        SelfState inWater = Pyro(new AiVector(2048f, 256f, 0f));
        Steps(f, Decides(WaitCap + 1f), inWater);
        Steps(f, 2, inWater with { Flags = SelfFlags.Grounded });
        Steps(f, 3, inWater);
        Assert.Equal("in the water", f.Decider.Doing.Verdict);
    }

    /// <summary>The Pyroshark is pin-only (the coordinator, 2026-11-27): no seed draws it, a pin plays it.</summary>
    [Fact]
    public void ThePyrosharkIsPinOnly()
    {
        TFArchetypeTable table = TFPyroClass.Archetypes();
        for (ulong seed = 1; seed < 20_000; seed++)
            Assert.NotEqual(TFPyroClass.Pyroshark, table.Draw(seed)?.Name);
        Assert.Equal(TFPyroClass.Pyroshark, table.For(7, TFPyroClass.Pyroshark)?.Name);
    }
}
