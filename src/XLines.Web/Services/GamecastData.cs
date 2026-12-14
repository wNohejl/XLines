using System.Globalization;
using XLines.Core.Contracts;
using XLines.Data.Changes;
using XLines.Data.CrossReference;
using XLines.Data.Gamecast;
using XLines.Desk.Windowing;
using XLines.Ingestion.Configuration;
using XLines.Ingestion.Services;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace XLines.Web.Services;

/// <summary>
/// What the Gamecast window reads (spec 2026-10-24 §6.1, §6.4): the header, the plays after the
/// last one it holds, the drives, and the box score once the game has one.
///
/// <para>
/// An interface so the window renders in tests without a database, as the Game window's
/// <see cref="IGameWindowData"/> does. The probability line and the scoring summary are not
/// asked for separately: every play the window holds already carries its probabilities and its
/// scoring flag, so both are drawn from the plays, and an append moves them with no query of
/// their own.
/// </para>
/// </summary>
public interface IGamecastData
{
    /// <summary>The game, the state of play and the pre-game close; null when there is no such game. Read once, when the window opens.</summary>
    Task<GamecastHeader?> HeaderAsync(int gameId, CancellationToken ct = default);

    /// <summary>
    /// The state of play alone, with no close (<see cref="GamecastService.StateAsync"/>): what a
    /// <c>games:{id}</c> notice reads, one row rather than the board row's prices (review 2026-12-09
    /// §3.1). Null when there is no such game.
    /// </summary>
    Task<GamecastHeader?> StateAsync(int gameId, CancellationToken ct = default);

    /// <summary>The pre-game close alone (<see cref="GamecastService.CloseAsync"/>): what an <c>odds:{id}</c> notice reads.</summary>
    Task<GamecastClose?> CloseAsync(int gameId, CancellationToken ct = default);

    /// <summary>
    /// The operator's bets on the game, straight or a leg, settled or open — the Game window's own
    /// journal read (<see cref="JournalService.OnGameAsync"/>): the title counts the open ones and the
    /// bets card lists them all. Asked only for an operator's desk: a visitor's never reads the
    /// journal (ADR 0018).
    /// </summary>
    Task<IReadOnlyList<XLines.Core.Entities.JournalEntry>> BetsAsync(int gameId, CancellationToken ct = default);

    /// <summary>
    /// Whether this reader is shown a league's injury report: the league is one whose report is read
    /// (<see cref="XLines.Ingestion.Adapters.EspnStatsAdapter.InjuryLeagues"/> — the NFL; the NBA's is
    /// not) and the report, which is ESPN's and personal-use (ADR 0024), is served to this tier. No
    /// query: the Gamecast asks it on every render to decide whether its Injuries card is drawn.
    /// </summary>
    bool ShowsInjuries(string? sportKey);

    /// <summary>
    /// Both clubs' injury reports as they stand, the Team window's own read
    /// (<see cref="StandingsService.InjuriesAsync(int, CancellationToken)"/>). Empty for a reader not
    /// served them. Asked only while the Gamecast's Injuries card is open.
    /// </summary>
    Task<GameInjuries> InjuriesAsync(int awayTeamId, int homeTeamId, CancellationToken ct = default);

    /// <summary>
    /// Every play and drive the reader may see, the drives with their spans, and the watermark to
    /// read changes after. Shared across circuits per game and tier (<see cref="GamecastSnapshots"/>):
    /// <paramref name="settled"/> — the game is final — lets the snapshot live for hours, since only
    /// a notice can change it; otherwise it lives seconds.
    /// </summary>
    Task<GamecastRows> SnapshotAsync(int gameId, bool settled, CancellationToken ct = default);

    /// <summary>
    /// The plays and drives written since <paramref name="since"/> (the last watermark read), in any
    /// drive, and the next watermark; every row when it is null (<see cref="GamecastService.ChangesSinceAsync"/>).
    /// </summary>
    Task<GamecastRows> ChangesSinceAsync(int gameId, DateTimeOffset? since, CancellationToken ct = default);

    /// <summary>The box score, the Game window's own read; null until the game has one.</summary>
    Task<GameBoxScore?> BoxScoreAsync(int gameId, CancellationToken ct = default);

    /// <summary>Why a finished game holds no plays, when the backport knows; null when it has not missed it.</summary>
    Task<GamecastMiss?> BackportMissAsync(int gameId, CancellationToken ct = default);

    /// <summary>
    /// A window is open on this game: the feed reads it first, wherever the feed runs. The interest
    /// is held in this process (<see cref="GamecastLanes.Watch"/>) and, where the feed is another
    /// process's — a web host with <c>Ingestion:HostScheduler</c> off and the feed in the Worker —
    /// carried to it through the database as a lease (<c>GamecastLeases</c>, the
    /// <c>GamecastInterests</c> table), which the feed reads on its next poll. Called once per window;
    /// renewed with <see cref="Renew"/> and given back with <see cref="Unwatch"/>, exactly once each.
    /// While the circuit's connection is down the lease is given back and taken again on reconnect
    /// (<see cref="GamecastCircuitHandler"/>).
    /// </summary>
    void Watch(int gameId);

    /// <summary>The window is still open on the game: its interest's lease runs on, counted once.</summary>
    void Renew(int gameId);

    /// <summary>The window closed, or the game ended: its interest is given back.</summary>
    void Unwatch(int gameId);

    /// <summary>How the feed in this process is reading the game, or that it runs in another process.</summary>
    GamecastFeedReading Feed(int gameId);
}

/// <summary>
/// A circuit's connection went down or came back: the reader holding the circuit's Gamecast
/// interest gives its leases back while nobody can be watching, and takes them again on reconnect
/// (<see cref="GamecastCircuitHandler"/>).
/// </summary>
public interface IGamecastConnection
{
    /// <summary>The connection is down: every lease this reader holds is given back, and renewals wait.</summary>
    void Suspend();

    /// <summary>The connection is back: every game still held is watched again.</summary>
    void Resume();
}

/// <summary>
/// How the gamecast feed stood on its last poll, for one game, as the window words it.
///
/// <para>
/// <see cref="Here"/> is false on a host whose feed has not polled — the feed runs on the machine
/// that runs the schedule, which in the hosted layout is the Worker, reading this window's interest
/// from the database — and then nothing else but the configuration is known. Otherwise
/// <see cref="Lane"/> is the game's lane (null when the feed is not reading it),
/// <see cref="InPlay"/> the games in play, <see cref="FastLaneSize"/> those read every poll and
/// <see cref="SlowGames"/> those read in turn. <see cref="Poll"/> and <see cref="SlowLanePerPoll"/>
/// are the configured pace (<see cref="GamecastOptions"/>). <see cref="Promoted"/> says the game
/// is watched and the watched games fit the fast lane, so its next poll reads it every time.
/// </para>
///
/// <para>
/// <see cref="WatchedPoll"/> is the watched fast lane's gap as the feed last reported it, null
/// while the lane is off (<see cref="GamecastFeedSnapshot.WatchedPoll"/>). <see cref="WatchedFast"/>
/// says the game rides that lane, or — watched and promoted — will on the feed's next poll: the
/// lane is on and, as of the last poll, has a seat free (<see cref="GamecastOptions.MaxWatchedFast"/>).
/// It is the last poll's word, so a game at a break or whose reads fail drops back to
/// <see cref="Poll"/> on its own.
/// </para>
///
/// <para>
/// <see cref="Latency"/> is how late the game's plays have been landing, measured by the feed from
/// ESPN's own stamp of each play to its write, and which read brought the last
/// (<see cref="GamecastFeedSnapshot.Latency"/>); null until a play has landed since the feed started.
/// </para>
/// </summary>
public sealed record GamecastFeedReading(
    bool Here,
    GamecastLane? Lane,
    int InPlay,
    int FastLaneSize,
    int SlowGames,
    TimeSpan Poll,
    int SlowLanePerPoll,
    bool Promoted,
    TimeSpan? WatchedPoll = null,
    bool WatchedFast = false,
    GamecastLatency? Latency = null)
{
    /// <summary>How often a watched game is read: every <see cref="WatchedPoll"/> while it rides the fast lane, else every <see cref="Poll"/>.</summary>
    public TimeSpan WatchedEvery => WatchedFast && WatchedPoll is { } fast ? fast : Poll;

    /// <summary>
    /// The feed does not run in this process — it runs in the Worker, or on the host that runs the
    /// schedule, and honours this window's lease there: only the configured pace is known here.
    /// </summary>
    public static GamecastFeedReading NotHere(TimeSpan poll, int slowLanePerPoll)
        => new(false, null, 0, 0, 0, poll, slowLanePerPoll, false);

    /// <summary>
    /// How often a game in turn is read: ceil(slow games / per poll) polls. Null when the turn is
    /// off (<see cref="SlowLanePerPoll"/> zero).
    /// </summary>
    public TimeSpan? SlowEvery => SlowLanePerPoll <= 0
        ? null
        : Poll * Math.Ceiling(Math.Max(1, SlowGames) / (double)SlowLanePerPoll);
}

/// <summary>
/// The seam over <see cref="GamecastService"/> and <see cref="GameLogService"/>, and over the
/// feed's lanes (<see cref="GamecastLanes"/>, a singleton of the ingestion library, resolvable
/// where the feed does not run). The gamecast service takes a context per call from the factory;
/// the box score's reader is scoped, so it gets a scope per call, as <see cref="GameWindowData"/> does.
/// </summary>
public sealed class GamecastData(
    GamecastService gamecast,
    GamecastSnapshots snapshots,
    IServiceScopeFactory scopes,
    GamecastLanes lanes,
    IOptions<IngestionOptions> options,
    TimeProvider clock,
    IDataTier? tier = null) : IGamecastData, IGamecastConnection
{
    /// <summary>
    /// Whether this reader is served the plays the feed writes (ADR 0024): they are ESPN's,
    /// personal-use, so a visitor to a shared desk sees none of them, and a window that shows none
    /// must not take a watched slot — read first, every poll, perhaps every five seconds — from the
    /// operator's. The decision is taken at Watch and kept (<see cref="_held"/>): Renew and Unwatch
    /// follow it, so the feed's count stays paired even if the reader's tier changes in between.
    /// </summary>
    private bool Served => (tier ?? FullDataTier.Instance).CanSeePersonalUseSources;

    /// <summary>The watches this reader holds with the feed, per game; one service serves every window of a circuit.</summary>
    private readonly Dictionary<int, int> _held = [];
    private readonly Lock _gate = new();

    /// <summary>
    /// The circuit's connection is down (<see cref="Suspend"/>): the leases are given back to the
    /// lanes and <see cref="_held"/> keeps the count, so <see cref="Resume"/> takes exactly as many
    /// again and an Unwatch meanwhile gives back nothing twice. The lanes are called under the gate
    /// so a Watch racing a Suspend cannot leave the two counts apart; the lanes take their own lock
    /// and call nothing back here.
    /// </summary>
    private bool _suspended;

    public void Watch(int gameId)
    {
        if (!Served)
            return;

        lock (_gate)
        {
            _held[gameId] = _held.GetValueOrDefault(gameId) + 1;
            if (!_suspended)
                lanes.Watch(gameId, clock.GetUtcNow());
        }
    }

    public void Renew(int gameId)
    {
        lock (_gate)
        {
            if (_suspended || !_held.ContainsKey(gameId))
                return;

            lanes.Renew(gameId, clock.GetUtcNow());
        }
    }

    public void Unwatch(int gameId)
    {
        lock (_gate)
        {
            if (!_held.TryGetValue(gameId, out var count))
                return;

            if (count <= 1)
                _held.Remove(gameId);
            else
                _held[gameId] = count - 1;

            if (!_suspended)
                lanes.Unwatch(gameId);
        }
    }

    public void Suspend()
    {
        lock (_gate)
        {
            if (_suspended)
                return;

            _suspended = true;
            foreach (var (game, count) in _held)
            {
                for (var i = 0; i < count; i++)
                    lanes.Unwatch(game);
            }
        }
    }

    public void Resume()
    {
        lock (_gate)
        {
            if (!_suspended)
                return;

            _suspended = false;
            var now = clock.GetUtcNow();
            foreach (var (game, count) in _held)
            {
                for (var i = 0; i < count; i++)
                    lanes.Watch(game, now);
            }
        }
    }

    public GamecastFeedReading Feed(int gameId)
    {
        var pace = options.Value.Gamecast;

        // Read once: the feed replaces the snapshot after every poll.
        if (lanes.Snapshot is not { } snapshot)
            return GamecastFeedReading.NotHere(pace.Poll, pace.SlowLanePerPoll);

        var watched = lanes.Watched(clock.GetUtcNow());
        var promoted = watched.Contains(gameId) && watched.Count <= pace.MaxFollowedGames;

        // Rides the watched fast lane now, or will once promoted: the lane is on and a seat is free.
        var riding = snapshot.RidesWatchedFast(gameId)
                     || (promoted && snapshot.WatchedPoll is not null
                                  && (snapshot.WatchedFast?.Count ?? 0) < pace.MaxWatchedFast);

        // A watched game is read every poll and, from the moment it is watched, on the feed's next
        // beat (GamecastLanes.AskRead): it is not read in turn, though the last poll dealt it there
        // before the window opened. Said as the fast lane it is in now, not the lane it left.
        GamecastLane? lane = snapshot.Games.TryGetValue(gameId, out var dealt) ? dealt : null;
        if (lane == GamecastLane.Slow && watched.Contains(gameId))
            lane = GamecastLane.Fast;

        return new GamecastFeedReading(
            Here: true,
            Lane: lane,
            InPlay: snapshot.InPlay,
            FastLaneSize: snapshot.FastLaneSize,
            SlowGames: snapshot.Games.Values.Count(l => l == GamecastLane.Slow),
            Poll: pace.Poll,
            SlowLanePerPoll: pace.SlowLanePerPoll,
            Promoted: promoted,
            WatchedPoll: snapshot.WatchedPoll,
            WatchedFast: riding,
            Latency: snapshot.LatencyOf(gameId));
    }

    public Task<GamecastHeader?> HeaderAsync(int gameId, CancellationToken ct = default)
        => gamecast.HeaderAsync(gameId, ct);

    public Task<GamecastHeader?> StateAsync(int gameId, CancellationToken ct = default)
        => gamecast.StateAsync(gameId, ct);

    public Task<GamecastClose?> CloseAsync(int gameId, CancellationToken ct = default)
        => gamecast.CloseAsync(gameId, ct);

    public async Task<IReadOnlyList<XLines.Core.Entities.JournalEntry>> BetsAsync(int gameId, CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<JournalService>().OnGameAsync(gameId, ct);
    }

    public bool ShowsInjuries(string? sportKey)
        => Served && sportKey is not null && XLines.Ingestion.Adapters.EspnStatsAdapter.InjuryLeagues.Contains(sportKey);

    public async Task<GameInjuries> InjuriesAsync(int awayTeamId, int homeTeamId, CancellationToken ct = default)
    {
        if (!Served)
            return GameInjuries.None;

        await using var scope = scopes.CreateAsyncScope();
        var standings = scope.ServiceProvider.GetRequiredService<StandingsService>();

        // One context, one read after the other: a DbContext takes one query at a time.
        var away = await standings.InjuriesAsync(awayTeamId, ct);
        var home = await standings.InjuriesAsync(homeTeamId, ct);
        return new GameInjuries(away, home);
    }

    /// <summary>
    /// The shared snapshot, filed under this reader's visible sources: the key is computed here, for
    /// this circuit's tier, and the load reads with exactly that answer, so a snapshot is only ever
    /// handed to a reader who would have read the same rows. The load runs without this caller's
    /// token: another window may be waiting on it.
    /// </summary>
    public async Task<GamecastRows> SnapshotAsync(int gameId, bool settled, CancellationToken ct = default)
    {
        var visible = await gamecast.VisibleSourcesAsync(ct);

        return await snapshots.GetAsync(gameId, GamecastService.TierKey(visible), settled,
            () => gamecast.SnapshotAsync(gameId, visible, CancellationToken.None)).WaitAsync(ct);
    }

    public Task<GamecastRows> ChangesSinceAsync(int gameId, DateTimeOffset? since, CancellationToken ct = default)
        => gamecast.ChangesSinceAsync(gameId, since, ct);

    public Task<GamecastMiss?> BackportMissAsync(int gameId, CancellationToken ct = default)
        => gamecast.BackportMissAsync(gameId, ct);

    public async Task<GameBoxScore?> BoxScoreAsync(int gameId, CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GameLogService>().BoxScoreAsync(gameId, ct);
    }
}

/// <summary>Both clubs' injury reports for one game, away first, as the Gamecast's Injuries card lists them.</summary>
public sealed record GameInjuries(IReadOnlyList<InjuredPlayer> Away, IReadOnlyList<InjuredPlayer> Home)
{
    public static readonly GameInjuries None = new([], []);
}

/// <summary>
/// One game's plays and drives, read once and handed to every window open on it, whichever
/// circuit (spec 2026-10-24 §6.4): thirteen operators on one Sunday final should cost one read,
/// not thirteen, and a window reopened on a final should cost none.
///
/// <para>
/// <b>Keyed</b> by the game and the reader's tier (<see cref="GamecastService.TierKey"/>, the
/// sources the reader may see, ADR 0024): a visitor is never handed the operator's rows, nor the
/// operator a visitor's empty answer. The header is not held here: it carries the reader's close
/// and its personal-use columns are blanked per reader, and it is one cheap row besides.
/// </para>
///
/// <para>
/// <b>Evicted</b> by the change stream every window hears (<see cref="DeskSignals"/>, fed by the
/// database's notices): <c>plays:{id}</c> or <c>games:{id}</c> drops that game's entries, every
/// tier; a bare <c>plays</c> or <c>games</c> — the listener's fallback poll, its "publish all" on
/// reconnecting, a save too large to address — drops every entry, since it cannot say which game
/// moved. Plays and drives are written only by tracked saves (see <c>GamePlay</c>), so no write
/// reaches the tables without a notice. A final's entry lives <see cref="SettledFor"/>, sliding,
/// since only a notice changes it; any other game's at most <see cref="LiveFor"/>, a bound on what a
/// lost notice could cost — a live window advances past its snapshot by its own watermark reads.
/// </para>
///
/// <para>
/// <b>One load</b> per entry: the first caller's load is the entry, and a caller arriving while it
/// is in flight awaits the same task. A load that fails is dropped, so the next caller tries again.
/// An entry evicted while its load is in flight is not put back; whoever awaited it got rows no
/// newer than the notice, and the notice itself makes each open window read past them.
/// </para>
///
/// <para>
/// Its own <see cref="MemoryCache"/> rather than the host's, bounded to <see cref="Capacity"/>
/// entries: a size limit on a shared cache would refuse every other user's unsized entry.
/// </para>
/// </summary>
public sealed class GamecastSnapshots : IDisposable
{
    /// <summary>The most snapshots held at once; past it the cache compacts its oldest.</summary>
    public const int Capacity = 64;

    /// <summary>How long a final's snapshot is kept without being asked for.</summary>
    public static readonly TimeSpan SettledFor = TimeSpan.FromHours(2);

    /// <summary>The longest any other game's snapshot is kept, notice or none.</summary>
    public static readonly TimeSpan LiveFor = TimeSpan.FromSeconds(30);

    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = Capacity });
    private readonly DeskSignals _signals;

    /// <summary>Guards the find-or-add, so two opens of one game share one load, and <see cref="_tiers"/>.</summary>
    private readonly Lock _gate = new();

    /// <summary>The tiers each game has been filed under, so a game's notice can drop every one of them.</summary>
    private readonly Dictionary<int, HashSet<string>> _tiers = [];

    public GamecastSnapshots(DeskSignals signals)
    {
        _signals = signals;
        _signals.Changed += OnChanged;
    }

    /// <summary>
    /// The snapshot for the game and tier: held, in flight, or loaded now by <paramref name="load"/>.
    /// </summary>
    public Task<GamecastRows> GetAsync(int gameId, string tier, bool settled, Func<Task<GamecastRows>> load)
    {
        var key = new Key(gameId, tier);
        Task<GamecastRows> task;

        lock (_gate)
        {
            if (_cache.TryGetValue(key, out Task<GamecastRows>? held) && held is not null && !held.IsFaulted && !held.IsCanceled)
                return held;

            // Started under the lock and stored before it is released: a second caller finds the
            // task, never an empty slot. On the pool, off any one circuit's dispatcher, since
            // every window waiting on it may outlive the one that asked first.
            task = Task.Run(load);

            var options = new MemoryCacheEntryOptions { Size = 1 };
            if (settled)
                options.SlidingExpiration = SettledFor;
            else
                options.AbsoluteExpirationRelativeToNow = LiveFor;

            _cache.Set(key, task, options);

            if (!_tiers.TryGetValue(gameId, out var tiers))
                _tiers[gameId] = tiers = [];
            tiers.Add(tier);
        }

        return Forget(key, task);
    }

    /// <summary>A load that failed is not kept: the next caller asks again.</summary>
    private async Task<GamecastRows> Forget(Key key, Task<GamecastRows> task)
    {
        try
        {
            return await task;
        }
        catch
        {
            lock (_gate)
            {
                if (_cache.TryGetValue(key, out Task<GamecastRows>? held) && ReferenceEquals(held, task))
                    _cache.Remove(key);
            }

            throw;
        }
    }

    /// <summary>Drops every tier's snapshot of one game.</summary>
    public void Evict(int gameId)
    {
        lock (_gate)
        {
            if (!_tiers.Remove(gameId, out var tiers))
                return;

            foreach (var tier in tiers)
                _cache.Remove(new Key(gameId, tier));
        }
    }

    /// <summary>Drops every snapshot.</summary>
    public void EvictAll()
    {
        lock (_gate)
        {
            _tiers.Clear();
            _cache.Clear();
        }
    }

    /// <summary>How many snapshots are held: for tests.</summary>
    public int Count => _cache.Count;

    private void OnChanged(IReadOnlySet<string> tokens)
    {
        List<int>? games = null;

        foreach (var token in tokens)
        {
            if (token is DataTopics.Plays or DataTopics.Games)
            {
                EvictAll();
                return;
            }

            if ((GameOf(token, DataTopics.Plays) ?? GameOf(token, DataTopics.Games)) is { } id)
                (games ??= []).Add(id);
        }

        if (games is null)
            return;

        foreach (var id in games)
            Evict(id);
    }

    /// <summary>The game a <c>topic:{id}</c> token addresses, or null for any other token.</summary>
    private static int? GameOf(string token, string topic)
        => token.Length > topic.Length + 1
           && token.StartsWith(topic, StringComparison.Ordinal)
           && token[topic.Length] == DeskSignals.AddressSeparator
           && int.TryParse(token.AsSpan(topic.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? id
            : null;

    public void Dispose()
    {
        _signals.Changed -= OnChanged;
        _cache.Dispose();
    }

    private readonly record struct Key(int GameId, string Tier);
}
