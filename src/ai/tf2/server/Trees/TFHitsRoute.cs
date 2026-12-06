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
    public const string Route = "/ai/hits", LinesRoute = "/ai/hits/lines";

    /// <summary>Among the dev API's route providers: after the classes'.</summary>
    public int HookOrder => ModStages.First + 941;

    public IReadOnlyList<DebugRoute> Routes =>
    [
        new("GET", Route, "What the bots' own hits showed them (lane r3hit): told, numbers, bled_only, anonymous, buildings, unexpected, follow_damage, follow_kills, spy_unmasks, spy_kills; and per bot and summed TF2's hit shots (chances, aims, rockets), sentries found by a hit, the hits placed (bodies_placed, blind_placed), the searches of a hit's place (hit_searches, hit_searches_reached), the sentries a hit found that the feed then named destroyed (sentries_found_destroyed), and per bot the enemy sentries it remembers (sentries_known); a Soldier's hit shots after which a hit came (hit_shot_hits), and his close rockets refused for their cost (close_rocket_refusals: in sight and at a place; prefire_costly: at a place) (lane r5sol), and the building hits its tree read (thing_hits) and of those the sentries it already knew (thing_hits_known)"),
        new("GET", LinesRoute, "?bot=<slot>&handle=<building's raw handle>[&fov=90]: that bot's two lines to the building now (wave 5's hidden-sentry stage): sight (its sight line, the world and props, to the building's centre), number (its hit number's brush-only line from the building's world-space centre) and in_cone; 404 when either is not read"),
    ];

    /// <summary><see cref="LinesRoute"/>'s answer: <see cref="HitSense.LinesTo"/> for the asked bot and building.</summary>
    public static DebugRouteReply Lines(HitSense sense, IReadOnlyDictionary<string, string> query)
    {
        ArgumentNullException.ThrowIfNull(sense);
        ArgumentNullException.ThrowIfNull(query);
        if (!query.TryGetValue("bot", out string? b) || !int.TryParse(b, System.Globalization.CultureInfo.InvariantCulture, out int slot)
            || !query.TryGetValue("handle", out string? h) || !uint.TryParse(h, System.Globalization.CultureInfo.InvariantCulture, out uint raw))
            return new DebugRouteReply(400, "{\"error\":\"?bot=<slot>&handle=<raw handle>\"}");
        float fov = query.TryGetValue("fov", out string? f) && float.TryParse(f, System.Globalization.CultureInfo.InvariantCulture, out float v) ? v : 90f;
        if (sense.LinesTo(slot, new EntityHandle(raw), fov) is not { } lines)
            return new DebugRouteReply(404, "{\"error\":\"that bot or building is not read\"}");
        return new DebugRouteReply(200, AiJson.Write(new { sight = lines.Sight, number = lines.Number, in_cone = lines.InCone }));
    }

    internal readonly record struct Use(int Chances, int Aims, int Rockets, int Sentries, int Bodies, int Blind, int Searches, int Reached, int SentriesDestroyed, int SentriesKnown,
                                       int ShotHits, int CloseRefused, int Costly, int ThingHits = 0, int ThingHitsKnown = 0);

    internal static Use Of(Brain br)
        => br.Decider is TFDecider d && br.Memory is { } m
            ? new Use(d.HitShotChances, d.HitShotAims, d.HitShotRockets, d.SentriesFoundByHit, m.BodiesPlacedByHit, m.BlindHitsPlaced, d.HitSearches, d.HitSearchesReached,
                      d.HitFoundSentriesDestroyed, d.Sentries.Length, d.HitShotHits, d.CloseRocketRefusals, d.PrefireCostly, d.ThingHitsRead, d.ThingHitsKnown)
            : default;

    /// <summary>One bot's row of the route: its slot, name, whether its brain was read, and <paramref name="u"/>'s counters by name.</summary>
    internal static object Row(int slot, string name, bool read, Use u)
        => new
        {
            slot, name, read, hit_shot_chances = u.Chances, hit_shot_aims = u.Aims, hit_shot_rockets = u.Rockets, sentries_found = u.Sentries,
            bodies_placed = u.Bodies, blind_placed = u.Blind, hit_searches = u.Searches, hit_searches_reached = u.Reached,
            sentries_found_destroyed = u.SentriesDestroyed, sentries_known = u.SentriesKnown, hit_shot_hits = u.ShotHits, close_rocket_refusals = u.CloseRefused,
            prefire_costly = u.Costly, thing_hits = u.ThingHits, thing_hits_known = u.ThingHitsKnown,
        };

    public DebugRouteReply Handle(string path, IReadOnlyDictionary<string, string> query)
    {
        if (path == LinesRoute)
            return Lines(hits, query);
        var rows = new List<object>();
        Use sum = default;
        foreach (AiBot b in bots.Bots)
        {
            bool read = ai.Session.TryReadBrain(b.Id.Slot, Of, out Use u);
            sum = new Use(sum.Chances + u.Chances, sum.Aims + u.Aims, sum.Rockets + u.Rockets, sum.Sentries + u.Sentries, sum.Bodies + u.Bodies, sum.Blind + u.Blind,
                          sum.Searches + u.Searches, sum.Reached + u.Reached, sum.SentriesDestroyed + u.SentriesDestroyed, sum.SentriesKnown + u.SentriesKnown,
                          sum.ShotHits + u.ShotHits, sum.CloseRefused + u.CloseRefused, sum.Costly + u.Costly);
            rows.Add(Row(b.Id.Slot, b.Name, read, u));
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
