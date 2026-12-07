using SourceSharp.Abi;
using SourceSharp.Server;
using TF2.Descent.Server.Items;
using TF2.Descent.Shared;

namespace TF2.Descent.Server.Hero;

/// <summary>
/// The hosted "your body was lost" notice (plan_descent_death §5). Hosted, a hero's corpse goes to the Lost &amp;
/// Found when the host reaps the instance it lay on, on another server and at no moment this one hears of, so
/// <see cref="IItemLedger.CorpsesLost"/> answers nothing. Every <see cref="Interval"/> seconds this asks the host
/// what each hero here holds in the Lost &amp; Found (<see cref="IHostLostAndFound"/>); entries newer than the
/// newest he was told of (his character's <c>lost_told</c>, so once on whichever server he stands) tell him as an
/// unhosted hero is told (<see cref="HeroCorpses.LostOnHost"/>), and move his mark to the newest. Unhosted it
/// asks nothing.
/// </summary>
[HotReload(HotReload.Transient, "hosted only: the hosting link starts again with the reloaded build, and a hosted reload is out of scope (L35)")]
[SideService(Side.Server)]
public sealed class HostedLostNotices(IItemLedger ledger, Heroes heroes, HeroKeys keys, IHostLostAndFound host, HeroCorpses corpses,
                                      IGameClock clock) : IFrameLifecycle
{
    /// <summary>Seconds between two asks for the heroes here.</summary>
    public const float Interval = 10f;

    /// <summary>After the downed state's and the corpses' frame.</summary>
    public const int Order = DownedFrame.Order + 1;

    public int FrameOrder => Order;

    private float _next;
    private readonly HashSet<string> _asking = new(StringComparer.Ordinal);

    /// <summary>
    /// The mark a hero told of everything up to <paramref name="toldUpTo"/> (Unix ms) moves to when the Lost &amp;
    /// Found holds <paramref name="lost"/>, and how many entries are new; null when none is newer.
    /// </summary>
    public static (long Mark, int Entries)? Untold(IReadOnlyList<HostLostEntry> lost, long toldUpTo)
    {
        ArgumentNullException.ThrowIfNull(lost);
        var fresh = lost.Where(e => e.Since.ToUnixTimeMilliseconds() > toldUpTo).ToList();
        return fresh.Count == 0 ? null : (fresh.Max(e => e.Since.ToUnixTimeMilliseconds()), fresh.Count);
    }

    public void OnThink(float frameTime)
    {
        if (ledger.Kind != LedgerKind.Hosted || clock.Now < _next)
            return;
        _next = clock.Now + Interval;
        foreach (var hero in heroes.All)
            if (keys.Of(hero.PlayerIndex) is { } key && _asking.Add(key))
                _ = Ask(key);
    }

    /// <summary>One hero's ask; one at a time a hero.</summary>
    public async Task Ask(string hero)
    {
        try
        {
            if (await host.Lost(hero) is not { } lost || lost.Count == 0 || await host.ToldUpTo(hero) is not { } told)
                return;
            if (Untold(lost, told) is not { } untold)
                return;
            corpses.LostOnHost(hero, untold.Entries);
            await host.SetToldUpTo(hero, untold.Mark);
        }
        finally
        {
            _asking.Remove(hero);
        }
    }
}
