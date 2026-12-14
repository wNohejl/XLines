using System.Text.RegularExpressions;
using XLines.Data.Gamecast;

namespace XLines.Web.Components.Panels;

/// <summary>
/// The play the scoreboard has and the play list does not, yet: "Just in".
///
/// <para>
/// The scoreboard pass (<c>espn:live</c>) usually hears of a play before the summary the feed reads
/// holds it, so for a few seconds the header's <see cref="GamecastHeader.LastPlay"/> names a play
/// the window cannot draw — an interception, say, with the field still on the drive it ended. The
/// window shows that sentence as provisional rather than nothing, and drops it the moment the
/// summary's own play arrives. Nothing here is ever written anywhere: it is a reading of two things
/// the window already holds.
/// </para>
///
/// <para>
/// "Does the list hold it" is asked of the newest <see cref="Recent"/> plays, by their sentences
/// normalised (<see cref="Normalise"/>): ESPN's scoreboard and summary word one play the same, as a
/// rule, but may differ in spacing, a clock stamp in front or detail at the end, so a sentence that
/// begins with the other (<see cref="MinPrefix"/> letters or more) is the same play. A timeout or the
/// end of a period is a play like any other.
/// </para>
///
/// <para>
/// It never sticks. A sentence is provisional from when the window first saw it, for at most
/// <see cref="ExpireAfter"/> — and the window wakes itself then, so it goes without a play having
/// to arrive — and until the list holds it. A play appended meanwhile that does not match lets it
/// go only when it is plainly later: later in the game than the scoreboard's clock when the
/// sentence was first seen, or stamped by ESPN after that moment. The summary routinely runs a
/// play or two behind (NBA above all), and its next play is then the one before the provisional
/// one: letting go on any newer sequence stepped the head back to that older play as the last
/// play, a beat before the provisional one landed (review, 2026-12-11).
/// </para>
///
/// <para>
/// The other way round, the summary ahead of the scoreboard (the core API's lead brings the newest
/// play first): a sentence the list holds further back than the newest few is still held, so the
/// last <see cref="Recent"/> are looked among; and a sentence first seen while the list already
/// held a play later in the game than the scoreboard's clock is stale, never "Just in" over the
/// newer play. A sentence found in the list, or let go, is not taken up again while the header
/// still says it.
/// </para>
/// </summary>
public sealed partial class GamecastJustIn
{
    /// <summary>The longest a sentence the list does not hold is shown as just in.</summary>
    public static readonly TimeSpan ExpireAfter = TimeSpan.FromMinutes(3);

    /// <summary>How many of the newest plays the sentence is looked for among: enough for a summary well ahead of the scoreboard, and bounded.</summary>
    public const int Recent = 30;

    /// <summary>The fewest letters a sentence and the start of another must share to be one play.</summary>
    public const int MinPrefix = 16;

    private int? _game;
    private string? _key;
    private DateTimeOffset _since;
    private long? _newestAtSince;

    /// <summary>The scoreboard's period and clock when the sentence was first seen: how late in the game its play is, at the latest.</summary>
    private (int Period, int Clock)? _clockAtSince;

    /// <summary>The sentence is settled — held by the list, or let go — and is not shown again while it stands.</summary>
    private bool _settled;

    /// <summary>
    /// The scoreboard's sentence for a play the list does not hold yet, trimmed, or null. Read on
    /// every render: it moves only when the sentence, the plays or the time do.
    /// </summary>
    /// <param name="gameId">The game the header and the plays are of; another game starts afresh.</param>
    /// <param name="lastPlay">The header's last play, the scoreboard's sentence.</param>
    /// <param name="plays">The plays held, in sequence order.</param>
    /// <param name="now">The window's time.</param>
    /// <param name="period">The header's period as it says the sentence, if it says one.</param>
    /// <param name="clockSeconds">The header's clock in seconds left in the period, if it says one.</param>
    public string? Read(int gameId, string? lastPlay, IReadOnlyList<GamecastPlay> plays, DateTimeOffset now,
        int? period = null, int? clockSeconds = null)
    {
        ArgumentNullException.ThrowIfNull(plays);

        if (_game != gameId)
            (_game, _key, _settled) = (gameId, null, false);

        if (Normalise(lastPlay) is not { } key)
        {
            (_key, _settled) = (null, false);
            return null;
        }

        var newest = plays.Count > 0 ? plays[^1].Sequence : (long?)null;

        if (key != _key)
        {
            (_key, _since, _newestAtSince, _settled) = (key, now, newest, false);
            _clockAtSince = period is { } p && clockSeconds is { } c ? (p, c) : null;

            // Seen only now, but the list already holds a play later in the game: the scoreboard is
            // behind the summary, and its sentence is an older play's.
            if (_clockAtSince is { } then && plays.Any(play => Later(play, then)))
                _settled = true;
        }

        if (_settled)
            return null;

        if (Holds(key, plays) || now - _since >= ExpireAfter || MovedPast(plays))
        {
            _settled = true;
            return null;
        }

        return lastPlay!.Trim();
    }

    /// <summary>
    /// When the sentence shown now stops being shown if nothing else lets it go: the moment the
    /// window should draw again to take it down. Null while nothing is shown just in.
    /// </summary>
    public DateTimeOffset? ExpiresAt => _key is not null && !_settled ? _since + ExpireAfter : null;

    /// <summary>
    /// Whether a play appended since the sentence was first seen, not it, is plainly later than it:
    /// later in the game than the scoreboard's clock then, or stamped by ESPN after that moment. A play
    /// older than the provisional one, or one that cannot be placed, lets nothing go.
    /// </summary>
    private bool MovedPast(IReadOnlyList<GamecastPlay> plays)
    {
        for (var i = plays.Count - 1; i >= 0; i--)
        {
            var play = plays[i];
            if (_newestAtSince is { } then && play.Sequence <= then)
                break;

            if ((_clockAtSince is { } clock && Later(play, clock)) || play.Wallclock > _since)
                return true;
        }

        return false;
    }

    /// <summary>Whether the play is later in the game than a period and clock (the clock counts down).</summary>
    private static bool Later(GamecastPlay play, (int Period, int Clock) than)
        => play.Period is { } period && play.ClockSeconds is { } clock
           && (period > than.Period || (period == than.Period && clock < than.Clock));

    /// <summary>Whether one of the newest <see cref="Recent"/> plays is the play the sentence names.</summary>
    public static bool Holds(string normalised, IReadOnlyList<GamecastPlay> plays)
    {
        for (var i = plays.Count - 1; i >= 0 && i >= plays.Count - Recent; i--)
        {
            if (Normalise(plays[i].Text) is { } text && Same(normalised, text))
                return true;
        }

        return false;
    }

    /// <summary>Two normalised sentences of one play: equal, or one the other's start at <see cref="MinPrefix"/> letters or more.</summary>
    public static bool Same(string a, string b)
    {
        if (a == b)
            return true;

        var (shorter, longer) = a.Length <= b.Length ? (a, b) : (b, a);
        return shorter.Length >= MinPrefix && longer.StartsWith(shorter, StringComparison.Ordinal);
    }

    /// <summary>
    /// A sentence as it is compared: a clock stamp in front ("(8:26 - 2nd) ") taken off, runs of
    /// space made one, the full stop and spaces at the end taken off, in lower case. Null for none.
    /// </summary>
    public static string? Normalise(string? sentence)
    {
        if (string.IsNullOrWhiteSpace(sentence))
            return null;

        var text = Space().Replace(Stamp().Replace(sentence.Trim(), string.Empty), " ").Trim().TrimEnd('.', ' ', ';', ',');
        return text.Length == 0 ? null : text.ToLowerInvariant();
    }

    [GeneratedRegex(@"^\(\s*\d{1,2}:\d{2}\s*-\s*[^)]{1,12}\)\s*")]
    private static partial Regex Stamp();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Space();
}
