using XLines.Core.Analytics;
using XLines.Core.Contracts;
using XLines.Data;
using XLines.Ingestion.Adapters;
using XLines.Ingestion.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace XLines.Ingestion.Services;

/// <summary>
/// Follows games in play, play by play (spec 2026-10-24 §6.3).
///
/// <para>
/// Every <see cref="GamecastOptions.Poll"/> it asks which games are on — the scheduler's own
/// question, <see cref="Jobs.EspnLiveJob.InPlay"/>, so the feed never follows a game the live pass
/// would not refresh — and for each reads ESPN's summary and writes it through
/// <see cref="GamecastWriter"/>. A write that changed something raises <c>plays:{gameId}</c>, and
/// a Gamecast window watching that appends the plays; a poll that saw nothing new writes nothing
/// and raises nothing. The core API's probabilities are a second request, asked every
/// <see cref="GamecastOptions.ProbabilityPoll"/> once the summary calls the game live, and laid
/// onto every write in between, so a play keeps its spread-cover and total-over numbers between
/// asks rather than flickering to empty.
/// </para>
///
/// <para>
/// The box score is live too (§6.1), and costs no request: every
/// <see cref="GamecastOptions.BoxPoll"/> the summary being read anyway is also parsed for its box,
/// by the results pass's own parse, and the players' lines are written through the results
/// pass's path under <see cref="JobKeys.EspnGamecastLive"/>, a job apart from the final
/// box's, because a mid-game line is not a final's stats. Only the lines and the players they need — never the
/// game, whose status and score are the scoreboard pass's — and a box that moved no line writes
/// no run and raises no notice.
/// </para>
///
/// <para>
/// One port for the whole poll, and one pacer for the process: every ESPN request, the feed's and
/// everyone else's, waits its turn at <see cref="EspnPacer"/>, <c>RequestDelay</c> apart. The
/// feed's reads are marked (<see cref="GamecastRequest"/>): each is asked once and given
/// <see cref="GamecastOptions.ReadTimeout"/> — the next poll is its retry — and a watched game's
/// goes ahead of any other request waiting, so a backfill or a scoreboard pass running beside the
/// feed costs the game someone has open one request's gap at most.
/// </para>
///
/// <para>
/// The game a window is watching comes before everything. It is read first in every poll, every
/// poll, whatever it says — at a break, past the ceiling, failing — and never backed off: every
/// poll is its retry. A game nobody watches adapts: a live one is read every
/// <see cref="GamecastOptions.UnwatchedPoll"/>, and every <see cref="GamecastOptions.BreakPoll"/>
/// while its header says halftime or the end of a quarter. The polls fall on a fixed beat, a
/// <see cref="GamecastOptions.Poll"/> apart however long each takes. And a read whose gamecast
/// hashes the same as the last one written is not written again: the writer would load the game
/// only to find nothing to save. The hash is held in memory, so a restart, or a failed write,
/// writes in full once.
/// </para>
///
/// <para>
/// A watched game being played is read faster still: every <see cref="GamecastOptions.WatchedPoll"/>
/// (five seconds), on beats between the polls that read nothing else and ask nothing of the
/// database (<see cref="WatchedPollAsync"/>). The Gamecast window is there to show a play before
/// the broadcast does, and at the poll's fifteen seconds the read alone cost a play seven and a
/// half on average. Bounded: at most <see cref="GamecastOptions.MaxWatchedFast"/> games ride it,
/// earliest start first, and a game rides only while its last read succeeded and called it live
/// at no break — so a failing game, one at halftime and one leaving play are back at the poll's
/// pace, and the back-off and the break cadence stay what they were. Each fast read is a watched
/// read in every way: asked once, <see cref="GamecastOptions.ReadTimeout"/>, first at the pacer,
/// and the beats are one loop, so a slow read never overlaps the next.
/// </para>
///
/// <para>
/// Between its beats the feed can be woken (<see cref="GamecastLanes.AskRead"/>, <see cref="ReadAskedAsync"/>).
/// A window that begins watching a game asks for it, so the watch is read at once — a game in the
/// slow lane, or not read at all since a restart, included — and rides the watched fast lane from
/// the next beat, rather than waiting up to a poll to be dealt into the fast lane and a beat more to
/// have a last read the lane could go on. And the scoreboard pass, which usually hears of a play
/// before the summary holds it, asks for a game whose last play, possession or down it saw move. One
/// read a game, never two on one beat, through the pacer as any read; an unwatched game's ask only
/// in the room its poll left.
/// </para>
///
/// <para>
/// When a game goes final the feed writes the final summary, clears the game's current drive —
/// a drive ESPN stopped calling current can otherwise stay current here for good — and writes the
/// box score once, through the path the results sweep takes, so the final box is on the desk
/// without waiting for the sweep. Then it lets the game go. "Goes final" is read from ESPN's
/// summary, not from our row: the scoreboard pass often lands the final first, and the summary
/// is cached apart and can still say live for a poll or two. So a game that drops out of play
/// while followed is read on until its summary says final too, up to <see cref="LeavingReads"/>
/// reads, and finished regardless after that.
/// </para>
///
/// <para>
/// Two lanes, so no game in play is left without plays. The fast lane is the first
/// <see cref="GamecastOptions.MaxFollowedGames"/> games, read every poll (an unwatched one as its
/// cadence falls due): the games a window is watching (<see cref="GamecastLanes.Watched"/>) first,
/// all of them however many, then the healthy before the ones in trouble, earliest start first — so
/// the game someone has open takes a slot from one nobody is looking at. Every other game on is in the slow lane, read in turn by game id,
/// <see cref="GamecastOptions.SlowLanePerPoll"/> a poll: on a seven-game window each of the three
/// past the ceiling is read every third poll instead of not at all. A slow game keeps what the feed
/// holds for it between its turns — its probabilities, its box cadence — and the probability and
/// box cadences are clocks, not counts, so a turn asks for probabilities only when one is due. A
/// slow game that leaves play is read every poll until it is finished, as any leaving game is.
/// After every poll the lanes are reported to <see cref="GamecastLanes"/>, where a window reads
/// which lane its game is in and when it was last read.
/// </para>
///
/// <para>
/// Bounded three times over. At most <see cref="GamecastOptions.MaxFollowedGames"/> plus
/// <see cref="GamecastOptions.SlowLanePerPoll"/> summaries a poll, and said once when the ceiling
/// bites rather than every fifteen seconds. A failure on one game is logged and the rest of the poll carries on, as the loop
/// carries on past a failed poll. And a game that fails, or whose summary stays "scheduled", for
/// <see cref="FailuresBeforeBackOff"/> reads in a row is backed off for a growing while and gives
/// its slot to the healthy games — a stale event id would otherwise hold slot one for the day
/// the game stays in play. A crashed feed would leave every window silent, which is worse than a
/// game missing a poll.
/// </para>
///
/// <para>
/// Each game is written in a fresh scope, so one game's change tracker never carries into the
/// next game's save. What the feed holds between polls — the games followed, when each last asked
/// for probabilities, the games it has finished with, the games in trouble, the slow lane's turn — is in memory: a
/// restart re-reads what is on and loses nothing the store does not already hold.
/// </para>
///
/// <para>
/// A window watching from another process counts as one here (spec 2026-12-09 §2.1): its host
/// leases the game in <c>GamecastInterests</c> (<see cref="GamecastLeases"/>), and the poll's
/// in-play query reads the live leases with the games, so a desk whose web host does not schedule
/// still puts its open game in the watched fast lane of the Worker's feed. And one feed polls at a
/// time: each beat runs only while this host leads (<see cref="SchedulerLeadership"/>); a host
/// standing by reads nothing and reports no lanes.
/// </para>
/// </summary>
public partial class GamecastFeed(
    IServiceScopeFactory scopeFactory,
    IOptions<IngestionOptions> options,
    GamecastLanes lanes,
    ILogger<GamecastFeed> logger,
    TimeProvider? time = null,
    SchedulerLeadership? leadership = null) : BackgroundService
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    private readonly GamecastOptions _options = options.Value.Gamecast;

    /// <summary>
    /// Polls on a fixed beat: a <see cref="PeriodicTimer"/>'s ticks are a <see cref="Poll"/>
    /// apart from when the feed started, however long a poll took, where a delay after each poll
    /// added the poll's own length to every gap and a watched game's plays drifted later through
    /// the game. A poll that overruns its tick starts the next at once; ticks it missed are not
    /// made up. A failed poll waits for the next tick too, rather than spinning on the database.
    /// </summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            logger.LogInformation("Gamecast feed is switched off (Ingestion:Gamecast:Enabled)");
            return;
        }

        logger.LogInformation(
            "Gamecast feed started: {Sports}, every {Poll} for a watched game ({Watched} for up to {MaxWatched} while played), {Unwatched} for one nobody watches ({Break} at a break), up to {Max} games every poll and {Slow} more a poll in turn",
            string.Join(", ", _options.EffectiveSports), Poll, (object?)WatchedPoll ?? "off", _options.MaxWatchedFast,
            UnwatchedPoll, BreakPoll, _options.MaxFollowedGames, SlowLanePerPoll);

        // The beat is the watched fast lane's while it is on; a full poll falls on the beat that
        // reaches its time (half a beat early counts, as Due's half poll does), and the beats
        // between read only the watched games riding the lane. Off, every beat is a poll, as before.
        var beat = Beat;
        using var timer = new PeriodicTimer(beat, _time);
        var nextPoll = _time.GetUtcNow();

        // The timer's tick and the lanes' wake are each awaited once at a time and kept across
        // turns: a wake that comes first leaves the tick pending, to be awaited again, so the beat
        // keeps its grid however often the feed is woken between ticks.
        Task<bool>? tick = null;
        Task<bool>? asked = null;
        var ticked = true;

        while (true)
        {
            try
            {
                // Standing by: another host's feed reads the plays. Asked again on a later beat.
                if (await LeadsAsync(stoppingToken))
                {
                    var now = _time.GetUtcNow();

                    if (!ticked)
                    {
                        // Woken between beats: a window began watching, or the scoreboard saw a play.
                        await ReadAskedAsync(now, stoppingToken);
                    }
                    else
                    {
                        if (now + beat / 2 >= nextPoll)
                        {
                            nextPoll = NextPollAfter(nextPoll, now, Poll);
                            await PollAsync(now, stoppingToken);
                        }
                        else
                        {
                            await WatchedPollAsync(now, stoppingToken);
                        }

                        // Whatever was asked while the beat read, and is not answered by it.
                        await ReadAskedAsync(now, stoppingToken);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // The database restarting, say.
                logger.LogError(ex, "Gamecast poll failed; continuing");
            }

            tick ??= NextTickAsync(timer, stoppingToken);
            asked ??= AskedAsync(stoppingToken);

            var woke = await Task.WhenAny(tick, asked);
            ticked = woke == tick;

            if (ticked)
            {
                if (!await tick)
                    break;

                tick = null;
            }
            else
            {
                if (!await asked)
                    break;

                asked = null;
            }
        }

        logger.LogInformation("Gamecast feed stopped");
    }

    /// <summary>
    /// The next poll's time: a <paramref name="poll"/> on from the last one due, on its own beat,
    /// with any polls an overrun passed skipped rather than made up.
    /// </summary>
    internal static DateTimeOffset NextPollAfter(DateTimeOffset due, DateTimeOffset now, TimeSpan poll)
    {
        var next = due + poll;

        if (next <= now)
            next += poll * (Math.Floor((now - next) / poll) + 1);

        return next;
    }

    /// <summary>
    /// A beat between polls: only the watched games riding the watched fast lane
    /// (<see cref="Riding"/>) are read, each as a watched read in every way a poll reads it — one
    /// ask, <see cref="GamecastOptions.ReadTimeout"/>, first at the pacer, the same fingerprint, the
    /// probability and box cadences on their own clocks. Nothing is asked of the database: the
    /// games are the ones the last poll found in play. Public so a test can drive the clock.
    /// </summary>
    public async Task WatchedPollAsync(DateTimeOffset now, CancellationToken ct)
    {
        _passStartedAt = _time.GetUtcNow();
        NotePlayed();
        var watched = Watched(now);
        var riding = Riding(watched);

        if (riding.Count == 0)
        {
            // Nothing rides the lane now (the window on its last game closed, say), and the
            // snapshot is told at once rather than at the next poll, so no window keeps saying it is
            // read every beat. A beat with nothing to clear reports nothing.
            if (lanes.Snapshot is { WatchedFast.Count: > 0 } stale)
                lanes.Report(Between(stale, watched));

            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();

        if (scope.ServiceProvider.GetService<IGamecastSource>() is not { } source)
            return;

        // The riding games' summaries asked together, each a watched read at the pacer; then each
        // written in turn, as it comes, with its core lead beside it. The beat is the play read
        // alone: no box score and no probabilities, which keep their cadence on the polls.
        var due = new List<(int Id, Followed Game)>();
        foreach (var gameId in riding)
        {
            if (_followed.TryGetValue(gameId, out var game) && !ReadTooRecently(game, now))
                due.Add((gameId, game));
        }

        var reads = due.Select(d => Prefetch(source, d.Game, ct)).ToList();

        for (var i = 0; i < due.Count; i++)
        {
            ct.ThrowIfCancellationRequested();

            var (gameId, game) = due[i];
            await FollowAsync(source, gameId, game, leaving: false, watched: true, now, ct, fast: true, prefetched: reads[i]);
            game.ReadOnAsk = false;
        }

        if (lanes.Snapshot is { } last)
            lanes.Report(Between(last, watched));
    }

    /// <summary>
    /// Whether a beat would read the game too soon after its last read began: a poll that overran
    /// its tick starts the next beat at once, and without this a watched game read late in the poll
    /// would be read again a moment later. A fifth of a beat early still counts as on time, as a
    /// tick a few milliseconds early or a poll that began a little late must not cost a whole beat.
    /// </summary>
    private bool ReadTooRecently(Followed game, DateTimeOffset now)
        => WatchedPoll is { } beat && game.ReadBeganAt is { } began && now - began < beat - beat / 5;

    /// <summary>
    /// Whether the game's last read began within the loop's beat (<see cref="Beat"/>), a fifth early
    /// counting as on time: what keeps an ask, and the poll after a read on an ask, from reading a
    /// game twice on one beat whether or not the watched fast lane is on.
    /// </summary>
    private bool ReadWithinBeat(Followed game, DateTimeOffset now)
        => game.ReadBeganAt is { } began && now - began < Beat - Beat / 5;

    /// <summary>One poll: every game in play read and written once. Public so a test can drive the clock.</summary>
    public async Task PollAsync(DateTimeOffset now, CancellationToken ct)
    {
        _passStartedAt = _time.GetUtcNow();

        // The poll's scope holds the one port every request goes through, so its pacing spans the games.
        await using var scope = scopeFactory.CreateAsyncScope();

        if (scope.ServiceProvider.GetService<IGamecastSource>() is not { } source)
        {
            if (!_noSourceReported)
                logger.LogInformation("Gamecast feed idle: no gamecast source is registered (Ingestion:Espn:Enabled)");

            _noSourceReported = true;
            return;
        }

        var db = scope.ServiceProvider.GetRequiredService<XLinesDbContext>();

        var inPlay = (await Jobs.EspnLiveJob.InPlay(db, now, _options.EffectiveSports)
                .OrderBy(g => g.StartsAt)
                .ThenBy(g => g.Id)
                .Select(g => new
                {
                    g.Id,
                    Sport = g.Sport!.Key,
                    g.StartsAt,
                    g.ExternalIds,
                    // A window on another host watching it (GamecastLeases): one EXISTS on the key.
                    Leased = GamecastLeases.Leased(db, now).Contains(g.Id)
                })
                .ToListAsync(ct))
            .Where(g => g.ExternalIds.ContainsKey(source.Key))
            .ToList();

        _leased = inPlay.Where(g => g.Leased).Select(g => g.Id).ToHashSet();
        await SweepLeasesAsync(db, now, ct);
        NotePlayed();

        // What an ask between polls may read: a game in play here, followed yet or not.
        _inPlay = inPlay.ToDictionary(g => g.Id, g => new InPlayGame(g.Sport, g.ExternalIds[source.Key], g.StartsAt));
        _polled = true;

        var onNow = inPlay.Select(g => g.Id).ToHashSet();

        // A finished game is forgotten once it has left play here as well, and so is a game in trouble.
        _finished.IntersectWith(onNow);

        foreach (var gone in _trouble.Keys.Where(id => !onNow.Contains(id)).ToList())
            _trouble.Remove(gone);

        // A backed-off game is out of the running until its wait is over — unless a window is
        // watching it, when every poll is its retry. The fast lane takes the watched games first,
        // then the healthy before the ones still in trouble (stable sorts, so earliest start first
        // within each).
        var watched = Watched(now);

        var candidates = inPlay
            .Where(g => !_finished.Contains(g.Id) && (watched.Contains(g.Id) || !BackedOff(g.Id, now)))
            .OrderBy(g => !watched.Contains(g.Id))
            .ThenBy(g => InTrouble(g.Id))
            .ToList();

        var max = Math.Max(0, _options.MaxFollowedGames);
        var perPoll = SlowLanePerPoll;

        // Every watched game, however many, and the ceiling's slots they leave to the rest. The
        // game someone has open is never the one the ceiling leaves out.
        var watchedOn = candidates.Count(g => watched.Contains(g.Id));
        max = Math.Max(max, watchedOn);

        var fast = candidates.Take(max).ToList();

        // Everything else on, in turn by id. Off, the slow lane holds nothing, as before it existed.
        var slow = perPoll > 0
            ? candidates.Skip(max).OrderBy(g => g.Id).ToList()
            : [];

        if (candidates.Count > max)
        {
            if (!_ceilingReported)
            {
                if (perPoll > 0)
                {
                    logger.LogInformation(
                        "Gamecast feed: {Count} games in play, {Max} read every poll and the rest in the slow lane, {PerPoll} a poll (Ingestion:Gamecast:MaxFollowedGames, SlowLanePerPoll)",
                        candidates.Count, max, perPoll);
                }
                else
                {
                    logger.LogInformation(
                        "Gamecast feed: {Count} games in play, following the first {Max} and not the rest: the slow lane is off (Ingestion:Gamecast:MaxFollowedGames, SlowLanePerPoll)",
                        candidates.Count, max);
                }
            }

            _ceilingReported = true;
        }
        else
        {
            _ceilingReported = false;
        }

        var turn = SlowTurn(slow.Select(g => g.Id).ToList(), perPoll);

        var current = fast.Concat(slow.Where(g => turn.Contains(g.Id)))
            .ToDictionary(g => g.Id, g => _followed.TryGetValue(g.Id, out var known)
                ? known
                : new Followed(g.Sport, g.ExternalIds[source.Key], g.StartsAt));

        // Followed and out of play now: most often the scoreboard pass has just marked it final,
        // and the feed owes it the final summary and the box score. It is read on until the
        // summary agrees, or for LeavingReads polls at most, whichever lane it was in.
        var leaving = _followed.Where(f => !onNow.Contains(f.Key)).ToList();

        // Followed and still in play, but backed off, or past the ceiling with the slow lane off:
        // let go until it is picked again. A slow game waiting its turn keeps what is held for it.
        var held = fast.Concat(slow).Select(g => g.Id).ToHashSet();

        foreach (var displaced in _followed.Keys.Where(id => onNow.Contains(id) && !held.Contains(id)).ToList())
            _followed.Remove(displaced);

        // An unwatched game not yet due — nobody is looking, or it is at a break — waits for a
        // later poll, held as it is. A watched game is read every poll whatever it said last.
        foreach (var (gameId, game) in current.Where(c => !watched.Contains(c.Key) && !Due(c.Value, now)).ToList())
        {
            current.Remove(gameId);
            _followed[gameId] = game;
        }

        // Watched games first, whether in play or leaving it, so the game someone has open is
        // asked before anything else this poll asks; then the rest in lane order, leaving last.
        // A game read on an ask (ReadAskedAsync) within this beat is not read again: held as it is.
        foreach (var (gameId, game) in current.Where(c => c.Value.ReadOnAsk && ReadWithinBeat(c.Value, now)).ToList())
        {
            current.Remove(gameId);
            _followed[gameId] = game;
        }

        var reads = current.Select(c => (Id: c.Key, Game: c.Value, Leaving: false))
            .Concat(leaving.Select(l => (Id: l.Key, Game: l.Value, Leaving: true)))
            .OrderBy(r => !watched.Contains(r.Id))
            .ToList();

        foreach (var (gameId, game, isLeaving) in reads)
        {
            ct.ThrowIfCancellationRequested();
            await FollowAsync(source, gameId, game, isLeaving, watched.Contains(gameId), now, ct);
            game.ReadOnAsk = false;
        }

        // The room this poll left under its own ceiling, which an unwatched game's ask may use
        // until the next poll (ReadAskedAsync): the ceiling is not raised, only what it did not spend.
        _spare = Math.Max(0, max + perPoll - reads.Count);

        foreach (var stale in _lastReadAt.Keys.Where(id => !onNow.Contains(id) && !_followed.ContainsKey(id)).ToList())
            _lastReadAt.Remove(stale);

        foreach (var stale in _latency.Keys.Where(id => !onNow.Contains(id) && !_followed.ContainsKey(id)).ToList())
            _latency.TryRemove(stale, out _);

        // The lanes as this poll leaves them: a game it finished is gone, one it just backed off says so.
        var fastIds = fast.Select(g => g.Id).ToHashSet();
        var games = new Dictionary<int, GamecastLane>();

        foreach (var g in inPlay.Where(g => !_finished.Contains(g.Id)))
        {
            if (BackedOff(g.Id, now) && !watched.Contains(g.Id))
                games[g.Id] = GamecastLane.BackedOff;
            else if (fastIds.Contains(g.Id))
                games[g.Id] = GamecastLane.Fast;
            else if (held.Contains(g.Id))
                games[g.Id] = GamecastLane.Slow;
        }

        lanes.Report(new GamecastFeedSnapshot(
            now, inPlay.Count, fast.Count, games, new Dictionary<int, DateTimeOffset>(_lastReadAt),
            Riding(watched), WatchedPoll)
        {
            Latency = new Dictionary<int, GamecastLatency>(_latency)
        });
    }

    /// <summary>
    /// The games watched now: this process's windows (<see cref="GamecastLanes.Watched"/>) and the
    /// leases another host's windows hold, as the last poll read them (<see cref="GamecastLeases"/>).
    /// </summary>
    private IReadOnlySet<int> Watched(DateTimeOffset now)
    {
        var here = lanes.Watched(now);

        if (_leased.Count == 0)
            return here;

        var all = here.ToHashSet();
        all.UnionWith(_leased);
        return all;
    }

    /// <summary>
    /// Run-out leases deleted, at most once a <see cref="GamecastLanes.Lease"/>: the rows of a host
    /// that stopped without taking them back. Housekeeping, so a failure costs the poll nothing.
    /// </summary>
    private async Task SweepLeasesAsync(XLinesDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        if (_leasesSweptAt is { } swept && now - swept < GamecastLanes.Lease)
            return;

        _leasesSweptAt = now;

        try
        {
            await GamecastLeases.SweepAsync(db, now, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogDebug(ex, "Gamecast leases not swept; asked again in {Lease}", GamecastLanes.Lease);
        }
    }

    /// <summary>
    /// Whether the feed here leads (<see cref="SchedulerLeadership"/>), told to the lanes so a window
    /// here knows whether this process reads its plays. Always, with no leadership to ask.
    /// </summary>
    private async Task<bool> LeadsAsync(CancellationToken ct)
    {
        var leads = leadership is null || await leadership.LeadsAsync(LeaderRole.GamecastFeed, ct);
        lanes.FeedLeads(leads);
        return leads;
    }
}
