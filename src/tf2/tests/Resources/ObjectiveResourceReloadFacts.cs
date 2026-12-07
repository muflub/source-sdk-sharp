using SourceSharp.Abi;

using TF2.Shared.Resources;

using Xunit;

namespace TF2.Tests.Resources;

/// <summary>
/// The objective table's networked state across a hot reload: a client
/// entity that does not change is never decoded again, so what the carry
/// puts back is what the HUD reads until the server next writes it
/// (2026-12-06, TF2 live: the flag panel went after cs_cl_reload).
/// </summary>
public sealed class ObjectiveResourceReloadFacts
{
    [Fact]
    public void The_flag_table_survives_the_carry()
    {
        var before = new ObjectiveResourceNetState();
        before.BindLocal();
        before.HasFlag[2] = true;
        before.HasFlag[3] = true;
        before.FlagStatus[3] = 1;
        before.NumControlPoints = 3;

        var carried = new SavedEntity(0x0004_0196u, "tf_objective_resource", "", -1);
        NetStateTransfer.Save(before, carried);

        var after = new ObjectiveResourceNetState();
        after.BindLocal();
        NetStateTransfer.Load(after, carried, "tf_objective_resource", "", new RecordingLog());

        Assert.Equal((false, false, true, true), (after.HasFlag[0], after.HasFlag[1], after.HasFlag[2], after.HasFlag[3]));
        Assert.Equal(1, after.FlagStatus[3]);
        Assert.Equal(3, after.NumControlPoints);
    }
}
