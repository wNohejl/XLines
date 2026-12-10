namespace XLines.Web.Components.Snippets;

/// <summary>Where watching back stands.</summary>
public enum AutoplayState { Idle, Playing, Paused }

/// <summary>
/// Watching a graphic's plays back, one at a time (the field's drive, the court's shots: Play and
/// Pause). This holds only where the watching is; the timer is <see cref="AutoplayRunner"/>'s, which
/// asks the graphic for each next step, so the rules are tested without a clock.
///
/// <para>
/// Play starts on the one after where the graphic stands — after the one it paused on, or after the
/// place handed in — and from the first when that is the last or nowhere. Each step moves on one;
/// past the last it stops. A step by hand pauses on that one; Stop (a change of drive or filter)
/// goes back to rest. While it is active, the ones after the one it is on are still to come
/// (<see cref="Ahead"/>).
/// </para>
/// </summary>
public sealed class Autoplay
{
    public AutoplayState State { get; private set; } = AutoplayState.Idle;

    /// <summary>The one it is on; −1 at rest.</summary>
    public int Index { get; private set; } = -1;

    /// <summary>How many it is stepping through.</summary>
    public int Count { get; private set; }

    /// <summary>Whether it is going or paused rather than at rest.</summary>
    public bool Active => State != AutoplayState.Idle;

    /// <summary>Whether it is going.</summary>
    public bool Playing => State == AutoplayState.Playing;

    /// <summary>Whether it is on the last.</summary>
    public bool AtLast => Active && Index == Count - 1;

    /// <summary>
    /// Starts or goes on among <paramref name="count"/>, from <paramref name="from"/> (where the
    /// graphic stands; by default the one it paused on, else nowhere): returns the one it is now on,
    /// or null with nothing to step.
    /// </summary>
    public int? Play(int count, int? from = null)
    {
        if (count <= 0)
        {
            Stop();
            return null;
        }

        var at = from ?? (State == AutoplayState.Paused ? Index : -1);
        Index = at >= 0 && at + 1 < count ? at + 1 : 0;
        Count = count;
        State = AutoplayState.Playing;
        return Index;
    }

    /// <summary>The next, while playing: its index, or null once the last is past and it has stopped.</summary>
    public int? Advance()
    {
        if (State != AutoplayState.Playing)
            return null;

        if (Index + 1 >= Count)
        {
            Stop();
            return null;
        }

        return ++Index;
    }

    /// <summary>Holds where it is.</summary>
    public void Pause()
    {
        if (State == AutoplayState.Playing)
            State = AutoplayState.Paused;
    }

    /// <summary>A step taken by hand to <paramref name="index"/>: if it is active, it pauses there.</summary>
    public void Seek(int index)
    {
        if (State == AutoplayState.Idle)
            return;

        State = AutoplayState.Paused;
        Index = Math.Clamp(index, 0, Math.Max(0, Count - 1));
    }

    /// <summary>Back to rest.</summary>
    public void Stop()
    {
        State = AutoplayState.Idle;
        Index = -1;
        Count = 0;
    }

    /// <summary>Whether the one at <paramref name="index"/> is still to come.</summary>
    public bool Ahead(int index) => Active && index > Index;
}

/// <summary>
/// The timer behind <see cref="Autoplay"/>: waits out a step, then asks the graphic for the next,
/// which does it (on its own dispatcher) and says how long to wait on it, or null to end. One run at
/// a time: a new start, <see cref="Cancel"/> or <see cref="Dispose"/> cancels the wait under way.
/// The wait is <see cref="Task.Delay(TimeSpan, CancellationToken)"/> unless a test hands in its own
/// (<see cref="Wait"/>), so stepping is tested without real time.
///
/// <para>
/// A step that throws ends the run: it is let go of, so <see cref="Running"/> is false and a new
/// Play starts afresh, and the exception is handed to <see cref="Failed"/>, where the graphic puts
/// its stepper back at rest and logs it. Nothing is swallowed by the run's task, which nobody but a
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
    /// the graphic puts its stepper back at rest on its own dispatcher.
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
            // Paused, stopped, restarted, or the graphic went.
        }
        catch (ObjectDisposedException)
        {
            // The graphic's renderer went with the circuit.
        }
        catch (Exception error)
        {
            // A step that broke: the run is over, and the graphic is told so its stepper rests.
            failure = error;
        }

        // Only this run's own failure: one cancelled or replaced since is no longer the graphic's.
        if (failure is null || !LetGo(going) || Failed is not { } failed)
            return;

        try
        {
            await failed(failure);
        }
        catch (ObjectDisposedException)
        {
            // The graphic went while it was being told.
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
