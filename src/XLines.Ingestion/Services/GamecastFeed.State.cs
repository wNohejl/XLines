using System.Security.Cryptography;
using System.Text.Json;
using XLines.Core.Contracts;
using XLines.Ingestion.Adapters;
using XLines.Ingestion.Configuration;

namespace XLines.Ingestion.Services;

// What the feed holds between polls, its cadences, and the pure helpers that read them.
public partial class GamecastFeed
{
    /// <summary>The run row the final box score is recorded under, beside the results sweep's.</summary>
    public const string JobKey = "espn:gamecast";

    /// <summary>
    /// Reads a game gets after it leaves play here while its summary has not yet said final:
    /// eight polls, about two minutes, comfortably past ESPN's summary cache.
    /// </summary>
    public const int LeavingReads = 8;

    /// <summary>Failed or "scheduled" reads in a row before a game is backed off.</summary>
    public const int FailuresBeforeBackOff = 4;

    /// <summary>The longest a game in trouble waits between asks.</summary>
    private static readonly TimeSpan MaxBackOff = TimeSpan.FromMinutes(15);

    /// <summary>A game being followed, and the probabilities last fetched for it.</summary>
    private sealed class Followed(string sport, string eventId, DateTimeOffset startsAt)
    {
        public string Sport { get; } = sport;
        public string EventId { get; } = eventId;
        public DateTimeOffset StartsAt { get; } = startsAt;

        /// <summary>When probabilities were last asked for, whether or not the ask came back.</summary>
        public DateTimeOffset? ProbabilitiesAt { get; set; }

        public IReadOnlyDictionary<string, CanonicalPlayProbability> Probabilities { get; set; }
            = new Dictionary<string, CanonicalPlayProbability>();

        /// <summary>
        /// Whether an ask for probabilities has come back since the game was taken up. Until one
        /// has, the asks come every <see cref="ProbabilityRetry"/> rather than every
        /// <see cref="GamecastOptions.ProbabilityPoll"/>, and the writes lay the stored numbers on
        /// (<see cref="ProbabilitiesSeeded"/>), never none.
        /// </summary>
        public bool ProbabilitiesHeld { get; set; }

        /// <summary>
        /// Whether <see cref="Probabilities"/> has been filled from the play store, which the first
        /// write before any ask has come back does: a gamecast written with nothing laid on would
        /// clear every stored play's spread-cover and total-over numbers.
        /// </summary>
        public bool ProbabilitiesSeeded { get; set; }

        /// <summary>When the live box score was last written from the summary, if it has been.</summary>
        public DateTimeOffset? BoxAt { get; set; }

        /// <summary>Reads since the game left play here, its summary not yet final.</summary>
        public int ReadsSinceLeaving { get; set; }

        /// <summary>
        /// When an unwatched game is next due a read, from what its last read said; null reads at
        /// once. A watched game is read every poll and never looks at it.
        /// </summary>
        public DateTimeOffset? NextReadAt { get; set; }

        /// <summary>
        /// The last gamecast written for the game, hashed; null until a write lands, and again
        /// after one fails. A read that hashes the same has nothing for the writer to find.
        /// </summary>
        public string? Fingerprint { get; set; }

        /// <summary>
        /// What the last read said, for the watched fast lane: a game rides it only while its last
        /// read succeeded, called the game live and named no break. False until a read lands, and
        /// again after one fails, so a failing game is asked at the poll's pace and no faster.
        /// </summary>
        public bool InPlay { get; set; }

        /// <summary>
        /// When the last read of the game began, on the pass's clock: a beat of the watched fast
        /// lane skips a game read less than a <see cref="GamecastOptions.WatchedPoll"/> ago, so a poll that overran
        /// into the next beat does not read the game twice a moment apart.
        /// </summary>
        public DateTimeOffset? ReadBeganAt { get; set; }

        /// <summary>
        /// Whether the last read was one asked for between polls (<see cref="ReadAskedAsync"/>): a
        /// poll falling within a beat of it holds the game rather than reading it twice on one beat.
        /// </summary>
        public bool ReadOnAsk { get; set; }

        /// <summary>
        /// When a read first found the summary saying halftime, this break; null while it does not.
        /// The one break that takes a watched game off the fast lane, until the scoreboard sees a
        /// play after it (<see cref="PlayedAt"/>) or the summary stops saying so.
        /// </summary>
        public DateTimeOffset? HalftimeSince { get; set; }

        /// <summary>When the scoreboard last saw a play in the game (<see cref="GamecastLanes.AskRead"/>'s <c>played</c>).</summary>
        public DateTimeOffset? PlayedAt { get; set; }

        /// <summary>The last play the core API's situation named that the lead has dealt with: fetched, or found held.</summary>
        public string? CoreLastId { get; set; }

        /// <summary>Core reads in a row that failed; past one, the lead waits <see cref="CoreRetryAt"/> out.</summary>
        public int CoreFailures { get; set; }

        /// <summary>When the core lead may ask again after a failure; null asks on every watched read.</summary>
        public DateTimeOffset? CoreRetryAt { get; set; }

        /// <summary>
        /// The play ids the last summary listed: a play the core API names that is among them is
        /// held already, and is not fetched. Locked on itself — the lead reads it beside the summary.
        /// </summary>
        public HashSet<string> Listed { get; } = [];

        /// <summary>
        /// One write for the game at a time: the core lead's play and the summary's upsert run side by
        /// side, and two saves of one play at once would race on its row.
        /// </summary>
        public SemaphoreSlim WriteGate { get; } = new(1, 1);

        /// <summary>The last few plays' delays, written to wallclock, oldest first: what <see cref="GamecastLatency.Typical"/> is the middle of.</summary>
        public Queue<TimeSpan> Delays { get; } = new();
    }

    /// <summary>Each game's last plays' delay, as the window's freshness tag says it (<see cref="GamecastFeedSnapshot.Latency"/>).</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, GamecastLatency> _latency = new();

    /// <summary>How many delays <see cref="GamecastLatency.Typical"/> is the middle of.</summary>
    private const int DelaysKept = 5;

    /// <summary>A game in play as the last poll found it: enough to read it on an ask before it is followed.</summary>
    private sealed record InPlayGame(string Sport, string EventId, DateTimeOffset StartsAt);

    /// <summary>Every game in play the last poll could address, by id: the games an ask may read.</summary>
    private Dictionary<int, InPlayGame> _inPlay = [];

    /// <summary>Whether a poll has run: until one has, nothing is known to read and the asks wait.</summary>
    private bool _polled;

    /// <summary>The reads asked for and not yet made or let go, each with when it was first asked.</summary>
    private readonly Dictionary<int, DateTimeOffset> _asked = [];

    /// <summary>The reads the last poll left unspent under its ceiling, which unwatched asks may use until the next.</summary>
    private int _spare;

    /// <summary>A game whose reads keep failing or keep saying "scheduled", and when to ask it next.</summary>
    private sealed class Trouble
    {
        public int Failures { get; set; }
        public DateTimeOffset RetryAt { get; set; }
    }

    private readonly Dictionary<int, Followed> _followed = [];

    /// <summary>
    /// Games seen final and let go, kept until they leave play here too: ESPN's summary can call a
    /// game final a poll or two before the scoreboard pass marks our row, and without this the feed
    /// would take it up again and write its box score a second time.
    /// </summary>
    private readonly HashSet<int> _finished = [];

    /// <summary>Games in trouble, forgotten when they recover or leave play.</summary>
    private readonly Dictionary<int, Trouble> _trouble = [];

    /// <summary>When each game's summary was last read, kept while the game is on or followed.</summary>
    private readonly Dictionary<int, DateTimeOffset> _lastReadAt = [];

    /// <summary>The slow lane's turn: the id of the slow game read last, so the next turn starts after it.</summary>
    private int _slowCursor;

    /// <summary>When the pass under way began, on the feed's clock, so a read can say how far into it it began.</summary>
    private DateTimeOffset _passStartedAt;

    /// <summary>The games in play another host's window leased, as the last poll read them; the beats between polls use these.</summary>
    private HashSet<int> _leased = [];

    /// <summary>When run-out leases were last swept.</summary>
    private DateTimeOffset? _leasesSweptAt;

    private bool _ceilingReported;
    private bool _noSourceReported;

    /// <summary>The games the feed holds state for after the last poll, by id: both lanes, and games leaving play.</summary>
    public IReadOnlyCollection<int> Following => _followed.Keys;

    private int SlowLanePerPoll => Math.Max(0, _options.SlowLanePerPoll);

    /// <summary>
    /// The configured cadences, or their defaults when configuration gives zero or less — as
    /// <see cref="IngestionScheduler"/> reads its own: <c>Task.Delay</c> throws on a negative
    /// delay, which would take the host down from the loop's catch, and zero would spin.
    /// </summary>
    private TimeSpan Poll => Positive(_options.Poll, new GamecastOptions().Poll);

    private TimeSpan ProbabilityPoll => Positive(_options.ProbabilityPoll, new GamecastOptions().ProbabilityPoll);

    /// <summary>
    /// The gap between asks for probabilities while none has come back for the game: a poll, or
    /// <see cref="ProbabilityPoll"/> if that is shorter. A first ask that failed is the one a
    /// restarted feed most wants answered, so it is not left the full cadence.
    /// </summary>
    private TimeSpan ProbabilityRetry => ProbabilityPoll < Poll ? ProbabilityPoll : Poll;

    private TimeSpan BoxPoll => Positive(_options.BoxPoll, new GamecastOptions().BoxPoll);

    private TimeSpan ReadTimeout => Positive(_options.ReadTimeout, new GamecastOptions().ReadTimeout);

    /// <summary>An unwatched live game's gap, never shorter than the poll that reads it.</summary>
    private TimeSpan UnwatchedPoll => Max(Poll, Positive(_options.UnwatchedPoll, new GamecastOptions().UnwatchedPoll));

    /// <summary>An unwatched game's gap at a break, never shorter than the poll that reads it.</summary>
    private TimeSpan BreakPoll => Max(Poll, Positive(_options.BreakPoll, new GamecastOptions().BreakPoll));

    /// <summary>
    /// A watched game's gap while it rides the watched fast lane: never under
    /// <see cref="GamecastOptions.MinWatchedPoll"/>, whatever slipped past the validator, and null
    /// — the lane off — when it is no faster than <see cref="Poll"/> or no game may ride it.
    /// </summary>
    internal TimeSpan? WatchedPoll
    {
        get
        {
            if (_options.MaxWatchedFast <= 0)
                return null;

            var watched = Max(WatchedFloor, Positive(_options.WatchedPoll, new GamecastOptions().WatchedPoll));
            return watched < Poll ? watched : null;
        }
    }

    /// <summary>
    /// The least gap the watched fast lane keeps: <see cref="GamecastOptions.MinWatchedPoll"/>. A test
    /// of the loop on the real clock lowers it, so it runs in a second or two rather than ten.
    /// </summary>
    internal TimeSpan WatchedFloor { get; set; } = GamecastOptions.MinWatchedPoll;

    /// <summary>The loop's beat: the watched fast lane's gap while it is on, else the poll's.</summary>
    internal TimeSpan Beat => WatchedPoll ?? Poll;

    /// <summary>
    /// The watched games read on the beats between polls: watched now, followed, their last read
    /// live and at no break, not in trouble and not leaving play — at most
    /// <see cref="GamecastOptions.MaxWatchedFast"/> of them, earliest start first, then by id. A
    /// game that fails, reaches a break or leaves play drops back to the poll's pace on its own,
    /// because its last read no longer says it is being played.
    /// </summary>
    private HashSet<int> Riding(IReadOnlySet<int> watched)
    {
        if (WatchedPoll is null || watched.Count == 0)
            return [];

        return _followed
            .Where(f => watched.Contains(f.Key) && f.Value.InPlay && f.Value.ReadsSinceLeaving == 0
                        && !_trouble.ContainsKey(f.Key) && !_finished.Contains(f.Key))
            .OrderBy(f => f.Value.StartsAt)
            .ThenBy(f => f.Key)
            .Take(_options.MaxWatchedFast)
            .Select(f => f.Key)
            .ToHashSet();
    }

    private static TimeSpan Positive(TimeSpan configured, TimeSpan fallback)
        => configured > TimeSpan.Zero ? configured : fallback;

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    private static async Task<bool> NextTickAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try
        {
            return await timer.WaitForNextTickAsync(ct);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// The slow games read this poll: the next <paramref name="perPoll"/> by id after the last one
    /// read, never wrapping within a poll, so with N slow games each is read once every
    /// N ÷ <paramref name="perPoll"/> polls, rounded up. A game that joins the lane waits its turn.
    /// </summary>
    private HashSet<int> SlowTurn(List<int> slowIds, int perPoll)
    {
        if (perPoll <= 0 || slowIds.Count == 0)
            return [];

        var next = slowIds.Where(id => id > _slowCursor).ToList();

        // The round is over: start it again from the lowest id.
        if (next.Count == 0)
            next = slowIds;

        var turn = next.Take(perPoll).ToList();
        _slowCursor = turn[^1];
        return turn.ToHashSet();
    }

    /// <summary>
    /// Whether an unwatched game's gap has run. Half a poll early counts: the polls fall on a beat
    /// and the gaps are whole polls, so a tick a few milliseconds early must not cost a whole poll.
    /// </summary>
    private bool Due(Followed game, DateTimeOffset now)
        => game.NextReadAt is not { } next || now + Poll / 2 >= next;

    /// <summary>
    /// ESPN's header at a break — "Halftime", "End of 1st" … "End of 4th" — when nothing is played
    /// and the summary barely moves. Read from the short detail, as the window shows it.
    /// </summary>
    internal static bool AtBreak(CanonicalGamecast gamecast)
        => gamecast.State == "live"
           && gamecast.StatusDetail is { } detail
           && (detail.StartsWith("Halftime", StringComparison.OrdinalIgnoreCase)
               || detail.StartsWith("End of", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// ESPN's header at halftime. The only break that slows a watched game: the end of a quarter is
    /// two minutes, and the summary runs a quarter of a minute and more behind the field, so a game
    /// slowed there was read at the poll's pace through the first plays after it.
    /// </summary>
    internal static bool AtHalftime(CanonicalGamecast gamecast)
        => gamecast.State == "live"
           && gamecast.StatusDetail?.StartsWith("Halftime", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// Whether a game the read found live is being played, as the watched fast lane asks: at no
    /// halftime, or at one the scoreboard has seen a play after — the second half under way while
    /// the summary still says halftime. Stamps the halftime's start on the game as it goes.
    /// </summary>
    private static bool BeingPlayed(Followed game, CanonicalGamecast gamecast, DateTimeOffset now)
    {
        if (gamecast.State != "live")
        {
            game.HalftimeSince = null;
            return false;
        }

        if (!AtHalftime(gamecast))
        {
            game.HalftimeSince = null;
            return true;
        }

        game.HalftimeSince ??= now;
        return game.PlayedAt is { } played && played > game.HalftimeSince;
    }

    /// <summary>
    /// The gamecast as it would be written, hashed: the plays, the drives and the probabilities laid
    /// on them. The parsed gamecast rather than ESPN's body, because the body streams straight into
    /// the parser and is never held whole (<c>EspnStatsAdapter.GetJsonAsync</c>); hashing it would
    /// mean buffering half a megabyte a read again, and moving the hash into the port. The parse is
    /// the cheap half; the writer's load and compare against the store is the half this skips.
    /// </summary>
    internal static string Fingerprint(CanonicalGamecast gamecast)
        => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(gamecast)));

    private bool InTrouble(int gameId)
        => _trouble.TryGetValue(gameId, out var trouble) && trouble.Failures >= FailuresBeforeBackOff;

    private bool BackedOff(int gameId, DateTimeOffset now)
        => InTrouble(gameId) && now < _trouble[gameId].RetryAt;
}
