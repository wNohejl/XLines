using XLines.Core.Contracts;
using XLines.Data;
using XLines.Ingestion.Adapters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace XLines.Ingestion.Services;

// One game's read: the summary, the probabilities laid on it, the write, the live box score, and
// the finish when the game goes final.
public partial class GamecastFeed
{
    /// <summary>
    /// Reads and writes one game, finishing it if ESPN calls it final. A failure is this game's
    /// alone: it is logged, and a game still in play is asked again next poll, or after its
    /// back-off once it has failed too often.
    /// </summary>
    private async Task FollowAsync(
        IGamecastSource source, int gameId, Followed game, bool leaving, bool watched, DateTimeOffset now, CancellationToken ct,
        bool fast = false, Task<(CanonicalGamecast? Gamecast, GamecastRequest Request)>? prefetched = null)
    {
        // On the pass's clock, moved on by however long the pass has run so far: a read late in a
        // long poll began late.
        game.ReadBeganAt = now + (_time.GetUtcNow() - _passStartedAt);

        // The core API's lead, beside the summary rather than after it: a watched game being played
        // has its newest play read from the fastest document ESPN keeps while the summary is asked.
        var lead = Leads(watched, leaving, game, now) ? CoreLeadAsync(source, gameId, game, now, ct) : null;

        try
        {
            await FollowSummaryAsync(source, gameId, game, leaving, watched, now, fast, prefetched, ct);
        }
        finally
        {
            if (lead is not null)
                await lead;
        }
    }

    /// <summary>
    /// The summary's half of a read (<see cref="FollowAsync"/>). A fast read — a beat of the watched
    /// lane, or a read on an ask — is the summary alone: its box score and the core API's
    /// probabilities wait for the poll, whose cadences they keep, so nothing but the play read stands
    /// between a watched game's request and its write.
    /// </summary>
    private async Task FollowSummaryAsync(
        IGamecastSource source, int gameId, Followed game, bool leaving, bool watched, DateTimeOffset now,
        bool fast, Task<(CanonicalGamecast? Gamecast, GamecastRequest Request)>? prefetched, CancellationToken ct)
    {
        CanonicalGamecast? gamecast = null;
        StatsFetchResult? box = null;
        GamecastRequest? request = null;

        try
        {
            if (prefetched is not null)
            {
                // Asked already, beside the other watched games' reads (WatchedPollAsync).
                (gamecast, request) = await prefetched;
            }
            else
            {
                // The game's own requests, marked as a feed read's: asked once with a short timeout, and
                // ahead of every other ESPN request if a window is watching (GamecastRequest).
                using var marked = GamecastRequest.Begin(watched, ReadTimeout);
                request = marked.Request;

                // The box score rides on the summary read anyway, parsed when its cadence is due.
                if (!fast && (game.BoxAt is not { } boxed || now - boxed >= BoxPoll))
                {
                    var read = await source.FetchGamecastWithBoxAsync(game.Sport, game.EventId, ct);
                    gamecast = read?.Gamecast;
                    box = read?.Box;
                }
                else
                {
                    gamecast = await source.FetchGamecastAsync(game.Sport, game.EventId, ct);
                }
            }

            if (gamecast is null)
            {
                // The port cannot address this league; asking every fifteen seconds will not change that.
                _followed.Remove(gameId);
                _trouble.Remove(gameId);
                return;
            }

            _lastReadAt[gameId] = now;

            lock (game.Listed)
            {
                game.Listed.Clear();
                foreach (var play in gamecast.Plays)
                    game.Listed.Add(play.SourcePlayId);
            }

            // Nobody watching: a live game waits UnwatchedPoll, or BreakPoll at a break, before its
            // next read. Anything else — not started, leaving, final — is read again next poll.
            // An unwatched game's read on a scoreboard ask is the play alone and moves nothing: its
            // next full read (box and probabilities) keeps the poll's cadence, or a game with a play
            // every few seconds would be asked about forever and never come due (review, 2026-12-11).
            if (!fast || watched || gamecast.State != "live")
            {
                game.NextReadAt = gamecast.State == "live"
                    ? now + (AtBreak(gamecast) ? BreakPoll : UnwatchedPoll)
                    : null;
            }

            // Being played, as the watched fast lane asks: live, and not at halftime unless the
            // scoreboard has seen the second half begin (BeingPlayed).
            game.InPlay = BeingPlayed(game, gamecast, now);

            // Probabilities only once the game is on: a game not started, or stuck before its start,
            // has none. Until an ask has come back for a game just followed — after a restart, or a
            // game taken up again — the ask goes before the write, and again every
            // ProbabilityRetry while it fails; meanwhile the write lays on the numbers the store
            // already holds (SeedProbabilitiesAsync), so a failed first ask rewrites nothing. Every
            // later ask goes after the write, so the play the summary just brought reaches the
            // window with the last rows laid on it rather than waiting a second request and a
            // pacer's gap for its numbers.
            // A fast read asks for nothing more: the probabilities keep their cadence on the polls.
            var live = gamecast.State == "live" && !fast;

            if (live && !game.ProbabilitiesHeld && ProbabilityRetryDue(game, now))
            {
                using (GamecastRequest.Begin(watched, ReadTimeout))
                    await RefreshProbabilitiesAsync(source, game, now, ct);
            }
            else if (live && game.ProbabilitiesHeld && now - game.ProbabilitiesAt >= ProbabilityPoll)
            {
                await WriteAsync(source, gameId, game, gamecast, ct, watched ? (now, request) : null);
                request = null;

                using (GamecastRequest.Begin(watched, ReadTimeout))
                    await RefreshProbabilitiesAsync(source, game, now, ct);

                // The fresh rows written now if they moved anything, rather than by the next read —
                // which, for a game's last read before it leaves play, never comes.
            }

            await WriteAsync(source, gameId, game, gamecast, ct, watched && request is not null ? (now, request) : null);

            // Live only: a final summary's box is the final path's, written whole with the game.
            // Its own cadence, apart from the fingerprint: a box can move while the plays do not.
            if (gamecast.State == "live" && box is not null)
                await WriteLiveBoxAsync(source, gameId, game, box, now, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Whatever failed, the next read writes in full and the store decides.
            game.Fingerprint = null;
            game.NextReadAt = null;
            game.InPlay = false;

            Failed(gameId, game, now, ex);
            gamecast = null;

            if (!leaving)
                return;
        }

        if (gamecast?.State == "final")
        {
            Recovered(gameId, game);
            await FinishAsync(gameId, game, source, summaryFinal: true, ct);
        }
        else if (gamecast?.State == "postponed")
        {
            // Let go for as long as it stays in play here, or it would be taken up every poll.
            _followed.Remove(gameId);
            _finished.Add(gameId);
            _trouble.Remove(gameId);
        }
        else if (leaving)
        {
            if (++game.ReadsSinceLeaving >= LeavingReads)
            {
                await FinishAsync(gameId, game, source, summaryFinal: false, ct);
            }
            else
            {
                _followed[gameId] = game;
            }
        }
        else
        {
            if (gamecast?.State == "scheduled")
                Stalled(gameId, game, now);
            else
                Recovered(gameId, game);

            _followed[gameId] = game;
        }
    }

    /// <summary>
    /// The gamecast with the held probabilities laid on, written unless it hashes the same as the
    /// last write that landed: then the writer would load the game's rows only to find nothing to
    /// save, so it is not asked.
    /// </summary>
    private async Task WriteAsync(
        IGamecastSource source, int gameId, Followed game, CanonicalGamecast gamecast, CancellationToken ct,
        (DateTimeOffset Due, GamecastRequest Request)? timed = null)
    {
        if (!game.ProbabilitiesHeld && !game.ProbabilitiesSeeded)
            await SeedProbabilitiesAsync(gameId, game, ct);

        var merged = EspnStatsAdapter.MergeProbabilities(gamecast, game.Probabilities);
        var fingerprint = Fingerprint(merged);

        if (fingerprint == game.Fingerprint)
            return;

        // One write for the game at a time: the core lead may be saving its play beside this.
        await game.WriteGate.WaitAsync(ct);

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var writer = scope.ServiceProvider.GetRequiredService<GamecastWriter>();
            var written = await writer.WriteAsync(gameId, source.Key, merged, ct);

            if (written.PlaysInserted > 0 && timed is { } t)
            {
                Landed(gameId, game, written, GamecastPlaySource.Summary, t.Due, t.Request);
            }
            else if (written.Changed)
            {
                logger.LogInformation(
                    "Gamecast {GameId}: {Plays} plays in, {Updated} changed, {Drives} drives written",
                    gameId, written.PlaysInserted, written.PlaysUpdated, written.DrivesInserted + written.DrivesUpdated);
            }
        }
        finally
        {
            game.WriteGate.Release();
        }

        game.Fingerprint = fingerprint;
    }

    /// <summary>
    /// The core API's rows for the game, kept for the writes until the next ask. A failure, or an
    /// answer with no rows, keeps the last rows — the plays they describe have not changed, and before any ask has come back
    /// they are the store's own — and waits out the cadence, or <see cref="ProbabilityRetry"/>
    /// while none has come back. Said at Warning the first time and once rows are held; a first
    /// ask failing again and again is said at Debug, as a failing read is.
    /// </summary>
    private async Task RefreshProbabilitiesAsync(IGamecastSource source, Followed game, DateTimeOffset now, CancellationToken ct)
    {
        var first = game.ProbabilitiesAt is null;
        game.ProbabilitiesAt = now;

        try
        {
            var rows = await source.FetchProbabilitiesAsync(game.Sport, game.EventId, ct);

            // An answer with no rows says nothing about the plays: laid on, it would let the next
            // write clear every stored cover and over. The rows held stay; and with none held it is
            // not a hold, so the store's numbers are still read in before a write and the ask is
            // made again on the retry's pace.
            if (rows.Count > 0)
            {
                game.Probabilities = rows;
                game.ProbabilitiesHeld = true;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            if (first || game.ProbabilitiesHeld)
                logger.LogWarning(ex, "Gamecast {EventId}: probabilities unavailable; keeping the last", game.EventId);
            else
                logger.LogDebug("Gamecast {EventId}: probabilities unavailable again: {Error}", game.EventId, ex.Message);
        }
    }

    /// <summary>
    /// Whether a game with no probabilities held is due another ask: never asked, or asked a
    /// <see cref="ProbabilityRetry"/> ago — a fifth early counts, as a beat a moment early must
    /// not cost a whole poll.
    /// </summary>
    private bool ProbabilityRetryDue(Followed game, DateTimeOffset now)
        => game.ProbabilitiesAt is not { } asked || now - asked >= ProbabilityRetry - ProbabilityRetry / 5;

    /// <summary>
    /// The probabilities the store already holds for the game, laid on until an ask comes back.
    /// The writer copies a play's numbers as given, so a write with nothing laid on would clear
    /// every stored play's spread-cover and total-over; with these it rewrites none of them. Asked
    /// once per game taken up; a game new to the store finds nothing, and loses nothing.
    /// </summary>
    private async Task SeedProbabilitiesAsync(int gameId, Followed game, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<XLinesDbContext>();

        var stored = await db.GamePlays.AsNoTracking()
            .Where(p => p.GameId == gameId
                        && (p.HomeWinPct != null || p.SpreadCoverPctHome != null || p.TotalOverPct != null))
            .Select(p => new { p.SourcePlayId, p.HomeWinPct, p.SpreadCoverPctHome, p.TotalOverPct })
            .ToListAsync(ct);

        // An ask may have come back while this was read; it wins.
        if (!game.ProbabilitiesHeld && game.Probabilities.Count == 0)
        {
            game.Probabilities = stored
                .GroupBy(p => p.SourcePlayId)
                .ToDictionary(g => g.Key, g => new CanonicalPlayProbability(
                    g.Key, g.First().HomeWinPct, g.First().SpreadCoverPctHome, g.First().TotalOverPct));
        }

        game.ProbabilitiesSeeded = true;
    }

    /// <summary>
    /// The box score as it stands, from the summary just read, written through the results pass's
    /// path under <see cref="JobKeys.EspnGamecastLive"/> — its own job, so a final holding
    /// only these lines is still owed its stats. The players and their lines only — the game's status and
    /// score stay the scoreboard pass's — and quietly: a box that moved no line writes no run. A
    /// failure is logged and waits the cadence out; it does not cost the game its plays.
    /// </summary>
    private async Task WriteLiveBoxAsync(
        IGamecastSource source, int gameId, Followed game, StatsFetchResult box, DateTimeOffset now, CancellationToken ct)
    {
        game.BoxAt = now;

        if (box.PlayerStats.Count == 0)
            return;

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var stats = scope.ServiceProvider.GetRequiredService<StatsIngestionService>();
            var outcome = await stats.IngestLiveBoxScoreAsync(source.Key, game.Sport, JobKeys.EspnGamecastLive, box, ct);

            if (outcome.RunId != 0)
                logger.LogDebug("Gamecast {GameId}: live box score {Status}, {Rows} rows", gameId, outcome.Status, outcome.RowsIngested);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Gamecast {GameId} ({EventId}): live box score failed; asked again next cadence",
                gameId, game.EventId);
        }
    }

    /// <summary>
    /// A game over: let go, no drive current any more, and the box score asked for once. Run when
    /// the summary says final, and also when a game that left play never got a final summary in
    /// its <see cref="LeavingReads"/> — then the box score may well come back empty. A box score
    /// that will not come is not retried here — the results sweep owes every final its stats
    /// (<see cref="IngestionJobs.DatesAwaitingResultsAsync"/>) and heals it on its own back-off.
    /// </summary>
    private async Task FinishAsync(
        int gameId, Followed game, IGamecastSource source, bool summaryFinal, CancellationToken ct)
    {
        _followed.Remove(gameId);
        _finished.Add(gameId);
        _trouble.Remove(gameId);

        if (!summaryFinal)
        {
            logger.LogInformation(
                "Gamecast {GameId} ({EventId}): out of play, and the summary never said final in {Reads} reads; finishing it",
                gameId, game.EventId, LeavingReads);
        }

        try
        {
            await using (var scope = scopeFactory.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<XLinesDbContext>();
                var current = await db.GameDrives.Where(d => d.GameId == gameId && d.IsCurrent).ToListAsync(ct);

                if (current.Count > 0)
                {
                    foreach (var drive in current)
                    {
                        drive.IsCurrent = false;
                        drive.UpdatedAt = _time.GetUtcNow();
                    }

                    // Through SaveChanges, not a bulk update, so the window hears plays:{id} and drops the marker.
                    await db.SaveChangesAsync(ct);
                }
            }

            await using (var scope = scopeFactory.CreateAsyncScope())
            {
                var stats = scope.ServiceProvider.GetRequiredService<StatsIngestionService>();
                var outcome = await stats.IngestBoxScoreAsync(
                    source, game.Sport, JobKey, LeagueClock.DateOf(game.StartsAt), game.EventId, ct);

                logger.LogInformation(
                    "Gamecast {GameId}: final; box score {Status}, {Rows} rows. No longer followed",
                    gameId, outcome.Status, outcome.RowsIngested);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Gamecast {GameId} ({EventId}): finishing failed; the results sweep will heal the box score",
                gameId, game.EventId);
        }
    }
}
