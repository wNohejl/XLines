namespace XLines.Core.Analytics;

/// <summary>Where a club sits in its league: the conference (or league) and the division in it.</summary>
public sealed record Placement(string Conference, string Division);

/// <summary>
/// Which conference and division each club plays in, per sport.
///
/// <para>
/// The Team entity carries neither, and neither provider's schedule feed states them, so this is
/// the one place that knows the shape of the leagues — static, like <see cref="SeasonCalendar"/>,
/// because a realignment is a rare, deliberate event (the NFL's last was 2002) and a column that
/// had to be back-filled from a feed would be one more thing to go stale without saying so.
/// </para>
///
/// <para>
/// Clubs are keyed by the abbreviation the database stores, which is ESPN's (GS, NO, NY, SA,
/// UTAH for the NBA; WSH and ATH elsewhere), with the full name beside it as the fallback: a
/// provider that spells the abbreviation another way (an older "OAK", say) still lands on the
/// club through an alias or its name, and a club that matches neither is left out of the
/// standings rather than guessed into a division.
/// </para>
/// </summary>
public static class LeagueAlignment
{
    private sealed record Club(string Abbrev, string Name, string Conference, string Division);

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<Club>> Leagues =
        new Dictionary<string, IReadOnlyList<Club>>(StringComparer.OrdinalIgnoreCase)
        {
            ["nfl"] = Build("AFC", "NFC",
            [
                ("AFC East", [("BUF", "Buffalo Bills"), ("MIA", "Miami Dolphins"), ("NE", "New England Patriots"), ("NYJ", "New York Jets")]),
                ("AFC North", [("BAL", "Baltimore Ravens"), ("CIN", "Cincinnati Bengals"), ("CLE", "Cleveland Browns"), ("PIT", "Pittsburgh Steelers")]),
                ("AFC South", [("HOU", "Houston Texans"), ("IND", "Indianapolis Colts"), ("JAX", "Jacksonville Jaguars"), ("TEN", "Tennessee Titans")]),
                ("AFC West", [("DEN", "Denver Broncos"), ("KC", "Kansas City Chiefs"), ("LV", "Las Vegas Raiders"), ("LAC", "Los Angeles Chargers")]),
                ("NFC East", [("DAL", "Dallas Cowboys"), ("NYG", "New York Giants"), ("PHI", "Philadelphia Eagles"), ("WSH", "Washington Commanders")]),
                ("NFC North", [("CHI", "Chicago Bears"), ("DET", "Detroit Lions"), ("GB", "Green Bay Packers"), ("MIN", "Minnesota Vikings")]),
                ("NFC South", [("ATL", "Atlanta Falcons"), ("CAR", "Carolina Panthers"), ("NO", "New Orleans Saints"), ("TB", "Tampa Bay Buccaneers")]),
                ("NFC West", [("ARI", "Arizona Cardinals"), ("LAR", "Los Angeles Rams"), ("SF", "San Francisco 49ers"), ("SEA", "Seattle Seahawks")])
            ]),

            ["nba"] = Build("Eastern", "Western",
            [
                ("Atlantic", [("BOS", "Boston Celtics"), ("BKN", "Brooklyn Nets"), ("NY", "New York Knicks"), ("PHI", "Philadelphia 76ers"), ("TOR", "Toronto Raptors")]),
                ("Central", [("CHI", "Chicago Bulls"), ("CLE", "Cleveland Cavaliers"), ("DET", "Detroit Pistons"), ("IND", "Indiana Pacers"), ("MIL", "Milwaukee Bucks")]),
                ("Southeast", [("ATL", "Atlanta Hawks"), ("CHA", "Charlotte Hornets"), ("MIA", "Miami Heat"), ("ORL", "Orlando Magic"), ("WSH", "Washington Wizards")]),
                ("Northwest", [("DEN", "Denver Nuggets"), ("MIN", "Minnesota Timberwolves"), ("OKC", "Oklahoma City Thunder"), ("POR", "Portland Trail Blazers"), ("UTAH", "Utah Jazz")]),
                ("Pacific", [("GS", "Golden State Warriors"), ("LAC", "LA Clippers"), ("LAL", "Los Angeles Lakers"), ("PHX", "Phoenix Suns"), ("SAC", "Sacramento Kings")]),
                ("Southwest", [("DAL", "Dallas Mavericks"), ("HOU", "Houston Rockets"), ("MEM", "Memphis Grizzlies"), ("NO", "New Orleans Pelicans"), ("SA", "San Antonio Spurs")])
            ]),

            ["mlb"] = Build("American League", "National League",
            [
                ("AL East", [("BAL", "Baltimore Orioles"), ("BOS", "Boston Red Sox"), ("NYY", "New York Yankees"), ("TB", "Tampa Bay Rays"), ("TOR", "Toronto Blue Jays")]),
                ("AL Central", [("CHW", "Chicago White Sox"), ("CLE", "Cleveland Guardians"), ("DET", "Detroit Tigers"), ("KC", "Kansas City Royals"), ("MIN", "Minnesota Twins")]),
                ("AL West", [("ATH", "Athletics"), ("HOU", "Houston Astros"), ("LAA", "Los Angeles Angels"), ("SEA", "Seattle Mariners"), ("TEX", "Texas Rangers")]),
                ("NL East", [("ATL", "Atlanta Braves"), ("MIA", "Miami Marlins"), ("NYM", "New York Mets"), ("PHI", "Philadelphia Phillies"), ("WSH", "Washington Nationals")]),
                ("NL Central", [("CHC", "Chicago Cubs"), ("CIN", "Cincinnati Reds"), ("MIL", "Milwaukee Brewers"), ("PIT", "Pittsburgh Pirates"), ("STL", "St. Louis Cardinals")]),
                ("NL West", [("ARI", "Arizona Diamondbacks"), ("COL", "Colorado Rockies"), ("LAD", "Los Angeles Dodgers"), ("SD", "San Diego Padres"), ("SF", "San Francisco Giants")])
            ])
        };

    /// <summary>
    /// Other spellings of an abbreviation that providers use, to the one stored. Small on
    /// purpose: the name is the fallback for anything not here.
    /// </summary>
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["nba:GSW"] = "GS",
        ["nba:NOP"] = "NO",
        ["nba:NYK"] = "NY",
        ["nba:SAS"] = "SA",
        ["nba:UTA"] = "UTAH",
        ["nba:WAS"] = "WSH",
        ["nba:BRK"] = "BKN",
        ["nba:PHO"] = "PHX",
        ["nfl:WAS"] = "WSH",
        ["nfl:JAC"] = "JAX",
        ["nfl:LA"] = "LAR",
        ["nfl:OAK"] = "LV",
        ["mlb:WAS"] = "WSH",
        ["mlb:CWS"] = "CHW",
        ["mlb:AZ"] = "ARI",
        ["mlb:OAK"] = "ATH",
        ["mlb:KCR"] = "KC",
        ["mlb:SDP"] = "SD",
        ["mlb:SFG"] = "SF",
        ["mlb:TBR"] = "TB"
    };

    /// <summary>The first half of the divisions belong to the first conference, the rest to the second.</summary>
    private static IReadOnlyList<Club> Build(
        string first, string second,
        (string Division, (string Abbrev, string Name)[] Clubs)[] divisions)
        => [.. divisions.SelectMany((d, i) => d.Clubs.Select(c =>
            new Club(c.Abbrev, c.Name, i < divisions.Length / 2 ? first : second, d.Division)))];

    /// <summary>Whether the league has a conference and division structure to read standings against.</summary>
    public static bool Covers(string sportKey) => Leagues.ContainsKey(sportKey);

    /// <summary>The leagues with standings, in the order the desk lists them.</summary>
    public static IReadOnlyList<string> Sports { get; } = ["nfl", "nba", "mlb"];

    /// <summary>The conferences of a league in the order they read, e.g. AFC then NFC.</summary>
    public static IReadOnlyList<string> Conferences(string sportKey)
        => Leagues.TryGetValue(sportKey, out var clubs)
            ? [.. clubs.Select(c => c.Conference).Distinct()]
            : [];

    /// <summary>A conference's divisions in the order they read.</summary>
    public static IReadOnlyList<string> Divisions(string sportKey, string conference)
        => Leagues.TryGetValue(sportKey, out var clubs)
            ? [.. clubs.Where(c => c.Conference == conference).Select(c => c.Division).Distinct()]
            : [];

    /// <summary>The abbreviations of one division's clubs, as stored.</summary>
    public static IReadOnlyList<string> Members(string sportKey, string division)
        => Leagues.TryGetValue(sportKey, out var clubs)
            ? [.. clubs.Where(c => c.Division == division).Select(c => c.Abbrev)]
            : [];

    /// <summary>Every club in a league, as (abbreviation, name).</summary>
    public static IReadOnlyList<(string Abbrev, string Name)> Clubs(string sportKey)
        => Leagues.TryGetValue(sportKey, out var clubs)
            ? [.. clubs.Select(c => (c.Abbrev, c.Name))]
            : [];

    /// <summary>
    /// Where a club plays: by its abbreviation, or an alias of it, and failing that by its full
    /// name. Null for a club the league does not have — never a guess.
    /// </summary>
    public static Placement? Of(string sportKey, string? abbrev, string? name = null)
    {
        if (!Leagues.TryGetValue(sportKey, out var clubs))
            return null;

        var code = abbrev ?? string.Empty;
        if (Aliases.TryGetValue($"{sportKey}:{code}", out var stored))
            code = stored;

        var club = clubs.FirstOrDefault(c => c.Abbrev.Equals(code, StringComparison.OrdinalIgnoreCase))
                   ?? (string.IsNullOrWhiteSpace(name)
                       ? null
                       : clubs.FirstOrDefault(c => c.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)));

        return club is null ? null : new Placement(club.Conference, club.Division);
    }
}
