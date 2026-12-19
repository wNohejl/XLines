using XLines.Core.Contracts;
using XLines.Ingestion.Adapters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace XLines.Ingestion.Services;

// The core API's lead for a watched game, and how late each play was when it landed.
public partial class GamecastFeed
{
    /// <summary>The longest the core lead waits after failing before it asks again.</summary>
    private static readonly TimeSpan MaxCoreBackOff = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Whether this read takes the core API's lead: switched on (<see cref="Configuration.GamecastOptions.CoreLead"/>),
    /// a window watching, the game being played as its last read had it, not leaving play, and not
    /// waiting out a failure. A game nobody watches is never asked: the lead is for the play someone
    /// is looking for, and ESPN's patience is not spent on the rest.
    /// </summary>
    private bool Leads(bool watched, bool leaving, Followed game, DateTimeOffset now)
        => _options.CoreLead && watched && !leaving && game.InPlay
           && (game.CoreRetryAt is not { } retry || now >= retry);

    /// <summary>
    /// The core API's lead (spec 2026-12-10): the game's situation, one small document, and — when
    /// the last play it names is one the store does not hold — that play, written at once through
    /// <see cref="GamecastWriter.WriteNewPlaysAsync"/>, so the window has a real play row a quarter
    /// of a minute before the summary lists it. A play named last time, or one the last summary
    /// listed, is not fetched. The summary's upsert later writes the play in full; the writer never
    /// lets this one overwrite it. A failure is this lead's alone: said once, then quietly, and the
    /// lead waits a growing while before it asks again; the summary's read carries on regardless,
    /// and nothing escapes.
    /// </summary>
    private async Task CoreLeadAsync(IGamecastSource source, int gameId, Followed game, DateTimeOffset now, CancellationToken ct)
    {
        try
        {
            CanonicalPlay? play;
            string id;
            GamecastRequest request;

            using (var marked = GamecastRequest.Begin(watched: true, ReadTimeout))
            {
                request = marked.Request;

                if (await source.FetchSituationAsync(game.Sport, game.EventId, ct) is not { LastPlayId: { } named })
                {
                    game.CoreFailures = 0;
                    return;
                }

                id = named;

                bool listed;
                lock (game.Listed)
                    listed = game.Listed.Contains(id);

                if (id == game.CoreLastId || listed)
                {
                    game.CoreLastId = id;
                    game.CoreFailures = 0;
                    return;
                }

                play = await source.FetchPlayAsync(game.Sport, game.EventId, id, ct);
            }

            game.CoreLastId = id;
            game.CoreFailures = 0;

            if (play is null)
                return;

            await game.WriteGate.WaitAsync(ct);

            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var writer = scope.ServiceProvider.GetRequiredService<GamecastWriter>();
                var written = await writer.WriteNewPlaysAsync(gameId, source.Key, [play], ct);

                if (written.PlaysInserted > 0)
                    Landed(gameId, game, written, GamecastPlaySource.Core, now, request);
            }
            finally
            {
                game.WriteGate.Release();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            game.CoreFailures++;

            // Two beats after the first failure, four after the second, and so on to the cap: the
            // summary carries the game meanwhile, so the lead need not be in a hurry to come back.
            var doublings = Math.Min(game.CoreFailures, 6);
            var wait = TimeSpan.FromTicks(Math.Min(Beat.Ticks * (1L << doublings), MaxCoreBackOff.Ticks));
            game.CoreRetryAt = now + wait;

            if (game.CoreFailures == 1)
                logger.LogWarning(ex, "Gamecast {GameId} ({EventId}): the core API's lead failed; the summary carries on, and the lead is asked again in {Wait}",
                    gameId, game.EventId, wait);
            else
                logger.LogDebug("Gamecast {GameId} ({EventId}): the core API's lead failed again ({Failures} in a row): {Error}",
                    gameId, game.EventId, game.CoreFailures, ex.Message);
        }
    }

    /// <summary>
    /// A watched read brought a play: one line at Information saying where the time went — from the
    /// beat the read was due on to the pacer's turn, the response, and the write — and how long after
    /// it happened the newest play landed, by ESPN's own stamp of it. Kept for the window too
    /// (<see cref="GamecastFeedSnapshot.Latency"/>), with the middle of the last few, so its tag can
    /// say how far behind the plays run. A play ESPN gave no stamp is written and not measured.
    /// </summary>
    private void Landed(int gameId, Followed game, GamecastWriteResult written, GamecastPlaySource source,
        DateTimeOffset due, GamecastRequest request)
    {
        var at = _time.GetUtcNow();

        static string Ms(DateTimeOffset? stamp, DateTimeOffset from)
            => stamp is { } s ? $"{Math.Max(0, (s - from).TotalMilliseconds):0}" : "?";

        TimeSpan? lag = written.NewestInserted is { } happened ? Max(TimeSpan.Zero, at - happened) : null;

        if (lag is { } late)
        {
            TimeSpan typical;

            lock (game.Delays)
            {
                game.Delays.Enqueue(late);
                while (game.Delays.Count > DelaysKept)
                    game.Delays.Dequeue();

                var sorted = game.Delays.Order().ToList();
                typical = sorted[sorted.Count / 2];
            }

            _latency[gameId] = new GamecastLatency(late, typical, source, at);
        }

        logger.LogInformation(
            "Gamecast {GameId}: {Plays} new from the {Source}; turn +{TurnMs} ms, response +{ResponseMs} ms, written +{WrittenMs} ms after the beat; newest landed {Lag} after it happened",
            gameId, written.PlaysInserted, source == GamecastPlaySource.Core ? "core API" : "summary",
            Ms(request.TurnAt, due), Ms(request.ArrivedAt, due), Ms(at, due),
            lag is { } l ? $"{l.TotalSeconds:0.0} s" : "an unknown time");
    }

    /// <summary>
    /// The scoreboard's plays since the last look (<see cref="GamecastLanes.TakePlayed"/>), stamped on
    /// the games followed: what takes a watched game back onto the fast lane at the second half's
    /// first play, before its summary stops saying halftime.
    /// </summary>
    private void NotePlayed()
    {
        foreach (var (gameId, at) in lanes.TakePlayed())
        {
            if (!_followed.TryGetValue(gameId, out var game) || (game.PlayedAt is { } was && at <= was))
                continue;

            game.PlayedAt = at;

            // A play after halftime began: the game is being played again, and rides from this beat,
            // not from the first summary to stop saying halftime a quarter of a minute later.
            if (game.HalftimeSince is { } half && at > half)
                game.InPlay = true;
        }
    }

    /// <summary>
    /// A watched game's summary asked now, marked as its read, for the beat to write when its turn in
    /// the loop comes: the riding games' requests go out together rather than one after another.
    /// </summary>
    private Task<(CanonicalGamecast? Gamecast, GamecastRequest Request)> Prefetch(IGamecastSource source, Followed game, CancellationToken ct)
    {
        var marked = GamecastRequest.Begin(watched: true, ReadTimeout);

        try
        {
            return Read(marked.Request);
        }
        finally
        {
            // The task above carries the marking with it; the loop's own flow is left unmarked.
            marked.Dispose();
        }

        async Task<(CanonicalGamecast?, GamecastRequest)> Read(GamecastRequest request)
            => (await source.FetchGamecastAsync(game.Sport, game.EventId, ct), request);
    }
}
