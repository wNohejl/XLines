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
        public DateTimeOffset? ProbabilitiesAt { get; set; }
        public IReadOnlyDictionary<string, CanonicalPlayProbability> Probabilities { get; set; }
            = new Dictionary<string, CanonicalPlayProbability>();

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
    }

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

    private TimeSpan BoxPoll => Positive(_options.BoxPoll, new GamecastOptions().BoxPoll);

    private TimeSpan ReadTimeout => Positive(_options.ReadTimeout, new GamecastOptions().ReadTimeout);

    /// <summary>An unwatched live game's gap, never shorter than the poll that reads it.</summary>
    private TimeSpan UnwatchedPoll => Max(Poll, Positive(_options.UnwatchedPoll, new GamecastOptions().UnwatchedPoll));

    /// <summary>An unwatched game's gap at a break, never shorter than the poll that reads it.</summary>
    private TimeSpan BreakPoll => Max(Poll, Positive(_options.BreakPoll, new GamecastOptions().BreakPoll));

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
