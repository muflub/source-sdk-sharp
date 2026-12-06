using SourceSharp.Ai.Server;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using TF2.Server.Econ;
using TF2.Server.Projectiles;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The Soldier's rockets at a sentry's Engineer (the user, 2026-11-26: "also soliders should try and splash damage the
/// engineer when fighting a sentry and not just shoot the sentry directly"; and "direct hit should focus on sentry as it
/// fires fast enough to negate repairs"): the floor point between the Engineer and his sentry, the sentry itself with no
/// Engineer known, none through a wall, the Direct Hit at the sentry.
/// </summary>
public sealed class TFSoldierSplashTests
{
    private static readonly ActorId Engineer = new(5, 0x4000_0001);
    private static readonly AiVector Mid = new(2048f, 256f, 0f), SentryAt = new(3500f, 256f, 0f), EngineerAt = new(3300f, 256f, 0f);
    private const float Radius = TFProjectileDefs.RocketRadius;

    private static readonly ThingFacts Sentry = new(77, ThingKind.Building, (int)TFThingType.Sentry, SentryAt, AiVector.Zero, TFField.Blue, OwnerSlot: 5,
                                                    Level: 1, Health: -1);

    private static ActorFacts Engie(AiVector at, bool firing = false)
        => new(Engineer, at, AiVector.Zero, TFField.Shotgun, firing ? ActorActivity.Firing : ActorActivity.None, 1f, TFField.Blue, Class: (int)TFClass.Engineer,
               NameSlot: 5);

    private static TFKitItem Item(TFLoadoutSlot slot, int defindex, string itemClass, int kind, params TFOwnKitAttribute[] attributes)
        => new(slot, defindex, itemClass, kind, [.. attributes]);

    private static readonly TFKitItem Launcher = Item(TFLoadoutSlot.Primary, 18, "tf_weapon_rocketlauncher", TFField.Launcher),
                                      Shotgun = Item(TFLoadoutSlot.Secondary, 10, "tf_weapon_shotgun", TFField.Shotgun),
                                      Shovel = Item(TFLoadoutSlot.Melee, 6, "tf_weapon_shovel", TFField.Shovel),
                                      DirectHit = Item(TFLoadoutSlot.Primary, 127, "tf_weapon_rocketlauncher_directhit", TFField.Launcher,
                                                       new TFOwnKitAttribute(TFDecider.ExplosionRadiusScale, 0.3f), new TFOwnKitAttribute("mult_dmg", 1.25f));

    private sealed class Sees(bool all) : SourceSharp.Ai.ICellSight
    {
        public float Range => 8000f;

        public bool Visible(int a, int b) => all;

        public float Exposure(int cell) => 0f;
    }

    private static TFField Field(TFKitItem launcher, bool splash = true, bool? sees = null)
        => new(feel: TFFeelSwitches.All with { Splash = splash }, sight: sees is { } s ? new Sees(s) : null, tune: p => p with { GlanceRate = 0f })
        {
            Hud = new TFHud([launcher, Shotgun, Shovel], [], []),
        };

    // ------------------------------------------------------------------ the point

    /// <summary>An Engineer 200 u from his sentry: the point chosen is off his feet toward it, and its blast reaches both (his feet alone reach only him), leaving him most of the rocket.</summary>
    [Fact]
    public void ThePointBetweenReachesBoth()
    {
        AiVector p = TFDecider.SplashPoint(EngineerAt, SentryAt, null, Radius, out float onEngineer, out float onSentry);
        Assert.True(onEngineer >= TFDecider.SplashEngineerKeep && onSentry > 0f, $"{onEngineer} {onSentry}");
        Assert.True(p.DistanceTo(EngineerAt) > 8f, $"{p}");
        Assert.Equal(0f, TFDecider.BuildingShare(EngineerAt, SentryAt, Radius));
    }

    /// <summary>
    /// An Engineer 250 u from his sentry: the only points reaching the gun would take over 15 % of the rocket off him, so the
    /// rocket goes at his feet (the review's C3: no Engineer traded for an edge hit on the gun).
    /// </summary>
    [Fact]
    public void TheEngineerIsNotTradedForAnEdgeHitOnTheGun()
    {
        AiVector engineer = SentryAt - new AiVector(250f, 0f, 0f);
        AiVector p = TFDecider.SplashPoint(engineer, SentryAt, null, Radius, out float onEngineer, out float onSentry);
        Assert.Equal((1f, 0f), (onEngineer, onSentry));
        Assert.True(p.DistanceTo(engineer) < 1f, $"{p}");
    }

    /// <summary>The blast falls to half at its radius and is nothing past it (stock's half falloff).</summary>
    [Fact]
    public void TheShareFallsToHalfAtTheRadius()
    {
        Assert.Equal(1f, TFDecider.SplashShare(EngineerAt, EngineerAt, Radius), 3);
        Assert.InRange(TFDecider.SplashShare(EngineerAt + new AiVector(Radius - 0.5f, 0f, 0f), EngineerAt, Radius), 0.49f, 0.52f);
        Assert.Equal(0f, TFDecider.SplashShare(EngineerAt + new AiVector(Radius + 1f, 0f, 0f), EngineerAt, Radius));
    }

    // ------------------------------------------------------------------ the play

    private static IntentCommand FirstFire(TFField f, Func<IntentCommand> step)
    {
        IntentCommand i = default;
        for (int n = 0; n < 6 && i.Action.Kind != ActionKind.Fire; n++)
            i = step();
        return i;
    }

    /// <summary>The sentry's Engineer in sight: the rocket goes at a point whose blast reaches him and his sentry both.</summary>
    [Fact]
    public void AKnownEngineerIsSplashedWithHisSentry()
    {
        var f = Field(Launcher);
        IntentCommand i = FirstFire(f, () => f.StepSeeing(TFField.Self(Mid, clip: 4), TFField.Ctf(), [Sentry], null, Engie(EngineerAt)));
        Assert.Equal(ActionKind.Fire, i.Action.Kind);
        Assert.True(TFDecider.SplashShare(i.Look.Point, EngineerAt, Radius) > 0f && TFDecider.BuildingShare(i.Look.Point, SentryAt, Radius) > 0f, $"{i.Look.Point}");
    }

    /// <summary>The switch off (the live control): the Engineer is shot at his feet, and the blast does not reach the sentry.</summary>
    [Fact]
    public void WithTheSwitchOffTheEngineerIsShotAlone()
    {
        var f = Field(Launcher, splash: false);
        IntentCommand i = FirstFire(f, () => f.StepSeeing(TFField.Self(Mid, clip: 4), TFField.Ctf(), [Sentry], null, Engie(EngineerAt)));
        Assert.Equal(ActionKind.Fire, i.Action.Kind);
        Assert.Equal(0f, TFDecider.BuildingShare(i.Look.Point, SentryAt, Radius));
    }

    /// <summary>A sentry in view with no Engineer known: shot at its body, as before.</summary>
    [Fact]
    public void WithNoEngineerKnownTheSentryIsShot()
    {
        var f = Field(Launcher);
        IntentCommand i = FirstFire(f, () => f.StepSeeing(TFField.Self(Mid, clip: 4), TFField.Ctf(), [Sentry]));
        Assert.Equal(ActionKind.Fire, i.Action.Kind);
        Assert.True(i.Look.Point.DistanceTo(SentryAt) < 64f, $"{i.Look.Point}");
    }

    /// <summary>The sentry in view after its Engineer went out of sight, with the map's sight saying whether his spot is seen: the shot at the sentry.</summary>
    private static IntentCommand AfterHeLeftSight(bool spotSeen)
    {
        var f = Field(Launcher, sees: spotSeen);
        f.StepSeeing(TFField.Self(Mid, clip: 4), TFField.Ctf(), [Sentry], null, Engie(EngineerAt));
        return FirstFire(f, () => f.StepSeeing(TFField.Self(Mid, clip: 4), TFField.Ctf(), [Sentry]));
    }

    /// <summary>An Engineer seen a moment ago on a spot the bot's place sees: still splashed, at his last spot.</summary>
    [Fact]
    public void AnEngineerJustSeenOnASeenSpotIsSplashed()
    {
        IntentCommand i = AfterHeLeftSight(spotSeen: true);
        Assert.True(TFDecider.SplashShare(i.Look.Point, EngineerAt, Radius) > 0f && i.Look.Point.DistanceTo(SentryAt) > 32f, $"{i.Look.Point}");
    }

    /// <summary>The same Engineer behind a wall (the map's sight says his spot is not seen): no splash through it, the sentry is shot.</summary>
    [Fact]
    public void NoEngineerIsSplashedThroughAWall()
    {
        IntentCommand i = AfterHeLeftSight(spotSeen: false);
        Assert.Equal(ActionKind.Fire, i.Action.Kind);
        Assert.True(i.Look.Point.DistanceTo(SentryAt) < 64f, $"{i.Look.Point}");
    }

    /// <summary>The Direct Hit aims at the sentry, his known Engineer swinging beside it notwithstanding (the user's ruling).</summary>
    [Fact]
    public void ADirectHitShootsTheSentryWithARepairingEngineerBesideIt()
    {
        var f = Field(DirectHit);
        AiVector beside = SentryAt + new AiVector(-50f, 0f, 0f);
        IntentCommand i = FirstFire(f, () => f.StepSeeing(TFField.Self(Mid, clip: 4), TFField.Ctf(), [Sentry], null, Engie(beside, firing: true)));
        Assert.Equal(ActionKind.Fire, i.Action.Kind);
        Assert.True(i.Look.Point.DistanceTo(SentryAt + new AiVector(0f, 0f, TFDecider.SentryBody)) < 1f, $"{i.Look.Point}");
    }

    /// <summary>The Direct Hit's trigger waits for the view: turned away from the gun (yaw 90), no rocket; on it, the rocket (the review's C7).</summary>
    [Fact]
    public void ADirectHitsSentryShotWaitsForTheView()
    {
        IntentCommand First(float yaw)
        {
            var f = Field(DirectHit);
            SelfState self = TFField.Self(Mid, clip: 4) with { Eye = new AiAngles(0f, yaw, 0f) };
            IntentCommand i = default;
            for (int n = 0; n < 6 && i.Action.Kind != ActionKind.Fire; n++)
                i = f.StepSeeing(self, TFField.Ctf(), [Sentry], null, Engie(SentryAt + new AiVector(-50f, 0f, 0f)));
            return i;
        }

        Assert.NotEqual(ActionKind.Fire, First(90f).Action.Kind);
        Assert.Equal(ActionKind.Fire, First(0f).Action.Kind);
    }

    /// <summary>
    /// The sentries the bot saw go after its rockets: shelled in view, then gone from its place while the bot looks there, one; still
    /// there, none; gone while it looks away, none (the coordinator's measure: "by the bot's own sight").
    /// </summary>
    [Fact]
    public void ASentryGoneAfterTheBotsRocketIsCountedByItsSight()
    {
        long Destroyed(bool gone, float yawAfter)
        {
            var f = Field(Launcher);
            IntentCommand i = FirstFire(f, () => f.StepSeeing(TFField.Self(Mid, clip: 4), TFField.Ctf(), [Sentry]));
            Assert.Equal(ActionKind.Fire, i.Action.Kind);
            SelfState after = TFField.Self(Mid, clip: 3) with { Eye = new AiAngles(0f, yawAfter, 0f) };
            f.StepSeeing(after, TFField.Ctf(), gone ? [] : [Sentry]);
            return f.Decider.ClassCounters().Single(c => c.Key == "soldier.sentries_destroyed").Value;
        }

        Assert.Equal((1L, 0L, 0L), (Destroyed(gone: true, 0f), Destroyed(gone: false, 0f), Destroyed(gone: true, 180f)));
    }

    /// <summary>Fighting the sentry's Engineer from inside the sentry's range, the bot backs out of it (the general play's rule, held here for the scene).</summary>
    [Fact]
    public void InsideTheSentrysRangeTheBotBacksOut()
    {
        var f = Field(Launcher);
        var near = new AiVector(2600f, 256f, 0f);
        for (int n = 0; n < 4; n++)
            f.StepSeeing(TFField.Self(near, clip: 4), TFField.Ctf(), [Sentry], null, Engie(EngineerAt));
        Assert.Equal("out of a sentry's range", f.Decider.Doing.Verdict);
    }
}
