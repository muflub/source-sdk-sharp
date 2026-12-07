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

    /// <summary>The table's "no spot", split by why: the counters of each reason after one sentry is given up for none.</summary>
    private static (long OffGraph, long Unseen, long PastBand, long NotWalked, long Refused) Misses(TFField f)
        => (Counter(f, "soldier.shell_no_spot_off_graph"), Counter(f, "soldier.shell_no_spot_unseen"), Counter(f, "soldier.shell_no_spot_past_band"),
            Counter(f, "soldier.shell_no_spot_not_walked"), Counter(f, "soldier.shell_no_spot_refused"));

    /// <summary>No place out of the gun's range sees it (a nest seen from nowhere out of its reach): the miss is counted unseen.</summary>
    [Fact]
    public void ANestSeenFromNowhereIsCountedUnseen()
    {
        var f = SightField(Kit(DirectHit, Shotgun, Shovel), _ => false);
        FirstSpot(f);
        Assert.Equal((0L, 1L, 0L, 0L, 0L), Misses(f));
    }

    /// <summary>
    /// Only places past the Direct Hit's band (1,500 u) see the gun, within the hands' reach (2,000 u): the miss is counted past
    /// the band, not unseen.
    /// </summary>
    [Fact]
    public void AGunSeenOnlyPastTheBandIsCountedPastTheBand()
    {
        var f = SightField(Kit(DirectHit, Shotgun, Shovel), at => at.X < 1900f);
        FirstSpot(f);
        Assert.Equal((0L, 0L, 1L, 0L, 0L), Misses(f));
    }

    /// <summary>The floor with its north row cut off from the rest: no way onto it.</summary>
    private static NavGraph NorthRowCut()
    {
        var b = new NavGraphBuilder();
        var ids = new CellId[TFField.Length, TFField.Width];
        for (int x = 0; x < TFField.Length; x++)
        {
            for (int y = 0; y < TFField.Width; y++)
            {
                ids[x, y] = b.AddCell(new NavCell(x * TFField.CellSize, y * TFField.CellSize, (x + 1) * TFField.CellSize, (y + 1) * TFField.CellSize, 0f,
                                                  ClearanceClasses.Stand | ClearanceClasses.Crouch, NavCellFlags.None, 1f));
            }
        }

        for (int x = 0; x < TFField.Length; x++)
        {
            for (int y = 0; y < TFField.Width; y++)
            {
                if (x + 1 < TFField.Length)
                    b.AddBoth(ids[x, y], ids[x + 1, y], NavEdgeType.Walk);
                if (y + 1 < TFField.Width - 1)
                    b.AddBoth(ids[x, y], ids[x, y + 1], NavEdgeType.Walk);
            }
        }

        return b.Build();
    }

    /// <summary>Only the north row sees the gun and no way leads onto it: the miss is counted not walked to.</summary>
    [Fact]
    public void ABandSeenButNotWalkedToIsCountedNotWalked()
    {
        NavGraph cut = NorthRowCut();
        var f = new TFField(weapons: Weapons, floor: cut, sight: new GunSight(cut, at => at.Y > 448f), tune: p => p with { GlanceRate = 0f, ScoreNoise = 0f })
        {
            Hud = Kit(DirectHit, Shotgun, Shovel),
        };
        FirstSpot(f);
        Assert.Equal((0L, 0L, 0L, 1L, 0L), Misses(f));
    }

    /// <summary>Every seeing place in the band lies in the enemy's respawn room: the miss is counted refused.</summary>
    [Fact]
    public void ABandAllInTheEnemysRoomIsCountedRefused()
    {
        TeamZone room = new(TFField.Blue, ZoneKind.RespawnRoom, new AiVector(1500f, 384f, -16f), new AiVector(2600f, 512f, 200f));
        var f = SightField(Kit(DirectHit, Shotgun, Shovel), at => at.Y > 448f && at.X > 1700f, zones: [room]);
        FirstSpot(f);
        Assert.Equal((0L, 0L, 0L, 0L, 1L), Misses(f));
    }

    /// <summary>A gun on no cell and none near it: the miss is counted off the graph.</summary>
    [Fact]
    public void AGunOffTheGraphIsCountedOffTheGraph()
    {
        var f = SightField(Kit(DirectHit, Shotgun, Shovel), _ => true);
        ThingFacts ledge = Sentry with { Origin = new AiVector(3500f, 900f, 0f) };
        f.StepSeeing(TFField.Self(ShellFrom, clip: 4), TFField.Ctf(), [ledge]);
        f.Step(TFField.Self(ShellFrom, clip: 4), TFField.Ctf());
        Assert.Equal((1L, 0L, 0L, 0L, 0L), Misses(f));
    }

    // A nest seen from nowhere out of its range: only the floor's south rows east of 2,700 u see the gun, all of them inside its
    // range, so the band has no spot and the corner is a cell out of that sight beside it.
    private static bool NestSight(AiVector at) => at.X > 2700f && at.Y < 192f;

    // The point the nest guards, on the points stance, where a Direct Hit's shelling (0.675) outweighs the points (0.5).
    private static readonly ObjectiveKnowledge NestPoint
        = new([new Objective(20, ObjectiveKind.Capture, TFField.Blue, 1 << TFField.Red, ObjectiveState.Open, new AiVector(3300f, 256f, 0f))]);

    /// <summary>A Direct Hit Soldier on the points stance over the nest's sight, who saw the nest from <see cref="ShellFrom"/>: his first goal.</summary>
    private static (TFField Field, AiVector Goal) NestField()
    {
        var f = SightField(Kit(DirectHit, Shotgun, Shovel), NestSight, mates: [3]);
        f.Decider.HoldStance(TFStance.Points);
        f.StepSeeing(TFField.Self(ShellFrom, clip: 4), NestPoint, [Sentry]);
        f.Step(TFField.Self(ShellFrom, clip: 4), NestPoint);
        return (f, f.Decider.Doing.Goal);
    }

    /// <summary>The corner and its peek of a Direct Hit Soldier who saw the nest from <see cref="ShellFrom"/>, on a fresh field.</summary>
    private static (TFField Field, AiVector Corner, AiVector Peek) CornerField(int clip = 4) => CornerField(clip, out _);

    /// <summary><see cref="CornerField(int)"/>, with the decide at the corner.</summary>
    private static (TFField Field, AiVector Corner, AiVector Peek) CornerField(int clip, out IntentCommand atCorner)
    {
        (TFField f, _) = NestField();
        AiVector corner = WalkToCorner(f, NestPoint);
        atCorner = f.Step(TFField.Self(corner, clip: clip), NestPoint);
        return (f, corner, f.Decider.Doing.Goal);
    }

    /// <summary>
    /// Walks him along his goals (the corner search's way, a leg at a time) with the launcher empty, so at the corner he waits there
    /// rather than peek: the corner, where the verdict turns to waiting.
    /// </summary>
    private static AiVector WalkToCorner(TFField f, ObjectiveKnowledge objectives)
    {
        for (int k = 0; k < 100 && f.Decider.Doing.Verdict == "to a sentry's corner"; k++)
        {
            AiVector goal = f.Decider.Doing.Goal;
            f.Step(TFField.Self(goal, clip: 0), objectives);
            if (f.Decider.Doing.Verdict == "at a sentry's corner")
                return goal;
        }

        throw new InvalidOperationException($"never came to the corner: {f.Decider.Doing.Verdict}");
    }

    /// <summary>
    /// No place out of the nest's range sees it, and a cell out of its sight lies beside its fire: he goes to that corner (stock's
    /// corner stand, tf_bot_destroy_enemy_sentry.cpp:451-523) rather than give the sentry up (<see cref="ASentryNoSpotSeesIsGivenUp"/>
    /// is the control: a gun that sees nothing has no fire to stand beside).
    /// </summary>
    [Fact]
    public void ANestSeenFromNowhereIsShelledFromACorner()
    {
        (TFField f, _) = NestField();
        Assert.Equal((TFDecider.ClassBranch, "to a sentry's corner", 0L, 1L), (f.Branch, f.Decider.Doing.Verdict, Counter(f, "soldier.shell_give_ups"), Counter(f, "soldier.corner_stands")));
        AiVector corner = WalkToCorner(f, NestPoint);
        Assert.False(NestSight(corner), $"the corner is out of the gun's sight: {corner}");
        Assert.True(corner.DistanceTo(Sentry.Origin) < TFKnowledge.SentryRange, $"and inside its range: {corner}");
    }

    /// <summary>A field of 16 u cells, a map's size (cp_granary's are 16 u): 256 x 48 of them over x 0..4,096, y 0..768.</summary>
    private static NavGraph FineGrid()
    {
        const float size = 16f;
        const int length = 256, width = 48;
        var b = new NavGraphBuilder();
        var ids = new CellId[length, width];
        for (int x = 0; x < length; x++)
        {
            for (int y = 0; y < width; y++)
                ids[x, y] = b.AddCell(new NavCell(x * size, y * size, (x + 1) * size, (y + 1) * size, 0f, ClearanceClasses.Stand | ClearanceClasses.Crouch, NavCellFlags.None, 1f));
        }

        for (int x = 0; x < length; x++)
        {
            for (int y = 0; y < width; y++)
            {
                if (x + 1 < length)
                    b.AddBoth(ids[x, y], ids[x + 1, y], NavEdgeType.Walk);
                if (y + 1 < width)
                    b.AddBoth(ids[x, y], ids[x, y + 1], NavEdgeType.Walk);
            }
        }

        return b.Build();
    }

    /// <summary>A Direct Hit Soldier on the points stance over <paramref name="grid"/> and the nest's sight.</summary>
    private static TFField NestFieldOn(NavGraph grid)
    {
        var f = new TFField(weapons: Weapons, floor: grid, sight: new GunSight(grid, NestSight), mates: [3], tune: p => p with { GlanceRate = 0f, ScoreNoise = 0f })
        {
            Hud = Kit(DirectHit, Shotgun, Shovel),
        };
        f.Decider.HoldStance(TFStance.Points);
        f.StepSeeing(TFField.Self(ShellFrom, clip: 4), NestPoint, [Sentry]);
        f.Step(TFField.Self(ShellFrom, clip: 4), NestPoint);
        return f;
    }

    /// <summary>
    /// The corner is found however many cells lie between him and the fire: on a field of 16 u cells (256 x 48), the walk from
    /// <see cref="ShellFrom"/> to the fire's edge passes about 8,000 of them, past the Demoman's search of 6,000.
    /// </summary>
    [Fact]
    public void ACornerFarAcrossFineCellsIsFound()
    {
        TFField f = NestFieldOn(FineGrid());
        Assert.Equal(("to a sentry's corner", 1L, 0L), (f.Decider.Doing.Verdict, Counter(f, "soldier.corner_stands"), Counter(f, "soldier.corner_none")));
    }

    /// <summary>At the corner with the launcher loaded, he peeks: the step is to the cell beside it in the gun's sight, his look on the gun.</summary>
    [Fact]
    public void AtTheCornerHePeeksIntoTheGunsSight()
    {
        (TFField f, AiVector corner, AiVector peek) = CornerField();
        Assert.Equal(("peeking at a sentry", 1L), (f.Decider.Doing.Verdict, Counter(f, "soldier.corner_peeks")));
        // The goal is the peek cell aimed a follower's stop past its middle, into the fire: within a cell, that stop and the corner's
        // arrival of where he stands.
        float reach = TFField.CellSize + SourceSharp.Ai.Server.Nav.NavFollower.ArriveRadius + TFDecider.CornerArriveUnits;
        Assert.True(NestSight(peek) && peek.DistanceTo(corner) <= reach, $"corner {corner}, peek {peek}");
    }

    /// <summary>
    /// The peek shows the gun inside its range: he stops there and fires the launcher at it, where out of a corner a sentry in
    /// range is never shelled (<see cref="ASentryInViewFromTheBandIsShelled"/> is the band's, and the general play keeps out).
    /// </summary>
    [Fact]
    public void APeekThatShowsTheGunFiresAtIt()
    {
        (TFField f, _, AiVector peek) = CornerField();
        IntentCommand shot = f.StepSeeing(TFField.Self(peek, clip: 4), NestPoint, [Sentry]);
        Assert.True(peek.DistanceTo(Sentry.Origin) < TFKnowledge.SentryRange, $"the stimulus: inside the range ({peek.DistanceTo(Sentry.Origin)})");
        Assert.Equal((ActionKind.Fire, MoveKind.Hold, "peeking at a sentry"), (shot.Action.Kind, shot.Move.Kind, f.Decider.Doing.Verdict));
        Assert.True(shot.Look.Point.DistanceTo(Sentry.Origin) < 64f, $"at the gun: {shot.Look.Point}");
    }

    /// <summary>
    /// The peek stops where the view first shows the gun, short of the peek cell (the least step into its fire); not seen there,
    /// he steps on (the control).
    /// </summary>
    [Fact]
    public void APeekStopsWhereTheGunFirstShows()
    {
        (TFField f, AiVector corner, AiVector peek) = CornerField();
        AiVector between = corner + ((peek - corner) * 0.25f);
        IntentCommand blind = f.Step(TFField.Self(between, clip: 4), NestPoint);
        Assert.True(between.DistanceTo(peek) > TFDecider.CornerArriveUnits, $"the stimulus: short of the peek ({between.DistanceTo(peek)})");
        Assert.Equal(MoveKind.Follow, blind.Move.Kind);
        IntentCommand seen = f.StepSeeing(TFField.Self(between, clip: 4), NestPoint, [Sentry]);
        Assert.Equal((MoveKind.Hold, "peeking at a sentry"), (seen.Move.Kind, f.Decider.Doing.Verdict));
    }

    /// <summary>
    /// A peek that shows the gun by the corner, its rockets out with the gun still in view: he goes back past the corner, the sentry kept
    /// (the corner is asked whether the gun sees it only once he is at rest there).
    /// </summary>
    [Fact]
    public void APeekSeenByTheCornerStepsBackNotGivenUp()
    {
        (TFField f, AiVector corner, AiVector peek) = CornerField();
        AiVector between = corner + ((peek - corner) * 0.25f);
        f.StepSeeing(TFField.Self(between, clip: 4), NestPoint, [Sentry]);
        f.StepSeeing(TFField.Self(between, clip: 2), NestPoint, [Sentry]);
        f.StepSeeing(TFField.Self(between, clip: 2), NestPoint, [Sentry]);
        Assert.Equal(("to a sentry's corner", 0L, 0L), (f.Decider.Doing.Verdict, Counter(f, "soldier.shell_give_ups"), Counter(f, "soldier.corner_seen_give_ups")));
    }

    /// <summary>
    /// Peeks that show the gun shell it for the shelling time from the first (15 s), then give it up: kept at 10 s, given up at 16 s.
    /// </summary>
    [Fact]
    public void CorneringGivesUpAfterTheShellingTime()
    {
        (TFField f, _, AiVector peek) = CornerField();
        for (int k = 0; k < ShellDecides(10f); k++)
            f.StepSeeing(TFField.Self(peek, clip: 4), NestPoint, [Sentry]);
        Assert.Equal((TFDecider.ClassBranch, 0L), (f.Branch, Counter(f, "soldier.shell_give_ups")));
        for (int k = 0; k < ShellDecides(6f); k++)
            f.StepSeeing(TFField.Self(peek, clip: 4), NestPoint, [Sentry]);
        Assert.Equal(1L, Counter(f, "soldier.shell_give_ups"));
    }

    /// <summary>
    /// A round's start (its freeze) between two spells of shelling begins a new take: 10 s, the freeze, 10 s more, and nothing is
    /// given up, where 16 s on one clock is (<see cref="CorneringGivesUpAfterTheShellingTime"/>).
    /// </summary>
    [Fact]
    public void ARoundsFreezeStartsANewShellingClock()
    {
        (TFField f, _, AiVector peek) = CornerField();
        for (int k = 0; k < ShellDecides(10f); k++)
            f.StepSeeing(TFField.Self(peek, clip: 4), NestPoint, [Sentry]);
        f.StepSeeing(TFField.Self(peek, clip: 4, extra: SelfFlags.Frozen), NestPoint, [Sentry]);
        for (int k = 0; k < ShellDecides(10f); k++)
            f.StepSeeing(TFField.Self(peek, clip: 4), NestPoint, [Sentry]);
        Assert.Equal(0L, Counter(f, "soldier.shell_give_ups"));
    }

    /// <summary>A freeze of several decides begins one take: the corner is worked out once more, not once a decide.</summary>
    [Fact]
    public void AFreezeBeginsOneTake()
    {
        (TFField f, _, AiVector peek) = CornerField();
        for (int k = 0; k < 6; k++)
            f.StepSeeing(TFField.Self(peek, clip: 4, extra: SelfFlags.Frozen), NestPoint, [Sentry]);
        Assert.Equal(2L, Counter(f, "soldier.corner_stands"));
    }

    /// <summary>
    /// A decide away keeps the corner while its way stands: over twelve seeds, each bot that took one and waits at it is, after an enemy
    /// in sight for a decide, waiting at the same corner again (a corner drawn anew would send some elsewhere).
    /// </summary>
    [Fact]
    public void ADecideAwayKeepsTheCorner()
    {
        int kept = 0;
        for (ulong seed = 1; seed <= 12; seed++)
        {
            NavGraph g = TFField.Floor();
            var f = new TFField(seed: seed, weapons: Weapons, floor: g, sight: new GunSight(g, NestSight), mates: [3], tune: p => p with { GlanceRate = 0f, ScoreNoise = 0f })
            {
                Hud = Kit(DirectHit, Shotgun, Shovel),
            };
            f.Decider.HoldStance(TFStance.Points);
            f.StepSeeing(TFField.Self(ShellFrom, clip: 4), NestPoint, [Sentry]);
            f.Step(TFField.Self(ShellFrom, clip: 4), NestPoint);
            if (f.Decider.Doing.Verdict != "to a sentry's corner")
                continue;
            AiVector corner = WalkToCorner(f, NestPoint);
            f.StepSeeing(TFField.Self(corner, clip: 0), NestPoint, [], null, ScoutBy(corner));
            for (int k = 0; k < ShellDecides(3f) && f.Branch != TFDecider.ClassBranch; k++)
                f.Step(TFField.Self(corner, clip: 0), NestPoint);
            Assert.Equal((seed, "at a sentry's corner"), (seed, f.Decider.Doing.Verdict));
            kept++;
        }

        Assert.True(kept >= 4, $"the stimulus: bots that took the corner ({kept})");
    }

    /// <summary>
    /// The corner is drawn among every approach (stock's <c>RandomInt</c>), on a stream of the bot's own: over twelve seeds the nest
    /// gets more than one corner (without the draw every bot takes the first found).
    /// </summary>
    [Fact]
    public void TheCornerIsDrawnPerBot()
    {
        var corners = new HashSet<AiVector>();
        int taken = 0;
        for (ulong seed = 1; seed <= 12; seed++)
        {
            NavGraph g = TFField.Floor();
            var f = new TFField(seed: seed, weapons: Weapons, floor: g, sight: new GunSight(g, NestSight), mates: [3], tune: p => p with { GlanceRate = 0f, ScoreNoise = 0f })
            {
                Hud = Kit(DirectHit, Shotgun, Shovel),
            };
            f.Decider.HoldStance(TFStance.Points);
            f.StepSeeing(TFField.Self(ShellFrom, clip: 4), NestPoint, [Sentry]);
            f.Step(TFField.Self(ShellFrom, clip: 4), NestPoint);
            if (f.Decider.Doing.Verdict != "to a sentry's corner")
                continue;   // a seed whose bot keeps to the point (its draws of the tree's ties)
            taken++;
            corners.Add(WalkToCorner(f, NestPoint));
        }

        Assert.True(taken >= 4, $"the stimulus: bots that took the corner ({taken})");
        Assert.True(corners.Count > 1, $"{corners.Count} corner(s)");
    }

    /// <summary>
    /// The peek cell reached and the gun not in view (the table's sight is a 128 u node's): he steps on toward the gun, counted,
    /// where with the gun in view he holds (<see cref="APeekThatShowsTheGunFiresAtIt"/>).
    /// </summary>
    [Fact]
    public void ABlindPeekCellStepsOnTowardTheGun()
    {
        (TFField f, _, AiVector peek) = CornerField();
        IntentCommand on = f.Step(TFField.Self(peek, clip: 4), NestPoint);
        Assert.Equal((MoveKind.Follow, "peeking at a sentry"), (on.Move.Kind, f.Decider.Doing.Verdict));
        Assert.True(f.Decider.Doing.Goal.DistanceTo(Sentry.Origin) < TFField.CellSize, $"toward the gun: {f.Decider.Doing.Goal}");
        Assert.Equal((1L, 1L), (Counter(f, "soldier.corner_peeks_reached"), Counter(f, "soldier.corner_peeks_stepped_on")));
    }

    /// <summary>The step on ends <see cref="TFDecider.CornerPeekReach"/> from the corner: 200 u on he still walks, 300 u on he holds.</summary>
    [Fact]
    public void TheStepOnEndsAtItsReach()
    {
        (TFField f, AiVector corner, AiVector peek) = CornerField();
        f.Step(TFField.Self(peek, clip: 4), NestPoint);
        AiVector toGun = new AiVector(Sentry.Origin.X - corner.X, Sentry.Origin.Y - corner.Y, 0f).Normalised();
        IntentCommand near = f.Step(TFField.Self(corner + (toGun * 200f), clip: 4), NestPoint);
        IntentCommand far = f.Step(TFField.Self(corner + (toGun * 300f), clip: 4), NestPoint);
        Assert.Equal((MoveKind.Follow, MoveKind.Hold, "peeking at a sentry"), (near.Move.Kind, far.Move.Kind, f.Decider.Doing.Verdict));
    }

    /// <summary>Once the peek's two rockets are out (the clip down from 4 to 2) he steps back to the corner.</summary>
    [Fact]
    public void ThePeeksRocketsOutHeStepsBack()
    {
        (TFField f, AiVector corner, AiVector peek) = CornerField();
        f.StepSeeing(TFField.Self(peek, clip: 3), NestPoint, [Sentry]);
        Assert.Equal("peeking at a sentry", f.Decider.Doing.Verdict);
        f.StepSeeing(TFField.Self(peek, clip: 2), NestPoint, [Sentry]);
        AiVector back = f.Decider.Doing.Goal;
        Assert.Equal("to a sentry's corner", f.Decider.Doing.Verdict);
        Assert.True(!NestSight(back) && back.DistanceTo(corner) <= TFDecider.CornerArriveUnits + SourceSharp.Ai.Server.Nav.NavFollower.ArriveRadius, $"corner {corner}, back {back}");
    }

    /// <summary>At the corner with one rocket loaded he waits there, his look on the gun's place: a peek is two rockets.</summary>
    [Fact]
    public void WithOneRocketHeWaitsAtTheCorner()
    {
        (TFField f, _, _) = CornerField(1, out IntentCommand atCorner);
        Assert.Equal(("at a sentry's corner", MoveKind.Hold, 0L), (f.Decider.Doing.Verdict, atCorner.Move.Kind, Counter(f, "soldier.corner_peeks")));
    }

    /// <summary>Two peeks that never show the gun give it up (the table's sight said the step would): counted, and the branch left.</summary>
    [Fact]
    public void TwoBlindPeeksGiveTheSentryUp()
    {
        (TFField f, AiVector corner, AiVector peek) = CornerField();
        for (int n = 0; n < 2; n++)
        {
            for (int k = 0; k < ShellDecides(TFDecider.CornerPeekSeconds + 0.2f); k++)
                f.Step(TFField.Self(peek, clip: 4), NestPoint);
            for (int k = 0; k < ShellDecides(TFDecider.CornerRestSeconds + 0.2f) && n == 0; k++)
                f.Step(TFField.Self(corner, clip: 4), NestPoint);
        }

        Assert.Equal((2L, 1L, 1L), (Counter(f, "soldier.corner_peeks"), Counter(f, "soldier.corner_blind_give_ups"), Counter(f, "soldier.shell_give_ups")));
        Assert.NotEqual(TFDecider.ClassBranch, f.Branch);
    }

    /// <summary>
    /// The gun in view inside its range while the corner is his way: he does not run out of its range (the general play's reflex,
    /// <see cref="TFDecider.SentryVerdict"/>); hurt to half he does (the control: shelling needs health over half).
    /// </summary>
    [Fact]
    public void WhileCorneringASentryInRangeIsNotRunFrom()
    {
        (TFField f, _, AiVector peek) = CornerField();
        f.StepSeeing(TFField.Self(peek, clip: 4), NestPoint, [Sentry]);
        Assert.NotEqual(TFDecider.SentryVerdict, f.Decider.Doing.Verdict);
        f.StepSeeing(TFField.Self(peek, clip: 4) with { Health = 80 }, NestPoint, [Sentry]);
        Assert.Equal(TFDecider.SentryVerdict, f.Decider.Doing.Verdict);
    }

    // ------------------------------------------------------------------ the corner's ways out and its walk

    private static readonly ObjectiveKnowledge FarPoint
        = new([new Objective(21, ObjectiveKind.Capture, TFField.Blue, 1 << TFField.Red, ObjectiveState.Open, new AiVector(700f, 256f, 0f))]);

    /// <summary>
    /// The objective moves on mid-peek (the nest no longer guards it): two decides on, the gun in view inside its range runs him out of
    /// it.
    /// </summary>
    [Fact]
    public void TheObjectiveMovingOnEndsTheCornersLeaveToStayInRange()
    {
        (TFField f, _, AiVector peek) = CornerField();
        for (int k = 0; k < 3; k++)
            f.StepSeeing(TFField.Self(peek, clip: 4), FarPoint, [Sentry]);
        Assert.Equal(TFDecider.SentryVerdict, f.Decider.Doing.Verdict);
    }

    /// <summary>
    /// The nest unseen past the shelling memory (45 s) mid-take while another branch has him (an enemy in sight; the walk clock does
    /// not end the take first, as it did when he stood alone): seen again in range, it runs him out.
    /// </summary>
    [Fact]
    public void TheSentryForgottenEndsTheCornersLeaveToStayInRange()
    {
        (TFField f, _, AiVector peek) = CornerField();
        ActorFacts scout = ScoutBy(peek);
        for (int k = 0; k < ShellDecides(TFDecider.SoldierShellMemorySeconds + 1f); k++)
            f.StepSeeing(TFField.Self(peek, clip: 4), NestPoint, [], null, scout);
        Assert.Equal(0L, Counter(f, "soldier.shell_give_ups"));
        f.StepSeeing(TFField.Self(peek, clip: 4), NestPoint, [Sentry]);
        Assert.Equal(TFDecider.SentryVerdict, f.Decider.Doing.Verdict);
    }

    /// <summary>An enemy Scout in sight 300 u west of <paramref name="at"/>.</summary>
    private static ActorFacts ScoutBy(AiVector at)
        => new(Enemy, at + new AiVector(-300f, 0f, 0f), AiVector.Zero, TFField.Launcher, ActorActivity.None, 1f, TFField.Blue, (int)TFClass.Scout);

    /// <summary>Another branch takes him mid-peek (an enemy in sight): the gun in view inside its range runs him out.</summary>
    [Fact]
    public void AnotherBranchEndsTheCornersLeaveToStayInRange()
    {
        (TFField f, _, AiVector peek) = CornerField();
        var scout = new ActorFacts(Enemy, peek + new AiVector(-300f, 0f, 0f), AiVector.Zero, TFField.Launcher, ActorActivity.None, 1f, TFField.Blue, (int)TFClass.Scout);
        for (int k = 0; k < 3; k++)
            f.StepSeeing(TFField.Self(peek, clip: 4), NestPoint, [Sentry], null, scout);
        Assert.NotEqual(TFDecider.ClassBranch, f.Branch);
        Assert.Equal(TFDecider.SentryVerdict, f.Decider.Doing.Verdict);
    }

    /// <summary>On the walk to the corner a gun that sees him inside its range runs him out (the walk keeps out of its fire).</summary>
    [Fact]
    public void OnTheWalkAGunThatSeesHimRunsHimOut()
    {
        (TFField f, _) = NestField();
        AiVector leg = f.Decider.Doing.Goal;
        f.Step(TFField.Self(leg, clip: 0), NestPoint);
        AiVector inRange = new(2700f, 256f, 0f);
        f.StepSeeing(TFField.Self(inRange, clip: 0), NestPoint, [Sentry]);
        f.StepSeeing(TFField.Self(inRange, clip: 0), NestPoint, [Sentry]);
        Assert.Equal(TFDecider.SentryVerdict, f.Decider.Doing.Verdict);
    }

    /// <summary>
    /// The walk keeps to the search's way a leg at a time from where he stands: no goal more than a leg (128 u) and a cell on from him;
    /// and he never stops at the range's edge on the way (the corner is in the range).
    /// </summary>
    [Fact]
    public void TheWalkToTheCornerGoesALegAtATimeWithoutStoppingAtTheEdge()
    {
        (TFField f, _) = NestField();
        var verdicts = new List<string>();
        AiVector at = ShellFrom;
        for (int k = 0; k < 100 && f.Decider.Doing.Verdict == "to a sentry's corner"; k++)
        {
            AiVector goal = f.Decider.Doing.Goal;
            Assert.True(goal.DistanceTo(at) <= TFDecider.CornerRouteLead + (2f * TFField.CellSize), $"leg {k}: {at} to {goal}");
            at = goal;
            f.Step(TFField.Self(at, clip: 0), NestPoint);
            verdicts.Add(f.Decider.Doing.Verdict);
        }

        Assert.DoesNotContain(TFDecider.SentryEdgeVerdict, verdicts);
        Assert.Equal("at a sentry's corner", verdicts[^1]);
    }

    /// <summary>Back from a peek with the gun still in view, he does not fire: inside the range he fires only in a peek.</summary>
    [Fact]
    public void BackFromAPeekHeDoesNotFire()
    {
        (TFField f, _, AiVector peek) = CornerField();
        f.StepSeeing(TFField.Self(peek, clip: 3), NestPoint, [Sentry]);
        IntentCommand back = f.StepSeeing(TFField.Self(peek, clip: 2), NestPoint, [Sentry]);
        Assert.Equal("to a sentry's corner", f.Decider.Doing.Verdict);
        Assert.NotEqual(ActionKind.Fire, back.Action.Kind);
    }

    /// <summary>The peek's rockets are counted as they leave (the clip falling), not by the decides that fire: two here.</summary>
    [Fact]
    public void ThePeeksRocketsAreCounted()
    {
        (TFField f, _, AiVector peek) = CornerField();
        f.StepSeeing(TFField.Self(peek, clip: 4), NestPoint, [Sentry]);
        f.StepSeeing(TFField.Self(peek, clip: 4), NestPoint, [Sentry]);
        f.StepSeeing(TFField.Self(peek, clip: 3), NestPoint, [Sentry]);
        f.StepSeeing(TFField.Self(peek, clip: 2), NestPoint, [Sentry]);
        Assert.Equal(2L, Counter(f, "soldier.corner_peek_rockets"));
    }

    /// <summary>A stock launcher takes no corner (the Direct Hit's play, the kit the A/B measured): the nest is given up.</summary>
    [Fact]
    public void AStockLauncherTakesNoCorner()
    {
        // On the flag map, where a stock launcher's shelling (0.45) is taken up: the nest is given up, no corner taken.
        var f = SightField(StockKit(), NestSight);
        FirstSpot(f);
        Assert.Equal((0L, 1L), (Counter(f, "soldier.corner_stands"), Counter(f, "soldier.shell_no_spot")));
    }

    /// <summary>
    /// A way out of the take mid-peek (the objective moves on for a decide) lets the corner go: back on the nest's point he works the
    /// corner out again from where he stands, rather than carry on a peek begun before; a resume is not counted a stand.
    /// </summary>
    [Fact]
    public void AWayOutLetsTheCornerGo()
    {
        (TFField f, _, AiVector peek) = CornerField();
        f.Step(TFField.Self(peek, clip: 4), FarPoint);
        for (int k = 0; k < ShellDecides(3f) && f.Branch != TFDecider.ClassBranch; k++)
            f.Step(TFField.Self(ShellFrom, clip: 4), NestPoint);
        Assert.Equal((1L, "to a sentry's corner"), (Counter(f, "soldier.corner_stands"), f.Decider.Doing.Verdict));
    }

    /// <summary>
    /// On a map's 16 u cells the peek is reached once he stands in the gun's fire, not within 32 u of the peek's middle: still on the
    /// corner cell he walks on and nothing is counted; on the peek cell it is.
    /// </summary>
    [Fact]
    public void OnFineCellsThePeekIsReachedInTheFire()
    {
        TFField f = NestFieldOn(FineGrid());
        AiVector corner = WalkToCorner(f, NestPoint);
        IntentCommand still = f.Step(TFField.Self(corner, clip: 4), NestPoint);
        Assert.Equal(("peeking at a sentry", MoveKind.Follow, 0L), (f.Decider.Doing.Verdict, still.Move.Kind, Counter(f, "soldier.corner_peeks_reached")));
        AiVector at = corner;
        for (int k = 0; k < 3; k++)
        {
            at = Followed(at, f.Decider.Doing.Goal);
            f.Step(TFField.Self(at, clip: 4), NestPoint);
        }

        Assert.Equal(1L, Counter(f, "soldier.corner_peeks_reached"));
    }

    /// <summary>Where the follower leaves him walking at <paramref name="goal"/> from <paramref name="at"/>: it stops just inside its arrive radius short of a goal (NavFollower.cs:487), and does not move for one already that near.</summary>
    private static AiVector Followed(AiVector at, AiVector goal)
    {
        float stop = SourceSharp.Ai.Server.Nav.NavFollower.ArriveRadius - 0.1f, d = goal.DistanceTo(at);
        return d <= stop ? at : goal - ((goal - at) * (stop / d));
    }

    /// <summary>
    /// On fine cells the way back from a peek leaves the fire: the peek walked into the gun's sight by the follower, its rockets out,
    /// the follower's walk back brings him to the corner.
    /// </summary>
    [Fact]
    public void OnFineCellsTheWayBackLeavesTheFire()
    {
        TFField f = NestFieldOn(FineGrid());
        AiVector corner = WalkToCorner(f, NestPoint);
        f.Step(TFField.Self(corner, clip: 4), NestPoint);
        AiVector at = corner;
        for (int k = 0; k < 2; k++)
        {
            at = Followed(at, f.Decider.Doing.Goal);
            f.StepSeeing(TFField.Self(at, clip: 4), NestPoint, [Sentry]);
        }

        f.StepSeeing(TFField.Self(at, clip: 2), NestPoint, [Sentry]);
        Assert.Equal("to a sentry's corner", f.Decider.Doing.Verdict);
        for (int k = 0; k < 3; k++)
        {
            at = Followed(at, f.Decider.Doing.Goal);
            f.Step(TFField.Self(at, clip: 2), NestPoint);
        }

        Assert.Equal("at a sentry's corner", f.Decider.Doing.Verdict);
    }

    /// <summary>The corner is not in the enemy's respawn room: with the first corner's place in one, the corner is elsewhere.</summary>
    [Fact]
    public void TheCornerIsNotInTheEnemysSpawnRoom()
    {
        AiVector first = CornerField().Corner;
        TeamZone room = new(TFField.Blue, ZoneKind.RespawnRoom, first - new AiVector(40f, 40f, 16f), first + new AiVector(40f, 40f, 200f));
        var f = SightField(Kit(DirectHit, Shotgun, Shovel), NestSight, mates: [3], zones: [room]);
        f.Decider.HoldStance(TFStance.Points);
        f.StepSeeing(TFField.Self(ShellFrom, clip: 4), NestPoint, [Sentry]);
        f.Step(TFField.Self(ShellFrom, clip: 4), NestPoint);
        AiVector corner = WalkToCorner(f, NestPoint);
        Assert.True(room.Contains(first), $"the control: the open field's corner is in the room ({first})");
        Assert.False(room.Contains(corner), $"{corner}");
    }

    /// <summary>A corner given up blind is not taken again: the nest taken again after its 45 s gets a corner more than 128 u from it.</summary>
    [Fact]
    public void ABlindCornerIsNotTakenAgain()
    {
        (TFField f, AiVector corner, AiVector peek) = CornerField();
        for (int n = 0; n < 2; n++)
        {
            for (int k = 0; k < ShellDecides(TFDecider.CornerPeekSeconds + 0.2f); k++)
                f.Step(TFField.Self(peek, clip: 4), NestPoint);
            for (int k = 0; k < ShellDecides(TFDecider.CornerRestSeconds + 0.2f) && n == 0; k++)
                f.Step(TFField.Self(corner, clip: 4), NestPoint);
        }

        Assert.Equal(1L, Counter(f, "soldier.corner_blind_give_ups"));
        for (int k = 0; k < ShellDecides(TFDecider.SoldierShellMemorySeconds + 1f); k++)
            f.Step(TFField.Self(ShellFrom, clip: 4), NestPoint);
        f.StepSeeing(TFField.Self(ShellFrom, clip: 4), NestPoint, [Sentry]);
        f.Step(TFField.Self(ShellFrom, clip: 4), NestPoint);
        AiVector again = WalkToCorner(f, NestPoint);
        Assert.True(again.DistanceTo(corner) > TFDecider.BlindSpotReach, $"blind {corner}, again {again}");
    }

    /// <summary>A seeing peek between two blind ones: blind peeks are counted in a row, so nothing is given up.</summary>
    [Fact]
    public void ASeeingPeekResetsTheBlindPeeks()
    {
        (TFField f, AiVector corner, AiVector peek) = CornerField();
        void Peek(bool sees)
        {
            for (int k = 0; k < ShellDecides(TFDecider.CornerPeekSeconds + 0.2f); k++)
            {
                if (sees)
                    f.StepSeeing(TFField.Self(peek, clip: 4), NestPoint, [Sentry]);
                else
                    f.Step(TFField.Self(peek, clip: 4), NestPoint);
            }

            for (int k = 0; k < ShellDecides(TFDecider.CornerRestSeconds + 0.2f); k++)
                f.Step(TFField.Self(corner, clip: 4), NestPoint);
        }

        Peek(false);
        Peek(true);
        Peek(false);
        Assert.True(Counter(f, "soldier.corner_peeks") >= 3, $"the stimulus: three peeks ({Counter(f, "soldier.corner_peeks")})");
        Assert.Equal((TFDecider.ClassBranch, 0L), (f.Branch, Counter(f, "soldier.corner_blind_give_ups")));
    }

    /// <summary>The nest seen again under its id 300 u from where the take began is another gun: its corner is worked out again.</summary>
    [Fact]
    public void AGunMovedUnderItsIdGetsANewCorner()
    {
        (TFField f, _, _) = CornerField();
        ThingFacts moved = Sentry with { Origin = Sentry.Origin + new AiVector(300f, 0f, 0f) };
        var back = new AiVector(1200f, 256f, 0f);
        f.StepSeeing(TFField.Self(back, clip: 4), NestPoint, [moved]);
        f.Step(TFField.Self(back, clip: 4), NestPoint);
        Assert.Equal(2L, Counter(f, "soldier.corner_stands"));
    }

    // ------------------------------------------------------------------ the corner play's details

    /// <summary>
    /// On the flag map a Direct Hit at his corner keeps to it while he waits: the corner's leave does not make the flag's place in the
    /// gun's range weigh full.
    /// </summary>
    [Fact]
    public void ADirectHitCornerOnTheFlagMapKeepsToTheCorner()
    {
        var f = SightField(Kit(DirectHit, Shotgun, Shovel), NestSight);
        FirstSpot(f);
        AiVector corner = WalkToCorner(f, TFField.Ctf());
        var seen = new List<string>();
        for (int k = 0; k < ShellDecides(3f); k++)
        {
            f.Step(TFField.Self(corner, clip: 0), TFField.Ctf());
            seen.Add(f.Branch + "/" + f.Decider.Doing.Verdict);
        }

        Assert.All(seen, v => Assert.Equal(TFDecider.ClassBranch + "/at a sentry's corner", v));
    }

    /// <summary>A way back held in the fire is run out after its time (2 s): within it the gun in view does not, past it it does.</summary>
    [Fact]
    public void AWayBackHeldInTheFireIsRunOutAfterItsTime()
    {
        (TFField f, _, AiVector peek) = CornerField();
        f.StepSeeing(TFField.Self(peek, clip: 4), NestPoint, [Sentry]);
        f.StepSeeing(TFField.Self(peek, clip: 2), NestPoint, [Sentry]);
        var within = new List<string>();
        for (int k = 0; k < ShellDecides(1.5f); k++)
        {
            f.StepSeeing(TFField.Self(peek, clip: 2), NestPoint, [Sentry]);
            within.Add(f.Decider.Doing.Verdict);
        }

        for (int k = 0; k < ShellDecides(1f); k++)
            f.StepSeeing(TFField.Self(peek, clip: 2), NestPoint, [Sentry]);
        Assert.DoesNotContain(TFDecider.SentryVerdict, within);
        Assert.Equal(TFDecider.SentryVerdict, f.Decider.Doing.Verdict);
    }

    /// <summary>The leave lasts one decide: the first decide another branch has him the gun in view does not run him out, the second does.</summary>
    [Fact]
    public void TheLeaveLastsOneDecide()
    {
        (TFField f, _, AiVector peek) = CornerField();
        f.StepSeeing(TFField.Self(peek, clip: 4), NestPoint, [Sentry]);
        f.StepSeeing(TFField.Self(peek, clip: 4), NestPoint, [Sentry], null, ScoutBy(peek));
        string first = f.Decider.Doing.Verdict;
        f.StepSeeing(TFField.Self(peek, clip: 4), NestPoint, [Sentry], null, ScoutBy(peek));
        Assert.Equal((false, TFDecider.SentryVerdict), (first == TFDecider.SentryVerdict, f.Decider.Doing.Verdict));
    }

    /// <summary>At the corner the gun in view (the table called it out of its sight): it is given up there, not waited in for a reload.</summary>
    [Fact]
    public void ACornerTheGunSeesIsGivenUp()
    {
        (TFField f, AiVector corner, _) = CornerField(1);
        f.StepSeeing(TFField.Self(corner, clip: 1), NestPoint, [Sentry]);
        Assert.Equal((1L, 1L), (Counter(f, "soldier.corner_seen_give_ups"), Counter(f, "soldier.shell_give_ups")));
    }

    /// <summary>A peek another branch cut short is not fired from: the next decides with the gun in view hold no shot at it.</summary>
    [Fact]
    public void APeekLeftBehindDoesNotFire()
    {
        (TFField f, _, AiVector peek) = CornerField();
        f.StepSeeing(TFField.Self(peek, clip: 4), NestPoint, [Sentry]);
        f.StepSeeing(TFField.Self(peek, clip: 4), NestPoint, [Sentry], null, ScoutBy(peek));
        IntentCommand after = f.StepSeeing(TFField.Self(peek, clip: 4), NestPoint, [Sentry]);
        Assert.NotEqual(TFDecider.ClassBranch, f.Branch);
        Assert.False(after.Action.Kind == ActionKind.Fire && after.Look.Point.DistanceTo(Sentry.Origin) < 64f, $"{after.Action.Kind} at {after.Look.Point}");
    }

    /// <summary>A return to the take after a way out starts its walk clock again (stock's OnResume): 36 s away, past its 34 s, nothing is given up.</summary>
    [Fact]
    public void AResumeStartsTheWalkClockAgain()
    {
        (TFField f, _) = NestField();
        ActorFacts scout = ScoutBy(ShellFrom + new AiVector(600f, 0f, 0f));
        for (int k = 0; k < ShellDecides(36f); k++)
        {
            if (k % ShellDecides(10f) == 0)
                f.StepSeeing(TFField.Self(ShellFrom, clip: 4), NestPoint, [Sentry], null, scout);
            else
                f.StepSeeing(TFField.Self(ShellFrom, clip: 4), NestPoint, [], null, scout);
        }

        for (int k = 0; k < ShellDecides(3f) && f.Branch != TFDecider.ClassBranch; k++)
            f.Step(TFField.Self(ShellFrom, clip: 4), NestPoint);
        Assert.Equal((TFDecider.ClassBranch, "to a sentry's corner", 0L), (f.Branch, f.Decider.Doing.Verdict, Counter(f, "soldier.shell_walk_give_ups")));
    }

    /// <summary>A return to the take keeps its blind peeks: one blind, a way out, the corner worked out again, one more blind, and it is given up.</summary>
    [Fact]
    public void AResumeKeepsTheBlindPeeks()
    {
        (TFField f, AiVector corner, AiVector peek) = CornerField();
        for (int k = 0; k < ShellDecides(TFDecider.CornerPeekSeconds + 0.2f); k++)
            f.Step(TFField.Self(peek, clip: 4), NestPoint);
        f.StepSeeing(TFField.Self(corner, clip: 4), NestPoint, [], null, ScoutBy(corner));
        for (int k = 0; k < ShellDecides(3f) && f.Branch != TFDecider.ClassBranch; k++)
            f.Step(TFField.Self(corner, clip: 0), NestPoint);
        AiVector again = f.Decider.Doing.Verdict == "at a sentry's corner" ? corner : WalkToCorner(f, NestPoint);
        f.Step(TFField.Self(again, clip: 4), NestPoint);
        AiVector aim = f.Decider.Doing.Goal;
        for (int k = 0; k < ShellDecides(TFDecider.CornerPeekSeconds + 0.2f); k++)
            f.Step(TFField.Self(aim, clip: 4), NestPoint);
        Assert.Equal(1L, Counter(f, "soldier.corner_blind_give_ups"));
    }

    /// <summary>A swap to the shotgun and back mid-peek counts no rockets: only the launcher's clip falling while it is out does.</summary>
    [Fact]
    public void ASwapMidPeekCountsNoRockets()
    {
        (TFField f, _, AiVector peek) = CornerField();
        f.StepSeeing(TFField.Self(peek, clip: 4), NestPoint, [Sentry]);
        f.StepSeeing(TFField.Self(peek, clip: 6, weapon: TFField.Shotgun), NestPoint, [Sentry]);
        f.StepSeeing(TFField.Self(peek, clip: 4), NestPoint, [Sentry]);
        Assert.Equal(0L, Counter(f, "soldier.corner_peek_rockets"));
    }

    /// <summary>The walk is worked out again from where he stands every second (stock's repath): put off the way, his goal is a leg from him.</summary>
    [Fact]
    public void TheWalkIsRepathedFromWhereHeStands()
    {
        (TFField f, _) = NestField();
        var off = new AiVector(3600f, 480f, 0f);
        for (int k = 0; k < ShellDecides(1.2f); k++)
            f.Step(TFField.Self(off, clip: 0), NestPoint);
        Assert.Equal("to a sentry's corner", f.Decider.Doing.Verdict);
        Assert.True(f.Decider.Doing.Goal.DistanceTo(off) <= TFDecider.CornerRouteLead + (2f * TFField.CellSize), $"from {off} to {f.Decider.Doing.Goal}");
    }

    /// <summary>The floor with the cells <paramref name="crouchOnly"/> picks admitting a crouch alone.</summary>
    private static NavGraph FloorWith(Func<AiVector, bool> crouchOnly)
    {
        var b = new NavGraphBuilder();
        var ids = new CellId[TFField.Length, TFField.Width];
        for (int x = 0; x < TFField.Length; x++)
        {
            for (int y = 0; y < TFField.Width; y++)
            {
                var mid = new AiVector((x + 0.5f) * TFField.CellSize, (y + 0.5f) * TFField.CellSize, 0f);
                ids[x, y] = b.AddCell(new NavCell(x * TFField.CellSize, y * TFField.CellSize, (x + 1) * TFField.CellSize, (y + 1) * TFField.CellSize, 0f,
                                                  crouchOnly(mid) ? ClearanceClasses.Crouch : ClearanceClasses.Stand | ClearanceClasses.Crouch, NavCellFlags.None, 1f));
            }
        }

        for (int x = 0; x < TFField.Length; x++)
        {
            for (int y = 0; y < TFField.Width; y++)
            {
                if (x + 1 < TFField.Length)
                    b.AddBoth(ids[x, y], ids[x + 1, y], NavEdgeType.Walk);
                if (y + 1 < TFField.Width)
                    b.AddBoth(ids[x, y], ids[x, y + 1], NavEdgeType.Walk);
            }
        }

        return b.Build();
    }

    /// <summary>A crouch-only cell is no corner (the band spot's standing room): with every cell beside the fire crouch-only, none is taken.</summary>
    [Fact]
    public void ACrouchOnlyCellIsNoCorner()
    {
        NavGraph g = FloorWith(at => at.X > 2600f && !NestSight(at));
        var f = new TFField(weapons: Weapons, floor: g, sight: new GunSight(g, NestSight), mates: [3], tune: p => p with { GlanceRate = 0f, ScoreNoise = 0f })
        {
            Hud = Kit(DirectHit, Shotgun, Shovel),
        };
        f.Decider.HoldStance(TFStance.Points);
        f.StepSeeing(TFField.Self(ShellFrom, clip: 4), NestPoint, [Sentry]);
        f.Step(TFField.Self(ShellFrom, clip: 4), NestPoint);
        Assert.Equal((0L, 1L), (Counter(f, "soldier.corner_stands"), Counter(f, "soldier.corner_none")));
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
    /// The band's shelling time runs on across a leave (stock has none to restart; its abandon timer is the look at a spot): 10 s shelling,
    /// an enemy in sight for a while, 6 s more, and the sentry is given up.
    /// </summary>
    [Fact]
    public void TheShellingTimeRunsOnAcrossALeave()
    {
        var f = Field(StockKit());
        for (int k = 0; k < ShellDecides(10f); k++)
            f.StepSeeing(TFField.Self(Mid, clip: 4), TFField.Ctf(), [Sentry]);
        f.StepSeeing(TFField.Self(Mid, clip: 4), TFField.Ctf(), [Sentry], null, ScoutBy(Mid));
        Assert.NotEqual(TFDecider.ClassBranch, f.Branch);
        for (int k = 0; k < ShellDecides(6f); k++)
            f.StepSeeing(TFField.Self(Mid, clip: 4), TFField.Ctf(), [Sentry]);
        Assert.Equal(1L, Counter(f, "soldier.shell_give_ups"));
    }

    /// <summary>
    /// A return to the take starts the look at a spot again (stock's abandon timer, invalidated by OnResume, :803): 0.8 s looking blind,
    /// an enemy in sight for a while, 0.5 s more at the spot, and nothing is given up.
    /// </summary>
    [Fact]
    public void ALeaveStartsTheLookAtTheSpotAgain()
    {
        var f = SightField(Kit(DirectHit, Shotgun, Shovel), at => at.Y > 448f);
        AiVector spot = FirstSpot(f);
        for (int k = 0; k < ShellDecides(0.8f); k++)
            f.Step(TFField.Self(spot, clip: 4), TFField.Ctf());
        f.StepSeeing(TFField.Self(spot, clip: 4), TFField.Ctf(), [], null, ScoutBy(spot));
        for (int k = 0; k < ShellDecides(3f) && f.Branch != TFDecider.ClassBranch; k++)
            f.Step(TFField.Self(spot, clip: 4), TFField.Ctf());
        for (int k = 0; k < ShellDecides(0.5f); k++)
            f.Step(TFField.Self(spot, clip: 4), TFField.Ctf());
        Assert.Equal((0L, "looking for a sentry"), (Counter(f, "soldier.shell_spots_blind"), f.Decider.Doing.Verdict));
    }

    /// <summary>
    /// The floor's top row a corridor joined to the rest only at its east end (x 3,840 on), a gun at (1,700, 224) that sees the rest out to
    /// its range: from the corridor's west end the way in is round by the east, past the gun.
    /// </summary>
    internal static NavGraph Corridor()
    {
        var b = new NavGraphBuilder();
        var ids = new CellId[TFField.Length, TFField.Width];
        for (int x = 0; x < TFField.Length; x++)
        {
            for (int y = 0; y < TFField.Width; y++)
                ids[x, y] = b.AddCell(new NavCell(x * TFField.CellSize, y * TFField.CellSize, (x + 1) * TFField.CellSize, (y + 1) * TFField.CellSize, 0f,
                                                  ClearanceClasses.Stand | ClearanceClasses.Crouch, NavCellFlags.None, 1f));
        }

        for (int x = 0; x < TFField.Length; x++)
        {
            for (int y = 0; y < TFField.Width; y++)
            {
                if (x + 1 < TFField.Length)
                    b.AddBoth(ids[x, y], ids[x + 1, y], NavEdgeType.Walk);
                if (y + 1 < TFField.Width && (y + 1 < TFField.Width - 1 || x >= 60))
                    b.AddBoth(ids[x, y], ids[x, y + 1], NavEdgeType.Walk);
            }
        }

        return b.Build();
    }

    /// <summary>Eyes see each other on the same side of the corridor's wall, within the gun's range alone (no band spot sees it).</summary>
    internal sealed class RangeSight(NavGraph graph) : ICellSight, SourceSharp.Ai.Server.Nav.ILongSight
    {
        public float Range => 1024f;

        public float LongRange => 3000f;

        public bool Visible(int a, int b) => VisibleFar(a, b);

        public bool VisibleFar(int a, int b)
        {
            AiVector p = graph.Cell(a).Centre, q = graph.Cell(b).Centre;
            return (p.Y > 448f) == (q.Y > 448f) && p.DistanceTo(q) <= TFKnowledge.SentryRange;
        }

        public float Exposure(int cell) => 0f;
    }

    private static readonly ThingFacts CorridorGun = Sentry with { Origin = new AiVector(1700f, 224f, 0f) };

    private static readonly ObjectiveKnowledge CorridorPoint
        = new([new Objective(22, ObjectiveKind.Capture, TFField.Blue, 1 << TFField.Red, ObjectiveState.Open, new AiVector(1700f, 288f, 0f))]);

    /// <summary>A Direct Hit Soldier on the corridor's field who saw the gun from <paramref name="start"/>: his corner.</summary>
    private static (TFField Field, AiVector Corner) CorridorCorner(AiVector start)
    {
        NavGraph g = Corridor();
        var f = new TFField(weapons: Weapons, floor: g, sight: new RangeSight(g), mates: [3], tune: p => p with { GlanceRate = 0f, ScoreNoise = 0f })
        {
            Hud = Kit(DirectHit, Shotgun, Shovel),
        };
        f.Decider.HoldStance(TFStance.Points);
        f.StepSeeing(TFField.Self(start, clip: 4), CorridorPoint, [CorridorGun]);
        f.Step(TFField.Self(start, clip: 4), CorridorPoint);
        Assert.Equal("to a sentry's corner", f.Decider.Doing.Verdict);
        return (f, WalkToCorner(f, CorridorPoint));
    }

    /// <summary>
    /// From where the way in enters on the far side (the corridor's west end, round by the east), the corner is on the side he comes in
    /// by: the search runs from his own cell, as stock's (:497), never through the fire.
    /// </summary>
    [Fact]
    public void AWayInFromTheFarSideTakesACornerOnThatSide()
    {
        (_, AiVector corner) = CorridorCorner(new AiVector(300f, 480f, 0f));
        Assert.True(corner.X > CorridorGun.Origin.X, $"{corner}");
    }

    /// <summary>
    /// A decide away keeps the corner only while a way to it stands: his corner east of the gun taken from the corridor, back from a leave
    /// on the west floor (no way east but through the fire) he takes a corner on the west side.
    /// </summary>
    [Fact]
    public void AReturnWithNoWayToTheCornerTakesAnother()
    {
        (TFField f, AiVector first) = CorridorCorner(new AiVector(300f, 480f, 0f));
        var west = new AiVector(300f, 224f, 0f);
        f.StepSeeing(TFField.Self(west, clip: 0), CorridorPoint, [], null, ScoutBy(west + new AiVector(100f, 0f, 0f)));
        for (int k = 0; k < ShellDecides(3f) && f.Branch != TFDecider.ClassBranch; k++)
            f.Step(TFField.Self(west, clip: 0), CorridorPoint);
        AiVector again = WalkToCorner(f, CorridorPoint);
        Assert.True(first.X > CorridorGun.Origin.X && again.X < CorridorGun.Origin.X, $"first {first}, again {again}");
    }

    /// <summary>
    /// In the range off the gun's sight (the corridor right over it), where the only way to the fire's edge leaves the range: a corner is
    /// found, the search having no reach.
    /// </summary>
    [Fact]
    public void FromAPocketInTheRangeACornerIsFound()
    {
        (TFField f, _) = CorridorCorner(new AiVector(1700f, 480f, 0f));
        Assert.Equal((1L, 0L), (Counter(f, "soldier.corner_stands"), Counter(f, "soldier.corner_none")));
    }

    /// <summary>
    /// After the way back's time, held in the fire on fine cells, the walk's goal brings the follower out of it: it is aimed past the
    /// corner, so its stop is not in the peek cell.
    /// </summary>
    [Fact]
    public void AfterTheWayBacksTimeTheWalkLeavesThePeekCell()
    {
        TFField f = NestFieldOn(FineGrid());
        AiVector corner = WalkToCorner(f, NestPoint);
        f.Step(TFField.Self(corner, clip: 4), NestPoint);
        AiVector at = corner;
        for (int k = 0; k < 2; k++)
        {
            at = Followed(at, f.Decider.Doing.Goal);
            f.StepSeeing(TFField.Self(at, clip: 4), NestPoint, [Sentry]);
        }

        for (int k = 0; k < ShellDecides(TFDecider.CornerReturnSeconds + 0.3f); k++)
            f.Step(TFField.Self(at, clip: 2), NestPoint);
        Assert.True(NestSight(at), $"the stimulus: held in the fire ({at})");
        Assert.False(NestSight(Followed(at, f.Decider.Doing.Goal)), $"from {at} to {f.Decider.Doing.Goal}");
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
