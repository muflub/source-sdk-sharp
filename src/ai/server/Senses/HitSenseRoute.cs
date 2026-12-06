using Debug.Api.Server.Interfaces;
using SourceSharp.Abi;
using SourceSharp.Server;
using SourceSharp.Shared;

namespace SourceSharp.Ai.Server.Senses;

/// <summary>
/// <c>/ai/hitsense</c> (lane r3hit): what the bots' own hits showed them, in any game (<see cref="HitSense"/>'s counts): told,
/// with a number, a body's mark only, nobody's, a building's; the unexpected ones and what followed them in five seconds;
/// the Spies a hit's flames unmasked and those killed after. TF2's uses of them are <c>/ai/hits</c>.
/// </summary>
[SideService(Side.Server)]
public sealed class HitSenseRoute(HitSense hits) : IDebugRouteProvider, IOrderedHook
{
    public const string Route = "/ai/hitsense";

    /// <summary>Among the dev API's route providers: beside TF2's hit route.</summary>
    public int HookOrder => ModStages.First + 942;

    public IReadOnlyList<DebugRoute> Routes =>
    [
        new("GET", Route, "What the bots' own hits showed them (lane r3hit): told, numbers, bled_only, anonymous, buildings, unexpected, follow_damage, follow_kills, spy_unmasks, spy_kills"),
    ];

    public DebugRouteReply Handle(string path, IReadOnlyDictionary<string, string> query)
        => new(200, AiJson.Write(new
        {
            told = hits.Told, numbers = hits.Numbers, bled_only = hits.BledOnly, anonymous = hits.Anonymous, buildings = hits.Buildings,
            unexpected = hits.Unexpected, follow_damage = hits.FollowDamage, follow_kills = hits.FollowKills, spy_unmasks = hits.SpyUnmasks,
            spy_kills = hits.SpyKills,
        }));
}
