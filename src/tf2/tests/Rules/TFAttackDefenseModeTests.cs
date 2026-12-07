using SourceSharp.Abi;
using SourceSharp.Shared;

using TF2.Server.Entities;
using TF2.Server.Modes;
using TF2.Server.Rules;
using TF2.Shared;
using TF2.Tests.Buildings;
using TF2.Tests.Entities;
using TF2.Tests.Modes;

using Xunit;

namespace TF2.Tests.Rules;

/// <summary>
/// Stock's <c>CTFGameRules::IsAttackDefenseMode</c> (tf_gamerules.cpp:2772-2779; reviews P2, Q1, Q2): no multiple trains, and
/// payload or a first master playing mini-rounds or switching teams; each answer sets the replicated
/// <c>tf_attack_defend_map</c> a client (and the bots' HUD) reads.
/// </summary>
public sealed class TFAttackDefenseModeTests
{
    /// <summary>The expression, every arm: payload, payload with two trains, mini-rounds, switch_teams, neither, all with trains.</summary>
    [Theory]
    [InlineData(TFGameType.Escort, false, false, false, true)]
    [InlineData(TFGameType.Escort, true, false, false, false)]
    [InlineData(TFGameType.Cp, false, true, false, true)]
    [InlineData(TFGameType.Cp, false, false, true, true)]
    [InlineData(TFGameType.Cp, false, false, false, false)]
    [InlineData(TFGameType.Cp, true, true, true, false)]
    public void TheAnswerIsStocks(TFGameType type, bool trains, bool miniRounds, bool switchTeams, bool answer)
        => Assert.Equal(answer, TFAttackDefenseMode.Of(type, trains, miniRounds, switchTeams));

    /// <summary>A payload level with one train, no master: attack/defend, and the convar holds 1.</summary>
    [Fact]
    public void APayloadLevelIsAttackDefense()
        => Assert.Equal((true, true), Asked(tf => tf.Payload, _ => { }));

    /// <summary>A payload level with a tf_logic_multiple_escort (two trains): not attack/defend.</summary>
    [Fact]
    public void APayloadLevelWithTwoTrainsIsNot()
        => Assert.Equal((false, false), Asked(tf =>
        {
            tf.Engine.Returns("Entities.FindAllByClassname", new[] { new EntityHandle(0x0500) });
            tf.Payload.SetupRound(0f);
            return tf.Payload;
        }, _ => { }));

    /// <summary>A control point level whose first master switches teams on a round's win (the <c>switch_teams</c> keyvalue): attack/defend.</summary>
    [Fact]
    public void AMasterThatSwitchesTeamsIsAttackDefense()
        => Assert.Equal((true, true), Asked(tf => tf.Cp, rig => rig.Master(("switch_teams", "1"))));

    /// <summary>A control point level whose master plays mini-rounds: attack/defend.</summary>
    [Fact]
    public void AMasterPlayingMiniRoundsIsAttackDefense()
        => Assert.Equal((true, true), Asked(tf => tf.Cp, rig =>
        {
            rig.Point("cp_a", 0, TFTeam.Red);
            rig.Spawn<TeamControlPointRound>(TeamControlPointRound.MapClass, ("targetname", "round_1"), ("cpr_cp_names", "cp_a"));
            rig.Master();
        }));

    /// <summary>A control point level with a plain master, and a level with no mode and no master: neither is.</summary>
    [Fact]
    public void APlainMasterOrNothingIsNot()
        => Assert.Equal(((false, false), (false, false)), (Asked(tf => tf.Cp, rig => rig.Master()), Asked(_ => null, _ => { })));

    /// <summary>A round's start sets the convar: before it the declared 0, after it 1 on a payload level.</summary>
    [Fact]
    public void ARoundsStartSetsTheConVar()
    {
        var tf = new TFModeRig();
        var map = Stored();
        var rules = new TFAttackDefenseMode(new ModeSlot { Current = tf.Payload }, new ObjectiveRig().Entities, map);
        bool before = map.Value;
        rules.OnRoundStart(new TeamplayRoundStartArgs(false));
        Assert.Equal((false, true), (before, map.Value));
    }

    /// <summary>
    /// Review R2: the convar outlives a level, so a level's init sets it false before any bot can read the last level's
    /// answer; the level's first round sets it again. Reached as the lifecycle driver finds it.
    /// </summary>
    [Fact]
    public void ALevelsInitClearsTheConVar()
    {
        var tf = new TFModeRig();
        var map = Stored();
        var rules = new TFAttackDefenseMode(new ModeSlot { Current = tf.Payload }, new ObjectiveRig().Entities, map);
        rules.OnRoundStart(new TeamplayRoundStartArgs(false));
        bool before = map.Value;
        var services = new ServiceContainer();
        services.AddInstance(typeof(TFAttackDefenseMode), rules);
        new SourceSharp.Server.LifecycleDriver(new RecordingLog(), services).LevelInitPreEntity("cp_gorge");
        Assert.Equal((true, false), (before, map.Value));
    }

    /// <summary>The answer and the convar after one ask, with the active mode and the map's objective entities as built.</summary>
    private static (bool Answer, bool ConVar) Asked(Func<TFModeRig, ITeamRoundMode?> mode, Action<ObjectiveRig> map)
    {
        var tf = new TFModeRig();
        var rig = new ObjectiveRig();
        map(rig);
        rig.StartRound();
        var convar = Stored();
        var rules = new TFAttackDefenseMode(new ModeSlot { Current = mode(tf) }, rig.Entities, convar);
        return (rules.IsAttackDefenseMode(), convar.Value);
    }

    /// <summary>The convar over a stored backend, so the rules' set is read back.</summary>
    private static TFAttackDefendMapConVar Stored() => new ConVarRegistry(new StoredConVarBackend()).Declare<TFAttackDefendMapConVar>();
}
