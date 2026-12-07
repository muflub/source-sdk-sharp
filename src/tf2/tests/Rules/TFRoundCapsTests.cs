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
}
