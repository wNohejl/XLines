namespace XLines.Web.Components.Snippets;

/// <summary>What a replay runs over, read afresh at every step: the panel answers from where it stands.</summary>
public interface IReplayStage
{
    /// <summary>What can be replayed, in play order.</summary>
    IReadOnlyList<ReplayItem> ReplayItems { get; }

    /// <summary>The play a replay goes on from; null for none.</summary>
    long? ReplayFrom { get; }

    /// <summary>The drive or the period on show.</summary>
    long? ReplayGroup { get; }

    /// <summary>The list Play runs with none held: the field's drive, the court's shots.</summary>
    ReplayList ReplayFirst { get; }

    /// <summary>How long the graphic takes over a play.</summary>
    ReplayTime ReplayTimeOf(long sequence);

    /// <summary>Stands on a play.</summary>
    void PutUp(long sequence);

    /// <summary>Does a step on the window's own dispatcher and draws it once.</summary>
    Task DrawAsync(Action step);
}

/// <summary>
/// Runs a list of plays through on the Gamecast's graphic: the Vue desk's <c>useReplay.js</c>. The
/// panel keeps the cursor and this keeps the time. What is held is the list's name and never its
/// plays, which are read at each step: a play corrected away is passed over, and one that lands
/// meanwhile is run on to.
///
/// <para>
/// It cannot tell a move made by hand from one of its own, so the panel says so: <see cref="Pause"/>
/// for a step, a press or a seek, <see cref="Stop"/> for going back to the game or to another one.
/// One timer (<see cref="AutoplayRunner"/>), one render a play, and nothing left when it is disposed.
/// </para>
/// </summary>
public sealed class ReplayRun(IReplayStage stage, TimeProvider clock) : IDisposable
{
    private readonly AutoplayRunner _runner = new() { Wait = (delay, token) => Task.Delay(delay, clock, token) };

    /// <summary>"This drive" stays the drive it was chosen on.</summary>
    private long? _group;

    /// <summary>The play the list was left on: the last put up, or the one it was held at.</summary>
    private long? _leftOn;

    private DateTimeOffset _since;
    private double _speed = 1;

    /// <summary>The kind of list held; null for none.</summary>
    public ReplayList? Kind { get; private set; }

    public bool Playing { get; private set; }

    /// <summary>How each play is waited out; a render test hands in a wait it lets go of.</summary>
    public Func<TimeSpan, CancellationToken, Task> Wait { get => _runner.Wait; set => _runner.Wait = value; }

    /// <summary>The run under way, finished once it ends; a test awaits it.</summary>
    public Task Run => _runner.Run;

    /// <summary>Called with what a step threw, once the run is let go of.</summary>
    public Func<Exception, Task>? Failed { get => _runner.Failed; set => _runner.Failed = value; }

    /// <summary>The pace: a new one is kept to from the play now up, counting what it has already had.</summary>
    public double Speed
    {
        get => _speed;
        set
        {
            _speed = ReplayLists.Speeds.Contains(value) ? value : 1;
            if (!Playing)
                return;

            var had = clock.GetUtcNow() - _since;
            var left = Dwell() - (had > TimeSpan.Zero ? had : TimeSpan.Zero);
            _ = _runner.Start(left > TimeSpan.Zero ? left : TimeSpan.Zero, StepAsync);
        }
    }

    /// <summary>What Play would run: the list held, or the graphic's first where that holds nothing; else null.</summary>
    private ReplayList? Onward()
    {
        var items = stage.ReplayItems;
        if (Kind is { } held && ReplayLists.HoldsAny(held, items, stage.ReplayGroup))
            return held;

        return ReplayLists.HoldsAny(stage.ReplayFirst, items, stage.ReplayGroup) ? stage.ReplayFirst : null;
    }

    /// <summary>Whether Play and Pause has anything to do.</summary>
    public bool Ready => Playing || Onward() is not null;

    /// <summary>Runs a list, on from the cursor. False, and nothing changed, where it holds no play.</summary>
    public bool Start(ReplayList kind)
    {
        var group = stage.ReplayGroup;
        var list = ReplayLists.PlaylistOf(kind, stage.ReplayItems, stage.ReplayFrom, group);
        if (list.Sequences.Count == 0)
            return false;

        (Kind, _group, Playing) = (kind, group, true);
        PutUp(list.Sequences[list.Start]);
        _ = _runner.Start(Dwell(), StepAsync);
        return true;
    }

    /// <summary>Stops on the play now up and keeps the list, for Play to go on with.</summary>
    public void Pause()
    {
        _runner.Cancel();
        Playing = false;
    }

    /// <summary>Stops, and lets the list go.</summary>
    public void Stop()
    {
        Pause();
        (Kind, _group, _leftOn) = (null, null, null);
    }

    /// <summary>Takes up a list where the cursor stands without running it.</summary>
    public void Hold(ReplayList kind)
    {
        if (!ReplayLists.HoldsAny(kind, stage.ReplayItems, stage.ReplayGroup))
            return;

        Pause();
        (Kind, _group, _leftOn) = (kind, stage.ReplayGroup, stage.ReplayFrom);
    }

    /// <summary>Play and Pause. False where there was nothing to run.</summary>
    public bool Toggle()
    {
        if (!Playing)
            return Onward() is { } kind && Start(kind);

        Pause();
        return true;
    }

    /// <summary>Where it stands in the list held; null once the cursor has been moved off it by hand.</summary>
    public (int Index, int Count)? At
    {
        get
        {
            if (Kind is null || _leftOn is not { } on || on != stage.ReplayFrom)
                return null;

            var sequences = Sequences();
            for (var i = 0; i < sequences.Count; i++)
            {
                if (sequences[i] == on)
                    return (i, sequences.Count);
            }

            return null;
        }
    }

    private IReadOnlyList<long> Sequences()
        => Kind is { } kind ? ReplayLists.PlaylistOf(kind, stage.ReplayItems, null, _group).Sequences : [];

    private TimeSpan Dwell() => ReplayLists.Dwell(_leftOn is { } on ? stage.ReplayTimeOf(on) : new ReplayTime(0, 1), _speed);

    private void PutUp(long sequence)
    {
        (_leftOn, _since) = (sequence, clock.GetUtcNow());
        stage.PutUp(sequence);
    }

    private async Task<TimeSpan?> StepAsync(CancellationToken token)
    {
        TimeSpan? next = null;
        await stage.DrawAsync(() =>
        {
            // Paused, stopped or closed while this step was on its way to the dispatcher.
            if (token.IsCancellationRequested || !Playing)
                return;

            foreach (var sequence in Sequences())
            {
                if (_leftOn is { } on && sequence <= on)
                    continue;

                PutUp(sequence);
                next = Dwell();
                return;
            }

            Playing = false;
        });
        return next;
    }

    public void Dispose()
    {
        Playing = false;
        _runner.Dispose();
    }
}

/// <summary>
/// The panel's replay as a graphic and its deck are handed it. A value, so the graphics' gate
/// (<see cref="RenderGate"/>) redraws them for it only when some of it moved.
/// </summary>
/// <param name="Rows">The menu's rows: the same instance until one changes.</param>
/// <param name="Take">Goes up when a play is put up for its flight to run, though it is the one stood on.</param>
/// <param name="At">Where the replay stands in its list, from 0; null off it.</param>
/// <param name="Running">That place in words, where the deck's own count does not say it.</param>
/// <param name="Moment">What the play stood on did to the operator's bets.</param>
/// <param name="Unspoiled">The rows drawn end at the play stood on.</param>
/// <param name="More">Unspoiled, there is a play after it to step on to.</param>
public readonly record struct ReplayTransport(
    IReadOnlyList<ReplayRow> Rows, ReplayList? List, double Speed, bool Playing, bool Ready, int Take,
    int? At, string? Running, string? Moment, bool Unspoiled, bool More);

/// <summary>What a graphic asks of the panel's replay: a list or a pace chosen in the menu, a hold, or, with none of them, Play and Pause.</summary>
public readonly record struct ReplayAsk(ReplayList? List = null, double? Speed = null, bool Pause = false);

/// <summary>The court's two filters: the period shown (<see cref="CourtTelemetry.AllPeriods"/> for the game) and which shots.</summary>
public readonly record struct CourtFilter(int Period, ShotFilter Outcome)
{
    public static readonly CourtFilter None = new(CourtTelemetry.AllPeriods, ShotFilter.All);
}
