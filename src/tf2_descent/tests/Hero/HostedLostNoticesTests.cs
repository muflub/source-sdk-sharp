using SourceSharp.Abi;

using TF2.Descent.Server;
using TF2.Descent.Server.Hero;
using TF2.Descent.Server.Items;
using TF2.Descent.Tests.Items.Ledger;

using Xunit;

using static TF2.Descent.Tests.Hero.DownedRig;

namespace TF2.Descent.Tests.Hero;

/// <summary>
/// The hosted "your body was lost" notice (plan_descent_death §5): the host's reap moves a corpse to its Lost &amp;
/// Found on another server, so the hero is told when an entry newer than the newest he was told of appears there,
/// once, and his mark moves to it.
/// </summary>
public sealed class HostedLostNoticesTests
{
    private static readonly DateTimeOffset Reaped = DateTimeOffset.FromUnixTimeMilliseconds(1_765_000_000_000);

    private sealed class FakeLostAndFound : IHostLostAndFound
    {
        public List<HostLostEntry> Entries { get; } = [];
        public long Told { get; set; }
        public int Lists { get; private set; }
        public List<long> Marks { get; } = [];

        public Task<IReadOnlyList<HostLostEntry>?> Lost(string steamId)
        {
            Lists++;
            return Task.FromResult<IReadOnlyList<HostLostEntry>?>([.. Entries]);
        }

        public Task<long?> ToldUpTo(string steamId) => Task.FromResult<long?>(Told);

        public Task<bool> SetToldUpTo(string steamId, long unixMs)
        {
            Marks.Add(unixMs);
            Told = unixMs;
            return Task.FromResult(true);
        }
    }

    private sealed class Clock : IGameClock
    {
        public float Now { get; set; } = 100f;
    }

    private sealed class NoHooks : IHooks<IItemLedgerHook>
    {
        public IReadOnlyList<IItemLedgerHook> All => [];
        public void Each(string what, Action<IItemLedgerHook> call) { }
    }

    private sealed class NoLog : ILog
    {
        public void Msg(string message) { }
        public void Warning(string message) { }
    }

    private sealed record Kit(DownedRig Rig, FakeLostAndFound Host, Clock Clock, HostedLostNotices Notices);

    private static Kit Make(bool hosted = true)
    {
        var rig = new DownedRig();
        var host = new FakeLostAndFound();
        var clock = new Clock();
        IItemLedger ledger = hosted ? new HostedItemLedger(rig.Heroes.Rules, new NoHooks(), new FakeHostItems(rig.Heroes.Rules), new NoLog()) : rig.Ledger;
        return new Kit(rig, host, clock, new HostedLostNotices(ledger, rig.Heroes.Heroes, rig.Keys, host, rig.Graves, clock));
    }

    private static List<string> Notices(DownedRig rig) =>
        [.. rig.Messages.Calls.Where(c => c.Member == "UserMessages.Send" && (string)c.Arg(0)! == "TF2.Descent:notice")
            .Select(c => System.Text.Encoding.UTF8.GetString((byte[])c.Arg(4)!))];

    [Fact]
    public void An_entry_newer_than_the_mark_is_untold_and_moves_the_mark_to_the_newest()
    {
        var lost = new[] { new HostLostEntry("a", Reaped, "lvl"), new HostLostEntry("b", Reaped.AddSeconds(1), "lvl") };

        Assert.Equal((Reaped.AddSeconds(1).ToUnixTimeMilliseconds(), 2), HostedLostNotices.Untold(lost, Reaped.ToUnixTimeMilliseconds() - 1));
    }

    [Fact]
    public void No_entry_newer_than_the_mark_is_nothing_to_tell()
    {
        var lost = new[] { new HostLostEntry("a", Reaped, "lvl") };

        Assert.Null(HostedLostNotices.Untold(lost, Reaped.ToUnixTimeMilliseconds()));
    }

    [Fact]
    public async Task A_hero_whose_corpse_the_host_reaped_is_told_once_he_stands_and_his_mark_moves()
    {
        var k = Make();
        k.Host.Entries.Add(new HostLostEntry("a", Reaped, "lvl"));
        int before = Notices(k.Rig).Count;

        await k.Notices.Ask(k.Rig.Key(A));
        k.Rig.Graves.Think();
        await k.Notices.Ask(k.Rig.Key(A));
        k.Rig.Graves.Think();

        Assert.Single(Notices(k.Rig).Skip(before), n => n.Contains(HeroCorpses.LostTokenNoFee, StringComparison.Ordinal));
        Assert.Equal([Reaped.ToUnixTimeMilliseconds()], k.Host.Marks);
    }

    [Fact]
    public async Task An_entry_he_was_told_of_tells_him_nothing()
    {
        var k = Make();
        k.Host.Entries.Add(new HostLostEntry("a", Reaped, "lvl"));
        k.Host.Told = Reaped.ToUnixTimeMilliseconds();
        int before = Notices(k.Rig).Count;

        await k.Notices.Ask(k.Rig.Key(A));
        k.Rig.Graves.Think();

        Assert.Empty(Notices(k.Rig).Skip(before));
        Assert.Empty(k.Host.Marks);
    }

    [Fact]
    public void The_heroes_here_are_asked_once_an_interval()
    {
        var k = Make();

        k.Notices.OnThink(0.1f);
        k.Clock.Now += HostedLostNotices.Interval - 1;
        k.Notices.OnThink(0.1f);
        int inInterval = k.Host.Lists;
        k.Clock.Now += 1;
        k.Notices.OnThink(0.1f);

        int here = k.Rig.Heroes.Heroes.All.Count;
        Assert.True(here > 0, "the stimulus: heroes stand here");
        Assert.Equal((here, 2 * here), (inInterval, k.Host.Lists));
    }

    [Fact]
    public void Unhosted_nothing_is_asked()
    {
        var k = Make(hosted: false);

        k.Notices.OnThink(0.1f);

        Assert.Equal(0, k.Host.Lists);
    }
}
