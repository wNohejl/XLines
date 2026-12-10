using Microsoft.Extensions.Logging;

namespace XLines.Ingestion.Services;

// A game whose reads fail or keep saying "scheduled": counted, backed off, and said once.
public partial class GamecastFeed
{
    /// <summary>
    /// A read that threw. Said once at Warning, with the stack, and at Debug after that until the
    /// game recovers, so a stale event id does not write a stack trace every fifteen seconds.
    /// </summary>
    private void Failed(int gameId, Followed game, DateTimeOffset now, Exception ex)
    {
        var trouble = Note(gameId, now);

        if (trouble.Failures == 1)
            logger.LogWarning(ex, "Gamecast {GameId} ({EventId}): poll failed; continuing", gameId, game.EventId);
        else
            logger.LogDebug("Gamecast {GameId} ({EventId}): poll failed again ({Failures} in a row): {Error}",
                gameId, game.EventId, trouble.Failures, ex.Message);
    }

    /// <summary>A game past its start whose summary still says "scheduled": delayed or suspended.</summary>
    private void Stalled(int gameId, Followed game, DateTimeOffset now)
    {
        var trouble = Note(gameId, now);

        logger.LogDebug("Gamecast {GameId} ({EventId}): not started on ESPN ({Reads} reads in a row)",
            gameId, game.EventId, trouble.Failures);
    }

    /// <summary>Counts a bad read and, past the threshold, sets the next ask a growing while out.</summary>
    private Trouble Note(int gameId, DateTimeOffset now)
    {
        if (!_trouble.TryGetValue(gameId, out var trouble))
            _trouble[gameId] = trouble = new Trouble();

        trouble.Failures++;

        if (trouble.Failures >= FailuresBeforeBackOff)
        {
            // Four polls' worth, doubling: a minute, two, four … at the default cadence, up to the cap.
            var doublings = Math.Min(trouble.Failures - FailuresBeforeBackOff, 10);
            var wait = TimeSpan.FromTicks(Math.Min(Poll.Ticks * 4 * (1L << doublings), MaxBackOff.Ticks));
            trouble.RetryAt = now + wait;

            logger.LogDebug("Gamecast {GameId}: backed off until {RetryAt}", gameId, trouble.RetryAt);
        }

        return trouble;
    }

    private void Recovered(int gameId, Followed game)
    {
        if (_trouble.Remove(gameId, out var trouble) && trouble.Failures >= FailuresBeforeBackOff)
        {
            logger.LogInformation("Gamecast {GameId} ({EventId}): reading again after {Failures} bad reads",
                gameId, game.EventId, trouble.Failures);
        }
    }
}
