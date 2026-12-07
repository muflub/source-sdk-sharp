using SourceSharp.Ai.TF2.Trees;
using TF2.Shared;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

using static SourceSharp.Ai.Tests.TF2.TFSniperFixture;

/// <summary>
/// Review N4: stock's GetMyControlPoint carve-out (tf_bot.cpp:1988-1996): an Engineer or a Sniper not on the attacking
/// team defends a point first, even with one to capture; the Sniper's lurk is about that point (tf_bot_sniper_lurk.cpp:469).
/// </summary>
public sealed class TFSniperDefendTests
{
    private const int Red = TFField.Red, Blue = TFField.Blue;

    /// <summary>
    /// Red's Sniper on a level with A to capture and its own B the enemy may take watches B: its spot is nearer B than the
    /// spot it takes when B is locked and it watches A (review P5: the spot, not only the counter).
    /// </summary>
    [Fact]
    public void ASniperNotOnOffenseWatchesAnOwnPointTheEnemyMayTake()
    {
        TFField f = Field(mates: [3]);
        Walk(f, 3, _ => Points(Blue, 1 << Red, ObjectiveState.Open, Red, 1 << Blue, ObjectiveState.Open), new AiVector(600f, 256f, 0f));
        TFField g = Field(mates: [3]);
        Walk(g, 3, _ => Points(Blue, 1 << Red, ObjectiveState.Open, Red, 0, ObjectiveState.Locked), new AiVector(600f, 256f, 0f));
        AiVector defending = f.Decider.Doing.Goal, attacking = g.Decider.Doing.Goal;
        Assert.True(Counter(f, "sniper.defend_watches") > 0);
        Assert.True(defending.DistanceTo(PointB) < attacking.DistanceTo(PointB), $"defending at {defending}, attacking at {attacking}");
    }

    /// <summary>The control: no own point the enemy may take (B locked), no defence: it watches the point in play.</summary>
    [Fact]
    public void ASniperWithNoOwnPointInPlayWatchesThePointInPlay()
    {
        TFField f = Field(mates: [3]);
        Walk(f, 3, _ => Points(Blue, 1 << Red, ObjectiveState.Open, Red, 0, ObjectiveState.Locked), new AiVector(600f, 256f, 0f));
        Assert.Equal(0L, Counter(f, "sniper.defend_watches"));
    }

    /// <summary>stock's bOnOffense: blue on a level the rules' attack/defend meter marks; red, or no mark, is not.</summary>
    [Theory]
    [InlineData(Blue, 1f, true)]
    [InlineData(Red, 1f, false)]
    [InlineData(Blue, 0f, false)]
    public void OnOffenseIsBlueOnAnAttackDefendLevel(int team, float attackDefend, bool offense)
    {
        var f = new TFField(seed: 7, mates: [3], tune: p => p with { GlanceRate = 0f, ScoreNoise = 0f })
        {
            Hud = new SourceSharp.Ai.TF2.Senses.TFHud([], [new SourceSharp.Ai.TF2.Senses.TFMeter(SourceSharp.Ai.TF2.Senses.TFRulesMeters.AttackDefend, attackDefend)], []),
        };
        f.Step(TFField.Self(new AiVector(1000f, 256f, 0f), team: team), Points(Blue, 1 << Red, ObjectiveState.Open, Red, 1 << Blue, ObjectiveState.Open));
        Assert.Equal(offense, f.Decider.OnOffense);
    }

    /// <summary>
    /// Review Q1: blue's Sniper on an attack/defend level (the rules' meter at 1) is on offense, so its own A that red may take
    /// draws no defend watch (stock's bOnOffense skips the carve-out, tf_bot.cpp:1986-1996); the control, the meter at 0, watches A.
    /// </summary>
    [Fact]
    public void ABlueSniperOnOffenseWatchesNoOwnPoint()
    {
        Assert.Equal(0L, Watches(attackDefend: 1f));
        Assert.True(Watches(attackDefend: 0f) > 0);

        static long Watches(float attackDefend)
        {
            TFField f = Field();
            // Its mate on blue too (the field draws mates red): a points bot needs a teammate it knows.
            f.Memory.Apply(AiEvent.ActorTeam(f.Bot, new Tick(1), new ActorId(3, 1), Blue, 0));
            SourceSharp.Ai.TF2.Senses.TFHud kit = TFSniperPlayTests.Kit();
            var hud = new SourceSharp.Ai.TF2.Senses.TFHud(kit.Kit,
                [.. kit.Meters, new SourceSharp.Ai.TF2.Senses.TFMeter(SourceSharp.Ai.TF2.Senses.TFRulesMeters.AttackDefend, attackDefend)], kit.Mates);
            Walk(f, 3, _ => Points(Blue, 1 << Red, ObjectiveState.Open, Red, 1 << Blue, ObjectiveState.Open), new AiVector(600f, 256f, 0f),
                 hud: hud, team: Blue);
            return Counter(f, "sniper.defend_watches");
        }
    }

    /// <summary>
    /// Review Q2: the rules' meter is the replicated <c>tf_attack_defend_map</c> a client holds, and nothing else: 1 as the
    /// convar holds 1, 0 as it holds 0.
    /// </summary>
    [Theory]
    [InlineData("1", 1f)]
    [InlineData("0", 0f)]
    public void TheRulesMeterIsTheReplicatedConVar(string held, float meter)
    {
        var into = new List<SourceSharp.Ai.TF2.Senses.TFMeter>();
        new SourceSharp.Ai.TF2.Senses.TFRulesMeters(DeclaredConVars.Holding<TFAttackDefendMapConVar>(held))
            .Read(new SourceSharp.Abi.EntityHandle(0x0001_0003u), TFClass.Sniper, into);
        Assert.Equal(new SourceSharp.Ai.TF2.Senses.TFMeter(SourceSharp.Ai.TF2.Senses.TFRulesMeters.AttackDefend, meter), Assert.Single(into));
    }
}
