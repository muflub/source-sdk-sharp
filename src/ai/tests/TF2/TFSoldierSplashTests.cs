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

    private static TFField Field(TFKitItem launcher, bool splash = true, bool? sees = null, bool focus = true)
        => new(feel: TFFeelSwitches.All with { Splash = splash, DirectHitFocus = focus }, sight: sees is { } s ? new Sees(s) : null, tune: p => p with { GlanceRate = 0f })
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

    /// <summary>
    /// The focus off (lane r5sol's A/B control): the Direct Hit splashes the repairing Engineer as the stock launcher does, at a
    /// floor point by him, not the sentry's body.
    /// </summary>
    [Fact]
    public void WithTheFocusOffADirectHitSplashesTheEngineer()
    {
        AiVector beside = SentryAt + new AiVector(-50f, 0f, 0f);
        IntentCommand Shot(bool focus)
        {
            var f = Field(DirectHit, focus: focus);
            return FirstFire(f, () => f.StepSeeing(TFField.Self(Mid, clip: 4), TFField.Ctf(), [Sentry], null, Engie(beside, firing: true)));
        }

        IntentCommand on = Shot(focus: true), off = Shot(focus: false);
        AiVector body = SentryAt + new AiVector(0f, 0f, TFDecider.SentryBody);
        Assert.True(on.Look.Point.DistanceTo(body) < 1f, $"the control: focused on the gun ({on.Look.Point})");
        Assert.Equal(ActionKind.Fire, off.Action.Kind);
        Assert.True(off.Look.Point.DistanceTo(body) > 32f && TFDecider.SplashShare(off.Look.Point, beside, Radius * 0.3f) > 0f, $"{off.Look.Point}");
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
    /// The splash goes through the close-rocket rule (the user's ruling of 2026-11-27, review r5-sol finding 3): at 60 health,
    /// his Engineer 100 u off in sight with the sentry 300 u past him, the floor point's blast would not leave him alive by the estimate's 5, so no
    /// rocket goes; at full health it does.
    /// </summary>
    [Fact]
    public void ASplashThatWouldTakeTooMuchOffHimIsNotFired()
    {
        ThingFacts near = Sentry with { Origin = Mid + new AiVector(400f, 0f, 0f) };
        List<IntentCommand> Steps(int health)
        {
            var f = Field(Launcher);
            var steps = new List<IntentCommand>();
            for (int n = 0; n < 6; n++)
                steps.Add(f.StepSeeing(TFField.Self(Mid, health: health, clip: 4), TFField.Ctf(), [near], null, Engie(Mid + new AiVector(100f, 0f, 0f))));
            return steps;
        }

        Assert.Contains(Steps(200), i => i.Action.Kind == ActionKind.Fire);
        Assert.DoesNotContain(Steps(60), i => i.Action.Kind == ActionKind.Fire);
    }

    /// <summary>
    /// The Direct Hit's sentry shot goes through the close-rocket rule too: a sentry 120 u off with its Engineer by it, at 60
    /// health no rocket goes; at full health it does.
    /// </summary>
    [Fact]
    public void ADirectHitSentryShotThatWouldTakeTooMuchOffHimIsNotFired()
    {
        AiVector at = Mid + new AiVector(120f, 0f, 0f);
        ThingFacts near = Sentry with { Origin = at };
        List<IntentCommand> Steps(int health)
        {
            var f = Field(DirectHit);
            f.Step(TFField.Self(Mid, health: health, clip: 4), TFField.Ctf());
            // The view on the gun's body, inside its half width's angle (review r5-sol2 finding 5), so only the rule holds the shot.
            AiVector eye = f.Decider.OwnEye, body = at + new AiVector(0f, 0f, TFDecider.SentryBody);
            SelfState self = TFField.Self(Mid, health: health, clip: 4) with { Eye = new AiAngles(MathF.Atan2(eye.Z - body.Z, 120f) * (180f / MathF.PI), 0f, 0f) };
            var steps = new List<IntentCommand>();
            for (int n = 0; n < 6; n++)
                steps.Add(f.StepSeeing(self, TFField.Ctf(), [near], null, Engie(at + new AiVector(0f, 50f, 0f), firing: true)));
            return steps;
        }

        Assert.Contains(Steps(200), i => i.Action.Kind == ActionKind.Fire);
        Assert.DoesNotContain(Steps(60), i => i.Action.Kind == ActionKind.Fire);
    }

    /// <summary>
    /// A splash rocket is counted when it went (review r5-sol finding 2: rockets, not fire decides): pressed with four in the
    /// clip, then three: one; pressed and still four: none.
    /// </summary>
    [Fact]
    public void ASplashRocketIsCountedWhenTheClipShowsItGone()
    {
        long Rockets(int clipAfter)
        {
            var f = Field(Launcher);
            IntentCommand i = FirstFire(f, () => f.StepSeeing(TFField.Self(Mid, clip: 4), TFField.Ctf(), [Sentry], null, Engie(EngineerAt)));
            Assert.Equal(ActionKind.Fire, i.Action.Kind);
            f.StepSeeing(TFField.Self(Mid, clip: clipAfter), TFField.Ctf(), [Sentry], null, Engie(EngineerAt));
            return f.Decider.ClassCounters().Single(c => c.Key == "soldier.splash_rockets").Value;
        }

        Assert.Equal((1L, 0L), (Rockets(3), Rockets(4)));
    }

    /// <summary>
    /// The Direct Hit's view gate is the gun's half width's angle (review r5-sol2 finding 5: a rocket that passes the gun bursts
    /// beyond it): with the view 4 degrees off the gun's body it fires at a sentry 250 u off (the half width makes about 4.6
    /// degrees there), and holds at 600 u (2.5, the least); the held decide is counted with how far off it was.
    /// </summary>
    [Fact]
    public void ADirectHitsViewGateIsTheGunsHalfWidth()
    {
        (IntentCommand First, long Held, long OffDeci) Off4(float range)
        {
            AiVector at = Mid + new AiVector(range, 0f, 0f);
            var f = Field(DirectHit);
            f.Step(TFField.Self(Mid, clip: 4), TFField.Ctf());
            AiVector eye = f.Decider.OwnEye, body = at + new AiVector(0f, 0f, TFDecider.SentryBody);
            float pitch = MathF.Atan2(eye.Z - body.Z, range) * (180f / MathF.PI);
            SelfState self = TFField.Self(Mid, clip: 4) with { Eye = new AiAngles(pitch, 4f, 0f) };
            IntentCommand i = default;
            for (int n = 0; n < 6 && i.Action.Kind != ActionKind.Fire; n++)
                i = f.StepSeeing(self, TFField.Ctf(), [Sentry with { Origin = at }], null, Engie(at + new AiVector(-50f, 0f, 0f), firing: true));
            long Counter(string key) => f.Decider.ClassCounters().Single(c => c.Key == key).Value;
            return (i, Counter("soldier.direct_held_view"), Counter("soldier.direct_held_off_deci"));
        }

        (IntentCommand near, long nearHeld, _) = Off4(250f);
        (IntentCommand far, long farHeld, long farOff) = Off4(600f);
        Assert.Equal((ActionKind.Fire, 0L), (near.Action.Kind, nearHeld));
        Assert.NotEqual(ActionKind.Fire, far.Action.Kind);
        Assert.True(farHeld > 0 && farOff / (float)farHeld is > 39f and < 41f, $"held {farHeld}, off {farOff} tenths");
    }

    /// <summary>
    /// The Direct Hit's look is led onto the gun before its shot is wanted (the coordinator's order under the user's ruling
    /// "direct hit should focus on sentry as it fires fast enough to negate repairs"): reloading at the shelling spot with the
    /// sentry in view, the look is on the gun's body and nothing is fired, and it is the very look the shot takes once a rocket
    /// is in (one stimulus, so the view's reaction is not started again). With the focus off, or the stock launcher, the look is
    /// not led there.
    /// </summary>
    [Fact]
    public void ADirectHitReloadingAtTheShellingSpotKeepsItsLookOnTheGun()
    {
        AiVector body = SentryAt + new AiVector(0f, 0f, TFDecider.SentryBody);
        (IntentCommand Dry, TFField Field) Reloading(TFKitItem launcher, bool focus = true)
        {
            var f = Field(launcher, focus: focus);
            IntentCommand i = default;
            for (int n = 0; n < 4; n++)
                i = f.StepSeeing(TFField.Self(Mid, clip: 0), TFField.Ctf(), [Sentry]);
            return (i, f);
        }

        (IntentCommand dry, TFField led) = Reloading(DirectHit);
        Assert.NotEqual(ActionKind.Fire, dry.Action.Kind);
        Assert.True(dry.Look.Kind == LookKind.Point && dry.Look.Point.DistanceTo(body) < 1f, $"{dry.Look.Kind} {dry.Look.Point}");
        Assert.True(led.Decider.ClassCounters().Single(c => c.Key == "soldier.direct_lead_decides").Value > 0, "the lead is counted");
        IntentCommand shot = FirstFire(led, () => led.StepSeeing(TFField.Self(Mid, clip: 1), TFField.Ctf(), [Sentry]));
        Assert.Equal(ActionKind.Fire, shot.Action.Kind);
        Assert.Equal((dry.Look.Kind, dry.Look.Point, dry.Look.Aim, dry.Look.Actor), (shot.Look.Kind, shot.Look.Point, shot.Look.Aim, shot.Look.Actor));
        Assert.True(Reloading(DirectHit, focus: false).Dry.Look.Point.DistanceTo(body) > 32f, "focus off: not led");
        Assert.True(Reloading(Launcher).Dry.Look.Point.DistanceTo(body) > 32f, "the stock launcher: not led");
    }

    /// <summary>
    /// Coming up on a sentry in view from past the launcher's reach (2,400 u, outside the shelling band), the Direct Hit already
    /// looks at the gun's body, and nothing is fired from there.
    /// </summary>
    [Fact]
    public void ADirectHitComingUpOnASentryLooksAtTheGunBeforeItIsInReach()
    {
        var f = Field(DirectHit);
        AiVector far = SentryAt - new AiVector(2400f, 0f, 0f);
        var steps = new List<IntentCommand>();
        for (int n = 0; n < 4; n++)
            steps.Add(f.StepSeeing(TFField.Self(far, clip: 4), TFField.Ctf(), [Sentry]));
        Assert.DoesNotContain(steps, i => i.Action.Kind == ActionKind.Fire);
        AiVector body = SentryAt + new AiVector(0f, 0f, TFDecider.SentryBody);
        Assert.True(steps[^1].Look.Point.DistanceTo(body) < 1f, $"{steps[^1].Look.Kind} {steps[^1].Look.Point}");
    }

    /// <summary>
    /// The sentry's Engineer in sight with the shotgun still out and not fired (the launcher on its way): the Direct Hit's look
    /// goes to the gun ahead of the rocket.
    /// </summary>
    [Fact]
    public void ADirectHitWithTheShotgunStillOutLooksAtTheGunAhead()
    {
        var f = Field(DirectHit);
        AiVector beside = SentryAt + new AiVector(-50f, 0f, 0f), body = SentryAt + new AiVector(0f, 0f, TFDecider.SentryBody);
        var steps = new List<IntentCommand>();
        for (int n = 0; n < 4; n++)
            steps.Add(f.StepSeeing(TFField.Self(Mid, clip: 4, weapon: TFField.Shotgun), TFField.Ctf(), [Sentry], null, Engie(beside, firing: true)));
        Assert.DoesNotContain(steps, i => i.Action.Kind == ActionKind.Fire);
        Assert.True(steps[^1].Look.Point.DistanceTo(body) < 1f, $"{steps[^1].Look.Kind} {steps[^1].Look.Point}");
    }

    /// <summary>
    /// The lead keeps off a known enemy out of sight (review r5-sol3 finding 1): reloading at the shelling spot after a Scout
    /// was seen behind him a moment ago and went out of sight, the look is not the gun's body; with the sentry's own Engineer
    /// remembered beside the gun instead, it still is (and with nobody known, the reloading fact above).
    /// </summary>
    [Fact]
    public void ADirectHitsLeadKeepsOffAKnownEnemyOutOfSight()
    {
        AiVector body = SentryAt + new AiVector(0f, 0f, TFDecider.SentryBody);
        var scout = new ActorFacts(new ActorId(6, 0x4000_0002), Mid - new AiVector(300f, 0f, 0f), AiVector.Zero, TFField.Shotgun, ActorActivity.None, 1f,
                                   TFField.Blue, Class: (int)TFClass.Scout, NameSlot: 6);
        IntentCommand After(ActorFacts seen)
        {
            var f = Field(DirectHit);
            f.StepSeeing(TFField.Self(Mid, clip: 0), TFField.Ctf(), [Sentry], null, seen);
            IntentCommand i = default;
            for (int n = 0; n < 3; n++)
                i = f.StepSeeing(TFField.Self(Mid, clip: 0), TFField.Ctf(), [Sentry]);
            return i;
        }

        IntentCommand engineer = After(Engie(EngineerAt)), behind = After(scout);
        Assert.True(engineer.Look.Point.DistanceTo(body) < 1f, $"the sentry's Engineer remembered by the gun: led ({engineer.Look.Kind} {engineer.Look.Point})");
        Assert.True(behind.Look.Kind != LookKind.Point || behind.Look.Point.DistanceTo(body) > 32f, $"a Scout known out of sight: not led ({behind.Look.Kind} {behind.Look.Point})");
    }

    /// <summary>
    /// The lead keeps off a search (review r5-sol4 finding 1): gone to look into a shot he heard, the sentry coming into view as
    /// he reloads (the search's commitment holds against the shelling's small lead), the look is not the gun's body (the
    /// reloading fact above is the control).
    /// </summary>
    [Fact]
    public void ADirectHitsLeadKeepsOffASearch()
    {
        var f = Field(DirectHit);
        AiVector body = SentryAt + new AiVector(0f, 0f, TFDecider.SentryBody), noise = Mid + new AiVector(800f, -128f, 0f);
        f.StepSeeing(TFField.Self(Mid, clip: 0), null, []);
        f.StepSeeing(TFField.Self(Mid, clip: 0), null, [],
                     [AiEvent.SoundHeard(f.Bot, new Tick(f.Tick + DecideSchedule.Period), SoundKind.Gunfire, noise, 1f, ActorId.None, -1)]);
        for (int k = 0; k < 12 && !f.Decider.Doing.Branch.EndsWith(TFDecider.Search, StringComparison.Ordinal); k++)
            f.StepSeeing(TFField.Self(Mid, clip: 0), null, []);
        Assert.EndsWith(TFDecider.Search, f.Decider.Doing.Branch);
        IntentCommand i = f.StepSeeing(TFField.Self(Mid, clip: 0), null, [Sentry]);
        Assert.EndsWith(TFDecider.Search, f.Decider.Doing.Branch);
        Assert.True(i.Look.Kind != LookKind.Point || i.Look.Point.DistanceTo(body) > 32f, $"searching: not led ({i.Look.Kind} {i.Look.Point})");
    }

    /// <summary>
    /// With the shovel out the lead leaves the look on the Engineer it swings at (review r5-sol3 finding 2): the Engineer 120 u
    /// off beside his sentry, the look is his actor look; with the shotgun out (not fired), the lead's (the shotgun fact above).
    /// </summary>
    [Fact]
    public void ADirectHitWithTheShovelOutKeepsItsLookOnTheEngineer()
    {
        var f = Field(DirectHit);
        AiVector engineerAt = Mid + new AiVector(120f, 0f, 0f);
        ThingFacts near = Sentry with { Origin = Mid + new AiVector(170f, 0f, 0f) };
        IntentCommand i = default;
        for (int n = 0; n < 4; n++)
            i = f.StepSeeing(TFField.Self(Mid, clip: 0, weapon: TFField.Shovel), TFField.Ctf(), [near], null, Engie(engineerAt, firing: true));
        Assert.True(i.Look.Kind == LookKind.Actor && i.Look.Actor == Engineer, $"{i.Look.Kind} {i.Look.Actor} {i.Look.Point}");
        Assert.Equal(0L, f.Decider.ClassCounters().Single(c => c.Key == "soldier.direct_lead_decides").Value);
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
