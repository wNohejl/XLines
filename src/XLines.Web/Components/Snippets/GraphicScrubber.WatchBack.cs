using Microsoft.Extensions.Logging;

namespace XLines.Web.Components.Snippets;

/// <summary>
/// Watching back, written once for every graphic that does it: Play, Pause, a step by hand and
/// Stop over <see cref="GraphicScrubber.Autoplay"/>, and the one step loop the timer
/// (<see cref="GraphicScrubber.Runner"/>) runs. The loop is the same for the field's drive and the
/// court's shots — on the graphic's dispatcher, nothing once the run is called off, the next step
/// shown, its wait worked out, a redraw — so it lives here, and a graphic says only what is its
/// own through its hooks: how a step is shown (<see cref="ShowStep"/>), how long it is stayed on
/// (<see cref="StepPace"/>), whether the run stops on its last step or waits it out
/// (<see cref="StopsOnLast"/>), and, where it needs them, what is let go as the run starts
/// (<see cref="WatchStarted"/>) and once it is over (<see cref="WatchEnded"/>). Where Play starts
/// from is the graphic's too, handed to <see cref="StartWatching"/>. A graphic that does not watch
/// back (the game flow) overrides none of them and calls none of this.
/// </summary>
public abstract partial class GraphicScrubber
{
    // ---- What each graphic says about its watching back ------------------------------------------

    /// <summary>Shows the step at <paramref name="index"/>: the graphic's slider, and the play flying, go to it.</summary>
    protected virtual void ShowStep(int index)
    {
    }

    /// <summary>
    /// How long watching back stays on the step at <paramref name="index"/>, asked just after it is
    /// shown, so a graphic may measure what showing it set going (the court's flight).
    /// </summary>
    protected virtual TimeSpan StepPace(int index) => TimeSpan.Zero;

    /// <summary>
    /// Whether the run is over the moment its last step is shown (the field: the drive's last play
    /// stands with its result, and Play is offered at once), rather than once the last step has been
    /// waited out like the rest (the court, which then shows itself whole).
    /// </summary>
    protected virtual bool StopsOnLast => false;

    /// <summary>Watching back came to its end by itself: the graphic lets go of what only watching held.</summary>
    protected virtual void WatchEnded()
    {
    }

    /// <summary>Watching back is about to show its first step: the graphic lets go of what would stand in its way.</summary>
    protected virtual void WatchStarted()
    {
    }

    /// <summary>Watching back ended by itself on a step that broke: the graphic lets go of what it was playing out.</summary>
    protected virtual void AutoplayStopped()
    {
    }

    // ---- Play, Pause, a step by hand, Stop ---------------------------------------------------------

    /// <summary>
    /// Play among <paramref name="count"/> steps, from the one after <paramref name="from"/> (where
    /// the graphic stands), or by default after the one it paused on (<see cref="Autoplay.Play"/>):
    /// the first is shown at once and the timer goes on from it. False with nothing to watch.
    /// </summary>
    protected bool StartWatching(int count, int? from = null)
    {
        if (Autoplay.Play(count, from) is not { } first)
            return false;

        WatchStarted();
        ShowStep(first);

        // One step to watch, and it is already the last: there is nothing to wait for.
        if (StopsOnLast && Autoplay.AtLast)
        {
            Autoplay.Stop();
            WatchEnded();
            return true;
        }

        Runner.Start(StepPace(first), WatchOnAsync);
        return true;
    }

    /// <summary>
    /// Holds watching back where it stands — Pause, or a step by hand to <paramref name="at"/>,
    /// which pauses on that step instead — and calls off the wait under way. False when nothing was
    /// being watched, so there was nothing to hold.
    /// </summary>
    protected bool PauseWatching(int? at = null)
    {
        // The timer runs only while watching is active (it is started by Play and let go with it),
        // so at rest there is no wait to call off either.
        if (!Autoplay.Active)
            return false;

        Runner.Cancel();
        if (at is { } index)
            Autoplay.Seek(index);
        else
            Autoplay.Pause();
        return true;
    }

    /// <summary>Stops watching back: the wait under way is called off and the stepper is back at rest.</summary>
    protected void StopWatching()
    {
        Runner.Cancel();
        Autoplay.Stop();
    }

    /// <summary>
    /// One step of watching back, once the step before has been waited out: the next is shown and
    /// its wait handed back; past the end — on the last, for a graphic that <see cref="StopsOnLast"/>
    /// — the run is over, and no wait.
    /// </summary>
    private async Task<TimeSpan?> WatchOnAsync(CancellationToken stop)
    {
        TimeSpan? wait = null;
        await InvokeAsync(() =>
        {
            // Paused, stopped or restarted while this step was queued on the dispatcher.
            if (stop.IsCancellationRequested)
                return;

            if (Autoplay.Advance() is { } next)
            {
                ShowStep(next);
                if (StopsOnLast && Autoplay.AtLast)
                {
                    Autoplay.Stop();
                    WatchEnded();
                }
                else
                {
                    wait = StepPace(next);
                }
            }
            else
            {
                WatchEnded();
            }

            StateHasChanged();
        });

        return wait;
    }

    /// <summary>A step threw (<see cref="AutoplayRunner.Failed"/>): logged, the stepper back at rest, and the graphic told.</summary>
    private async Task OnAutoplayFailedAsync(Exception error)
    {
        Loggers.CreateLogger(GetType()).LogWarning(error, "Watching back on the {Graphic} stopped: a step failed", GetType().Name);
        await InvokeAsync(() =>
        {
            Autoplay.Stop();
            AutoplayStopped();
            StateHasChanged();
        });
    }
}
