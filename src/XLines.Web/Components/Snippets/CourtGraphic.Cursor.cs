using XLines.Data.Gamecast;

namespace XLines.Web.Components.Snippets;

/// <summary>
/// The court's cursor: the shot it stands on, pinned by Previous and Next or by the window's
/// choice, and the transport's moves (PlaySteps) — the field's cursor (GamecastPanel.Cursor.cs,
/// FieldDeck) by the court's nouns, a shot in a quarter for a play in a drive.
/// </summary>
public partial class CourtGraphic
{
    /// <summary>Whether the court stands on a shot — stepped to, or chosen by the window — rather than following the game.</summary>
    private bool _pinned;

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
                _pinned = false;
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
            at = IndexShown(sequence);
        }

        if (at < 0)
            return;

        PauseAt(at);
        Cursor = at;
        _pinned = true;
    }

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
            Next: at < last || leaves,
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

        _pinned = true;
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

    /// <summary>Lets the pinned shot go and tells the window, which follows the game again.</summary>
    private async Task UnpinAsync()
    {
        if (!_pinned)
            return;

        _pinned = false;
        Cursor = null;
        ClearAnimation();
        await OnLive.InvokeAsync();
    }
}
