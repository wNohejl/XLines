using XLines.Core.Analytics;
using XLines.Core.Entities;
using XLines.Data.CrossReference;
using XLines.Web.Components.Panels;
using XLines.Web.Tests.Support;
using XLines.Web.Windowing;

namespace XLines.Web.Tests;

/// <summary>
/// Teams are their own section, not rows of the Players window: the pseudo-player called "Team" is
/// kept out of every list of people, the leagues' alignment names every club's division, the
/// standings are arithmetic over finished games, and the window is in the catalog.
/// </summary>
public class TeamsSectionTests
{
    private static string Source(params string[] path) => File.ReadAllText(Path.Combine([Repo.Root(), .. path]));

    // ---- "Team" is not a player -----------------------------------------------------------

    [Theory]
    [InlineData("Team", true)]
    [InlineData("team", true)]
    [InlineData(" TEAM ", true)]
    [InlineData("Teammate Jones", false)]
    [InlineData("Josh Allen", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void The_team_pseudo_player_is_the_placeholder_and_no_one_else(string? name, bool placeholder)
        => Assert.Equal(placeholder, PlayerNames.IsPlaceholder(name));

    [Fact]
    public void The_players_list_and_the_desk_search_leave_the_team_row_out()
    {
        Assert.Contains("p.FullName.ToLower() != PlayerNames.Placeholder",
            Source("src", "XLines.Web", "Services", "PlayersData.cs"));

        // The palette's player results come from SearchService, which AppDeskSearch calls.
        Assert.Contains("p.FullName.ToLower() != PlayerNames.Placeholder",
            Source("src", "XLines.Data", "CrossReference", "SearchService.cs"));
        Assert.Contains("PlayersAsync", Source("src", "XLines.Web", "Services", "AppDeskSearch.cs"));
    }

    // ---- Alignment ------------------------------------------------------------------------

    /// <summary>The clubs as the database stores them (ESPN's abbreviations and names), copied from a live desk.</summary>
    private static readonly Dictionary<string, string[]> Stored = new()
    {
        ["nfl"] = "ARI ATL BAL BUF CAR CHI CIN CLE DAL DEN DET GB HOU IND JAX KC LAC LAR LV MIA MIN NE NO NYG NYJ PHI PIT SEA SF TB TEN WSH".Split(' '),
        ["nba"] = "ATL BKN BOS CHA CHI CLE DAL DEN DET GS HOU IND LAC LAL MEM MIA MIL MIN NO NY OKC ORL PHI PHX POR SA SAC TOR UTAH WSH".Split(' '),
        ["mlb"] = "ARI ATH ATL BAL BOS CHC CHW CIN CLE COL DET HOU KC LAA LAD MIA MIL MIN NYM NYY PHI PIT SD SEA SF STL TB TEX TOR WSH".Split(' ')
    };

    [Theory]
    [InlineData("nfl", 32)]
    [InlineData("nba", 30)]
    [InlineData("mlb", 30)]
    public void Every_club_stored_in_a_league_has_a_conference_and_a_division(string sport, int clubs)
    {
        Assert.Equal(clubs, Stored[sport].Length);

        foreach (var abbrev in Stored[sport])
            Assert.NotNull(LeagueAlignment.Of(sport, abbrev));

        // And the alignment holds no club the database does not: the two lists are the same set.
        Assert.Equal(Stored[sport].Order(), LeagueAlignment.Clubs(sport).Select(c => c.Abbrev).Order());
    }

    [Theory]
    [InlineData("nfl", 2, 8, 4)]
    [InlineData("nba", 2, 6, 5)]
    [InlineData("mlb", 2, 6, 5)]
    public void Divisions_have_the_leagues_shape(string sport, int conferences, int divisions, int clubsEach)
    {
        Assert.Equal(conferences, LeagueAlignment.Conferences(sport).Count);

        var all = LeagueAlignment.Conferences(sport).SelectMany(c => LeagueAlignment.Divisions(sport, c)).ToList();
        Assert.Equal(divisions, all.Count);
        Assert.Equal(all.Count, all.Distinct().Count());

        foreach (var division in all)
            Assert.Equal(clubsEach, LeagueAlignment.Members(sport, division).Count);

        // Each conference holds half the divisions.
        foreach (var conference in LeagueAlignment.Conferences(sport))
            Assert.Equal(divisions / 2, LeagueAlignment.Divisions(sport, conference).Count);
    }

    [Fact]
    public void A_club_lands_by_its_place_in_the_league_and_by_name_when_the_abbreviation_is_not_stored()
    {
        Assert.Equal(new Placement("AFC", "AFC West"), LeagueAlignment.Of("nfl", "KC"));
        Assert.Equal(new Placement("Western", "Pacific"), LeagueAlignment.Of("nba", "GS"));
        Assert.Equal(new Placement("National League", "NL East"), LeagueAlignment.Of("mlb", "WSH"));

        // An alias, then the name alone.
        Assert.Equal(new Placement("Western", "Pacific"), LeagueAlignment.Of("nba", "GSW"));
        Assert.Equal(new Placement("American League", "AL West"), LeagueAlignment.Of("mlb", "???", "Athletics"));

        // A club the league does not have is not guessed into a division, nor is a league with none.
        Assert.Null(LeagueAlignment.Of("nfl", "XYZ", "Nowhere Nobodies"));
        Assert.Null(LeagueAlignment.Of("ufc", "KC"));
    }

    // ---- The arithmetic of a table --------------------------------------------------------

    private static FinishedGame Game(int home, int away, int homeScore, int awayScore,
        decimal? homeSpread = null, decimal? awaySpread = null, decimal? total = null)
        => new(home, away, homeScore, awayScore, homeSpread, awaySpread, total);

    [Fact]
    public void A_tally_counts_records_home_and_away_ties_and_points()
    {
        var table = StandingsMath.Tally([1, 2, 3],
        [
            Game(1, 2, 27, 20),   // 1 wins at home
            Game(2, 1, 17, 17),   // a tie
            Game(1, 3, 10, 13),   // 1 loses at home
            Game(3, 1, 7, 24),    // 1 wins away
        ]).ToDictionary(s => s.TeamId);

        var one = table[1];
        Assert.Equal(new WinLoss(2, 1, 1), one.Overall);
        Assert.Equal("2-1-1", one.Overall.ToString());
        Assert.Equal(new WinLoss(1, 1, 0), one.Home);
        Assert.Equal(new WinLoss(1, 0, 1), one.Away);
        Assert.Equal(27 + 17 + 10 + 24, one.PointsFor);
        Assert.Equal(20 + 17 + 13 + 7, one.PointsAgainst);
        Assert.Equal(4, one.Games);
        Assert.Equal(0.625, one.Pct, 6);   // a tie counts half

        Assert.Equal("0-1-1", table[2].Overall.ToString());
    }

    [Fact]
    public void A_club_with_no_game_is_nil_nil_rather_than_absent()
    {
        var table = StandingsMath.Tally([1, 2], [Game(1, 99, 3, 1)]).ToDictionary(s => s.TeamId);

        Assert.Equal(2, table.Count);
        Assert.Equal(0, table[2].Games);
        Assert.Null(table[2].ForPerGame);
        Assert.Equal(0, table[2].Pct);

        // A game against a club outside the table still counts for the one inside it.
        Assert.Equal("1-0", table[1].Overall.ToString());
    }

    [Fact]
    public void Ats_and_totals_are_graded_only_where_the_market_had_a_number_and_a_push_is_its_own_column()
    {
        var table = StandingsMath.Tally([1, 2],
        [
            // 1 wins by 7 giving 3.5: covers; the total 44.5 goes over (47).
            Game(1, 2, 27, 20, homeSpread: -3.5m, awaySpread: 3.5m, total: 44.5m),
            // 1 wins by 3 giving 3: a push; 43 combined on a 43 total is a push.
            Game(1, 2, 23, 20, homeSpread: -3m, awaySpread: 3m, total: 43m),
            // 2 loses by 10 taking 7: misses for 2 (covers for 1); 30 on a 41 total is under.
            Game(2, 1, 10, 20, homeSpread: -7m, awaySpread: 7m, total: 41m),
            // No numbers: ungraded either way.
            Game(1, 2, 10, 3)
        ]).ToDictionary(s => s.TeamId);

        Assert.Equal(new WinLoss(2, 0, 1), table[1].Ats);
        Assert.Equal(new WinLoss(0, 2, 1), table[2].Ats);
        Assert.True(table[1].HasAts);

        // Over 47>44.5, push 43=43, under 30<41.
        Assert.Equal(new WinLoss(1, 1, 1), table[1].OverUnder);
        Assert.True(table[1].HasTotals);

        var unpriced = StandingsMath.Tally([1], [Game(1, 2, 3, 1)]).Single();
        Assert.False(unpriced.HasAts);
        Assert.False(unpriced.HasTotals);
    }

    [Fact]
    public void The_table_orders_by_percentage_then_wins_then_margin_and_reads_games_back_from_the_leader()
    {
        var table = StandingsMath.Tally([1, 2, 3, 4],
        [
            Game(1, 2, 30, 10), Game(1, 3, 20, 17), Game(1, 4, 14, 13),   // 1 is 3-0
            Game(2, 3, 28, 7), Game(2, 4, 24, 10),                        // 2 is 2-1 (lost to 1)
            Game(3, 4, 21, 20),                                           // 3 is 1-2, 4 is 0-3
        ]);

        var ordered = StandingsMath.Order(table);

        Assert.Equal([1, 2, 3, 4], ordered.Select(s => s.TeamId));

        Assert.Equal(0, StandingsMath.GamesBack(ordered[0], ordered[0]));
        Assert.Equal(1.0, StandingsMath.GamesBack(ordered[0], ordered[1]));   // ((3-2) + (1-0)) / 2
        Assert.Equal(2.0, StandingsMath.GamesBack(ordered[0], ordered[2]));   // ((3-1) + (2-0)) / 2
        Assert.Equal(3.0, StandingsMath.GamesBack(ordered[0], ordered[3]));
        Assert.Equal("-", StandingsMath.FormatGamesBack(0));
        Assert.Equal("1", StandingsMath.FormatGamesBack(1));
        Assert.Equal("1.5", StandingsMath.FormatGamesBack(1.5));
    }

    [Theory]
    [InlineData(1, "1st")]
    [InlineData(2, "2nd")]
    [InlineData(3, "3rd")]
    [InlineData(4, "4th")]
    [InlineData(9, "9th")]
    [InlineData(11, "11th")]
    [InlineData(12, "12th")]
    [InlineData(13, "13th")]
    [InlineData(21, "21st")]
    [InlineData(22, "22nd")]
    [InlineData(112, "112th")]
    public void Ordinals_read_as_places(int n, string expected) => Assert.Equal(expected, StandingsMath.Ordinal(n));

    [Fact]
    public void A_rank_is_shared_by_clubs_level_on_the_figure()
    {
        double[] field = [30.1, 27.1, 27.1, 20.0];

        Assert.Equal(1, StandingsMath.Rank(field, 30.1));
        Assert.Equal(2, StandingsMath.Rank(field, 27.1));          // both 2nd, not one of them 3rd
        Assert.Equal(4, StandingsMath.Rank(field, 20.0));
        Assert.Equal(1, StandingsMath.Rank(field, 20.0, descending: false));   // fewest allowed is first
    }

    // ---- Where a club stands, in words ----------------------------------------------------

    /// <summary>A row of a club that played <paramref name="games"/> games, each <paramref name="scored"/> to <paramref name="allowed"/>.</summary>
    private static StandingRow Row(int id, string division, string conference, int divisionRank, int conferenceRank,
        int games, int scored, int allowed)
        => new(new Team { Id = id, Name = $"Club {id}", Abbrev = $"C{id}" },
               StandingsMath.Tally([id], Enumerable.Range(0, games).Select(_ => Game(id, 99, scored, allowed))).Single(),
               conference, division, divisionRank, conferenceRank, id, 0);

    [Fact]
    public void A_placement_reads_division_then_conference_and_is_silent_before_any_game()
    {
        var table = new LeagueTable("nfl", 2026, [],
        [
            Row(1, "AFC West", "AFC", 2, 9, 11, 27, 20),
            Row(2, "AFC West", "AFC", 1, 1, 11, 31, 17),
            Row(3, "AFC West", "AFC", 3, 12, 11, 20, 24)
        ]);

        Assert.Equal("2nd in AFC West · 9th in AFC", table.PlacementOf(1));
        Assert.Null(table.PlacementOf(404));

        var preseason = new LeagueTable("nfl", 2026, [], [Row(1, "AFC West", "AFC", 1, 1, 0, 0, 0)]);
        Assert.Null(preseason.PlacementOf(1));
    }

    [Fact]
    public void Scoring_ranks_for_and_against_run_opposite_ways()
    {
        // 27-20, 31-17 and 20-24 a game: most points is first, fewest allowed is first.
        var table = new LeagueTable("nfl", 2026, [],
        [
            Row(1, "d", "c", 2, 2, 9, 27, 20),
            Row(2, "d", "c", 1, 1, 9, 31, 17),
            Row(3, "d", "c", 3, 3, 9, 20, 24)
        ]);

        Assert.Equal(new RankedStat(27, 2, 3), table.Scored(1));
        Assert.Equal(3, table.Scored(3)!.Rank);
        Assert.Equal(2, table.Allowed(1)!.Rank);      // 20 allowed: the second fewest of 17, 20 and 24
        Assert.Equal(1, table.Allowed(2)!.Rank);
        Assert.Null(table.Scored(404));
    }

    // ---- Leaders --------------------------------------------------------------------------

    private static PlayerForm Form(int id, string name, int games, params (string Key, double Total)[] stats)
        => new(id, name, null, true, games, DateTimeOffset.UtcNow,
            stats.ToDictionary(s => s.Key, s => s.Total),
            stats.ToDictionary(s => s.Key, _ => games),
            stats.ToDictionary(s => s.Key, s => Math.Abs(s.Total % 1) < 1e-9));

    [Fact]
    public void An_nfl_club_names_a_passing_rushing_and_receiving_leader_and_no_one_called_team()
    {
        var leaders = TeamLeaders.Of("nfl",
        [
            Form(1, "Josh Allen", 10, ("passing.YDS", 2800), ("rushing.YDS", 400)),
            Form(2, "James Cook", 10, ("rushing.YDS", 900), ("receiving.YDS", 300)),
            Form(3, "Khalil Shakir", 10, ("receiving.YDS", 700)),
            Form(4, "Team", 10, ("passing.YDS", 99999), ("TOT", 99999))
        ]);

        Assert.Equal(["Passing yards", "Rushing yards", "Receiving yards"], leaders.Select(l => l.Label));
        Assert.Equal(["Josh Allen", "James Cook", "Khalil Shakir"], leaders.Select(l => l.Player.Name));
        Assert.Equal("2,800", leaders[0].Value);
    }

    [Fact]
    public void A_basketball_leader_is_per_game_and_needs_a_sample()
    {
        var leaders = TeamLeaders.Of("nba",
        [
            Form(1, "Starter", 20, ("PTS", 540), ("REB", 100)),               // 27.0 a game
            Form(2, "One Hot Night", 1, ("PTS", 41), ("REB", 12)),            // 41.0 in one game: not a leader
            Form(3, "Big", 18, ("PTS", 200), ("REB", 250))                    // 13.9 rebounds
        ]);

        var points = leaders.Single(l => l.Label == "Points");
        Assert.Equal("Starter", points.Player.Name);
        Assert.Equal("27.0", points.Value);
        Assert.Equal("per game", points.Unit);
        Assert.Equal("Big", leaders.Single(l => l.Label == "Rebounds").Player.Name);
    }

    [Fact]
    public void A_pitchers_hits_are_those_he_allowed_and_do_not_lead_the_hitters()
    {
        var leaders = TeamLeaders.Of("mlb",
        [
            Form(1, "Slugger", 100, ("HR", 30), ("RBI", 90), ("H", 120), ("AB", 400)),
            Form(2, "Ace", 20, ("H", 140), ("K", 180), ("IP", 120), ("HR", 40))
        ]);

        Assert.Equal("Slugger", leaders.Single(l => l.Label == "Hits").Player.Name);
        Assert.Equal("Slugger", leaders.Single(l => l.Label == "Home runs").Player.Name);
        Assert.Equal("Ace", leaders.Single(l => l.Label == "Strikeouts").Player.Name);
    }

    [Fact]
    public void A_club_with_no_box_scores_has_no_leaders() => Assert.Empty(TeamLeaders.Of("nfl", []));

    // ---- The windows ----------------------------------------------------------------------

    [Fact]
    public void The_teams_window_is_in_the_catalog_beside_players()
    {
        var teams = Assert.Single(WindowCatalog.All, w => w.Key == "teams");

        Assert.Equal(WindowCatalog.Teams, teams.Key);
        Assert.Equal("Teams", teams.Title);
        Assert.Equal("Data", teams.Group);
        Assert.Equal(typeof(TeamsPanel), teams.ComponentType);
        Assert.Equal(WindowCatalog.Players, WindowCatalog.All.Single(w => w.Key == "players").Key);
        Assert.Equal("Data", WindowCatalog.All.Single(w => w.Key == "players").Group);
        Assert.False(teams.OperatorOnly);

        // Standings are a reading of stored games: a visitor reads them too.
        Assert.NotNull(WindowCatalog.Find("teams"));
    }

    [Fact]
    public void The_teams_window_opens_a_club_in_its_own_window_and_leaves_ufc_out()
    {
        var source = Source("src", "XLines.Web", "Components", "Panels", "TeamsPanel.razor");

        Assert.Contains("Manager.OpenTeam(row.Team.Id, row.Team.Name, WindowId)", source);
        Assert.Contains("Destination=\"team\"", source);
        Assert.DoesNotContain("\"ufc\"", source);
        Assert.Equal(["nfl", "nba", "mlb"], LeagueAlignment.Sports.ToList());
    }

    [Fact]
    public void The_team_window_adds_its_cards_read_from_the_same_standings()
    {
        // The window, its overview cards, and the data service it reads the standings through.
        var source = Source("src", "XLines.Web", "Components", "Panels", "TeamPanel.razor")
                     + Source("src", "XLines.Web", "Components", "Panels", "TeamOverviewCards.razor")
                     + Source("src", "XLines.Web", "Components", "Panels", "InjuryList.razor")
                     + Source("src", "XLines.Web", "Services", "TeamData.cs");

        foreach (var card in new[] { "Schedule", "Injury report", "League stats", "Top players" })
            Assert.Contains($"Title=\"{card}\"", source);

        Assert.Contains("StandingsService", source);
        Assert.Contains("Manager.OpenGame(game.GameId, Versus(game), WindowId)", source);
        Assert.Contains("Manager.OpenPlayer(injured.PlayerId, injured.Name, WindowId)", source);

        // Registered where the other readers are.
        Assert.Contains("AddScoped<CrossReference.StandingsService>", Source("src", "XLines.Data", "ServiceCollectionExtensions.cs"));
    }
}
