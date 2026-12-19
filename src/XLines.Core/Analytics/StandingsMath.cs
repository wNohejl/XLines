namespace XLines.Core.Analytics;

/// <summary>
/// One finished game as the standings read it: the two sides, the score, and the closing
/// numbers where the market had them. Nothing here is an entity, so the arithmetic below is a
/// pure function of rows and is tested without a database, as the match-up tape is.
/// </summary>
/// <param name="HomeSpread">The handicap quoted against the home side's own name, or null.</param>
/// <param name="AwaySpread">The handicap quoted against the away side's own name, or null.</param>
/// <param name="Total">The closing points or runs total, or null.</param>
public sealed record FinishedGame(
    int HomeId, int AwayId, int HomeScore, int AwayScore,
    decimal? HomeSpread = null, decimal? AwaySpread = null, decimal? Total = null);

/// <summary>A win-loss-tie count, as a record reads it.</summary>
public readonly record struct WinLoss(int Wins, int Losses, int Ties)
{
    /// <summary>"9-5", or "9-5-1" once a tie is in it: the third number is written only when there is one.</summary>
    public override string ToString() => Ties > 0 ? $"{Wins}-{Losses}-{Ties}" : $"{Wins}-{Losses}";

    public int Games => Wins + Losses + Ties;
}

/// <summary>A club's season, tallied from its finished games.</summary>
public sealed record Standing(
    int TeamId,
    WinLoss Overall,
    WinLoss Home,
    WinLoss Away,
    int PointsFor,
    int PointsAgainst,
    WinLoss Ats,
    WinLoss OverUnder)
{
    public int Games => Overall.Games;

    /// <summary>Wins over games, a tie counting half. Zero before a game is played.</summary>
    public double Pct => Games == 0 ? 0 : (Overall.Wins + Overall.Ties / 2.0) / Games;

    public double? ForPerGame => Games == 0 ? null : (double)PointsFor / Games;

    public double? AgainstPerGame => Games == 0 ? null : (double)PointsAgainst / Games;

    public int Differential => PointsFor - PointsAgainst;

    /// <summary>Whether any game had a spread to grade against; an ATS of 0-0 would read as "never covered".</summary>
    public bool HasAts => Ats.Games > 0;

    /// <summary>Whether any game had a total to grade against.</summary>
    public bool HasTotals => OverUnder.Games > 0;
}

/// <summary>The arithmetic of a league table.</summary>
public static class StandingsMath
{
    /// <summary>
    /// Every club's season from the finished games, one standing per id asked for — a club with
    /// no game yet is 0-0 rather than absent, so a preseason table still lists the division.
    /// A game whose side is not in <paramref name="teamIds"/> counts for the side that is.
    /// </summary>
    public static IReadOnlyList<Standing> Tally(IEnumerable<int> teamIds, IEnumerable<FinishedGame> games)
    {
        var books = teamIds.Distinct().ToDictionary(id => id, _ => new Book());

        foreach (var g in games)
        {
            if (books.TryGetValue(g.HomeId, out var home))
                home.Add(true, g.HomeScore, g.AwayScore, g.HomeSpread, g.Total, g.HomeScore + g.AwayScore);

            if (books.TryGetValue(g.AwayId, out var away))
                away.Add(false, g.AwayScore, g.HomeScore, g.AwaySpread, g.Total, g.HomeScore + g.AwayScore);
        }

        return [.. books.Select(b => b.Value.Build(b.Key))];
    }

    /// <summary>
    /// Best first: winning percentage, then wins, then point (or run) differential. The leagues'
    /// own tiebreakers (head to head, division record) need a schedule this table does not hold,
    /// so a level pair is parted by the margin, and then by id so the order never flickers.
    /// </summary>
    public static IReadOnlyList<Standing> Order(IEnumerable<Standing> standings)
        => [.. standings
            .OrderByDescending(s => s.Pct)
            .ThenByDescending(s => s.Overall.Wins)
            .ThenByDescending(s => s.Differential)
            .ThenBy(s => s.TeamId)];

    /// <summary>
    /// How far behind the leader of an ordered table a club is: half the sum of the leader's
    /// lead in wins and the club's deficit in losses, as the standings print it. Zero for the leader.
    /// </summary>
    public static double GamesBack(Standing leader, Standing club)
        => ((leader.Overall.Wins - club.Overall.Wins) + (club.Overall.Losses - leader.Overall.Losses)) / 2.0;

    /// <summary>"-" for none, otherwise "1" or "1.5".</summary>
    public static string FormatGamesBack(double gamesBack)
        => gamesBack <= 0 ? "-" : gamesBack % 1 == 0 ? $"{gamesBack:0}" : $"{gamesBack:0.0}";

    /// <summary>1st, 2nd, 3rd, 4th ... 11th, 12th, 13th, 21st.</summary>
    public static string Ordinal(int n)
    {
        var teen = n % 100 is >= 11 and <= 13;

        return n + (teen ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });
    }

    /// <summary>
    /// A club's place in a field by a value, 1 being the highest (or lowest, with
    /// <paramref name="descending"/> false). Ties share the better place, so two clubs level at
    /// 27.1 are both 5th rather than one of them arbitrarily 6th.
    /// </summary>
    public static int Rank(IReadOnlyList<double> field, double value, bool descending = true)
        => 1 + field.Count(v => descending ? v > value + 1e-9 : v < value - 1e-9);

    /// <summary>A mutable tally for one club, frozen into a <see cref="Standing"/> at the end.</summary>
    private sealed class Book
    {
        private int _w, _l, _t, _hw, _hl, _ht, _aw, _al, _at, _pf, _pa, _cw, _cl, _cp, _o, _u, _op;

        public void Add(bool home, int scored, int allowed, decimal? spread, decimal? total, int combined)
        {
            if (scored > allowed) { _w++; if (home) _hw++; else _aw++; }
            else if (scored < allowed) { _l++; if (home) _hl++; else _al++; }
            else { _t++; if (home) _ht++; else _at++; }

            _pf += scored;
            _pa += allowed;

            // Graded as the game log grades it: a club's own quoted number, never the other
            // side's negated, and a push is its own column.
            if (spread is { } line)
            {
                var margin = (decimal)(scored - allowed) + line;
                if (margin > 0) _cw++; else if (margin < 0) _cl++; else _cp++;
            }

            if (total is { } number)
            {
                if (combined > number) _o++; else if (combined < number) _u++; else _op++;
            }
        }

        public Standing Build(int teamId)
            => new(teamId, new(_w, _l, _t), new(_hw, _hl, _ht), new(_aw, _al, _at), _pf, _pa,
                   new(_cw, _cl, _cp), new(_o, _u, _op));
    }
}
