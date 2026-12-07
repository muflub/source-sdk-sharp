using SourceSharp.Abi;
using SourceSharp.Server;

using TF2.Server.Player;
using TF2.Shared;

using Xunit;

namespace TF2.Tests.Player;

/// <summary>
/// The tf_player_data carrier across a hot reload (2026-12-06, TF2 live):
/// after <c>cs_sv_reload</c> the composite had no components, so nothing
/// wrote the carrier and an addcond reached nobody. The composite carries the
/// slot; the carrier binds the entity the reload kept, and the conditions'
/// managed half (durations, providers, prevented damage) comes back over it.
/// </summary>
public class TFPlayerCarrierReloadFacts
{
    private static readonly EntityHandle Medic = new(0x0001_0007u);

    private static ReloadRecord Saved(PlayerRig rig)
    {
        var record = new ReloadRecord(typeof(PlayerComposites).FullName!);
        ((ISaveCustom)rig.Composites).OnSave(new SaveRecordAccess(record, record.Owner, new RecordingLog()));
        return record;
    }

    private static PlayerRig Reloaded(PlayerRig before)
    {
        var record = Saved(before);
        var after = new PlayerRig(before.Entity);
        after.Engine.Returns("Host.IsInitialized", true);
        ((ISaveCustom)after.Composites).OnRestore(
            new SaveRecordAccess(record, record.Owner, new RecordingLog(), new SavedHandles(after.Engine, after.Engine)));
        ((IClientLifecycle)after.Composites).OnClientCarried(PlayerRig.Index);
        return after;
    }

    [Fact]
    public void TheCarrierComesBackBoundToTheEntityTheReloadKept()
    {
        var before = new PlayerRig().As(TFClass.Soldier);
        var after = Reloaded(before);

        Assert.True(after.Carriers.Get(PlayerRig.Index) is { } state && ReferenceEquals(state, before.Entity.State),
            "the player's carrier answers again, and it is the entity the reload kept");
        Assert.Equal(TFClass.Soldier, (TFClass)after.State.PlayerClass);
        Assert.True(!after.Engine.Calls.Any(c => c.Member == "Entities.Create"),
            "and no second tf_player_data was made for it");
    }

    [Fact]
    public void AConditionsDurationProviderAndPreventedDamageComeBack()
    {
        var before = new PlayerRig().As(TFClass.Soldier);
        var conditions = before.Carriers.ConditionsOf(PlayerRig.Index)!;
        conditions.Add(TFCond.Bleeding, 4.5f, Medic);
        conditions.AddPreventedDamage(TFCond.Bleeding, 12);

        var after = Reloaded(before).Carriers.ConditionsOf(PlayerRig.Index)!;

        Assert.True(after.Has(TFCond.Bleeding), "the condition's bit rode the entity");
        Assert.Equal((4.5f, Medic, 12),
                     (after.Duration(TFCond.Bleeding), after.Provider(TFCond.Bleeding), after.PreventedDamage(TFCond.Bleeding)));
    }

    [Fact]
    public void AConditionAddedAfterTheReloadReachesTheCarrier()
    {
        var before = new PlayerRig().As(TFClass.Soldier);
        var after = Reloaded(before);

        after.Carriers.ConditionsOf(PlayerRig.Index)!.Add(TFCond.Bleeding, 2f, Medic);

        Assert.True((before.Entity.State.PlayerCond & (1 << (int)TFCond.Bleeding)) != 0,
            "an addcond after the reload writes the carrier the client reads");
    }

    [Fact]
    public void WithNoRecordTheCarrierIsTheOneThatNamesThePlayer()
    {
        var before = new PlayerRig().As(TFClass.Soldier);
        var after = new PlayerRig(before.Entity);
        after.Engine.Returns("Host.IsInitialized", true);

        ((IClientLifecycle)after.Composites).OnClientCarried(PlayerRig.Index);

        Assert.True(after.Carriers.Get(PlayerRig.Index) is { } state && ReferenceEquals(state, before.Entity.State),
            "a carried player is taken up over the carrier that names him, with no record to say which");
        Assert.True(!after.Engine.Calls.Any(c => c.Member == "Entities.Create"), "and none is made");
    }
}
