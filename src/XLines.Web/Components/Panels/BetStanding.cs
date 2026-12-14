using XLines.Core.Analytics;
using XLines.Core.Entities;
using XLines.Desk.Primitives;
using XLines.Web.Services;

namespace XLines.Web.Components.Panels;

/// <summary>
/// Where an open bet stands while its game is on: "covering", "not covering", "31 of 44.5". Said
/// beside the bet in the Game and Gamecast windows' bets card (GameBetsCard), from the score as it
/// is now.
///
/// <para>
/// No settlement maths of its own. A spread or a moneyline is read through the journal's own rules
/// (<see cref="Grading.GradeOutcome"/>) applied to the score so far — the same arithmetic that will
/// settle it at the whistle, asked early — so the words can never disagree with the grade it gets.
/// A total is not graded early, since a total only climbs and "under, winning" at half-time would be
/// a guess about the rest: it says how far the game has come towards the number, and only once the
/// number is passed — which the rest of the game cannot undo — does it say which way that went. No
/// pace, no projection.
/// </para>
/// </summary>
public sealed record BetStanding(string Words, DeskState State)
{
    /// <summary>
    /// Where <paramref name="bet"/> stands in <paramref name="game"/>; null when there is nothing to
    /// say: the bet is settled, the game is not on or has no score, or the bet is one the rules
    /// cannot read (a free-text market, a side that names neither club, a handicap with no line).
    /// </summary>
    public static BetStanding? Of(JournalEntry bet, Game game)
    {
        ArgumentNullException.ThrowIfNull(bet);
        ArgumentNullException.ThrowIfNull(game);

        if (bet.Result != EntryResult.Pending || game.Status != GameStatus.Live
            || game.HomeScore is not { } home || game.AwayScore is not { } away
            || !string.IsNullOrWhiteSpace(bet.FreeTextMarket))
            return null;

        if (bet.Market == Markets.Total)
            return Total(bet, home + away);

        var graded = Grading.GradeOutcome(bet.Market, bet.Outcome, bet.LineTaken,
            game.HomeTeam?.Name ?? string.Empty, game.AwayTeam?.Name ?? string.Empty, home, away);

        var spread = bet.Market == Markets.Spread;
        return graded switch
        {
            EntryResult.Win => new(spread ? "covering" : "ahead", DeskState.Positive),
            EntryResult.Loss => new(spread ? "not covering" : "behind", DeskState.Negative),
            EntryResult.Push => new(spread ? "on the number" : "level", DeskState.Neutral),
            _ => null
        };
    }

    /// <summary>"31 of 44.5" until the total is passed; then "past 44.5", won for the over and lost for the under.</summary>
    private static BetStanding? Total(JournalEntry bet, int scored)
    {
        if (bet.LineTaken is not { } line)
            return null;

        var over = bet.Outcome.Equals("over", StringComparison.OrdinalIgnoreCase);
        if (!over && !bet.Outcome.Equals("under", StringComparison.OrdinalIgnoreCase))
            return null;

        var number = line.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

        return scored > line
            ? new($"past {number}", over ? DeskState.Positive : DeskState.Negative)
            : new($"{scored} of {number}", DeskState.Neutral);
    }

    /// <summary>
    /// The bet in a few words, for a folded card's one line: the club's abbreviation and the line
    /// ("MIN -6.5"), "Over 44.5", or the market's own words for a free-text bet.
    /// </summary>
    public static string Selection(JournalEntry bet, Game game)
    {
        ArgumentNullException.ThrowIfNull(bet);
        ArgumentNullException.ThrowIfNull(game);

        if (bet.FreeTextMarket is { Length: > 0 } free)
            return free;

        var side = bet.Market == Markets.Total
            ? Capitalised(bet.Outcome)
            : SlipItem.ClubAbbrev(game, bet.Outcome) ?? bet.Outcome;

        return bet.LineTaken is not { } line
            ? side
            : bet.Market == Markets.Total
                ? $"{side} {line.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}"
                : $"{side} {OddsText.Line(line)}";
    }

    private static string Capitalised(string word)
        => word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..];
}
