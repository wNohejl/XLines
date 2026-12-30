using System.Net;
using System.Text.Json;
using XLines.Core.Contracts;
using XLines.Ingestion.Adapters;
using XLines.Ingestion.Configuration;
using XLines.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace XLines.Tests.Adapters;

/// <summary>
/// The core API's lead (spec 2026-12-10): a game's situation, the one play it names, and the
/// summary read from its configured host. The documents here are invented, in ESPN's shape: the
/// core API names a team, an athlete and a drive by a <c>$ref</c> where the summary gives an id,
/// and the play's id is the last segment of the situation's <c>lastPlay.$ref</c>.
/// </summary>
public class EspnCorePlayTests
{
    private const string Core = "https://sports.core.api.espn.com/v2/sports";

    private const string FootballPlay = """
        {
          "id": "9000000101",
          "sequenceNumber": "101",
          "type": { "id": "24", "text": "Pass Reception", "abbreviation": "REC" },
          "text": "A.Passer pass short right to B.Catcher to OPP 34 for 16 yards.",
          "awayScore": 7, "homeScore": 3,
          "period": { "number": 2 },
          "clock": { "value": 412.0, "displayValue": "6:52" },
          "scoringPlay": false, "scoreValue": 0,
          "modified": "2026-12-10T02:36Z",
          "wallclock": "2026-12-10T02:35:41Z",
          "team": { "$ref": "http://sports.core.api.espn.com/v2/sports/football/leagues/nfl/seasons/2026/teams/17?lang=en&region=us" },
          "teamParticipants": [ { "id": "17", "type": "offense" }, { "id": "21", "type": "defense" } ],
          "participants": [ { "athlete": { "$ref": "http://sports.core.api.espn.com/v2/sports/football/leagues/nfl/seasons/2026/athletes/111?lang=en" }, "type": "passer" } ],
          "isPenalty": false, "isTurnover": false,
          "statYardage": 16, "yardsAfterCatch": 7,
          "drive": { "$ref": "http://sports.core.api.espn.com/v2/sports/football/leagues/nfl/events/900000/competitions/900000/drives/90000010?lang=en" },
          "start": { "down": 3, "distance": 4, "yardLine": 50, "yardsToEndzone": 50, "downDistanceText": "3rd & 4 at 50", "possessionText": "50",
                     "team": { "$ref": "http://sports.core.api.espn.com/v2/sports/football/leagues/nfl/seasons/2026/teams/17?lang=en" } },
          "end": { "down": 1, "distance": 10, "yardLine": 66, "yardsToEndzone": 34, "downDistanceText": "1st & 10 at OPP 34", "possessionText": "OPP 34",
                   "team": { "$ref": "http://sports.core.api.espn.com/v2/sports/football/leagues/nfl/seasons/2026/teams/17?lang=en" } }
        }
        """;

    private const string BasketballShot = """
        {
          "id": "9000000207",
          "sequenceNumber": "207",
          "type": { "id": "92", "text": "Jump Shot" },
          "text": "C.Shooter makes 24-foot three point jumper (D.Passer assists)",
          "awayScore": 51, "homeScore": 48,
          "period": { "number": 3 },
          "clock": { "value": 301.0, "displayValue": "5:01" },
          "scoringPlay": true, "scoreValue": 3, "shootingPlay": true, "pointsAttempted": 3,
          "wallclock": "2026-12-10T03:10:05Z",
          "team": { "$ref": "http://sports.core.api.espn.com/v2/sports/basketball/leagues/nba/seasons/2027/teams/2?lang=en" },
          "coordinate": { "x": 3, "y": 22 },
          "participants": [
            { "athlete": { "$ref": "http://sports.core.api.espn.com/v2/sports/basketball/leagues/nba/seasons/2027/athletes/333?lang=en" }, "type": "shooter" },
            { "athlete": { "$ref": "http://sports.core.api.espn.com/v2/sports/basketball/leagues/nba/seasons/2027/athletes/444?lang=en" }, "type": "assister" }
          ]
        }
        """;

    private const string Situation = """
        {
          "lastPlay": { "$ref": "http://sports.core.api.espn.com/v2/sports/football/leagues/nfl/events/900000/competitions/900000/plays/9000000101?lang=en&region=us" },
          "down": 1, "yardLine": 66, "distance": 10
        }
        """;

    private static CanonicalPlay Parse(string json, bool court)
    {
        using var doc = JsonDocument.Parse(json);
        return EspnStatsAdapter.ParseCorePlay(doc.RootElement, court)!;
    }

    [Fact]
    public void A_football_play_reads_its_ids_off_the_links_and_its_situation_either_side()
    {
        var play = Parse(FootballPlay, court: false);

        Assert.Equal("9000000101", play.SourcePlayId);
        Assert.Equal(101, play.Sequence);
        Assert.Equal("90000010", play.SourceDriveId);
        Assert.Equal("Pass Reception", play.Type);
        Assert.Equal(2, play.Period);
        Assert.Equal("6:52", play.Clock);
        Assert.Equal(3, play.HomeScore);
        Assert.Equal(7, play.AwayScore);
        Assert.Equal(16, play.Yardage);
        Assert.Equal(7, play.YardsAfterCatch);
        Assert.Equal("17", play.SourceTeamId);
        Assert.Equal(DateTimeOffset.Parse("2026-12-10T02:35:41Z"), play.Wallclock);
        Assert.False(play.IsTurnover);
        Assert.False(play.IsPenalty);

        Assert.NotNull(play.Start);
        Assert.Equal(3, play.Start.Down);
        Assert.Equal("17", play.Start.SourceTeamId);
        Assert.Equal("1st & 10 at OPP 34", play.End!.DownDistanceText);

        // The summary brings these: the core play's stamp is to the minute, and its probability is elsewhere.
        Assert.Null(play.Modified);
        Assert.Null(play.HomeWinPct);
    }

    [Fact]
    public void A_basketball_shot_reads_its_side_place_worth_and_players_off_the_links()
    {
        var play = Parse(BasketballShot, court: true);

        Assert.Equal("9000000207", play.SourcePlayId);
        Assert.Equal(207, play.Sequence);
        Assert.Null(play.SourceDriveId);
        Assert.Equal("2", play.SourceTeamId);
        Assert.Equal(3, play.CoordX);
        Assert.Equal(22, play.CoordY);
        Assert.True(play.IsShot);
        Assert.True(play.IsScoring);
        Assert.Equal(3, play.ScoreValue);
        Assert.Equal(3, play.PointsAttempted);
        Assert.Equal("333", play.SourceAthleteId);
        Assert.Equal("444", play.AssistAthleteId);
    }

    [Fact]
    public void The_situation_names_its_last_play_by_the_end_of_its_link()
    {
        using var doc = JsonDocument.Parse(Situation);

        Assert.Equal("9000000101", EspnStatsAdapter.ParseSituation(doc.RootElement).LastPlayId);
    }

    [Fact]
    public void A_situation_with_no_last_play_names_none()
    {
        using var doc = JsonDocument.Parse("""{ "down": 1 }""");

        Assert.Null(EspnStatsAdapter.ParseSituation(doc.RootElement).LastPlayId);
    }

    [Fact]
    public async Task The_lead_asks_the_situation_then_the_one_play_it_names_from_the_core_API()
    {
        var handler = new StubHttp(url => url.Contains("/situation") ? Situation : FootballPlay);
        IGamecastSource source = new EspnStatsAdapter(handler.Client("https://site.api.espn.com/apis/site/v2/sports/"),
            NullLogger<EspnStatsAdapter>.Instance, TimeProvider.System);

        var situation = await source.FetchSituationAsync("nfl", "900000", CancellationToken.None);
        var play = await source.FetchPlayAsync("nfl", "900000", situation!.LastPlayId!, CancellationToken.None);

        Assert.Equal(
        [
            $"{Core}/football/leagues/nfl/events/900000/competitions/900000/situation",
            $"{Core}/football/leagues/nfl/events/900000/competitions/900000/plays/9000000101"
        ], handler.Urls);
        Assert.Equal("90000010", play!.SourceDriveId);
    }

    [Fact]
    public async Task A_play_id_that_is_not_a_number_is_not_asked_for()
    {
        var handler = new StubHttp(FootballPlay);
        IGamecastSource source = new EspnStatsAdapter(handler.Client("https://site.api.espn.com/apis/site/v2/sports/"),
            NullLogger<EspnStatsAdapter>.Instance, TimeProvider.System);

        Assert.Null(await source.FetchPlayAsync("nfl", "900000", "../teams/1", CancellationToken.None));
        Assert.Empty(handler.Asked);
    }

    [Fact]
    public async Task The_summary_is_read_from_the_configured_host_and_from_the_clients_own_when_that_fails()
    {
        var summary = Fixtures.Text("espn.summary.live.json");
        var handler = new StubHttp(url => url.StartsWith("https://site.web.api.espn.com/", StringComparison.Ordinal)
            ? (HttpStatusCode.BadGateway, "")
            : (HttpStatusCode.OK, summary));
        IGamecastSource source = new EspnStatsAdapter(handler.Client("https://site.api.espn.com/apis/site/v2/sports/"),
            NullLogger<EspnStatsAdapter>.Instance, TimeProvider.System)
        { SummaryHost = "site.web.api.espn.com" };

        var cast = await source.FetchGamecastAsync("nfl", "401873032", CancellationToken.None);

        Assert.NotNull(cast);
        Assert.Equal(
        [
            "https://site.web.api.espn.com/apis/site/v2/sports/football/nfl/summary?event=401873032",
            "https://site.api.espn.com/apis/site/v2/sports/football/nfl/summary?event=401873032"
        ], handler.Urls);
    }

    [Fact]
    public async Task A_feed_read_the_configured_host_fails_is_not_asked_again_there_and_the_next_goes_to_the_clients_own()
    {
        var summary = Fixtures.Text("espn.summary.live.json");
        var handler = new StubHttp(url => url.StartsWith("https://site.web.api.espn.com/", StringComparison.Ordinal)
            ? (HttpStatusCode.BadGateway, "")
            : (HttpStatusCode.OK, summary));
        IGamecastSource source = new EspnStatsAdapter(handler.Client("https://site.api.espn.com/apis/site/v2/sports/"),
            NullLogger<EspnStatsAdapter>.Instance, TimeProvider.System)
        { SummaryHost = "site.web.api.espn.com" };

        // Asked once, as a feed read is: it fails as it would have, with no second request.
        using (GamecastRequest.Begin(watched: true, TimeSpan.FromSeconds(8)))
            await Assert.ThrowsAsync<HttpRequestException>(() => source.FetchGamecastAsync("nfl", "401873032", CancellationToken.None));
        Assert.Single(handler.Asked);

        using (GamecastRequest.Begin(watched: true, TimeSpan.FromSeconds(8)))
            Assert.NotNull(await source.FetchGamecastAsync("nfl", "401873032", CancellationToken.None));
        Assert.Equal("https://site.api.espn.com/apis/site/v2/sports/football/nfl/summary?event=401873032", handler.Urls[^1]);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("site.web.api.espn.com", true)]
    [InlineData("site.api.espn.com", true)]
    [InlineData("example.com", false)]
    [InlineData("evil-espn.com", false)]
    [InlineData("site.web.api.espn.com/apis", false)]
    public void The_summary_host_is_any_espn_com_host_or_none(string host, bool valid)
        => Assert.Equal(valid, GamecastOptions.IsSummaryHost(host));
}
