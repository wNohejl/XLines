using XLines.Core.Analytics;
using XLines.Core.Contracts;
using XLines.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace XLines.Data.CrossReference;

/// <summary>
/// Finds teams, players and games by what a person would type. One place for it, so the command
/// palette, the journal's game picker and the board's team filter agree on what "mets" matches.
///
/// <para>
/// Every word must match, in any of the fields a word could mean — "mets braves" is the matchup,
/// "judge nyy" the player on that team. Typed <c>%</c> and <c>_</c> are characters to find, not
/// wildcards. Only enabled sports are searched: a league the desk hides from its pickers should
/// not come back through the search.
/// </para>
/// </summary>
public class SearchService(XLinesDbContext db, IDataTier? tier = null, TimeProvider? clock = null)
{
    private IDataTier Tier { get; } = tier ?? FullDataTier.Instance;

    /// <summary>The one clock this reader reads; the system's unless a host or test passes another.</summary>
    private TimeProvider Clock { get; } = clock ?? TimeProvider.System;

    public async Task<IReadOnlyList<Team>> TeamsAsync(string text, int take = 6, CancellationToken ct = default)
    {
        var query = db.Teams.AsNoTracking().Include(t => t.Sport).Where(t => t.Sport!.Enabled);

        foreach (var pattern in Patterns(text))
            query = query.Where(t => EF.Functions.ILike(t.Name, pattern, Escape) || EF.Functions.ILike(t.Abbrev, pattern, Escape));

        return await query.OrderBy(t => t.Name).Take(take).ToListAsync(ct);
    }

    /// <summary>
    /// Players by name, or name and team. Ones who have actually played lead: ESPN leaves a
    /// long tail of rostered names with no stat line, and "smith" should find a starter first.
    /// </summary>
    public async Task<IReadOnlyList<Player>> PlayersAsync(string text, int take = 6, CancellationToken ct = default)
    {
        var query = db.Players.AsNoTracking()
            .Include(p => p.Team).Include(p => p.Sport)
            .Where(p => p.Sport!.Enabled)
            // A club is not a person: the old "Team" pseudo-player is not a result.
            .Where(p => p.FullName.ToLower() != PlayerNames.Placeholder);

        foreach (var pattern in Patterns(text))
            query = query.Where(p => EF.Functions.ILike(p.FullName, pattern, Escape)
                                     || (p.Team != null && (EF.Functions.ILike(p.Team.Name, pattern, Escape)
                                                            || EF.Functions.ILike(p.Team.Abbrev, pattern, Escape))));

        // Counted over the lines this reader may see (ADR 0024): an order is still a reading of
        // the box scores, so a visitor's is by name until a displayable source writes them.
        var lines = db.PlayerGameStats.FromVisible(await db.VisibleSourceIdsAsync(Tier, ct));

        return await query
            .OrderByDescending(p => lines.Count(s => s.PlayerId == p.Id))
            .ThenBy(p => p.FullName)
            .Take(take)
            .ToListAsync(ct);
    }

    /// <summary>
    /// Games whose teams match every word, across a season's reach — two hundred days back, a
    /// month ahead — nearest to now first: the game being looked for is usually today's, and the
    /// one being logged late usually last week's. With <paramref name="fromToday"/>, today's and the games
    /// still to come first, soonest first, then back through the season, newest first: the wager
    /// window's game search. The game a bet is logged on is nearly always this week's, and it
    /// used to sit beneath every game of the week before it.
    /// </summary>
    public async Task<IReadOnlyList<Game>> GamesAsync(string text, int take = 20, bool fromToday = false, CancellationToken ct = default)
    {
        var patterns = Patterns(text).ToList();
        if (patterns.Count == 0)
            return [];

        var now = Clock.GetUtcNow();
        var query = db.Games.AsNoTracking()
            .Include(g => g.HomeTeam).Include(g => g.AwayTeam).Include(g => g.Sport)
            .Where(g => g.Sport!.Enabled
                        && g.StartsAt >= now.AddDays(-200)
                        && g.StartsAt <= now.AddDays(30));

        foreach (var pattern in patterns)
        {
            query = query.Where(g =>
                EF.Functions.ILike(g.HomeTeam!.Name, pattern, Escape)
                || EF.Functions.ILike(g.AwayTeam!.Name, pattern, Escape)
                || EF.Functions.ILike(g.HomeTeam!.Abbrev, pattern, Escape)
                || EF.Functions.ILike(g.AwayTeam!.Abbrev, pattern, Escape));
        }

        // A team's whole reach is under two hundred games, so the nearest-first order is taken in
        // memory rather than asked of the database as an interval expression.
        var found = await query.OrderByDescending(g => g.StartsAt).Take(200).ToListAsync(ct);

        // ESPN's state of play and MLB's probables are columns, blanked for a visitor (ADR 0024).
        foreach (var g in found)
            g.ForTier(Tier);

        if (fromToday)
        {
            var today = LeagueClock.StartOf(LeagueClock.Today(Clock));

            return found.Where(g => g.StartsAt >= today).OrderBy(g => g.StartsAt)
                .Concat(found.Where(g => g.StartsAt < today))
                .Take(take)
                .ToList();
        }

        return found.OrderBy(g => (g.StartsAt - now).Duration()).Take(take).ToList();
    }

    /// <summary>
    /// The same rule in memory, for a list already loaded: every word appears in at least one of
    /// the fields. The Board filters its slate this way rather than asking the database again.
    /// </summary>
    public static bool MatchesAllWords(string text, params string?[] fields)
        => text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .All(word => fields.Any(f => f is not null && f.Contains(word, StringComparison.OrdinalIgnoreCase)));

    private const string Escape = @"\";

    /// <summary>One contains-pattern per word, with LIKE's own characters escaped.</summary>
    public static IEnumerable<string> Patterns(string text)
        => text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(w => $"%{w.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_")}%");
}
