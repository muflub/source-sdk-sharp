using SourceSharp.Abi;
using SourceSharp.Ai.Server;
using SourceSharp.Ai.Tests.Nav;
using SourceSharp.Ai.TF2.Jump;
using TF2.Shared;
using TF2.Shared.Movement;
using Xunit;
using static SourceSharp.Ai.Tests.Jump.JumpRig;

namespace SourceSharp.Ai.Tests.Jump;

/// <summary>
/// The Demoman's sticky jump on routes (round 2's S3, wave 5's Demoman lane): the pilot's detonation on the jump's command,
/// the sticky search (standing only, the trigger an arm's time and a margin before the jump), a sticky recipe the search
/// finds onto a ledge and the simulator lands, the links' cache file of its own, and the sticky program's run (the second
/// trigger with the jump, at the Demoman's run speed). The script's numbers are the shipped tf_weapon_pipebomblauncher's.
/// </summary>
public class JumpStickyLinkTests
{
    private static readonly JumpLauncher Sticky = JumpLauncher.Sticky(120f, 146f, 0.6f);

    private const int Attack2 = GameMovement.InAttack2, JumpKey = GameMovement.InJump;

    /// <summary>The second trigger goes with the jump's own command and no other.</summary>
    [Fact]
    public void TheDetonationGoesWithTheJumpsCommandOnly()
    {
        var jump = new JumpCommand(Vector.Zero, 0f, 0f, 0f, JumpKey | GameMovement.InDuck);
        var stand = new JumpCommand(Vector.Zero, 0f, 0f, 0f, GameMovement.InAttack);
        Assert.Equal(JumpKey | GameMovement.InDuck | Attack2, JumpPilot.Detonating(jump).Buttons);
        Assert.Equal(GameMovement.InAttack, JumpPilot.Detonating(stand).Buttons);
    }

    /// <summary>
    /// The sticky search tries the standing family only, its trigger the arm's 55 commands, the trigger's hold, the trials'
    /// jitter, a refinement step and the margin before the jump (62 at 0.015 s); no run-up, no second shot.
    /// </summary>
    [Fact]
    public void TheStickySearchStandsAndLaysTheStickyAnArmsTimeBeforeTheJump()
    {
        JumpSearchSettings s = JumpSearchSettings.ForSticky(Sticky, TickSeconds);
        int before = Sticky.ArmCommands(TickSeconds) + JumpPilot.TriggerCommands + s.ShotJitter + 1 + JumpSearchSettings.StickyArmMargin;
        Assert.Equal((55, 62), (Sticky.ArmCommands(TickSeconds), before));
        Assert.Equal((0f, -before, -before, 4), (s.Up.RunUp, s.Up.DelayFrom, s.Up.DelayTo, s.Up.Pitches * s.Up.Delays));
        Assert.Equal((0, 0, 0, 0, 0), (s.Forward.Pitches, s.Double.Pitches, s.WallFirst.Pitches, s.DoubleMaxFlights, s.WallMaxFlights));
    }

    /// <summary>
    /// Onto a 96 u ledge from 160 u before its edge: the sticky search finds a recipe whose trigger comes 62 commands before
    /// the jump, flown again it rests on the ledge, and its blast cost the Demoman something; the control: the same recipe with
    /// the trigger a command before the jump (the sticky not armed) never leaves the floor.
    /// </summary>
    [Fact]
    public void AStickyJumpFoundOntoALedgeLandsThere()
    {
        const float Height = 96f;
        VoxelColumns ledge = LedgeField(Height);
        var flier = new JumpFlier(Sims().Create(ledge, Sticky, TickSeconds, TFClass.Demoman), JumpPilotLimits.Of(TFViewVectors.Params, Classes()[TFClass.Demoman].MaxSpeed, TickSeconds, 360f));
        var search = new JumpSearch(flier, new NoJumpWalk(), JumpSearchSettings.ForSticky(Sticky, TickSeconds));
        JumpAsk ask = OntoTheLedge(Height, families: JumpFamilies.Up);
        JumpSearchResult result = search.Find(ask);
        Assert.True(result.Found is not null, $"nothing found in {result.Flights} flights");
        JumpFound found = result.Found!.Value;
        Assert.True(found.Recipe.ShotDelay <= -60, $"the trigger {found.Recipe.ShotDelay} commands from the jump");
        JumpOutcome again = search.Fly(found.Recipe);
        Assert.True(again.Flew && again.OnGround, $"flew {again.Flew}, on the ground {again.OnGround}");
        Assert.Equal(Height, again.Rest.Z, 0);
        Assert.True(again.BlastDamage > 0f, "its own blast");
        JumpOutcome unarmed = search.Fly(found.Recipe with { ShotDelay = -1 });
        Assert.True(unarmed.Rest.Z < 1f && unarmed.BlastDamage == 0f, $"the control rests at {unarmed.Rest}, blast {unarmed.BlastDamage}");
    }

    /// <summary>The sticky links' cache file is named apart from the rocket's, so neither pass overwrites the other's.</summary>
    [Fact]
    public void TheStickyLinksCacheIsAFileOfItsOwn()
        => Assert.Equal(($"blast{JumpLinkCache.Revision}", $"sticky{JumpLinkCache.Revision}"), (new JumpLinkCache().Suffix, new JumpLinkCache(kind: "sticky").Suffix));

    /// <summary>A book holding one link whose standing plan lays its sticky 62 commands before the jump.</summary>
    private static (JumpBook Book, JumpPlan Plan) StickyBook()
    {
        var (g, ids) = Grids.Parse("..... .....");
        NavLinks links = NavLinks.Build(g, [new NavLink(ids[4, 0], ids[6, 0], NavLinkKind.Blast, 1f, 40f, 1f, 0)], new NavLinkCosts { RunSpeed = 280f });
        var recipe = new JumpRecipe(new Vector(144f, 16f, VoxelMoveWorld.DistEpsilon), new Vector(240f, 16f, 96f), 0f, 89f, 180f, -62, Ducked: true);
        var plan = new JumpPlan(recipe, new AiVector(400f, 16f, 96f), 0f, 1.5f, 0.6f, 4f, 40f, 1f, recipe.Landing, 120f) { Id = NavLinks.Argument(0), StartsStanding = true };
        var book = new JumpBook(new JumpBookSettings());
        book.SetLinks(links, [plan]);
        return (book, plan);
    }

    /// <summary>The buttons a program's run sends, standing still on the takeoff with the view on the shot, until it ends.</summary>
    private static (List<int> Buttons, RocketJumpProgram.Run Run) Stand(bool detonates, TFClass runner)
    {
        var (book, plan) = StickyBook();
        var program = new RocketJumpProgram(book, Classes(), static _ => { }, runner: runner, detonates: detonates);
        var motion = new MotionParams(100f, 900f, 5f, 60f);
        var at = new AiVector(plan.Recipe.Takeoff.X, plan.Recipe.Takeoff.Y, plan.Recipe.Takeoff.Z);
        var view = new AiAngles(plan.Recipe.ShotView.X, plan.Recipe.ShotView.Y, 0f);
        var run = Assert.IsType<RocketJumpProgram.Run>(program.Begin(plan.Id, new AbilityBody(at, default, view, true), MotionEnvelope.Clamp(motion), TickSeconds));
        var buttons = new List<int>();
        for (int i = 0; i < 120; i++)
        {
            AbilityCommand c = run.Step(new AbilityBody(at, default, view, true));
            if (c.Over)
                break;
            buttons.Add(c.Buttons);
        }

        return (buttons, run);
    }

    /// <summary>
    /// The sticky program sends the second trigger on the jump's command, 62 after its trigger's first, and on no other; the
    /// rocket program's run of the same plan sends none.
    /// </summary>
    [Fact]
    public void TheStickyProgramDetonatesWithTheJump()
    {
        (List<int> sticky, _) = Stand(detonates: true, TFClass.Demoman);
        int trigger = sticky.FindIndex(b => (b & GameMovement.InAttack) != 0), jump = sticky.FindIndex(b => (b & JumpKey) != 0);
        Assert.True(trigger >= 0 && jump >= 0, $"trigger {trigger}, jump {jump}");
        Assert.Equal(62, jump - trigger);
        Assert.Equal([jump], sticky.Select((b, i) => (b, i)).Where(x => (x.b & Attack2) != 0).Select(x => x.i));
        (List<int> rocket, _) = Stand(detonates: false, TFClass.Soldier);
        Assert.DoesNotContain(rocket, b => (b & Attack2) != 0);
        Assert.Contains(rocket, b => (b & JumpKey) != 0);
    }

    /// <summary>The sticky program flies at the Demoman's run speed, the rocket's at the Soldier's.</summary>
    [Fact]
    public void TheStickyProgramRunsAtTheDemomansSpeed()
    {
        Assert.Equal(Classes()[TFClass.Demoman].MaxSpeed, Stand(detonates: true, TFClass.Demoman).Run.Limits.RunSpeed);
        Assert.Equal(Classes()[TFClass.Soldier].MaxSpeed, Stand(detonates: false, TFClass.Soldier).Run.Limits.RunSpeed);
        Assert.NotEqual(Classes()[TFClass.Demoman].MaxSpeed, Classes()[TFClass.Soldier].MaxSpeed);
    }

    /// <summary>The sticky jump's simulated body runs as a Demoman (280 u/s), the rocket's as a Soldier (240).</summary>
    [Fact]
    public void TheStickySimulatorRunsADemomansBody()
    {
        float Speed(TFClass body)
        {
            JumpFlight walk = Sims().Create(Field(), Sticky, TickSeconds, body).Fly(new JumpStart(OnTheField(), Vector.Zero, Vector.Zero, false, true), Hold(120, 0, 0f, 0f, 450f));
            Vector v = walk.Track[^1].Velocity;
            return MathF.Sqrt((v.X * v.X) + (v.Y * v.Y));
        }

        Assert.Equal(280f, Speed(TFClass.Demoman), 0.01f);
        Assert.Equal(240f, Speed(TFClass.Soldier), 0.01f);
    }
}
