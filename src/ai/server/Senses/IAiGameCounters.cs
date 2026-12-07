namespace SourceSharp.Ai.Server.Senses;

/// <summary>
/// A game's own part of <c>/ai/counters</c> (<see cref="AiBotRoutes"/>): what a game's taps count that the core cannot
/// name (a team game's round and objective events heard, lane r5evt). At most one in a composition, registered under this contract.
/// </summary>
public interface IAiGameCounters
{
    /// <summary>The counters as JSON members, each followed by a comma (<c>"ai.x":1,</c>); empty for none.</summary>
    string Counters();
}
