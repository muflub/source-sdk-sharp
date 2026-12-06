namespace SourceSharp.Ai.TF2.Nav;

/// <summary>
/// A player's own hype meter, 0..100, as its own HUD draws it (the Scout's boost bar; TFScoutMeters): what a Baby Face's
/// Blaster Scout's routes plan its double jump by (<see cref="TFJumpKit.DoublesOnHype"/>). Asked for the player itself only.
/// </summary>
public interface ITFOwnHype
{
    /// <summary>The meter of the player at <paramref name="entIndex"/>; 0 with no state.</summary>
    float HypeOf(int entIndex);
}
