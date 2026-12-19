using Bunit;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The watch-back engine both graphics share (GraphicScrubber.WatchBack.cs), on a bench graphic
/// that draws nothing and says only its hooks: the two ends of a run — stopping on the last step
/// (the field) or waiting it out (the court) — where Play starts, a pause and a step by hand
/// calling off the wait, a step that throws putting the stepper back at rest, and the graphic going.
/// Each wait is the test's to let go of (<see cref="AutoplayWaits"/>), so nothing sleeps.
/// </summary>
public class WatchBackTests : DeskTestContext
{
    /// <summary>A graphic over <see cref="Count"/> steps that records what the engine asks of it; the pace of step i is i + 1 seconds.</summary>
    public sealed class Bench : GraphicScrubber
    {
        public int Count { get; set; } = 3;

        public bool StopOnLast { get; set; }

        /// <summary>A step that throws when it is shown, for a run that breaks.</summary>
        public int? Breaks { get; set; }

        public List<int> Shown { get; } = [];

        public int Started { get; private set; }

        public int Ended { get; private set; }

        public int Stopped { get; private set; }

        public AutoplayState State => Autoplay.State;

        public int Index => Autoplay.Index;

        public bool Start(int? from = null) => StartWatching(Count, from);

        public bool Pause(int? at = null) => PauseWatching(at);

        public void Stop() => StopWatching();

        protected override int Steps => Count;

        protected override long SequenceAt(int index) => index + 1;

        protected override bool Shows(long sequence) => true;

        protected override void ShowStep(int index)
        {
            if (index == Breaks)
                throw new InvalidOperationException("the step broke");
            Shown.Add(index);
        }

        protected override TimeSpan StepPace(int index) => TimeSpan.FromSeconds(index + 1);

        protected override bool StopsOnLast => StopOnLast;

        protected override void WatchStarted() => Started++;

        protected override void WatchEnded() => Ended++;

        protected override void AutoplayStopped() => Stopped++;
    }

    private (IRenderedComponent<Bench> Cut, AutoplayWaits Waits) Watch(bool stopOnLast, int count = 3)
    {
        var cut = RenderComponent<Bench>();
        cut.Instance.Count = count;
        cut.Instance.StopOnLast = stopOnLast;
        var waits = new AutoplayWaits();
        cut.Instance.AutoplayWait = waits.Wait;
        return (cut, waits);
    }

    private static Task<T> On<T>(IRenderedComponent<Bench> cut, Func<Bench, T> act)
        => cut.InvokeAsync(() => act(cut.Instance));

    [Fact]
    public async Task A_run_that_stops_on_its_last_step_shows_it_and_waits_no_more()
    {
        var (cut, waits) = Watch(stopOnLast: true);

        Assert.True(await On(cut, b => b.Start()));
        Assert.Equal(new[] { 0 }, cut.Instance.Shown);
        Assert.Equal(1, cut.Instance.Started);
        Assert.Equal(TimeSpan.FromSeconds(1), waits.Delay(0));

        waits.Release(0);
        await waits.WaitFor(2);
        Assert.Equal(TimeSpan.FromSeconds(2), waits.Delay(1));

        waits.Release(1);
        await cut.Instance.AutoplayRun.WaitAsync(AutoplayWaits.SafetyNet);

        Assert.Equal(new[] { 0, 1, 2 }, cut.Instance.Shown);
        Assert.Equal(2, waits.Count);
        Assert.Equal((AutoplayState.Idle, -1), (cut.Instance.State, cut.Instance.Index));
        Assert.Equal(1, cut.Instance.Ended);
        Assert.Equal(0, cut.Instance.Stopped);
    }

    [Fact]
    public async Task A_run_that_waits_out_its_last_step_ends_after_that_wait()
    {
        var (cut, waits) = Watch(stopOnLast: false);

        await On(cut, b => b.Start());
        waits.Release(0);
        await waits.WaitFor(2);
        waits.Release(1);
        await waits.WaitFor(3);

        // The last is shown and still being watched: it is waited out at its own pace.
        Assert.Equal(new[] { 0, 1, 2 }, cut.Instance.Shown);
        Assert.Equal(TimeSpan.FromSeconds(3), waits.Delay(2));
        Assert.Equal((AutoplayState.Playing, 2), (cut.Instance.State, cut.Instance.Index));
        Assert.Equal(0, cut.Instance.Ended);

        waits.Release(2);
        await cut.Instance.AutoplayRun.WaitAsync(AutoplayWaits.SafetyNet);

        Assert.Equal(new[] { 0, 1, 2 }, cut.Instance.Shown);
        Assert.Equal(3, waits.Count);
        Assert.Equal(AutoplayState.Idle, cut.Instance.State);
        Assert.Equal(1, cut.Instance.Ended);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public async Task A_single_step_ends_at_once_or_after_its_wait(bool stopOnLast, int waitsAsked)
    {
        var (cut, waits) = Watch(stopOnLast, count: 1);

        await On(cut, b => b.Start());
        Assert.Equal(new[] { 0 }, cut.Instance.Shown);
        Assert.Equal(waitsAsked, waits.Count);
        Assert.Equal(stopOnLast, cut.Instance.State == AutoplayState.Idle);
        Assert.Equal(stopOnLast ? 1 : 0, cut.Instance.Ended);
    }

    [Fact]
    public async Task Play_starts_after_the_place_handed_in_and_nothing_to_watch_is_no_run()
    {
        var (cut, waits) = Watch(stopOnLast: true, count: 5);

        await On(cut, b => b.Start(from: 2));
        Assert.Equal(new[] { 3 }, cut.Instance.Shown);
        Assert.Equal(TimeSpan.FromSeconds(4), waits.Delay(0));

        await On(cut, b => { b.Stop(); return 0; });
        Assert.True(waits.Cancelled(0));
        Assert.Equal(AutoplayState.Idle, cut.Instance.State);

        cut.Instance.Count = 0;
        Assert.False(await On(cut, b => b.Start()));
        Assert.Equal(1, cut.Instance.Started);
        Assert.Equal(1, waits.Count);
    }

    [Fact]
    public async Task A_pause_calls_off_the_wait_and_Play_goes_on_from_the_step_it_held()
    {
        var (cut, waits) = Watch(stopOnLast: false, count: 4);

        await On(cut, b => b.Start());
        waits.Release(0);
        await waits.WaitFor(2);

        Assert.True(await On(cut, b => b.Pause()));
        Assert.True(waits.Cancelled(1));
        Assert.Equal((AutoplayState.Paused, 1), (cut.Instance.State, cut.Instance.Index));

        await On(cut, b => b.Start());
        Assert.Equal(new[] { 0, 1, 2 }, cut.Instance.Shown);
        Assert.Equal(TimeSpan.FromSeconds(3), waits.Delay(2));
    }

    [Fact]
    public async Task A_step_by_hand_pauses_on_it_and_at_rest_does_nothing()
    {
        var (cut, waits) = Watch(stopOnLast: true, count: 5);
        Assert.False(await On(cut, b => b.Pause(at: 3)));
        Assert.Equal(AutoplayState.Idle, cut.Instance.State);

        await On(cut, b => b.Start());
        Assert.True(await On(cut, b => b.Pause(at: 3)));
        Assert.True(waits.Cancelled(0));
        Assert.Equal((AutoplayState.Paused, 3), (cut.Instance.State, cut.Instance.Index));

        // Play goes on from the step it was moved to.
        await On(cut, b => b.Start());
        Assert.Equal(new[] { 0, 4 }, cut.Instance.Shown);
        Assert.Equal(AutoplayState.Idle, cut.Instance.State);
        Assert.Equal(1, waits.Count);
    }

    [Fact]
    public async Task A_step_that_throws_puts_the_stepper_at_rest_and_tells_the_graphic()
    {
        var (cut, waits) = Watch(stopOnLast: false);
        cut.Instance.Breaks = 1;

        await On(cut, b => b.Start());
        waits.Release(0);
        await cut.Instance.AutoplayRun.WaitAsync(AutoplayWaits.SafetyNet);

        cut.WaitForAssertion(() => Assert.Equal(1, cut.Instance.Stopped));
        Assert.Equal(AutoplayState.Idle, cut.Instance.State);
        Assert.Equal(0, cut.Instance.Ended);
        Assert.Equal(new[] { 0 }, cut.Instance.Shown);
        Assert.Equal(1, waits.Count);

        // A new Play starts afresh.
        cut.Instance.Breaks = null;
        await On(cut, b => b.Start());
        Assert.Equal(new[] { 0, 0 }, cut.Instance.Shown);
        Assert.Equal(2, waits.Count);
    }

    [Fact]
    public async Task The_graphic_going_calls_off_the_wait()
    {
        var (cut, waits) = Watch(stopOnLast: true);

        await On(cut, b => b.Start());

        // The rendered component refuses to be read once disposed; the graphic itself still can be.
        var bench = cut.Instance;
        DisposeComponents();

        Assert.True(waits.Cancelled(0));
        await bench.AutoplayRun.WaitAsync(AutoplayWaits.SafetyNet);
        Assert.Equal(AutoplayState.Idle, bench.State);
        Assert.Equal(0, bench.Ended);
        Assert.Equal(1, waits.Count);
    }
}
