using System.Threading.Channels;

namespace XLines.Ingestion.Services;

/// <summary>Which of the gamecast feed's lanes a game in play is read in.</summary>
public enum GamecastLane
{
    /// <summary>Read every poll: one of the first <see cref="Configuration.GamecastOptions.MaxFollowedGames"/>.</summary>
    Fast,

    /// <summary>Past the ceiling, read in rotation, <see cref="Configuration.GamecastOptions.SlowLanePerPoll"/> games a poll.</summary>
    Slow,

    /// <summary>Its reads kept failing or kept saying "scheduled", and it waits out its back-off.</summary>
    BackedOff
}

/// <summary>
/// What the gamecast feed did on its last poll.
///
/// <para>
/// <see cref="InPlay"/> is every game in play the feed could address; <see cref="FastLaneSize"/>
/// the games it read in the fast lane. <see cref="Games"/> holds each game in play the feed is
/// reading or holding back, with its lane: a game it has finished with is not listed, and neither
/// is a game past the ceiling while the slow lane is off, because the feed is not reading it.
/// <see cref="LastReadAt"/> is when the feed last completed a read of a game, so a window can say
/// how fresh its plays are between a slow game's turns.
/// </para>
///
/// <para>
/// <see cref="WatchedFast"/> is the watched games riding the watched fast lane, read every
/// <see cref="WatchedPoll"/> rather than every poll (<c>GamecastOptions.WatchedPoll</c>); empty
/// when none is, and null <see cref="WatchedPoll"/> when the lane is off. The fast lane's beats
/// between polls report again, with only <see cref="LastReadAt"/> and these moved.
/// </para>
/// </summary>
public sealed record GamecastFeedSnapshot(
    DateTimeOffset At,
    int InPlay,
    int FastLaneSize,
    IReadOnlyDictionary<int, GamecastLane> Games,
    IReadOnlyDictionary<int, DateTimeOffset> LastReadAt,
    IReadOnlySet<int>? WatchedFast = null,
    TimeSpan? WatchedPoll = null)
{
    /// <summary>Whether the game is read every <see cref="WatchedPoll"/> as of this snapshot.</summary>
    public bool RidesWatchedFast(int gameId) => WatchedFast?.Contains(gameId) == true;

    /// <summary>
    /// How late the last plays to land for each game were, by game id (<see cref="GamecastLatency"/>):
    /// a game whose reads have brought no play since the feed started is not listed.
    /// </summary>
    public IReadOnlyDictionary<int, GamecastLatency>? Latency { get; init; }

    /// <summary>The game's last <see cref="Latency"/>, or null when none is known.</summary>
    public GamecastLatency? LatencyOf(int gameId)
        => Latency is { } latency && latency.TryGetValue(gameId, out var known) ? known : null;
}

/// <summary>Where a play the feed wrote came from: the summary, or the core API's lead ahead of it.</summary>
public enum GamecastPlaySource
{
    Summary,
    Core
}

/// <summary>
/// How late the plays were when they landed in the store, for one game: the newest play's delay
/// from the provider's own stamp of it (<c>wallclock</c>) to its write, and which read brought it.
/// <see cref="Typical"/> is a running middle of the last few delays, so one play ESPN held back
/// for a minute does not make the window call every play a minute late. <see cref="At"/> is when
/// the play was written, on the feed's clock.
/// </summary>
public sealed record GamecastLatency(TimeSpan Last, TimeSpan Typical, GamecastPlaySource Source, DateTimeOffset At);

/// <summary>
/// Where the windows and the gamecast feed meet, in memory and in this process.
///
/// <para>
/// A window watching a game says so with <see cref="Watch"/>, and the feed reads watched games
/// first in every poll and every poll without fail — past the ceiling, at a break, while failing —
/// and asks for them ahead of any other ESPN request (<c>EspnPacer</c>). While one is being played
/// and its reads succeed it is read faster still, every <c>GamecastOptions.WatchedPoll</c>, for as
/// many as <c>MaxWatchedFast</c> games at once (<see cref="GamecastFeedSnapshot.WatchedFast"/>). Interest is a lease of <see cref="Lease"/>, renewed with <see cref="Renew"/>: a
/// window whose circuit dies without saying goodbye would otherwise hold a fast-lane slot for the
/// day. Each <see cref="Watch"/> counts once and each <see cref="Unwatch"/> takes one back, so one
/// window closing does not cut off another still open on the same game; <see cref="Renew"/>
/// moves the lease and leaves the count alone, so a window that watches once, renews and lets go
/// once leaves nothing behind. The lease running out drops the game whatever the count, and is
/// the backstop for a window that never said goodbye.
/// </para>
///
/// <para>
/// A game newly watched, or one the scoreboard pass saw move, is asked for a read at once
/// (<see cref="AskRead"/>): the feed wakes for it rather than waiting for its next poll, so a
/// window's watch is honoured on the next beat and a play the scoreboard already shows reaches the
/// plays a poll sooner.
/// </para>
///
/// <para>
/// The feed writes <see cref="Snapshot"/> after every poll. It is null until the feed in this
/// process has polled once, and stays null on a host that does not run the feed — which is what a
/// caller reads it for: null says nobody here is reading plays, not that no game is on.
/// </para>
///
/// <para>
/// Interest reaches a feed in another process too (spec 2026-12-09 §2.1): every change is raised
/// as <see cref="InterestChanged"/>, which <see cref="GamecastLeases"/> carries to the
/// <c>GamecastInterests</c> table while the feed is not here (<see cref="FeedHere"/>). Where it is,
/// the feed reads this class and nothing waits on the database.
/// </para>
/// </summary>
public sealed class GamecastLanes
{
    /// <summary>How long one <see cref="Watch"/> holds a game's interest without being renewed.</summary>
    public static readonly TimeSpan Lease = TimeSpan.FromSeconds(90);

    /// <summary>
    /// A game's interest moved — watched, renewed or let go — named by its id. Raised after the
    /// change, outside the lock, on the caller's thread: a handler must return at once.
    /// </summary>
    public event Action<int>? InterestChanged;

    /// <summary>
    /// Whether the gamecast feed runs in this process and leads (<see cref="SchedulerLeadership"/>):
    /// then it reads the interest here, and none of it need reach the database. Set by the feed.
    /// </summary>
    public bool FeedHere => _feedHere;

    private volatile bool _feedHere;

    private sealed class Interest
    {
        public int Count { get; set; }
        public DateTimeOffset Until { get; set; }
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<int, Interest> _interest = [];
    private volatile GamecastFeedSnapshot? _snapshot;

    /// <summary>The games a read has been asked for (<see cref="AskRead"/>) and when, not yet taken by the feed.</summary>
    private readonly Dictionary<int, DateTimeOffset> _asked = [];

    /// <summary>
    /// The feed's wake: one slot, so however many asks land between two looks the feed wakes once
    /// and takes them all (<see cref="TakeAsked"/>). A signal, never a loop that looks.
    /// </summary>
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    /// <summary>
    /// A window is watching this game, for <see cref="Lease"/> from now. A game nobody here watched
    /// a moment ago is asked for a read at once (<see cref="AskRead"/>): without it a watch taken
    /// between two polls waited for the next one to be dealt into the fast lane, and a slow-lane
    /// game not read since a restart had no last read for the watched fast lane to go on.
    /// </summary>
    public void Watch(int gameId, DateTimeOffset now)
    {
        bool first;

        lock (_gate)
        {
            if (!_interest.TryGetValue(gameId, out var interest))
                _interest[gameId] = interest = new Interest();

            first = interest.Count == 0;
            interest.Count++;
            interest.Until = now + Lease;
        }

        if (first)
            AskRead(gameId, now);

        InterestChanged?.Invoke(gameId);
    }

    /// <summary>
    /// Asks the feed in this process for one read of the game as soon as it can: a window that has
    /// just started watching it, or a scoreboard pass that saw a play the summary may not hold yet.
    /// The feed decides whether the game is one it reads, keeps a watched game's ask and an
    /// unwatched one's only where its poll has room, and never reads a game twice on one beat. Asks
    /// for one game fold into one. Nothing is asked where the feed does not run here
    /// (<see cref="FeedHere"/>): a feed in another process has its own scoreboard pass and polls the
    /// leases it is given.
    /// </summary>
    public void AskRead(int gameId, DateTimeOffset now, bool played = false)
    {
        if (!_feedHere)
            return;

        lock (_gate)
        {
            _asked.TryAdd(gameId, now);

            // The scoreboard's word that the game is being played, kept apart from the ask: it is
            // what brings a watched game back from halftime before its summary stops saying so.
            if (played)
                _played[gameId] = now;
        }

        _wake.Writer.TryWrite(true);
    }

    /// <summary>The games the scoreboard has seen a play in since the feed last looked (<see cref="AskRead"/>'s <c>played</c>), each with when; none left behind.</summary>
    public IReadOnlyDictionary<int, DateTimeOffset> TakePlayed()
    {
        lock (_gate)
        {
            if (_played.Count == 0)
                return new Dictionary<int, DateTimeOffset>();

            var taken = new Dictionary<int, DateTimeOffset>(_played);
            _played.Clear();
            return taken;
        }
    }

    /// <summary>The scoreboard's plays, by game, not yet taken by the feed.</summary>
    private readonly Dictionary<int, DateTimeOffset> _played = [];

    /// <summary>The asks waiting, each with when it was first made, and none left behind.</summary>
    public IReadOnlyDictionary<int, DateTimeOffset> TakeAsked()
    {
        lock (_gate)
        {
            if (_asked.Count == 0)
                return new Dictionary<int, DateTimeOffset>();

            var taken = new Dictionary<int, DateTimeOffset>(_asked);
            _asked.Clear();
            return taken;
        }
    }

    /// <summary>
    /// Completes when a read has been asked for since the feed last woke; false once nothing more
    /// can be. The feed awaits it beside its timer, one wait at a time.
    /// </summary>
    public async Task<bool> AskedAsync(CancellationToken ct)
    {
        if (!await _wake.Reader.WaitToReadAsync(ct))
            return false;

        _wake.Reader.TryRead(out _);
        return true;
    }

    /// <summary>
    /// A window still watching this game: its lease runs for <see cref="Lease"/> from now. The
    /// count is not touched — calling <see cref="Watch"/> again to renew would count the window
    /// twice. A game not watched, or whose lease has already run out, is left unwatched: a renewal
    /// starts nothing.
    /// </summary>
    public void Renew(int gameId, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_interest.TryGetValue(gameId, out var interest) && interest.Until > now)
                interest.Until = now + Lease;
        }

        InterestChanged?.Invoke(gameId);
    }

    /// <summary>A window stopped watching this game. The game stays watched while another window holds it.</summary>
    public void Unwatch(int gameId)
    {
        lock (_gate)
        {
            if (_interest.TryGetValue(gameId, out var interest) && --interest.Count <= 0)
                _interest.Remove(gameId);
        }

        InterestChanged?.Invoke(gameId);
    }

    /// <summary>When this process's interest in the game runs out, or null when it holds none now.</summary>
    public DateTimeOffset? UntilOf(int gameId, DateTimeOffset now)
    {
        lock (_gate)
            return _interest.TryGetValue(gameId, out var interest) && interest.Until > now ? interest.Until : null;
    }

    /// <summary>
    /// The feed here took the lead, or gave it up. Given up, its last <see cref="Snapshot"/> is
    /// withdrawn: another host reads the plays now, and a window here must not be told otherwise.
    /// </summary>
    public void FeedLeads(bool leads)
    {
        _feedHere = leads;

        if (!leads)
        {
            _snapshot = null;

            // Nobody here will take them now.
            lock (_gate)
            {
                _asked.Clear();
                _played.Clear();
            }
        }
    }

    /// <summary>The games watched now; leases that have run out are dropped on the way.</summary>
    public IReadOnlySet<int> Watched(DateTimeOffset now)
    {
        lock (_gate)
        {
            foreach (var expired in _interest.Where(i => i.Value.Until <= now).Select(i => i.Key).ToList())
                _interest.Remove(expired);

            return _interest.Keys.ToHashSet();
        }
    }

    /// <summary>The feed's last poll, or null when the feed in this process has not polled.</summary>
    public GamecastFeedSnapshot? Snapshot => _snapshot;

    /// <summary>Written by the feed after every poll.</summary>
    public void Report(GamecastFeedSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _snapshot = snapshot;
    }

    /// <summary>The lane the game had on the feed's last poll, or null when the feed is not reading it.</summary>
    public GamecastLane? LaneOf(int gameId)
        => _snapshot is { } snapshot && snapshot.Games.TryGetValue(gameId, out var lane) ? lane : null;
}
