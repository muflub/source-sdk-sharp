using SourceSharp.Ai.Server.Nav;
using Xunit;

namespace SourceSharp.Ai.Tests.ServerNav;

/// <summary>
/// The choke points' worker (<see cref="LatestWork"/>): a level in rooms starts one per room installed, and a start that
/// forgot the job before left it writing the cache after the shutdown (AiNavRoomsTests' teardown race).
/// </summary>
public sealed class LatestWorkTests
{
    /// <summary>Whether a job has ended, written on its thread and read on the test's.</summary>
    private sealed class Ended
    {
        public volatile bool Value;
    }

    /// <summary>A job that runs until its token is cancelled, then a little longer, and says when it has ended.</summary>
    private static Action<CancellationToken> Lingering(ManualResetEventSlim started, Ended ended) => token =>
    {
        started.Set();
        while (!token.IsCancellationRequested)
            Thread.Sleep(1);
        Thread.Sleep(50);
        ended.Value = true;
        token.ThrowIfCancellationRequested();
    };

    /// <summary>Throws <paramref name="fault"/>, saying it is about to.</summary>
    private static void Fault(ManualResetEventSlim faulted, Exception fault)
    {
        faulted.Set();
        throw fault;
    }

    [Fact]
    public void StartingAJobCancelsAndJoinsTheOneBefore()
    {
        var work = new LatestWork();
        using var started = new ManualResetEventSlim();
        var ended = new Ended();
        work.Start(Lingering(started, ended));
        Assert.True(started.Wait(TimeSpan.FromSeconds(10)), "the first job started");

        work.Start(_ => { });

        Assert.True(ended.Value, "the first job had ended when the second started");
        work.Stop();
    }

    [Fact]
    public void StopJoinsTheJobInFlightAndTakesItsCancellationAsAnEnd()
    {
        var work = new LatestWork();
        using var started = new ManualResetEventSlim();
        var ended = new Ended();
        work.Start(Lingering(started, ended));
        Assert.True(started.Wait(TimeSpan.FromSeconds(10)), "the job started");

        work.Stop();

        Assert.True(ended.Value, "the job had ended when Stop returned");
    }

    /// <summary>
    /// A job that faults is answered once and forgotten: the next Stop answers nothing and the next Start runs its job (the
    /// review of r5nav: a fault left in the fields made every later start throw, before the level's navigation installed).
    /// </summary>
    [Fact]
    public void AFaultIsAnsweredOnceAndTheNextJobStillStarts()
    {
        var work = new LatestWork();
        using var faulted = new ManualResetEventSlim();
        work.Start(_ => Fault(faulted, new UnauthorizedAccessException("no cache")));
        Assert.True(faulted.Wait(TimeSpan.FromSeconds(10)), "the first job ran");
        using var ran = new ManualResetEventSlim();

        Exception? fault = work.Start(_ => ran.Set());

        Assert.IsType<UnauthorizedAccessException>(fault);
        Assert.True(ran.Wait(TimeSpan.FromSeconds(10)), "the next job ran");
        Assert.Null(work.Stop());
        Assert.Null(work.Stop());
    }

    [Fact]
    public void StopAnswersAFaultOnce()
    {
        var work = new LatestWork();
        using var faulted = new ManualResetEventSlim();
        work.Start(_ => Fault(faulted, new InvalidOperationException("broken")));
        Assert.True(faulted.Wait(TimeSpan.FromSeconds(10)), "the job ran");
        Assert.IsType<InvalidOperationException>(work.Stop());
        Assert.Null(work.Stop());
    }
}
