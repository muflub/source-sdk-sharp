using System.Collections.Immutable;
using SourceSharp.Ai.TF2.Knowledge;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// Round 2's Spy styles (TFSpyStyles.cs), each read off the kit, each against the stock Backstabber as its control: the
/// Kunai found out gets away, YER dresses only at a full meter and keeps it, the Cloak and Dagger cloaks low, stays
/// cloaked and stands still to refill.
/// </summary>
public sealed class TFSpyStylesTests
{
    private const int Blue = TFField.Blue;
    private static readonly AiVector Mid = new(2048f, 256f, 0f);
    private const int Knife = TFField.Shovel, Revolver = TFField.Shotgun;

    private static TFKitItem Revolver24 => new(TFLoadoutSlot.Secondary, 24, "tf_weapon_revolver", Revolver, []);

    private static ImmutableArray<TFKitItem> Stock => [Revolver24, new TFKitItem(TFLoadoutSlot.Melee, 4, "tf_weapon_knife", Knife, [])];

    private static ImmutableArray<TFKitItem> Kunai =>
        [Revolver24, new TFKitItem(TFLoadoutSlot.Melee, 356, "tf_weapon_knife", Knife, [new global::TF2.Server.Econ.TFOwnKitAttribute("sanguisuge", 1f)])];

    private static ImmutableArray<TFKitItem> Eternal =>
        [Revolver24, new TFKitItem(TFLoadoutSlot.Melee, 225, "tf_weapon_knife", Knife, [new global::TF2.Server.Econ.TFOwnKitAttribute("set_disguise_on_backstab", 1f),
                                                                                       new global::TF2.Server.Econ.TFOwnKitAttribute("mod_disguise_consumes_cloak", 1f)])];

    private static ImmutableArray<TFKitItem> Dagger =>
        [.. Stock, new TFKitItem(TFLoadoutSlot.Pda2, 60, "tf_weapon_invis", -1, [new global::TF2.Server.Econ.TFOwnKitAttribute("set_weapon_mode", 2f)])];

    private static TFHud Hud(ImmutableArray<TFKitItem> kit, bool disguised = true, float cloak = 100f, bool cloaked = false)
        => new(kit, [new TFMeter(TFSpyMeters.CloakMeter, cloak), new TFMeter(TFSpyMeters.Disguised, disguised ? 1f : 0f), new TFMeter(TFSpyMeters.Disguising, 0f),
                     new TFMeter(TFSpyMeters.Cloaked, cloaked ? 1f : 0f), new TFMeter(TFSpyMeters.Feign, 0f)], []);

    private static SelfState Spy(AiVector at, int health = 125, int weapon = Knife)
        => TFField.Self(at, health: health, clip: 6, reserve: 24, weapon: weapon, playerClass: TFClass.Spy);

    private static TFField Field(TFHud hud) => new(seed: 1) { Hud = hud };

    private static ActorFacts Enemy(int slot, AiVector at, float yaw, TFClass c = TFClass.Soldier)
        => new(new ActorId(slot, 1), at, AiVector.Zero, TFField.Shotgun, ActorActivity.None, 1f, Blue, (int)c, NameSlot: slot, Facing: new AiAngles(0f, yaw, 0f));

    private static string? AbilityOf(in IntentCommand i)
        => i.Action.Kind == ActionKind.Ability && TFAbilities.Table().TryGet(AbilityCall.Row(i.Action.WeaponSlot), out AbilityRow row) ? row.Name : null;

    /// <summary>One decide hurt by <paramref name="by"/> (in sight) at the Spy's <paramref name="health"/>, then one more: the second's intent.</summary>
    private static IntentCommand Hurt(TFField f, ActorFacts by, int health)
    {
        // The revolver in hand, so a Spy that stays in the fight shoots.
        f.StepHearing(Spy(Mid, health, Revolver), TFField.Ctf(), [AiEvent.Damaged(f.Bot, new Tick(f.Tick + 1), by.Id, 40f, new AiVector(1f, 0f, 0f), 0)], by);
        return f.StepDrawn(Spy(Mid, health, Revolver), TFField.Ctf(), by);
    }

    /// <summary>
    /// The Kunai found out at its 70 health gets away: no shot, the cloak pressed, the run for its spawn. The control: the
    /// stock knife in the same spot stays in the fight.
    /// </summary>
    [Fact]
    public void AKunaiFoundOutGetsAwayWhereTheStockKnifeFights()
    {
        ActorFacts soldier = Enemy(5, Mid + new AiVector(300f, 0f, 0f), 180f);
        TFField kunai = Field(Hud(Kunai, cloak: 50f));
        IntentCommand i = Hurt(kunai, soldier, 70);
        Assert.Equal("found out, getting away", kunai.Decider.Doing.Verdict);
        Assert.NotEqual(ActionKind.Fire, i.Action.Kind);
        Assert.True(Counter(kunai, "spy.kunai_flees") > 0);

        TFField stock = Field(Hud(Stock, cloak: 50f));
        Assert.Equal(ActionKind.Fire, Hurt(stock, soldier, 70).Action.Kind);
        Assert.NotEqual("found out, getting away", stock.Decider.Doing.Verdict);
        Assert.Equal(0, Counter(stock, "spy.kunai_flees"));
    }

    /// <summary>
    /// The Kunai getting away cloaks from 20 of meter (KunaiCloak); the control: the stock knife at the same 30 does not
    /// (its rule asks 40).
    /// </summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void AKunaiGettingAwayCloaksFromTwenty(bool kunai, bool cloaks)
    {
        TFField f = Field(Hud(kunai ? Kunai : Stock, cloak: 30f));
        ActorFacts soldier = Enemy(5, Mid + new AiVector(300f, 0f, 0f), 180f);
        bool pressed = AbilityOf(f.StepHearing(Spy(Mid, 70, Revolver), TFField.Ctf(),
                                               [AiEvent.Damaged(f.Bot, new Tick(f.Tick + 1), soldier.Id, 40f, new AiVector(1f, 0f, 0f), 0)], soldier)) == TFSpyClass.Cloak;
        for (int n = 0; n < 4; n++)
            pressed |= AbilityOf(f.StepDrawn(Spy(Mid, 70, Revolver), TFField.Ctf(), soldier)) == TFSpyClass.Cloak;
        Assert.Equal(cloaks, pressed);
    }

    /// <summary>
    /// Cloaked, the Cloak and Dagger drops the cloak short of its victim (650 u), or it never stabs; the control: the victim
    /// 1,000 u off, the cloak kept.
    /// </summary>
    [Theory]
    [InlineData(500f, true)]
    [InlineData(1000f, false)]
    public void ACloakAndDaggerDropsTheCloakShortOfItsVictim(float away, bool drops)
    {
        TFField f = Field(Hud(Dagger, cloak: 60f, cloaked: true));
        IntentCommand i = f.StepDrawn(Spy(Mid), TFField.Ctf(), Enemy(5, Mid + new AiVector(away, 0f, 0f), 0f, TFClass.Medic));
        Assert.Equal(drops, AbilityOf(i) == TFSpyClass.Cloak);
    }

    /// <summary>With a stab's stolen health (over the Spy's 125) the Kunai fights on; the control: at 70 it gets away.</summary>
    [Theory]
    [InlineData(200, false)]
    [InlineData(70, true)]
    public void AKunaiOverItsHealthFightsOn(int health, bool getsAway)
    {
        TFField kunai = Field(Hud(Kunai, cloak: 50f));
        Hurt(kunai, Enemy(5, Mid + new AiVector(300f, 0f, 0f), 180f), health);
        Assert.Equal(getsAway, kunai.Decider.Doing.Verdict == "found out, getting away");
    }

    /// <summary>YER's disguise by hand spends a full meter: none asked at 60, one at 100. The control: the stock knife at 60 dresses.</summary>
    [Theory]
    [InlineData(true, 60f, false)]
    [InlineData(true, 100f, true)]
    [InlineData(false, 60f, true)]
    public void AYerSpyDressesOnlyAtAFullMeter(bool yer, float meter, bool dresses)
    {
        TFField f = Field(Hud(yer ? Eternal : Stock, disguised: false, cloak: meter));
        string? row = AbilityOf(f.StepDrawn(Spy(Mid), TFField.Ctf()));
        Assert.Equal(dresses, row?.StartsWith("spy_disguise_", StringComparison.Ordinal) == true);
    }

    /// <summary>YER undisguised keeps its meter for the disguise: no cloak to cross. The control: the stock knife presses it.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AYerSpyUndisguisedKeepsItsMeter(bool yer, bool cloaks)
    {
        TFField f = Field(Hud(yer ? Eternal : Stock, disguised: false, cloak: 60f));
        IntentCommand i = f.StepDrawn(Spy(Mid), TFField.Ctf(), Enemy(5, Mid + new AiVector(1000f, 0f, 0f), 0f));
        Assert.Equal(cloaks, AbilityOf(i) == TFSpyClass.Cloak);
    }

    /// <summary>
    /// After a YER stab the Spy wears its victim and walks off: no cloak for 5 s with another enemy near. The control: the
    /// stock knife after the same stab cloaks to cross.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AYerSpyWalksOffAfterAStab(bool yer, bool cloaks)
    {
        TFField f = Field(Hud(yer ? Eternal : Stock, cloak: 60f));
        ActorFacts victim = Enemy(5, Mid + new AiVector(40f, 0f, 0f), 0f, TFClass.Medic);
        bool swung = false;
        for (int n = 0; n < 6 && !swung; n++)
            swung = f.StepDrawn(Spy(Mid), TFField.Ctf(), victim).Action.Kind == ActionKind.Fire;
        Assert.True(swung);
        f.StepHearing(Spy(Mid), TFField.Ctf(), [AiEvent.SightLost(f.Bot, new Tick(f.Tick + 1), victim.Id, victim.Origin, default)]);
        IntentCommand i = f.StepDrawn(Spy(Mid), TFField.Ctf(), Enemy(6, Mid + new AiVector(1000f, 300f, 0f), 0f));
        Assert.Equal(cloaks, AbilityOf(i) == TFSpyClass.Cloak);
    }

    /// <summary>The Cloak and Dagger cloaks from 25; the control: the stock watch at the same 30 does not (its rule is 40).</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ACloakAndDaggerCloaksFromTwentyFive(bool dagger, bool cloaks)
    {
        TFField f = Field(Hud(dagger ? Dagger : Stock, cloak: 30f));
        IntentCommand i = f.StepDrawn(Spy(Mid), TFField.Ctf(), Enemy(5, Mid + new AiVector(1000f, 0f, 0f), 0f));
        Assert.Equal(cloaks, AbilityOf(i) == TFSpyClass.Cloak);
    }

    /// <summary>Cloaked with nobody near, the Cloak and Dagger stays cloaked; the control: the stock watch drops it after a second clear.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ACloakAndDaggerStaysCloakedWithNobodyNear(bool dagger, bool drops)
    {
        TFField f = Field(Hud(dagger ? Dagger : Stock, cloak: 60f, cloaked: true));
        bool pressed = false;
        for (int n = 0; n < 12; n++)
            pressed |= AbilityOf(f.StepDrawn(Spy(Mid), TFField.Ctf())) == TFSpyClass.Cloak;
        Assert.Equal(drops, pressed);
    }

    /// <summary>
    /// Cloaked under 25 the Cloak and Dagger stands still (its cloak refills standing still), and stays still at 50 until it
    /// reaches 80. The controls: cloaked at 50 fresh it walks; the stock watch at 20 walks.
    /// </summary>
    [Fact]
    public void ACloakAndDaggerUnderItsMeterStandsStillUntilEighty()
    {
        TFField f = Field(Hud(Dagger, cloak: 20f, cloaked: true));
        f.StepDrawn(Spy(Mid), TFField.Ctf());
        Assert.Equal(MoveKind.Hold, f.StepDrawn(Spy(Mid), TFField.Ctf()).Move.Kind);
        f.Hud = Hud(Dagger, cloak: 50f, cloaked: true);
        Assert.Equal(MoveKind.Hold, f.StepDrawn(Spy(Mid), TFField.Ctf()).Move.Kind);
        f.Hud = Hud(Dagger, cloak: 85f, cloaked: true);
        Assert.NotEqual(MoveKind.Hold, f.StepDrawn(Spy(Mid), TFField.Ctf()).Move.Kind);

        TFField fresh = Field(Hud(Dagger, cloak: 50f, cloaked: true));
        fresh.StepDrawn(Spy(Mid), TFField.Ctf());
        Assert.NotEqual(MoveKind.Hold, fresh.StepDrawn(Spy(Mid), TFField.Ctf()).Move.Kind);
        TFField stock = Field(Hud(Stock, cloak: 20f, cloaked: true));
        stock.StepDrawn(Spy(Mid), TFField.Ctf());
        Assert.NotEqual(MoveKind.Hold, stock.StepDrawn(Spy(Mid), TFField.Ctf()).Move.Kind);
    }

    /// <summary>Each style is drawn: the table names it with its item, at the low weight a new style starts at.</summary>
    [Fact]
    public void TheStylesAreArchetypesAtALowWeight()
    {
        TFArchetypeTable table = TFSpyClass.Archetypes();
        Assert.Equal([TFSpyClass.KunaiKnife], table.Named(TFSpyClass.Kunai)!.Slots.Single(s => s.Slot == TFLoadoutSlot.Melee).Prefer.ToArray());
        Assert.Equal([TFSpyClass.EternalReward], table.Named(TFSpyClass.Eternal)!.Slots.Single(s => s.Slot == TFLoadoutSlot.Melee).Prefer.ToArray());
        Assert.Equal([TFSpyClass.CloakAndDagger], table.Named(TFSpyClass.CloakDagger)!.Slots.Single(s => s.Slot == TFLoadoutSlot.Pda2).Prefer.ToArray());
        Assert.All(new[] { TFSpyClass.Kunai, TFSpyClass.Eternal, TFSpyClass.CloakDagger }, n => Assert.Equal(TFSpyClass.StyleWeight, table.Named(n)!.Weight));
    }

    private static long Counter(TFField f, string name) => f.Decider.ClassCounters().Single(c => c.Key == name).Value;
}
