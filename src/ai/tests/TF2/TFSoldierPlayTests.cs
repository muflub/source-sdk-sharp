using SourceSharp.Abi;
using SourceSharp.Ai.Server;
using SourceSharp.Ai.TF2.Jump;
using SourceSharp.Ai.TF2.Knowledge;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using TF2.Server.Econ;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The Soldier's play by its own kit (plan_bots_teams_tf2 P7; research p7-research/soldier.md §4.3 and §4.5, the review's
/// fixes): point blank and dry swaps, the melee, the banners, the Direct Hit's aim, the jump's cost by
/// kit, sentry shelling and the target bonuses. On the synthetic field (<see cref="TFField"/>), the HUD's kit set per fact.
/// </summary>
public sealed class TFSoldierPlayTests
{
    private static readonly ActorId Enemy = new(5, 0x4000_0001), Mate = new(4, 0x4000_0001);
    private static readonly AiVector Mid = new(2048f, 256f, 0f);
    private const int Banner = 50;

    private static readonly WeaponKnowledge Weapons = new([
        .. TFField.Weapons.All,
        new WeaponFacts(Banner, "tf_weapon_buff_item", 0, 0.5f, 0f, false, false, 0f),
    ]);

    private static TFKitItem Item(TFLoadoutSlot slot, int defindex, string itemClass, int kind, params TFOwnKitAttribute[] attributes)
        => new(slot, defindex, itemClass, kind, [.. attributes]);

    private static readonly TFKitItem Launcher = Item(TFLoadoutSlot.Primary, 18, "tf_weapon_rocketlauncher", TFField.Launcher),
                                      Shotgun = Item(TFLoadoutSlot.Secondary, 10, "tf_weapon_shotgun", TFField.Shotgun),
                                      Shovel = Item(TFLoadoutSlot.Melee, 6, "tf_weapon_shovel", TFField.Shovel),
                                      BuffBanner = Item(TFLoadoutSlot.Secondary, 129, "tf_weapon_buff_item", Banner),
                                      Gunboats = Item(TFLoadoutSlot.Secondary, 133, "tf_wearable", -1, new TFOwnKitAttribute("rocket_jump_dmg_reduction", 0.4f)),
                                      DirectHit = Item(TFLoadoutSlot.Primary, 127, "tf_weapon_rocketlauncher_directhit", TFField.Launcher,
                                                       new TFOwnKitAttribute(TFItemFacts.SpeedScale, 1.8f), new TFOwnKitAttribute("mult_dmg", 1.25f));

    private static TFHud Kit(float rage, params TFKitItem[] items) => new([.. items], [new TFMeter(TFSoldierMeters.Rage, rage)], []);

    private static TFHud Kit(params TFKitItem[] items) => Kit(0f, items);

    private static TFHud StockKit() => Kit(Launcher, Shotgun, Shovel);

    private static TFField Field(TFHud kit, IJumpAdvisor? jumps = null)
        => new(weapons: Weapons, jumps: jumps, tune: p => p with { GlanceRate = 0f }) { Hud = kit };

    private static (ActorId, AiVector, AiVector, int) EnemyAt(float distance) => (Enemy, Mid + new AiVector(distance, 0f, 0f), AiVector.Zero, TFField.Blue);

    private static (ActorId, AiVector, AiVector, int) MateAt(float distance) => (Mate, Mid + new AiVector(0f, distance, 0f), AiVector.Zero, TFField.Red);

    private static bool Selects(in IntentCommand i, int kind) => i.Action.Kind == ActionKind.SelectWeapon && i.Action.WeaponSlot == EngineBotSelf.ByKind + kind;

    // ------------------------------------------------------------------ point blank, dry, melee

    /// <summary>
    /// A target so near the rocket would leave him under the floor (at 90 health, 60 u off) is not held fire at: the loaded
    /// shotgun comes out (research mistake 1; the user's ruling of 2026-11-27 measures "near" by the blast's cost).
    /// </summary>
    [Fact]
    public void AtPointBlankTheLoadedShotgunComesOut()
    {
        var f = Field(StockKit());
        IntentCommand i = f.Step(TFField.Self(Mid, health: 90, clip: 4), TFField.Ctf(), EnemyAt(60f));
        Assert.True(Selects(i, TFField.Shotgun), $"{i.Action}");
    }

    /// <summary>
    /// The Rocket Jumper's blasts cost him nothing (<c>no_self_blast_dmg</c>): at 90 health and 60 u off, where the stock
    /// launcher gives way to the shotgun, he fires (the user's ruling of 2026-11-27: no nearness refusal without self-damage).
    /// </summary>
    [Fact]
    public void ARocketJumperFiresAtPointBlankWhereTheStockLauncherSwaps()
    {
        TFKitItem jumper = Item(TFLoadoutSlot.Primary, 237, "tf_weapon_rocketlauncher", TFField.Launcher, new TFOwnKitAttribute("no_self_blast_dmg", 2f));
        IntentCommand stock = Field(StockKit()).Step(TFField.Self(Mid, health: 90, clip: 4), TFField.Ctf(), EnemyAt(60f));
        TFField field = Field(Kit(jumper, Shotgun, Shovel));
        var free = new List<ActionKind>();
        for (int k = 0; k < 4; k++)
            free.Add(field.Step(TFField.Self(Mid, health: 90, clip: 4), TFField.Ctf(), EnemyAt(60f)).Action.Kind);
        Assert.True(Selects(stock, TFField.Shotgun), $"the control: the stock launcher swaps ({stock.Action})");
        Assert.Contains(ActionKind.Fire, free);
        Assert.DoesNotContain(ActionKind.SelectWeapon, free);
    }

    /// <summary>
    /// The Gunboats' 0.4 is a jump's: a rocket that hurts an enemy takes the whole blast off him (review r4-hit finding 2;
    /// stock tf_gamerules.cpp:7449-7456). At 70 health with an enemy 60 u off the expected cost is the stock launcher's,
    /// about 68, which would leave him 2, inside the estimate's margin: he does not fire the rocket (with the 0.4, about 27,
    /// he would).
    /// </summary>
    [Fact]
    public void TheGunboatsDoNotCheapenACloseShot()
    {
        TFField boats = Field(Kit(Launcher, Gunboats, Shovel)), stock = Field(StockKit());
        boats.Step(TFField.Self(Mid, health: 100, clip: 4), TFField.Ctf(), EnemyAt(400f));
        stock.Step(TFField.Self(Mid, health: 100, clip: 4), TFField.Ctf(), EnemyAt(400f));
        AiVector near = Mid + new AiVector(60f, 0f, 0f);
        Assert.True(stock.Decider.RocketSelfDamageAt(near) > 50f, $"the stimulus: a close blast costs the stock kit over 50 ({stock.Decider.RocketSelfDamageAt(near)})");
        Assert.Equal(stock.Decider.RocketSelfDamageAt(near), boats.Decider.RocketSelfDamageAt(near), 0.01f);
        var acts = new List<ActionKind>();
        for (int k = 0; k < 4; k++)
            acts.Add(boats.Step(TFField.Self(Mid, health: 70, clip: 4), TFField.Ctf(), EnemyAt(60f)).Action.Kind);
        Assert.DoesNotContain(ActionKind.Fire, acts);
    }

    /// <summary>
    /// The swap tests the point the engage aimed at, not the target's place (review r4-hit): at 60 health an enemy 175 u off
    /// standing still is worth a rocket (his blast is past the radius); one running at him at 500 u/s is led about 80 u nearer,
    /// where the blast would not leave him alive by the margin, so the engage holds the rocket, and the shotgun comes out where the place alone said the rocket
    /// pays (no shot and no swap).
    /// </summary>
    [Fact]
    public void ATargetLedIntoPointBlankBringsTheShotgunOut()
    {
        AiVector at = Mid + new AiVector(175f, 0f, 0f), running = new(-500f, 0f, 0f);
        (ActorId, AiVector, AiVector, int) still = (Enemy, at, AiVector.Zero, TFField.Blue), rushing = (Enemy, at, running, TFField.Blue);
        var calm = Field(StockKit());
        var stillActs = new List<IntentCommand>();
        for (int k = 0; k < 4; k++)
            stillActs.Add(calm.Step(TFField.Self(Mid, health: 60, clip: 4), TFField.Ctf(), still));
        Assert.True(calm.Decider.CloseRocketPays(at, TFDecider.CloseRocketShotMargin), "the control: the place alone pays");
        Assert.Contains(stillActs, i => i.Action.Kind == ActionKind.Fire);
        var rush = Field(StockKit());
        var rushActs = new List<IntentCommand>();
        for (int k = 0; k < 4; k++)
            rushActs.Add(rush.Step(TFField.Self(Mid, health: 60, clip: 4), TFField.Ctf(), rushing));
        Assert.DoesNotContain(rushActs, i => i.Action.Kind == ActionKind.Fire);
        Assert.Contains(rushActs, i => Selects(i, TFField.Shotgun));
    }

    /// <summary>At point blank (100 u, a blast of about 73 at 75 health) with no secondary gun (a banner), the melee weapon comes out.</summary>
    [Fact]
    public void AtPointBlankWithNoGunTheShovelComesOut()
    {
        var f = Field(Kit(Launcher, BuffBanner, Shovel));
        IntentCommand i = f.Step(TFField.Self(Mid, health: 75, clip: 4), TFField.Ctf(), EnemyAt(100f));
        Assert.True(Selects(i, TFField.Shovel), $"{i.Action}");
    }

    /// <summary>A dry launcher is swapped for the shotgun inside stock's 500 u (tf_bot.cpp:3384), not at 550 u.</summary>
    [Fact]
    public void ADryLauncherIsSwappedInsideStocksRangeOnly()
    {
        IntentCommand At(float distance) => Field(StockKit()).Step(TFField.Self(Mid, clip: 0), TFField.Ctf(), EnemyAt(distance));
        Assert.True(Selects(At(450f), TFField.Shotgun));
        Assert.Equal(ActionKind.None, At(550f).Action.Kind);
    }

    /// <summary>A dry launcher with no gun and the target within the melee's swap range: the shovel.</summary>
    [Fact]
    public void ADryLauncherWithNoGunTakesTheShovelUpClose()
    {
        var f = Field(Kit(Launcher, Gunboats, Shovel));
        Assert.True(Selects(f.Step(TFField.Self(Mid, clip: 0), TFField.Ctf(), EnemyAt(130f)), TFField.Shovel));
    }

    /// <summary>The shotgun dry with the target still near: the shovel; the launcher's turn comes once the target is off.</summary>
    [Fact]
    public void ADryShotgunUpCloseGivesWayToTheShovel()
    {
        var f = Field(StockKit());
        Assert.True(Selects(f.Step(TFField.Self(Mid, clip: 0, weapon: TFField.Shotgun), TFField.Ctf(), EnemyAt(100f)), TFField.Shovel));
    }

    /// <summary>The shovel out with the target gone past its reach: the launcher, loaded when last in hand, comes back.</summary>
    [Fact]
    public void TheShovelGivesWayToTheLauncherOnceTheTargetIsOff()
    {
        var f = Field(StockKit());
        IntentCommand i = f.Step(TFField.Self(Mid, clip: 0, weapon: TFField.Shovel), TFField.Ctf(), EnemyAt(600f));
        Assert.True(Selects(i, TFField.Launcher), $"{i.Action}");
    }

    // ------------------------------------------------------------------ banners

    /// <summary>A full banner with a teammate within 450 u and an enemy in sight is popped: the banner comes out.</summary>
    [Fact]
    public void AFullBannerWithAMateAndAnEnemyComesOut()
    {
        var f = Field(Kit(100f, Launcher, BuffBanner, Shovel));
        IntentCommand i = f.Step(TFField.Self(Mid, clip: 4), TFField.Ctf(), EnemyAt(800f), MateAt(200f));
        Assert.True(Selects(i, Banner), $"{i.Action}");
    }

    /// <summary>A banner not full is not taken out (the control: the same scene full pops it, above).</summary>
    [Fact]
    public void ABannerNotFullStaysAway()
    {
        var f = Field(Kit(99f, Launcher, BuffBanner, Shovel));
        IntentCommand i = f.Step(TFField.Self(Mid, clip: 4), TFField.Ctf(), EnemyAt(800f), MateAt(200f));
        Assert.False(Selects(i, Banner));
    }

    /// <summary>A full banner with no teammate within 450 u is held: popped alone it buffs nobody but the bot (research mistake 4).</summary>
    [Fact]
    public void AFullBannerWithNoMateNearIsHeld()
    {
        var f = Field(Kit(100f, Launcher, BuffBanner, Shovel));
        IntentCommand i = f.Step(TFField.Self(Mid, clip: 4), TFField.Ctf(), EnemyAt(800f), MateAt(600f));
        Assert.False(Selects(i, Banner));
    }

    /// <summary>A full banner is never popped carrying the enemy's flag (stock's gate, tf_bot.cpp:4567).</summary>
    [Fact]
    public void AFullBannerIsNotPoppedCarrying()
    {
        var f = Field(Kit(100f, Launcher, BuffBanner, Shovel));
        IntentCommand i = f.Step(TFField.Self(Mid, clip: 4), TFField.Ctf(blue: ObjectiveState.Carried, blueCarrier: 2), EnemyAt(800f), MateAt(200f));
        Assert.False(Selects(i, Banner));
    }

    /// <summary>The banner in hand and full: the trigger deploys it.</summary>
    [Fact]
    public void TheBannerInHandIsDeployed()
    {
        var f = Field(Kit(100f, Launcher, BuffBanner, Shovel));
        IntentCommand i = f.Step(TFField.Self(Mid, clip: 0, weapon: Banner), TFField.Ctf(), MateAt(200f));
        Assert.Equal(ActionKind.Fire, i.Action.Kind);
    }

    /// <summary>
    /// The pop is pressed through the friend gate with the teammate it was due for straight ahead in the view's line (the
    /// review's C1: the gate cancelled it, and the bot stood in the fight with the banner out and no weapon).
    /// </summary>
    [Fact]
    public void TheBannerIsDeployedWithAMateStraightAhead()
    {
        var f = Field(Kit(100f, Launcher, BuffBanner, Shovel));
        IntentCommand i = f.Step(TFField.Self(Mid, clip: 0, weapon: Banner), TFField.Ctf(), EnemyAt(800f), (Mate, Mid + new AiVector(200f, 0f, 0f), AiVector.Zero, TFField.Red));
        Assert.Equal(ActionKind.Fire, i.Action.Kind);
    }

    /// <summary>A banner out and pressed past its time with the meter still full (the pop is not happening) gives way to the launcher.</summary>
    [Fact]
    public void ABannerThatDoesNotPopGivesWayToTheLauncher()
    {
        var f = Field(Kit(100f, Launcher, BuffBanner, Shovel));
        IntentCommand[] decides = [.. Enumerable.Range(0, 30).Select(_ => f.Step(TFField.Self(Mid, clip: 0, weapon: Banner), TFField.Ctf(), EnemyAt(800f), MateAt(200f)))];
        Assert.Contains(decides, i => Selects(i, TFField.Launcher));
    }

    /// <summary>A banner out with the meter spent goes back to the launcher at once.</summary>
    [Fact]
    public void ASpentBannerInHandGoesBackToTheLauncher()
    {
        var f = Field(Kit(40f, Launcher, BuffBanner, Shovel));
        Assert.True(Selects(f.Step(TFField.Self(Mid, clip: 0, weapon: Banner), TFField.Ctf(), EnemyAt(800f)), TFField.Launcher));
    }

    private static long Counter(TFField f, string name) => f.Decider.ClassCounters().Single(c => c.Key == name).Value;

    /// <summary>A pop is counted when the meter falls from full (the game's deploy draining it), not when the trigger is pressed.</summary>
    [Fact]
    public void APopIsCountedWhenTheMeterFallsNotWhenPressed()
    {
        var f = Field(Kit(100f, Launcher, BuffBanner, Shovel));
        for (int k = 0; k < 3; k++)
            f.Step(TFField.Self(Mid, clip: 0, weapon: Banner), TFField.Ctf(), MateAt(200f));
        Assert.Equal(0, Counter(f, "soldier.banner_pops"));
        f.Hud = Kit(97f, Launcher, BuffBanner, Shovel);
        f.Step(TFField.Self(Mid, clip: 4), TFField.Ctf(), MateAt(200f));
        Assert.Equal(1, Counter(f, "soldier.banner_pops"));
    }

    // ------------------------------------------------------------------ the Direct Hit, the jump's cost

    /// <summary>The Direct Hit aims at the body of a grounded target 800 u off; the stock launcher at its feet (its 44 u blast misses at the feet).</summary>
    [Fact]
    public void TheDirectHitAimsAtTheBodyWhereTheStockLauncherAimsAtTheFeet()
    {
        AimPoint Aim(TFKitItem launcher) => Field(Kit(launcher, Shotgun, Shovel)).Step(TFField.Self(Mid, clip: 4), TFField.Ctf(), EnemyAt(800f)).Look.Aim;
        Assert.Equal(AimPoint.Feet, Aim(Launcher));
        Assert.Equal(AimPoint.Body, Aim(DirectHit));
    }

    /// <summary>
    /// A jump's cost is the kit's share of the plan's (the Gunboats pay 0.4): with 105 health a jump that costs 30 takes a
    /// stock Soldier under its floor of 90 (75), and a Gunboats Soldier, who pays 12, not (93).
    /// </summary>
    [Fact]
    public void TheGunboatsTakeAJumpTheStockKitCannotAfford()
    {
        int Jumps(TFHud kit)
        {
            var f = Field(kit, new TFJumpAdvice());
            return Enumerable.Range(0, 20).Select(_ => f.Step(TFField.Self(new AiVector(300f, 256f, 0f), health: 105, velocity: new AiVector(240f, 0f, 0f)), TFField.Ctf()))
                             .Count(i => f.BeginsJump(i));
        }

        Assert.Equal(0, Jumps(StockKit()));
        Assert.Equal(1, Jumps(Kit(Launcher, Gunboats, Shovel)));
    }

    /// <summary>
    /// The Direct Hit's rocket does 1.25 times the damage, but not its self blast, which the game takes from the launcher
    /// script's damage (stock tf_gamerules.cpp:5669-5671, review r5-sol2 finding 3): at 125 health a jump that costs 30
    /// leaves a stock Soldier and a Direct Hit Soldier alike 95, over their floor of 90, and both take it.
    /// </summary>
    [Fact]
    public void TheDirectHitPaysTheStockBlastForAJump()
    {
        int Jumps(TFHud kit)
        {
            var f = Field(kit, new TFJumpAdvice());
            return Enumerable.Range(0, 20).Select(_ => f.Step(TFField.Self(new AiVector(300f, 256f, 0f), health: 125, velocity: new AiVector(240f, 0f, 0f)), TFField.Ctf()))
                             .Count(i => f.BeginsJump(i));
        }

        Assert.Equal(1, Jumps(StockKit()));
        Assert.Equal(1, Jumps(Kit(DirectHit, Shotgun, Shovel)));
    }

    /// <summary>A kit with no_self_blast_dmg pays nothing for a jump: at 95 health it takes the jump a stock kit cannot.</summary>
    [Fact]
    public void NoSelfBlastDamageMeansAFreeJump()
    {
        int Jumps(TFHud kit)
        {
            var f = Field(kit, new TFJumpAdvice());
            return Enumerable.Range(0, 20).Select(_ => f.Step(TFField.Self(new AiVector(300f, 256f, 0f), health: 95, velocity: new AiVector(240f, 0f, 0f)), TFField.Ctf()))
                             .Count(i => f.BeginsJump(i));
        }

        Assert.Equal(0, Jumps(StockKit()));
        Assert.Equal(1, Jumps(Kit(Item(TFLoadoutSlot.Primary, 237, "tf_weapon_rocketlauncher", TFField.Launcher, new TFOwnKitAttribute("no_self_blast_dmg", 1f)), Shotgun, Shovel)));
    }

    // ------------------------------------------------------------------ targets

    /// <summary>A Sniper is picked over a Soldier a little nearer (research [W2]: fragile high-value classes first).</summary>
    [Fact]
    public void ASniperIsPickedOverANearerSoldier()
    {
        var sniper = new ActorId(6, 0x4000_0001);
        var f = Field(StockKit());
        IntentCommand i = f.StepDrawn(TFField.Self(Mid, clip: 4), TFField.Ctf(),
                                      new ActorFacts(Enemy, Mid + new AiVector(700f, 0f, 0f), AiVector.Zero, TFField.Launcher, ActorActivity.None, 1f, TFField.Blue,
                                                     Class: (int)TFClass.Soldier),
                                      new ActorFacts(sniper, Mid + new AiVector(760f, 64f, 0f), AiVector.Zero, TFField.Launcher, ActorActivity.None, 1f, TFField.Blue,
                                                     Class: (int)TFClass.Sniper));
        Assert.Equal(sniper, f.Decider.Doing.Target);
    }

    // ------------------------------------------------------------------ the Pyro

    private static ActorFacts Pyro(float distance, float yaw)
        => new(Enemy, Mid + new AiVector(distance, 0f, 0f), AiVector.Zero, TFField.Launcher, ActorActivity.None, 1f, TFField.Blue, Class: (int)TFClass.Pyro,
               Facing: new AiAngles(0f, yaw, 0f));

    /// <summary>A Pyro 300 u off facing the bot gets no rocket (it would come back, research mistake 2): the shotgun comes out instead.</summary>
    [Fact]
    public void APyroFacingTheBotGetsTheShotgunNotARocket()
    {
        IntentCommand i = Field(StockKit()).StepDrawn(TFField.Self(Mid, clip: 4), TFField.Ctf(), Pyro(300f, 180f));
        Assert.NotEqual(ActionKind.Fire, i.Action.Kind);
        Assert.True(Selects(i, TFField.Shotgun), $"{i.Action}");
    }

    /// <summary>The same Pyro facing away is rocketed as any target (the control of the fact above).</summary>
    [Fact]
    public void APyroFacingAwayIsRocketed()
    {
        IntentCommand i = Field(StockKit()).StepDrawn(TFField.Self(Mid, clip: 4), TFField.Ctf(), Pyro(300f, 0f));
        Assert.Equal(ActionKind.Fire, i.Action.Kind);
    }

    /// <summary>
    /// A Pyro facing a bot that has no gun to take out (a banner kit) gets a rocket at his feet, not a held trigger until the
    /// shovel's reach (the review's C7; the shotgun kit's hold is the fact above).
    /// </summary>
    [Fact]
    public void APyroFacingABotWithNoGunGetsARocket()
    {
        IntentCommand i = Field(Kit(Launcher, BuffBanner, Shovel)).StepDrawn(TFField.Self(Mid, clip: 4), TFField.Ctf(), Pyro(300f, 180f));
        Assert.Equal(ActionKind.Fire, i.Action.Kind);
    }

    // ------------------------------------------------------------------ a lull's loads (the review's C8)

    /// <summary>Decides of a lull with the launcher in hand and full, after a fight that left the shotgun with <paramref name="shells"/>: whether the shotgun is taken out.</summary>
    private static bool LullTakesTheShotgunOut(int shells)
    {
        var f = Field(StockKit());
        f.Step(TFField.Self(Mid, clip: shells, weapon: TFField.Shotgun), TFField.Ctf(), EnemyAt(400f));
        for (int n = 0; n < 40; n++)
        {
            if (Selects(f.Step(TFField.Self(Mid, clip: 4), TFField.Ctf()), TFField.Shotgun))
                return true;
        }

        return false;
    }

    /// <summary>A shotgun a fight left short is taken out in the lull to be loaded (a holstered weapon does not reload).</summary>
    [Fact]
    public void AShotgunLeftShortIsTakenOutToLoadInALull() => Assert.True(LullTakesTheShotgunOut(2));

    /// <summary>A shotgun left full stays away in the lull (the control of the fact above).</summary>
    [Fact]
    public void AShotgunLeftFullStaysAwayInALull() => Assert.False(LullTakesTheShotgunOut(6));

    /// <summary>The first lull decide with the shotgun out after a fight that left it with <paramref name="shells"/>, the launcher full when last in hand.</summary>
    private static IntentCommand LullWithTheShotgunOut(int shells)
    {
        var f = Field(StockKit());
        f.Step(TFField.Self(Mid, clip: 4), TFField.Ctf(), EnemyAt(800f));
        IntentCommand i = default;
        for (int n = 0; n < 40 && i.Action.Kind == ActionKind.None; n++)
            i = f.Step(TFField.Self(Mid, clip: shells, weapon: TFField.Shotgun), TFField.Ctf());
        return i;
    }

    /// <summary>A short shotgun out in a lull, the launcher full, is loaded before the launcher comes back.</summary>
    [Fact]
    public void AShortShotgunOutInALullIsLoaded() => Assert.Equal(ActionKind.Reload, LullWithTheShotgunOut(3).Action.Kind);

    /// <summary>
    /// A short shotgun out in a lull with the launcher left at 1 of 4 and no rockets in reserve: the shotgun is loaded; the launcher,
    /// with nothing to load, is no reason to swap back (the review's C5).
    /// </summary>
    [Fact]
    public void ALauncherWithNothingToLoadDoesNotCallTheShortShotgunAway()
    {
        var f = Field(StockKit());
        f.Step(TFField.Self(Mid, clip: 1, reserve: 0), TFField.Ctf(), EnemyAt(800f));
        IntentCommand i = default;
        for (int n = 0; n < 40 && i.Action.Kind == ActionKind.None; n++)
            i = f.Step(TFField.Self(Mid, clip: 2, weapon: TFField.Shotgun), TFField.Ctf());
        Assert.Equal(ActionKind.Reload, i.Action.Kind);
    }

    /// <summary>A shotgun left short with no shells in reserve is not taken out in the lull: there is nothing to load (the review's C5).</summary>
    [Fact]
    public void AShortShotgunWithNoShellsStaysAway()
    {
        var f = Field(StockKit());
        f.Step(TFField.Self(Mid, clip: 2, reserve: 0, weapon: TFField.Shotgun), TFField.Ctf(), EnemyAt(400f));
        for (int n = 0; n < 40; n++)
            Assert.False(Selects(f.Step(TFField.Self(Mid, clip: 4), TFField.Ctf()), TFField.Shotgun));
    }

    /// <summary>A full shotgun out in a lull gives way to the launcher (the control of the fact above).</summary>
    [Fact]
    public void AFullShotgunOutInALullGivesWayToTheLauncher() => Assert.True(Selects(LullWithTheShotgunOut(6), TFField.Launcher));

    // ------------------------------------------------------------------ sentries

    private static readonly ThingFacts Sentry = new(77, ThingKind.Building, (int)TFThingType.Sentry, new AiVector(3500f, 256f, 0f), AiVector.Zero, TFField.Blue,
                                                    Level: 1, Health: 150);

    /// <summary>An enemy sentry in view from between 1.1 and 1.5 times its range, nobody else in sight: the launcher is fired at its body.</summary>
    [Fact]
    public void ASentryInViewFromTheBandIsShelled()
    {
        var f = Field(StockKit());
        IntentCommand[] decides = [.. Enumerable.Range(0, 5).Select(_ => f.StepSeeing(TFField.Self(Mid, clip: 4), TFField.Ctf(), [Sentry]))];
        Assert.Contains(decides, i => i.Action.Kind == ActionKind.Fire && i.Look.Kind == LookKind.Point && i.Look.Point.DistanceTo(Sentry.Origin) < 64f);
    }

    /// <summary>A sentry seen from afar and out of view now: the bot goes to a spot in the band, along its line to the sentry (stock 1.1-1.5 x its range).</summary>
    [Fact]
    public void ARememberedSentryIsShelledFromTheBand()
    {
        var f = Field(StockKit());
        var far = new AiVector(1000f, 256f, 0f);
        f.StepSeeing(TFField.Self(far, clip: 4), TFField.Ctf(), [Sentry]);
        f.Step(TFField.Self(far, clip: 4), TFField.Ctf());
        Assert.Equal(TFDecider.ClassBranch, f.Branch);
        // Stock's band, 1.1 to 1.5 times the sentry's 1,100 u (tf_bot_destroy_enemy_sentry.cpp:244,304,325), by number.
        Assert.Equal(1100f, TFKnowledge.SentryRange);
        Assert.InRange(f.Decider.Doing.Goal.DistanceTo(Sentry.Origin), 1210f, 1650f);
    }

    /// <summary>
    /// On the points stance, a sentry guarding the point seen from 2,500 u: a Direct Hit Soldier goes to a spot in the band to shell
    /// it (its shelling outweighs the points: the class plan's E, the user's 2026-11-26 ruling), where a stock launcher keeps to
    /// the point (the control).
    /// </summary>
    [Fact]
    public void ADirectHitSoldierGoesToShellASentryGuardingThePoint()
    {
        var point = new ObjectiveKnowledge([new Objective(20, ObjectiveKind.Capture, TFField.Blue, 1 << TFField.Red, ObjectiveState.Open, new AiVector(3300f, 256f, 0f))]);
        (string Branch, AiVector Goal) Going(TFHud kit)
        {
            var f = new TFField(weapons: Weapons, mates: [3], tune: p => p with { GlanceRate = 0f, ScoreNoise = 0f }) { Hud = kit };
            f.Decider.HoldStance(TFStance.Points);
            var far = new AiVector(1000f, 256f, 0f);
            f.StepSeeing(TFField.Self(far, clip: 4), point, [Sentry]);
            for (int k = 0; k < 3; k++)
                f.Step(TFField.Self(far, clip: 4), point);
            return (f.Branch, f.Decider.Doing.Goal);
        }

        Assert.Equal(TFDecider.PointsBranch, Going(StockKit()).Branch);
        (string branch, AiVector goal) = Going(Kit(DirectHit, Shotgun, Shovel));
        Assert.Equal(TFDecider.ClassBranch, branch);
        Assert.InRange(goal.DistanceTo(Sentry.Origin), 1210f, 1650f);
    }

    /// <summary>A sentry seen from past shelling's reach (3,000 u) is not gone for: the bot keeps to its objective.</summary>
    [Fact]
    public void ASentryPastTheReachIsNotShelled()
    {
        var f = Field(StockKit());
        var far = new AiVector(400f, 256f, 0f);
        f.StepSeeing(TFField.Self(far, clip: 4), TFField.Ctf(), [Sentry]);
        f.Step(TFField.Self(far, clip: 4), TFField.Ctf());
        Assert.NotEqual(TFDecider.ClassBranch, f.Branch);
    }

    /// <summary>
    /// At the shelling spot with no sight of the sentry there is no line of fire from it (stock tests one for its spot): he looks
    /// at the gun's place a moment (<see cref="TFDecider.SoldierShellLookSeconds"/>), then the sentry is given up and the bot goes
    /// back to its objective.
    /// </summary>
    [Fact]
    public void AShellingSpotWithNoLineOfFireIsGivenUp()
    {
        var f = Field(StockKit());
        var far = new AiVector(1000f, 256f, 0f);
        f.StepSeeing(TFField.Self(far, clip: 4), TFField.Ctf(), [Sentry]);
        f.Step(TFField.Self(far, clip: 4), TFField.Ctf());
        AiVector spot = f.Decider.Doing.Goal;
        Assert.Equal(TFDecider.ClassBranch, f.Branch);
        IntentCommand first = f.Step(TFField.Self(spot, clip: 4), TFField.Ctf());
        Assert.Equal((TFDecider.ClassBranch, "looking for a sentry", 0L), (f.Branch, f.Decider.Doing.Verdict, Counter(f, "soldier.shell_give_ups")));
        Assert.True(first.Look.Point.DistanceTo(Sentry.Origin) < 64f, $"looks at the gun's place: {first.Look.Point}");
        for (int k = 0; k < ShellDecides(TFDecider.SoldierShellLookSeconds + 0.2f); k++)
            f.Step(TFField.Self(spot, clip: 4), TFField.Ctf());
        Assert.NotEqual(TFDecider.ClassBranch, f.Branch);
        Assert.Equal((1L, 1L), (Counter(f, "soldier.shell_give_ups"), Counter(f, "soldier.shell_spots_blind")));
    }

    private static int ShellDecides(float seconds) => (int)MathF.Ceiling(seconds / (0.015f * DecideSchedule.Period));

    /// <summary>A sight table over the floor whose standing eyes see each other only when one stands in a cell <paramref name="sees"/> picks.</summary>
    private sealed class GunSight(NavGraph graph, Func<AiVector, bool> sees) : ICellSight, SourceSharp.Ai.Server.Nav.ILongSight
    {
        public float Range => 1024f;

        public float LongRange => 3000f;

        public bool Visible(int a, int b) => VisibleFar(a, b) && graph.Cell(a).Centre.DistanceTo(graph.Cell(b).Centre) <= Range;

        public bool VisibleFar(int a, int b) => sees(graph.Cell(a).Centre) || sees(graph.Cell(b).Centre);

        public float Exposure(int cell) => 0f;
    }

    private static TFField SightField(TFHud kit, Func<AiVector, bool> sees, int[]? mates = null, TeamZone[]? zones = null, ICellSight? sight = null)
    {
        NavGraph floor = TFField.Floor();
        return new(weapons: Weapons, floor: floor, sight: sight ?? new GunSight(floor, sees), mates: mates, zones: zones,
                   tune: p => p with { GlanceRate = 0f, ScoreNoise = 0f }) { Hud = kit };
    }

    /// <summary>A near table alone (1,024 u, no long-line pass), under the band's 1,210 u: it cannot answer for a shelling spot.</summary>
    private sealed class NearSight : ICellSight
    {
        public float Range => 1024f;

        public bool Visible(int a, int b) => true;

        public float Exposure(int cell) => 0f;
    }

    private static readonly AiVector ShellFrom = new(600f, 256f, 0f);

    /// <summary>The goal of a Direct Hit (or <paramref name="kit"/>) Soldier who saw the sentry from <see cref="ShellFrom"/> on <paramref name="f"/>.</summary>
    private static AiVector FirstSpot(TFField f)
    {
        f.StepSeeing(TFField.Self(ShellFrom, clip: 4), TFField.Ctf(), [Sentry]);
        f.Step(TFField.Self(ShellFrom, clip: 4), TFField.Ctf());
        return f.Decider.Doing.Goal;
    }

    /// <summary>
    /// The walk to the spot has a clock (review r5-sol5 B1): held at one place short of it, the gun seen again every few seconds,
    /// he gives the sentry up past the shelling time and his set-off distance at 150 u/s (15 + 2,900 / 150 = 34 s), and counts
    /// it; under it (<see cref="TheWalkToTheSpotIsNotGivenUp"/>, 20 s) he does not.
    /// </summary>
    [Fact]
    public void AWalkThatNeverReachesTheSpotIsGivenUp()
    {
        var f = SightField(Kit(DirectHit, Shotgun, Shovel), at => at.Y > 448f);
        FirstSpot(f);
        for (int k = 0; k < ShellDecides(40f); k++)
        {
            if (k % ShellDecides(5f) == 0)
                f.StepSeeing(TFField.Self(ShellFrom, clip: 4), TFField.Ctf(), [Sentry]);
            else
                f.Step(TFField.Self(ShellFrom, clip: 4), TFField.Ctf());
        }

        Assert.Equal((1L, 0L), (Counter(f, "soldier.shell_walk_give_ups"), Counter(f, "soldier.shell_spots_blind")));
    }

    /// <summary>
    /// A death clears the shelling target, so after the respawn the spot is asked again from where he stands (review r5-sol5 B1):
    /// his first spot was the band's west end nearest his first place; dead and back in the band's south side with the gun out of
    /// view, the spot is the seeing cell nearest that place, not the old one.
    /// </summary>
    [Fact]
    public void ADeathAsksTheSpotAgainFromTheRespawn()
    {
        var f = SightField(Kit(DirectHit, Shotgun, Shovel), at => at.Y > 448f);
        AiVector first = FirstSpot(f);
        f.Step(TFField.Self(ShellFrom, clip: 4) with { Flags = SelfFlags.Grounded, Health = 0 }, TFField.Ctf());
        var back = new AiVector(2400f, 32f, 0f);
        f.StepSeeing(TFField.Self(back, clip: 4), TFField.Ctf(), [Sentry]);
        f.Step(TFField.Self(back, clip: 4), TFField.Ctf());
        AiVector again = f.Decider.Doing.Goal;
        Assert.Equal((TFDecider.ClassBranch, "to shell a sentry"), (f.Branch, f.Decider.Doing.Verdict));
        Assert.True(again.DistanceTo(first) > TFField.CellSize && again.DistanceTo(back) < first.DistanceTo(back), $"first {first}, again {again}");
    }

    /// <summary>A sentry on no cell and none within 128 u of it (a ledge off the graph) is given up, not walked at (review r5-sol5 B1).</summary>
    [Fact]
    public void ASentryOffTheGraphIsGivenUp()
    {
        var f = SightField(Kit(DirectHit, Shotgun, Shovel), _ => true);
        ThingFacts ledge = Sentry with { Origin = new AiVector(3500f, 900f, 0f) };
        f.StepSeeing(TFField.Self(ShellFrom, clip: 4), TFField.Ctf(), [ledge]);
        f.Step(TFField.Self(ShellFrom, clip: 4), TFField.Ctf());
        Assert.Equal((1L, 1L), (Counter(f, "soldier.shell_no_spot"), Counter(f, "soldier.shell_give_ups")));
    }

    /// <summary>
    /// At the spot his view decides, not the band (review r5-sol5 B2): a stock launcher's spot on the band's outer ring (about
    /// 1,630 u), and he stopped 90 u short of it on his side (1,716 u, past the band) with the gun in view, shells it and gives
    /// nothing up over 2 s (<see cref="AShellingSpotWithNoLineOfFireIsGivenUp"/> is the blind control).
    /// </summary>
    [Fact]
    public void AtTheSpotPastTheBandTheGunInViewIsShelled()
    {
        var f = SightField(StockKit(), at => at.Y > 448f);
        AiVector spot = FirstSpot(f), stopped = spot - new AiVector(90f, 0f, 0f);
        Assert.True(stopped.DistanceTo(Sentry.Origin) > TFKnowledge.SentryRange * TFDecider.SoldierShellFar, $"the stimulus: past the band ({stopped.DistanceTo(Sentry.Origin)})");
        for (int k = 0; k < ShellDecides(2f); k++)
            f.StepSeeing(TFField.Self(stopped, clip: 4), TFField.Ctf(), [Sentry]);
        Assert.Equal(("shelling a sentry", 0L), (f.Decider.Doing.Verdict, Counter(f, "soldier.shell_give_ups")));
    }

    /// <summary>
    /// A spot found blind is remembered for its gun (review r5-sol5 B3): reached with no sight of the gun and given up, the gun
    /// seen again after its 45 s gets a spot more than 128 u from that one.
    /// </summary>
    [Fact]
    public void ABlindSpotIsLeftOutTheNextTime()
    {
        var f = SightField(Kit(DirectHit, Shotgun, Shovel), at => at.Y > 448f);
        AiVector blind = FirstSpot(f);
        for (int k = 0; k < ShellDecides(1.5f); k++)
            f.Step(TFField.Self(blind, clip: 4), TFField.Ctf());
        Assert.Equal(1L, Counter(f, "soldier.shell_spots_blind"));
        for (int k = 0; k < ShellDecides(TFDecider.SoldierShellMemorySeconds + 1f); k++)
            f.Step(TFField.Self(ShellFrom, clip: 4), TFField.Ctf());
        AiVector next = FirstSpot(f);
        Assert.True(next.Y > 448f && next.DistanceTo(blind) > TFDecider.BlindSpotReach, $"blind {blind}, next {next}");
    }

    /// <summary>
    /// Leaving the spot ends its look (review r5-sol5 B5): at the spot half a second, taken off it five, and back, he looks
    /// again before giving it up, rather than at once on the first arrival's clock.
    /// </summary>
    [Fact]
    public void BackAtTheSpotHeLooksAgain()
    {
        var f = SightField(Kit(DirectHit, Shotgun, Shovel), at => at.Y > 448f);
        AiVector spot = FirstSpot(f), off = spot - new AiVector(400f, 0f, 0f);
        for (int k = 0; k < ShellDecides(0.5f); k++)
            f.Step(TFField.Self(spot, clip: 4), TFField.Ctf());
        for (int k = 0; k < ShellDecides(5f); k++)
            f.Step(TFField.Self(off, clip: 4), TFField.Ctf());
        Assert.Equal("to shell a sentry", f.Decider.Doing.Verdict);
        f.Step(TFField.Self(spot, clip: 4), TFField.Ctf());
        Assert.Equal(("looking for a sentry", 0L), (f.Decider.Doing.Verdict, Counter(f, "soldier.shell_give_ups")));
    }

    /// <summary>A shelling spot is never in the enemy's respawn room (review r5-sol5 B4): with the nearest seeing cells in it, the spot is past it.</summary>
    [Fact]
    public void TheShellingSpotIsNotInTheEnemysSpawnRoom()
    {
        TeamZone room = new(TFField.Blue, ZoneKind.RespawnRoom, new AiVector(1800f, 384f, -16f), new AiVector(2300f, 512f, 200f));
        AiVector open = FirstSpot(SightField(Kit(DirectHit, Shotgun, Shovel), at => at.Y > 448f));
        AiVector spot = FirstSpot(SightField(Kit(DirectHit, Shotgun, Shovel), at => at.Y > 448f, zones: [room]));
        Assert.True(room.Contains(open), $"the control: the open field's spot is in the room's place ({open})");
        Assert.False(room.Contains(spot), $"{spot}");
    }

    /// <summary>A near table alone cannot answer for the band (review r5-sol5 B4): the spot is the band's middle on the line, as with no table.</summary>
    [Fact]
    public void ANearTableAloneTakesTheLineSpot()
    {
        var f = SightField(Kit(DirectHit, Shotgun, Shovel), _ => true, sight: new NearSight());
        AiVector spot = FirstSpot(f);
        Assert.Equal((TFDecider.ClassBranch, "to shell a sentry"), (f.Branch, f.Decider.Doing.Verdict));
        Assert.InRange(spot.DistanceTo(Sentry.Origin), 1420f, 1440f);
        Assert.InRange(spot.Y, 250f, 262f);
    }

    /// <summary>
    /// The shelling spot is a place the sight table says sees the gun (the class plan: "with a line to it (ours has the sight
    /// tables)"), not the band's middle on the line from the sentry: with only the floor's north row seeing it, a Direct Hit
    /// Soldier who saw it from 2,900 u goes to a north-row cell within the Direct Hit's band (1,210 to 1,500 u), the nearest to him.
    /// </summary>
    [Fact]
    public void TheShellingSpotIsOneTheSightTableSaysSeesTheGun()
    {
        var f = SightField(Kit(DirectHit, Shotgun, Shovel), at => at.Y > 448f);
        var far = new AiVector(600f, 256f, 0f);
        f.StepSeeing(TFField.Self(far, clip: 4), TFField.Ctf(), [Sentry]);
        f.Step(TFField.Self(far, clip: 4), TFField.Ctf());
        AiVector spot = f.Decider.Doing.Goal;
        Assert.Equal((TFDecider.ClassBranch, "to shell a sentry"), (f.Branch, f.Decider.Doing.Verdict));
        Assert.True(spot.Y > 448f, $"a cell that sees the gun: {spot}");
        Assert.InRange(spot.DistanceTo(Sentry.Origin), 1210f, TFDecider.DirectFar);
        Assert.True(spot.DistanceTo(Sentry.Origin) > TFDecider.DirectFar - 3f * TFField.CellSize, $"the nearest to him in the band: {spot}");
    }

    /// <summary>When the sight table says no place in the band sees the gun, the sentry is given up at once, and counted.</summary>
    [Fact]
    public void ASentryNoSpotSeesIsGivenUp()
    {
        var f = SightField(Kit(DirectHit, Shotgun, Shovel), _ => false);
        var far = new AiVector(600f, 256f, 0f);
        f.StepSeeing(TFField.Self(far, clip: 4), TFField.Ctf(), [Sentry]);
        f.Step(TFField.Self(far, clip: 4), TFField.Ctf());
        Assert.Equal((1L, 1L), (Counter(f, "soldier.shell_no_spot"), Counter(f, "soldier.shell_give_ups")));
    }

    /// <summary>
    /// Two sentries no spot sees are each given up once, and stay given up (lane r5sol: one give-up slot let them take turns,
    /// asked and given up every decide, 1,435 times in one live run).
    /// </summary>
    [Fact]
    public void TwoSentriesNoSpotSeesAreEachGivenUpOnce()
    {
        // On the points stance, where a Direct Hit's shelling (0.675) outweighs the points (0.5): each sentry is taken up.
        var f = SightField(Kit(DirectHit, Shotgun, Shovel), _ => false, mates: [3]);
        f.Decider.HoldStance(TFStance.Points);
        var point = new ObjectiveKnowledge([new Objective(20, ObjectiveKind.Capture, TFField.Blue, 1 << TFField.Red, ObjectiveState.Open, new AiVector(3300f, 256f, 0f))]);
        var far = new AiVector(600f, 256f, 0f);
        ThingFacts second = Sentry with { Id = 78, Origin = new AiVector(3400f, 448f, 0f) };
        f.StepSeeing(TFField.Self(far, clip: 4), point, [Sentry, second]);
        for (int k = 0; k < ShellDecides(8f); k++)
            f.Step(TFField.Self(far, clip: 4), point);
        Assert.Equal((2L, 2L), (Counter(f, "soldier.shell_no_spot"), Counter(f, "soldier.shell_give_ups")));
        Assert.NotEqual(TFDecider.ClassBranch, f.Branch);
    }

    /// <summary>
    /// Standing on no cell (in the air, off the graph) the spot cannot be asked: he heads for the sentry and asks again, and gives
    /// nothing up.
    /// </summary>
    [Fact]
    public void OffTheGraphTheSpotIsAskedAgainNotGivenUp()
    {
        var f = SightField(Kit(DirectHit, Shotgun, Shovel), _ => false);
        var off = new AiVector(600f, 900f, 0f);
        f.StepSeeing(TFField.Self(off, clip: 4), TFField.Ctf(), [Sentry]);
        f.Step(TFField.Self(off, clip: 4), TFField.Ctf());
        Assert.Equal((TFDecider.ClassBranch, "to shell a sentry", 0L, 0L),
                     (f.Branch, f.Decider.Doing.Verdict, Counter(f, "soldier.shell_no_spot"), Counter(f, "soldier.shell_give_ups")));
    }

    /// <summary>
    /// A sentry is given up only after the spot was reached and the gun not seen from it: walking to the spot past the shelling
    /// time (20 s, over its 15) gives nothing up, where the old timer ran from when the bot set out.
    /// </summary>
    [Fact]
    public void TheWalkToTheSpotIsNotGivenUp()
    {
        var f = SightField(Kit(DirectHit, Shotgun, Shovel), at => at.Y > 448f);
        var far = new AiVector(600f, 256f, 0f);
        f.StepSeeing(TFField.Self(far, clip: 4), TFField.Ctf(), [Sentry]);
        for (int k = 0; k < ShellDecides(20f); k++)
            f.Step(TFField.Self(far, clip: 4), TFField.Ctf());
        Assert.Equal((TFDecider.ClassBranch, "to shell a sentry", 0L), (f.Branch, f.Decider.Doing.Verdict, Counter(f, "soldier.shell_give_ups")));
    }

    /// <summary>A sentry shelled past its time (15 s) is given up: still shelled at 10 s, not at 18 s (rockets from the band do not kill a tended nest).</summary>
    [Fact]
    public void ShellingASentryGivesUpAfterItsTime()
    {
        var f = Field(StockKit());
        int Decides(float seconds) => (int)(seconds / (0.015f * DecideSchedule.Period));
        for (int k = 0; k < Decides(10f); k++)
            f.StepSeeing(TFField.Self(Mid, clip: 4), TFField.Ctf(), [Sentry]);
        Assert.Equal((TFDecider.ClassBranch, 0L), (f.Branch, Counter(f, "soldier.shell_give_ups")));
        for (int k = 0; k < Decides(8f); k++)
            f.StepSeeing(TFField.Self(Mid, clip: 4), TFField.Ctf(), [Sentry]);
        Assert.NotEqual(TFDecider.ClassBranch, f.Branch);
        Assert.Equal(1, Counter(f, "soldier.shell_give_ups"));
    }

    /// <summary>
    /// A sentry that does not cover the bot's objective (far from the enemy's flag) is passed by for the objective: by the
    /// scores (shelling's 0.45 under a far Fetch's 0.7, which drops to a quarter only for a flag inside a sentry's range) and by
    /// the cover rule (no shelling of a sentry that guards nothing the bot goes for).
    /// </summary>
    [Fact]
    public void ASentryThatGuardsNoObjectiveIsPassedBy()
    {
        var f = Field(StockKit());
        var aside = Sentry with { Origin = new AiVector(700f, 256f, 0f) };
        f.StepSeeing(TFField.Self(Mid, clip: 4), TFField.Ctf(), [aside]);
        f.StepSeeing(TFField.Self(Mid, clip: 4), TFField.Ctf(), [aside]);
        Assert.NotEqual(TFDecider.ClassBranch, f.Branch);
    }

    // ------------------------------------------------------------------ the meter

    /// <summary>
    /// No two readers of the HUD's meters share a place in their chain (the binding's own census looks only at chains named
    /// "...Hook"): two at one order throw at the chain's first call, and live the medigun's and the Soldier's, both at 0,
    /// made every sense tick throw, so no bot was ever given a class.
    /// </summary>
    [Fact]
    public void NoTwoHudMeterReadersShareAnOrder()
    {
        static int Order(Type t)
            => typeof(IOrderedHook).IsAssignableFrom(t) ? ((IOrderedHook)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(t)).HookOrder : 0;
        Type[] readers = [.. typeof(TFSoldierMeters).Assembly.GetTypes().Where(t => t.IsClass && !t.IsAbstract && typeof(ITFHudMeters).IsAssignableFrom(t))];
        Assert.Contains(typeof(TFSoldierMeters), readers);
        Assert.Contains(typeof(TFMedigunMeters), readers);
        Assert.Empty(readers.GroupBy(Order).Where(g => g.Count() > 1).Select(g => $"{g.Key}: {string.Join(", ", g.Select(t => t.Name))}"));
    }
}
