extern alias client;

using System.Reflection;

using SourceSharp.Tests;

using Xunit;

namespace TF2.Tests.Client;

/// <summary>
/// A client sound goes through the client's emitter (<c>IClientEntitySounds</c>), never through
/// <c>IEngineSound</c>'s emit members, which a client engine answers with nothing (the server's
/// members, as the client binding's EngineSound stubs them). Five TF2 client sounds called them
/// and played nothing: the Sniper's full-charge bell, the Medigun's no-target buzz, the
/// flamethrower's stop poof and airblast, and the Eureka and destroy menus' deny (2026-12-06).
/// </summary>
public class ClientSoundRouteCensusTests
{
    private static readonly string[] Silent =
    [
        "EntityEmitSound", "EntityEmitSoundAs", "EmitSoundAtPosition", "EmitWorldSoundScript",
        "EmitSoundToTeam", "EmitSoundToPlayer", "EntityStopSound", "EmitAmbientSound",
    ];

    private static Assembly[] ClientAssemblies =>
        [typeof(client::TF2.Client.Weapons.TFSniperRifleBell).Assembly, typeof(client::SourceSharp.Client.ClientModule).Assembly];

    [Fact]
    public void No_client_class_emits_through_the_engines_silent_sound_members()
    {
        string[] callers = IlCallCensus.Callers(
            m => m.DeclaringType?.FullName == "SourceSharp.Abi.IEngineSound" && Silent.Contains(m.Name), ClientAssemblies);

        Assert.True(callers.Length == 0,
                    $"a client sound through IEngineSound plays nothing; emit it through IClientEntitySounds: {string.Join(", ", callers)}");
    }

    [Fact]
    public void The_census_sees_a_client_call_to_the_sound_area()
    {
        // The stimulus: the flamethrower's patches still go through IEngineSound, so the walk reaches the area.
        string[] callers = IlCallCensus.Callers(
            m => m.DeclaringType?.FullName == "SourceSharp.Abi.IEngineSound", ClientAssemblies);

        Assert.NotEmpty(callers);
    }
}
