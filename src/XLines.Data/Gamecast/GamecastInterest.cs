using XLines.Core.Entities;

namespace XLines.Data.Gamecast;

/// <summary>
/// A Gamecast window's interest in a game, as a lease the gamecast feed can read from another
/// process (spec 2026-12-09 §2.1).
///
/// <para>
/// The windows' interest lives in memory on the host that draws them (<c>GamecastLanes</c>), and
/// where that host also runs the feed nothing else is needed. Where it does not — the hosted
/// layout, the web host with <c>Ingestion:HostScheduler=false</c> and the feed in the Worker — the
/// host writes one row per game it has a window open on, <see cref="Holder"/> naming the host, and
/// the feed reads the rows whose <see cref="Until"/> is ahead in the in-play query it already runs
/// each poll. A row is renewed at the lease's own cadence, never on every read, and deleted when
/// the host's last window on the game closes; a host that dies without saying so leaves rows that
/// run out on their own and are swept by the feed.
/// </para>
///
/// <para>
/// Written by raw SQL, never through a tracked save: no window waits on these rows, and the
/// change notice (<c>ChangeNotifier</c>) must not wake one for them.
/// </para>
/// </summary>
public class GamecastInterest
{
    /// <summary>The longest <see cref="Holder"/> the column takes.</summary>
    public const int HolderLength = 96;

    public int GameId { get; set; }
    public Game? Game { get; set; }

    /// <summary>The host holding the lease: its machine, process and a token drawn at start.</summary>
    public string Holder { get; set; } = "";

    /// <summary>When the lease runs out unless renewed, on the holder's clock.</summary>
    public DateTimeOffset Until { get; set; }
}
