using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The timer behind a replay (<see cref="AutoplayRunner"/>): waiting out each step on a wait it is
/// handed, ending when a step says so, and cancelling its wait when it is stopped, restarted or
/// disposed.
/// </summary>
public class AutoplayRunnerTests
{
    [Fact]
    public async Task The_runner_waits_out_each_step_and_ends_when_a_step_says_so()
    {
        var waits = new AutoplayWaits();
        using var runner = new AutoplayRunner { Wait = waits.Wait };
        var steps = 0;

        var run = runner.Start(TimeSpan.FromSeconds(1), _ => Task.FromResult(++steps < 3 ? TimeSpan.FromSeconds(2) : (TimeSpan?)null));

        Assert.True(runner.Running);
        Assert.Same(run, runner.Run);
        Assert.Equal(1, waits.Count);
        Assert.Equal(TimeSpan.FromSeconds(1), waits.Delay(0));
        Assert.Equal(0, steps);

        waits.Release(0);
        await waits.WaitFor(2);
        Assert.Equal(1, steps);
        Assert.Equal(TimeSpan.FromSeconds(2), waits.Delay(1));

        waits.Release(1);
        await waits.WaitFor(3);
        waits.Release(2);
        await run.WaitAsync(AutoplayWaits.SafetyNet);

        Assert.False(runner.Running);
        Assert.Equal(3, steps);
        Assert.Equal(3, waits.Count);
        Assert.False(waits.Cancelled(2));
    }

    [Fact]
    public void Cancel_and_dispose_cancel_the_wait_and_a_new_start_cancels_the_last()
    {
        var waits = new AutoplayWaits();
        var runner = new AutoplayRunner { Wait = waits.Wait };
        var stepped = false;
        Func<CancellationToken, Task<TimeSpan?>> step = _ => { stepped = true; return Task.FromResult<TimeSpan?>(TimeSpan.Zero); };

        runner.Start(TimeSpan.FromSeconds(1), step);
        runner.Cancel();
        Assert.True(waits.Cancelled(0));
        Assert.False(runner.Running);

        runner.Start(TimeSpan.FromSeconds(1), step);
        runner.Start(TimeSpan.FromSeconds(1), step);
        Assert.True(waits.Cancelled(1));
        Assert.False(waits.Cancelled(2));

        runner.Dispose();
        Assert.True(waits.Cancelled(2));
        Assert.False(stepped);
    }

    [Fact]
    public async Task A_step_is_handed_the_run_s_token_and_a_step_after_a_cancel_does_not_go_on()
    {
        var waits = new AutoplayWaits();
        using var runner = new AutoplayRunner { Wait = waits.Wait };
        var cancelledInStep = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var run = runner.Start(TimeSpan.Zero, token =>
        {
            // The component is paused while the step is queued on its dispatcher.
            runner.Cancel();
            cancelledInStep.TrySetResult(token.IsCancellationRequested);
            return Task.FromResult<TimeSpan?>(TimeSpan.Zero);
        });

        waits.Release(0);
        Assert.True(await cancelledInStep.Task.WaitAsync(AutoplayWaits.SafetyNet));
        await run.WaitAsync(AutoplayWaits.SafetyNet);
        Assert.False(runner.Running);
        Assert.Equal(1, waits.Count);
    }

    /// <summary>
    /// The graphic goes while a step is queued on its dispatcher (the wait is over, the step not yet
    /// run): when the step comes back with a wait, the run asks for none, and ends.
    /// </summary>
    [Fact]
    public async Task Disposed_while_a_step_is_queued_the_run_asks_for_no_further_wait()
    {
        var waits = new AutoplayWaits();
        var runner = new AutoplayRunner { Wait = waits.Wait };
        var queued = new TaskCompletionSource<TimeSpan?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var run = runner.Start(TimeSpan.Zero, _ =>
        {
            reached.TrySetResult();
            return queued.Task;
        });

        waits.Release(0);
        await reached.Task.WaitAsync(AutoplayWaits.SafetyNet);

        runner.Dispose();
        queued.SetResult(TimeSpan.FromSeconds(1));
        await run.WaitAsync(AutoplayWaits.SafetyNet);

        Assert.Equal(1, waits.Count);
        Assert.False(runner.Running);
    }

    /// <summary>
    /// A step that throws ends the run rather than vanishing into a task nobody awaits: the runner
    /// is no longer running, so the graphic can start again, and the failure is handed on.
    /// </summary>
    [Fact]
    public async Task A_step_that_throws_ends_the_run_and_is_handed_on()
    {
        var waits = new AutoplayWaits();
        using var runner = new AutoplayRunner { Wait = waits.Wait };
        var failed = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.Failed = e => { failed.TrySetResult(e); return Task.CompletedTask; };

        var run = runner.Start(TimeSpan.Zero, _ => throw new InvalidOperationException("the step broke"));
        waits.Release(0);

        var error = await failed.Task.WaitAsync(AutoplayWaits.SafetyNet);
        await run.WaitAsync(AutoplayWaits.SafetyNet);

        Assert.Equal("the step broke", error.Message);
        Assert.False(runner.Running);
        Assert.Equal(TaskStatus.RanToCompletion, run.Status);
    }

    /// <summary>A step's own cancellation is a stop, not a failure: nothing is handed on.</summary>
    [Fact]
    public async Task A_step_cancelled_with_the_run_is_not_a_failure()
    {
        var waits = new AutoplayWaits();
        using var runner = new AutoplayRunner { Wait = waits.Wait };
        var failures = 0;
        runner.Failed = _ => { failures++; return Task.CompletedTask; };

        var run = runner.Start(TimeSpan.Zero, token =>
        {
            runner.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.FromResult<TimeSpan?>(null);
        });
        waits.Release(0);
        await run.WaitAsync(AutoplayWaits.SafetyNet);

        Assert.Equal(0, failures);
    }
}
