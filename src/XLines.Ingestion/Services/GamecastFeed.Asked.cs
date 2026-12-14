using XLines.Ingestion.Adapters;
using XLines.Ingestion.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace XLines.Ingestion.Services;

// The reads asked for between polls: a window's new watch and the scoreboard's word that a play happened.
public partial class GamecastFeed
{
    /// <summary>
    /// The least gap between an unwatched game's reads that an ask may close: half its
    /// <see cref="UnwatchedPoll"/>, so with a play every few seconds the game is read about twice
    /// as often as nobody asking would read it, within the poll's spare room, and its full
    /// reads still fall on their own cadence.
    /// </summary>
    private TimeSpan AskedGap => UnwatchedPoll / 2;

    /// <summary>The lanes' wake, as a task that never throws: false once the feed is stopping.</summary>
    private async Task<bool> AskedAsync(CancellationToken ct)
    {
        try
        {
            return await lanes.AskedAsync(ct);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// The reads asked for between polls (<see cref="GamecastLanes.AskRead"/>): a game a window has
    /// just begun to watch, and a game whose scoreboard state moved. Run when the feed is woken and
    /// after every beat, so an ask a beat's own read answered costs nothing more.
    ///
    /// <para>
    /// Each game is read once, as the beats read it: watched games first and as watched reads, so a
    /// watch taken mid-cycle is read now and, live and at no break, rides the watched fast lane from
    /// the next beat, a game it has not read since a restart included (the last poll's in-play list
    /// names it). An ask is answered by any read that began after it, and a game read less than a
    /// beat ago keeps its ask for the next beat rather than being read twice on one. An unwatched
    /// game is read only where the last poll left room under its own ceiling
    /// (<see cref="GamecastOptions.MaxFollowedGames"/> plus <see cref="GamecastOptions.SlowLanePerPoll"/>),
    /// one read of that room each, and no oftener than <see cref="AskedGap"/> after its last read (the
    /// ask waits out the gap); its full read keeps its own cadence, which the read on an ask does not
    /// move. With no room, or backed off, its ask is let go and its turn comes as it would have. A game this feed does not
    /// read — another league, not in play, finished — is let go at once. Before the first poll
    /// nothing is known and the asks wait for it. Public so a test can drive the clock.
    /// </para>
    /// </summary>
    public async Task ReadAskedAsync(DateTimeOffset now, CancellationToken ct)
    {
        foreach (var (gameId, at) in lanes.TakeAsked())
        {
            if (!_asked.TryGetValue(gameId, out var held) || at < held)
                _asked[gameId] = at;
        }

        NotePlayed();

        if (_asked.Count == 0 || !_polled)
            return;

        _passStartedAt = _time.GetUtcNow();
        var watched = Watched(now);
        var due = new List<(int Id, Followed Game, bool Watched)>();

        foreach (var (gameId, at) in _asked.OrderBy(a => !watched.Contains(a.Key)).ThenBy(a => a.Key).ToList())
        {
            _followed.TryGetValue(gameId, out var known);
            var isWatched = watched.Contains(gameId);

            if (!_inPlay.TryGetValue(gameId, out var on) || _finished.Contains(gameId)
                || (known?.ReadBeganAt is { } began && began >= at))
            {
                _asked.Remove(gameId);
                continue;
            }

            if (known is not null && ReadWithinBeat(known, now))
                continue;

            // An unwatched game is read on an ask at most once every half of its own gap, by any read:
            // a play every few seconds otherwise spent a summary on every one. The ask is kept, so the
            // play is read once the gap has run, or by the poll's full read if that comes first.
            if (!isWatched && known?.ReadBeganAt is { } readBegan && now - readBegan < AskedGap)
                continue;

            _asked.Remove(gameId);

            if (!isWatched)
            {
                if (BackedOff(gameId, now) || _spare <= 0)
                    continue;

                _spare--;
            }

            due.Add((gameId, known ?? new Followed(on.Sport, on.EventId, on.StartsAt), isWatched));
        }

        if (due.Count == 0)
            return;

        await using var scope = scopeFactory.CreateAsyncScope();

        if (scope.ServiceProvider.GetService<IGamecastSource>() is not { } source)
            return;

        foreach (var (gameId, game, isWatched) in due)
        {
            ct.ThrowIfCancellationRequested();
            // The play read alone, as a beat's: the poll keeps the box and probability cadences.
            await FollowAsync(source, gameId, game, leaving: false, isWatched, now, ct, fast: true);
            game.ReadOnAsk = true;
        }

        if (lanes.Snapshot is { } last)
            lanes.Report(Between(last, watched));
    }

    /// <summary>
    /// The last poll's snapshot as a pass between polls leaves it: when each game was last read,
    /// the watched games riding the fast lane, and a watched game the poll dealt to the slow lane
    /// shown in the fast one — every poll reads a watched game, and the asks read it at once, so it
    /// is not read in turn however the last poll dealt it.
    /// </summary>
    private GamecastFeedSnapshot Between(GamecastFeedSnapshot last, IReadOnlySet<int> watched)
    {
        var games = last.Games;

        if (watched.Any(id => games.TryGetValue(id, out var lane) && lane == GamecastLane.Slow))
        {
            var dealt = new Dictionary<int, GamecastLane>(games);

            foreach (var id in watched.Where(id => dealt.TryGetValue(id, out var lane) && lane == GamecastLane.Slow))
                dealt[id] = GamecastLane.Fast;

            games = dealt;
        }

        return last with
        {
            Games = games,
            LastReadAt = new Dictionary<int, DateTimeOffset>(_lastReadAt),
            WatchedFast = Riding(watched),
            WatchedPoll = WatchedPoll,
            Latency = new Dictionary<int, GamecastLatency>(_latency)
        };
    }
}
