using SourceSharp.Ai.Server;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using SourceSharp.Shared;
using TF2.Server.Econ;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The Sniper's round 3 (round2.md §5 "Sniper", §6): the Bushwacka with the Jarate (the jar thrown at a near enemy, the
/// melee swung at a soaked one in reach for its crit, no long walk to melee), and the airborne counter (a blast jumper
/// first, led along his arc).
/// </summary>
public sealed class TFSniperRound3Tests
{
    private static readonly AiVector Mid = new(2048f, 256f, 0f);
    private static readonly ActorId A = new(5, 0x4000_0001), B = new(6, 0x4000_0001);

    private static TFKitItem Item(TFLoadoutSlot slot, int defindex, string itemClass, int kind, params TFOwnKitAttribute[] attributes)
        => new(slot, defindex, itemClass, kind, [.. attributes]);

    /// <summary>The Jarate kit with the Bushwacka (its minicrits_become_crits) or the Kukri (none).</summary>
    private static TFHud Kit(bool bushwacka, float jarMeter = 1f)
        => new([Item(TFLoadoutSlot.Primary, 14, "tf_weapon_sniperrifle", TFSniperPlayTests.Rifle),
                Item(TFLoadoutSlot.Secondary, 58, "tf_weapon_jar", TFSniperPlayTests.JarKind),
                bushwacka ? Item(TFLoadoutSlot.Melee, 232, "tf_weapon_club", TFSniperPlayTests.Kukri, new TFOwnKitAttribute("minicrits_become_crits", 1f))
                          : Item(TFLoadoutSlot.Melee, 3, "tf_weapon_club", TFSniperPlayTests.Kukri)],
               [new TFMeter(TFSniperMeters.Zoomed, 0f), new TFMeter(TFSniperMeters.Charge, 0f), new TFMeter(TFSniperMeters.Jar, jarMeter)], []);

    private static TFField Field(string archetype = TFSniperClass.Jarate, bool exact = false)
        => new(seed: TFSniperPlayTests.SeedOf(archetype), weapons: TFSniperPlayTests.Weapons, tune: exact ? p => p with { AimErrorDeg = 0f } : null);

    private static IntentCommand[] Steps(TFField f, bool bushwacka, int weapon, int decides, float jarMeter, params ActorFacts[] seen)
    {
        var all = new IntentCommand[decides];
        for (int n = 0; n < decides; n++)
        {
            f.Hud = Kit(bushwacka, jarMeter);
            all[n] = f.StepDrawn(TFSniperPlayTests.Me(Mid, weapon), TFField.Ctf(), seen);
        }

        return all;
    }

    private static bool Takes(in IntentCommand i, int kind) => i.Action.Kind == ActionKind.SelectWeapon && i.Action.WeaponSlot == EngineBotSelf.ByKind + kind;

    private static long Counter(TFField f, string name) => f.Decider.ClassCounters().Single(kv => kv.Key == name).Value;

    private static ActorFacts Soldier(float distance, ActorConditions conditions = ActorConditions.None, ActorId? id = null, AiVector velocity = default)
        => TFSniperPlayTests.Drawn(id ?? A, Mid + new AiVector(distance, 0f, 0f), TFClass.Soldier, conditions: conditions) with { Velocity = velocity };

    // ------------------------------------------------------------------ the Bushwacka

    /// <summary>The Jarate archetype carries the Bushwacka (232), the Kukri no longer.</summary>
    [Fact]
    public void TheJarateArchetypeCarriesTheBushwacka()
    {
        TFArchetype jarate = TFSniperClass.Archetypes().Rows.Single(r => r.Name == TFSniperClass.Jarate);
        Assert.Equal(new[] { 232 }, jarate.Prefer(TFLoadoutSlot.Melee).ToArray());
    }

    /// <summary>A lone enemy 350 u off, the jar ready: with the Bushwacka the jar comes out for him; with the Kukri it does not (one enemy is no group).</summary>
    [Fact]
    public void WithTheBushwackaANearEnemyDrawsTheJar()
    {
        bool Jars(bool bushwacka) => Steps(Field(), bushwacka, TFSniperPlayTests.Rifle, 6, 1f, Soldier(350f)).Any(i => Takes(in i, TFSniperPlayTests.JarKind));
        Assert.Equal((true, false), (Jars(true), Jars(false)));
    }

    /// <summary>A lone enemy 800 u off is too far for the crit's jar: no throw (the swing would need a long walk).</summary>
    [Fact]
    public void AFarLoneEnemyDrawsNoCritJar()
        => Assert.DoesNotContain(Steps(Field(), true, TFSniperPlayTests.Rifle, 6, 1f, Soldier(800f)), i => Takes(in i, TFSniperPlayTests.JarKind));

    /// <summary>An enemy already soaked draws no second jar: the melee comes out for him instead.</summary>
    [Fact]
    public void ASoakedEnemyDrawsTheMeleeNotTheJar()
    {
        IntentCommand[] all = Steps(Field(), true, TFSniperPlayTests.Rifle, 6, 1f, Soldier(250f, ActorConditions.Jarated));
        Assert.Contains(all, i => Takes(in i, TFSniperPlayTests.Kukri));
        Assert.DoesNotContain(all, i => Takes(in i, TFSniperPlayTests.JarKind));
    }

    /// <summary>A soaked enemy 250 u off, the jar spent: the Bushwacka comes out for its crit; the Kukri stays away past its own 200 u.</summary>
    [Fact]
    public void ASoakedEnemyInReachDrawsTheCritMelee()
    {
        bool Melee(bool bushwacka) => Steps(Field(), bushwacka, TFSniperPlayTests.Rifle, 6, 0f, Soldier(250f, ActorConditions.Jarated)).Any(i => Takes(in i, TFSniperPlayTests.Kukri));
        Assert.Equal((true, false), (Melee(true), Melee(false)));
    }

    /// <summary>A soaked enemy 600 u off is not walked to: no melee.</summary>
    [Fact]
    public void ASoakedEnemyFarOffIsNotWalkedTo()
        => Assert.DoesNotContain(Steps(Field(), true, TFSniperPlayTests.Rifle, 6, 0f, Soldier(600f, ActorConditions.Jarated)), i => Takes(in i, TFSniperPlayTests.Kukri));

    /// <summary>A marked-for-death enemy is a crit's too (the Bushwacka crits every mini-crit): the melee comes out at 250 u.</summary>
    [Fact]
    public void AMarkedEnemyInReachDrawsTheCritMelee()
        => Assert.Contains(Steps(Field(), true, TFSniperPlayTests.Rifle, 6, 0f, Soldier(250f, ActorConditions.MarkedForDeath)), i => Takes(in i, TFSniperPlayTests.Kukri));

    /// <summary>Waiting for the melee to come out at 250 u from a soaked enemy, the bot closes, not backs off (the rifle's footwork inside 400 u backs off).</summary>
    [Fact]
    public void ForTheCritSwingTheBotCloses()
    {
        IntentCommand[] all = Steps(Field(), true, TFSniperPlayTests.Rifle, 4, 0f, Soldier(250f, ActorConditions.Jarated));
        Assert.All(all[1..], i => Assert.True(i.Move.Kind != MoveKind.Hold && i.Move.Direction.X > 0f, $"{i.Move.Kind} along {i.Move.Direction}"));
    }

    /// <summary>The Bushwacka in hand at 60 u from a soaked enemy: it swings, and the swing is counted once a swing's time.</summary>
    [Fact]
    public void ACritSwingIsSwungAndCounted()
    {
        TFField f = Field();
        IntentCommand[] all = Steps(f, true, TFSniperPlayTests.Kukri, 12, 0f, Soldier(60f, ActorConditions.Jarated));
        Assert.Contains(all, i => i.Action.Kind == ActionKind.Fire);
        // 12 decides of 0.09 s: 1.08 s, two swings' times at most.
        Assert.InRange(Counter(f, "sniper.crit_swings"), 1L, 2L);
    }

    /// <summary>A swing at a dry enemy is no crit swing.</summary>
    [Fact]
    public void ASwingAtADryEnemyIsNoCritSwing()
    {
        TFField f = Field();
        Steps(f, true, TFSniperPlayTests.Kukri, 12, 0f, Soldier(60f));
        Assert.Equal(0L, Counter(f, "sniper.crit_swings"));
    }

    /// <summary>A kill the feed gives the bot with its melee in hand just after a crit swing is a melee kill and a crit kill; one with the rifle in hand is neither.</summary>
    [Fact]
    public void AKillWithTheMeleeInHandIsTheMelees()
    {
        (long, long) Kill(int weapon)
        {
            TFField f = Field();
            Steps(f, true, weapon, 4, 0f, Soldier(60f, ActorConditions.Jarated));
            f.Hud = Kit(true, 0f);
            f.StepHearing(TFSniperPlayTests.Me(Mid, weapon), TFField.Ctf(), [AiEvent.KillFeed(f.Bot, new Tick(f.Tick + DecideSchedule.Period), A, f.Bot)]);
            f.Hud = Kit(true, 0f);
            f.StepDrawn(TFSniperPlayTests.Me(Mid, weapon), TFField.Ctf());
            return (Counter(f, "sniper.melee_kills"), Counter(f, "sniper.crit_kills"));
        }

        Assert.Equal(((1L, 1L), (0L, 0L)), (Kill(TFSniperPlayTests.Kukri), Kill(TFSniperPlayTests.Rifle)));
    }

    // ------------------------------------------------------------------ the airborne counter

    private static IntentCommand Scoped(TFField f, int decides, params ActorFacts[] seen)
    {
        IntentCommand last = default;
        for (int n = 0; n < decides; n++)
        {
            f.Hud = TFSniperPlayTests.Kit(zoomed: true, charge: 150f);
            last = f.StepDrawn(TFSniperPlayTests.Me(Mid), TFField.Ctf(), seen);
        }

        return last;
    }

    /// <summary>Two Soldiers, the nearer on the ground at 1,400 u, the farther thrown up by a blast at 1,700 u: the scoped look goes to the jumper; with neither in the air, to the nearer.</summary>
    [Fact]
    public void AJumperInTheAirIsTakenFirst()
    {
        ActorFacts near = Soldier(1400f), far = Soldier(1700f, id: B);
        Assert.Equal(B, Scoped(Field(TFSniperClass.Marksman), 4, near, far with { Conditions = ActorConditions.BlastAirborne }).Look.Actor);
        Assert.Equal(A, Scoped(Field(TFSniperClass.Marksman), 4, near, far).Look.Actor);
    }

    /// <summary>The same jumper earns nothing with the Kukri in hand: the counter is the rifle's and the SMG's (the shared airborne bonus's override).</summary>
    [Fact]
    public void AJumperEarnsNothingWithTheKukriOut()
    {
        TFField f = Field(TFSniperClass.Marksman);
        ActorFacts near = Soldier(1400f), far = Soldier(1700f, id: B) with { Conditions = ActorConditions.BlastAirborne };
        for (int n = 0; n < 4; n++)
        {
            f.Hud = TFSniperPlayTests.Kit(zoomed: false, charge: 0f);
            f.StepDrawn(TFSniperPlayTests.Me(Mid, weapon: TFSniperPlayTests.Kukri), TFField.Ctf(), near, far);
        }

        Assert.Equal(A, f.Decider.Doing.Target);
    }

    /// <summary>
    /// Scoped on a Soldier rising at 600 u/s at 1,500 u: thrown by a blast, the look leads his rise (above the same Soldier's
    /// look with no blast, whose lead keeps to the floor's walk).
    /// </summary>
    [Fact]
    public void AJumpersRiseIsLed()
    {
        var up = new AiVector(0f, 0f, 600f);
        float air = Scoped(Field(TFSniperClass.Marksman, exact: true), 6, Soldier(1500f, ActorConditions.BlastAirborne, velocity: up)).Look.Point.Z;
        float plain = Scoped(Field(TFSniperClass.Marksman, exact: true), 6, Soldier(1500f, velocity: up)).Look.Point.Z;
        Assert.True(air - plain > 10f, $"jumper {air}, plain {plain}");
    }

    /// <summary>A rifle shot (the reserve falls) at a jumper in the air is counted as an airborne shot; one at a Soldier on the ground is not.</summary>
    [Fact]
    public void AShotAtAJumperIsCounted()
    {
        long Shots(ActorConditions conditions)
        {
            TFField f = Field(TFSniperClass.Marksman);
            ActorFacts s = Soldier(1500f, conditions);
            for (int n = 0; n < 8; n++)
            {
                f.Hud = TFSniperPlayTests.Kit(zoomed: true, charge: 150f);
                f.StepDrawn(TFSniperPlayTests.Me(Mid) with { Reserve = n < 5 ? 25 : 24 }, TFField.Ctf(), s);
            }

            return Counter(f, "sniper.airborne_shots");
        }

        Assert.Equal((1L, 0L), (Shots(ActorConditions.BlastAirborne), Shots(ActorConditions.None)));
    }
}
