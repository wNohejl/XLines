using XLines.Core.Entities;
using XLines.Data;

namespace XLines.Tests.Support;

/// <summary>Games in a sport of their own, between the same two sides, so a test on the shared database can ask after only its own.</summary>
public sealed record TestGames(Sport Sport, Team Home, Team Away, Game[] Games)
{
    /// <summary>Adds each game given (its start, status and score), saved one at a time so the ids run in that order.</summary>
    public static async Task<TestGames> AddAsync(
        XLinesDbContext db, IEnumerable<Game> games, string? homeName = null, string? awayName = null)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var sport = new Sport { Key = $"tg-{suffix}", Name = "TEST" };
        var home = new Team { Sport = sport, Name = homeName ?? $"Home {suffix}", Abbrev = "HOM" };
        var away = new Team { Sport = sport, Name = awayName ?? $"Away {suffix}", Abbrev = "AWY" };
        var rows = games.ToArray();

        foreach (var game in rows)
        {
            (game.Sport, game.HomeTeam, game.AwayTeam, game.SeasonYear) = (sport, home, away, 2026);
            db.Games.Add(game);
            await db.SaveChangesAsync();
        }

        return new TestGames(sport, home, away, rows);
    }
}
