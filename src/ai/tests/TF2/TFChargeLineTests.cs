using SourceSharp.Ai.Server;
using SourceSharp.Ai.TF2.Trees;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// Round 2 §6's shared counter: any class steps out of a charging knight's line (TFDecider.ChargeLine.cs, read in every
/// class's decide by the reflexes). A Soldier, the general play, is the subject.
/// </summary>
public sealed class TFChargeLineTests
{
    private static readonly AiVector Mid = new(2048f, 256f, 0f);
    private static readonly ActorId Knight = new(5, 0x4000_0001);

    /// <summary>
    /// Ten decides of a Soldier at <see cref="Mid"/> with an enemy Demoman <paramref name="ahead"/> units off along -x,
    /// <paramref name="aside"/> across, facing +x (toward the Soldier's side), charging or not, of <paramref name="team"/>:
    /// the last decide's move, and whether any decide stepped out of the line.
    /// </summary>
    private static (MoveIntent Last, bool Stepped) Seen(bool charging, float ahead = 600f, float aside = 0f, int team = TFField.Blue)
    {
        var f = new TFField();
        var at = Mid - new AiVector(ahead, -aside, 0f);
        var knight = new ActorFacts(Knight, at, new AiVector(750f, 0f, 0f), 0, ActorActivity.None, 1f, team, (int)TFClass.Demoman,
                                    charging ? ActorConditions.Charging : ActorConditions.None, Facing: new AiAngles(0f, 0f, 0f));
        IntentCommand last = default;
        bool stepped = false;
        for (int n = 0; n < 10; n++)
        {
            last = f.StepDrawn(TFField.Self(Mid), null, knight);
            stepped |= f.Decider.Doing.Verdict == TFDecider.ChargeLineVerdict;
        }

        return (last.Move, stepped);
    }

    /// <summary>A charging enemy 600 u off with the bot on his line: the bot strafes across it (its way at right angles to his).</summary>
    [Fact]
    public void ABotOnAChargesLineStepsAcrossIt()
    {
        (MoveIntent move, bool stepped) = Seen(charging: true);
        Assert.True(stepped);
        Assert.Equal(MoveKind.Strafe, move.Kind);
        Assert.True(MathF.Abs(move.Direction.X) < 0.01f && MathF.Abs(move.Direction.Y) > 0.99f, $"way {move.Direction}");
    }

    /// <summary>The same enemy not charging, a charge whose line passes 300 u aside, and a charging teammate: no step.</summary>
    [Fact]
    public void NoStepOutOfALineTheBotIsNotIn()
        => Assert.Equal((false, false, false), (Seen(charging: false).Stepped, Seen(charging: true, aside: 300f).Stepped, Seen(charging: true, team: TFField.Red).Stepped));

    /// <summary>A charge seen this decide is not stepped from at once: the bot's reaction and its dodge's lateness come first.</summary>
    [Fact]
    public void TheStepWaitsForTheReaction()
    {
        var f = new TFField();
        var knight = new ActorFacts(Knight, Mid - new AiVector(600f, 0f, 0f), default, 0, ActorActivity.None, 1f, TFField.Blue, (int)TFClass.Demoman,
                                    ActorConditions.Charging);
        f.StepDrawn(TFField.Self(Mid), null, knight);
        Assert.NotEqual(TFDecider.ChargeLineVerdict, f.Decider.Doing.Verdict);
    }

    /// <summary>The steps out of a charge's line reach the harness's counters (shared.charge_sidesteps).</summary>
    [Fact]
    public void TheStepsAreCounted()
    {
        var f = new TFField();
        var knight = new ActorFacts(Knight, Mid - new AiVector(600f, 0f, 0f), default, 0, ActorActivity.None, 1f, TFField.Blue, (int)TFClass.Demoman,
                                    ActorConditions.Charging);
        for (int n = 0; n < 10; n++)
            f.StepDrawn(TFField.Self(Mid), null, knight);
        Assert.True(f.Decider.ClassCounters().Single(p => p.Key == "shared.charge_sidesteps").Value > 0);
    }
}
