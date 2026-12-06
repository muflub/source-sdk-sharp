using SourceSharp.Ai.TF2.Trees;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The Engineer's nest order (<see cref="TFEngineerNest.Next"/>): stock's <c>CTFBotEngineerBuilding::Update</c> and its
/// maintenance list (tf_bot_engineer_building.cpp:154-171), rung by rung, on what his panel shows.
/// </summary>
public sealed class TFEngineerNestTests
{
    private static readonly AiVector Here = new(100f, 100f, 0f);

    private static TFOwnBuilding Building(int kind, int health = 150, int max = 150, int level = 1, bool sapped = false, bool building = false, bool mini = false)
        => new(kind, TFEngineerPanel.Present | (building ? TFEngineerPanel.Building : TFEngineerPanel.Built) | (sapped ? TFEngineerPanel.Sapped : 0)
                     | (mini ? TFEngineerPanel.Mini : 0), level, health, max, 0, 100, 0, Here);

    private static readonly TFOwnBuilding None = default;

    private static TFOwnBuilding Sentry(int health = 150, int max = 150, int level = 1, bool sapped = false, bool building = false, bool mini = false)
        => Building(TFEngineerPanel.Sentry, health, max, level, sapped, building, mini);

    private static TFOwnBuilding Dispenser(int health = 150, int max = 150, int level = 1, bool sapped = false, bool building = false)
        => Building(TFEngineerPanel.Dispenser, health, max, level, sapped, building);

    [Fact]
    public void WithNoSentryAndItsMetalHeBuildsTheSentry()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Build, TFEngineerPanel.Sentry), TFEngineerNest.Next(None, None, 200, true));

    [Fact]
    public void WithNoSentryAndTooLittleMetalHeFetchesMetal()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Metal, TFEngineerPanel.Sentry), TFEngineerNest.Next(None, None, 129, true));

    [Fact]
    public void ASappedSentryComesFirst()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Work, TFEngineerPanel.Sentry),
                        TFEngineerNest.Next(Sentry(sapped: true), Dispenser(sapped: true), 200, true));

    [Fact]
    public void ASappedDispenserComesBeforeAHurtSentry()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Work, TFEngineerPanel.Dispenser),
                        TFEngineerNest.Next(Sentry(health: 50), Dispenser(sapped: true), 200, true));

    [Fact]
    public void AHurtSentryComesBeforeADispenserUnderConstruction()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Work, TFEngineerPanel.Sentry),
                        TFEngineerNest.Next(Sentry(health: 50), Dispenser(building: true), 200, true));

    [Fact]
    public void ASentryUnderConstructionIsHitToSpeedItUp()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Work, TFEngineerPanel.Sentry),
                        TFEngineerNest.Next(Sentry(health: 40, building: true), None, 70, true));

    [Fact]
    public void ADispenserUnderConstructionComesBeforeTheUpgrade()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Work, TFEngineerPanel.Dispenser),
                        TFEngineerNest.Next(Sentry(), Dispenser(health: 40, building: true), 200, true));

    [Fact]
    public void WithTheSentryUpAndTheDispensersMetalHeBuildsTheDispenserWhenHeMay()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Build, TFEngineerPanel.Dispenser), TFEngineerNest.Next(Sentry(), None, 100, true));

    /// <summary>
    /// Ours (stock upgrades to level 3 first when a metal source is near, tf_bot_engineer_building.cpp:380-393): the order the
    /// nest's divergence records (docs/divergences.md).
    /// </summary>
    [Fact]
    public void TheDispenserComesBeforeTheUpgradeOnceHeCanPayForIt()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Build, TFEngineerPanel.Dispenser), TFEngineerNest.Next(Sentry(level: 2, health: 180, max: 180), None, 150, true));

    [Fact]
    public void AtLevelThreeTheDispenserComesNext()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Build, TFEngineerPanel.Dispenser),
                        TFEngineerNest.Next(Sentry(level: 3, health: 216, max: 216), None, 100, true));

    [Fact]
    public void UnderAttackOrInsideTheRetryHeUpgradesTheSentryInstead()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Work, TFEngineerPanel.Sentry), TFEngineerNest.Next(Sentry(), None, 100, false));

    /// <summary>Round 1's fix kept: a new gun's leftover metal goes into it before he walks for the dispenser's.</summary>
    [Fact]
    public void ShortOfTheDispensersMetalHeSpendsWhatHeCarriesOnTheGun()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Work, TFEngineerPanel.Sentry), TFEngineerNest.Next(Sentry(), None, 70, true));

    [Fact]
    public void WithNoMetalAndNoDispenserHeFetchesTheDispensersMetal()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Metal, TFEngineerPanel.Dispenser), TFEngineerNest.Next(Sentry(), None, 0, true));

    [Fact]
    public void TheSentryGoesToLevelThreeBeforeTheDispenserIsRepaired()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Work, TFEngineerPanel.Sentry),
                        TFEngineerNest.Next(Sentry(level: 2, health: 180, max: 180), Dispenser(health: 90), 50, true));

    [Fact]
    public void AtLevelThreeAHurtDispenserIsRepaired()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Work, TFEngineerPanel.Dispenser),
                        TFEngineerNest.Next(Sentry(level: 3, health: 216, max: 216), Dispenser(health: 90), 50, true));

    [Fact]
    public void TheDispenserIsUpgradedToTheSentrysLevel()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Work, TFEngineerPanel.Dispenser),
                        TFEngineerNest.Next(Sentry(level: 3, health: 216, max: 216), Dispenser(level: 1), 50, true));

    [Fact]
    public void AnUpgradeWithNoMetalAndNoDispenserIsATripForMetal()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Metal, TFEngineerPanel.Sentry), TFEngineerNest.Next(Sentry(), None, 0, false));

    /// <summary>A level 3 dispenser is a metal source he stays by (stock's CAmmoFilter takes a friendly dispenser at its top level).</summary>
    [Fact]
    public void AnUpgradeWithNoMetalByHisTopLevelDispenserIsWorkHeStaysFor()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Work, TFEngineerPanel.Sentry),
                        TFEngineerNest.Next(Sentry(), Dispenser(level: 3, max: 216, health: 216), 0, true));

    /// <summary>
    /// Below its top level his dispenser is no metal source to stock's Engineer: with no metal he goes for ammo boxes
    /// (tf_bot_get_ammo.cpp:84-96). Live on cp_granary, fed by a level 1 dispenser, he swung at it with none for a third of a game.
    /// </summary>
    [Fact]
    public void AnUpgradeWithNoMetalByALowerDispenserIsATripForMetal()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Metal, TFEngineerPanel.Sentry), TFEngineerNest.Next(Sentry(), Dispenser(), 0, true));

    /// <summary>The dispenser's own upgrade with no metal, by it at level 1: a trip for metal, not swings that spend none.</summary>
    [Fact]
    public void TheDispensersUpgradeWithNoMetalIsATripForMetal()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Metal, TFEngineerPanel.Dispenser),
                        TFEngineerNest.Next(Sentry(level: 3, health: 216, max: 216), Dispenser(level: 1), 0, true));

    /// <summary>
    /// Everything done and no metal: stock's monitor sends him for ammo whenever the wrench in hand has none (CTFBot::IsAmmoLow; the
    /// Gunslinger's arm is a wrench too, tf_weapon_wrench.h:37,66). The Gunslinger's whole mini with no dispenser.
    /// </summary>
    [Fact]
    public void AGunslingersStandingMiniWithNoMetalSendsHimForIt()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Metal, TFEngineerPanel.Sentry),
                        TFEngineerNest.Next(Sentry(max: 100, health: 100, mini: true), None, 0, true, upgrades: false, sentryCost: TFEngineerNest.MiniSentryCost));

    /// <summary>The Nest's twin: his level 3 gun whole, no dispenser while stock's retry runs, no metal: a trip for it.</summary>
    [Fact]
    public void ANestsWholeTopGunWithNoDispenserAndNoMetalSendsHimForIt()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Metal, TFEngineerPanel.Sentry),
                        TFEngineerNest.Next(Sentry(level: 3, health: 216, max: 216), None, 0, false));

    /// <summary>The twin: everything done by a top-level dispenser, no metal: he keeps his wrench on the gun, fed where he stands.</summary>
    [Fact]
    public void WithEverythingDoneByATopLevelDispenserHeStays()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Work, TFEngineerPanel.Sentry),
                        TFEngineerNest.Next(Sentry(level: 3, health: 216, max: 216), Dispenser(level: 3, max: 216, health: 216), 0, true));

    [Fact]
    public void WithEverythingDoneHeKeepsHisWrenchOnTheSentry()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Work, TFEngineerPanel.Sentry),
                        TFEngineerNest.Next(Sentry(level: 3, health: 216, max: 216), Dispenser(level: 3, max: 216, health: 216), 200, true));

    /// <summary>Stock's first job (CTFBotEngineerBuild::InitialContainedAction): the entrance on his way out of spawn, before the sentry.</summary>
    [Fact]
    public void OnHisLegOutOfSpawnTheEntranceComesFirst()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Build, TFEngineerPanel.Entrance),
                        TFEngineerNest.Next(None, None, 200, true, teleporters: new TFTeleporterWant(Entrance: true, Exit: false)));

    [Fact]
    public void TheNestsExitComesAfterTheDispenserBeforeTheUpgrade()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Build, TFEngineerPanel.Exit),
                        TFEngineerNest.Next(Sentry(), Dispenser(), 200, true, teleporters: new TFTeleporterWant(Entrance: false, Exit: true)));

    /// <summary>
    /// Stock's exit build goes for metal when short of it (tf_bot_engineer_build_teleport_exit.cpp:67-75): with his gun at level 3
    /// and the exit due, 20 metal is a trip for metal, not swings at the level 1 dispenser that spend it.
    /// </summary>
    [Fact]
    public void ShortOfTheExitsMetalWithHisGunAtTheTopHeFetchesIt()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Metal, TFEngineerPanel.Exit),
                        TFEngineerNest.Next(Sentry(level: 3, health: 216, max: 216), Dispenser(level: 1), 20, true,
                                            teleporters: new TFTeleporterWant(Entrance: false, Exit: true)));

    /// <summary>The second review's A2: by a level 3 dispenser, short of the exit's metal, he works by it (stock's GetAmmo takes it, where he stands).</summary>
    [Fact]
    public void ShortOfTheExitsMetalByATopLevelDispenserHeWorksByIt()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Work, TFEngineerPanel.Sentry),
                        TFEngineerNest.Next(Sentry(level: 3, health: 216, max: 216), Dispenser(level: 3, max: 216, health: 216), 20, true,
                                            teleporters: new TFTeleporterWant(Entrance: false, Exit: true)));

    /// <summary>The twin: below the gun's top level the 20 metal goes into its upgrade first.</summary>
    [Fact]
    public void ShortOfTheExitsMetalBelowTheTopTheUpgradeComesFirst()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Work, TFEngineerPanel.Sentry),
                        TFEngineerNest.Next(Sentry(level: 2, health: 180, max: 180), Dispenser(level: 1), 20, true,
                                            teleporters: new TFTeleporterWant(Entrance: false, Exit: true)));

    [Fact]
    public void WithNoDispenserYetTheDispenserComesBeforeTheExit()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Build, TFEngineerPanel.Dispenser),
                        TFEngineerNest.Next(Sentry(), None, 200, true, teleporters: new TFTeleporterWant(Entrance: false, Exit: true)));

    [Fact]
    public void AnAttackersExitComesBeforeHisGun()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Build, TFEngineerPanel.Exit),
                        TFEngineerNest.Next(None, None, 200, true, teleporters: new TFTeleporterWant(Entrance: false, Exit: true, ExitFirst: true)));

    [Fact]
    public void AHurtGunComesBeforeTheExit()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Work, TFEngineerPanel.Sentry),
                        TFEngineerNest.Next(Sentry(health: 60), Dispenser(), 200, true, teleporters: new TFTeleporterWant(Entrance: false, Exit: true)));

    [Fact]
    public void AMiniSentryIsNeverUpgraded()
        => Assert.Equal(new TFEngineerStep(TFEngineerJob.Work, TFEngineerPanel.Sentry),
                        TFEngineerNest.Next(Sentry(max: 100, health: 100, mini: true), None, 200, true, upgrades: false));
}
