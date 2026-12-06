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
/// and rockets, and the sentries a hit found. Read under each brain's lock.
/// </summary>
[SideService(Side.Server)]
public sealed class TFHitsRoute(AiBots bots, ServerAiSession ai, HitSense hits) : IDebugRouteProvider, IOrderedHook
{
    public const string Route = "/ai/hits";

    /// <summary>Among the dev API's route providers: after the classes'.</summary>
    public int HookOrder => ModStages.First + 941;

    public IReadOnlyList<DebugRoute> Routes =>
    [
        new("GET", Route, "What the bots' own hits showed them (lane r3hit): told, numbers, bled_only, anonymous, buildings, unexpected, follow_damage, follow_kills, spy_unmasks, spy_kills; and per bot and summed TF2's hit shots (chances, aims, rockets) and sentries found by a hit"),
    ];

    private readonly record struct Use(int Chances, int Aims, int Rockets, int Sentries);

    public DebugRouteReply Handle(string path, IReadOnlyDictionary<string, string> query)
    {
        var rows = new List<object>();
        Use sum = default;
        foreach (AiBot b in bots.Bots)
        {
            bool read = ai.Session.TryReadBrain(b.Id.Slot, br => br.Decider is TFDecider d ? new Use(d.HitShotChances, d.HitShotAims, d.HitShotRockets, d.SentriesFoundByHit) : default,
                                                out Use u);
            sum = new Use(sum.Chances + u.Chances, sum.Aims + u.Aims, sum.Rockets + u.Rockets, sum.Sentries + u.Sentries);
            rows.Add(new { slot = b.Id.Slot, name = b.Name, read, hit_shot_chances = u.Chances, hit_shot_aims = u.Aims, hit_shot_rockets = u.Rockets, sentries_found = u.Sentries });
        }

        return new DebugRouteReply(200, AiJson.Write(new
        {
            told = hits.Told, numbers = hits.Numbers, bled_only = hits.BledOnly, anonymous = hits.Anonymous, buildings = hits.Buildings,
            unexpected = hits.Unexpected, follow_damage = hits.FollowDamage, follow_kills = hits.FollowKills, spy_unmasks = hits.SpyUnmasks,
            spy_kills = hits.SpyKills, hit_shot_chances = sum.Chances, hit_shot_aims = sum.Aims, hit_shot_rockets = sum.Rockets,
            sentries_found = sum.Sentries, bots = rows,
        }));
    }
}
