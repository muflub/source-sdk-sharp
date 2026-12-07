using System.Collections.Immutable;
using SourceSharp.Ai.TF2.Jump;
using SourceSharp.Ai.TF2.Senses;
using SourceSharp.Ai.TF2.Trees;
using TF2.Server.Econ;
using TF2.Shared;
using Xunit;
using static SourceSharp.Ai.Tests.TF2.TFPyroTests;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The user's request of 2026-11-22 for the Pyro's blast: push enemies off objectives, push an Übered Medic away from his
/// patient, push enemies over a drop, and reflect a projectile before it is on top of the bot (predicting where it will be
/// at the press).
/// </summary>
public sealed class TFPyroPushTests
{
    private static readonly ActorId Medic = new(6, 0x4000_0001);
    private const int PointId = 40, RedFlagId = 41;

    private static AiVector Eye => Mid + new AiVector(0f, 0f, 68f);

    private static long Counter(TFField f, string name) => f.Decider.ClassCounters().Where(c => c.Key == name).Sum(c => c.Value);

    private static ObjectiveKnowledge Point(AiVector at, int owner = TFField.Red, ObjectiveState state = ObjectiveState.Open)
        => new([new Objective(PointId, ObjectiveKind.Capture, owner, (1 << TFField.Red) | (1 << TFField.Blue), state, at)]);

    /// <summary>Runs <paramref name="decides"/> decides of a sure Pyro at <see cref="Mid"/> with <paramref name="sighted"/> and returns its counter <paramref name="counter"/>.</summary>
    private static long Run(string counter, ObjectiveKnowledge? objectives, int decides = 30, NavGraph? floor = null, params ActorFacts[] sighted)
    {
        var f = new TFField(seed: SeedOf(TFPyroClass.Stock), weapons: Weapons, tune: Sure, floor: floor) { Hud = Kit() };
        for (int n = 0; n < decides; n++)
            f.StepDrawn(Pyro(Mid), objectives, sighted);
        return Counter(f, counter);
    }

    /// <summary>
    /// A Heavy 200 u in front, standing on the Pyro's team's point (its middle 100 u in front, so the push takes him off it),
    /// is shoved off it; the same Heavy with no point there is no objective shove.
    /// </summary>
    [Fact]
    public void AnEnemyOnOurPointIsShovedOffIt()
    {
        ActorFacts heavy = Drawn(Enemy, Mid + new AiVector(200f, 0f, 0f), TFField.Blue);
        Assert.True(Run("pyro.cap_shoves", Point(Mid + new AiVector(100f, 0f, 0f)), sighted: [heavy]) > 0);
        Assert.Equal(0, Run("pyro.cap_shoves", null, sighted: [heavy]));
    }

    /// <summary>A push from where the Pyro stands that would send the capper toward the point's middle is not an objective shove (it waits to be aligned).</summary>
    [Fact]
    public void ACapperIsNotShovedOntoThePointsMiddle()
    {
        ActorFacts heavy = Drawn(Enemy, Mid + new AiVector(150f, 0f, 0f), TFField.Blue);
        Assert.Equal(0, Run("pyro.cap_shoves", Point(Mid + new AiVector(250f, 0f, 0f)), sighted: [heavy]));
    }

    /// <summary>The Pyro's team's flag carried by <see cref="Enemy"/>, and Blue's capture zone at <paramref name="zone"/>.</summary>
    private static ObjectiveKnowledge Carried(AiVector zone)
        => new([new Objective(RedFlagId, ObjectiveKind.Carry, TFField.Red, 1 << TFField.Blue, ObjectiveState.Carried, zone, CarrierSlot: Enemy.Slot),
                new Objective(RedFlagId + 1, ObjectiveKind.Deliver, TFField.Blue, (1 << TFField.Red) | (1 << TFField.Blue), ObjectiveState.Open, zone)]);

    /// <summary>The enemy carrying the Pyro's team's flag, 200 u in front with his capture zone behind the Pyro, is shoved back from it.</summary>
    [Fact]
    public void TheCarrierOfOurFlagIsShovedBack()
        => Assert.True(Run("pyro.cap_shoves", Carried(Mid + new AiVector(-2000f, 0f, 0f)), sighted: [Drawn(Enemy, Mid + new AiVector(200f, 0f, 0f), TFField.Blue)]) > 0);

    /// <summary>
    /// The chase from behind (review 2, T1): the carrier 200 u ahead running for his zone further ahead is never shoved
    /// (a push would send him on his way and hold the flame off a second): he is flamed.
    /// </summary>
    [Fact]
    public void ACarrierChasedFromBehindIsFlamedNotShoved()
    {
        var f = new TFField(seed: SeedOf(TFPyroClass.Stock), weapons: Weapons, tune: Sure) { Hud = Kit() };
        ActorFacts carrier = Drawn(Enemy, Mid + new AiVector(200f, 0f, 0f), TFField.Blue, velocity: new AiVector(300f, 0f, 0f));
        var actions = new List<string>();
        for (int n = 0; n < 40; n++)
        {
            IntentCommand i = f.StepDrawn(Pyro(Mid), Carried(Mid + new AiVector(2500f, 0f, 0f)), carrier);
            actions.Add(i.Action.Kind == ActionKind.Fire ? "fire" : Ability(f, in i));
        }

        Assert.DoesNotContain(TFPyroClass.Airblast, actions);
        Assert.Contains("fire", actions);
    }

    /// <summary>
    /// An Übered Medic 200 u in front with his Übered patient 100 u in front (between them) is pushed away from him: the split,
    /// and the view on the Medic, not the Über shove of the patient. An Übered Heavy alone is an Über shove.
    /// </summary>
    [Fact]
    public void AnUberedMedicIsPushedAwayFromHisPatient()
    {
        var f = new TFField(seed: SeedOf(TFPyroClass.Stock), weapons: Weapons, tune: Sure) { Hud = Kit() };
        ActorFacts medic = Drawn(Medic, Mid + new AiVector(200f, 30f, 0f), TFField.Blue, TFClass.Medic, ActorConditions.Invulnerable);
        ActorFacts patient = Drawn(Enemy, Mid + new AiVector(100f, -30f, 0f), TFField.Blue, TFClass.HeavyWeapons, ActorConditions.Invulnerable);
        IntentCommand i = f.StepDrawn(Pyro(Mid), TFField.Ctf(), patient, medic);
        Assert.Equal((TFPyroClass.Airblast, Medic), (Ability(f, in i), i.Look.Actor));
        Assert.Equal((1L, 0L), (Counter(f, "pyro.uber_splits"), Counter(f, "pyro.uber_shoves")));

        Assert.Equal(0, Run("pyro.uber_splits", TFField.Ctf(), 5, null, patient));
        Assert.True(Run("pyro.uber_shoves", TFField.Ctf(), 5, null, patient) > 0);
    }

    /// <summary><see cref="Strips"/>, for the hurt brushes' facts.</summary>
    internal static NavGraph StripsOf(params (float MinX, float MaxX, float Z)[] strips) => Strips(strips);

    /// <summary>
    /// A graph of strips across the field (y 0-512), each <c>(minX, maxX, floorZ)</c>; strips that touch end to end with floors
    /// a step apart are joined by Walk edges both ways, as the derivation joins walkable neighbours.
    /// </summary>
    private static NavGraph Strips(params (float MinX, float MaxX, float Z)[] strips)
    {
        var b = new NavGraphBuilder();
        var ids = strips.Select(t => b.AddCell(new NavCell(t.MinX, 0f, t.MaxX, 512f, t.Z, ClearanceClasses.Stand | ClearanceClasses.Crouch, NavCellFlags.None, 1f))).ToArray();
        for (int i = 0; i < strips.Length; i++)
        {
            for (int j = i + 1; j < strips.Length; j++)
            {
                if ((strips[i].MaxX == strips[j].MinX || strips[j].MaxX == strips[i].MinX) && MathF.Abs(strips[i].Z - strips[j].Z) <= 18f)
                    b.AddBoth(ids[i], ids[j], NavEdgeType.Walk);
            }
        }

        return b.Build();
    }

    private static readonly AiVector PyroAt = new(2050f, 256f, 0f), HeavyAt = new(2170f, 256f, 0f);

    /// <summary>Ten decides of a sure Pyro 120 u behind a Heavy on <paramref name="floor"/> (and <paramref name="zones"/>); its env and fall shove counts.</summary>
    private static (long Env, long Fall, long Uber) Over(NavGraph floor, TeamZone[]? zones = null, ActorConditions conditions = 0, AiVector velocity = default,
                                                         TFHud? kit = null)
    {
        var f = new TFField(seed: SeedOf(TFPyroClass.Stock), weapons: Weapons, tune: Sure, floor: floor, zones: zones) { Hud = kit ?? Kit() };
        ActorFacts heavy = Drawn(Enemy, HeavyAt, TFField.Blue, conditions: conditions, velocity: velocity);
        for (int n = 0; n < 10; n++)
            f.StepDrawn(Pyro(PyroAt), TFField.Ctf(), heavy);
        return (Counter(f, "pyro.env_shoves"), Counter(f, "pyro.fall_shoves"), Counter(f, "pyro.uber_shoves"));
    }

    /// <summary>A floor ending 70 u behind the Heavy, with another 600 u below starting 16 u past the edge (a ledge): a fall-damage shove, not a lethal one.</summary>
    [Fact]
    public void AnEnemyByALedgeIsPushedOverItForTheFall()
    {
        (long env, long fall, _) = Over(Strips((0f, 2240f, 0f), (2256f, 4000f, -600f)));
        Assert.Equal((0L, true), (env, fall > 0));
    }

    /// <summary>The drop's bound (270 u, past the safe fall): 260 u below is no fall shove, 280 u is.</summary>
    [Fact]
    public void AFallShoveNeedsADropPastTheSafeFall()
    {
        Assert.Equal(0L, Over(Strips((0f, 2240f, 0f), (2256f, 4000f, -260f))).Fall);
        Assert.True(Over(Strips((0f, 2240f, 0f), (2256f, 4000f, -280f))).Fall > 0);
    }

    /// <summary>
    /// The push's travel: the Pyro looks level at the Heavy (in the blast's cone), so stock's 600 u/s cray push goes flat and the
    /// ground's minimum lift takes 100 u/s up out of it (592 u/s flat), flies 0.25 s and slides at the lost footing's friction
    /// to 0.5 s from the push, about 290 u in all; an edge 270 u behind the Heavy is pushed over, one 350 u behind is not.
    /// </summary>
    [Fact]
    public void AnEdgeOutOfThePushsTravelIsNoShove()
    {
        Assert.True(Over(Strips((0f, 2440f, 0f), (2456f, 4000f, -600f))).Fall > 0);
        Assert.Equal(0L, Over(Strips((0f, 2520f, 0f), (2536f, 4000f, -600f))).Fall);
    }

    /// <summary>
    /// Stock's push mirrors a body's run into the blast at twice its size and spends half that of its power (tf_airblast_cray_reflect_coeff
    /// 2, reflect_cost_coeff 0.5): a Heavy running at the Pyro at 230 u/s leaves at the standing body's speed, so an edge 270 u
    /// behind him is still pushed over (his run plus a bare 600 u/s push would carry him about 140 u).
    /// </summary>
    [Fact]
    public void AHeavyRunningAtThePyroIsPushedAsFarAsAStandingOne()
        => Assert.True(Over(Strips((0f, 2440f, 0f), (2456f, 4000f, -600f)), velocity: new AiVector(-230f, 0f, 0f)).Fall > 0);

    /// <summary>
    /// The push's pitch is the aim's, and a grounded body's push into the floor is mirrored off it (tf_weapon_flamethrower.cpp:1465-1505):
    /// a Pyro on a ledge 150 u up, aiming 56 degrees down at a Heavy 120 u off, lobs him (335 u/s flat, 497 up) about 410 u, so
    /// an edge 360 u behind him is pushed over; a flat aim, or a push left in the floor, carries him about 300 u.
    /// </summary>
    [Fact]
    public void APyroAboveLobsHimFurtherThanAFlatPush()
    {
        var pyroAt = new AiVector(2050f, 256f, 150f);
        AiVector look = HeavyAt + new AiVector(0f, 0f, 40f) - (pyroAt + new AiVector(0f, 0f, 68f));
        var view = new AiAngles(-MathF.Atan2(look.Z, look.X) * (180f / MathF.PI), 0f, 0f);
        NavGraph floor = Strips((0f, 2530f, 0f), (2546f, 4000f, -600f), (1900f, 2100f, 150f));
        var f = new TFField(seed: SeedOf(TFPyroClass.Stock), weapons: Weapons, tune: Sure, floor: floor) { Hud = Kit() };
        ActorFacts heavy = Drawn(Enemy, HeavyAt, TFField.Blue);
        for (int n = 0; n < 10; n++)
            f.StepDrawn(Pyro(pyroAt) with { Eye = view }, TFField.Ctf(), heavy);
        Assert.True(Counter(f, "pyro.fall_shoves") > 0);
    }

    /// <summary>
    /// The flamethrower's own airblast_pushback_scale and airblast_vertical_pushback_scale scale the push's power and its lift
    /// (tf_weapon_flamethrower.cpp:1324-1325): with 1.5 on the power, or 3 on the lift, an edge 350 u behind the Heavy, past a
    /// plain push's 290 u, is pushed over.
    /// </summary>
    [Fact]
    public void TheFlamethrowersPushbackScalesCarryHimFurther()
    {
        NavGraph floor = Strips((0f, 2520f, 0f), (2536f, 4000f, -600f));
        TFHud Scaled(string attribute, float value)
            => Kit(Item(TFLoadoutSlot.Primary, 21, TFPyroClass.FlamethrowerClass, Flamer, new TFOwnKitAttribute(attribute, value)));
        Assert.Equal((true, true), (Over(floor, kit: Scaled("airblast_pushback_scale", 1.5f)).Fall > 0,
                                    Over(floor, kit: Scaled("airblast_vertical_pushback_scale", 3f)).Fall > 0));
    }

    /// <summary>A wall 70 u behind the Heavy with a room 300 u lower behind it (its floor starting 48 u past the near floor's edge) is no ledge (review 2, T3 input A).</summary>
    [Fact]
    public void AWallWithARoomBehindItIsNoLedge()
    {
        (long env, long fall, _) = Over(Strips((0f, 2240f, 0f), (2288f, 4000f, -300f)));
        Assert.Equal((0L, 0L), (env, fall));
    }

    /// <summary>A stair up behind the Heavy, over a storey 300 u below, is walked up, not read through: no shove (review 2, T3 input B).</summary>
    [Fact]
    public void AStairOverALowerStoreyIsNoLedge()
    {
        (long env, long fall, _) = Over(Strips((0f, 2240f, 0f), (2240f, 2320f, 16f), (2320f, 2400f, 32f), (2400f, 2600f, 48f), (2240f, 2600f, -300f)));
        Assert.Equal((0L, 0L), (env, fall));
    }

    private static readonly TeamZone[] Pit = [new TeamZone(0, ZoneKind.Hurt, new AiVector(2240f, 0f, -900f), new AiVector(2700f, 512f, -500f))];

    /// <summary>A floor ending 70 u behind the Heavy over a death pit (a hurt zone below, no floor): the lethal shove.</summary>
    [Fact]
    public void AnEnemyByADeathPitIsPushedIntoIt()
        => Assert.True(Over(Strips((0f, 2240f, 0f)), Pit).Env > 0);

    /// <summary>
    /// A team-filtered trigger_hurt (its filter_activator_tfteam) kills only its team: a blue-only pit is lethal for the blue
    /// Heavy, and the same pit filtered to red is no pit for him.
    /// </summary>
    [Fact]
    public void ATeamFilteredPitKillsOnlyItsTeam()
    {
        TeamZone[] Filtered(int team) => [Pit[0] with { Team = team }];
        Assert.Equal((true, 0L), (Over(Strips((0f, 2240f, 0f)), Filtered(TFField.Blue)).Env > 0, Over(Strips((0f, 2240f, 0f)), Filtered(TFField.Red)).Env));
    }

    /// <summary>A pit kills through an Über (the game lets a trigger_hurt's damage through), so an Übered Heavy by one is pushed in; by a mere drop he gets the Über shove.</summary>
    [Fact]
    public void AnUberByAPitIsPushedInButByADropIsShovedAsAnUber()
    {
        Assert.True(Over(Strips((0f, 2240f, 0f)), Pit, ActorConditions.Invulnerable).Env > 0);
        (long env, long fall, long uber) = Over(Strips((0f, 2240f, 0f), (2256f, 4000f, -600f)), null, ActorConditions.Invulnerable);
        Assert.Equal((0L, 0L, true), (env, fall, uber > 0));
    }

    /// <summary>
    /// A floor along a death pit's rim: the strip y 0-512 from x 0 to 4000, the pit (a hurt zone, no floor) beside it at y below
    /// 0. The Heavy stands 40 u in from the rim.
    /// </summary>
    private static readonly TeamZone[] RimPit = [new TeamZone(0, ZoneKind.Hurt, new AiVector(0f, -600f, -900f), new AiVector(4000f, 0f, -500f))];

    private static readonly AiVector ByTheRim = new(2170f, 40f, 0f);

    /// <summary>Ten decides of a sure Pyro at <paramref name="pyro"/>, looking at a Heavy at <see cref="ByTheRim"/> over <see cref="RimPit"/>; its env shoves.</summary>
    private static long RimShoves(AiVector pyro, float lookAside = 0f, AiVector velocity = default)
    {
        AiVector to = ByTheRim - pyro;
        var view = new AiAngles(0f, MathF.Atan2(to.Y, to.X) * (180f / MathF.PI) + lookAside, 0f);
        var f = new TFField(seed: SeedOf(TFPyroClass.Stock), weapons: Weapons, tune: Sure, floor: Strips((0f, 4000f, 0f)), zones: RimPit) { Hud = Kit() };
        ActorFacts heavy = Drawn(Enemy, ByTheRim, TFField.Blue, velocity: velocity);
        for (int n = 0; n < 10; n++)
            f.StepDrawn(Pyro(pyro) with { Eye = view }, TFField.Ctf(), heavy);
        return Counter(f, "pyro.env_shoves");
    }

    /// <summary>
    /// A push along the rim (the Pyro 120 u behind the Heavy on the rim's line) slides him along it, 40 u from the pit, for
    /// about 300 u: not lethal, no pit shove.
    /// </summary>
    [Fact]
    public void APushAlongAPitsRimIsNotLethal()
        => Assert.Equal(0L, RimShoves(ByTheRim - new AiVector(120f, 0f, 0f)));

    /// <summary>
    /// The push goes along the yaw from the Pyro to the Heavy, not the view's (stock's pitch control off): a Pyro on the rim's line
    /// looking 25 degrees towards the pit, the Heavy still in the blast's cone, pushes him along the rim.
    /// </summary>
    [Fact]
    public void APushAlongTheRimGoesToTheTargetNotWhereTheViewPoints()
        => Assert.Equal(0L, RimShoves(ByTheRim - new AiVector(120f, 0f, 0f), lookAside: -25f));

    /// <summary>
    /// His own run rides the push (stock adds the force to his velocity): a Heavy running at the pit at 230 u/s, 40 u from its
    /// rim, pushed along the rim, goes over it in the 0.33 s he flies (review r5pyr: no fact held the carried velocity).
    /// </summary>
    [Fact]
    public void AHeavyRunningAtThePitPushedAlongTheRimGoesOver()
        => Assert.True(RimShoves(ByTheRim - new AiVector(120f, 0f, 0f), velocity: new AiVector(0f, -230f, 0f)) > 0);

    /// <summary>A push square over the rim (the Pyro 120 u from the Heavy on the floor's side) flies him into the pit: the lethal shove.</summary>
    [Fact]
    public void APushSquareOverAPitsRimIsLethal()
        => Assert.True(RimShoves(ByTheRim + new AiVector(0f, 120f, 0f)) > 0);

    /// <summary>
    /// The push's way is stock's yaw from the Pyro to the target: a Pyro 120 u behind and 60 u in from the Heavy pushes him
    /// along a line 27 degrees off the rim, over it within 80 u, into the pit; flat along the rim's line he is not.
    /// </summary>
    [Fact]
    public void APushAtAnAngleToTheRimTakesHimOverIt()
        => Assert.True(RimShoves(ByTheRim + new AiVector(-120f, 60f, 0f)) > 0);

    /// <summary>
    /// A death pit beneath a solid floor (a hurt zone 300 u under a lower storey the body lands on) is no pit: the landing
    /// floor stops him first (review r3pyr, question 6's base-code note), so the push is a fall shove.
    /// </summary>
    [Fact]
    public void AHurtZoneUnderASolidLowerFloorIsNoPit()
    {
        TeamZone[] under = [new TeamZone(0, ZoneKind.Hurt, new AiVector(2240f, 0f, -1300f), new AiVector(4000f, 512f, -900f))];
        (long env, long fall, _) = Over(Strips((0f, 2240f, 0f), (2256f, 4000f, -600f)), under);
        Assert.Equal((0L, true), (env, fall > 0));
    }

    /// <summary>A level the decider is handed through its jump advisor: its free space only.</summary>
    private sealed class LevelJumps(VoxelColumns columns) : IJumpAdvisor
    {
        public JumpPlan? Advise(in JumpStretchAsk ask) => null;

        public VoxelColumns? Columns => columns;
    }

    /// <summary>
    /// The field's free space in 16 u columns over x 0-4000, y 0-512: each column's one span from <paramref name="bottom"/> (its x)
    /// up to 2000, or none (solid) where it answers null.
    /// </summary>
    private static VoxelColumns Space(Func<float, float?> bottom)
        => VoxelColumns.Of(0f, 0f, 16f, 250, 32, (x, _) => bottom(x * 16f + 8f) is { } b ? [new FreeSpan(b, 2000f)] : []);

    /// <summary>A kill trigger under the whole field, the world's floor 400 u over it: x -1000-5000, y -1000-1500, z -1500 to -400.</summary>
    private static readonly TeamZone[] KillPlane = [new TeamZone(0, ZoneKind.Hurt, new AiVector(-1000f, -1000f, -1500f), new AiVector(5000f, 1500f, -400f))];

    /// <summary>Ten decides of a sure Pyro 120 u behind a Heavy whose floor ends 70 u behind him, over <see cref="KillPlane"/>, in <paramref name="space"/>; its env and fall shoves.</summary>
    private static (long Env, long Fall) OverTheKillPlane(VoxelColumns? space)
    {
        var f = new TFField(seed: SeedOf(TFPyroClass.Stock), weapons: Weapons, tune: Sure, floor: Strips((0f, 2240f, 0f)), zones: KillPlane,
                            jumps: space is null ? null : new LevelJumps(space)) { Hud = Kit() };
        ActorFacts heavy = Drawn(Enemy, HeavyAt, TFField.Blue);
        for (int n = 0; n < 10; n++)
            f.StepDrawn(Pyro(PyroAt), TFField.Ctf(), heavy);
        return (Counter(f, "pyro.env_shoves"), Counter(f, "pyro.fall_shoves"));
    }

    /// <summary>
    /// Behind a wall over a kill trigger under the world (cp_mossrock's), the level's free space says solid: no pit, no shove. The
    /// graph alone cannot tell the wall from a pit's edge and reads it lethal.
    /// </summary>
    [Fact]
    public void AWallOverAKillTriggerUnderTheWorldIsNoPitWhereTheFreeSpaceIsKnown()
    {
        VoxelColumns walled = Space(x => x < 2240f ? 0f : null);
        Assert.Equal(((0L, 0L), true), (OverTheKillPlane(walled), OverTheKillPlane(null).Env > 0));
    }

    /// <summary>Past the edge, free air down into the kill trigger is a pit: the lethal shove.</summary>
    [Fact]
    public void FreeAirDownIntoAKillTriggerIsAPit()
        => Assert.True(OverTheKillPlane(Space(x => x < 2240f ? 0f : -1500f)).Env > 0);

    /// <summary>Past the edge, free air over a slope the graph has no cell on, 100 u down: the body lands on it, no pit and no fall.</summary>
    [Fact]
    public void ASlopeWithNoCellsOverAKillTriggerIsNoPit()
        => Assert.Equal((0L, 0L), OverTheKillPlane(Space(x => x < 2240f ? 0f : -100f)));

    /// <summary>
    /// Past the edge the body flies over a ledge 200 u down and meets a wall 40 u on: it stops against it and lands on the ledge,
    /// not over the wall into the pit beyond it.
    /// </summary>
    [Fact]
    public void AWallPastTheEdgeStopsTheBodyShortOfThePitBeyond()
        => Assert.Equal((0L, 0L), OverTheKillPlane(Space(x => x < 2240f ? 0f : x < 2280f ? -200f : x < 2300f ? null : -1500f)));

    /// <summary>
    /// A floor at the Heavy's height 16 u past his floor's edge with no edge to it is behind a wall too thin for the free space's
    /// 16 u columns: the body stops there, and the pit past that floor is not reached.
    /// </summary>
    [Fact]
    public void AFloorAtHisHeightPastTheEdgeIsBehindAThinWall()
    {
        var f = new TFField(seed: SeedOf(TFPyroClass.Stock), weapons: Weapons, tune: Sure, floor: Strips((0f, 2240f, 0f), (2256f, 2300f, 0f)), zones: KillPlane,
                            jumps: new LevelJumps(Space(x => x < 2300f ? 0f : -1500f))) { Hud = Kit() };
        ActorFacts heavy = Drawn(Enemy, HeavyAt, TFField.Blue);
        for (int n = 0; n < 10; n++)
            f.StepDrawn(Pyro(PyroAt), TFField.Ctf(), heavy);
        Assert.Equal(0L, Counter(f, "pyro.env_shoves"));
    }

    /// <summary>
    /// A railing 32 u high at the rim, a kill trigger past it: an airborne body steps up nothing, so it stops against the
    /// railing and falls back on the rim (review r5pyr, finding 2).
    /// </summary>
    [Fact]
    public void ARailingAtTheRimStopsTheBody()
    {
        var f = new TFField(seed: SeedOf(TFPyroClass.Stock), weapons: Weapons, tune: Sure, floor: Strips((0f, 2224f, 0f)), zones: KillPlane,
                            jumps: new LevelJumps(Space(x => x < 2224f ? 0f : x < 2240f ? 32f : -1500f))) { Hud = Kit() };
        ActorFacts heavy = Drawn(Enemy, HeavyAt, TFField.Blue);
        for (int n = 0; n < 10; n++)
            f.StepDrawn(Pyro(PyroAt), TFField.Ctf(), heavy);
        Assert.Equal(0L, Counter(f, "pyro.env_shoves"));
    }

    /// <summary>
    /// A railing 20 u high at the rim (review r5pyr2, finding 5): the body leaves level at 592 u/s and 100 u/s up and is 5.8 u up
    /// at the rail, under a step's 18 u from the rail's top. The rail's column rises 20 u from the rim's, more than a walkable
    /// slope rises in a column, so it is a kerb, and an airborne body stops against it and falls back on the rim.
    /// </summary>
    [Fact]
    public void ALowRailingAtTheRimStopsTheAirborneBody()
    {
        var f = new TFField(seed: SeedOf(TFPyroClass.Stock), weapons: Weapons, tune: Sure, floor: Strips((0f, 2224f, 0f)), zones: KillPlane,
                            jumps: new LevelJumps(Space(x => x < 2224f ? 0f : x < 2240f ? 20f : -1500f))) { Hud = Kit() };
        ActorFacts heavy = Drawn(Enemy, HeavyAt, TFField.Blue);
        for (int n = 0; n < 10; n++)
            f.StepDrawn(Pyro(PyroAt), TFField.Ctf(), heavy);
        Assert.Equal(0L, Counter(f, "pyro.env_shoves"));
    }

    /// <summary>
    /// Past the rim a 45-degree slope, each 16 u column's floor (its highest solid) 16 u over the last one's, under a hurt zone from
    /// 48 u on: the low body meets the slope's first column 16 u over the rim's, a rise a walkable slope makes, so it is no wall,
    /// and the body goes on up the slope into the zone (a few units' tolerance there would stop it at the rim).
    /// </summary>
    [Fact]
    public void AWalkableSlopePastTheRimIsNoWallToTheAirborneBody()
    {
        TeamZone[] hurt = [new TeamZone(0, ZoneKind.Hurt, new AiVector(2272f, -1000f, -100f), new AiVector(2600f, 1500f, 600f))];
        var f = new TFField(seed: SeedOf(TFPyroClass.Stock), weapons: Weapons, tune: Sure, floor: Strips((0f, 2224f, 0f)), zones: hurt,
                            jumps: new LevelJumps(Space(x => x < 2224f ? 0f : (MathF.Floor((x - 2224f) / 16f) + 1f) * 16f))) { Hud = Kit() };
        ActorFacts heavy = Drawn(Enemy, HeavyAt, TFField.Blue);
        for (int n = 0; n < 10; n++)
            f.StepDrawn(Pyro(PyroAt), TFField.Ctf(), heavy);
        Assert.True(Counter(f, "pyro.env_shoves") > 0);
    }

    /// <summary>
    /// Past the rim column floors rising 17 u a column, as a walkable slope's 16.3 u reads once each floor is rounded up to the
    /// unit, under the same hurt zone: no wall, the body goes on up into the zone (review r5-cls finding 16: 17 is over 16.3
    /// without the unit's slack).
    /// </summary>
    [Fact]
    public void ASlopeWhoseFloorsRoundUpIsNoWallToTheAirborneBody()
    {
        TeamZone[] hurt = [new TeamZone(0, ZoneKind.Hurt, new AiVector(2272f, -1000f, -100f), new AiVector(2600f, 1500f, 600f))];
        var f = new TFField(seed: SeedOf(TFPyroClass.Stock), weapons: Weapons, tune: Sure, floor: Strips((0f, 2224f, 0f)), zones: hurt,
                            jumps: new LevelJumps(Space(x => x < 2224f ? 0f : (MathF.Floor((x - 2224f) / 16f) + 1f) * 17f))) { Hud = Kit() };
        ActorFacts heavy = Drawn(Enemy, HeavyAt, TFField.Blue);
        for (int n = 0; n < 10; n++)
            f.StepDrawn(Pyro(PyroAt), TFField.Ctf(), heavy);
        Assert.True(Counter(f, "pyro.env_shoves") > 0);
    }

    /// <summary>
    /// Past the edge a roof 100 u down over a room whose floor cell is 600 u down: the body lands on the roof, no fall shove
    /// (review r5pyr, finding 4: the floor over open air is the higher of the cell below and the solid).
    /// </summary>
    [Fact]
    public void ARoofOverALowerRoomIsLandedOn()
    {
        var f = new TFField(seed: SeedOf(TFPyroClass.Stock), weapons: Weapons, tune: Sure, floor: Strips((0f, 2240f, 0f), (2256f, 4000f, -600f)),
                            jumps: new LevelJumps(Space(x => x < 2240f ? 0f : -100f))) { Hud = Kit() };
        ActorFacts heavy = Drawn(Enemy, HeavyAt, TFField.Blue);
        for (int n = 0; n < 10; n++)
            f.StepDrawn(Pyro(PyroAt), TFField.Ctf(), heavy);
        Assert.Equal((0L, 0L), (Counter(f, "pyro.env_shoves"), Counter(f, "pyro.fall_shoves")));
    }

    /// <summary>
    /// The push takes the view's pitch at the press (review r5pyr, finding 5): a level Pyro looking 45 degrees down, the Heavy
    /// 120 u off still in the blast's cone, lobs him about 450 u, so an edge 400 u behind him is pushed over; the pitch to his
    /// body (13 degrees) carries him about 300 u.
    /// </summary>
    [Fact]
    public void TheViewsPitchAtThePressIsThePushs()
    {
        var f = new TFField(seed: SeedOf(TFPyroClass.Stock), weapons: Weapons, tune: Sure, floor: Strips((0f, 2570f, 0f), (2586f, 4000f, -600f))) { Hud = Kit() };
        ActorFacts heavy = Drawn(Enemy, HeavyAt, TFField.Blue);
        for (int n = 0; n < 10; n++)
            f.StepDrawn(Pyro(PyroAt) with { Eye = new AiAngles(45f, 0f, 0f) }, TFField.Ctf(), heavy);
        Assert.True(Counter(f, "pyro.fall_shoves") > 0);
    }

    /// <summary>Ten decides of a sure Pyro at <see cref="PyroAt"/> with view <paramref name="view"/> and kit <paramref name="kit"/>, a Heavy as given, over <paramref name="floor"/>; its fall shoves.</summary>
    private static long FallShoves(NavGraph floor, ActorFacts heavy, AiAngles view = default, TFHud? kit = null)
    {
        var f = new TFField(seed: SeedOf(TFPyroClass.Stock), weapons: Weapons, tune: Sure, floor: floor) { Hud = kit ?? Kit() };
        for (int n = 0; n < 10; n++)
            f.StepDrawn(Pyro(PyroAt) with { Eye = view }, TFField.Ctf(), heavy);
        return Counter(f, "pyro.fall_shoves");
    }

    /// <summary>
    /// The press waits for him in the blast's cone as the game retests it, which the flamethrower's mult_airblast_cone_scale
    /// widens (tf_weapon_flamethrower.cpp:1682-1690): a Heavy 45 degrees off the view, by a ledge, is pressed with 1.5 on the
    /// half-angle (52.5 degrees) and never at stock's 35.
    /// </summary>
    [Fact]
    public void TheFlamethrowersConeScaleWidensThePress()
    {
        NavGraph ledge = Strips((0f, 2240f, 0f), (2256f, 4000f, -600f));
        ActorFacts heavy = Drawn(Enemy, HeavyAt, TFField.Blue);
        TFHud wide = Kit(Item(TFLoadoutSlot.Primary, 21, TFPyroClass.FlamethrowerClass, Flamer, new TFOwnKitAttribute("mult_airblast_cone_scale", 1.5f)));
        var aside = new AiAngles(0f, 45f, 0f);
        Assert.Equal((true, 0L), (FallShoves(ledge, heavy, aside, wide) > 0, FallShoves(ledge, heavy, aside)));
    }

    /// <summary>
    /// A body in the air is not mirrored off the floor (stock mirrors only a grounded target's push, :1465-1505): a Heavy falling
    /// at 300 u/s 60 u over the floor, pushed flat from a level view, lands at once and slides about 290 u; mirrored, he would
    /// leave at 300 u/s up and fly 550 u. An edge 400 u behind him is no shove.
    /// </summary>
    [Fact]
    public void AFallingTargetIsNotMirroredOffTheFloor()
        => Assert.Equal(0L, FallShoves(Strips((0f, 2570f, 0f), (2586f, 4000f, -600f)),
                                       Drawn(Enemy, HeavyAt + new AiVector(0f, 0f, 60f), TFField.Blue, velocity: new AiVector(0f, 0f, -300f))));

    /// <summary>A body rising at 300 u/s 60 u over the floor keeps his lift (no ground minimum taken from the push): he flies about 550 u, over an edge 400 u behind him.</summary>
    [Fact]
    public void ARisingTargetKeepsHisLift()
        => Assert.True(FallShoves(Strips((0f, 2570f, 0f), (2586f, 4000f, -600f)),
                                  Drawn(Enemy, HeavyAt + new AiVector(0f, 0f, 60f), TFField.Blue, velocity: new AiVector(0f, 0f, 300f))) > 0);

    /// <summary>
    /// A body slower than the restick speed regains his footing where he lands (tf_movement_lost_footing_restick 50,
    /// tf_gamemovement.cpp:2407-2416): a Heavy backing away at 45 u/s, pushed with a tenth of the power (the push all goes into
    /// the ground's lift), stops where he lands, short of an edge 15 u behind him; at 60 u/s he slides on over it.
    /// </summary>
    [Fact]
    public void ABodyUnderTheRestickSpeedStopsWhereItLands()
    {
        NavGraph edge = Strips((0f, 2185f, 0f), (2201f, 4000f, -600f));
        TFHud weak = Kit(Item(TFLoadoutSlot.Primary, 21, TFPyroClass.FlamethrowerClass, Flamer, new TFOwnKitAttribute("airblast_pushback_scale", 0.1f)));
        long slow = FallShoves(edge, Drawn(Enemy, HeavyAt, TFField.Blue, velocity: new AiVector(45f, 0f, 0f)), kit: weak);
        long quick = FallShoves(edge, Drawn(Enemy, HeavyAt, TFField.Blue, velocity: new AiVector(60f, 0f, 0f)), kit: weak);
        Assert.Equal((0L, true), (slow, quick > 0));
    }

    private static ThingFacts Rocket(AiVector at, AiVector velocity) => new(950, ThingKind.Projectile, (int)TFThingType.Rocket, at, velocity, TFField.Blue, 0);

    /// <summary>
    /// A Direct Hit rocket (1,980 u/s) fired at the Pyro from 800 u: decides 0.09 s apart see it at 800, 622, 444, 266 and
    /// 88 u. The blast is pressed while it is still over 200 u out (it will be inside the sphere at the press), not at 88 u,
    /// where it would already be on the bot.
    /// </summary>
    [Fact]
    public void ARocketFiredFrom800UnitsIsReflectedOnTime()
    {
        float? pressedAt = null;
        TFField f = Field(Sure);
        float speed = 1980f, step = speed * DecideSchedule.Period * 0.015f;
        for (int n = 0; n < 5 && pressedAt is null; n++)
        {
            float x = 800f - step * n;
            IntentCommand i = f.StepSeeing(Pyro(Mid), TFField.Ctf(), [Rocket(Eye + new AiVector(x, 0f, 0f), new AiVector(-speed, 0f, 0f))]);
            if (Ability(f, in i) == TFPyroClass.Airblast)
                pressedAt = x;
        }

        Assert.NotNull(pressedAt);
        Assert.True(pressedAt > 200f, $"pressed at {pressedAt} u");
    }

    /// <summary>A rocket flying past 300 u to the bot's side is not turned to nor blasted.</summary>
    [Fact]
    public void ARocketAimedElsewhereIsNotChased()
    {
        TFField f = Field(Sure);
        for (int n = 0; n < 5; n++)
        {
            IntentCommand i = f.StepSeeing(Pyro(Mid), TFField.Ctf(), [Rocket(Eye + new AiVector(500f - 99f * n, 300f, 0f), new AiVector(-1100f, 0f, 0f))]);
            Assert.NotEqual(LookKind.Point, i.Look.Kind);
            Assert.NotEqual(TFPyroClass.Airblast, Ability(f, in i));
        }
    }

    /// <summary>A bot whose reflect chance is 0 (stock's Easy) predicts nothing: the same Direct Hit rocket is never blasted.</summary>
    [Fact]
    public void TheReflectChanceStillGatesThePrediction()
    {
        TFField f = Field(Never);
        float speed = 1980f, step = speed * DecideSchedule.Period * 0.015f;
        for (int n = 0; n < 5; n++)
        {
            IntentCommand i = f.StepSeeing(Pyro(Mid), TFField.Ctf(), [Rocket(Eye + new AiVector(800f - step * n, 0f, 0f), new AiVector(-speed, 0f, 0f))]);
            Assert.NotEqual(TFPyroClass.Airblast, Ability(f, in i));
        }
    }
}
