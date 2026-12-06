using SourceSharp.Ai.Server;
using SourceSharp.Ai.TF2.Knowledge;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using TF2.Server.Econ;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The Scout's round 3 (round2.md §5, §6; scout.md §2 D, F, H): the thrown secondaries (Mad Milk, the Flying Guillotine),
/// the Milkman's and the Bonk Boy's play, and the counters every Scout plays.
/// </summary>
public sealed class TFScoutStyleTests
{
    private static readonly ActorId Enemy = new(5, 0x4000_0001), Second = new(6, 0x4000_0002), Mate = new(1, 1);
    private static readonly AiVector Mid = new(2048f, 256f, 0f);

    private const int Scattergun = 20, Bat = 22, Milk = 26, Cleaver = 27, Shortstop = 28, Popper = 29, Winger = 30, Atomizer = 31;

    private static readonly WeaponKnowledge Weapons = new([
        .. TFField.Weapons.All,
        new WeaponFacts(Scattergun, "tf_weapon_scattergun", 6, 0.625f, 3f, true, true, 0f),
        new WeaponFacts(Bat, "tf_weapon_bat", 0, 0.5f, 0f, false, false, 0f),
        new WeaponFacts(Milk, "tf_weapon_jar_milk", 0, 0.5f, 0f, false, false, 0f),
        new WeaponFacts(Cleaver, "tf_weapon_cleaver", 0, 0.5f, 0f, false, false, 0f),
        new WeaponFacts(Shortstop, "tf_weapon_handgun_scout_primary", 4, 0.36f, 1f, true, false, 0f),
        new WeaponFacts(Popper, "tf_weapon_soda_popper", 2, 0.3125f, 3f, true, true, 0f),
        new WeaponFacts(Winger, "tf_weapon_handgun_scout_secondary", 5, 0.17f, 1f, true, false, 0f),
        new WeaponFacts(Atomizer, "tf_weapon_bat", 0, 0.5f, 0f, false, false, 0f),
    ]);

    private static TFKitItem Item(TFLoadoutSlot slot, int defindex, string itemClass, int kind) => new(slot, defindex, itemClass, kind, []);

    private static readonly TFKitItem Gun = Item(TFLoadoutSlot.Primary, 13, "tf_weapon_scattergun", Scattergun);
    private static readonly TFKitItem StockBat = Item(TFLoadoutSlot.Melee, 0, "tf_weapon_bat", Bat);

    private static TFHud Harasser(float bar) => new([Gun, Item(TFLoadoutSlot.Secondary, 812, "tf_weapon_cleaver", Cleaver), StockBat],
                                                    [new TFMeter(TFScoutMeters.Bar, bar)], []);

    private static TFHud Milkman(float bar) => new([Item(TFLoadoutSlot.Primary, 220, "tf_weapon_handgun_scout_primary", Shortstop),
                                                    Item(TFLoadoutSlot.Secondary, 222, "tf_weapon_jar_milk", Milk), StockBat],
                                                   [new TFMeter(TFScoutMeters.Bar, bar)], []);

    private static TFHud BonkBoy(float hype = 0f) => new([Item(TFLoadoutSlot.Primary, 448, "tf_weapon_soda_popper", Popper),
                                                          Item(TFLoadoutSlot.Secondary, 449, "tf_weapon_handgun_scout_secondary", Winger),
                                                          Item(TFLoadoutSlot.Melee, 450, "tf_weapon_bat", Atomizer)],
                                                         [new TFMeter(TFScoutMeters.Hype, hype)], []);

    private static TFHud Flanker() => new([Gun, Item(TFLoadoutSlot.Secondary, 23, "tf_weapon_pistol", 21), StockBat], [], []);

    private static ulong SeedFor(string name)
    {
        TFArchetypeTable table = TFScoutClass.Archetypes();
        for (ulong seed = 1; seed < 100_000; seed++)
        {
            if (table.Draw(seed)?.Name == name)
                return seed;
        }

        throw new InvalidOperationException($"no seed draws {name}");
    }

    private static TFField Scout(TFHud hud, string archetype)
        => new(slot: 3, mates: [1, 2], seed: SeedFor(archetype), weapons: Weapons) { Hud = hud };

    private static SelfState Self(int weapon, AiVector? at = null, int clip = 4)
        => TFField.Self(at ?? Mid, health: 125, clip: clip, reserve: 32, weapon: weapon, playerClass: TFClass.Scout);

    private static ActorFacts Foe(ActorId id, AiVector off, TFClass cls = TFClass.Soldier, ActorConditions conds = ActorConditions.None, AiVector velocity = default,
                                  AiAngles facing = default)
        => new(id, Mid + off, velocity, Scattergun, ActorActivity.None, 1f, TFField.Blue, (int)cls, conds, Facing: facing);

    private static ActorFacts Friend(ActorId id, AiVector off, ActorConditions conds = ActorConditions.None)
        => new(id, Mid + off, default, Scattergun, ActorActivity.None, 1f, TFField.Red, (int)TFClass.Soldier, conds);

    private static bool Selects(IntentCommand c, int kind) => c.Action.Kind == ActionKind.SelectWeapon && c.Action.WeaponSlot == EngineBotSelf.ByKind + kind;

    /// <summary>
    /// Each field's view: a real <see cref="HumanMotion"/> at the field's skill, stepped every tick between two decides toward
    /// the look sent, with the applier's stimulus (<c>BotCommandApplier.StimulusOf</c>): a new stimulus waits the reaction. Per
    /// fact (xUnit builds the class anew for each).
    /// </summary>
    private readonly Dictionary<TFField, HumanMotion> _views = [];

    /// <summary>The angles that look from <paramref name="eye"/> at <paramref name="point"/> (pitch down positive, as a command's).</summary>
    private static AiAngles AnglesTo(AiVector eye, AiVector point)
    {
        AiVector d = point - eye;
        return new AiAngles(-MathF.Atan2(d.Z, d.Length2D) * 180f / MathF.PI, MathF.Atan2(d.Y, d.X) * 180f / MathF.PI, 0f);
    }

    /// <summary>A decide with the cleaver in hand, the view where the motion left it; then the motion steps a decide's ticks.</summary>
    private IntentCommand Aimed(TFField f, params ActorFacts[] seen) => AimedAs(f, Self(Cleaver), seen);

    /// <summary>The field's view motion, made at the field's skill on first use, the view level and east.</summary>
    private HumanMotion ViewOf(TFField f)
    {
        if (!_views.TryGetValue(f, out HumanMotion? motion))
        {
            motion = new HumanMotion(MotionCurves.For(SkillPresets.TryGet("hard", out SkillProfile? p) ? p! : throw new InvalidOperationException(), f.Params),
                                     new AiRandom(99));
            _views[f] = motion;
        }

        return motion;
    }

    /// <summary>A decide as <paramref name="self"/> with the view the field's motion holds, the motion then stepped toward its look.</summary>
    private IntentCommand AimedAs(TFField f, SelfState self, params ActorFacts[] seen)
    {
        HumanMotion motion = ViewOf(f);

        IntentCommand c = f.StepDrawn(self with { Eye = motion.View }, TFField.Ctf(), seen);
        AiVector eye = f.Decider.OwnEye;
        LookIntent look = c.Look;
        for (int t = 0; t < DecideSchedule.Period && look.Kind == LookKind.Point; t++)
            motion.Step(AnglesTo(eye, look.Point), BotCommandApplier.StimulusOf(in look), 0.015f);

        return c;
    }

    private static long Counter(TFField f, string name) => f.Decider.ClassCounters().Where(kv => kv.Key == name).Select(kv => kv.Value).DefaultIfEmpty(0).Single();

    // ------------------------------------------------------------------ the cleaver

    /// <summary>A full bar and a target in sight at 600 u: the cleaver comes out (scout.md §2 H: 300-1,500 u).</summary>
    [Fact]
    public void AFullBarAndATargetAt600TakesOutTheCleaver()
        => Assert.True(Selects(Scout(Harasser(1f), TFScoutClass.Harasser).StepDrawn(Self(Scattergun), TFField.Ctf(), Foe(Enemy, new(600f, 0f, 0f))), Cleaver));

    /// <summary>Inside 300 u the Scattergun's two shots are the fight: no cleaver.</summary>
    [Fact]
    public void ATargetAt200DrawsNoCleaver()
        => Assert.False(Selects(Scout(Harasser(1f), TFScoutClass.Harasser).StepDrawn(Self(Scattergun), TFField.Ctf(), Foe(Enemy, new(200f, 0f, 0f))), Cleaver));

    /// <summary>A bar not yet full (0.9) throws nothing.</summary>
    [Fact]
    public void ABarShortOfFullDrawsNoCleaver()
        => Assert.False(Selects(Scout(Harasser(0.9f), TFScoutClass.Harasser).StepDrawn(Self(Scattergun), TFField.Ctf(), Foe(Enemy, new(600f, 0f, 0f))), Cleaver));

    /// <summary>
    /// The throw: taken out, then in the hands the aim settles, then one press of the trigger; counted once its bar has
    /// emptied (the cleaver left), not at the press; the look is up its dragged arc, over the target's body at 1,000 u.
    /// </summary>
    [Fact]
    public void TheCleaverIsThrownOnceUpItsArc()
    {
        TFField f = Scout(Harasser(1f), TFScoutClass.Harasser);
        ActorFacts foe = Foe(Enemy, new(1000f, 0f, 0f));
        Assert.True(Selects(f.StepDrawn(Self(Scattergun), TFField.Ctf(), foe), Cleaver));
        IntentCommand fired = default;
        for (int i = 0; i < 40 && fired.Action.Kind != ActionKind.Fire; i++)
            fired = Aimed(f, foe);
        Assert.Equal(ActionKind.Fire, fired.Action.Kind);
        Assert.Equal(0, Counter(f, "scout.cleaver_throws"));
        f.Hud = Harasser(0f);
        Aimed(f, foe);
        Assert.Equal(1, Counter(f, "scout.cleaver_throws"));
        // At the physics cap's 2,000 u/s and under its drag the cleaver falls more over 1,000 u than its 5.7 degrees of lift
        // carry it: the look is over the body (at 300 u it would be under it: the TSV's "aimed level it flies over a heavy").
        Assert.Equal(LookKind.Point, fired.Look.Kind);
        Assert.True(fired.Look.Point.Z > foe.Origin.Z + 40f, $"aimed at z {fired.Look.Point.Z} for a body standing at {foe.Origin.Z}");
    }

    /// <summary>The Harasser with its cleaver just taken out at a target 1,000 u off: the first decide, and the field.</summary>
    private static (TFField F, ActorFacts Foe) TakenOut()
    {
        TFField f = Scout(Harasser(1f), TFScoutClass.Harasser);
        ActorFacts foe = Foe(Enemy, new(1000f, 0f, 0f));
        Assert.True(Selects(f.StepDrawn(Self(Scattergun), TFField.Ctf(), foe), Cleaver), "the cleaver was not taken out");
        return (f, foe);
    }

    /// <summary>Seconds since <paramref name="tick"/> on the field's clock (a step is a decide, several ticks).</summary>
    private static float Since(TFField f, int tick) => (f.Tick - tick) * 0.015f;

    /// <summary>
    /// The cleaver's flight as the physics flies it (the 2,000 u/s cap, live 1,830-1,932; drag 4.45e-4/u): over 1,000 u it takes
    /// (e^0.445 - 1) / (4.45e-4 x 1,990) = 0.633 s, not the 0.335 a 2,985 u/s throw would.
    /// </summary>
    [Fact]
    public void ACleaverOverAThousandUnitsTakesTheDraggedFlight()
        => Assert.Equal(0.633f, TFDecider.ScoutCleaverFlightSeconds(1000f), 3);

    /// <summary>The cleaver falls as a grenade body (the jar's fall) and is led at its flight speed, not its launch's.</summary>
    [Fact]
    public void TheKnowledgeFliesTheCleaverAsTheGame()
        => Assert.Equal((TFKnowledge.ProjectileGravity(TFProjectile.Jar), 2000f),
                        (TFKnowledge.ProjectileGravity(TFProjectile.Cleaver), TFKnowledge.StockSpeed(TFProjectile.Cleaver)));

    /// <summary>
    /// The look at a body 1,000 u off is up the dragged arc of a 1,990 u/s throw with 199 of lift (the launch at the cap): its
    /// pitch within half a degree of that arc's.
    /// </summary>
    [Fact]
    public void TheCleaverIsAimedUpTheDraggedArc()
    {
        var (f, foe) = TakenOut();
        IntentCommand c = Aimed(f, foe);
        AiVector eye = f.Decider.OwnEye, body = foe.Origin + new AiVector(0f, 0f, 40f);
        AiVector arc = AimLead.LobLaunchDragged(eye, body, 1990.1f, TFKnowledge.ProjectileGravity(TFProjectile.Cleaver), 199f, TFKnowledge.CleaverDrag)!.Value;
        static float Pitch(AiVector from, AiVector to) => MathF.Atan2(to.Z - from.Z, new AiVector(to.X - from.X, to.Y - from.Y, 0f).Length) * 180f / MathF.PI;
        Assert.InRange(Pitch(eye, c.Look.Point) - Pitch(eye, arc), -0.5f, 0.5f);
    }

    /// <summary>
    /// The switch's other arm (<c>ai_tf_scout_cleaver_aim 0</c>): the look is up the launch's arc, 2,985 u/s with 299 of lift and no
    /// drag, within half a degree, and so lower than the physics' arc at 1,000 u.
    /// </summary>
    [Fact]
    public void TheLaunchAimIsUpTheUndraggedArc()
    {
        var (f, foe) = TakenOut();
        f.Decider.ScoutCleaverAim = 0;
        IntentCommand c = Aimed(f, foe);
        AiVector eye = f.Decider.OwnEye, body = foe.Origin + new AiVector(0f, 0f, 40f);
        AiVector arc = AimLead.LobLaunch(eye, body, 2985.1f, TFKnowledge.ProjectileGravity(TFProjectile.Cleaver), 298.5f)!.Value;
        static float Pitch(AiVector from, AiVector to) => MathF.Atan2(to.Z - from.Z, new AiVector(to.X - from.X, to.Y - from.Y, 0f).Length) * 180f / MathF.PI;
        Assert.InRange(Pitch(eye, c.Look.Point) - Pitch(eye, arc), -0.5f, 0.5f);
    }

    private static float Flat(AiVector from, AiVector to) => new AiVector(to.X - from.X, to.Y - from.Y, 0f).Length;

    /// <summary>
    /// The height a throw from <paramref name="eye"/> looking at <paramref name="look"/> has as it passes <paramref name="mark"/>'s
    /// distance: forward at <paramref name="speed"/> plus <paramref name="up"/> along the look's up, <c>a = -drag |v| v</c> and
    /// <paramref name="gravity"/>, flown at 600 Hz (the lob facts' flight, apart from the play's).
    /// </summary>
    private static float HeightPassing(AiVector eye, AiVector look, AiVector mark, float speed, float up, float gravity, float drag)
    {
        AiVector forward = (look - eye).Normalised();
        AiVector upAxis = (new AiVector(0f, 0f, 1f) - forward * forward.Z).Normalised();
        AiVector v = forward * speed + upAxis * up, p = eye;
        float d = Flat(eye, mark);
        const float dt = 1f / 600f;
        for (int i = 0; i < 600 * 5; i++)
        {
            AiVector next = p + v * dt;
            v = v + new AiVector(0f, 0f, -gravity) * dt - v * (drag * v.Length * dt);
            if (Flat(eye, next) >= d)
                return p.Z + (next.Z - p.Z) * (d - Flat(eye, p)) / (Flat(eye, next) - Flat(eye, p));
            p = next;
        }

        throw new InvalidOperationException("the throw never got that far");
    }

    /// <summary>
    /// Marks the dragged solve has no answer for (it moves its aim along the ground): a body 128 u up at 600 u, and level ones at
    /// 1,400 u and at 1,490 u, inside <c>CleaverFar</c>. The cleaver still comes out, and its look, flown at 1,990 u/s with 199 of
    /// lift under the drag, passes the body's distance within 8 u of its height.
    /// </summary>
    [Theory]
    [InlineData(600f, 128f)]
    [InlineData(1400f, 0f)]
    [InlineData(1490f, 0f)]
    public void AMarkTheSolveMissesIsThrownAtUpTheFlownArc(float flat, float up)
    {
        TFField f = Scout(Harasser(1f), TFScoutClass.Harasser);
        ActorFacts foe = Foe(Enemy, new(flat, 0f, up));
        Assert.True(Selects(f.StepDrawn(Self(Scattergun), TFField.Ctf(), foe), Cleaver), "the cleaver was not taken out");
        IntentCommand c = Aimed(f, foe);
        AiVector eye = f.Decider.OwnEye, body = foe.Origin + new AiVector(0f, 0f, 40f);
        float g = TFKnowledge.ProjectileGravity(TFProjectile.Cleaver);
        Assert.Null(AimLead.LobLaunchDragged(eye, body, 1990.1f, g, 199f, TFKnowledge.CleaverDrag));
        float passes = HeightPassing(eye, c.Look.Point, body, 1990.1f, 199f, g, TFKnowledge.CleaverDrag);
        Assert.True(MathF.Abs(passes - body.Z) < 8f, $"passes at z {passes} for a body at {body.Z}");
    }

    /// <summary>
    /// A body 1,060 u off and 1,060 u up (1,499 u, inside the band) is over the dragged flight's ceiling (about 1,316 u straight
    /// up): no cleaver comes out, and the refusal is counted.
    /// </summary>
    [Fact]
    public void AMarkOverEveryThrowsReachDrawsNoCleaver()
    {
        TFField f = Scout(Harasser(1f), TFScoutClass.Harasser);
        ActorFacts foe = Foe(Enemy, new(1060f, 0f, 1060f));
        Assert.False(Selects(f.StepDrawn(Self(Scattergun), TFField.Ctf(), foe), Cleaver));
        Assert.True(Counter(f, "scout.cleaver_out_of_reach") > 0);
    }

    /// <summary>Taken out at a body 1,000 u off that then goes up over every throw's reach: nothing is pressed, and the throw ends.</summary>
    [Fact]
    public void AMarkGoneOutOfReachIsNotThrownAt()
    {
        var (f, _) = TakenOut();
        ActorFacts gone = Foe(Enemy, new(1060f, 0f, 1060f));
        int fires = 0;
        for (int i = 0; i < 40; i++)
            fires += Aimed(f, gone).Action.Kind == ActionKind.Fire ? 1 : 0;
        Assert.Equal((0, 0L), (fires, Counter(f, "scout.cleaver_throws")));
        Assert.True(Counter(f, "scout.cleaver_out_of_reach") > 0);
    }

    /// <summary>The look at a body 1,000 u off running 300 u/s across the line, by the aim <paramref name="aim"/>: its sideways place.</summary>
    private float LeadAcross(int aim)
    {
        TFField f = Scout(Harasser(1f), TFScoutClass.Harasser);
        f.Decider.ScoutCleaverAim = aim;
        ActorFacts foe = Foe(Enemy, new(1000f, 0f, 0f), velocity: new AiVector(0f, 300f, 0f));
        Assert.True(Selects(f.StepDrawn(Self(Scattergun), TFField.Ctf(), foe), Cleaver), "the cleaver was not taken out");
        return Aimed(f, foe).Look.Point.Y - foe.Origin.Y;
    }

    /// <summary>
    /// The lead apart from the arc (<c>ai_tf_scout_cleaver_aim 2</c>): the physics' arc led over the launch's flight, as aim 0
    /// leads (1,000 u at 2,985 u/s, 0.335 s), so its look is as far along the run as aim 0's and well short of aim 1's (the
    /// dragged 0.633 s).
    /// </summary>
    [Fact]
    public void TheLaunchLeadArmLeadsAsTheLaunchAim()
    {
        float launch = LeadAcross(0), apart = LeadAcross(2), physics = LeadAcross(1);
        Assert.True(apart > 10f, $"no lead: {apart}");
        Assert.InRange(apart - launch, -1f, 1f);
        Assert.True(physics - apart > 30f, $"aim 1 led {physics}, aim 2 {apart}");
    }

    /// <summary>The look's pitch at a standing body 1,000 u off, by the aim <paramref name="aim"/>.</summary>
    private float PitchAt(int aim)
    {
        TFField f = Scout(Harasser(1f), TFScoutClass.Harasser);
        f.Decider.ScoutCleaverAim = aim;
        ActorFacts foe = Foe(Enemy, new(1000f, 0f, 0f));
        Assert.True(Selects(f.StepDrawn(Self(Scattergun), TFField.Ctf(), foe), Cleaver), "the cleaver was not taken out");
        AiVector point = Aimed(f, foe).Look.Point, eye = f.Decider.OwnEye;
        return MathF.Atan2(point.Z - eye.Z, Flat(eye, point)) * 180f / MathF.PI;
    }

    /// <summary>The lead-apart arm (aim 2) throws up the physics' arc: at a standing body its pitch is aim 1's, and over aim 0's by a degree or more.</summary>
    [Fact]
    public void TheLaunchLeadArmThrowsUpThePhysicsArc()
    {
        float launch = PitchAt(0), apart = PitchAt(2), physics = PitchAt(1);
        Assert.InRange(apart - physics, -0.05f, 0.05f);
        Assert.True(apart - launch > 1f, $"aim 2 at {apart}, aim 0 at {launch}");
    }

    /// <summary>
    /// The cleaver in hand and the view held level, off the arc's look over a body 1,400 u off (about 6 degrees up): nothing is
    /// pressed, and after the settle and the wait for the view (1.2 s) the throw gives up, counted unaimed. With the view on
    /// the look it is thrown.
    /// </summary>
    [Fact]
    public void NoThrowLeavesWithTheViewOffTheLook()
    {
        TFField f = Scout(Harasser(1f), TFScoutClass.Harasser);
        ActorFacts foe = Foe(Enemy, new(1400f, 0f, 0f));
        Assert.True(Selects(f.StepDrawn(Self(Scattergun), TFField.Ctf(), foe), Cleaver), "the cleaver was not taken out");
        int start = f.Tick, fires = 0;
        while (Since(f, start) < 1.6f)
            fires += f.StepDrawn(Self(Cleaver), TFField.Ctf(), foe).Action.Kind == ActionKind.Fire ? 1 : 0;
        Assert.Equal((0, 0L, 1L), (fires, Counter(f, "scout.cleaver_throws"), Counter(f, "scout.throws_unaimed")));
        TFField g = Scout(Harasser(1f), TFScoutClass.Harasser);
        Assert.True(Selects(g.StepDrawn(Self(Scattergun), TFField.Ctf(), foe), Cleaver), "the cleaver was not taken out");
        bool thrown = Enumerable.Range(0, 40).Any(_ => Aimed(g, foe).Action.Kind == ActionKind.Fire);
        Assert.True(thrown && Counter(g, "scout.throws_unaimed") == 0, "the aimed throw did not go");
    }

    /// <summary>The throw's look names its mark, so the point moving with him each decide is one stimulus to the view, not a restart of its reaction.</summary>
    [Fact]
    public void TheThrowsLookNamesItsMark()
    {
        var (f, foe) = TakenOut();
        Assert.Equal(foe.Id, Aimed(f, foe).Look.Actor);
    }

    /// <summary>
    /// A mark 1,000 u off crossing the line at 300 u/s, the view 45 degrees off him at the take-out and stepped by a real motion
    /// between decides: the cleaver is thrown within 2 s of its taking out, and no throw gives up unaimed. With an unnamed point
    /// each decide restarted the reaction and the view never turned onto him. With the thrower running the other way at
    /// <paramref name="ownRun"/> the view trails the arc point by its tracking lag unless the look sent leads it by that lag.
    /// </summary>
    [Theory]
    [InlineData(0f)]
    [InlineData(-300f)]
    public void AMarkCrossingAt300IsThrownAtWithinTwoSeconds(float ownRun)
    {
        TFField f = Scout(Harasser(1f), TFScoutClass.Harasser);
        ViewOf(f).Reset(new AiAngles(0f, 45f, 0f));
        var run = new AiVector(0f, 300f, 0f);
        var own = new AiVector(0f, ownRun, 0f);
        int start = f.Tick;
        ActorFacts At() => Foe(Enemy, new(1000f, -300f + 300f * Since(f, start), 0f), velocity: run);
        SelfState Me(int weapon) => TFField.Self(Mid + own * Since(f, start), health: 125, clip: 4, reserve: 32, weapon: weapon, playerClass: TFClass.Scout,
                                                 velocity: own);
        Assert.True(Selects(f.StepDrawn(Me(Scattergun), TFField.Ctf(), At()), Cleaver), "the cleaver was not taken out");
        bool thrown = false;
        while (!thrown && Since(f, start) < 2f)
            thrown = AimedAs(f, Me(Cleaver), At()).Action.Kind == ActionKind.Fire;
        Assert.True(thrown, $"not thrown in 2 s ({Counter(f, "scout.throws_unaimed")} unaimed)");
        Assert.Equal(0L, Counter(f, "scout.throws_unaimed"));
    }

    /// <summary>
    /// A mark in sight at the take-out and gone from view after it: no press in 1.6 s (the view would settle on the place he
    /// was), and the give-up is counted as a lost mark, not an unaimed throw.
    /// </summary>
    [Fact]
    public void AMarkGoneFromViewDrawsNoPress()
    {
        var (f, _) = TakenOut();
        int start = f.Tick, fires = 0;
        while (Since(f, start) < 1.6f)
            fires += Aimed(f).Action.Kind == ActionKind.Fire ? 1 : 0;
        Assert.Equal((0, 1L, 0L), (fires, Counter(f, "scout.throws_lost_mark"), Counter(f, "scout.throws_unaimed")));
    }

    /// <summary>A refused mark (over every throw's reach) is asked again no sooner than half a second: 0.4 s of decides count one refusal.</summary>
    [Fact]
    public void ARefusedMarkIsAskedAgainOnlyAfterAPause()
    {
        TFField f = Scout(Harasser(1f), TFScoutClass.Harasser);
        ActorFacts foe = Foe(Enemy, new(1060f, 0f, 1060f));
        int start = f.Tick;
        while (Since(f, start) < 0.4f)
            f.StepDrawn(Self(Scattergun), TFField.Ctf(), foe);
        Assert.Equal(1L, Counter(f, "scout.cleaver_out_of_reach"));
    }

    /// <summary>A body 300 u out and 360 u under the eye: the look, flown, passes the body's distance within 8 u of its height (not over it).</summary>
    [Fact]
    public void AMarkFarUnderTheThrowerIsThrownDownOntoIt()
    {
        TFField f = Scout(Harasser(1f), TFScoutClass.Harasser);
        ActorFacts foe = Foe(Enemy, new(300f, 0f, -336f));
        Assert.True(Selects(f.StepDrawn(Self(Scattergun), TFField.Ctf(), foe), Cleaver), "the cleaver was not taken out");
        IntentCommand c = Aimed(f, foe);
        AiVector eye = f.Decider.OwnEye, body = foe.Origin + new AiVector(0f, 0f, 40f);
        float passes = HeightPassing(eye, c.Look.Point, body, 1990.1f, 199f, TFKnowledge.ProjectileGravity(TFProjectile.Cleaver), TFKnowledge.CleaverDrag);
        Assert.True(MathF.Abs(passes - body.Z) < 8f, $"passes at z {passes} for a body at {body.Z}");
    }

    /// <summary>Until the cleaver is in the hands nothing is pressed: a second (under the 1.5 s give-up) with the Scattergun still out, no fire.</summary>
    [Fact]
    public void TheCleaverWaitsToBeInHand()
    {
        var (f, foe) = TakenOut();
        int start = f.Tick, fires = 0;
        while (Since(f, start) < 1f)
            fires += f.StepDrawn(Self(Scattergun), TFField.Ctf(), foe).Action.Kind == ActionKind.Fire ? 1 : 0;
        Assert.Equal(0, fires);
    }

    /// <summary>In hand, the aim settles 0.2 s before the press: the fire comes no sooner than 0.2 s after the first decide with it held.</summary>
    [Fact]
    public void TheAimSettlesBeforeThePress()
    {
        var (f, foe) = TakenOut();
        Aimed(f, foe);
        int inHand = f.Tick;
        for (int i = 0; Aimed(f, foe).Action.Kind != ActionKind.Fire; i++)
            Assert.True(i < 100, "never thrown");
        Assert.True(Since(f, inHand) >= ScoutThrowSettle - 0.001f, $"thrown {Since(f, inHand):F3} s after it came to hand");
    }

    /// <summary>The settle as the play states it (TFScoutThrows' ThrowAimSeconds).</summary>
    private const float ScoutThrowSettle = 0.2f;

    /// <summary>Throws the cleaver: taken out, in hand, the press; answers the field with the bar then emptied (the throw spent it).</summary>
    private (TFField F, ActorFacts Foe) Thrown()
    {
        var (f, foe) = TakenOut();
        for (int i = 0; Aimed(f, foe).Action.Kind != ActionKind.Fire; i++)
            Assert.True(i < 100, "never thrown");
        return (f, foe);
    }

    /// <summary>
    /// A press the game refused (the bar still full) and then the Scattergun back in hand for another reason threw nothing:
    /// no cleaver is counted. A thrown one spends its bar at the press (stock's FireJar), which the next decide counts.
    /// </summary>
    [Fact]
    public void ARefusedPressThenASwitchCountsNoCleaver()
    {
        var (f, foe) = Thrown();
        f.StepDrawn(Self(Scattergun), TFField.Ctf(), foe);
        Assert.Equal(0, Counter(f, "scout.cleaver_throws"));
    }

    /// <summary>
    /// The game tosses the cleaver 0.1 s after the press (7 ticks, FireJar's toss think), reading the eye then: the decide after
    /// the press, its bar spent, still sends the throw's look at its mark, so the view holds it through ticks 6 to 11.
    /// </summary>
    [Fact]
    public void TheThrowsLookStandsThroughTheToss()
    {
        var (f, foe) = Thrown();
        f.Hud = Harasser(0f);
        IntentCommand after = Aimed(f, foe);
        Assert.Equal((LookKind.Point, foe.Id), (after.Look.Kind, after.Look.Actor));
    }

    /// <summary>
    /// One throw, then 3 s before the next: with the bar spent and the Scattergun back, a bar full again at once draws no
    /// cleaver for 2.9 s, and does within a second after.
    /// </summary>
    [Fact]
    public void AThrowIsOneThenThreeSecondsApart()
    {
        var (f, foe) = Thrown();
        f.Hud = Harasser(0f);
        Aimed(f, foe);
        int ended = f.Tick;
        f.Hud = Harasser(1f);
        int soon = 0;
        bool later = false;
        while (Since(f, ended) < 4f)
        {
            bool took = Selects(f.StepDrawn(Self(Scattergun), TFField.Ctf(), foe), Cleaver);
            if (Since(f, ended) < 2.9f)
                soon += took ? 1 : 0;
            else
                later |= took;
        }

        Assert.Equal((0, true), (soon, later));
        Assert.Equal(1, Counter(f, "scout.cleaver_throws"));
    }

    /// <summary>
    /// A throw's 3 s wait ends with the life: thrown, killed, and back with a full bar and a target at 600 u, the cleaver comes
    /// out at once (alive, the same decide draws none for 2.9 s).
    /// </summary>
    [Fact]
    public void ADeathEndsTheWaitBetweenThrows()
    {
        var (f, foe) = Thrown();
        f.Hud = Harasser(0f);
        Aimed(f, foe);
        f.StepDrawn(Self(Scattergun) with { Flags = SelfFlags.None }, TFField.Ctf());
        f.Hud = Harasser(1f);
        Assert.True(Selects(f.StepDrawn(Self(Scattergun), TFField.Ctf(), Foe(Enemy, new(600f, 0f, 0f))), Cleaver), "no cleaver after the respawn");
    }

    /// <summary>The hype's 1 s between presses ends with the life: drunk, killed, back with the hype full, drunk again at once.</summary>
    [Fact]
    public void ADeathEndsTheWaitBetweenHypes()
    {
        TFField f = Scout(BonkBoy(100f), TFScoutClass.BonkBoy);
        ActorFacts foe = Foe(Enemy, new(500f, 0f, 0f));
        Assert.Equal(ActionKind.AltFire, f.StepDrawn(Self(Popper), TFField.Ctf(), foe).Action.Kind);
        f.StepDrawn(Self(Popper) with { Flags = SelfFlags.None }, TFField.Ctf());
        Assert.Equal(ActionKind.AltFire, f.StepDrawn(Self(Popper), TFField.Ctf(), foe).Action.Kind);
    }

    /// <summary>Pressed and still in hand with the bar full (the throw did not go): the press is held again, and the throw gives up after 1.5 s.</summary>
    [Fact]
    public void AThrowThatDidNotGoIsPressedAgainThenGivenUp()
    {
        var (f, foe) = Thrown();
        int pressed = f.Tick, early = 0, decides = 0;
        while (Since(f, pressed) < 1.4f)
        {
            decides++;
            early += Aimed(f, foe).Action.Kind == ActionKind.Fire ? 1 : 0;
        }

        Assert.True(early == decides && decides > 5, $"{early} of {decides} decides in the first 1.4 s pressed again");
        while (Since(f, pressed) < 1.7f)
            Aimed(f, foe);
        Assert.NotEqual("cleaver", f.Decider.Doing.Verdict);
        Assert.Equal(0, Counter(f, "scout.cleaver_throws"));
    }

    /// <summary>The hands back on the Scattergun after the press end the throw at once: the next decide's verdict is no longer the throw's.</summary>
    [Fact]
    public void TheHandsBackEndTheThrow()
    {
        var (f, foe) = Thrown();
        f.StepDrawn(Self(Scattergun), TFField.Ctf(), foe);
        f.StepDrawn(Self(Scattergun), TFField.Ctf(), foe);
        Assert.NotEqual("cleaver", f.Decider.Doing.Verdict);
    }

    // ------------------------------------------------------------------ the milk

    /// <summary>Two enemies within the milk's 200 u splash at 600 u: the milk comes out.</summary>
    [Fact]
    public void TwoEnemiesInTheSplashTakeOutTheMilk()
        => Assert.True(Selects(Scout(Milkman(1f), TFScoutClass.Milkman).StepDrawn(Self(Shortstop), TFField.Ctf(), Foe(Enemy, new(600f, 0f, 0f)),
                                                                                  Foe(Second, new(650f, 60f, 0f))), Milk));

    /// <summary>One enemy alone at 600 u is no milk's mark.</summary>
    [Fact]
    public void ALoneEnemyDrawsNoMilk()
        => Assert.False(Selects(Scout(Milkman(1f), TFScoutClass.Milkman).StepDrawn(Self(Shortstop), TFField.Ctf(), Foe(Enemy, new(600f, 0f, 0f))), Milk));

    /// <summary>A pair already milked (S4's condition in the view) draws no second milk.</summary>
    [Fact]
    public void AMilkedPairDrawsNoMilk()
        => Assert.False(Selects(Scout(Milkman(1f), TFScoutClass.Milkman).StepDrawn(Self(Shortstop), TFField.Ctf(),
                                                                                   Foe(Enemy, new(600f, 0f, 0f), conds: ActorConditions.Milked),
                                                                                   Foe(Second, new(650f, 60f, 0f), conds: ActorConditions.Milked)), Milk));

    /// <summary>A pair of which one is milked already is one fresh enemy: no milk.</summary>
    [Fact]
    public void AHalfMilkedPairDrawsNoMilk()
        => Assert.False(Selects(Scout(Milkman(1f), TFScoutClass.Milkman).StepDrawn(Self(Shortstop), TFField.Ctf(), Foe(Enemy, new(600f, 0f, 0f)),
                                                                                   Foe(Second, new(650f, 60f, 0f), conds: ActorConditions.Milked)), Milk));

    /// <summary>A burning teammate at 400 u: the milk comes out for him (it puts him out), and the throw counts as a mate's.</summary>
    [Fact]
    public void ABurningTeammateTakesOutTheMilk()
    {
        TFField f = Scout(Milkman(1f), TFScoutClass.Milkman);
        Assert.True(Selects(f.StepDrawn(Self(Shortstop), TFField.Ctf(), Friend(Mate, new(400f, 0f, 0f), ActorConditions.Burning)), Milk));
        Assert.Equal(1, Counter(f, "scout.milk_mates"));
    }

    /// <summary>The control: the same teammate not burning draws no milk.</summary>
    [Fact]
    public void ATeammateNotBurningDrawsNoMilk()
        => Assert.False(Selects(Scout(Milkman(1f), TFScoutClass.Milkman).StepDrawn(Self(Shortstop), TFField.Ctf(), Friend(Mate, new(400f, 0f, 0f))), Milk));

    /// <summary>
    /// A teammate the bot has unmasked as a Spy (the bump cue on a disguise's alias row): the milk comes out for him. The
    /// control: the same drawn teammate, never bumped, draws none.
    /// </summary>
    [Fact]
    public void AnUnmaskedSpyDrawsTheMilk()
    {
        bool Milks(bool bump)
        {
            TFField f = Scout(Milkman(1f), TFScoutClass.Milkman);
            var drawn = new ActorFacts(ActorId.Alias(6, 1), Mid + new AiVector(400f, 0f, 0f), default, Scattergun, ActorActivity.None, 1f, TFField.Red,
                                       (int)TFClass.Medic, NameSlot: 6);
            f.StepHearing(Self(Shortstop), TFField.Ctf(), [AiEvent.SightGained(f.Bot, new Tick(f.Tick + 1), drawn.Id, drawn.Origin, default, 1f)], drawn);
            bool took = bump && Selects(f.StepHearing(Self(Shortstop), TFField.Ctf(), [AiEvent.Bumped(f.Bot, new Tick(f.Tick + 1), drawn.Id, drawn.Origin)], drawn), Milk);
            for (int i = 0; i < 3; i++)
                took |= Selects(f.StepDrawn(Self(Shortstop), TFField.Ctf(), drawn), Milk);
            return took;
        }

        Assert.Equal((false, true), (Milks(bump: false), Milks(bump: true)));
    }

    // ------------------------------------------------------------------ the Milkman and the Bonk Boy

    /// <summary>The Milkman at 900 u from his target with no teammate in sight holds his range; with one 300 u off he closes.</summary>
    [Fact]
    public void TheMilkmanClosesOnlyWithATeammateNear()
    {
        TFField alone = Scout(Milkman(0f), TFScoutClass.Milkman), backed = Scout(Milkman(0f), TFScoutClass.Milkman);
        alone.StepDrawn(Self(Shortstop), TFField.Ctf(), Foe(Enemy, new(900f, 0f, 0f)));
        backed.StepDrawn(Self(Shortstop), TFField.Ctf(), Foe(Enemy, new(900f, 0f, 0f)), Friend(Mate, new(-300f, 0f, 0f)));
        Assert.Equal(("holding range", "closing"), (alone.Decider.Doing.Verdict, backed.Decider.Doing.Verdict));
    }

    /// <summary>The control: a Flanker alone closes on the same target (its band's far edge 350 u).</summary>
    [Fact]
    public void AFlankerAloneCloses()
    {
        TFField f = Scout(Flanker(), TFScoutClass.Flanker);
        f.StepDrawn(Self(Scattergun), TFField.Ctf(), Foe(Enemy, new(900f, 0f, 0f)));
        Assert.Equal("closing", f.Decider.Doing.Verdict);
    }

    /// <summary>Runs a watched fight at <paramref name="dist"/> u and answers the hops on the ground and the second jumps in the air.</summary>
    private static (int Ground, int Air) FightJumps(TFField f, int weapon, float dist, int decides, TFClass cls = TFClass.Pyro)
    {
        int ground = 0, air = 0, airborne = 0;
        for (int i = 0; i < decides; i++)
        {
            SelfState self = Self(weapon);
            if (airborne > 0)
                self = self with { Flags = SelfFlags.Alive, Origin = self.Origin + new AiVector(0f, 0f, 40f) };
            IntentCommand c = f.StepDrawn(self, TFField.Ctf(), Foe(Enemy, new(dist, 0f, 0f), cls, facing: new AiAngles(0f, 180f, 0f)));
            bool jumped = c.Move.Kind == MoveKind.Jump;
            if (jumped && airborne > 0)
                air++;
            else if (jumped)
                ground++;
            airborne = jumped && airborne == 0 ? 2 : Math.Max(0, airborne - 1);
        }

        return (ground, air);
    }

    /// <summary>The Bonk Boy hops more in a close fight than a Flanker on the same seedless rhythm count (scout.md §2 F: "jumps much more").</summary>
    [Fact]
    public void TheBonkBoyHopsMoreThanTheFlanker()
    {
        int boy = FightJumps(Scout(BonkBoy(), TFScoutClass.BonkBoy), Popper, 200f, 2000).Ground;
        int flanker = FightJumps(Scout(Flanker(), TFScoutClass.Flanker), Scattergun, 200f, 2000).Ground;
        Assert.True(boy > flanker * 1.2f, $"{boy} hops against the Flanker's {flanker}");
    }

    /// <summary>Against a Soldier close in the Bonk Boy still doubles its hops (it fights airborne); the Flanker never does.</summary>
    [Fact]
    public void TheBonkBoyDoublesItsHopsAgainstASoldier()
        => Assert.True(FightJumps(Scout(BonkBoy(), TFScoutClass.BonkBoy), Popper, 200f, 1000, TFClass.Soldier).Air > 0);

    /// <summary>The Soda Popper in hand with its hype full and a target at 500 u: the alt-fire drinks it; at 99 it does not.</summary>
    [Fact]
    public void AFullHypeIsDrunkWithATargetNear()
    {
        IntentCommand full = Scout(BonkBoy(100f), TFScoutClass.BonkBoy).StepDrawn(Self(Popper), TFField.Ctf(), Foe(Enemy, new(500f, 0f, 0f)));
        IntentCommand short_ = Scout(BonkBoy(99f), TFScoutClass.BonkBoy).StepDrawn(Self(Popper), TFField.Ctf(), Foe(Enemy, new(500f, 0f, 0f)));
        Assert.Equal((ActionKind.AltFire, false), (full.Action.Kind, short_.Action.Kind == ActionKind.AltFire));
    }

    /// <summary>The Bonk Boy takes a Soldier at 900 u over a Heavy at 700 u (its counter: it avoids Heavies); the Flanker the Heavy.</summary>
    [Fact]
    public void TheBonkBoyPassesOverAHeavy()
    {
        ActorFacts heavy = Foe(Enemy, new(700f, 0f, 0f), TFClass.HeavyWeapons), soldier = Foe(Second, new(900f, 100f, 0f));
        TFField boy = Scout(BonkBoy(), TFScoutClass.BonkBoy), flanker = Scout(Flanker(), TFScoutClass.Flanker);
        boy.StepDrawn(Self(Popper), TFField.Ctf(), heavy, soldier);
        flanker.StepDrawn(Self(Scattergun), TFField.Ctf(), heavy, soldier);
        Assert.Equal((Second, Enemy), (boy.Decider.Doing.Target, flanker.Decider.Doing.Target));
    }

    // ------------------------------------------------------------------ counters (round2.md §6)

    /// <summary>A Soldier in the air off a blast at 700 u is taken over a grounded one at 600 u (hitscan answers the Paratrooper); grounded both, the nearer.</summary>
    [Fact]
    public void AnAirborneSoldierIsTakenFirst()
    {
        ActorId Picks(ActorConditions far)
        {
            TFField f = Scout(Flanker(), TFScoutClass.Flanker);
            f.StepDrawn(Self(Scattergun), TFField.Ctf(), Foe(Enemy, new(600f, 0f, 0f)), Foe(Second, new(700f, 100f, 0f), conds: far));
            return f.Decider.Doing.Target;
        }

        Assert.Equal((Second, Enemy), (Picks(ActorConditions.BlastAirborne), Picks(ActorConditions.None)));
    }

    // ------------------------------------------------------------------ an empty primary (review r3-sct finding 1)

    /// <summary>
    /// The Milkman's Shortstop seen empty (clip 0, reserve 0), then put away by the game for the Bat: in the lull that follows
    /// the hands do not take it out again for 4 s (the general hands' lull select, the site that swapped them live). The
    /// control: the same with shells in reserve takes it straight back.
    /// </summary>
    [Fact]
    public void AnEmptyPrimaryIsNotTakenBackOut()
    {
        int Retakes(int reserve)
        {
            TFField f = Scout(Milkman(0f), TFScoutClass.Milkman);
            f.StepDrawn(Self(Shortstop, clip: 0) with { Reserve = reserve }, TFField.Ctf());
            int start = f.Tick, took = 0;
            while (Since(f, start) < 4f)
                took += Selects(f.StepDrawn(Self(Bat), TFField.Ctf()), Shortstop) ? 1 : 0;
            return took;
        }

        Assert.Equal((0, true), (Retakes(0), Retakes(32) > 0));
    }

    /// <summary>After <see cref="TFDecider.PrimaryEmptyRetrySeconds"/> the empty primary is tried once more (an ammo pack may have refilled it), not every decide.</summary>
    [Fact]
    public void AnEmptyPrimaryIsTriedAgainAfterAWhile()
    {
        TFField f = Scout(Milkman(0f), TFScoutClass.Milkman);
        f.StepDrawn(Self(Shortstop, clip: 0) with { Reserve = 0 }, TFField.Ctf());
        int start = f.Tick, took = 0;
        while (Since(f, start) < TFDecider.PrimaryEmptyRetrySeconds + 1f)
            took += Selects(f.StepDrawn(Self(Bat), TFField.Ctf()), Shortstop) ? 1 : 0;
        Assert.True(took > 0, "never tried again");
    }

    /// <summary>The milk in the hands outside a throw (its bar spent) with a target at 300 u: no press, the general engage never throws it.</summary>
    [Fact]
    public void TheMilkOutsideAThrowIsNeverFired()
    {
        TFField f = Scout(Milkman(0f), TFScoutClass.Milkman);
        int fires = Enumerable.Range(0, 20).Count(_ => f.StepDrawn(Self(Milk), TFField.Ctf(), Foe(Enemy, new(300f, 0f, 0f))).Action.Kind == ActionKind.Fire);
        Assert.Equal(0, fires);
    }

    /// <summary>The milk in the hands outside a throw, the Shortstop seen empty and the target 300 u off: the Bat comes out.</summary>
    [Fact]
    public void TheMilkOutsideAThrowIsPutAwayForTheBat()
    {
        TFField f = Scout(Milkman(0f), TFScoutClass.Milkman);
        ActorFacts foe = Foe(Enemy, new(300f, 0f, 0f));
        f.StepDrawn(Self(Shortstop, clip: 0) with { Reserve = 0 }, TFField.Ctf(), foe);
        bool bat = Enumerable.Range(0, 30).Any(_ => Selects(f.StepDrawn(Self(Milk), TFField.Ctf(), foe), Bat));
        Assert.True(bat, "the milk stayed in the hands");
    }

    /// <summary>With its primary seen empty a Scout in a lull goes for the ammo pack 450 u off (the shared errand); with shells left it does not.</summary>
    [Fact]
    public void AnEmptyPrimarySendsTheScoutForAmmo()
    {
        bool Goes(int reserve)
        {
            ItemSpawn[] packs = [new ItemSpawn(1, "item_ammopack_medium", ItemKind.AmmoMedium, Mid + new AiVector(-450f, 0f, 0f), 10f)];
            var f = new TFField(slot: 3, mates: [1, 2], seed: SeedFor(TFScoutClass.Milkman), weapons: Weapons, packs: packs) { Hud = Milkman(0f) };
            f.StepDrawn(Self(Shortstop, clip: 0) with { Reserve = reserve }, TFField.Ctf());
            bool going = false;
            for (int i = 0; i < 60; i++)
            {
                f.StepDrawn(Self(Bat), TFField.Ctf());
                going |= f.Decider.Doing.Verdict == TFDecider.AmmoVerdict;
            }

            return going;
        }

        Assert.Equal((true, false), (Goes(0), Goes(32)));
    }

    /// <summary>
    /// A Soldier whose launcher was seen with no rockets left, the shotgun out at 2 of 6 in a lull: the hands top the shotgun up
    /// (the lull reload below the primary's select runs; review r3-sct-2 finding 1). The control: the same with rockets in the
    /// launcher takes the launcher back out instead.
    /// </summary>
    [Fact]
    public void AnEmptyLauncherLeavesTheShotgunToBeReloaded()
    {
        ActionKind First(int launcherReserve)
        {
            var f = new TFField(slot: 3, mates: [1, 2]);
            f.StepDrawn(TFField.Self(Mid, clip: 0, reserve: launcherReserve, weapon: TFField.Launcher), TFField.Ctf());
            for (int i = 0; i < 40; i++)
            {
                IntentCommand c = f.StepDrawn(TFField.Self(Mid, clip: 2, reserve: 32, weapon: TFField.Shotgun), TFField.Ctf());
                if (c.Action.Kind is ActionKind.Reload or ActionKind.SelectWeapon)
                    return c.Action.Kind;
            }

            return ActionKind.None;
        }

        Assert.Equal((ActionKind.Reload, ActionKind.SelectWeapon), (First(0), First(20)));
    }
}
