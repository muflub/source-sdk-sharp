using SourceSharp.Abi;

namespace TF2.Server.Buildings;

/// <summary>The buildings' chains, which only a registrar can name: <see cref="ITFObjectDestroyedHook"/>, the object_destroyed line's listeners.</summary>
[SideService(Side.Server)]
public sealed class TFBuildingsRegistrar : ISideServiceRegistrar
{
    public void Register(ISideServiceRegistry registry) => registry.AddHooks<ITFObjectDestroyedHook>();
}
