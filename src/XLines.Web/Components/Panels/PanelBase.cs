using XLines.Core.Analytics;
using XLines.Core.Entities;
using XLines.Data.CrossReference;
using XLines.Desk.Primitives;
using XLines.Desk.Windowing;
using XLines.Web.Windowing;
using Microsoft.Extensions.Logging;

namespace XLines.Web.Components.Panels;

/// <summary>
/// This app's panels: the Desk's window plumbing (<see cref="DeskPanelBase"/> — load, retry,
/// refresh, pulse and unsaved input) plus the sports helpers every XLines window reads from —
/// a game's start, its matchup, its probables, where it stands, a price and a line.
/// </summary>
public abstract class PanelBase : DeskPanelBase
{
    /// <summary>
    /// When a game starts, as a date and time.
    ///
    /// Not the day of week. "Sat 14:30" only reads as a date for the two days either side of
    /// today, and a desk that now holds a full season of games is regularly looking at neither.
    /// A date is unambiguous at any distance, which is what a column of them needs to be.
    /// In the league's zone, labelled — see <see cref="DisplayTime"/>.
    /// </summary>
    protected static string Starts(DateTimeOffset at) => DisplayTime.Stamp(at);

    /// <summary>Just the day, for columns where the time is noise.</summary>
    protected static string Day(DateTimeOffset at) => DisplayTime.Day(at);

    /// <summary>
    /// A game named in full: "Colorado Rockies at San Francisco Giants", and a fight red corner
    /// first, "Alex Pereira vs Magomed Ankalaev" (<see cref="WindowShortcuts.Describe"/>).
    ///
    /// Abbreviations are fine in a dense grid where the column is three characters wide and the
    /// same teams repeat down it. They are not fine anywhere a game is being *identified* — a
    /// window title, a picker, the thing you just highlighted — because "CR at SFG" asks the
    /// reader to decode before they can confirm they picked the right game.
    /// </summary>
    protected static string Matchup(Game? game)
        => game is null ? "—" : WindowShortcuts.Describe(game);

    /// <summary>
    /// "Senga v Sale" — the announced starters, away first like the matchup. A side MLB has not
    /// named reads TBD; null when neither is known, so nothing is drawn for a game without them.
    /// </summary>
    protected static string? Probables(Game game)
        => game.AwayProbablePitcher is null && game.HomeProbablePitcher is null
            ? null
            : $"{Surname(game.AwayProbablePitcher)} vs {Surname(game.HomeProbablePitcher)}";

    /// <summary>
    /// Everything after the first name, not the last word: the last word of "CJ Van Eyk" is
    /// "Eyk", and of "Vladimir Guerrero Jr." is "Jr.".
    /// </summary>
    protected static string Surname(string? fullName)
    {
        if (fullName is null)
            return "TBD";

        var space = fullName.Trim().IndexOf(' ');
        return space < 0 ? fullName.Trim() : fullName.Trim()[(space + 1)..];
    }

    /// <summary>A game named in full, with its start date — for pickers listing many games.</summary>
    protected static string MatchupWithDate(Game? game)
        => game is null ? "—" : $"{Matchup(game)} — {Day(game.StartsAt)}";

    /// <summary>
    /// What a game's window says after its title: where the game stands. The title is already
    /// the matchup, so repeating it here read as the same name twice. "Final · NYM 4–2 ATL"
    /// once there is a result, the start for a game not yet played, and "Q3 4:12 · CHI 20–17 NE"
    /// while it is on.
    /// </summary>
    protected static string StateStatus(Game game)
        => Scoreline.Has(game) ? $"{Phase(game)} · {Scoreline.Format(game)}" : Phase(game);

    /// <summary>
    /// Where a game stands in a word, or when it starts if it has not. A game in play says its
    /// period and clock — "Q3 4:12", "Top 7th", "R2 3:14" — where ESPN has sent them
    /// (<see cref="PlayState.Clock"/>): "Live" alone says nothing a pulsing dot does not.
    /// </summary>
    protected static string Phase(Game game) => game.Status switch
    {
        GameStatus.Live => PlayState.Clock(game) ?? "Live",
        GameStatus.Final => "Final",
        GameStatus.Postponed => "Postponed",
        _ => Starts(game.StartsAt)
    };

    /// <summary>
    /// What a team's window says after its title: the season's record, "5-0 · 2026". Counted
    /// over the whole season rather than the split on screen, so the bar holds still while a
    /// filter changes.
    /// </summary>
    protected static string StateStatus(IReadOnlyList<TeamGameLogRow> season, string? seasonLabel)
    {
        var record = GameLogSplits.FormatRecord(season);

        return seasonLabel is null ? record : $"{record} · {seasonLabel}";
    }

    /// <summary>An American price (<see cref="OddsText.Price(int)"/>).</summary>
    protected static string Price(int american) => OddsText.Price(american);

    /// <summary>A price taken to the cent (<see cref="OddsText.Price(decimal)"/>).</summary>
    protected static string Price(decimal american) => OddsText.Price(american);

    /// <summary>A line as a book prints it, "-3", "+4.5" (<see cref="OddsText.Line(decimal)"/>).</summary>
    protected static string Line(decimal value) => OddsText.Line(value);

    /// <summary>An age as the desk writes one (<see cref="XLines.Core.Analytics.Durations"/>), "just now" under a minute.</summary>
    protected static string Age(double minutes)
        => minutes < 1 ? "just now" : XLines.Core.Analytics.Durations.Short(minutes);

    /// <summary>
    /// Whether a window about one subject's games — a team's, a player's — should reload for what
    /// a refresh heard. Only when it names few enough games (<see cref="TeamPanel.AddressedGames"/>)
    /// is the database asked whether any is the subject's; anything else reloads as before. Closed
    /// while asking (<paramref name="gone"/>): no window is left to reload. A check that cannot
    /// answer reloads anyway, because it must not leave the window behind its own game; the
    /// failure is logged as "<paramref name="subject"/> own-game check failed; reloading".
    /// </summary>
    protected async Task<bool> HeardOwnGameAsync(
        IReadOnlySet<string> heard,
        Func<int[], CancellationToken, Task<bool>> playsInAny,
        CancellationToken gone,
        string subject)
    {
        if (TeamPanel.AddressedGames(heard) is not { } ids)
            return true;

        try
        {
            return await playsInAny(ids, gone);
        }
        catch (OperationCanceledException) when (gone.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            Log.LogWarning(ex, "{Subject} own-game check failed; reloading", subject);
            return true;
        }
    }

    /// <summary>
    /// A season switch's options: each season by its league's label, "2026" or "2025–26", and
    /// spelled out for the reader that cannot see the strip.
    /// </summary>
    protected static List<DeskSwitchOption<int>> SeasonOptions(string? sport, IEnumerable<int> seasons)
    {
        var key = sport ?? string.Empty;

        return seasons
            .Select(y => new DeskSwitchOption<int>(y, SeasonCalendar.Label(key, y),
                $"{key.ToUpperInvariant()} {SeasonCalendar.Label(key, y)} season"))
            .ToList();
    }

    /// <summary>
    /// The season a load shows: the one asked for while the subject has played in it, else the
    /// newest held (seasons come newest first), or none for a subject with no season on record.
    /// </summary>
    protected static int? PickSeason(IReadOnlyList<int> seasons, int? asked)
        => XLines.Web.Services.SubjectSeasons.Pick(seasons, asked);
}
