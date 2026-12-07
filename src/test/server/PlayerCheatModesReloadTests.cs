using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;

using Xunit;

using static SourceSharp.Tests.TestServices;

namespace SourceSharp.Tests;

/// <summary>
/// god and buddha across a hot reload (2026-12-06, the TF2 hot-reload gate):
/// stock keeps them in the player's saved flags (FL_GODMODE in m_fFlags,
/// m_debugOverlays' buddha bit); here they were plain properties, so a player
/// in buddha under fire came out of cs_sv_reload mortal and died.
/// </summary>
public class PlayerCheatModesReloadTests
{
    private static readonly EntityHandle Player = new(0x0001_0001);

    private readonly ReloadStore _reload = new(Side.Server);

    private static ScriptedEntityRegistry Registry()
    {
        var registry = new ScriptedEntityRegistry(TestEngines.Server());
        registry.RegisterAll(typeof(SsPlayer).Assembly);
        var services = Services(out var engine);
        services.AddInstance<IEntityDirectory>(registry);
        registry.Services = services;
        engine.Strict = false;
        return registry;
    }

    private SsPlayer Reloaded(bool god, bool buddha)
    {
        var before = Registry();
        before.KeyValue(Player, EntityNames.Player, "targetname", "fixture_player");
        var player = (SsPlayer)before.Get(Player)!;
        player.GodMode = god;
        player.BuddhaMode = buddha;

        before.SaveForReload(_reload);
        var after = Registry();
        Assert.Equal(1, after.RestoreAfterReload(_reload));
        return (SsPlayer)after.Get(Player)!;
    }

    [Fact]
    public void Buddha_survives_a_reload()
        => Assert.True(Reloaded(god: false, buddha: true).BuddhaMode);

    [Fact]
    public void God_survives_a_reload()
        => Assert.True(Reloaded(god: true, buddha: false).GodMode);

    [Fact]
    public void Neither_is_switched_on_by_a_reload()
    {
        var player = Reloaded(god: false, buddha: false);
        Assert.False(player.GodMode || player.BuddhaMode);
    }
}
