namespace XLines.Web.Components.Snippets;

/// <summary>
/// The timer behind a replay (<see cref="ReplayRun"/>): waits out a step, then asks for the next,
/// which is done (on the window's dispatcher) and says how long to wait on it, or null to end. One run at
/// a time: a new start, <see cref="Cancel"/> or <see cref="Dispose"/> cancels the wait under way.
/// The wait is <see cref="Task.Delay(TimeSpan, CancellationToken)"/> unless a test hands in its own
/// (<see cref="Wait"/>), so stepping is tested without real time.
///
/// <para>
/// A step that throws ends the run: it is let go of, so <see cref="Running"/> is false and a new
/// Play starts afresh, and the exception is handed to <see cref="Failed"/>, where the window
/// puts the replay back at rest and logs it. Nothing is swallowed by the run's task, which nobody but a
/// test awaits (<see cref="Run"/>).
/// </para>
/// </summary>
public sealed class AutoplayRunner : IDisposable
{
    private CancellationTokenSource? _going;

    /// <summary>How each step is waited out; a render test hands in a wait it lets go of.</summary>
    public Func<TimeSpan, CancellationToken, Task> Wait { get; set; } = static (delay, token) => Task.Delay(delay, token);

    /// <summary>
    /// Called with what a step threw (anything but its own cancellation), once the run is let go of:
    /// the window puts the replay back at rest on its own dispatcher.
    /// </summary>
    public Func<Exception, Task>? Failed { get; set; }

    /// <summary>Whether a run is under way.</summary>
    public bool Running => Volatile.Read(ref _going) is not null;

    /// <summary>The latest run, finished once it ends however it ends; a test awaits it rather than polling <see cref="Running"/>.</summary>
    public Task Run { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Starts a run: waits <paramref name="first"/>, then calls <paramref name="step"/> with the run's
    /// token, and goes on for as long as it hands back a wait. Any run before is cancelled. Returns
    /// the run, which never faults: what a step throws goes to <see cref="Failed"/>.
    /// </summary>
    public Task Start(TimeSpan first, Func<CancellationToken, Task<TimeSpan?>> step)
    {
        ArgumentNullException.ThrowIfNull(step);
        Cancel();

        var going = new CancellationTokenSource();
        Volatile.Write(ref _going, going);
        return Run = RunAsync(first, step, going);
    }

    /// <summary>Stops the run under way, cancelling its wait.</summary>
    public void Cancel()
    {
        if (Interlocked.Exchange(ref _going, null) is not { } going)
            return;

        going.Cancel();
        going.Dispose();
    }

    public void Dispose() => Cancel();

    private async Task RunAsync(TimeSpan wait, Func<CancellationToken, Task<TimeSpan?>> step, CancellationTokenSource going)
    {
        var token = going.Token;
        Exception? failure = null;
        try
        {
            while (true)
            {
                await Wait(wait, token);
                if (token.IsCancellationRequested)
                    return;

                var next = await step(token);
                if (token.IsCancellationRequested)
                    return;

                if (next is not { } n)
                {
                    // Over by itself: let go of the run, unless another has taken its place.
                    LetGo(going);
                    return;
                }

                wait = n;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Paused, stopped, restarted, or the window went.
        }
        catch (ObjectDisposedException)
        {
            // The window's renderer went with the circuit.
        }
        catch (Exception error)
        {
            // A step that broke: the run is over, and the window is told so the replay rests.
            failure = error;
        }

        // Only this run's own failure: one cancelled or replaced since is no longer the window's.
        if (failure is null || !LetGo(going) || Failed is not { } failed)
            return;

        try
        {
            await failed(failure);
        }
        catch (ObjectDisposedException)
        {
            // The window went while it was being told.
        }
    }

    /// <summary>Lets go of <paramref name="going"/> when it is still the run under way; false when it was stopped or another took its place.</summary>
    private bool LetGo(CancellationTokenSource going)
    {
        if (!ReferenceEquals(Interlocked.CompareExchange(ref _going, null, going), going))
            return false;

        going.Dispose();
        return true;
    }
}
