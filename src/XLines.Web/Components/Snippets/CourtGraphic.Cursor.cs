using XLines.Data.Gamecast;

namespace XLines.Web.Components.Snippets;

/// <summary>
/// The court's cursor: the shot it stands on, pinned by Previous and Next or by the window's
/// choice, and the transport's moves (PlaySteps) — the field's cursor (GamecastPanel.Cursor.cs,
/// GamecastDeck) by the court's nouns, a shot in a quarter for a play in a drive.
/// </summary>
public partial class CourtGraphic
{
    /// <summary>
    /// The shot the court stands on — stepped to, or chosen by the window — rather than following
    /// the game; null while it follows. A sequence and not a place among the shots shown: a
    /// correction that adds, removes or reorders a shot before it leaves the pin on its own shot.
    /// </summary>
    private long? _pinnedSequence;

    private bool _pinned => _pinnedSequence is not null;

    /// <summary>
    /// Puts the cursor back on the pinned shot after the shots shown changed or something cleared
    /// the cursor (a filter, a correction, the end of watching back). A pinned shot no longer shown
    /// is let go, and the window told, so it does not go on saying "Reviewing" over a court that
    /// is following the game.
    /// </summary>
    private void Repin()
    {
        if (_pinnedSequence is not { } sequence)
            return;

        var at = IndexShown(sequence);
        if (at >= 0)
        {
            Cursor = at;
            return;
        }

        _ = InvokeAsync(UnpinAsync);
    }

    /// <summary>The window's choice last read, so a redraw that hands the same one back moves nothing.</summary>
    private long? _readChosen;

    /// <summary>
    /// Reads the window's choice when it has moved: onto a shot the court places, which is pinned
    /// (the filters opened to the whole game when they hid it); onto nothing, which lets the pin go.
    /// </summary>
    private void ReadChosen()
    {
        if (Chosen == _readChosen)
            return;

        _readChosen = Chosen;
        if (Chosen is not { } sequence)
        {
            if (_pinned)
            {
                _pinnedSequence = null;
                Cursor = null;
            }

            return;
        }

        var at = IndexShown(sequence);
        if (at < 0 && _all.Any(s => s.Sequence == sequence))
        {
            _period = CourtTelemetry.AllPeriods;
            _outcome = ShotFilter.All;
            StopReplay();
            Filter();
            _ = InvokeAsync(TellFilterAsync);
            at = IndexShown(sequence);
        }

        if (at < 0)
            return;

        PauseAt(at);
        Cursor = at;
        _pinnedSequence = sequence;
    }

    /// <summary>A key past the last shot, in a game watched unspoiled.</summary>
    protected override Task PastEndAsync() => Transport is { Unspoiled: true } ? OnStepPast.InvokeAsync() : Task.CompletedTask;

    /// <summary>The window's replay runs over the shots the filters keep, so it is told what they are.</summary>
    private Task TellFilterAsync() => OnFilter.InvokeAsync(new CourtFilter(_period, _outcome));

    private int IndexShown(long sequence)
    {
        for (var i = 0; i < _shown.Count; i++)
        {
            if (_shown[i].Sequence == sequence)
                return i;
        }

        return -1;
    }

    /// <summary>The period filter's positions in the order the outer keys walk them: each quarter, an overtime, then the whole game.</summary>
    private List<int> PeriodWalk()
    {
        var walk = _periodOptions.Select(o => o.Value).Where(v => v != CourtTelemetry.AllPeriods).ToList();
        walk.Add(CourtTelemetry.AllPeriods);
        return walk;
    }

    /// <summary>
    /// Which of the transport's moves have somewhere to go. Following the game, or a final not yet
    /// stepped, the cursor is on the last shot shown and Next has nowhere to go; pinned on the
    /// newest shot of a live game, Next is the way back to live.
    /// </summary>
    private FieldSteps StepsNow()
    {
        var at = Value;
        var last = _shown.Count - 1;
        var walk = PeriodWalk();
        var period = walk.IndexOf(_period);
        var leaves = Live && _pinned && !Autoplay.Active;

        return new FieldSteps(
            Back: at > 0,
            Next: at < last || leaves || Transport is { Unspoiled: true, More: true },
            DriveBack: period > 0,
            DriveNext: period < walk.Count - 1,
            NextIsLive: leaves && at >= last);
    }

    /// <summary>
    /// Previous (-1) and Next (+1): the cursor moves one shot through those shown, the shot flying
    /// as it is reached, and the window's cursor goes with it. Past the newest of a live game is
    /// back to live; watching back, a step by hand pauses on the shot instead.
    /// </summary>
    private async Task StepShotAsync(int delta)
    {
        if (_shown.Count == 0)
            return;

        var to = Value + delta;
        if (to < 0)
            return;

        if (to >= _shown.Count)
        {
            // Watched unspoiled the shots end at the one stood on: the next is the window's to give.
            if (Transport is { Unspoiled: true })
                await OnStepPast.InvokeAsync();
            else
                await UnpinAsync();
            return;
        }

        if (Autoplay.Active)
        {
            PauseAt(to);
            Cursor = to;
        }
        else
        {
            ReleaseKeyed();
            StepTo(to);
        }

        _pinnedSequence = _shown[to].Sequence;
        await OnCursor.InvokeAsync(_shown[to].Sequence);
    }

    /// <summary>The quarter before (-1) or after (+1) the period shown, the whole game after the last.</summary>
    private async Task StepPeriod(int delta)
    {
        var walk = PeriodWalk();
        var to = walk.IndexOf(_period) + delta;
        if (to >= 0 && to < walk.Count)
            await SetPeriod(walk[to]);
    }

    /// <summary>
    /// Lets the pinned shot go and, while the game is on, tells the window, which follows the game
    /// again. A final has no live to go back to: the window keeps the play it marked in the log.
    /// </summary>
    private async Task UnpinAsync()
    {
        if (!_pinned)
            return;

        _pinnedSequence = null;
        Cursor = null;
        ClearAnimation();
        if (Live)
            await OnLive.InvokeAsync();

        StateHasChanged();
    }
}
