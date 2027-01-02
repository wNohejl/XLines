using XLines.Core.Analytics;
using XLines.Core.Entities;
using XLines.Data;
using XLines.Ingestion.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace XLines.Ingestion.Services.Jobs;

/// <summary>Results owed, <see cref="JobKeys.EspnResults"/>: box scores for every day still missing them.</summary>
internal sealed class EspnResultsJob(
    IServiceScopeFactory scopeFactory,
    IOptions<IngestionOptions> options,
    TimeProvider clock) : IIngestionJob
{
    private readonly IngestionOptions _options = options.Value;

    public bool Matches(string key) => key == JobKeys.EspnResults;

    public ValueTask<IReadOnlyList<IngestionJob>> DescribeAsync(JobMenu menu, CancellationToken ct)
        => !menu.Espn
            ? JobSupport.Nothing()
            : JobSupport.Describe(new IngestionJob(
                Key: JobKeys.EspnResults,
                Label: "Results owed",
                Description: "Final scores and box scores for every day still missing them.",
                // A results pass is one scoreboard call per sport plus one per finished game,
                // so the estimate is a floor rather than a promise.
                EstimatedRequests: menu.Stats * menu.Sports.Length,
                Available: menu.Stats > 0,
                Unavailable: menu.Stats > 0 ? null : "No stats source registered.",
                Group: JobGroups.CatchUp));

    /// <summary>
    /// Box scores for every day still missing them, not merely for yesterday.
    ///
    /// <para>
    /// This used to fetch a hardcoded <c>UtcNow.AddDays(-1)</c> while the scheduler decided
    /// whether to run it by asking <see cref="DatesAwaitingResultsAsync"/> which days were
    /// actually owed. The two disagreed, and the disagreement was silent: a day whose results
    /// were missed — the host down, ESPN briefly unavailable, a game finishing after the sweep —
    /// kept the trigger permanently true and kept re-fetching yesterday, which already had its
    /// results. The gap never closed and nothing said so.
    /// </para>
    ///
    /// <para>
    /// Walking the owed days is what makes the daily poll self-healing rather than merely
    /// repetitive.
    /// </para>
    /// </summary>
    public async Task<JobOutcome> RunAsync(JobRun run, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var owed = await DatesAwaitingResultsAsync(_options.GamePasses.ResultsAfterStart, ct);

        // Nothing outstanding still means yesterday, so pressing the button by hand does
        // something sensible on a desk that is already up to date.
        if (owed.Count == 0)
            owed = [LeagueClock.Today(clock).AddDays(-1)];

        // A date that has been swept and is still owed is one a sweep does not heal — a game
        // ESPN never lists as final, or one whose event has moved to another date. Walking it
        // every retry re-fetched every box score on that date, tens of thousands of requests
        // across the lookback from one row. Each fruitless sweep doubles the wait before the
        // next, up to a day, and a date that heals leaves the table.
        var due = owed.Where(d => !_sweptDates.TryGetValue(d, out var s) || now >= s.NextTry).ToList();

        var rows = 0;
        var failures = 0;

        foreach (var date in due)
        {
            if (ct.IsCancellationRequested)
                break;

            var outcome = await JobSupport.RunStatsAsync(scopeFactory, _options, JobKeys.EspnResults, date, schedulesOnly: false, ct);

            rows += outcome.Rows;
            failures += outcome.Failures;
        }

        var (movedRows, movedFailures) = await FindMovedAsync(due, now, ct);
        rows += movedRows;
        failures += movedFailures;

        var stillOwed = (await DatesAwaitingResultsAsync(_options.GamePasses.ResultsAfterStart, ct)).ToHashSet();

        foreach (var date in due)
        {
            if (!stillOwed.Contains(date))
            {
                _sweptDates.TryRemove(date, out _);
                continue;
            }

            var attempts = _sweptDates.TryGetValue(date, out var s) ? s.Attempts + 1 : 1;
            var wait = TimeSpan.FromTicks(Math.Min(
                _options.GamePasses.ResultsRetry.Ticks * (1L << Math.Min(attempts, 8)),
                TimeSpan.FromDays(1).Ticks));

            _sweptDates[date] = (attempts, clock.GetUtcNow() + wait);
        }

        var deferred = owed.Count - due.Count;

        return new JobOutcome(
            JobKeys.EspnResults, failures == 0, rows, failures,
            $"{due.Count} {(due.Count == 1 ? "day" : "days")} swept, {rows:N0} rows"
            + (deferred > 0 ? $", {deferred} still owed and backing off." : "."));
    }

    /// <summary>
    /// How many days either side of its date an NFL game is looked for: inside
    /// <see cref="EntityResolver.SameNflFixtureDrift"/>, so what is found is matched to the game held.
    /// </summary>
    private const int MovedReach = 3;

    /// <summary>
    /// The scoreboards around a swept day that still has an NFL game unplayed on it. The league moves
    /// kickoffs between days, and a game moved while no host was up is listed only on its new day,
    /// which nothing here knew to ask for: Bengals at Colts, listed for Sunday 27 December 2026 and
    /// played on the Saturday, stayed owed for good. The schedule alone, one request a day; naming
    /// the game moves its row to the day it was played, and that day is then owed its box scores as
    /// any other. On the swept day's own back-off, since only a day due is looked around.
    /// </summary>
    private async Task<(int Rows, int Failures)> FindMovedAsync(IReadOnlyList<DateOnly> swept, DateTimeOffset now, CancellationToken ct)
    {
        if (_options.EffectiveSports.FirstOrDefault(s => s.Equals("nfl", StringComparison.OrdinalIgnoreCase)) is not { } nfl
            || swept.Count == 0)
            return (0, 0);

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<XLinesDbContext>();

        var from = LeagueClock.StartOf(swept.Min());
        var to = now - _options.GamePasses.ResultsAfterStart;

        var unplayed = (await db.Games.AsNoTracking()
                .Where(g => g.Sport!.Key == nfl
                            && g.StartsAt >= from && g.StartsAt <= to
                            && g.Status != GameStatus.Final && g.Status != GameStatus.Postponed)
                .Select(g => g.StartsAt)
                .ToListAsync(ct))
            .Select(LeagueClock.DateOf)
            .Where(swept.Contains)
            .Distinct();

        var today = LeagueClock.DateOf(now);
        var around = unplayed
            .SelectMany(d => Enumerable.Range(-MovedReach, 2 * MovedReach + 1).Select(d.AddDays))
            .Where(d => d <= today && !swept.Contains(d))
            .Distinct()
            .Order()
            .ToList();

        var registry = scope.ServiceProvider.GetRequiredService<SourceRegistry>();
        var stats = scope.ServiceProvider.GetRequiredService<StatsIngestionService>();
        var (rows, failures) = (0, 0);

        foreach (var day in around)
        {
            foreach (var source in registry.StatsSources)
            {
                if (ct.IsCancellationRequested)
                    return (rows, failures);

                // As a range day: a game held as final is not walked back by an old scoreboard.
                var outcome = await stats.IngestRangeDayAsync(source, nfl, JobKeys.EspnResults, day, schedulesOnly: true, ct);
                rows += outcome.RowsIngested;
                failures += outcome.Status == RunStatus.Failed ? 1 : 0;
            }
        }

        return (rows, failures);
    }

    /// <summary>Dates swept without healing, and when each is worth trying again.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<DateOnly, (int Attempts, DateTimeOffset NextTry)> _sweptDates = new();

    /// <summary>
    /// Days we are still owed results for: a game that has started and is not final here, or a
    /// final in a sport we ingest that has no box score.
    ///
    /// <para>
    /// The second half is the one that was missing. The live poll reads the scoreboard, which
    /// carries the score and the final status but not the box score; a game it saw go final was
    /// never owed again, so the results sweep never fetched its stats. All fifteen games of
    /// 22 September 2026 sat final without a stat line until this — the data-quality alert
    /// named them and nothing healed them. A final ESPN never gives a box score for is retried on
    /// the sweep's own back-off, not every tick.
    /// </para>
    /// </summary>
    public async Task<IReadOnlyList<DateOnly>> DatesAwaitingResultsAsync(
        TimeSpan settleAfter, CancellationToken ct = default)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<XLinesDbContext>();

        var cutoff = clock.GetUtcNow() - settleAfter;
        var sports = _options.EffectiveSports;

        var since = cutoff - _options.GamePasses.ResultsLookback;
        var statsOwed = StatsOwed(db, sports, since, cutoff);

        var starts = await db.Games
            .Where(g => g.StartsAt <= cutoff
                        && g.StartsAt >= since
                        && g.Status != GameStatus.Postponed
                        && (g.Status != GameStatus.Final || statsOwed.Any(o => o.Id == g.Id)))
            .Select(g => g.StartsAt)
            .ToListAsync(ct);

        return starts
            .Select(LeagueClock.DateOf)
            .Distinct()
            .OrderBy(d => d)
            .ToList();
    }

    /// <summary>
    /// Finals in a configured league still owed their stats: no stat line from a run other than
    /// the live box's (<see cref="JobKeys.EspnGamecastLive"/>). A mid-game box is not a final's, so a game
    /// whose final box never came stays owed until the sweep's or the feed's final write lands —
    /// and that write re-stamps every line it touches, unchanged ones included, so it settles the
    /// debt (<see cref="StatsIngestionService"/>). Any window is the caller's.
    /// </summary>
    public static IQueryable<Game> StatsOwed(XLinesDbContext db, IReadOnlyList<string> sports)
        => db.Games.Where(g => g.Status == GameStatus.Final
                               && sports.Contains(g.Sport!.Key)
                               && !db.PlayerGameStats.Any(s => s.GameId == g.Id
                                   && !db.IngestionRuns.Any(r => r.Id == s.IngestionRunId
                                                                 && r.JobKey == JobKeys.EspnGamecastLive)));

    /// <summary>
    /// <see cref="StatsOwed(XLinesDbContext, IReadOnlyList{string})"/> for games starting from
    /// <paramref name="from"/> to <paramref name="to"/>, with the stat lines it looks through held to
    /// the same window. The same games — a game's lines share its start — but the planner reads the
    /// window's lines by their games instead of every line the record holds to anti-join against.
    /// </summary>
    public static IQueryable<Game> StatsOwed(
        XLinesDbContext db, IReadOnlyList<string> sports, DateTimeOffset from, DateTimeOffset to)
        => db.Games.Where(g => g.Status == GameStatus.Final
                               && g.StartsAt >= from && g.StartsAt <= to
                               && sports.Contains(g.Sport!.Key)
                               && !db.PlayerGameStats.Any(s => s.GameId == g.Id
                                   && s.Game!.StartsAt >= from && s.Game.StartsAt <= to
                                   && !db.IngestionRuns.Any(r => r.Id == s.IngestionRunId
                                                                 && r.JobKey == JobKeys.EspnGamecastLive)));
}
