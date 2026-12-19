using XLines.Core.Entities;
using XLines.Web.Components.Snippets;

namespace XLines.Web.Services;

/// <summary>
/// When a game offers its Gamecast: one rule for every place a game is named — the Board's row,
/// the Game window's key, the Team window's game log, the Journal's row, the wager window and the
/// palette (architecture review 2026-12-09 §2.5). The Board offered it only while a game was live,
/// the Game window for live and final, and the rest never, so the window was hard to find.
///
/// <para>
/// Offered for a game of a league the Gamecast follows (<see cref="GamecastSports.Covers"/>: the NFL
/// and the NBA) once it has started: live, or final, since its plays stay stored. It asks only the
/// game's league and status, so it costs no query; a final the feed never followed opens onto the
/// Gamecast's own empty state. Not before kick-off — there is nothing to follow — and not for a
/// postponed game, which was never played.
/// </para>
/// </summary>
public static class GamecastOffer
{
    /// <summary>Whether a game of this league, in this state, offers its Gamecast.</summary>
    public static bool Offered(string? sportKey, GameStatus status)
        => GamecastSports.Covers(sportKey) && status is GameStatus.Live or GameStatus.Final;

    /// <summary>Whether this game offers its Gamecast: <see cref="Offered(string?, GameStatus)"/> on its league and status.</summary>
    public static bool Offered(Game game) => Offered(game.Sport?.Key, game.Status);

    /// <summary>The words a key or a menu item opening it carries beside "Gamecast".</summary>
    public const string Description = "Follow this game play by play";
}
