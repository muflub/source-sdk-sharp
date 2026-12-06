namespace SourceSharp.Shared;

/// <summary>
/// One mod's own arms of the game rules' collision-group predicate
/// (<c>ShouldCollide( collisionGroup0, collisionGroup1 )</c>, which stock's
/// mods override on their game rules and close with the base's): the groups a
/// mod adds past the shared ones, with the engine's numbers (from
/// <see cref="SourceSharp.Abi.CollisionGroup.ModFirst"/>), and the pairs its
/// override names, shared ones included.
///
/// <para>
/// ONE OWNER, like the movement rules: two mods cannot both say what a group
/// number means. A mod that registers none leaves the shared predicate alone.
/// Registered on both sides, so a predicted player's clip answers as the
/// server's trace filter does.
/// </para>
///
/// <para>
/// The core asks the arms first, then the shared predicate for every pair the
/// arms hand back, and builds once, after the mods are in, the one matrix the
/// trace filter, vphysics' pair filter, the pusher and the client's clip read.
/// </para>
/// </summary>
public interface ICollisionGroupRules
{
    /// <summary>One past the mod's highest group: the matrix's width (at most 32, the wire's 5 bits).</summary>
    int GroupCount { get; }

    /// <summary>
    /// The mod's arms for one pair, already sorted (<paramref name="group0"/> ≤
    /// <paramref name="group1"/>, as stock swaps first), in stock's order: true
    /// or false where an arm answers, null to hand the pair to the shared
    /// predicate (stock's <c>BaseClass::ShouldCollide</c>).
    /// </summary>
    bool? ShouldCollide(int group0, int group1);
}
