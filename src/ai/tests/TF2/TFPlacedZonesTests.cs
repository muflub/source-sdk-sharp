using SourceSharp.Abi;
using SourceSharp.Ai.Server.Nav;
using SourceSharp.Ai.TF2.Knowledge;
using SourceSharp.Server;
using TF2.Server.Entities;
using TF2.Server.Entities.Rooms;
using Xunit;

namespace SourceSharp.Ai.Tests.TF2;

/// <summary>
/// The level's own zones as the bots read them live (<see cref="TFPlacedEntities.Read"/>, the only source of a TF2 map's
/// knowledge: a shipped lump is compressed): a <c>func_nobuild</c> and a <c>trigger_hurt</c> placed in the level come out
/// as their brushes with the keys <see cref="TFMapKnowledge"/> reads, so a no-build zone and a death pit exist in a game.
/// Before round 2 neither was read: <c>ZoneKind.Hurt</c> never existed live (Fable's review of the Engineer lane).
/// </summary>
public sealed class TFPlacedZonesTests
{
    private static readonly Vector At = new(100f, 200f, 0f), Mins = new(-64f, -64f, -32f), Maxs = new(64f, 64f, 32f);

    /// <summary>The directory holds <paramref name="placed"/> under its class; every other class is empty. Origins and bounds are fixed.</summary>
    private static MapEntities Read(params (string Class, ScriptedEntity Entity)[] placed) => Read(false, [], placed);

    /// <summary>
    /// <see cref="Read(ValueTuple{string, ScriptedEntity}[])"/>, every placement riding a parent when <paramref name="parented"/>, and
    /// <paramref name="filters"/> found by their names.
    /// </summary>
    private static MapEntities Read(bool parented, (string Name, FilterBase Filter)[] filters, params (string Class, ScriptedEntity Entity)[] placed)
    {
        IEntityDirectory directory = Senses.FakeEngine.Of<IEntityDirectory>((m, a) => m.Name switch
        {
            "OfClass" => placed.Where(p => p.Class == (string)a[0]!).Select(p => p.Entity).ToArray(),
            "FindByName" => filters.Where(f => f.Name == (string)a[0]!).Select(f => (ScriptedEntity)f.Filter).FirstOrDefault(),
            _ => throw Senses.FakeEngine.Unasked(m),
        });
        IEngineEntities entities = Senses.FakeEngine.Of<IEngineEntities>((m, _) => m.Name switch
        {
            "GetOrigin" => At,
            "GetBounds" => (Mins, Maxs),
            "GetName" => "",
            "GetParent" => parented ? new EntityHandle(7) : EntityHandle.None,
            _ => throw Senses.FakeEngine.Unasked(m),
        });
        return new TFPlacedEntities(directory, entities).Read();
    }

    private static TriggerHurt Hurt(float damage, bool startDisabled = false, string filter = "")
    {
        var hurt = new TriggerHurt(null!, null!, null!, null!);
        hurt.TriggerHurtVars.Damage = damage;
        hurt.Vars.StartDisabled = startDisabled;
        hurt.Vars.FilterName = filter;
        return hurt;
    }

    private static FilterActivatorTFTeam TeamFilter(int team, bool negated = false)
    {
        var filter = new FilterActivatorTFTeam(null!);
        filter.FilterActivatorTFTeamVars.TeamNum = team;
        filter.Vars.Negated = negated;
        return filter;
    }

    private static readonly TeamZone[] BlueOnly = [new TeamZone(3, ZoneKind.Hurt, new AiVector(36f, 136f, -32f), new AiVector(164f, 264f, 32f))];

    private static FuncNoBuild NoBuild(int team, bool allowSentry = false, bool allowTeleporters = false)
    {
        var area = new FuncNoBuild(null!, null!, null!);
        area.Vars.TeamNum = team;
        area.Vars.AllowSentry = allowSentry;
        area.Vars.AllowTeleporters = allowTeleporters;
        return area;
    }

    private static TeamZone[] Zones(MapEntities level)
        => TFMapKnowledge.Build("ctf_test", level, new WeaponKnowledge([]), default, BodyKnowledge.Default()).TeamZones.ToArray();

    [Fact]
    public void ALethalTriggerHurtInTheLevelIsADeathPit()
        => Assert.Equal([new TeamZone(0, ZoneKind.Hurt, new AiVector(36f, 136f, -32f), new AiVector(164f, 264f, 32f))],
                        Zones(Read((TFMapKnowledge.TriggerHurtClass, Hurt(20000f)))));

    [Fact]
    public void ATriggerHurtThatStartsOffIsNoDeathPit()
        => Assert.Empty(Zones(Read((TFMapKnowledge.TriggerHurtClass, Hurt(20000f, startDisabled: true)))));

    [Fact]
    public void AGentleTriggerHurtIsNoDeathPit()
        => Assert.Empty(Zones(Read((TFMapKnowledge.TriggerHurtClass, Hurt(20f)))));

    [Fact]
    public void AFuncNoBuildInTheLevelIsANoBuildZoneOfItsTeam()
        => Assert.Equal([new TeamZone(3, ZoneKind.NoBuild, new AiVector(36f, 136f, -32f), new AiVector(164f, 264f, 32f))],
                        Zones(Read((FuncNoBuild.MapClass, NoBuild(3)))));

    /// <summary>The level's area as it allows: one that lets the sentry and the teleporters in still refuses the dispenser, a zone.</summary>
    [Fact]
    public void AFuncNoBuildThatRefusesOnlyTheDispenserIsStillAZone()
        => Assert.Single(Zones(Read((FuncNoBuild.MapClass, NoBuild(0, allowSentry: true, allowTeleporters: true)))));

    /// <summary>The review of round 2 wave 2: a trigger_hurt riding a parent (a train's, a saw blade's) is no fixed pit where it started.</summary>
    [Fact]
    public void AParentedTriggerHurtIsNoDeathPit()
        => Assert.Empty(Zones(Read(true, [], (TFMapKnowledge.TriggerHurtClass, Hurt(20000f)))));

    /// <summary>A trigger_hurt behind a TF team filter kills that team only: the pit is that team's zone, not everyone's.</summary>
    [Fact]
    public void ATeamFilteredTriggerHurtIsThatTeamsPit()
        => Assert.Equal(BlueOnly, Zones(Read(false, [("blue_only", TeamFilter(3))], (TFMapKnowledge.TriggerHurtClass, Hurt(20000f, filter: "blue_only")))));

    /// <summary>Negated, the filter lets it hurt every team but its own: of the two game teams, the other.</summary>
    [Fact]
    public void ANegatedTeamFilterMakesTheOtherTeamsPit()
        => Assert.Equal(BlueOnly, Zones(Read(false, [("not_red", TeamFilter(2, negated: true))], (TFMapKnowledge.TriggerHurtClass, Hurt(20000f, filter: "not_red")))));

    /// <summary>A filter of another kind (here by class), negated or not, says no team's: no pit, rather than everyone's.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATriggerHurtBehindAnotherFilterIsNoDeathPit(bool negated)
    {
        var filter = new FilterActivatorClass();
        filter.Vars.Negated = negated;
        Assert.Empty(Zones(Read(false, [("props", filter)], (TFMapKnowledge.TriggerHurtClass, Hurt(20000f, filter: "props")))));
    }

    /// <summary>A filter the map named but did not create is ignored by the trigger (TriggerVolume.PassesFilter): everyone's pit.</summary>
    [Fact]
    public void ATriggerHurtWithAMissingFilterIsEveryonesPit()
        => Assert.Equal(0, Assert.Single(Zones(Read(false, [], (TFMapKnowledge.TriggerHurtClass, Hurt(20000f, filter: "gone"))))).Team);

    private static MapEntity LumpHurt(params KeyValuePair<string, string>[] keys)
        => new(TFMapKnowledge.TriggerHurtClass, null, default, new AiVector(-64f, -64f, -32f), new AiVector(64f, 64f, 32f),
               Keys: [new(TFMapKnowledge.DamageKey, "20000"), .. keys]);

    /// <summary>A lump's lethal trigger_hurt with no parent and no filter is a pit (the positive arm of the two below).</summary>
    [Fact]
    public void ALumpsPlainLethalTriggerHurtKills() => Assert.True(TFMapKnowledge.Kills(LumpHurt()));

    /// <summary>A lump's trigger_hurt naming a parent rides it: no fixed pit.</summary>
    [Fact]
    public void ALumpsParentedTriggerHurtIsNoPit() => Assert.False(TFMapKnowledge.Kills(LumpHurt(new KeyValuePair<string, string>("parentname", "train_1"))));

    /// <summary>A lump's trigger_hurt naming a filter the level reader did not resolve says no team's: no pit.</summary>
    [Fact]
    public void ALumpsFilteredTriggerHurtIsNoPit() => Assert.False(TFMapKnowledge.Kills(LumpHurt(new KeyValuePair<string, string>("filtername", "blue_only"))));

    /// <summary>A TF team filter whose team is no game team (TeamNum unset) passes no player: no pit.</summary>
    [Fact]
    public void ATeamFilterOfNoGameTeamMakesNoPit()
        => Assert.Empty(Zones(Read(false, [("nobody", TeamFilter(0))], (TFMapKnowledge.TriggerHurtClass, Hurt(20000f, filter: "nobody")))));

    /// <summary>The same filter negated passes every player: everyone's pit.</summary>
    [Fact]
    public void ANegatedTeamFilterOfNoGameTeamMakesEveryonesPit()
        => Assert.Equal(0, Assert.Single(Zones(Read(false, [("anybody", TeamFilter(0, negated: true))],
                                                    (TFMapKnowledge.TriggerHurtClass, Hurt(20000f, filter: "anybody"))))).Team);

    /// <summary>HL2's team filter (<c>filter_activator_team</c>, its <c>filterteam</c>) reads as TF2's: that team's pit.</summary>
    [Fact]
    public void AnHl2TeamFilterMakesThatTeamsPit()
    {
        var filter = new FilterActivatorTeam(null!);
        filter.FilterActivatorTeamVars.Team = 3;
        Assert.Equal(BlueOnly, Zones(Read(false, [("blue_only", filter)], (TFMapKnowledge.TriggerHurtClass, Hurt(20000f, filter: "blue_only")))));
    }
}
