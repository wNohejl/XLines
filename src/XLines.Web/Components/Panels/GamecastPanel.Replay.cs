using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using XLines.Core.Entities;
using XLines.Data.Gamecast;
using XLines.Web.Components.Snippets;
using XLines.Web.Services;

namespace XLines.Web.Components.Panels;

/// <summary>
/// Replaying (ADR 0036): the deck's Watch menu runs a list of
/// plays through on the graphic at a pace chosen there: this drive or quarter, the scores, the
/// turnovers, the operator's own moments, or the game on from here. Play and Pause hold it and go on
/// with it, and a move of any other kind made by hand holds it.
///
/// <para>
/// What can be replayed is worked out here, from the field's plays or the court's shots, with how long
/// the graphic takes over each; the list and its one timer are <see cref="ReplayRun"/>'s. Each play is
/// put up by <see cref="PinPlay"/>, so a replayed play is drawn, marked and scored exactly as one
/// stepped to, and the window is drawn once for it.
/// </para>
/// </summary>
public partial class GamecastPanel : IReplayStage
{
    [Inject] private GamecastCue Cue { get; set; } = default!;

    private ReplayRun? _run;

    /// <summary>The window's replay: one, for as long as the window is open.</summary>
    private ReplayRun Replay => _run ??= new ReplayRun(this, Clock) { Failed = OnReplayFailedAsync };

    /// <summary>
    /// How a replay waits out each play. Not a parameter: a render test hands in its own, so a list is
    /// run without waiting.
    /// </summary>
    public Func<TimeSpan, CancellationToken, Task> ReplayWait
    {
        get => Replay.Wait;
        set => Replay.Wait = value;
    }

    /// <summary>Goes up when a play is put up to be played out, though it is the one stood on.</summary>
    private int _take;

    /// <summary>The court's two filters: a replay runs over the shots they keep.</summary>
    private CourtFilter _courtFilter = CourtFilter.None;

    // ---- What can be stood on ------------------------------------------------------------------

    private (object? Plays, IReadOnlyList<CourtShot> Shots) _shots = (null, []);

    /// <summary>Every shot the court places, of the whole game: a rebound chosen only marks its row.</summary>
    private IReadOnlyList<CourtShot> CourtShots()
    {
        var plays = WholePlays;
        if (!ReferenceEquals(_shots.Plays, plays))
        {
            _shots = (plays, _header is { } header && !Shape.HasDrives
                ? CourtTelemetry.Shots(plays, header.Home.Id, header.Away.Id)
                : []);
        }

        return _shots.Shots;
    }

    /// <summary>The first play the graphic can stand on: where a replay of the game opens.</summary>
    private long? FirstPlay
        => _playsOf != GameId ? null
            : Shape.HasDrives ? Steppable() is { Count: > 0 } plays ? plays[0].Sequence : null
            : CourtShots() is { Count: > 0 } shots ? shots[0].Sequence : null;

    private int Walkable => Shape.HasDrives ? Steppable().Count : CourtShots().Count;

    // ---- What a replay runs over (IReplayStage) ------------------------------------------------

    private (object Walk, object Own, CourtFilter Filter, GameStatus? Status, IReadOnlyList<ReplayItem> Items)? _items;

    IReadOnlyList<ReplayItem> IReplayStage.ReplayItems => ReplayItems();

    private IReadOnlyList<ReplayItem> ReplayItems()
    {
        object walk = Shape.HasDrives ? Steppable() : CourtShots();
        var own = OwnMoments();
        if (_items is { } kept && ReferenceEquals(kept.Walk, walk) && ReferenceEquals(kept.Own, own)
            && kept.Filter == _courtFilter && kept.Status == _game?.Status)
            return kept.Items;

        IReadOnlyList<ReplayItem> items = Shape.HasDrives
            ? Steppable().Select(p => new ReplayItem(p.Sequence, WholeDriveOf(p), p.IsScoring, p.IsTurnover, own.ContainsKey(p.Sequence))).ToList()
            : WatchableShots().Select(s => new ReplayItem(s.Sequence, s.Period, s.Made, false, own.ContainsKey(s.Sequence))).ToList();

        _items = (walk, own, _courtFilter, _game?.Status, items);
        return items;
    }

    private IReadOnlyList<CourtShot> ShownShots()
        => CourtShots().Where(s => CourtTelemetry.InPeriod(s.Period, _courtFilter.Period) && CourtTelemetry.Kept(s, _courtFilter.Outcome)).ToList();

    /// <summary>The shots shown that can be watched back: while the game is on, only of the periods over.</summary>
    private IEnumerable<CourtShot> WatchableShots()
    {
        var shown = ShownShots();
        return shown.Take(ReplayLists.WatchableShots(
            shown.Select(s => s.Period).ToList(), WholePlays.Select(p => p.Period),
            live: _game?.Status == GameStatus.Live, final: _game?.Status == GameStatus.Final,
            whole: _courtFilter.Period == CourtTelemetry.AllPeriods));
    }

    /// <summary>
    /// The field's may be a play it does not draw, a timeout from the log, since the next one drawn
    /// still follows it; a drive put up whole is stood on just before its first, so Play goes on from
    /// that drive. A shot the court's filters hide is no place among the shots shown.
    /// </summary>
    long? IReplayStage.ReplayFrom => ReplayFrom;

    private long? ReplayFrom
        => Shape.HasDrives ? _chosenPlay ?? BeforeChosenDrive : _chosenPlay is { } at && ReplayItems().Any(i => i.Sequence == at) ? at : null;

    private long? BeforeChosenDrive
        => _fieldChosen && _fieldDrive is { } drive && Steppable().Find(p => WholeDriveOf(p) == drive) is { } first
            ? first.Sequence - 1 : null;

    long? IReplayStage.ReplayGroup => ReplayGroup;

    /// <summary>"This drive" is the one on the field; "this quarter" the shot stood on's, else the latest's.</summary>
    private long? ReplayGroup
    {
        get
        {
            if (Shape.HasDrives)
                return FieldSequence;

            var items = ReplayItems();
            foreach (var item in items)
            {
                if (item.Sequence == _chosenPlay)
                    return item.Group;
            }

            return items.Count > 0 ? items[^1].Group : null;
        }
    }

    ReplayList IReplayStage.ReplayFirst => Shape.HasDrives ? ReplayList.Group : ReplayList.Game;

    /// <summary>
    /// A field play's seconds are its ball in the air, then its call left up, or a beat where it has
    /// none; a court shot's, its way to the rim, and for a miss a third as long again coming off it.
    /// Read from every play held: watched unspoiled, the rows drawn are a play behind.
    /// </summary>
    ReplayTime IReplayStage.ReplayTimeOf(long sequence)
    {
        var quiet = new ReplayTime(0, GamecastTelemetry.QuietHold);
        if (_header is not { } header || WholePlays.FirstOrDefault(p => p.Sequence == sequence) is not { } play)
            return quiet;

        if (!Shape.HasDrives)
        {
            if (CourtFlight.For(play, header.Home.Id, header.Away.Id) is not { } shot)
                return new ReplayTime(0, CourtFlight.Settle / 1000d);

            var offRim = !shot.Made && !shot.Blocked ? shot.HangMs / 3d : 0;
            return new ReplayTime((shot.HangMs + offRim) / 1000d, CourtFlight.Settle / 1000d);
        }

        if (!WholeDrives.TryGetValue(WholeDriveOf(play), out var drive) || SideOf(drive) is not { } home)
            return quiet;

        var arc = GamecastTelemetry.DriveArcs(WholePlaysOf(drive.Sequence), home).FirstOrDefault(a => a.Sequence == sequence);
        return new ReplayTime(
            arc is null ? 0 : GamecastTelemetry.FlightOf(arc).Seconds,
            PlayCalls.For(play, home) is null ? GamecastTelemetry.QuietHold : GamecastTelemetry.CallHold);
    }

    void IReplayStage.PutUp(long sequence)
    {
        _take++;
        PinPlay(sequence);
    }

    Task IReplayStage.DrawAsync(Action step) => InvokeAsync(() =>
    {
        if (_disposing)
            return;

        step();
        StateHasChanged();
    });

    private Task OnReplayFailedAsync(Exception error) => InvokeAsync(() =>
    {
        Log.LogWarning(error, "Gamecast {GameId}: a replay stopped on a play it could not show", GameId);
        Replay.Pause();
        if (!_disposing)
            StateHasChanged();
    });

    // ---- What the graphics are handed, and ask -------------------------------------------------

    private IReadOnlyList<ReplayRow> _rows = [];

    /// <summary>The Watch menu's rows, the same instance until one changes, so the graphics do not redraw for them.</summary>
    private IReadOnlyList<ReplayRow> ReplayRows()
    {
        var court = !Shape.HasDrives;
        var items = ReplayItems();
        var rows = ReplayLists.Rows(
            Unspoiled ? items.Where(i => i.Sequence <= Until).ToList() : items,
            midway: ReplayLists.IsMidway(items, ReplayFrom),
            group: ReplayGroup,
            court: court,
            mine: OwnBets().Count > 0,
            filtered: court && _courtFilter != CourtFilter.None,
            unspoiled: Unspoiled,
            none: court && _game?.Status == GameStatus.Live && ShownShots().Count > 0 ? "Only quarters that are over" : null);

        return _rows.SequenceEqual(rows) ? _rows : _rows = rows;
    }

    /// <summary>The replay as the field and the court are handed it alike; null with nothing yet to stand on.</summary>
    private ReplayTransport? Transport()
    {
        if (Walkable == 0)
            return null;

        var at = Replay.At;
        return new ReplayTransport(
            ReplayRows(), Replay.Kind, Replay.Speed, Replay.Playing, Replay.Ready, _take, at?.Index,
            at is { } on ? ReplayLists.RunningWords(Replay.Kind!.Value, on.Index, on.Count, court: !Shape.HasDrives, open: Unspoiled) : null,
            BetMoments.WordsAt(OwnMoments(), _chosenPlay, Until),
            Unspoiled, More: Unspoiled && !Shape.HasDrives && NextShot() is not null);
    }

    private void OnTransport(ReplayAsk ask)
    {
        if (ask.List is { } list)
            Replay.Start(list);
        else if (ask.Speed is { } speed)
            Replay.Speed = speed;
        else if (ask.Pause)
            Replay.Pause();
        else
            Replay.Toggle();
    }

    // ---- Moves made by hand, which hold a replay -----------------------------------------------

    /// <summary>A step, a segment or a key on the graphic itself.</summary>
    private void MoveTo(long sequence)
    {
        Replay.Pause();
        PinPlay(sequence);
    }

    /// <summary>The court's filters changed: the list was of the shots they showed, and is let go.</summary>
    private void OnCourtFilter(CourtFilter filter)
    {
        if (filter == _courtFilter)
            return;

        _courtFilter = filter;
        Replay.Stop();
    }

    /// <summary>The court's next shot after the last it has been given, in a game watched unspoiled.</summary>
    private long? NextShot()
    {
        foreach (var item in ReplayItems())
        {
            if (item.Sequence > Until)
                return item.Sequence;
        }

        return null;
    }

    private void StepPastShot()
    {
        Replay.Pause();
        if (NextShot() is { } next)
            PinPlay(next);
    }

    /// <summary>
    /// The court draws a replay as the shots shown with those to come left out, so a shot that changes or
    /// goes from under it ends it. One landing after them changes nothing already drawn.
    /// </summary>
    private void HoldCourtList(IReadOnlyList<ReplayItem> before)
    {
        if (Shape.HasDrives || Replay.Kind is null || before.Count == 0)
            return;

        var now = ReplayItems();
        if (now.Count < before.Count || !before.Select(i => (i.Sequence, i.Scoring)).SequenceEqual(now.Take(before.Count).Select(i => (i.Sequence, i.Scoring))))
            Replay.Stop();
    }

    // ---- A replay asked for from the Replays window --------------------------------------------

    protected override void OnInitialized()
    {
        base.OnInitialized();
        Cue.Asked += OnReplayAsked;
    }

    /// <summary>
    /// "Replay this game" pressed while this window has it: taken at once where the plays are held. One
    /// still loading takes it when they are, but covers the ending now if it is to be unspoiled.
    /// </summary>
    private void OnReplayAsked(int gameId) => _ = InvokeAsync(() =>
    {
        if (_disposing || gameId != GameId || _header is null)
            return;

        if (_loading || _playsOf != GameId)
        {
            if (Cue.Waiting(GameId) is { Unspoiled: true } && _header.GameId == GameId)
                HideEnding();
        }
        else if (!TakeCue())
        {
            return;
        }

        ReportStanding();
        StateHasChanged();
    });

    /// <summary>
    /// Takes what was asked for this game, once its plays are held: the whole game's list at its first
    /// play, waiting for Play. A live game is only followed. Asked for plainly over a game being watched
    /// unspoiled, it starts that over and does not show how it ended.
    /// </summary>
    private bool TakeCue()
    {
        if (Cue.Take(GameId) is not { } asked || _game?.Status != GameStatus.Final)
            return false;

        Replay.Stop();
        if (asked.Unspoiled)
            HideEnding();
        if (FirstPlay is not { } first)
            return true;

        PinPlay(first);
        Replay.Hold(ReplayList.Game);
        return true;
    }
}
