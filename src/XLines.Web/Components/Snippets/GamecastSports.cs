using XLines.Desk;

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
    /// The key's icon: football's ball, and for basketball the scoreboard — the Desk carries no
    /// basketball glyph, and the board is true of any game followed play by play.
    /// </summary>
    public static string Icon(string? sport) => IsBasketball(sport) ? DeskIcons.Scoreboard : DeskIcons.SportsFootball;
}
