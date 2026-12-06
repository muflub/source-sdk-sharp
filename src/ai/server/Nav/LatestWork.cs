namespace SourceSharp.Ai.Server.Nav;

/// <summary>
/// The latest of a series of jobs run off the main thread, one at a time: starting a job cancels and joins the one
/// before it, so a job never outlives the next start or a <see cref="Stop"/>. A level in rooms installs each room it
/// makes ready and starts that room's choke points; a start that only forgot the last job left it writing the cache
/// after the level's shutdown (AiNavRoomsTests' teardown: "Directory not empty", once in four full runs).
/// </summary>
public sealed class LatestWork
{
    private CancellationTokenSource? _cancel;
    private Task? _work;

    /// <summary>
    /// Cancels and joins the job in flight, then runs <paramref name="work"/> on the thread pool with a token of its own. The
    /// job before's fault, if it faulted, is answered (once) and does not stop this one starting.
    /// </summary>
    public Exception? Start(Action<CancellationToken> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        Exception? fault = Stop();
        var cancel = new CancellationTokenSource();
        CancellationToken token = cancel.Token;
        _cancel = cancel;
        _work = Task.Run(() => work(token), token);
        return fault;
    }

    /// <summary>
    /// Cancels the job in flight and waits for it to end: a job that ends by its token's cancellation is what this asks for.
    /// A job that faulted answers its fault, once: the job is forgotten either way, so a fault never sticks to the next start
    /// (a level's navigation is installed after its choke points start).
    /// </summary>
    public Exception? Stop()
    {
        Exception? fault = null;
        try
        {
            _cancel?.Cancel();
            _work?.Wait();
        }
        catch (AggregateException e) when (e.InnerExceptions.All(x => x is OperationCanceledException))
        {
            // What Cancel asks for.
        }
        catch (AggregateException e)
        {
            fault = e.InnerExceptions.Count == 1 ? e.InnerExceptions[0] : e;
        }
        finally
        {
            _cancel?.Dispose();
            _cancel = null;
            _work = null;
        }

        return fault;
    }
}
