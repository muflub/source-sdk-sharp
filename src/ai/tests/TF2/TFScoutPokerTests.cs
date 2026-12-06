using SourceSharp.Ai.Server;
using SourceSharp.Ai.TF2.Knowledge;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using TF2.Server.Econ;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The Scout's Shortstop poker (scout.md §2 G, §4.3 G; round2.md's "the Shortstop as its own style", lane r5sct): its loadout,
/// its 200-600 u band, its shove at a Pyro or a capper, and its sentry chip with the Winger.
/// </summary>
public sealed class TFScoutPokerTests
{
    private static readonly ActorId Enemy = new(5, 0x4000_0001);
    private static readonly AiVector Mid = new(2048f, 256f, 0f);

    private const int Bat = 22, Shortstop = 28, Winger = 30, Scattergun = 20, Pistol = 21;

    private static readonly WeaponKnowledge Weapons = new([
        .. TFField.Weapons.All,
        new WeaponFacts(Scattergun, "tf_weapon_scattergun", 6, 0.625f, 3f, true, true, 0f),
        new WeaponFacts(Pistol, "tf_weapon_pistol", 12, 0.17f, 1f, true, false, 0f),
        new WeaponFacts(Bat, "tf_weapon_bat", 0, 0.5f, 0f, false, false, 0f),
        new WeaponFacts(Shortstop, "tf_weapon_handgun_scout_primary", 4, 0.36f, 1f, true, false, 0f),
        new WeaponFacts(Winger, "tf_weapon_handgun_scout_secondary", 5, 0.17f, 1f, true, false, 0f),
    ]);

    private static TFKitItem Item(TFLoadoutSlot slot, int defindex, string itemClass, int kind) => new(slot, defindex, itemClass, kind, []);

    private static TFHud PokerKit() => new([Item(TFLoadoutSlot.Primary, 220, "tf_weapon_handgun_scout_primary", Shortstop),
                                            Item(TFLoadoutSlot.Secondary, 449, "tf_weapon_handgun_scout_secondary", Winger),
                                            Item(TFLoadoutSlot.Melee, 0, "tf_weapon_bat", Bat)], [], []);

    private static TFHud MilkmanKit() => new([Item(TFLoadoutSlot.Primary, 220, "tf_weapon_handgun_scout_primary", Shortstop),
                                              Item(TFLoadoutSlot.Secondary, 222, "tf_weapon_jar_milk", 26), Item(TFLoadoutSlot.Melee, 0, "tf_weapon_bat", Bat)],
                                             [new TFMeter(TFScoutMeters.Bar, 0f)], []);

    /// <summary>The red team's own point at the bot's place, the enemy free to take it: a point in play.</summary>
    private static ObjectiveKnowledge PointHere() => new([new Objective(20, ObjectiveKind.Capture, TFField.Red, 1 << TFField.Blue, ObjectiveState.Open, Mid)]);

    private static TFHud FlankerKit() => new([Item(TFLoadoutSlot.Primary, 13, "tf_weapon_scattergun", Scattergun), Item(TFLoadoutSlot.Secondary, 23, "tf_weapon_pistol", Pistol),
                                              Item(TFLoadoutSlot.Melee, 0, "tf_weapon_bat", Bat)], [], []);

    /// <summary>A Scout pinned to <paramref name="archetype"/> (the Poker draws at weight 0, so no seed draws it).</summary>
    private static TFField Scout(string archetype, TFHud hud) => new(slot: 3, mates: [1, 2], weapons: Weapons, pin: (TFClass.Scout, archetype)) { Hud = hud };

    private static TFField Poker() => Scout(TFScoutClass.Poker, PokerKit());

    private static SelfState Self(int weapon, int clip = 4) => TFField.Self(Mid, health: 125, clip: clip, reserve: 32, weapon: weapon, playerClass: TFClass.Scout);

    private static ActorFacts Foe(AiVector off, TFClass cls = TFClass.Soldier, ActorId? id = null)
        => new(id ?? Enemy, Mid + off, default, Scattergun, ActorActivity.None, 1f, TFField.Blue, (int)cls, ActorConditions.None);

    private static bool Selects(IntentCommand c, int kind) => c.Action.Kind == ActionKind.SelectWeapon && c.Action.WeaponSlot == EngineBotSelf.ByKind + kind;

    private static long Counter(TFField f, string name) => f.Decider.ClassCounters().Where(kv => kv.Key == name).Select(kv => kv.Value).DefaultIfEmpty(0).Single();

    /// <summary>The poker's loadout is the Shortstop, the Winger and the Bat (scout.md §2 G).</summary>
    [Fact]
    public void ThePokerCarriesTheShortstopTheWingerAndTheBat()
    {
        TFArchetype poker = TFScoutClass.Archetypes().Named(TFScoutClass.Poker)!;
        Assert.Equal($"{TFScoutClass.Shortstop}/{TFScoutClass.Winger}/{TFScoutClass.Bat}",
                     $"{string.Join(",", poker.Prefer(TFLoadoutSlot.Primary))}/{string.Join(",", poker.Prefer(TFLoadoutSlot.Secondary))}/{string.Join(",", poker.Prefer(TFLoadoutSlot.Melee))}");
    }

    /// <summary>
    /// The bot's move with a Soldier in sight <paramref name="units"/> ahead (+x), over <paramref name="objectives"/> (the flags by
    /// default): how far its step goes toward him (0 for a hold); the move must be the fight's footwork.
    /// </summary>
    private static float Toward(TFField f, int weapon, float units, ObjectiveKnowledge? objectives = null)
    {
        IntentCommand c = default;
        for (int i = 0; i < 3; i++)
            c = f.StepDrawn(Self(weapon), objectives ?? TFField.Ctf(), Foe(new(units, 0f, 0f)));
        // The fight's footwork: a strafe, or a hold (no step at all); a hop or a walk elsewhere measures nothing.
        Assert.True(c.Move.Kind is MoveKind.Strafe or MoveKind.Hold, $"moved by {c.Move.Kind}");
        return c.Move.Kind == MoveKind.Strafe ? c.Move.Direction.X : 0f;
    }

    /// <summary>With the Shortstop out and a Soldier at 150 u (inside its 200), the poker steps away from him, and counts it.</summary>
    [Fact]
    public void ThePokerBacksOffInsideTwoHundred()
    {
        TFField f = Poker();
        float toward = Toward(f, Shortstop, 150f);
        Assert.True(toward < -0.3f, $"stepped {toward} toward him");
        Assert.True(Counter(f, "scout.poker_backoffs") > 0);
    }

    /// <summary>The control: at 300 u (inside the band) the poker holds, and a Flanker at 150 u never steps away (a Scattergun closes).</summary>
    [Fact]
    public void InsideTheBandThePokerHoldsAndAFlankerNeverBacksOff()
    {
        Assert.True(Toward(Poker(), Shortstop, 300f) > -0.3f);
        Assert.True(Toward(Scout(TFScoutClass.Flanker, FlankerKit()), Scattergun, 150f) > -0.3f);
    }

    /// <summary>A Milkman with the same Shortstop out at 150 u holds (the near edge and the shove are the Poker's style, not the weapon's).</summary>
    [Fact]
    public void AMilkmansShortstopNeitherBacksOffNorShoves()
    {
        TFField f = Scout(TFScoutClass.Milkman, MilkmanKit());
        Assert.True(Toward(f, Shortstop, 150f) > -0.3f);
        int shoves = Enumerable.Range(0, 6).Count(_ => f.StepDrawn(Self(Shortstop), TFField.Ctf(), Foe(new(60f, 0f, 0f), TFClass.Pyro)).Action.Kind == ActionKind.AltFire);
        Assert.Equal((0, 0L), (shoves, Counter(f, "scout.poker_backoffs")));
    }

    /// <summary>The red team's own point 200 u behind the bot (it stands on it): a Soldier 150 u ahead stands off it, 350 u from it.</summary>
    private static ObjectiveKnowledge PointBehind() => new([new Objective(20, ObjectiveKind.Capture, TFField.Red, 1 << TFField.Blue, ObjectiveState.Open,
                                                                         Mid - new AiVector(200f, 0f, 0f))]);

    /// <summary>
    /// On a point in play the poker does not back off a Soldier 150 u ahead who is off the point (no capper to close on): it
    /// keeps the point.
    /// </summary>
    [Fact]
    public void OnAPointInPlayThePokerDoesNotBackOff()
    {
        TFField f = Poker();
        Assert.True(Toward(f, Shortstop, 150f, PointBehind()) > -0.3f);
        Assert.Equal(0L, Counter(f, "scout.capper_closes"));
        Assert.Equal(0L, Counter(f, "scout.poker_backoffs"));
    }

    /// <summary>On a point in play, a Soldier standing on it 200 u off: the poker closes on him to shove him off.</summary>
    [Fact]
    public void OnAPointThePokerClosesOnACapper()
    {
        TFField f = Poker();
        Assert.True(Toward(f, Shortstop, 200f, PointHere()) > 0.3f);
        Assert.True(Counter(f, "scout.capper_closes") > 0);
    }

    /// <summary>A Soldier on the point in play within the sweep (60 u) is shoved off it.</summary>
    [Fact]
    public void ACapperWithinTheSweepIsShoved()
    {
        TFField f = Poker();
        bool shoved = Enumerable.Range(0, 6).Any(_ => f.StepDrawn(Self(Shortstop), PointHere(), Foe(new(60f, 0f, 0f))).Action.Kind == ActionKind.AltFire);
        Assert.True(shoved, "the capper was not shoved");
    }

    /// <summary>The Poker draws at weight 0 (the coordinator's ruling until the shove is measured again): no seed draws it.</summary>
    [Fact]
    public void NoSeedDrawsThePoker()
    {
        TFArchetypeTable table = TFScoutClass.Archetypes();
        Assert.DoesNotContain(Enumerable.Range(1, 20_000), seed => table.Draw((ulong)seed)?.Name == TFScoutClass.Poker);
    }

    /// <summary>A Pyro <paramref name="units"/> ahead, the bot running <paramref name="ownRun"/> along the line and the Pyro <paramref name="pyroRun"/>.</summary>
    private static IntentCommand Running(TFField f, float units, float ownRun, float pyroRun)
        => f.StepDrawn(TFField.Self(Mid, health: 125, clip: 4, reserve: 32, weapon: Shortstop, playerClass: TFClass.Scout, velocity: new AiVector(ownRun, 0f, 0f)),
                       TFField.Ctf(), new ActorFacts(Enemy, Mid + new AiVector(units, 0f, 0f), new AiVector(pyroRun, 0f, 0f), Scattergun, ActorActivity.None, 1f,
                                                     TFField.Blue, (int)TFClass.Pyro, ActorConditions.None));

    /// <summary>
    /// A Pyro at 88 u (inside the 90 u sweep) with the bot backing off at 320 u/s: at the push 0.2 s on he is 152 u off, so no
    /// shove is pressed. The control: the bot standing and the Pyro running in at 150 u/s, 58 u off at the push, is shoved.
    /// </summary>
    [Fact]
    public void APyroAt88IsShovedOnlyWhenTheGapAtThePushIsInside()
    {
        TFField backing = Poker(), closing = Poker();
        int early = Enumerable.Range(0, 3).Count(_ => Running(backing, 88f, -320f, 0f).Action.Kind == ActionKind.AltFire);
        bool shoved = Enumerable.Range(0, 3).Any(_ => Running(closing, 88f, 0f, -150f).Action.Kind == ActionKind.AltFire);
        Assert.Equal((0, true), (early, shoved));
    }

    /// <summary>
    /// A Pyro at 60 u is shoved; for the shove's 0.2 s delay the poker does not back off him (inside its 200 u), and after it
    /// it does again.
    /// </summary>
    [Fact]
    public void ThePokerHoldsForTheShovesDelay()
    {
        TFField f = Poker();
        IntentCommand c = default;
        for (int i = 0; i < 6 && c.Action.Kind != ActionKind.AltFire; i++)
            c = Near(f, TFClass.Pyro, 60f);
        Assert.Equal(ActionKind.AltFire, c.Action.Kind);
        int pressed = f.Tick;
        long before = Counter(f, "scout.poker_backoffs");
        while ((f.Tick + DecideSchedule.Period - pressed) * 0.015f < TFWeaponBehaviour.ShoveDelay)
            Near(f, TFClass.Pyro, 60f);
        long held = Counter(f, "scout.poker_backoffs");
        for (int i = 0; i < 3; i++)
            Near(f, TFClass.Pyro, 60f);
        Assert.Equal(before, held);
        Assert.True(Counter(f, "scout.poker_backoffs") > held, "never backed off again after the delay");
    }

    /// <summary>The shove's reach is the game's sweep: 50 u along the aim, a 16 u half hull, a 24 u half body.</summary>
    [Fact]
    public void TheShovesReachIsTheGamesSweep() => Assert.Equal(90f, TFScoutClass.ShoveReach);

    private static IntentCommand Near(TFField f, TFClass cls, float units) => f.StepDrawn(Self(Shortstop), TFField.Ctf(), Foe(new(units, 0f, 0f), cls));

    /// <summary>A Pyro at 60 u: the Shortstop's alt-fire shoves him, and not again within the shove's 1.5 s refire.</summary>
    [Fact]
    public void APyroWithinTheSweepIsShovedOnceARefire()
    {
        TFField f = Poker();
        int shoves = 0;
        for (int i = 0; i < 12; i++)
            shoves += Near(f, TFClass.Pyro, 60f).Action.Kind == ActionKind.AltFire ? 1 : 0;
        Assert.True(f.Tick * 0.015f < 1.5f + 0.5f, $"{f.Tick} ticks");
        Assert.Equal((1, 1L), (shoves, Counter(f, "scout.shoves")));
    }

    /// <summary>The controls: a Pyro past the sweep (100 u, inside the plan's old 120), and a Soldier at 60 u on no point, are not shoved.</summary>
    [Fact]
    public void APyroPastTheSweepOrASoldierOffAPointIsNotShoved()
    {
        TFField far = Poker(), soldier = Poker();
        int shoves = 0;
        for (int i = 0; i < 6; i++)
            shoves += (Near(far, TFClass.Pyro, 100f).Action.Kind == ActionKind.AltFire ? 1 : 0) + (Near(soldier, TFClass.Soldier, 60f).Action.Kind == ActionKind.AltFire ? 1 : 0);
        Assert.Equal(0, shoves);
    }

    private static ThingFacts Sentry(float units) => new(77, ThingKind.Building, (int)TFThingType.Sentry, Mid + new AiVector(units, 0f, 0f), AiVector.Zero, TFField.Blue,
                                                         Level: 1, Health: 150);

    /// <summary>
    /// A sentry in view 1,300 u off (past its 1,100 u range, inside the Winger's 1,500) and nobody in sight: the Winger comes out,
    /// and in hand it fires at the sentry's middle.
    /// </summary>
    [Fact]
    public void ALoneSentryPastItsRangeIsChippedWithTheWinger()
    {
        TFField f = Poker();
        ThingFacts sentry = Sentry(1300f);
        Assert.True(Selects(f.StepSeeing(Self(Shortstop), TFField.Ctf(), [sentry]), Winger), "the Winger did not come out");
        // A decide may go to the callout of the sentry (its voice line takes the action): the next ones fire.
        IntentCommand[] decides = [.. Enumerable.Range(0, 4).Select(_ => f.StepSeeing(Self(Winger, clip: 5), TFField.Ctf(), [sentry]))];
        AiVector middle = sentry.Origin + new AiVector(0f, 0f, TFScoutClass.ChipAimUp);
        Assert.Contains(decides, c => c.Action.Kind == ActionKind.Fire && c.Look.Kind == LookKind.Point && c.Look.Point.DistanceTo(middle) < 1f);
        Assert.True(Counter(f, "scout.chip_decides") > 0);
    }

    /// <summary>Chipping a sentry, an enemy comes into sight: the chip ends (no more chip decides, the look leaves the sentry).</summary>
    [Fact]
    public void AnEnemyInSightEndsTheChip()
    {
        TFField f = Poker();
        ThingFacts sentry = Sentry(1300f);
        f.StepSeeing(Self(Shortstop), TFField.Ctf(), [sentry]);
        for (int i = 0; i < 4; i++)
            f.StepSeeing(Self(Winger, clip: 5), TFField.Ctf(), [sentry]);
        long chips = Counter(f, "scout.chip_decides");
        Assert.True(chips > 0, "never chipped");
        for (int i = 0; i < 4; i++)
            f.StepSeeing(Self(Winger, clip: 5), TFField.Ctf(), [sentry], null, Foe(new(500f, 300f, 0f)));
        Assert.Equal(chips, Counter(f, "scout.chip_decides"));
    }

    /// <summary>The controls: a sentry inside its range (1,000 u), and one whose Engineer the bot saw a moment ago, are not chipped.</summary>
    [Fact]
    public void ASentryInRangeOrWithItsEngineerAboutIsNotChipped()
    {
        TFField inRange = Poker();
        Assert.False(Selects(inRange.StepSeeing(Self(Shortstop), TFField.Ctf(), [Sentry(1000f)]), Winger));
        Assert.DoesNotContain(Enumerable.Range(0, 4).Select(_ => inRange.StepSeeing(Self(Winger, clip: 5), TFField.Ctf(), [Sentry(1000f)]).Action.Kind), k => k == ActionKind.Fire);

        TFField tended = Poker();
        tended.StepDrawn(Self(Shortstop), TFField.Ctf(), Foe(new(1400f, 200f, 0f), TFClass.Engineer));
        // The Winger already in hand, the sentry in view, the Engineer out of sight: nothing fired at it.
        Assert.DoesNotContain(Enumerable.Range(0, 4).Select(_ => tended.StepSeeing(Self(Winger, clip: 5), TFField.Ctf(), [Sentry(1300f)]).Action.Kind), k => k == ActionKind.Fire);
        Assert.Equal(0L, Counter(tended, "scout.chip_decides"));
    }
}
