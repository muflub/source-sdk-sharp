using SourceSharp.Abi;
using SourceSharp.Client.Sounds;

namespace SourceSharp.Tests;

/// <summary>
/// The client's entity sounds (<see cref="IClientEntitySounds"/>, the emit path that plays),
/// recorded into a <see cref="RecordingEngine"/> as "EntitySounds.EmitFrom" (entity, name) and
/// "EntitySounds.StopFrom", so a fact reads them beside its engine calls.
/// </summary>
public sealed class RecordingEntitySounds(RecordingEngine engine) : IClientEntitySounds
{
    public void EmitFrom(EntityHandle entity, string soundName, Vector? origin = null)
        => engine.RecordCall("EntitySounds.EmitFrom", entity, soundName);

    public void StopFrom(EntityHandle entity, string soundName)
        => engine.RecordCall("EntitySounds.StopFrom", entity, soundName);
}
