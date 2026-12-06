using SourceSharp.Abi;
using SourceSharp.Shared;

using TF2.Descent.Server;
using Xunit;

namespace TF2.Descent.Tests;

/// <summary>
/// The same-process hop as the mod's registration makes it: HostService takes an optional
/// <see cref="ISameProcessHop"/>, and a [SideService] class is registered only under the
/// contracts its <c>As</c> names, so without it HostService got none and took every hosted
/// hop for an operator's changelevel (local-hosted, 2026-12-06: "a level change that is no hop;
/// still the hub instance", then MapReady refused as not_booting).
/// </summary>
public sealed partial class ServiceFlowTests
{
    [Fact]
    public void The_registered_level_hop_is_the_same_process_hop_the_host_service_asks()
    {
        var services = new ServiceContainer();
        services.AddInstance<IModInfo>(new PoolMod(Path.GetTempPath()));
        services.AddInstance<IServerConsole>(new FakeConsole());
        services.AddInstance<ILog>(new ListLog());
        SideServices.Register(services, Side.Server, [typeof(LevelHop)]);

        Assert.Same(services.Resolve(typeof(LevelHop)), services.Resolve(typeof(ISameProcessHop)));
    }
}
