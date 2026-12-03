using System.Globalization;
using XLines.Data.CrossReference;

namespace XLines.Web.Components.Panels;

/// <summary>
/// A club's leaders in the stats its sport is read by, from the season's roster form already
/// loaded for the Team window — a pure function of those rows, so it is tested without a
/// database.
///
/// <para>
/// The columns are the sport's headline measures rather than whatever <see cref="StatColumns"/>
/// ranks first: its order is right for a table of everyone, but as a list of leaders it would
/// name the passing leader three times (yards, touchdowns, interceptions) and never a rusher.
/// A sport with no list here falls back to the columns' own order, one leader per group.
/// </para>
/// </summary>
public static class TeamLeaders
{
    /// <summary>One leader: the stat's name, who leads it, and the figure as it reads.</summary>
    public sealed record Leader(string Label, PlayerForm Player, string Value, string? Unit = null);

    /// <summary>
    /// A headline stat. <paramref name="Keys"/> are the keys it may be filed under, first found
    /// wins; <paramref name="Eligible"/> keeps a pitcher's hits allowed out of the hits leaders.
    /// </summary>
    private sealed record Stat(string Label, string[] Keys, bool PerGame = false, Func<PlayerForm, bool>? Eligible = null);

    private static readonly Dictionary<string, Stat[]> Headlines = new(StringComparer.OrdinalIgnoreCase)
    {
        ["nfl"] =
        [
            new("Passing yards", ["passing.YDS"]),
            new("Rushing yards", ["rushing.YDS"]),
            new("Receiving yards", ["receiving.YDS"]),
            new("Tackles", ["TOT", "defensive.TOT"]),
            new("Sacks", ["defensive.SACKS", "SACKS"])
        ],

        ["nba"] =
        [
            new("Points", ["PTS"], PerGame: true),
            new("Rebounds", ["REB"], PerGame: true),
            new("Assists", ["AST"], PerGame: true),
            new("Steals", ["STL"], PerGame: true),
            new("Blocks", ["BLK"], PerGame: true)
        ],

        ["mlb"] =
        [
            new("Home runs", ["HR"], Eligible: IsBatter),
            new("RBI", ["RBI"], Eligible: IsBatter),
            new("Hits", ["H"], Eligible: IsBatter),
            new("Strikeouts", ["K"], Eligible: p => !IsBatter(p))
        ]
    };

    /// <summary>A baseball line with innings pitched on it is a pitcher's: its H, R and HR are what he allowed.</summary>
    private static bool IsBatter(PlayerForm p) => !p.Totals.ContainsKey("IP");

    /// <summary>At most this many leaders: a card, not a stat sheet.</summary>
    public const int Most = 5;

    public static IReadOnlyList<Leader> Of(string? sportKey, IReadOnlyList<PlayerForm> roster)
    {
        // The old ESPN "Team" pseudo-player is no one's best game.
        var people = roster.Where(p => !PlayerNames.IsPlaceholder(p.Name)).ToList();

        if (people.Count == 0 || sportKey is null)
            return [];

        var stats = Headlines.TryGetValue(sportKey, out var known) ? known : Derived(people);

        // A per-game leader needs a sample: a bench player's one 30-point night is not the club's
        // scoring leader. Two fifths of the most games anyone played, and at least one.
        var minGames = Math.Max(1, (int)Math.Ceiling(people.Max(p => p.Appearances) * 0.4));

        var leaders = new List<Leader>();

        foreach (var stat in stats)
        {
            var key = stat.Keys.FirstOrDefault(k => people.Any(p => p.Totals.ContainsKey(k)));
            if (key is null)
                continue;

            var pool = people.Where(p => p.Totals.ContainsKey(key) && (stat.Eligible?.Invoke(p) ?? true));

            if (stat.PerGame)
                pool = pool.Where(p => p.Appearances >= minGames);

            var ranked = pool
                .Select(p => (Player: p, Figure: stat.PerGame ? p.PerGame(key) : p.Total(key)))
                .Where(x => x.Figure is > 0)
                .OrderByDescending(x => x.Figure)
                .ThenByDescending(x => x.Player.Appearances)
                .ThenBy(x => x.Player.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (ranked.Count > 0)
                leaders.Add(new Leader(stat.Label, ranked[0].Player, Format(ranked[0].Figure!.Value, stat.PerGame),
                    stat.PerGame ? "per game" : null));
        }

        return [.. leaders.Take(Most)];
    }

    /// <summary>
    /// For a sport with no headline list: the columns <see cref="StatColumns"/> would show, a
    /// counting stat each and one per group, so the card does not name one passer three times.
    /// </summary>
    private static Stat[] Derived(IReadOnlyList<PlayerForm> people)
    {
        var columns = StatColumns.Pick(people.Select(p => (IEnumerable<string>)p.Totals.Keys), 24);

        var seen = new HashSet<string?>();

        return [.. columns
            .Where(k => people.Any(p => p.Totals.ContainsKey(k) && p.IsCounting(k)))
            .Where(k => StatColumns.GroupOf(k) is not { } group || seen.Add(group))
            .Take(Most)
            .Select(k => new Stat(StatLabels.StatLabel(k), [k]))];
    }

    /// <summary>Whole numbers as such, a fractional total (half sacks) to one place, a per-game rate to one place.</summary>
    private static string Format(double value, bool perGame)
        => !perGame && Math.Abs(value % 1) < 1e-9
            ? value.ToString("N0", CultureInfo.InvariantCulture)
            : value.ToString("0.0", CultureInfo.InvariantCulture);
}
