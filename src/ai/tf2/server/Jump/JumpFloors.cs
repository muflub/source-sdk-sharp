namespace SourceSharp.Ai.TF2.Jump;

/// <summary>
/// The health each bot's jumps must leave it at, as its own tree has it (round 2's S13 for the archetype: a Soldier roamer's
/// floor is lower than the stock 90), kept by slot for its route planner (<see cref="Nav.TFNavProfile.LinksFor"/>): the
/// links a search takes are budgeted with the floor the tree then begins them by, so a roamer's route holds the links its
/// tree would take. Written by the bot's decider (<see cref="IJumpAdvisor.Floor"/>), read from any thread.
/// </summary>
public sealed class JumpFloors
{
    private readonly float[] _bySlot = new float[JumpBook.RouteSlots];

    /// <summary>The floor the bot in <paramref name="slot"/> last said, or <paramref name="fallback"/> when none has been said.</summary>
    public float Of(int slot, float fallback)
    {
        float floor = (uint)slot < (uint)_bySlot.Length ? Volatile.Read(ref _bySlot[slot]) : 0f;
        return floor > 0f ? floor : fallback;
    }

    /// <summary>The bot in <paramref name="slot"/> jumps to leave itself <paramref name="floor"/>.</summary>
    public void Set(int slot, float floor)
    {
        if ((uint)slot < (uint)_bySlot.Length)
            Volatile.Write(ref _bySlot[slot], floor);
    }
}
