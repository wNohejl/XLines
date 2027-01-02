using XLines.Core.Entities;
using XLines.Data;
using XLines.Ingestion.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace XLines.Ingestion.Services;

/// <summary>
/// Drives unattended ingestion.
///
/// <para>
/// Three jobs, each triggered by the thing that actually makes it due rather than by the hour:
/// </para>
///
/// <list type="bullet">
///   <item><b>Lines</b> — paced by the provider's remaining allowance, so the day's quota is
///   spent evenly and never overrun. The old fixed three-hour cadence could not be right for
///   two providers with different ceilings, and left the budget guard as the only thing
///   standing between the schedule and an overrun. League by league, each on its own next
///   start, plus one closing scan just before a start (<see cref="Configuration.ClosingScanOptions"/>).</item>
///
///   <item><b>ESPN before a game</b> — the slate is refreshed when the next start is close.
///   Start times move, games get postponed, and a schedule fetched at 09:00 is stale by first
///   pitch.</item>
///
///   <item><b>ESPN while a game is live</b> — the live job reads the scoreboard every
///   <c>LivePoll</c> for any game whose start time has passed but is not yet final, and the loop
///   ticks that fast only while there is one, so a score moves on the desk while the game is
///   actually being played rather than jumping straight from nothing to the final. Its own job,
///   distinct from the pre-game refresh, which stops the moment a game has no future start left
///   to protect.</item>
///
///   <item><b>ESPN after a game</b> — results are fetched once a started game is old enough to
///   have finished, and retried until it is final here. Waiting for the next morning meant a
///   game finishing at 22:00 stayed unsettled for eleven hours.</item>
///
///   <item><b>ESPN for the history</b> — plays for finals from before the gamecast feed, a batch
///   every <c>BackportInterval</c> while any are owed and no game is in play
///   (<see cref="GamecastBackport"/>).</item>
/// </list>
///
/// <para>
/// Every job is an entry in <see cref="IngestionJobs"/>, the same catalog the operator's pull
/// menu runs. Automatic and manual paths therefore cannot drift, and neither can their costs.
/// </para>
///
/// <para>
/// The loop ticks on a short interval and asks what is due rather than sleeping until the next
/// job, so a restart never skips a window and the schedule survives clock drift. Any exception
/// inside a tick is logged and the loop continues — a crashed scheduler would take the whole
/// platform silent, which is worse than one failed run.
/// </para>
///
/// <para>
/// The tick runs the passes with a deadline first — the live poll, the line and closing scans —
/// and never awaits the ones that run for minutes, fighter profiles and the gamecast backport,
/// which run on a task of their own, one at a time (<see cref="TickAsync"/>).
/// </para>
///
/// <para>
/// One host schedules at a time (<see cref="SchedulerLeadership"/>): a tick runs only while this
/// host holds the scheduler's advisory lock, so a second host that came up with the schedule
/// stands by rather than polling and spending beside the first. Without a leadership — a test
/// building the scheduler by hand — every tick runs, as before.
/// </para>
/// </summary>
public class IngestionScheduler(
    IServiceScopeFactory scopeFactory,
    IOptions<IngestionOptions> options,
    ILogger<IngestionScheduler> logger,
    TimeProvider clock,
    SchedulerLeadership? leadership = null) : BackgroundService
{
    private readonly IngestionOptions _options = options.Value;

    /// <summary>
    /// Each league's last scan as this host attempted it. Merged with the runs table every tick
    /// (<see cref="LinePollPlanner.LastScansAsync"/>), which survives a restart; this covers an
    /// attempt that wrote no run, so a scan refused before it reached the provider is not retried
    /// every tick.
    /// </summary>
    private readonly Dictionary<string, DateTimeOffset> _lastLeagueScan = new(StringComparer.OrdinalIgnoreCase);

    private DateTimeOffset? _lastLinePlan;

    private TimeSpan PlanRefresh => Positive(_options.LinePolling.MinimumInterval, new LinePollingOptions().MinimumInterval);

    private DateTimeOffset? _lastSlateRefresh;
    private DateTimeOffset? _lastLivePoll;
    private DateTimeOffset? _lastResultsSweep;
    private DateTimeOffset? _lastRetentionRun;
    private DateTimeOffset? _lastFighterPass;
    private DateTimeOffset? _lastBackport;

    /// <summary>The cadence currently in force, for the Ops surfaces.</summary>
    public PollPlan? CurrentPlan { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Ingestion scheduler started");

        if (!_options.Espn.Enabled)
            logger.LogInformation("ESPN is off ({Switch} is false): fixtures and scores come from The Odds API while a key is held, and no box-score pass will run. ESPN is opt-in; see the desk's Ops window",
                EspnOptIn.Switch);

        // Startup fetches the slate, which is free, and never the lines, which are not.
        //
        // This ran the odds job — the single most expensive thing in the catalog — so every
        // restart during a debugging session billed the provider, and a crash loop would have
        // billed it repeatedly. Its own summary said "runs every job once", which it never did:
        // it ran exactly the one that costs money.
        if (_options.RunOnStartup && await LeadsAsync(stoppingToken))
        {
            await RunJobAsync(JobKeys.EspnSlate, stoppingToken);

            // The first tick would otherwise find no refresh on record and run the slate again.
            if (_options.Espn.Enabled)
                _lastSlateRefresh = clock.GetUtcNow();
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(await NextDelayAsync(clock.GetUtcNow(), stoppingToken), stoppingToken);

                if (await LeadsAsync(stoppingToken))
                    await TickAsync(stoppingToken);
            }
            // Shutdown alone ends the loop: a request that timed out inside a job is cancelled too,
            // and is a failed tick like any other.
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Scheduler tick failed; continuing");
            }
        }

        // A fighter or backport pass in flight sees the same token and stops at its next request.
        await _longPasses;

        logger.LogInformation("Ingestion scheduler stopped");
    }

    /// <summary>Whether this host leads the schedule now; always, with no leadership to ask.</summary>
    private async Task<bool> LeadsAsync(CancellationToken ct)
        => leadership is null || await leadership.LeadsAsync(LeaderRole.Scheduler, ct);

    /// <summary>
    /// How long to sleep before the next tick: <see cref="EspnScheduleOptions.LivePoll"/> while a
    /// game is in play, <see cref="IngestionOptions.TickInterval"/> otherwise.
    ///
    /// <para>
    /// The live pass can only run on a tick, so a fifteen-second poll on a one-minute tick is a
    /// one-minute poll. Ticking fast all the time would buy nothing on a quiet desk but queries,
    /// so the tick drops to the live poll only while there is something live to poll, and comes
    /// back up the tick after the last game goes final. Every other job keeps its own
    /// <c>Due</c> gate, so a faster tick asks them more often and runs them no more often.
    /// </para>
    ///
    /// <para>
    /// A failure to ask — the database restarting — falls back to the ordinary tick rather than
    /// throwing: the loop's catch would otherwise go straight round again and spin.
    /// </para>
    /// </summary>
    public async Task<TimeSpan> NextDelayAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (!_options.GamePasses.Enabled)
            return TickInterval;

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<XLinesDbContext>();

            return await Jobs.EspnLiveJob.InPlay(db, now, _options.EffectiveSports).AnyAsync(ct)
                ? TimeSpan.FromTicks(Math.Min(TickInterval.Ticks, LivePoll.Ticks))
                : TickInterval;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not ask whether a game is in play; ticking at the ordinary interval");
            return TickInterval;
        }
    }

    /// <summary>
    /// The configured tick and live poll, or their defaults when configuration gives zero or less:
    /// <c>Task.Delay</c> throws on a negative delay, and the loop's catch would go straight round
    /// again on every tick, spinning on error logs.
    /// </summary>
    private TimeSpan TickInterval => Positive(_options.TickInterval, new IngestionOptions().TickInterval);

    private TimeSpan LivePoll => Positive(_options.GamePasses.LivePoll, new EspnScheduleOptions().LivePoll);

    private TimeSpan BackportInterval => Positive(_options.Gamecast.BackportInterval, new GamecastOptions().BackportInterval);

    private static TimeSpan Positive(TimeSpan configured, TimeSpan fallback)
        => configured > TimeSpan.Zero ? configured : fallback;

    /// <summary>
    /// One tick. The passes with a deadline run first and in turn: the slate (a start time that
    /// moved is what a closing scan keys off), the live poll, the default source's fixtures, then
    /// the line and closing scans. The ones that can wait come after them: results and the
    /// settlement that grades against them, and the default source's scores. The passes that can
    /// run for minutes — fighter profiles and the gamecast backport — are not awaited here at all
    /// (<see cref="StartLongPassesAsync"/>), so a closing scan never misses its lead, and a live
    /// score never stalls, behind sixty fighters at ESPN's pace.
    /// </summary>
    internal async Task TickAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();

        // Retention first: what makes a game promotable is its start time passing, which
        // happens whether or not anything was polled. Tying this to a poll would leave a
        // late-night slate unpromoted until the next one. It writes the snapshots the line scans
        // write, so it stays on the tick, before them, rather than beside them.
        if (_options.OddsRetention.Enabled && Due(_lastRetentionRun, _options.OddsRetention.Interval, now))
        {
            await RunRetentionAsync(ct);
            _lastRetentionRun = now;
        }

        if (_options.GamePasses.Enabled)
        {
            if (await SlateIsDueAsync(now, ct))
            {
                await RunJobAsync(JobKeys.EspnSlate, ct);
                _lastSlateRefresh = now;
            }

            if (await LivePollIsDueAsync(now, ct))
            {
                await RunJobAsync(JobKeys.EspnLive, ct);
                _lastLivePoll = now;
            }
        }

        // ESPN off: the default stats source (ADR 0026), if a key is held. Its fixtures are free and
        // keep the schedule as the slate did; its scores are metered, so they run only when the
        // operator chose automatic scanning, at most once a league a day, never into the reserve —
        // the job decides each of those (OddsScoresJob.RunScoresAsync), this only asks it often
        // enough to notice a slate that has finished. With ESPN on, none of this runs. The fixtures
        // come before the lines, whose games they are; the scores after.
        var defaultSource = !_options.Espn.Enabled && _options.GamePasses.Enabled && await HasScheduleSourceAsync(ct);

        if (defaultSource && (FixturesAreDue(now) || await FixturesAreDueForStartAsync(now, ct)))
        {
            await RunJobAsync(JobKeys.OddsFixtures, ct);
            _lastFixtures = now;
        }

        // Lines are the one thing the scheduler will not fetch on its own initiative unless
        // explicitly told it may. Everything else on the tick is free, or the scores' own rule
        // decides it; this is not.
        //
        // Asked of the data rather than of configuration, so a switch made in Ops reaches this
        // host and the worker alike without a restart — and switching back stops the spending
        // at the next tick.
        //
        // Asked every tick, league by league: each league keeps its own cadence and a closing scan
        // has a ten-minute window to land in, so neither can wait on one shared interval — nor on
        // a results sweep catching up a missed day's box scores, which is why that comes after.
        if (await LinesRunUnattendedAsync(ct))
            await ScanLinesAsync(now, ct);

        if (_options.GamePasses.Enabled
            && Due(_lastResultsSweep, _options.GamePasses.ResultsRetry, now) && await ResultsAreOwedAsync(ct))
        {
            await RunJobAsync(JobKeys.EspnResults, ct);

            // Results are what settlement grades against, so settle in the same breath
            // rather than leaving graded-able entries waiting for a separate cadence.
            await RunJobAsync(JobKeys.Settle, ct);
            _lastResultsSweep = now;
        }

        if (defaultSource && Due(_lastScoresCheck, ScoresCheck, now))
        {
            _lastScoresCheck = now;
            await RunJobAsync(JobKeys.OddsScores, ct);
        }

        if (_options.GamePasses.Enabled)
            await StartLongPassesAsync(now, ct);
    }

    /// <summary>
    /// The passes that run for minutes, on a task of their own the tick does not await: fighter
    /// profiles (sixty fighters at four paced requests each) and a gamecast backport batch, one after
    /// the other, as they ran on the tick. Started only when the last one has finished, so neither
    /// ever overlaps itself or the other; a tick that finds them still running leaves them to it,
    /// and asks again on the next.
    ///
    /// <para>
    /// They write only what nothing on the tick writes: fighter profiles, and the plays, drives and
    /// header of games already final, which the results pass (games not yet final) does not touch.
    /// A pass is marked done when it finishes, so one that throws is asked for again on the next
    /// tick, as before; the throw is logged and never reaches the loop.
    /// </para>
    /// </summary>
    private async Task StartLongPassesAsync(DateTimeOffset now, CancellationToken ct)
    {
        // ESPN off: both are ESPN's, and neither would run (RunJobAsync).
        if (!_options.Espn.Enabled)
            return;

        if (!_longPasses.IsCompleted)
        {
            logger.LogDebug("Fighter or backport pass still running; not started again this tick");
            return;
        }

        // Fighters on a card ahead, and fighters who have just fought, are owed a profile
        // (ADR 0021). Free to ask, and nothing is fetched when nobody is owed one.
        var fighters = _options.EffectiveSports.Any(Core.Analytics.FightSports.IsFight) && Due(_lastFighterPass, FighterPass, now);

        // Plays for the finals from before the feed, a batch every BackportInterval while any
        // are owed, and never while a game is in play: the live passes have first call on ESPN.
        var backport = _options.Gamecast.Enabled && Due(_lastBackport, BackportInterval, now) && await BackportIsDueAsync(now, ct);

        if (!fighters && !backport)
            return;

        _longPasses = Task.Run(async () =>
        {
            if (fighters && await RunLongPassAsync(JobKeys.EspnFighters, ct))
                _lastFighterPass = now;

            if (backport && await RunLongPassAsync(JobKeys.EspnGamecastBackport, ct))
                _lastBackport = now;
        }, CancellationToken.None);
    }

    /// <summary>The fighter and backport passes in flight, or a completed task; awaited on shutdown.</summary>
    internal Task LongPasses => _longPasses;

    private Task _longPasses = Task.CompletedTask;

    /// <summary>One long pass, its failure logged as a tick's would be. True when it ran to the end.</summary>
    private async Task<bool> RunLongPassAsync(string key, CancellationToken ct)
    {
        try
        {
            await RunJobAsync(key, ct);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Scheduler pass {Job} failed; continuing", key);
            return false;
        }
    }

    private DateTimeOffset? _lastFixtures;
    private DateTimeOffset? _lastScoresCheck;

    /// <summary>The fixtures are read at least this often, games starting or not, so a week ahead stays filled.</summary>
    private static readonly TimeSpan FixtureRefresh = TimeSpan.FromHours(6);

    /// <summary>How often the scores job is asked whether a league is due. Asking costs nothing; the call does.</summary>
    private static readonly TimeSpan ScoresCheck = TimeSpan.FromMinutes(15);

    /// <summary>Whether a key is held for the default source, asked each time: one typed into the desk counts at once.</summary>
    private async Task<bool> HasScheduleSourceAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        return scope.ServiceProvider.GetRequiredService<SourceRegistry>().Port == StatsPort.TheOddsApi;
    }

    private bool FixturesAreDue(DateTimeOffset now) => Due(_lastFixtures, FixtureRefresh, now);

    /// <summary>As the slate: a game starting within the pre-game lead, and not read in the last slate interval.</summary>
    private async Task<bool> FixturesAreDueForStartAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (!Due(_lastFixtures, _options.GamePasses.SlateRefresh, now))
            return false;

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<XLinesDbContext>();
        var horizon = now + _options.GamePasses.PreGameLead;

        return await db.Games.AnyAsync(g => g.StartsAt > now && g.StartsAt <= horizon, ct);
    }

    private async Task<bool> LinesRunUnattendedAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<XLinesDbContext>();
        return await db.LinesRunUnattendedAsync(_options.LinePolling.RunsUnattended, ct);
    }

    private static bool Due(DateTimeOffset? last, TimeSpan every, DateTimeOffset now)
        => last is null || now - last >= every;

    /// <summary>
    /// The slate is due when the next game is close enough that its details could still change,
    /// and we have not already refreshed recently.
    /// </summary>
    private async Task<bool> SlateIsDueAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (!Due(_lastSlateRefresh, _options.GamePasses.SlateRefresh, now))
            return false;

        // A cold desk has no games at all, so the first pass has nothing to key off — take it.
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<XLinesDbContext>();

        if (_lastSlateRefresh is null)
            return true;

        // A fight card is announced and changed — a short-notice replacement, a scrapped bout —
        // all week, and nothing else puts it on the desk (ADR 0021), so a desk holding a fought
        // sport reads its slate at least every few hours, games starting or not.
        if (_options.EffectiveSports.Any(Core.Analytics.FightSports.IsFight) && now - _lastSlateRefresh >= FightCardRefresh)
            return true;

        var horizon = now + _options.GamePasses.PreGameLead;

        return await db.Games.AnyAsync(g => g.StartsAt > now && g.StartsAt <= horizon, ct);
    }

    /// <summary>How often a desk holding a fought sport re-reads the week's cards when nothing else asks it to.</summary>
    private static readonly TimeSpan FightCardRefresh = TimeSpan.FromHours(6);

    /// <summary>How often fighter profiles are checked for fighters owed one.</summary>
    private static readonly TimeSpan FighterPass = TimeSpan.FromHours(1);

    /// <summary>
    /// Live is due when a game is in play (<see cref="Jobs.EspnLiveJob.InPlay"/>) and the last live
    /// poll is stale. The same predicate sets the tick (<see cref="NextDelayAsync"/>), so the
    /// scheduler never ticks fast for a game the live job would not fetch.
    /// </summary>
    private async Task<bool> LivePollIsDueAsync(DateTimeOffset now, CancellationToken ct)
    {
        if (!Due(_lastLivePoll, LivePoll, now))
            return false;

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<XLinesDbContext>();

        return await Jobs.EspnLiveJob.InPlay(db, now, _options.EffectiveSports).AnyAsync(ct);
    }

    /// <summary>
    /// The backport is due while a finished game is owed its plays and no game is in play — the
    /// backport's own question (<see cref="GamecastBackport.IsDueAsync"/>), so the scheduler and an
    /// on-demand run agree on it.
    /// </summary>
    private async Task<bool> BackportIsDueAsync(DateTimeOffset now, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GamecastBackport>().IsDueAsync(now, ct);
    }

    /// <summary>True when a game has started long enough ago to be final and is not final here.</summary>
    private async Task<bool> ResultsAreOwedAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var jobs = scope.ServiceProvider.GetRequiredService<IngestionJobs>();

        var dates = await jobs.DatesAwaitingResultsAsync(_options.GamePasses.ResultsAfterStart, ct);

        return dates.Count > 0;
    }

    /// <summary>
    /// Scans for movement league by league, each at the cadence the remaining budget affords it,
    /// and only a league with something close enough to starting for its price to still be
    /// moving; then any league owed its closing scan.
    ///
    /// <para>
    /// This ran <c>odds:lines</c>, which prices every league, whenever any one league had a game
    /// near — so one league's slate billed all of them. Each scan is now the league's own job,
    /// <c>odds:lines:{sport}</c>, the one its Pull button runs: the budget guard and the reserve
    /// see it exactly as they see a press.
    /// </para>
    /// </summary>
    private async Task ScanLinesAsync(DateTimeOffset now, CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var registry = scope.ServiceProvider.GetRequiredService<SourceRegistry>();
        var planner = scope.ServiceProvider.GetRequiredService<LinePollPlanner>();

        // Planned at most every minimum interval rather than every tick: no league's cadence is
        // shorter than that, and a plan is half a dozen queries and, on a spent month, a warning.
        if (CurrentPlan is null || Due(_lastLinePlan, PlanRefresh, now))
        {
            CurrentPlan = await planner.PlanAsync(registry.OddsSources.Select(s => s.Key).ToList(), ct);
            _lastLinePlan = now;
        }

        if (CurrentPlan is not { } plan)
            return;

        if (plan.Leagues.Count == 0)
        {
            // Nothing starting soon. The budget is best kept for when there is.
            logger.LogDebug("No games inside the movement window; skipping the line scan");
            return;
        }

        var lastScans = LinePacing.Latest(await planner.LastScansAsync(ct), _lastLeagueScan);
        var paced = LinePacing.DueLeagues(plan.Leagues, lastScans, now);

        foreach (var sport in paced)
        {
            var league = plan.Leagues.First(l => l.Sport == sport);

            logger.LogInformation(
                "Line scan, {Sport}: {Credits} credits, next in {Interval}{Bound}{Left}",
                sport, league.CreditsPerScan, league.Interval,
                plan.BoundBy is null ? "" : $", paced by {plan.BoundBy}",
                plan.ScansRemainingToday is null ? "" : $", {plan.ScansRemainingToday} scans left in {plan.WindowLabel} allowance");

            await ScanLeagueAsync(sport, now, ct);
            lastScans[sport] = now;
        }

        // Asked after the paced scans, so a league one of them just priced is not bought twice.
        // The day's cap is counted from the runs those scans leave, so it holds across a restart and
        // across the Web and Worker hosts sharing the database.
        foreach (var closing in await planner.ClosingScansDueAsync(now, lastScans, ct))
        {
            logger.LogInformation("Closing scan, {Sport}: {Start:t} starts within {Lead}",
                closing.Sport, closing.Start, _options.LinePolling.ClosingScan.Lead);

            _lastLeagueScan[closing.Sport] = now;

            // Unattended, so never into the reserve: held back, it writes no run and the cap is not used.
            await using var jobScope = scopeFactory.CreateAsyncScope();
            await jobScope.ServiceProvider.GetRequiredService<IngestionJobs>()
                .RunUnattendedLinesAsync(closing.Sport, closing.LeagueDay, ct);
        }
    }

    /// <summary>
    /// One paced scan, through the unattended entry: the same job a press runs, held back where the
    /// month cannot afford it above the reserve (<see cref="IngestionJobs.RunUnattendedLinesAsync"/>).
    /// </summary>
    private async Task ScanLeagueAsync(string sport, DateTimeOffset now, CancellationToken ct)
    {
        _lastLeagueScan[sport] = now;

        await using var scope = scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IngestionJobs>().RunUnattendedLinesAsync(sport, null, ct);
    }

    private async Task RunJobAsync(string key, CancellationToken ct)
    {
        // ESPN off (EspnOptIn): its passes are not run at all, rather than run against no source
        // and logged as empty every tick. Settlement and the lines are not ESPN's and still run.
        if (!_options.Espn.Enabled && EspnOptIn.IsEspnJob(key))
            return;

        await using var scope = scopeFactory.CreateAsyncScope();
        var jobs = scope.ServiceProvider.GetRequiredService<IngestionJobs>();

        await jobs.RunAsync(key, ct);
    }

    private async Task RunRetentionAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var retention = scope.ServiceProvider.GetRequiredService<OddsRetentionService>();

        try
        {
            await retention.RunAsync(ct);
            await retention.DropEmptyPartitionsAsync(ct);
        }
        catch (Exception ex)
        {
            // Retention is housekeeping. It failing must not stop the scheduler from polling —
            // stale scans cost disk, a silent scheduler costs the product.
            logger.LogError(ex, "Odds retention pass failed");
        }
    }
}
