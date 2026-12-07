using SourceSharp.Shared;

using TF2.Server.Rules;
using TF2.Shared;

using Xunit;

namespace TF2.Tests.Rules;

/// <summary>Stock's <c>m_iNumCaps</c> (review D1): each team's captures this round, from the teamplay hook, zeroed at the round's start.</summary>
public sealed class TFRoundCapsTests
{
    [Fact]
    public void EachCaptureCountsForTheTeamThatCapped()
    {
        var caps = new TFRoundCaps();
        caps.OnPointCaptured(new TeamplayPointCapturedArgs(0, "", (int)TFTeam.Blue, ""));
        caps.OnPointCaptured(new TeamplayPointCapturedArgs(1, "", (int)TFTeam.Blue, ""));
        caps.OnPointCaptured(new TeamplayPointCapturedArgs(2, "", (int)TFTeam.Red, ""));
        Assert.Equal((1, 2), (caps.CapsOf(TFTeam.Red), caps.CapsOf(TFTeam.Blue)));
    }

    [Fact]
    public void ARoundsStartZeroesEveryTeam()
    {
        var caps = new TFRoundCaps();
        caps.OnPointCaptured(new TeamplayPointCapturedArgs(0, "", (int)TFTeam.Red, ""));
        caps.OnRoundStart(new TeamplayRoundStartArgs(false));
        Assert.Equal(0, caps.CapsOf(TFTeam.Red));
    }

    /// <summary>
    /// Review P6, Q4: a managed hot reload carries the round's count into the build that comes, through the lifecycle driver,
    /// which finds the count only as an <see cref="SourceSharp.Server.IGameLifecycle"/> in the side's container.
    /// </summary>
    [Fact]
    public void AHotReloadCarriesTheCount()
    {
        var before = new TFRoundCaps();
        before.OnPointCaptured(new TeamplayPointCapturedArgs(0, "", (int)TFTeam.Red, ""));
        before.OnPointCaptured(new TeamplayPointCapturedArgs(1, "", (int)TFTeam.Blue, ""));
        before.OnPointCaptured(new TeamplayPointCapturedArgs(2, "", (int)TFTeam.Blue, ""));
        var records = DriverOver(before).SaveState();
        var after = new TFRoundCaps();
        int restored = DriverOver(after).RestoreState(records);
        Assert.Equal((1, 1, 2), (restored, after.CapsOf(TFTeam.Red), after.CapsOf(TFTeam.Blue)));
    }

    /// <summary>
    /// Review Q5: a level's init clears the count (stock's dies with its gamerules); a level carried across a reload keeps it.
    /// </summary>
    [Fact]
    public void ALevelsInitClearsTheCountACarriedLevelKeepsIt()
    {
        var caps = new TFRoundCaps();
        caps.OnPointCaptured(new TeamplayPointCapturedArgs(0, "", (int)TFTeam.Blue, ""));
        SourceSharp.Server.LifecycleDriver driver = DriverOver(caps);
        driver.LevelCarried("cp_gorge");
        int carried = caps.CapsOf(TFTeam.Blue);
        driver.LevelInitPostEntity("cp_gorge");
        Assert.Equal((1, 0), (carried, caps.CapsOf(TFTeam.Blue)));
    }

    /// <summary>The side's container as composition fills it: the count by its type, the engine the restore checks handles on.</summary>
    private static SourceSharp.Server.LifecycleDriver DriverOver(TFRoundCaps caps)
    {
        var services = new SourceSharp.Abi.ServiceContainer();
        services.AddInstance(typeof(TFRoundCaps), caps);
        var engine = SourceSharp.Abi.RecordingEngine.Default();
        services.AddInstance<SourceSharp.Abi.IEngineHost>(engine);
        services.AddInstance<SourceSharp.Abi.IEngineEntities>(engine);
        return new SourceSharp.Server.LifecycleDriver(new SourceSharp.Abi.RecordingLog(), services);
    }
}
