using System.Buffers.Binary;

using SourceSharp.Ai;

namespace TF2.Descent.Ai.Brains;

/// <summary>
/// What a horde brain's view tells it of the level past its own body (<see cref="PerceivedView.GameHud"/>):
/// the room of a live boss's arena, which is past the leash of every robot whose home is another room
/// (plan_descent_logic L25 as ruled 2026-12-05; <see cref="Level.HordeLeash.Arena"/>), -1 once the boss
/// is dead or on a level with none. The boss's health bar is on every player's HUD, so a robot knowing
/// it knows nothing a player does not. A recording writes it as four bytes, little-endian, when it
/// changes (the core writes a HUD only when it is another object: <see cref="HordeBrains"/> keeps one
/// a state), and a replay reads them back, so a decider that reads it replays byte for byte.
/// <para>A summoned ally's HUD (plan_descent_logic 8.6) also names where its summoner stands
/// (<see cref="Follow"/>), the home it keeps near, as a hero's party sees its leader on the HUD's map: twelve
/// more bytes, its three coordinates as little-endian floats. A HUD of four bytes names no summoner.</para>
/// </summary>
public sealed class HordeHud(int sealedArena, AiVector? follow = null) : GameHud
{
    private const int ArenaBytes = sizeof(int), FollowBytes = ArenaBytes + 3 * sizeof(float);

    /// <summary>The live boss's arena; -1 for none.</summary>
    public int SealedArena { get; } = sealedArena;

    /// <summary>Where a summoned ally's summoner stands; null for a robot of the horde.</summary>
    public AiVector? Follow { get; } = follow;

    public override byte[] Recorded()
    {
        var bytes = new byte[Follow is null ? ArenaBytes : FollowBytes];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, SealedArena);
        if (Follow is { } f)
        {
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(4), f.X);
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(8), f.Y);
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(12), f.Z);
        }

        return bytes;
    }

    /// <summary>Where the summoner of the robot a view is for stands: its HUD's, live or recorded; null for a view that names none.</summary>
    public static AiVector? FollowOf(PerceivedView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return view.GameHud switch
        {
            HordeHud live => live.Follow,
            RecordedGameHud { Bytes.Length: >= FollowBytes } r => new AiVector(BinaryPrimitives.ReadSingleLittleEndian(r.Bytes.AsSpan(4)),
                                                                              BinaryPrimitives.ReadSingleLittleEndian(r.Bytes.AsSpan(8)),
                                                                              BinaryPrimitives.ReadSingleLittleEndian(r.Bytes.AsSpan(12))),
            _ => null,
        };
    }

    /// <summary>The live boss's arena a view carries: its HUD's, live or recorded; -1 for a view with none.</summary>
    public static int SealedArenaOf(PerceivedView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return view.GameHud switch
        {
            HordeHud live => live.SealedArena,
            RecordedGameHud { Bytes.Length: >= sizeof(int) } recorded => BinaryPrimitives.ReadInt32LittleEndian(recorded.Bytes),
            _ => -1,
        };
    }
}
