using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Microsoft.Extensions.Logging;
using XLines.Core.Entities;
using XLines.Data.Gamecast;
using XLines.Web.Components.Snippets;

namespace XLines.Web.Components.Panels;

/// <summary>
/// The window's live chrome: the latest play at its head, the score change the title marks, and
/// how fresh the plays are (spec 2026-12-09, live gamecast). Everything here is read off what the
/// window already holds — the header and the plays — and asks nothing of its own.
///
/// <para>
/// The point of the window is to show a play before the broadcast does: cable runs seven to ten
/// seconds behind the stadium, a stream twenty to forty-five. So the path from ESPN's write to
/// this window is kept short at every stage — the feed reads a watched game every five seconds
/// (<c>GamecastOptions.WatchedPoll</c>), the writer's save raises <c>plays:{id}</c> as it commits,
/// and the window settles a notice for <see cref="LiveSettle"/>, not the Desk's second — and what
/// lands is put where the eye already is.
/// </para>
/// </summary>
public partial class GamecastPanel
{
    /// <summary>
    /// How long the window waits after a notice before reading. The Desk's second folds an
    /// import's burst into one reload; here every feed write is one save and one notice, and the
    /// scoreboard's <c>games</c> notice comes from another pass seconds apart, so there is no
    /// burst to fold and a second would be a sixth of the watched read's gap added to every play.
    /// A tenth and a half still folds the plays and games notices of one save of the finish.
    /// </summary>
    public static readonly TimeSpan LiveSettle = TimeSpan.FromMilliseconds(150);

    protected override TimeSpan RefreshSettle => LiveSettle;

    // ---- The latest play ------------------------------------------------------------------

    /// <summary>
    /// The play the head of the window shows: the newest held, while the game is live. None for a
    /// game not started or over — a final's last play is history, and a "latest" over it would
    /// read as live.
    /// </summary>
    private GamecastPlay? LatestPlay
        => _game?.Status == GameStatus.Live && _playsOf == GameId && _plays.Count > 0 ? _plays[^1] : null;

    /// <summary>
    /// The latest play, handed to the field only when the field does not draw it (a timeout, the end
    /// of a quarter): the field then names it under itself as the card does, and the play it drew as
    /// the one before (<see cref="GamecastNow"/>). A play it draws is handed as null, so the field's
    /// render gate is not moved by a play it would draw anyway.
    /// </summary>
    private GamecastPlay? FieldNewest
        => LatestPlay is { } latest && !GamecastTelemetry.Draws(latest) ? latest : null;

    /// <summary><see cref="FieldNewest"/> in the card's words: "Timeout · MIN".</summary>
    private string? FieldNewestWords
        => FieldNewest is { } play ? GamecastNow.EventWords(play, TeamAbbrev(play.TeamId)) : null;

    /// <summary>
    /// The plays the ticker reads (GamecastTicker): every play held of this game, a live one's or a
    /// final's, once they are in hand; none for a game the gamecast does not cover, and none while a
    /// window moved to another game still holds the old game's. A final stood on an earlier play has
    /// them up to that play, so the band says the same moment as the score above it.
    /// </summary>
    private IReadOnlyList<GamecastPlay> TickerPlays(bool covered, GamecastAsOf? asOf)
    {
        if (!covered || _playsOf != GameId || _game?.Status is not (GameStatus.Live or GameStatus.Final))
            return [];

        return _game.Status == GameStatus.Final && asOf is { } then ? UpTo(_plays, then.Sequence) : _plays;
    }

    private static IReadOnlyList<GamecastPlay> UpTo(IReadOnlyList<GamecastPlay> plays, long sequence)
        => plays.Count == 0 || plays[^1].Sequence <= sequence ? plays : [.. plays.TakeWhile(p => p.Sequence <= sequence)];

    /// <summary>
    /// The drive the ticker's earlier plays follow, with its name ("SF drive"): the drive on the
    /// field when the operator has put one there — a drive or a play chosen in a final, anything
    /// reviewed in a live game — so the band under the score walks the same plays as the field, its
    /// wheel and its scrubber. Following live, or with nothing chosen, none: the earlier plays are
    /// the game's newest. A live game's lead stays its newest play either way, the one place an update
    /// lands; a final's band ends at the play stood on (<see cref="TickerPlays"/>), its drive's with it.
    /// </summary>
    private (IReadOnlyList<GamecastPlay>? Plays, string? Name) TickerDrive(IReadOnlyList<GamecastPlay> tickerPlays)
    {
        if (tickerPlays.Count == 0 || !Shape.HasDrives)
            return (null, null);

        var chosen = _game?.Status == GameStatus.Live ? Reviewing : _fieldChosen;
        if (!chosen || Frame.Replay is not { } drive)
            return (null, null);

        var side = DriveSide(drive);
        var plays = PlaysOf(drive.Sequence);
        return (_game?.Status == GameStatus.Final ? UpTo(plays, tickerPlays[^1].Sequence) : plays,
            string.IsNullOrWhiteSpace(side) ? "Drive" : $"{side} drive");
    }

    /// <summary>
    /// An earlier play pressed in the ticker: its drive goes on the field when the field shows
    /// another (football; the court shows the whole game), then it is chosen as a play pressed on
    /// the field is — its row marked and its drive or quarter opened in the log.
    /// </summary>
    private void ChooseTickerPlay(long sequence) => ChoosePlay(sequence);

    /// <summary>The scoreboard's play the list does not hold yet, carried from render to render (<see cref="GamecastJustIn"/>).</summary>
    private readonly GamecastJustIn _justIn = new();

    /// <summary>
    /// The header's last play while the plays held do not have it yet: "Just in", shown in the
    /// ticker's lead (GamecastTicker). Only for a live game the gamecast covers, and only once
    /// this game's plays are in hand, so a window moved to another game does not call the new
    /// game's last play just in against the old game's list.
    /// </summary>
    private string? JustInPlay(DateTimeOffset now)
    {
        var justIn = _game?.Status == GameStatus.Live && _header is { } header && header.GameId == GameId
                     && _playsOf == GameId && GamecastSports.Covers(header.SportKey)
            ? _justIn.Read(GameId, header.LastPlay, _plays, now, header.Period, header.ClockSeconds)
            : null;

        if (justIn is not null && _justIn.ExpiresAt is { } at && at != _justInWake)
        {
            _justInWake = at;
            _ = WakeForJustInAsync(at, at - now);
        }

        return justIn;
    }

    /// <summary>When the window last asked to be drawn again for a sentence just in to expire: one wake a sentence.</summary>
    private DateTimeOffset? _justInWake;

    /// <summary>
    /// The window drawn again once a sentence just in has had its time, so a scoreboard play the
    /// summary never brings is taken down on the minute it expires and not whenever the next play
    /// happens to arrive — at a break, minutes later. One delay on the window's clock, as the
    /// handover's hold ends; nothing it does escapes, and a window gone or a newer sentence makes it
    /// do nothing.
    /// </summary>
    private async Task WakeForJustInAsync(DateTimeOffset at, TimeSpan wait)
    {
        try
        {
            // A beat past the minute, so the render that follows reads it as expired whatever the timer's grain.
            await Task.Delay((wait > TimeSpan.Zero ? wait : TimeSpan.Zero) + TimeSpan.FromMilliseconds(50), Clock);

            if (_disposing || _justInWake != at)
                return;

            await InvokeAsync(StateHasChanged);
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException or TaskCanceledException)
        {
            // The window went with its circuit: there is nothing to take down.
        }
    }

    /// <summary>A play's headline in its league's words (the shape's: PlayHeadline, CourtHeadline), or null.</summary>
    private string? HeroHeadline(GamecastPlay play)
        => Shape.Headline(play);

    // ---- The score change -----------------------------------------------------------------

    /// <summary>The score the title showed last, or null before the first one; what a change is measured from.</summary>
    private (int? Home, int? Away)? _shownScore;

    /// <summary>A side's score that just rose, by how much, and a number of its own so the mark is drawn (and runs) once.</summary>
    private sealed record ScoreDelta(bool Home, int Points, int Key);

    private ScoreDelta? _delta;
    private int _deltas;

    /// <summary>Whether the newest play leads the title, carried between readings (<see cref="GamecastText.LeadScore"/>).</summary>
    private GamecastText.ScoreLead? _lead;

    /// <summary>The game the title's score, its lead and its mark were last read for.</summary>
    private int? _scoredGame;

    /// <summary>
    /// The game the held plays are of. A window whose game is changed in place reads the new
    /// header before the new plays, and the old game's newest play must not lead the new title.
    /// </summary>
    private int? _playsOf;

    /// <summary>
    /// The title's score set from the header and the newest play (<see cref="GamecastText.LeadScore"/>),
    /// and, when a side's rose while the game is live, the "+7" the title marks it with. Run after
    /// every header read and every merge of plays. A first reading, a different game, or a score
    /// that fell marks nothing; the lead holds the title steady, so a rise is marked once.
    /// </summary>
    private void Rescore()
    {
        if (_header is null || _game is null || _header.GameId != GameId)
        {
            (_shownScore, _delta, _lead, _scoredGame) = (null, null, null, null);
            return;
        }

        if (_scoredGame != _header.GameId)
            (_shownScore, _delta, _lead, _scoredGame) = (null, null, null, _header.GameId);

        var newest = _playsOf == _header.GameId && _plays.Count > 0 ? _plays[^1] : null;
        ((int? home, int? away), _lead) = GamecastText.LeadScore(_header, newest, _lead);
        _game.HomeScore = home;
        _game.AwayScore = away;

        if (_game.Status == GameStatus.Live && GamecastText.Scored(_shownScore, (home, away)) is { } scored)
            _delta = new ScoreDelta(scored.Home, scored.Points, ++_deltas);
        else if (_game.Status != GameStatus.Live)
            _delta = null;

        _shownScore = (home, away);
    }

    // ---- How fresh -------------------------------------------------------------------------

    /// <summary>
    /// When what the window shows last moved: the newest play's own stamp, or the header's live
    /// reading if that is later. The database's and ESPN's clocks, not this host's, as the
    /// watermark is. Only this game's plays count: a window whose game is changed in place reads
    /// the new header before the new plays, and the old game's must not say how fresh this one is.
    /// The newest play's stamp is kept as the plays are merged (<see cref="_newest"/>), not looked
    /// for over every play on every render.
    /// </summary>
    private DateTimeOffset? FreshAt
        => Later(_playsOf == GameId ? _newest : null, _header?.LiveUpdatedAt);

    private ElementReference _freshEl;

    /// <summary>What the browser's freshness count was last started from: a new one restarts it.</summary>
    private (DateTimeOffset At, string? Element)? _freshHanded;

    /// <summary>The browser's count would not start on a module that did load: the tag says the time for the window's life.</summary>
    private bool _freshStatic;

    /// <summary>
    /// The live tag's words as this render draws them. An age ("updated 4s ago") only while the
    /// browser can count it on — the module is loaded and its count started — and otherwise the
    /// time the plays moved ("updated 19:42:05 ET"): before the module arrives, in prerender, or
    /// when it never does, an age drawn by the server would stand still and soon be untrue.
    /// </summary>
    private string FreshWords(DateTimeOffset now, DateTimeOffset freshAt)
        => !_freshStatic && _import is { IsCompletedSuccessfully: true }
            ? GamecastText.UpdatedAgo(now - freshAt)
            : GamecastText.UpdatedAt(freshAt);

    /// <summary>
    /// Hands the live tag's "updated Ns ago" to the browser to count up a second at a time
    /// (gameclock.js <c>startFresh</c>), so nothing crosses the circuit per second, whether or not
    /// a game clock is drawn. On the window's one import of the module (<see cref="Module"/>): the
    /// clock's when its tag is drawn — that render's import, or its retry on a later render — and
    /// asked here when it is not, within the same attempts. Until the count starts the tag holds
    /// the time (<see cref="FreshWords"/>), and a count that will not start leaves it there.
    /// Nothing it does escapes.
    /// </summary>
    private async Task HandFreshAsync(DateTimeOffset? at, bool shown)
    {
        if (!shown || _freshStatic || at is not { } since)
            return;

        var key = (since, (string?)_freshEl.Id);
        if (key == _freshHanded)
            return;

        // The clock imports when its tag is drawn; a failed import is its to retry, not this render's.
        var import = ClockShown ? _import : Module();
        if (import is null)
            return;

        try
        {
            var module = await import;

            if (_disposing)
                return;

            var age = Math.Max(0, (Now - since).TotalSeconds);
            await module.InvokeVoidAsync("startFresh", _freshEl, (int)Math.Floor(age));
            _freshHanded = key;
        }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException
                                       or TaskCanceledException or ObjectDisposedException)
        {
            ForgetFailedImport();
            Log.LogDebug(ex, "Gamecast {GameId}: the browser's freshness count did not start; the tag says the time instead", GameId);

            // The module loaded and the count itself refused: the time, from the next render on.
            if (import.IsCompletedSuccessfully && ex is JSException && !_disposing)
            {
                _freshStatic = true;
                StateHasChanged();
            }
        }
    }
}
