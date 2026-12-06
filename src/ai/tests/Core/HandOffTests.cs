using System.Diagnostics;
using Xunit;

namespace SourceSharp.Ai.Tests.Core;

/// <summary>
/// §8.2's hand-off facts over the pooled transport (§2.5, §2.7): a brain that
/// stalls for a second never holds up the main thread; its lane drops steps it
/// can no longer run in time, counted, never running one on a newer view;
/// every event pushed is processed in the end; results come back in
/// hand-over order. (The applier's halves are BotCommandApplierTests':
/// AnExpiredIntentIsDroppedAndTheBotHolds, AWeaponIsSelectedBySlotExactlyOnce,
/// ADeadBotDropsItsIntentAndPressesFireToRespawn.)
/// </summary>
public sealed class HandOffTests
{
    // Slot 2 decides where (tick + 2) % 6 == 0: 4, 10, 16, ...
    private static readonly ActorId Bot = new(2, 1);
    private static readonly ActorId Other = new(3, 1);
    private static readonly byte[] Medium = [4, 4, 4, 3, 3, 3, 4, 3, 4, 3];

    /// <summary>A decider that sleeps through one decide, and notes every tick it ran at.</summary>
    private sealed class Stall(int at, int sleepMs) : IDecider
    {
        public List<(Tick Tick, Tick ViewTick)> Ran { get; } = new();

        public BtTrace Trace { get; } = new();

        public DoingRecord Doing => default;

        public IReadOnlyList<string> NodeNames => [];

        public IReadOnlyList<int> NodeBranches => [];

        public IntentCommand Decide(Tick tick, PerceivedView view, int seq)
        {
            Ran.Add((tick, view.Tick));
            if (tick.Value == at)
                Thread.Sleep(sleepMs);
            return IntentCommand.Hold(view.Bot, tick, seq);
        }
    }

    private static AiSession Pooled(AiWorkerPool pool, Func<BrainSetup, IDecider?> deciders, int slots = 8)
        => new(new PooledTransport(pool), new NoRecording(), slots, 4)
        {
            World = MemoryWorld.Empty(),
            Curves = SourceSharp.Ai.Tests.Skills.Curves.Game(),
            Deciders = deciders,
        };

    private static double Publish(AiSession s, int tick, params ActorId[] bots)
    {
        long start = Stopwatch.GetTimestamp();
        AiSnapshot snap = s.Snapshots.BeginWrite(new Tick(tick));
        foreach (ActorId bot in bots)
            snap.Add(bot, new SelfState(default, default, default, 100, 0, 0, 0, 0, SelfFlags.Alive));
        s.Publish(snap);
        return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    [Fact]
    public void ASecondsStallNeverHoldsUpTheMainThreadAndLosesNoEvent()
    {
        using var pool = new AiWorkerPool();
        pool.Start(1);
        Stall? stall = null;
        AiSession s = Pooled(pool, setup => stall = new Stall(at: 10, sleepMs: 1000));
        s.AddBot(Bot, 1, Medium);

        double before = 0, during = 0;
        // Through tick 94, a decide tick of slot 2's, so no event waits at the end.
        for (int t = 1; t <= 94; t++)
        {
            s.Push(AiEvent.SoundHeard(Bot, new Tick(t), SoundKind.Footstep, new AiVector(t, 0, 0), 0.5f, ActorId.None, -1));
            double ms = Publish(s, t, Bot);
            if (t < 10)
                before = Math.Max(before, ms);
            else
                during = Math.Max(during, ms);
        }

        Assert.True(s.Counters.InFlight > 0, "the control: the stalled step was still running when the main thread moved on");
        s.Drain(wait: true);

        // Measured, not asserted zero: the main thread's publish stayed far
        // inside the stall (it never waited for the second).
        Assert.True(during < 250, $"a publish during the stall took {during:F1} ms (before it: {before:F1} ms)");
        Assert.True(s.Counters.StepsSkipped > 0, "the late lane dropped steps it could not run in time");
        Assert.Equal(0, s.Counters.StepsFaulted);
        Assert.All(stall!.Ran, r => Assert.Equal(r.Tick, r.ViewTick));
        Assert.Equal(s.Counters.EventsIn, s.Counters.EventsProcessed);
        Assert.Equal(94L, s.Counters.EventsProcessed);
    }

    /// <summary>The tick the bot's latest intent is from, or -1 for none yet.</summary>
    private static int LatestFrom(AiSession s) => s.TryLatestIntent(Bot.Slot, out IntentCommand intent) ? intent.FromTick.Value : -1;

    /// <summary>
    /// In lockstep (<c>ai_lockstep 1</c>) a pooled step lands at the first take-back after its tick, however slow its worker:
    /// slot 2's decide at tick 4 sleeps 300 ms, and the publish of tick 5 comes back with its intent, waited for and counted.
    /// </summary>
    [Fact]
    public void InLockstepASlowStepLandsTheTickAfterItsHandOver()
    {
        using var pool = new AiWorkerPool();
        pool.Start(1);
        AiSession s = Pooled(pool, _ => new Stall(at: 4, sleepMs: 300));
        s.Lockstep = true;
        s.AddBot(Bot, 1, Medium);
        for (int t = 1; t <= 4; t++)
            Publish(s, t, Bot);

        Publish(s, 5, Bot);

        Assert.Equal(4, LatestFrom(s));
        Assert.Equal(1L, s.Counters.LockstepWaits);
        Assert.Equal(0, s.Counters.InFlight);
    }

    /// <summary>Out of lockstep the same slow step has not landed at tick 5 (the control: lockstep is what waited for it).</summary>
    [Fact]
    public void OutOfLockstepASlowStepHasNotLandedTheTickAfter()
    {
        using var pool = new AiWorkerPool();
        pool.Start(1);
        AiSession s = Pooled(pool, _ => new Stall(at: 4, sleepMs: 300));
        s.AddBot(Bot, 1, Medium);
        for (int t = 1; t <= 5; t++)
            Publish(s, t, Bot);

        Assert.Equal(-1, LatestFrom(s));
        Assert.Equal(1, s.Counters.InFlight);
        s.Drain(wait: true);
        Assert.Equal(4, LatestFrom(s));
    }

    /// <summary>
    /// In lockstep a step never lands at its own tick, however soon its worker is done: the main thread's take-backs within
    /// tick 4 (the binding's, before its drives) leave it, and tick 5's takes it. Out of lockstep the finished step lands at once.
    /// </summary>
    [Theory]
    [InlineData(true, -1)]
    [InlineData(false, 4)]
    public void InLockstepAFinishedStepWaitsForTheNextTick(bool lockstep, int landedAtItsTick)
    {
        using var pool = new AiWorkerPool();
        pool.Start(1);
        AiSession s = Pooled(pool, _ => new Stall(at: -1, sleepMs: 0));
        s.Lockstep = lockstep;
        s.AddBot(Bot, 1, Medium);
        for (int t = 1; t <= 4; t++)
            Publish(s, t, Bot);
        Assert.True(SpinWait.SpinUntil(() => pool.Ran >= 1, TimeSpan.FromSeconds(10)), "the control: the worker finished tick 4's step");

        s.Drain();

        Assert.Equal(landedAtItsTick, LatestFrom(s));
        Publish(s, 5, Bot);
        Assert.Equal(4, LatestFrom(s));
    }

    /// <summary>
    /// In lockstep the game's own work is settled once a tick, after every earlier step is back and before the tick's are
    /// handed over: at tick 5 the slow step of tick 4 has landed and nothing is in flight; out of lockstep it is never run.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InLockstepTheGamesWorkIsSettledEachTickAfterTheEarlierSteps(bool lockstep)
    {
        using var pool = new AiWorkerPool();
        pool.Start(1);
        AiSession s = Pooled(pool, _ => new Stall(at: 4, sleepMs: 200));
        var settled = new List<(int Landed, int InFlight)>();
        s.Lockstep = lockstep;
        s.LockstepSettle = () => settled.Add((LatestFrom(s), s.Counters.InFlight));
        s.AddBot(Bot, 1, Medium);
        for (int t = 1; t <= 5; t++)
            Publish(s, t, Bot);
        s.Drain(wait: true);

        if (lockstep)
            Assert.Equal([(-1, 0), (-1, 0), (-1, 0), (-1, 0), (4, 0)], settled);
        else
            Assert.Empty(settled);
    }

    /// <summary>A decider that sleeps through one decide and says when that decide has finished.</summary>
    private sealed class SlowDone(int at, int sleepMs) : IDecider
    {
        public volatile bool Done;

        public BtTrace Trace { get; } = new();

        public DoingRecord Doing => default;

        public IReadOnlyList<string> NodeNames => [];

        public IReadOnlyList<int> NodeBranches => [];

        public IntentCommand Decide(Tick tick, PerceivedView view, int seq)
        {
            if (tick.Value == at)
            {
                Thread.Sleep(sleepMs);
                Done = true;
            }

            return IntentCommand.Hold(view.Bot, tick, seq);
        }
    }

    /// <summary>
    /// In lockstep a tick's start finishes the step still on a worker (at the real speed it finishes in the engine's wait
    /// between ticks; a server in the benchmark mode has none), and leaves it to land where the take-back lands it: the
    /// slow decide of tick 4 is done after FinishInFlight, counted, but not yet the bot's intent.
    /// </summary>
    [Fact]
    public void InLockstepATickStartFinishesTheStepStillRunningWithoutLandingIt()
    {
        using var pool = new AiWorkerPool();
        pool.Start(1);
        SlowDone? slow = null;
        AiSession s = Pooled(pool, _ => slow = new SlowDone(at: 4, sleepMs: 300));
        s.Lockstep = true;
        s.AddBot(Bot, 1, Medium);
        for (int t = 1; t <= 4; t++)
            Publish(s, t, Bot);
        Assert.False(slow!.Done, "the control: the step was still running when the tick ended");

        s.FinishInFlight();

        Assert.True(slow.Done);
        Assert.Equal(1L, s.Counters.TickStartWaits);
        Assert.Equal(-1, LatestFrom(s));
        Assert.Equal(1, s.Counters.InFlight);
        Publish(s, 5, Bot);
        Assert.Equal(4, LatestFrom(s));
    }

    /// <summary>
    /// In lockstep a step finished at a tick's start lands at that tick's first take-back (the binding's, before its
    /// drives), where at the real speed a step done in the wait between ticks lands: tick 4's step is the bot's intent
    /// before tick 5's publish. Without the tick's start the same take-back leaves it (the control).
    /// </summary>
    [Theory]
    [InlineData(true, 4)]
    [InlineData(false, -1)]
    public void InLockstepAStepFinishedAtATicksStartLandsAtItsFirstTakeBack(bool tickStart, int landed)
    {
        using var pool = new AiWorkerPool();
        pool.Start(1);
        AiSession s = Pooled(pool, _ => new SlowDone(at: 4, sleepMs: 100));
        s.Lockstep = true;
        s.AddBot(Bot, 1, Medium);
        for (int t = 1; t <= 4; t++)
            Publish(s, t, Bot);
        if (tickStart)
            s.FinishInFlight();
        else
            Assert.True(SpinWait.SpinUntil(() => pool.Ran >= 1, TimeSpan.FromSeconds(10)), "the control: the worker finished tick 4's step");

        s.Drain();

        Assert.Equal(landed, LatestFrom(s));
        s.Drain(wait: true);
    }

    /// <summary>
    /// A level's clock restarting (the senses reset the snapshots at a level's start and count from low again) makes
    /// nothing of the old count due early: the new count's step waits for the next tick as ever.
    /// </summary>
    [Fact]
    public void AfterTheClockRestartsAStepWaitsForTheNextTickAgain()
    {
        using var pool = new AiWorkerPool();
        pool.Start(1);
        AiSession s = Pooled(pool, _ => new SlowDone(at: -1, sleepMs: 0));
        s.Lockstep = true;
        s.AddBot(Bot, 1, Medium);
        for (int t = 1; t <= 100; t++)
            Publish(s, t, Bot);
        s.FinishInFlight();
        s.Drain(wait: true);
        long ranBefore = pool.Ran;
        Assert.Equal(100, LatestFrom(s));

        s.Snapshots.Reset();
        for (int t = 1; t <= 4; t++)
            Publish(s, t, Bot);
        Assert.True(SpinWait.SpinUntil(() => pool.Ran > ranBefore, TimeSpan.FromSeconds(10)), "the control: the new count's step at 4 ran");
        s.Drain();

        // Still handed over, not taken back (an intent older than the last level's would not show as the latest).
        Assert.Equal(1, s.Counters.InFlight);
        s.Drain(wait: true);
        Assert.Equal(0, s.Counters.InFlight);
    }

    /// <summary>Out of lockstep a tick's start waits for nothing: the same slow step is still running after it.</summary>
    [Fact]
    public void OutOfLockstepATickStartWaitsForNothing()
    {
        using var pool = new AiWorkerPool();
        pool.Start(1);
        SlowDone? slow = null;
        AiSession s = Pooled(pool, _ => slow = new SlowDone(at: 4, sleepMs: 300));
        s.AddBot(Bot, 1, Medium);
        for (int t = 1; t <= 4; t++)
            Publish(s, t, Bot);

        s.FinishInFlight();

        Assert.False(slow!.Done);
        Assert.Equal(0L, s.Counters.TickStartWaits);
        s.Drain(wait: true);
    }

    /// <summary>
    /// And the game's own work the steps asked for is settled at the tick's start, after they finished: the settle sees the
    /// slow step done, still in flight.
    /// </summary>
    [Fact]
    public void InLockstepATickStartSettlesTheGamesWorkAfterTheStepsFinish()
    {
        using var pool = new AiWorkerPool();
        pool.Start(1);
        SlowDone? slow = null;
        AiSession s = Pooled(pool, _ => slow = new SlowDone(at: 4, sleepMs: 200));
        s.Lockstep = true;
        s.AddBot(Bot, 1, Medium);
        for (int t = 1; t <= 4; t++)
            Publish(s, t, Bot);
        var settled = new List<(bool Done, int InFlight)>();
        s.LockstepSettle = () => settled.Add((slow!.Done, s.Counters.InFlight));

        s.FinishInFlight();

        Assert.Equal([(true, 1)], settled);
        s.Drain(wait: true);
    }

    /// <summary>
    /// A level's end forgets the last level's ticks: when the new level's first decide falls on the tick the old one
    /// last published, the step handed over there still waits for the next tick (not waited for and landed in the
    /// publish that handed it over).
    /// </summary>
    [Fact]
    public void AfterALevelsEndAStepAtTheOldLastTickWaitsForTheNextTick()
    {
        using var pool = new AiWorkerPool();
        pool.Start(1);
        AiSession s = Pooled(pool, _ => new SlowDone(at: 4, sleepMs: 200));
        s.Lockstep = true;
        s.AddBot(Bot, 1, Medium);
        for (int t = 1; t <= 4; t++)
            Publish(s, t, Bot);
        s.FinishInFlight();
        s.Drain(wait: true);
        long waits = s.Counters.LockstepWaits;

        s.Abandon();
        s.Snapshots.Reset();
        s.FinishInFlight();
        Publish(s, 4, Bot);

        Assert.Equal(1, s.Counters.InFlight);
        Assert.Equal(waits, s.Counters.LockstepWaits);
        s.Drain(wait: true);
    }

    /// <summary>
    /// Inline in lockstep (ai_sync 1 with ai_lockstep 1) a tick's start settles nothing: the steps were done when handed
    /// over, and the game's work is settled where the publish settles it, not again on the main thread each tick.
    /// </summary>
    [Fact]
    public void InlineLockstepATickStartSettlesNothing()
    {
        int settles = 0;
        var s = new AiSession(new InlineTransport(), new NoRecording(), 8, 4)
        {
            World = MemoryWorld.Empty(),
            Curves = SourceSharp.Ai.Tests.Skills.Curves.Game(),
            Deciders = _ => new Stall(at: -1, sleepMs: 0),
            Lockstep = true,
            LockstepSettle = () => settles++,
        };
        s.AddBot(Bot, 1, Medium);
        for (int t = 1; t <= 4; t++)
            Publish(s, t, Bot);

        s.FinishInFlight();

        Assert.Equal(0, settles);
        Assert.Equal(0L, s.Counters.TickStartWaits);
    }

    /// <summary>Inline, lockstep changes nothing: the step is done when handed over and lands at its own tick.</summary>
    [Fact]
    public void InlineLockstepLandsAStepAtItsOwnTick()
    {
        var s = new AiSession(new InlineTransport(), new NoRecording(), 8, 4)
        {
            World = MemoryWorld.Empty(),
            Curves = SourceSharp.Ai.Tests.Skills.Curves.Game(),
            Deciders = _ => new Stall(at: -1, sleepMs: 0),
            Lockstep = true,
        };
        s.AddBot(Bot, 1, Medium);
        for (int t = 1; t <= 4; t++)
            Publish(s, t, Bot);

        Assert.Equal(4, LatestFrom(s));
        Assert.Equal(0L, s.Counters.LockstepWaits);
    }

    [Fact]
    public void ResultsComeBackInHandOverOrderWhateverFinishesFirst()
    {
        using var pool = new AiWorkerPool();
        pool.Start(4);
        var order = new List<IntentCommand>();
        var sink = new IntentOrder(order);
        // The bot in slot 2 is slow at its first decide; slot 3's step is quick.
        var s = new AiSession(new PooledTransport(pool), sink, 8, 4)
        {
            World = MemoryWorld.Empty(),
            Curves = SourceSharp.Ai.Tests.Skills.Curves.Game(),
            Deciders = setup => new Stall(at: setup.Bot.Slot == 2 ? 4 : -1, sleepMs: 200),
        };
        s.AddBot(Bot, 1, Medium);
        s.AddBot(Other, 2, Medium);
        for (int t = 1; t <= 30; t++)
            Publish(s, t, Bot, Other);
        s.Drain(wait: true);

        Assert.True(order.Count > 4, "the control: both bots decided");
        for (int i = 1; i < order.Count; i++)
        {
            (int, int) a = (order[i - 1].FromTick.Value, order[i - 1].Bot.Slot), b = (order[i].FromTick.Value, order[i].Bot.Slot);
            Assert.True(a.CompareTo(b) < 0, $"intent {i} ({b}) came back after ({a})");
        }
    }

    /// <summary>
    /// Taking back finished steps allocates nothing: the main thread drains
    /// every tick, so a wait built as a lambda over the peeked step (a closure
    /// made each time the loop's condition ran, 24 bytes a call) charged every
    /// tick even with nothing to wait for.
    /// </summary>
    [Fact]
    public void DrainingAllocatesNothing()
    {
        using var pool = new AiWorkerPool();
        pool.Start(1);
        AiSession s = Pooled(pool, _ => new Stall(at: -1, sleepMs: 0));
        s.AddBot(Bot, 1, Medium);
        for (int t = 1; t <= 12; t++)
            Publish(s, t, Bot);
        s.Drain(wait: true);
        Assert.True(s.Counters.StepsRun > 0, "the control: steps were handed over and taken back");

        Assert.Equal(0L, SteadyAllocation.Measure(() => s.Drain(), 1000));
        Assert.Equal(0L, SteadyAllocation.Measure(() => s.Drain(wait: true), 1000));
    }

    /// <summary>
    /// A level's end (§2.5): the pool stops and is joined (a lane already
    /// running finishes its queue first), and every step handed over is
    /// accounted for, run or counted skipped; none is left in flight.
    /// </summary>
    [Fact]
    public void ALevelsEndAccountsForEveryStepHandedOver()
    {
        using var pool = new AiWorkerPool();
        pool.Start(1);
        AiSession s = Pooled(pool, _ => new Stall(at: 4, sleepMs: 300));
        s.AddBot(Bot, 1, Medium);
        int handed = 0;
        for (int t = 1; t <= 70; t++)
        {
            Publish(s, t, Bot);
            if (DecideSchedule.IsDecideTick(new Tick(t), Bot.Slot))
                handed++;
        }

        Assert.True(s.Counters.InFlight > 0, "the control: steps were in flight at the level's end");
        pool.Stop();
        s.Abandon();
        Assert.Equal(0, pool.Alive);
        Assert.Equal(0, s.Counters.InFlight);
        Assert.Equal(handed, s.Counters.StepsRun + s.Counters.StepsSkipped);
        Assert.True(s.Counters.StepsSkipped > 0, "the lane overflowed behind the stall and said so");
    }

    private sealed class IntentOrder(List<IntentCommand> into) : IAiRecordSink
    {
        public void Intent(in IntentCommand intent) => into.Add(intent);

        public void BotAdded(ActorId bot, ulong seed, ReadOnlySpan<byte> skillLevels) { }

        public void BotRemoved(ActorId bot) { }

        public void DecisionTree(IReadOnlyList<string> names, IReadOnlyList<int> branches) { }

        public void Event(in AiEvent e) { }

        public void Snapshot(AiSnapshot snapshot) { }

        public void UserCmd(in AiUserCmd cmd) { }

        public void Frame(in AiActorFrame frame) { }

        public void Observed(in AiEvent e) { }
    }
}
