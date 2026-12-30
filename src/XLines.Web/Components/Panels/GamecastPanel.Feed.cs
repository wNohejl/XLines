using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using MudBlazor;
using XLines.Core.Analytics;
using XLines.Core.Entities;
using XLines.Data.CrossReference;
using XLines.Data.Gamecast;
using XLines.Data.Changes;
using XLines.Desk;
using XLines.Desk.Primitives;
using XLines.Desk.Windowing;
using XLines.Ingestion.Services;
using XLines.Web.Components.Desk;
using XLines.Web.Components.Snippets;
using XLines.Web.Services;
using XLines.Web.Windowing;

namespace XLines.Web.Components.Panels;

/// <summary>How the plays are arriving, in words, and the window's interest in the game held with the feed.</summary>
public partial class GamecastPanel
{
    // ---- How the plays are arriving ------------------------------------------------------

    /// <summary>How the plays are arriving, in one word (<see cref="StateOf"/>).</summary>
    public enum FeedState
    {
        /// <summary>Plays arrive at full pace. Nothing is said: the period tag and the running clock say it.</summary>
        Live,

        /// <summary>The feed here reads the game in turn with others, so plays land in steps.</summary>
        Slow,

        /// <summary>Plays should be arriving and are not, or the feed here is not reading the game.</summary>
        Quiet,

        Final,

        /// <summary>Scheduled, or postponed: no play is due.</summary>
        NotStarted
    }

    /// <summary>
    /// The state, from the game's status, the feed's reading, how long since the newest play (the
    /// kickoff, while there is none) and whether the clock names a break.
    ///
    /// <para>
    /// A live game is <see cref="FeedState.Live"/> while the feed here has it in the fast lane, or,
    /// with the feed elsewhere, while a play is younger than <see cref="QuietAfter"/>.
    /// <see cref="FeedState.Slow"/> while the feed here reads it in turn — and quiet only once
    /// nothing has landed for well past its turn (<see cref="SlowQuietAfter"/>).
    /// <see cref="FeedState.Quiet"/> when nothing is newer than <see cref="QuietAfter"/> outside a
    /// break and nothing explains it, when the feed here is backing off the game, or when it is
    /// here and reads the game in no lane at all.
    /// </para>
    ///
    /// <para>
    /// <paramref name="stoppage"/>: the newest play is one a stoppage follows (<see cref="OnStoppage"/>),
    /// and nothing is due for <see cref="StoppageGrace"/> longer.
    /// </para>
    /// </summary>
    public static FeedState StateOf(GameStatus status, GamecastFeedReading feed, TimeSpan sinceNewest, bool isBreak, bool stoppage = false)
    {
        if (status == GameStatus.Final)
            return FeedState.Final;
        if (status != GameStatus.Live)
            return FeedState.NotStarted;

        if (stoppage)
            sinceNewest -= StoppageGrace;

        var stale = !isBreak && sinceNewest >= QuietAfter;

        if (!feed.Here)
            return stale ? FeedState.Quiet : FeedState.Live;

        return feed.Lane switch
        {
            GamecastLane.Fast => stale ? FeedState.Quiet : FeedState.Live,
            GamecastLane.Slow => !isBreak && sinceNewest >= SlowQuietAfter(feed) ? FeedState.Quiet : FeedState.Slow,
            _ => FeedState.Quiet
        };
    }

    /// <summary>
    /// How long a game read in turn may go without a play before it is quiet: <see cref="QuietAfter"/>
    /// and two of its turns, so a game read every forty-five seconds is quiet only after three and a
    /// half minutes, and one read every two minutes after six.
    /// </summary>
    public static TimeSpan SlowQuietAfter(GamecastFeedReading feed)
        => QuietAfter + (feed.SlowEvery ?? TimeSpan.Zero) * 2;

    /// <summary>
    /// How much longer than <see cref="QuietAfter"/> a game may go without a play after one a
    /// stoppage follows: a television timeout runs to three minutes and more, and the warning said
    /// "Plays are not arriving" through each of them (CIN at CAR, 2026-12-20, an official timeout
    /// after a turnover on downs).
    /// </summary>
    public static readonly TimeSpan StoppageGrace = TimeSpan.FromMinutes(2.5);

    /// <summary>
    /// Whether the game's newest play is one a stoppage follows, so the next is not due yet: a
    /// timeout, the two-minute warning, and on the field a play that ends a drive (a score, a kick,
    /// the ball given away), after which the broadcast goes to a break.
    /// </summary>
    private bool OnStoppage()
        => _playsOf == GameId && _plays.Count > 0 && _plays[^1] is var newest
           && (GamecastTelemetry.IsTimeout(newest) || Says(newest.Type, "Two-minute warning")
               || (Shape.HasDrives && EndsDrive(newest)));

    /// <summary>How long since the newest play, or since the kickoff while there is none.</summary>
    private TimeSpan QuietFor(Game game, DateTimeOffset now)
    {
        var newest = _playsOf == GameId ? _newest : null;
        return now - (newest ?? game.StartsAt);
    }

    /// <summary>The quiet note's sentences.</summary>
    private string QuietLine(GamecastFeedReading feed, DateTimeOffset now)
    {
        var since = _game is null ? TimeSpan.Zero : QuietFor(_game, now);
        var age = AgeWords(since);

        var what = _plays.Count == 0
            ? $"Plays are not arriving. The game kicked off {age} ago and none has landed."
            : $"Plays are not arriving. The newest is {age} old.";

        // Not here: this host does not schedule (Ingestion:HostScheduler off), so the feed runs in the
        // Worker or on the desk that does, and reads this window's interest from the database
        // (GamecastLeases). Nothing here can say whether it is reading; only that no play has come.
        var why = !feed.Here ? "The feed runs in the Worker or on the desk that schedules, and has written no play for this game since."
            : feed.Lane == GamecastLane.BackedOff ? "The last reads of this game did not succeed; it is tried again shortly."
            : feed.Lane is null && feed.SlowLanePerPoll <= 0 && feed.InPlay > feed.FastLaneSize
                ? $"{feed.InPlay} games are on and {feed.FastLaneSize} are read at a time; this one is not among them."
            : feed.Lane is null ? "This game is not being read."
            : "The game is being read, and no new play has come in.";

        return $"{what} {why}";
    }

    /// <summary>
    /// The one line under the field while the game is read in turn: how many games are on, how often
    /// this one is read, and — only when it is so — how often it is read with this window open: every
    /// watched poll when it will ride the watched fast lane, else every poll
    /// (<see cref="GamecastFeedReading.WatchedEvery"/>). Every number is the reading's.
    /// </summary>
    public static string SlowLine(GamecastFeedReading feed)
    {
        var on = feed.InPlay == 1 ? "1 game is on." : $"{feed.InPlay} games are on.";
        var every = feed.SlowEvery is { } turn ? $"This one is read about every {GamecastText.Span(turn)}" : "This one is read in turn with the others";

        return feed.Promoted
            ? $"{on} {every}; with this window open it moves to every {GamecastText.Span(feed.WatchedEvery)}."
            : $"{on} {every}.";
    }

    /// <summary>An age in words for a sentence: "under a minute", "9m", "1.5h".</summary>
    private static string AgeWords(TimeSpan since)
        => since < TimeSpan.FromMinutes(1) ? "under a minute" : Age(since.TotalMinutes);

    /// <summary>The plays tab with nothing in it, said for the state the game is in.</summary>
    public static string NoPlays(FeedState state, string? sport = null) => state switch
    {
        FeedState.NotStarted => $"Plays appear once the game {GamecastSports.ShapeOf(sport).StartsWord}.",
        FeedState.Final => "No play-by-play is held for this game.",
        _ => "No plays have landed yet."
    };

    /// <summary>Why a final holds no plays, when the backport knows; read only for a final with none.</summary>
    private GamecastMiss? _miss;

    /// <summary>
    /// A final's empty plays tab: none is held, and — when the backport has a miss on file — how
    /// often ESPN was asked, whether the last ask failed, and when it is asked again: "No
    /// play-by-play is held for this game. Asked ESPN 3 times; next try 2 Dec." A retry in another
    /// year names the year; one already due says so rather than naming a day gone by.
    /// </summary>
    public static string NoPlaysHeld(GamecastMiss? miss, DateTimeOffset now)
    {
        var none = NoPlays(FeedState.Final);
        if (miss is null || miss.Attempts <= 0)
            return none;

        var asked = miss.Attempts == 1 ? "Asked ESPN once" : $"Asked ESPN {miss.Attempts} times";
        var failed = miss.Reason is { Length: > 0 } reason
                     && !reason.StartsWith("No plays", StringComparison.OrdinalIgnoreCase)
                     && !reason.StartsWith("The source cannot", StringComparison.OrdinalIgnoreCase);

        // The desk's own day ("Dec 2"), in the league's zone as every date on the desk is.
        var retry = miss.RetryAt;
        var next = retry <= now
            ? "it is due another try"
            : DisplayTime.Format(retry, "yyyy") == DisplayTime.Format(now, "yyyy")
                ? $"next try {DisplayTime.Day(retry)}"
                : $"next try {DisplayTime.Format(retry, "MMM d, yyyy")}";

        return $"{none} {asked}{(failed ? ", the last failed" : null)}; {next}.";
    }

    /// <summary>
    /// The settings behind the note where the feed is not in this process — what to check, not a
    /// fault found: a host with Ingestion:HostScheduler off reads plays the Worker writes. The
    /// sentence itself names none.
    /// </summary>
    private const string QuietKeys = "If no host runs it: Ingestion:HostScheduler on the Worker or one desk runs the feed; Ingestion:Gamecast:Enabled turns it on.";

    // ---- Telling the feed the window is open ----------------------------------------------

    /// <summary>A scheduled game is watched from this long before its start, so its first plays are read at full pace.</summary>
    public static readonly TimeSpan WatchBefore = TimeSpan.FromHours(1);

    /// <summary>
    /// Whether the window should hold the feed's interest in the game: a game the gamecast covers
    /// (<see cref="GamecastSports.Covers"/>) that is live, or scheduled to start within <see cref="WatchBefore"/>.
    /// </summary>
    public static bool Interested(GamecastHeader? header, DateTimeOffset now)
        => header is not null && GamecastSports.Covers(header.SportKey)
           && (header.Status == GameStatus.Live
               || (header.Status == GameStatus.Scheduled && header.StartsAt - now <= WatchBefore));

    /// <summary>The game whose interest this window holds; null while it holds none.</summary>
    private int? _watched;

    /// <summary>
    /// Renews the lease between notices, a third of a lease apart: a game in a long stoppage sends
    /// none, and its lease would otherwise run out with the window still open on it.
    /// </summary>
    private System.Threading.Timer? _renewer;

    private bool _released;

    /// <summary>
    /// Watch once when the game becomes one to hold, renew on every refresh while it stays one, and
    /// let go once when it stops being one (the final whistle) or the window closes. Watch and
    /// Unwatch pair exactly once per game: the count in GamecastLanes is per window.
    /// </summary>
    private void Follow(bool renew)
    {
        if (_released)
            return;

        var wants = Interested(_header, Now) && _header!.GameId == GameId;

        if (wants && _watched == GameId)
        {
            if (renew)
                Data.Renew(GameId);
            return;
        }

        Release();

        if (!wants)
            return;

        var id = GameId;
        _watched = id;
        Data.Watch(id);

        var every = GamecastLanes.Lease / 3;
        _renewer = new System.Threading.Timer(_ =>
        {
            if (_watched == id)
                Data.Renew(id);
        }, null, every, every);
    }

    private void Release()
    {
        _renewer?.Dispose();
        _renewer = null;

        if (_watched is { } id)
        {
            _watched = null;
            Data.Unwatch(id);
        }
    }

    protected override void OnDispose()
    {
        _released = true;
        Cue.Asked -= OnReplayAsked;
        // Nothing is put up on a window that is gone.
        _run?.Dispose();
        Release();
    }
}
