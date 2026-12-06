using Debug.Api.Server.Interfaces;
using SourceSharp.Abi;
using SourceSharp.Ai.Server;
using SourceSharp.Ai.Server.Senses;
using SourceSharp.Server;
using SourceSharp.Shared;

namespace SourceSharp.Ai.TF2.Trees;

/// <summary>
/// <c>/ai/hits</c> (lane r3hit): what the bots' own hits showed them (<see cref="HitSense"/>'s counts: told, with a number,
/// blood only, nobody's, a building's; the unexpected ones and what followed them in five seconds; the Spies a hit's blood
/// unmasked and those killed after) and what TF2's bots did with them, per bot and summed: the hit shots' chances, aims
/// and rockets, and the sentries a hit found; and the hits placed (an enemy's body out of sight, a hit nobody was seen to take)
/// and the searches of a hit's place begun and reached (lane r4hit). Read under each brain's lock.
/// </summary>
[SideService(Side.Server)]
public sealed class TFHitsRoute(AiBots bots, ServerAiSession ai, HitSense hits) : IDebugRouteProvider, IOrderedHook
{
    public const string Route = "/ai/hits";

    /// <summary>Among the dev API's route providers: after the classes'.</summary>
    public int HookOrder => ModStages.First + 941;

    public IReadOnlyList<DebugRoute> Routes =>
    [
        new("GET", Route, "What the bots' own hits showed them (lane r3hit): told, numbers, bled_only, anonymous, buildings, unexpected, follow_damage, follow_kills, spy_unmasks, spy_kills; and per bot and summed TF2's hit shots (chances, aims, rockets), sentries found by a hit, the hits placed (bodies_placed, blind_placed), the searches of a hit's place (hit_searches, hit_searches_reached), the sentries a hit found that the feed then named destroyed (sentries_found_destroyed), and per bot the enemy sentries it remembers (sentries_known); a Soldier's hit shots after which a hit came (hit_shot_hits), and his close rockets refused for their cost (close_rocket_refusals: in sight and at a place; prefire_costly: at a place) (lane r5sol)"),
    ];

    private readonly record struct Use(int Chances, int Aims, int Rockets, int Sentries, int Bodies, int Blind, int Searches, int Reached, int SentriesDestroyed, int SentriesKnown,
                                       int ShotHits, int CloseRefused, int Costly);

    private static Use Of(Brain br)
        => br.Decider is TFDecider d && br.Memory is { } m
            ? new Use(d.HitShotChances, d.HitShotAims, d.HitShotRockets, d.SentriesFoundByHit, m.BodiesPlacedByHit, m.BlindHitsPlaced, d.HitSearches, d.HitSearchesReached,
                      d.HitFoundSentriesDestroyed, d.Sentries.Length, d.HitShotHits, d.CloseRocketRefusals, d.PrefireCostly)
            : default;

    public DebugRouteReply Handle(string path, IReadOnlyDictionary<string, string> query)
    {
        var rows = new List<object>();
        Use sum = default;
        foreach (AiBot b in bots.Bots)
        {
            bool read = ai.Session.TryReadBrain(b.Id.Slot, Of, out Use u);
            sum = new Use(sum.Chances + u.Chances, sum.Aims + u.Aims, sum.Rockets + u.Rockets, sum.Sentries + u.Sentries, sum.Bodies + u.Bodies, sum.Blind + u.Blind,
                          sum.Searches + u.Searches, sum.Reached + u.Reached, sum.SentriesDestroyed + u.SentriesDestroyed, sum.SentriesKnown + u.SentriesKnown,
                          sum.ShotHits + u.ShotHits, sum.CloseRefused + u.CloseRefused, sum.Costly + u.Costly);
            rows.Add(new
            {
                slot = b.Id.Slot, name = b.Name, read, hit_shot_chances = u.Chances, hit_shot_aims = u.Aims, hit_shot_rockets = u.Rockets, sentries_found = u.Sentries,
                bodies_placed = u.Bodies, blind_placed = u.Blind, hit_searches = u.Searches, hit_searches_reached = u.Reached,
                sentries_found_destroyed = u.SentriesDestroyed, sentries_known = u.SentriesKnown, hit_shot_hits = u.ShotHits, close_rocket_refusals = u.CloseRefused,
                prefire_costly = u.Costly,
            });
        }

        return new DebugRouteReply(200, AiJson.Write(new
        {
            told = hits.Told, numbers = hits.Numbers, bled_only = hits.BledOnly, anonymous = hits.Anonymous, buildings = hits.Buildings,
            unexpected = hits.Unexpected, follow_damage = hits.FollowDamage, follow_kills = hits.FollowKills, spy_unmasks = hits.SpyUnmasks,
            spy_kills = hits.SpyKills, hit_shot_chances = sum.Chances, hit_shot_aims = sum.Aims, hit_shot_rockets = sum.Rockets,
            sentries_found = sum.Sentries, bodies_placed = sum.Bodies, blind_placed = sum.Blind, hit_searches = sum.Searches,
            hit_searches_reached = sum.Reached, sentries_found_destroyed = sum.SentriesDestroyed, hit_shot_hits = sum.ShotHits,
            close_rocket_refusals = sum.CloseRefused, prefire_costly = sum.Costly, bots = rows,
        }));
    }
}
