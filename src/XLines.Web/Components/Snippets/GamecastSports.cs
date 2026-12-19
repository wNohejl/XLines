namespace XLines.Web.Components.Snippets;

/// <summary>
/// Which leagues the Gamecast follows, and which shape of game each is: one place, so the window's
/// gates — whether it is offered, whether it loads, appends and holds the feed's interest, what it
/// says it covers — cannot come to disagree, and so the football and basketball parts are chosen
/// by the game's shape rather than by comparing a key in each.
///
/// <para>
/// Football is played in drives on a field (the field, its status strip, the drive chart and the
/// drive log); basketball in possessions too short to draw one by one, so its game is a shot chart
/// and the scoring margin over time (CourtGraphic, GameFlow). Everything else — the title, the
/// clock, the line score, the play log, the swings, the probability, the box score — is shared.
/// </para>
/// </summary>
public static class GamecastSports
{
    public const string Nfl = "nfl";
    public const string Nba = "nba";

    /// <summary>What the window says for a game of any other league.</summary>
    public const string CoversSentence = "The gamecast covers NFL and NBA games.";

    /// <summary>Whether the Gamecast follows this league: the NFL and the NBA, the two whose plays the feed writes.</summary>
    public static bool Covers(string? sport) => sport is Nfl or Nba;

    /// <summary>A game in drives on a field: the NFL, and college football where a part is shared with it.</summary>
    public static bool IsFootball(string? sport) => sport is Nfl or "ncaaf";

    /// <summary>A game of shots on a court.</summary>
    public static bool IsBasketball(string? sport) => sport is Nba;

    /// <summary>
    /// The game's shape, picked once: basketball's for a game of shots on a court, football's for
    /// every other. A league the Gamecast does not cover gets football's, as every part chosen by
    /// shape gave it before the shape was one thing — the icon a key shows for it, the words an empty
    /// log says — and the window itself says <see cref="CoversSentence"/> for it instead of drawing one.
    /// </summary>
    public static GamecastShape ShapeOf(string? sport) => IsBasketball(sport) ? GamecastShape.Basketball : GamecastShape.Football;

    /// <summary>The key's icon, the shape's (<see cref="GamecastShape.Icon"/>).</summary>
    public static string Icon(string? sport) => ShapeOf(sport).Icon;
}
