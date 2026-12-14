using System.Globalization;
using XLines.Core.Analytics;
using XLines.Data.CrossReference;

namespace XLines.Web.Components.Panels;

/// <summary>
/// One way of reading a box score: which players it lists, under which columns, and who leads it.
/// </summary>
/// <param name="Key">Stable within a sport, so a choice survives a refreshed box score.</param>
/// <param name="Label">The view's name in its picker.</param>
/// <param name="Columns">The stat keys the view reads, in the order the sport's box score prints them.</param>
/// <param name="Headline">The key its players are ranked by, most first; null keeps the stored order.</param>
public sealed record BoxScoreView(
    string Key,
    string Label,
    IReadOnlyList<string> Columns,
    string? Headline,
    Func<BoxScoreLine, bool> Includes,
    Func<BoxScoreLine, string, string?> Read)
{
    /// <summary>A side's players in this view, its leaders first.</summary>
    public List<BoxScoreLine> Lines(IReadOnlyList<BoxScoreLine> side)
    {
        var lines = side.Where(Includes).ToList();
        if (Headline is not { } headline)
            return lines;

        // A stable sort: players level on the headline keep the order they were stored in.
        return lines
            .Select((line, i) => (line, i, value: BoxScoreViews.Number(Read(line, headline))))
            .OrderByDescending(x => x.value ?? double.MinValue)
            .ThenBy(x => x.i)
            .Select(x => x.line)
            .ToList();
    }

    /// <summary>The columns at least one of these players has a value in, so none is a column of dashes.</summary>
    public List<string> ColumnsIn(IEnumerable<BoxScoreLine> lines)
    {
        var held = lines.ToList();
        return Columns.Where(c => held.Any(l => Read(l, c) is { Length: > 0 })).ToList();
    }
}

/// <summary>
/// The views a box score is read through, by sport.
///
/// <para>
/// A box score was one table a side under the eight keys reported most often, ties broken by name.
/// An NFL side is a quarterback, backs, receivers, a defence and a kicker, so the table was twenty-odd
/// rows of mostly dashes under a passing, a rushing, a receiving and a tackling column; an NBA side's
/// fourteen columns all tie, so alphabetical order kept +/- and 3PT and dropped PTS. Box scores are
/// read by group, the way ESPN prints them: an NFL game a group at a time (passing, rushing, receiving
/// …), each under its own columns in ESPN's order; an MLB game as its batters and its pitchers; an NBA
/// game as one table under every column, points first after minutes.
/// </para>
///
/// <para>
/// Stored lines are jsonb, which keeps no key order, so each sport's order is written down here;
/// a key the order does not know reads after the ones it does, most reported first.
/// </para>
/// </summary>
public static class BoxScoreViews
{
    /// <summary>NFL groups in the order a box score prints them, with the key each is ranked by.</summary>
    private static readonly (string Group, string Label, string Headline)[] FootballGroups =
    [
        ("passing", "Passing", "passing.YDS"),
        ("rushing", "Rushing", "rushing.YDS"),
        ("receiving", "Receiving", "receiving.YDS"),
        ("fumbles", "Fumbles", "FUM"),
        ("defensive", "Defense", "TOT"),
        ("interceptions", "Interceptions", "interceptions.INT"),
        ("kickReturns", "Kick returns", "kickReturns.YDS"),
        ("puntReturns", "Punt returns", "puntReturns.YDS"),
        ("kicking", "Kicking", "PTS"),
        ("punting", "Punting", "punting.YDS"),
    ];

    /// <summary>ESPN's NBA columns, in its order.</summary>
    private static readonly string[] BasketballOrder =
        ["MIN", "PTS", "FG", "3PT", "FT", "REB", "AST", "TO", "STL", "BLK", "OREB", "DREB", "PF", "+/-"];

    private static readonly string[] BattingOrder =
        ["H-AB", "AB", "R", "H", "RBI", "HR", "BB", "K", "SO", "#P", "AVG", "OBP", "SLG", "OPS"];

    private static readonly string[] PitchingOrder =
        ["IP", "H", "R", "ER", "BB", "K", "SO", "HR", "PC-ST", "#P", "ERA"];

    /// <summary>The views for one side's and the other's lines together; never empty while there are lines.</summary>
    public static IReadOnlyList<BoxScoreView> For(string? sport, IReadOnlyList<BoxScoreLine> lines)
    {
        if (lines.Count == 0)
            return [];

        var views = sport?.ToLowerInvariant() switch
        {
            "nfl" => Football(lines),
            "mlb" => Baseball(lines),
            _ => [],
        };

        return views.Count > 0 ? views : [Everyone(lines, sport)];
    }

    /// <summary>A group a view; a group none of these players has a number in is left out.</summary>
    private static List<BoxScoreView> Football(IReadOnlyList<BoxScoreLine> lines)
    {
        var views = new List<BoxScoreView>();
        foreach (var (group, label, headline) in FootballGroups)
        {
            var keys = StatLineKeys.KeysOf(group);
            var view = new BoxScoreView(group, label, keys, headline,
                line => keys.Any(k => line.Stats.ContainsKey(k)),
                Plain);

            if (lines.Any(view.Includes))
                views.Add(view);
        }

        return views;
    }

    /// <summary>
    /// The batters (a line with at bats) and the pitchers (one with innings). The two groups are
    /// unnamed in ESPN's feed, so a key both report is stored bare on a line holding one of them and
    /// qualified by the group's position (<c>g0.H</c>, <c>g1.H</c>) only on a two-way player's, where
    /// the batting group, printed first, has the lower one.
    /// </summary>
    private static List<BoxScoreView> Baseball(IReadOnlyList<BoxScoreLine> lines)
    {
        static bool Bats(BoxScoreLine l) => l.Stats.ContainsKey("AB") || l.Stats.ContainsKey("H-AB");
        static bool Pitches(BoxScoreLine l) => l.Stats.ContainsKey("IP");

        if (!lines.Any(Bats) || !lines.Any(Pitches))
            return [];

        // Each view's columns come from the players who did only that, so a two-way player's
        // other line does not add the other group's columns.
        var batting = Ordered(lines.Where(l => Bats(l) && !Pitches(l)), BattingOrder);
        var pitching = Ordered(lines.Where(l => Pitches(l) && !Bats(l)), PitchingOrder);

        return
        [
            new BoxScoreView("batting", "Batting", batting, "H", Bats, (l, k) => Grouped(l, k, 0)),
            new BoxScoreView("pitching", "Pitching", pitching, "IP", Pitches, (l, k) => Grouped(l, k, 1)),
        ];
    }

    /// <summary>One table under every column: a sport read whole (NBA), or one with no groups to read by.</summary>
    private static BoxScoreView Everyone(IReadOnlyList<BoxScoreLine> lines, string? sport)
    {
        var basketball = string.Equals(sport, "nba", StringComparison.OrdinalIgnoreCase);
        var columns = Ordered(lines, basketball ? BasketballOrder : []);
        var headline = basketball && columns.Contains("PTS") ? "PTS" : null;

        return new BoxScoreView("all", "All players", columns, headline, _ => true, Plain);
    }

    /// <summary>Every key on these lines, the known order first and the rest by how often they were reported.</summary>
    private static List<string> Ordered(IEnumerable<BoxScoreLine> lines, string[] order)
    {
        var counts = lines
            .SelectMany(l => l.Stats.Keys)
            .GroupBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        return counts.Keys
            .OrderBy(k => Array.FindIndex(order, o => string.Equals(o, Segment(k), StringComparison.OrdinalIgnoreCase)) is var i and >= 0 ? i : int.MaxValue)
            .ThenByDescending(k => counts[k])
            .ThenBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string? Plain(BoxScoreLine line, string key) => line.Stats.GetValueOrDefault(key);

    /// <summary>The key as stored bare, else the group-qualified copy at this group's position on the line.</summary>
    private static string? Grouped(BoxScoreLine line, string key, int position)
    {
        if (line.Stats.TryGetValue(key, out var bare))
            return bare;

        var qualified = line.Stats.Keys
            .Where(k => k.Contains('.') && string.Equals(Segment(k), key, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)
            .ToList();

        return qualified.Count == 0 ? null : line.Stats[qualified[Math.Min(position, qualified.Count - 1)]];
    }

    private static string Segment(string key)
    {
        var dot = key.LastIndexOf('.');
        return dot < 0 ? key : key[(dot + 1)..];
    }

    /// <summary>
    /// A cell's value as a number to rank or sort by: its leading figure ("23/35" is 23, "6.2" is 6.2,
    /// "+7" is 7); null when it starts with none ("—", "--"). Only ever an order, never shown.
    /// </summary>
    public static double? Number(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var s = value.Trim();
        var end = 0;
        if (end < s.Length && (s[end] == '-' || s[end] == '+'))
            end++;
        var digits = end;
        while (end < s.Length && (char.IsDigit(s[end]) || s[end] == '.'))
            end++;

        if (end == digits)
            return null;

        return double.TryParse(s[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;
    }
}
