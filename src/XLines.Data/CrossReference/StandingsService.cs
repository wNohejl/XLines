using XLines.Core.Analytics;
using XLines.Core.Contracts;
using XLines.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace XLines.Data.CrossReference;

/// <summary>
/// The league tables, and a club's place in them.
///
/// <para>
/// Nothing is stored: a standing is the finished regular-season games of one season, tallied
/// every time (<see cref="StandingsMath"/>), for the same reason <see cref="GameLogService"/> is
/// a lookup and not a copy — a table kept beside the games is a second version of the truth that
/// goes stale without saying so. A league's few hundred to few thousand games are cheap to count.
/// </para>
///
/// <para>
/// Only <see cref="GameStatus.Final"/> games with both scores count, and only the regular season:
/// a playoff game is not in a division race, and a preseason one is not in any record. The
/// season is the provider's stamp (<c>SeasonYear</c>), never a rolling count of days. Closing
/// lines are read through the reader's tier (ADR 0024), so a visitor's ATS is graded from a
/// displayable source's lines alone.
/// </para>
/// </summary>
public class StandingsService(XLinesDbContext db, IDataTier? tier = null, TimeProvider? clock = null)
{
    private IDataTier Tier { get; } = tier ?? FullDataTier.Instance;

    /// <summary>The one clock this reader reads; the system's unless a host or test passes another.</summary>
    private TimeProvider Clock { get; } = clock ?? TimeProvider.System;

    /// <summary>How many of a club's coming games the schedule card lists.</summary>
    public const int ScheduleLength = 8;

    /// <summary>
    /// The seasons a league has started, newest first — the positions a season gate offers. A
    /// schedule published ahead of the season is not one yet.
    /// </summary>
    public async Task<IReadOnlyList<int>> SeasonsAsync(string sportKey, CancellationToken ct = default)
    {
        var now = Clock.GetUtcNow();

        return await db.Games
            .Where(g => g.Sport!.Key == sportKey && g.StartsAt <= now)
            .Select(g => g.SeasonYear)
            .Distinct()
            .OrderByDescending(y => y)
            .ToListAsync(ct);
    }

    /// <summary>One league's table for one season, every club in its division.</summary>
    public async Task<LeagueTable> TableAsync(string sportKey, int seasonYear, CancellationToken ct = default)
    {
        var teams = await db.Teams.AsNoTracking()
            .Include(t => t.Sport)
            .Where(t => t.Sport!.Key == sportKey)
            .ToListAsync(ct);

        // A club the league does not know is left out rather than guessed into a division; the
        // games it played still count for the club that is in the table.
        var placed = teams
            .Select(t => (Team: t, Placement: LeagueAlignment.Of(sportKey, t.Abbrev, t.Name)))
            .Where(t => t.Placement is not null)
            .ToDictionary(t => t.Team.Id, t => (t.Team, Placement: t.Placement!));

        var finals = await db.Games.AsNoTracking()
            .Where(g => g.Sport!.Key == sportKey && g.SeasonYear == seasonYear
                        && g.SeasonType == SeasonType.Regular && g.Status == GameStatus.Final
                        && g.HomeScore != null && g.AwayScore != null)
            .Select(g => new { g.Id, g.HomeTeamId, g.AwayTeamId, Home = g.HomeScore!.Value, Away = g.AwayScore!.Value })
            .ToListAsync(ct);

        var closing = await ClosingAsync(sportKey, seasonYear, ct);
        var names = teams.ToDictionary(t => t.Id, t => t.Name);

        var games = finals.Select(g =>
        {
            closing.TryGetValue(g.Id, out var lines);

            return new FinishedGame(
                g.HomeTeamId, g.AwayTeamId, g.Home, g.Away,
                lines?.SpreadFor(names.GetValueOrDefault(g.HomeTeamId)),
                lines?.SpreadFor(names.GetValueOrDefault(g.AwayTeamId)),
                lines?.Total);
        });

        var standings = StandingsMath.Tally(placed.Keys, games).ToDictionary(s => s.TeamId);

        // Ranks are read off ordered fields: the league, each conference, each division.
        var leagueOrder = StandingsMath.Order(standings.Values);
        var leagueRank = leagueOrder.Select((s, i) => (s.TeamId, Rank: i + 1)).ToDictionary(x => x.TeamId, x => x.Rank);

        var rows = new Dictionary<int, StandingRow>();
        var conferences = new List<ConferenceTable>();

        foreach (var conference in LeagueAlignment.Conferences(sportKey))
        {
            var inConference = StandingsMath.Order(
                standings.Values.Where(s => placed[s.TeamId].Placement.Conference == conference));
            var conferenceRank = inConference.Select((s, i) => (s.TeamId, Rank: i + 1)).ToDictionary(x => x.TeamId, x => x.Rank);

            var divisions = new List<DivisionTable>();

            foreach (var division in LeagueAlignment.Divisions(sportKey, conference))
            {
                var ordered = StandingsMath.Order(
                    standings.Values.Where(s => placed[s.TeamId].Placement.Division == division));

                var divisionRows = ordered.Select((s, i) => new StandingRow(
                    placed[s.TeamId].Team, s, conference, division,
                    DivisionRank: i + 1,
                    ConferenceRank: conferenceRank[s.TeamId],
                    LeagueRank: leagueRank[s.TeamId],
                    GamesBack: StandingsMath.GamesBack(ordered[0], s))).ToList();

                foreach (var row in divisionRows)
                    rows[row.Team.Id] = row;

                divisions.Add(new DivisionTable(division, divisionRows));
            }

            conferences.Add(new ConferenceTable(conference, divisions));
        }

        return new LeagueTable(sportKey, seasonYear, conferences, [.. rows.Values.OrderBy(r => r.LeagueRank)]);
    }

    /// <summary>
    /// A club's overview for one season: where it stands, how its scoring ranks in the league,
    /// the games it has left and the players the injury report holds out.
    /// </summary>
    public async Task<TeamOverview> OverviewAsync(int teamId, int seasonYear, CancellationToken ct = default)
    {
        var now = Clock.GetUtcNow();

        var team = await db.Teams.AsNoTracking().Include(t => t.Sport)
            .FirstOrDefaultAsync(t => t.Id == teamId, ct);

        var sportKey = team?.Sport?.Key;

        LeagueTable? table = null;

        if (sportKey is not null && LeagueAlignment.Covers(sportKey))
            table = await TableAsync(sportKey, seasonYear, ct);

        var schedule = await ScheduleAsync(teamId, seasonYear, now, ct);
        var injuries = await InjuriesAsync(teamId, now, ct);

        return new TeamOverview(table, table?.For(teamId), schedule, injuries);
    }

    /// <summary>The club's games still to play this season, soonest first, each with the spread and total where priced.</summary>
    private async Task<IReadOnlyList<ScheduledGame>> ScheduleAsync(
        int teamId, int seasonYear, DateTimeOffset now, CancellationToken ct)
    {
        var games = await db.Games.AsNoTracking()
            .Include(g => g.Sport).Include(g => g.HomeTeam).Include(g => g.AwayTeam)
            .Where(g => (g.HomeTeamId == teamId || g.AwayTeamId == teamId)
                        && g.SeasonYear == seasonYear
                        && g.Status == GameStatus.Scheduled && g.StartsAt >= now.AddHours(-6))
            .OrderBy(g => g.StartsAt)
            .Take(ScheduleLength)
            .ToListAsync(ct);

        if (games.Count == 0)
            return [];

        var ids = games.Select(g => g.Id).ToList();
        var teamName = games.Select(g => g.HomeTeamId == teamId ? g.HomeTeam?.Name : g.AwayTeam?.Name).FirstOrDefault(n => n is not null);

        // The current price is each book's latest quote: scans keep history, and the number a
        // book hung an hour ago is not the number it hangs now. The spread is the club's own.
        var quotes = await db.OddsSnapshots.FromVisible(await db.VisibleSourceIdsAsync(Tier, ct))
            .Where(s => ids.Contains(s.GameId) && s.Line != null
                        && ((s.Market == Markets.Spread && s.Outcome == teamName) || s.Market == Markets.Total))
            .Select(s => new { s.GameId, s.Market, s.Book, s.Outcome, Line = s.Line!.Value, s.CapturedAt })
            .AsNoTracking()
            .ToListAsync(ct);

        decimal? Current(int gameId, string market)
        {
            var latest = quotes
                .Where(q => q.GameId == gameId && q.Market == market)
                .GroupBy(q => (q.Book, q.Outcome))
                .Select(g => g.OrderByDescending(q => q.CapturedAt).First().Line)
                .ToList();

            return latest.Count == 0 ? null : Median(latest);
        }

        return [.. games.Select(g =>
        {
            var home = g.HomeTeamId == teamId;

            return new ScheduledGame(
                g.Id, g.StartsAt, home,
                (home ? g.AwayTeam?.Name : g.HomeTeam?.Name) ?? "—",
                home ? g.AwayTeam?.Abbrev : g.HomeTeam?.Abbrev,
                g.Sport?.Key ?? string.Empty,
                Current(g.Id, Markets.Spread),
                Current(g.Id, Markets.Total));
        })];
    }

    /// <summary>
    /// One club's injury report as it stands now: what the Team window's Injury report card lists
    /// (<see cref="OverviewAsync"/>), read on its own for the Gamecast's card, which wants the report
    /// and none of the table, schedule or prices an overview reads with it.
    /// </summary>
    public Task<IReadOnlyList<InjuredPlayer>> InjuriesAsync(int teamId, CancellationToken ct = default)
        => InjuriesAsync(teamId, Clock.GetUtcNow(), ct);

    /// <summary>
    /// The club's players whose injury status still holds (<see cref="Player.InjuryStatusHolds"/>):
    /// a report older than its life is not a report, and a player back in the lineup is not out.
    /// The "Team" row an old ESPN box score left behind is no one's injury.
    /// </summary>
    private async Task<IReadOnlyList<InjuredPlayer>> InjuriesAsync(int teamId, DateTimeOffset now, CancellationToken ct)
    {
        // The injury report is ESPN's (ADR 0024): a visitor is shown none, as the board reads none.
        if (!Tier.CanSeePersonalUseSources)
            return [];

        var since = now - Player.InjuryStatusLife;

        var players = await db.Players.AsNoTracking()
            .Where(p => p.TeamId == teamId && p.InjuryStatus != null && p.InjuryUpdatedAt >= since)
            .OrderBy(p => p.FullName)
            .Select(p => new { p.Id, p.FullName, p.Position, p.InjuryStatus, p.InjuryNote, p.InjuryUpdatedAt })
            .ToListAsync(ct);

        return [.. players
            // "Active" is the feed saying a player is not on the report, with a news blurb: it is
            // no injury, and listing it buried the questionable and the out among the healthy.
            .Where(p => !PlayerNames.IsPlaceholder(p.FullName) && Player.InjuryStatusHolds(p.InjuryUpdatedAt, now)
                        && !string.Equals(p.InjuryStatus, "Active", StringComparison.OrdinalIgnoreCase))
            .Select(p => new InjuredPlayer(p.Id, p.FullName, p.Position, p.InjuryStatus!, p.InjuryNote, p.InjuryUpdatedAt))];
    }

    /// <summary>
    /// The consensus closing spread (per side, under the side's name) and total of each finished
    /// game of the season. A book market outranks a stats provider's reference line, per game
    /// and never mixed, as <see cref="GameLogService"/> reads them.
    /// </summary>
    private async Task<Dictionary<int, ClosingNumbers>> ClosingAsync(string sportKey, int seasonYear, CancellationToken ct)
    {
        var all = await db.ClosingLines.FromVisible(await db.VisibleSourceIdsAsync(Tier, ct))
            .Where(c => c.Game!.Sport!.Key == sportKey && c.Game.SeasonYear == seasonYear
                        && c.Game.SeasonType == SeasonType.Regular && c.Game.Status == GameStatus.Final
                        && c.Line != null
                        && (c.Market == Markets.Spread || c.Market == Markets.Total))
            .Select(c => new { c.GameId, c.Market, c.Outcome, Line = c.Line!.Value, Kind = c.Source!.Kind })
            .AsNoTracking()
            .ToListAsync(ct);

        return all
            .GroupBy(c => c.GameId)
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var rows = g.Any(c => c.Kind == SourceKind.Odds) ? g.Where(c => c.Kind == SourceKind.Odds).ToList() : g.ToList();

                    var totals = rows.Where(c => c.Market == Markets.Total).Select(c => c.Line).ToList();

                    return new ClosingNumbers(
                        rows.Where(c => c.Market == Markets.Spread)
                            .GroupBy(c => c.Outcome, StringComparer.OrdinalIgnoreCase)
                            .ToDictionary(s => s.Key, s => Median(s.Select(x => x.Line).ToList()), StringComparer.OrdinalIgnoreCase),
                        totals.Count > 0 ? Median(totals) : null);
                });
    }

    private static decimal Median(List<decimal> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        var mid = sorted.Count / 2;

        return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2m;
    }

    private sealed record ClosingNumbers(Dictionary<string, decimal> Spreads, decimal? Total)
    {
        public decimal? SpreadFor(string? teamName)
            => teamName is not null && Spreads.TryGetValue(teamName, out var line) ? line : null;
    }
}

/// <summary>Which player names are not people.</summary>
public static class PlayerNames
{
    /// <summary>
    /// ESPN's NFL box scores once carried a pseudo-player literally named "Team" for the team's own
    /// totals; ingestion no longer makes one (<c>EspnStatsAdapter</c>), but the rows it left are
    /// still in older databases. A read-side test, so no migration has to delete them, and one
    /// that every list of people applies the same way.
    /// </summary>
    public static bool IsPlaceholder(string? fullName)
        => string.Equals(fullName?.Trim(), Placeholder, StringComparison.OrdinalIgnoreCase);

    /// <summary>The placeholder's name, lower case, for a query's <c>ToLower() !=</c> (which EF translates; a culture-aware Equals it does not).</summary>
    public const string Placeholder = "team";
}

/// <summary>One club's season line in a league table, with where it sits in its division, conference and league.</summary>
public sealed record StandingRow(
    Team Team,
    Standing Standing,
    string Conference,
    string Division,
    int DivisionRank,
    int ConferenceRank,
    int LeagueRank,
    double GamesBack);

public sealed record DivisionTable(string Name, IReadOnlyList<StandingRow> Rows);

public sealed record ConferenceTable(string Name, IReadOnlyList<DivisionTable> Divisions);

/// <summary>One league's table for a season.</summary>
public sealed record LeagueTable(
    string SportKey,
    int SeasonYear,
    IReadOnlyList<ConferenceTable> Conferences,
    IReadOnlyList<StandingRow> Rows)
{
    public StandingRow? For(int teamId) => Rows.FirstOrDefault(r => r.Team.Id == teamId);

    /// <summary>Whether any club has played a game: a table before opening day says so rather than listing 0-0s as a result.</summary>
    public bool HasGames => Rows.Any(r => r.Standing.Games > 0);

    /// <summary>
    /// A club's place in words, "2nd in AFC West · 9th in AFC": its division, then its
    /// conference. Null for a club the table does not hold, and before any game is played,
    /// when a rank is only the order the clubs were listed in.
    /// </summary>
    public string? PlacementOf(int teamId)
    {
        if (For(teamId) is not { } row || !HasGames)
            return null;

        return $"{StandingsMath.Ordinal(row.DivisionRank)} in {row.Division} · {StandingsMath.Ordinal(row.ConferenceRank)} in {row.Conference}";
    }

    /// <summary>
    /// A club's per-game scoring and its rank in the league, over the clubs that have played:
    /// for the points scored, the highest is first; for the points allowed, the fewest.
    /// </summary>
    public RankedStat? Scored(int teamId) => RankOf(teamId, s => s.ForPerGame, descending: true);

    public RankedStat? Allowed(int teamId) => RankOf(teamId, s => s.AgainstPerGame, descending: false);

    private RankedStat? RankOf(int teamId, Func<Standing, double?> read, bool descending)
    {
        var field = Rows.Select(r => read(r.Standing)).Where(v => v is not null).Select(v => v!.Value).ToList();

        return For(teamId) is { } row && read(row.Standing) is { } value
            ? new RankedStat(value, StandingsMath.Rank(field, value, descending), field.Count)
            : null;
    }
}

/// <summary>A value and where it ranks among the clubs that have one.</summary>
public sealed record RankedStat(double Value, int Rank, int Of);

/// <summary>What the Team window's overview cards read.</summary>
public sealed record TeamOverview(
    LeagueTable? Table,
    StandingRow? Standing,
    IReadOnlyList<ScheduledGame> Schedule,
    IReadOnlyList<InjuredPlayer> Injuries);

/// <summary>A game still to play, from one club's side.</summary>
public sealed record ScheduledGame(
    int GameId,
    DateTimeOffset StartsAt,
    bool Home,
    string Opponent,
    string? OpponentAbbrev,
    string SportKey,
    decimal? Spread,
    decimal? Total);

/// <summary>A player the injury report holds out, with the status and the note as the provider worded them.</summary>
public sealed record InjuredPlayer(
    int PlayerId,
    string Name,
    string? Position,
    string Status,
    string? Note,
    DateTimeOffset? UpdatedAt);
