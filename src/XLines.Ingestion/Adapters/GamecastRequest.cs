namespace XLines.Ingestion.Adapters;

/// <summary>
/// The gamecast feed's reads, marked as such for the ESPN port beneath them.
///
/// <para>
/// A feed read is not like the port's other requests. Its next poll is fifteen seconds away and
/// is its retry, so it is asked once and given <see cref="Timeout"/> — not the standard resilience
/// handler's three retries of ten seconds each, which would hold the poll, and the watched game
/// with it, for most of a minute on one bad summary. And a read for a game a window is watching
/// (<see cref="Watched"/>) goes ahead of every other request waiting at <see cref="EspnPacer"/>.
/// </para>
///
/// <para>
/// Ambient, for the length of a <c>using</c>, rather than a parameter on
/// <see cref="IGamecastSource"/>: the port's three reads, its fakes and the backport would all
/// grow an argument that only the feed sets and only the adapter's one request method reads.
/// <see cref="AsyncLocal{T}"/> carries it down the awaits to that method and no further: it
/// does not leak back to the caller, and a request outside the <c>using</c> is an ordinary one.
/// </para>
/// </summary>
public sealed class GamecastRequest
{
    private static readonly AsyncLocal<GamecastRequest?> Ambient = new();

    /// <summary>
    /// Set on a request the resilience handler must not retry (<c>AddProviderClient</c>). Only a
    /// gamecast read carries it; every other request is retried as before.
    /// </summary>
    public static readonly HttpRequestOptionsKey<bool> NoRetry = new("xlines.no-retry");

    private GamecastRequest(bool watched, TimeSpan timeout)
    {
        Watched = watched;
        Timeout = timeout;
    }

    /// <summary>A window is watching the game: its requests go first at the pacer.</summary>
    public bool Watched { get; }

    /// <summary>How long one request may take, headers and body, before it is given up on.</summary>
    public TimeSpan Timeout { get; }

    /// <summary>
    /// When the pacer first gave this read a turn, on the port's clock; null until it has. Stamped
    /// by the port, so the feed can say where a read's time went (<c>GamecastFeed</c>'s timing line).
    /// </summary>
    public DateTimeOffset? TurnAt { get; private set; }

    /// <summary>When this read's last response was in and parsed, on the port's clock; null until one is.</summary>
    public DateTimeOffset? ArrivedAt { get; private set; }

    /// <summary>The pacer gave the turn: kept only the first time, so a read of two requests says when it began.</summary>
    public void Turned(DateTimeOffset at) => TurnAt ??= at;

    /// <summary>A response is in.</summary>
    public void Arrived(DateTimeOffset at) => ArrivedAt = at;

    /// <summary>The read in progress on this flow, or null for an ordinary request.</summary>
    public static GamecastRequest? Current => Ambient.Value;

    /// <summary>Marks every ESPN request until the returned scope is disposed as one gamecast read's.</summary>
    public static Scope Begin(bool watched, TimeSpan timeout)
    {
        var request = new GamecastRequest(watched, timeout);
        var scope = new Scope(Ambient.Value, request);
        Ambient.Value = request;
        return scope;
    }

    /// <summary>One read's marking: the read itself (<see cref="Request"/>), for its stamps once it is over.</summary>
    public sealed class Scope : IDisposable
    {
        private readonly GamecastRequest? _previous;

        internal Scope(GamecastRequest? previous, GamecastRequest request)
        {
            _previous = previous;
            Request = request;
        }

        public GamecastRequest Request { get; }

        public void Dispose() => Ambient.Value = _previous;
    }
}
