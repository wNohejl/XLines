using XLines.Core.Analytics;
using XLines.Core.Entities;
using XLines.Data.Gamecast;
using XLines.Web.Services;

namespace XLines.Web.Components.Snippets;

/// <summary>One of the operator's bets on a game, with the side of the score it is on ("home", "away", "over", "under", or null).</summary>
public sealed record OwnBet(JournalEntry Entry, string? Side)
{
    public static OwnBet Of(JournalEntry entry, Game? game) => new(entry, SideOf(entry, game));

    /// <summary>
    /// The side of the game a bet is on, asked of the rule that will grade it
    /// (<see cref="Grading.GradeOutcome"/>): the side that would win at one nil. A described bet and a
    /// player's are on no side of the score.
    /// </summary>
    public static string? SideOf(JournalEntry bet, Game? game)
    {
        if (!string.IsNullOrWhiteSpace(bet.FreeTextMarket) || bet.PlayerId is not null)
            return null;

        // The handicap is left out: which side was taken, not whether it covers.
        var market = bet.Market == Markets.Spread ? Markets.Moneyline : bet.Market;
        var graded = Grading.GradeOutcome(
            market, bet.Outcome, 0m, game?.HomeTeam?.Name ?? string.Empty, game?.AwayTeam?.Name ?? string.Empty, 1, 0);
        var (won, lost) = market == Markets.Total ? ("over", "under") : ("home", "away");

        return graded switch
        {
            EntryResult.Win => won,
            EntryResult.Loss => lost,
            _ => null
        };
    }

    public bool IsTotal => Side is "over" or "under";
}

/// <summary>A play that mattered to a bet: it turned one, or was kept against one.</summary>
public sealed record BetMoment(long Sequence, string Words, bool Kept = false);

/// <summary>
/// The plays of a game that mattered to the operator's bets on it, for the Gamecast's "My moments":
/// worked out from what each bet took and the score each play left, and nothing else. The Vue desk's
/// <c>lib/gamecast/moments.js</c>. A bet's side is the grading rule's own answer
/// (<see cref="OwnBet.SideOf"/>), so nothing here reads a selection's words; one with no side, or
/// a handicap with no line, has no moment.
/// </summary>
public static class BetMoments
{
    /// <summary>The bet in a few words: "WSH +3", "WSH ML", "Over 44.5"; a described one in its own.</summary>
    public static string NameOf(OwnBet bet, string? home, string? away)
    {
        var entry = bet.Entry;
        if (bet.IsTotal)
        {
            var word = bet.Side == "over" ? "Over" : "Under";
            return entry.LineTaken is { } number ? $"{word} {Number(number)}" : word;
        }

        var team = bet.Side switch { "home" => home, "away" => away, _ => null };
        if (string.IsNullOrEmpty(team))
            return entry.FreeTextMarket ?? entry.Outcome;

        return entry.Market == Markets.Spread && entry.LineTaken is { } line
            ? $"{team} {OddsText.Line(line)}"
            : $"{team} {(entry.Market == Markets.Moneyline ? "ML" : SelectionText.MarketName(entry.Market))}";
    }

    /// <summary>
    /// Where a bet stands against a score, as the grade would have it: 1 on its side of the line (for
    /// a total, over the number whichever way it was taken), -1 on the other, 0 on it; null where the
    /// score cannot say.
    /// </summary>
    public static int? StandsAt(OwnBet bet, int? home, int? away)
    {
        if (home is not { } h || away is not { } a)
            return null;

        var line = bet.Entry.LineTaken;
        if (bet.IsTotal)
            return bet.Entry.Market == Markets.Total && line is { } number ? Math.Sign(h + a - number) : null;

        if (bet.Side is not ("home" or "away"))
            return null;

        var margin = bet.Side == "home" ? h - a : a - h;
        if (bet.Entry.Market == Markets.Moneyline)
            return Math.Sign(margin);

        return bet.Entry.Market == Markets.Spread && line is { } handicap ? Math.Sign(margin + handicap) : null;
    }

    /// <summary>
    /// Each play that turned a bet, in play order: a spread that starts or stops covering, a total that
    /// reaches or passes its number, a lead that changes hands or is level. A bet is read from nil-nil,
    /// and a play that came with no score changes nothing. Two bets a play says the same of are one.
    /// </summary>
    public static IReadOnlyList<BetMoment> Of(IEnumerable<OwnBet> bets, IReadOnlyList<GamecastPlay> plays, string home, string away)
    {
        var found = new List<BetMoment>();
        var said = new HashSet<(long, string)>();
        foreach (var bet in bets)
        {
            if (StandsAt(bet, 0, 0) is not { } before)
                continue;

            foreach (var play in plays)
            {
                if (StandsAt(bet, play.HomeScore, play.AwayScore) is not { } now || now == before)
                    continue;

                var words = TurnWords(bet, home, away, before, now);
                if (said.Add((play.Sequence, words)))
                    found.Add(new BetMoment(play.Sequence, words));
                before = now;
            }
        }

        return found.OrderBy(m => m.Sequence).ToList();
    }

    /// <summary>The plays kept against the bets: "Kept on WSH +3".</summary>
    public static IReadOnlyList<BetMoment> KeptOf(IEnumerable<OwnBet> bets, string home, string away)
        => bets.SelectMany(bet => bet.Entry.KeptMoments.Select(m => new BetMoment(m.Sequence, $"Kept on {NameOf(bet, home, away)}", true)))
               .OrderBy(m => m.Sequence).ToList();

    /// <summary>
    /// The moments by the item a replay can show each on: its own play where that is drawn, else the
    /// next one that is, where its score is on the board, else the last rather than lost. The graphic
    /// draws snaps and field goals taken, so a free throw that turns a bet has no place of its own.
    /// </summary>
    public static IReadOnlyDictionary<long, IReadOnlyList<BetMoment>> Place(IEnumerable<BetMoment> moments, IReadOnlyList<long> items)
    {
        var placed = new SortedDictionary<long, List<BetMoment>>();
        if (items.Count > 0)
        {
            foreach (var moment in moments)
            {
                var on = items[^1];
                foreach (var item in items)
                {
                    if (item >= moment.Sequence)
                    {
                        on = item;
                        break;
                    }
                }

                if (!placed.TryGetValue(on, out var here))
                    placed[on] = here = [];
                here.Add(moment);
            }
        }

        return placed.ToDictionary(p => p.Key, p => (IReadOnlyList<BetMoment>)p.Value);
    }

    /// <summary>
    /// What is said of the play stood on: the moments placed on it, or, on a play the graphic does not
    /// draw, its own. <paramref name="until"/> leaves out what a game watched unspoiled has not come to.
    /// </summary>
    public static string? WordsAt(IReadOnlyDictionary<long, IReadOnlyList<BetMoment>> placed, long? sequence, long until = long.MaxValue)
    {
        if (sequence is not { } at)
            return null;

        IEnumerable<BetMoment> here = placed.TryGetValue(at, out var on) ? on : placed.Values.SelectMany(m => m).Where(m => m.Sequence == at);
        var words = here.Where(m => m.Sequence <= until).Select(m => m.Words).ToList();
        return words.Count > 0 ? string.Join(" · ", words) : null;
    }

    private static string TurnWords(OwnBet bet, string home, string away, int before, int now)
    {
        if (bet.IsTotal)
        {
            var number = Number(bet.Entry.LineTaken!.Value);
            return now switch
            {
                > 0 => $"The total passes {number}",
                0 => $"The total reaches {number}, a push",
                // Only a score corrected downward does this.
                _ => $"The total falls back under {number}",
            };
        }

        if (bet.Entry.Market == Markets.Spread)
            return $"{NameOf(bet, home, away)} goes from {Cover(before)} to {Cover(now)}";

        if (now == 0)
            return "The game is tied";

        var team = bet.Side == "home" ? home : away;
        return now > 0 ? $"{team} takes the lead" : $"{team} falls behind";
    }

    private static string Cover(int standing) => standing switch { > 0 => "covering", 0 => "a push", _ => "not covering" };

    private static string Number(decimal value) => value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
}
