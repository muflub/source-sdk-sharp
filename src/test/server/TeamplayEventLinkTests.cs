using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;

using Xunit;

namespace SourceSharp.Tests;

/// <summary>
/// The core's teamplay link (lane r5evt): a mod hears the round's, the timer's, the points' and the flags' events as
/// <see cref="ITeamplayEventHook"/> members (a mod subscribes to no C# event, SS0013), and the link the side composes
/// calls them as each event is raised. Built from the server module's own registrations: its hook factory and the
/// link, and its game events (AddEventsTo, as Initialize runs it).
/// </summary>
public sealed class TeamplayEventLinkTests
{
    private sealed class Listener : ITeamplayEventHook
    {
        public readonly List<object> Heard = [];

        public void OnRoundWin(TeamplayRoundWinArgs e) => Heard.Add(e);

        public void OnPointCaptured(TeamplayPointCapturedArgs e) => Heard.Add(e);

        public void OnSetupFinished() => Heard.Add("setup");
    }

    private static (ServiceContainer Services, Listener Listener) Composed()
    {
        var module = new ServerModule(new ServerModuleEngine(TestSides.Create(Side.Server)));
        module.ComposeEngineAreas();
        var services = (ServiceContainer)module.Services;
        GameEventRegistry.AddEventsTo(services, typeof(ServerModule).Assembly, new RecordingLog());
        services.Add<Listener>();
        return (services, services.Require<Listener>());
    }

    /// <summary>The link is a lifecycle participant, so the side builds it as it composes: before any event, nothing else asks for it.</summary>
    [Fact]
    public void TheSideBuildsTheLinkAsALifecycleParticipant()
        => Assert.Single(Composed().Services.ResolveAll<IGameLifecycle>().OfType<TeamplayEventLink>());

    [Fact]
    public void ACaptureRaisedReachesAListenerInTheChain()
    {
        (ServiceContainer services, Listener listener) = Composed();
        _ = services.ResolveAll<IGameLifecycle>();
        services.Require<IGameEvent<TeamplayPointCapturedArgs>>().Raise(new TeamplayPointCapturedArgs(2, "#mid", 3, "\x04"));
        Assert.Equal([new TeamplayPointCapturedArgs(2, "#mid", 3, "\x04")], listener.Heard);
    }

    [Fact]
    public void AnEventWithNoFieldsReachesItsMember()
    {
        (ServiceContainer services, Listener listener) = Composed();
        _ = services.ResolveAll<IGameLifecycle>();
        services.Require<IGameEvent<TeamplaySetupFinishedArgs>>().Raise(default);
        Assert.Equal(["setup"], listener.Heard);
    }

    /// <summary>A member a listener does not write is the hook's empty default: an event it does not hear costs it nothing.</summary>
    [Fact]
    public void AnEventTheListenerDoesNotWriteReachesNothing()
    {
        (ServiceContainer services, Listener listener) = Composed();
        _ = services.ResolveAll<IGameLifecycle>();
        services.Require<IGameEvent<TeamplayPointLockedArgs>>().Raise(new TeamplayPointLockedArgs(1, "", 2));
        Assert.Empty(listener.Heard);
        Assert.Equal(1, services.Require<TeamplayEventLink>().Passed);
    }
}
