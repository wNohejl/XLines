namespace XLines.Web.Tests.Support;

/// <summary>
/// A wait for <see cref="XLines.Web.Components.Snippets.AutoplayRunner"/> that the test lets go of,
/// one per step, so a graphic watching back is stepped without sleeping on real time: each wait is
/// recorded with its delay and token, and finishes only when <see cref="Release"/> is called, or is
/// cancelled with its token.
/// </summary>
public sealed class AutoplayWaits
{
    /// <summary>How long a test waits for the runner before it fails: a net under a signal, never a pace.</summary>
    public static readonly TimeSpan SafetyNet = TimeSpan.FromSeconds(10);

    private readonly List<(TaskCompletionSource Done, TimeSpan Delay, CancellationToken Token)> _waits = [];
    private readonly List<(int Count, TaskCompletionSource Reached)> _watchers = [];

    public int Count { get { lock (_waits) return _waits.Count; } }

    public Task Wait(TimeSpan delay, CancellationToken token)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        token.Register(() => done.TrySetCanceled(token));
        lock (_waits)
        {
            _waits.Add((done, delay, token));
            foreach (var watcher in _watchers.Where(w => w.Count <= _waits.Count).ToList())
            {
                _watchers.Remove(watcher);
                watcher.Reached.TrySetResult();
            }
        }

        return done.Task;
    }

    public void Release(int index) { lock (_waits) _waits[index].Done.TrySetResult(); }

    public TimeSpan Delay(int index) { lock (_waits) return _waits[index].Delay; }

    public bool Cancelled(int index) { lock (_waits) return _waits[index].Token.IsCancellationRequested; }

    /// <summary>
    /// Until <paramref name="count"/> waits have been asked for (the runner asks for the next on
    /// another thread): a signal set by the wait that makes the count, with <see cref="SafetyNet"/>
    /// only as a bound should it never come.
    /// </summary>
    public async Task WaitFor(int count)
    {
        Task reached;
        lock (_waits)
        {
            if (_waits.Count >= count)
                return;

            var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _watchers.Add((count, signal));
            reached = signal.Task;
        }

        try
        {
            await reached.WaitAsync(SafetyNet);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException($"Expected {count} waits, saw {Count}.");
        }
    }
}
