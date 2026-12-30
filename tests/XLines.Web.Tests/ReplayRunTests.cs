using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>A list run through on a clock the test lets go of: the cases of the Vue desk's useReplay.spec.js.</summary>
public sealed class ReplayRunTests : IDisposable
{
    private static readonly ReplayItem[] Four =
        [new(1, 10), new(2, 10, Scoring: true), new(3, 20), new(4, 20, Scoring: true)];

    /// <summary>A window of the least there is: the cursor goes where the replay says.</summary>
    private sealed class Stage : TimeProvider, IReplayStage
    {
        public IReadOnlyList<ReplayItem> ReplayItems { get; set; } = Four;
        public long? ReplayFrom { get; set; }
        public long? ReplayGroup { get; set; } = 20;
        public ReplayList ReplayFirst { get; set; } = ReplayList.Group;
        public List<long> Shown { get; } = [];
        public int Draws { get; private set; }
        public DateTimeOffset Now { get; set; } = FakeGamecastData.Epoch;

        public ReplayTime ReplayTimeOf(long sequence) => new(1, 1);

        public void PutUp(long sequence)
        {
            Shown.Add(sequence);
            ReplayFrom = sequence;
        }

        public Task DrawAsync(Action step)
        {
            step();
            Draws++;
            return Task.CompletedTask;
        }

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Stage _stage = new();
    private readonly AutoplayWaits _waits = new();
    private readonly ReplayRun _run;

    public ReplayRunTests() => _run = new ReplayRun(_stage, _stage) { Wait = _waits.Wait };

    public void Dispose() => _run.Dispose();

    /// <summary>Lets the wait under way go, and waits for the play after it, or for the run's end.</summary>
    private async Task Next(bool last = false)
    {
        var at = _waits.Count;
        _waits.Release(at - 1);
        if (last)
            await _run.Run.WaitAsync(AutoplayWaits.SafetyNet);
        else
            await _waits.WaitFor(at + 1);
    }

    private string? Running => _run.At is { } at ? ReplayLists.RunningWords(_run.Kind!.Value, at.Index, at.Count) : null;

    [Fact]
    public async Task Steps_a_list_through_a_play_at_a_time_and_holds_on_the_last()
    {
        Assert.True(_run.Start(ReplayList.Scoring));
        Assert.Equal([2L], _stage.Shown);
        Assert.True(_run.Playing);
        Assert.Equal("Scoring play 1 of 2", Running);
        Assert.Equal(TimeSpan.FromSeconds(2), _waits.Delay(0));

        await Next();
        Assert.Equal([2L, 4L], _stage.Shown);

        await Next(last: true);
        Assert.Equal([2L, 4L], _stage.Shown);
        Assert.False(_run.Playing);
        Assert.Equal(ReplayList.Scoring, _run.Kind);

        // One draw a play, and one to say it is over.
        Assert.Equal(2, _stage.Draws);
    }

    [Fact]
    public void A_new_pace_is_kept_to_from_the_play_now_up_and_still_lets_it_land()
    {
        _run.Start(ReplayList.Game);
        _stage.Now += TimeSpan.FromSeconds(0.5);
        _run.Speed = 0.5;
        Assert.True(_waits.Cancelled(0));
        Assert.Equal(TimeSpan.FromSeconds(3.5), _waits.Delay(1));

        _run.Speed = 2;
        Assert.Equal(TimeSpan.FromSeconds(0.75), _waits.Delay(2));
    }

    [Fact]
    public void A_pace_chosen_while_nothing_runs_starts_no_timer_and_an_unknown_one_is_the_usual()
    {
        _run.Start(ReplayList.Game);
        _run.Pause();
        _run.Speed = 2;
        Assert.Equal(1, _waits.Count);
        Assert.True(_waits.Cancelled(0));

        _run.Speed = 7;
        Assert.Equal(1, _run.Speed);
    }

    [Fact]
    public void Pauses_and_goes_on_from_wherever_the_cursor_was_moved_to()
    {
        _run.Start(ReplayList.Game);
        _run.Pause();
        Assert.Equal([1L], _stage.Shown);

        _stage.ReplayFrom = 2;
        Assert.True(_run.Toggle());
        Assert.Equal([1L, 3L], _stage.Shown);
        Assert.True(_run.Playing);
    }

    [Fact]
    public void Plays_the_list_the_graphic_puts_first_when_none_is_held()
    {
        _stage.ReplayGroup = 10;
        _run.Toggle();
        Assert.Equal(ReplayList.Group, _run.Kind);
        Assert.Null(Running);

        _run.Stop();
        (_stage.ReplayFirst, _stage.ReplayFrom) = (ReplayList.Game, null);
        _run.Toggle();
        Assert.Equal(ReplayList.Game, _run.Kind);
    }

    [Fact]
    public void Says_where_it_stands_while_the_cursor_is_on_the_play_it_was_left_on()
    {
        Assert.Null(_run.At);
        _run.Toggle();
        Assert.Equal((0, 2), _run.At);
        _run.Pause();
        _stage.ReplayFrom = 1;
        Assert.Null(_run.At);
    }

    [Fact]
    public void Starts_nothing_from_an_empty_list()
    {
        Assert.False(_run.Start(ReplayList.Turnovers));
        Assert.Empty(_stage.Shown);
        Assert.False(_run.Playing);
        Assert.Equal(0, _waits.Count);
    }

    [Fact]
    public async Task Runs_over_the_plays_as_they_now_are()
    {
        _run.Start(ReplayList.Scoring);
        _stage.ReplayItems = [.. Four[..3], new(4, 20), new(5, 20), new(6, 20, Scoring: true)];
        Assert.Equal("Scoring play 1 of 2", Running);

        await Next();
        Assert.Equal([2L, 6L], _stage.Shown);
        Assert.Equal("Scoring play 2 of 2", Running);

        await Next(last: true);
        Assert.False(_run.Playing);
    }

    [Fact]
    public void Keeps_to_one_timer_however_often_it_is_started_held_and_gone_on_with()
    {
        _run.Start(ReplayList.Game);
        _run.Start(ReplayList.Game);
        _run.Toggle();
        _run.Toggle();
        _run.Speed = 2;
        _run.Speed = 1;
        Assert.Equal([1L, 2L, 3L], _stage.Shown);
        Assert.Single(Enumerable.Range(0, _waits.Count), i => !_waits.Cancelled(i));

        _run.Stop();
        Assert.All(Enumerable.Range(0, _waits.Count), i => Assert.True(_waits.Cancelled(i)));
        Assert.Null(_run.Kind);
        Assert.Null(_run.At);
    }

    [Fact]
    public void Has_nothing_to_go_on_with_where_neither_the_list_held_nor_the_first_holds_a_play()
    {
        _stage.ReplayGroup = 30;
        Assert.False(_run.Ready);
        Assert.False(_run.Toggle());
        Assert.Empty(_stage.Shown);

        // The list held is emptied by a correction: Play runs the first list instead.
        _stage.ReplayGroup = 20;
        _run.Start(ReplayList.Scoring);
        _run.Pause();
        _stage.ReplayItems = [.. Four.Select(i => i with { Scoring = false })];
        Assert.True(_run.Ready);
        Assert.True(_run.Toggle());
        Assert.Equal(ReplayList.Group, _run.Kind);
    }

    [Fact]
    public void Holds_a_list_where_the_cursor_stands_not_running()
    {
        _stage.ReplayFrom = 4;
        _run.Hold(ReplayList.Scoring);
        Assert.Empty(_stage.Shown);
        Assert.False(_run.Playing);
        Assert.Equal("Scoring play 2 of 2", Running);
        Assert.Equal(0, _waits.Count);
    }

    [Fact]
    public async Task Shows_no_more_once_its_window_is_gone()
    {
        _run.Start(ReplayList.Game);
        _run.Dispose();
        Assert.True(_waits.Cancelled(0));
        await _run.Run.WaitAsync(AutoplayWaits.SafetyNet);
        Assert.Equal([1L], _stage.Shown);
    }
}
