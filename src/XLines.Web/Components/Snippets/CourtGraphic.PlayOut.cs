using System.Globalization;
using XLines.Data.Gamecast;

namespace XLines.Web.Components.Snippets;

/// <summary>The court playing plays out as they land, Replay, and watching a period back.</summary>
public partial class CourtGraphic
{
    /// <summary>
    /// Plays just landed: the latest shot among them flies, the latest play is called if it is not a
    /// shot (or was blocked), and a lead change or tie among them is marked. A read that brings
    /// several plays at once plays out its latest, as a broadcast cuts to the newest. Only what the
    /// court shows is played out on it (<see cref="FlightShown"/>, <see cref="CallShown"/>): a Q3
    /// shot does not fly over a Q1 chart, where it would leave no mark; the window's head and log
    /// tell it.
    /// </summary>
    private void Arrive(IReadOnlyList<GamecastPlay> landed, long before)
    {
        CourtFlight? flight = null;
        for (var i = landed.Count - 1; i >= 0 && flight is null; i--)
            flight = FlightShown(landed[i]);

        Animate(flight, CallShown(landed[^1]),
            _flow.Moment() is { Turn: not FlowTurn.None } m && m.Sequence > before ? m : null);
    }

    /// <summary>
    /// The flight of <paramref name="play"/> when the court shows it: a field goal whose mark the
    /// filters keep, or a free throw in the period shown. Null otherwise.
    /// </summary>
    private CourtFlight? FlightShown(GamecastPlay play)
        => CourtFlight.For(play, HomeTeamId, AwayTeamId) is { } flight
           && (flight.FreeThrow ? CourtTelemetry.InPeriod(play.Period, _period) : _shownSet.Contains(flight.Sequence))
            ? flight
            : null;

    /// <summary>
    /// The call-out for <paramref name="play"/> when it is in the period shown and, for a shot (a
    /// block), when the outcome filter keeps it too, as its flight is kept; null otherwise. A placed
    /// shot asks the shots shown, as its flight does; one ESPN did not place asks the filter itself.
    /// </summary>
    private CourtCall? CallShown(GamecastPlay play)
        => CourtTelemetry.InPeriod(play.Period, _period) && OutcomeShown(play)
            ? CourtCall.For(play, HomeTeamId, AwayTeamId, HomeAbbrev, AwayAbbrev)
            : null;

    /// <summary>Whether the outcome filter keeps <paramref name="play"/>: any play that is not a field goal, and a field goal of the outcome chosen.</summary>
    private bool OutcomeShown(GamecastPlay play)
    {
        if (!CourtHeadline.IsFieldGoal(play))
            return true;
        if (_all.Any(s => s.Sequence == play.Sequence))
            return _shownSet.Contains(play.Sequence);

        return _outcome switch
        {
            ShotFilter.Made => CourtHeadline.Made(play),
            ShotFilter.Missed => !CourtHeadline.Made(play),
            _ => true,
        };
    }

    /// <summary>Starts a take: the flight, the call and the turn given, each a new element.</summary>
    private void Animate(CourtFlight? flight, CourtCall? call, FlowMoment? turn)
    {
        _take++;
        _flight = flight;
        _landing = flight is { FreeThrow: false } ? flight.Sequence : null;
        _call = call;
        _turn = turn;
    }

    /// <summary>Lets go of whatever was being played out, so nothing plays again on a redraw that recreates a mark.</summary>
    private void ClearAnimation()
    {
        _flight = null;
        _call = null;
        _landing = null;
        _turn = null;
    }

    /// <summary>A call waits for the shot before it to land: a rebound comes off the miss, a block at the moment of it.</summary>
    private int CallDelay => _flight is { } f && _call is not null ? f.LandMs : 0;

    private static string Percent(double value, double of) => (100 * value / of).ToString("0.##", CultureInfo.InvariantCulture) + "%";

    /// <summary>
    /// The momentum under the court: the latest while the game is on, the shot being watched back's
    /// while watching; none otherwise, since a final's runs are told by the game flow beside it.
    /// </summary>
    private FlowMoment? Moment()
    {
        if (WatchedAt is { } at)
            return _flow.Moment(_shown[at].Sequence);
        return Live ? _flow.Moment() : null;
    }

    private string RunWords(FlowMoment moment)
        => $"{(moment.RunSide > 0 ? HomeAbbrev : AwayAbbrev)} {Count(moment.RunPoints)}–0 run";

    private string TurnWords(FlowMoment turn)
    {
        if (turn.Turn == FlowTurn.Tie)
            return $"Tied {Count(turn.Home)}–{Count(turn.Away)}";

        var margin = turn.Home - turn.Away;
        return $"Lead change · {(margin > 0 ? HomeAbbrev : AwayAbbrev)} by {Count(Math.Abs(margin))}";
    }

    // ---- Replay and watching back --------------------------------------------------------------

    /// <summary>
    /// The shot a replay is on, by its place among those shown: the window's while the cursor is where
    /// its list was left, else the court's own; null while nothing is watched back.
    /// </summary>
    private int? WatchedAt
    {
        get
        {
            int? at = Transport is not null ? (Transport is { At: not null } ? Cursor : null)
                : Autoplay.Active ? Autoplay.Index : null;
            return at is >= 0 && at < _shown.Count ? at : null;
        }
    }

    /// <summary>Whether the shot at <paramref name="index"/> is still to come in the shots watched back.</summary>
    private bool Ahead(int index) => Transport is null ? Autoplay.Ahead(index) : WatchedAt is { } at && index > at;

    /// <summary>The play the window's replay has just put up flies, whether or not the court stood on it already.</summary>
    private void PlayPutUp()
    {
        if (!TakeRaised() || Chosen is not { } sequence || IndexShown(sequence) is not (>= 0 and var at))
            return;

        StepTo(at);
        _pinnedSequence = sequence;
    }

    /// <summary>
    /// How many of the shots shown can be watched back: a final's, all of them; while the game is
    /// on, those of periods that are over — any period before the latest held, an overtime as well
    /// as a quarter. Shots come in play order, so these are the first of the shots shown, and a shot
    /// of the period under way (the second overtime's, when "OT" is shown) waits after them. None for
    /// the whole of a live game, whose latest shot is still to come.
    /// </summary>
    private int Watchable
    {
        get
        {
            if (!Live)
                return Final ? _shown.Count : 0;
            if (_period == CourtTelemetry.AllPeriods)
                return 0;

            var over = 0;
            while (over < _shown.Count && _shown[over].Period is { } period && period < _latestPeriod)
                over++;
            return over;
        }
    }

    /// <summary>Whether the shots shown can be watched back (<see cref="Watchable"/>).</summary>
    private bool Playable => Watchable > 0;

    /// <summary>The latest play there is something to play out for on the court shown: a shot that flies, or a play the court calls.</summary>
    private GamecastPlay? LatestTold()
    {
        for (var i = Plays.Count - 1; i >= 0; i--)
        {
            var play = Plays[i];
            if (FlightShown(play) is not null || CallShown(play) is not null)
                return play;
        }

        return null;
    }

    /// <summary>Plays the latest play out again.</summary>
    private void ReplayLatest()
    {
        if (Autoplay.Active)
            StopReplay();

        if (LatestTold() is not { } play)
            return;

        var moment = _flow.Moment();
        Animate(FlightShown(play), CallShown(play),
            moment is { Turn: not FlowTurn.None } m && m.Sequence == play.Sequence ? m : null);
    }

    /// <summary>
    /// Play and Pause. Play goes on from the shot it paused on, or from the first of those that can
    /// be watched (<see cref="Watchable"/>), and goes on by itself (<see cref="GraphicScrubber.StartWatching"/>).
    /// </summary>
    private async Task TogglePlay()
    {
        if (Transport is not null)
        {
            await OnTransport.InvokeAsync(new ReplayAsk());
            return;
        }

        if (Autoplay.Playing)
        {
            PauseWatching();
            return;
        }

        // Watching back walks the court's own cursor: a pinned shot is let go first.
        await UnpinAsync();
        StartWatching(Watchable);
    }

    /// <summary>The keyboard's play is let go: watching back points at its own shots now.</summary>
    protected override void WatchStarted() => ReleaseKeyed();

    /// <summary>A step of watching back: the shot flies again, the slider and the line under the court on it.</summary>
    protected override void ShowStep(int index) => StepTo(index);

    /// <summary>Once the shot just set flying has flown and settled: its own hang, read after it is shown.</summary>
    protected override TimeSpan StepPace(int index) => CourtFlight.Pace(_flight?.HangMs ?? 0);

    /// <summary>The last shot waited out like the rest, the court whole again and the slider back on the latest.</summary>
    protected override void WatchEnded() => Cursor = null;

    /// <summary>Plays the shot at <paramref name="index"/> out, and puts the line under the court and the slider on it.</summary>
    private void StepTo(int index)
    {
        var shot = _shown[index];
        Cursor = index;
        if (!_bySequence.TryGetValue(shot.Sequence, out var play))
            return;

        var moment = _flow.Moment(shot.Sequence);
        Animate(CourtFlight.For(play, HomeTeamId, AwayTeamId), CourtCall.For(play, HomeTeamId, AwayTeamId, HomeAbbrev, AwayAbbrev),
            moment is { Turn: not FlowTurn.None } m && m.Sequence == shot.Sequence ? m : null);
    }

    /// <summary>The score the shot being watched left, and where it is: "PHI 54–50 WSH · shot 12 of 40".</summary>
    private string? ReplayLine()
    {
        if (WatchedAt is not { } index)
            return null;

        // The window's list may be of fewer shots than the court shows (the made ones), and says its own.
        var at = Transport is null ? $"shot {Count(index + 1)} of {Count(Autoplay.Count)}" : Transport.Value.Running;
        if (at is null)
            return null;

        return _bySequence.TryGetValue(_shown[index].Sequence, out var play) && play.AwayScore is { } a && play.HomeScore is { } h
            ? $"{AwayAbbrev} {Count(a)}–{Count(h)} {HomeAbbrev} · {char.ToLowerInvariant(at[0]) + at[1..]}"
            : char.ToUpperInvariant(at[0]) + at[1..];
    }

    /// <summary>Stops watching back: the court whole, the slider on the latest, nothing being played out.</summary>
    private void StopReplay()
    {
        StopWatching();
        Cursor = null;
        ClearAnimation();
    }

    /// <summary>A step by hand while watching back: it pauses on that shot, and the shot it left stops flying.</summary>
    private void PauseAt(int index)
    {
        if (PauseWatching(index))
            ClearAnimation();
    }
}
