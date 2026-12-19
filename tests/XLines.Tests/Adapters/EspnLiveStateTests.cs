using System.Text.Json;
using System.Text.Json.Nodes;
using XLines.Core.Entities;
using XLines.Ingestion.Adapters;
using XLines.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace XLines.Tests.Adapters;

/// <summary>
/// The live state ESPN's scoreboard already carries — clock, period, situation, linescore — and
/// which the parser used to throw away. Read from captures taken during live NFL games; the MLB
/// shape is hand-written from ESPN's field names.
/// </summary>
public class EspnLiveStateTests
{
    private static JsonElement Edited(string fixture, string eventId, Action<JsonObject> edit)
    {
        var root = JsonNode.Parse(Fixtures.Text(fixture))!;
        var ev = root["events"]!.AsArray().Single(e => (string?)e!["id"] == eventId)!;
        edit(ev["competitions"]![0]!.AsObject());
        return JsonDocument.Parse(root.ToJsonString()).RootElement.Clone();
    }

    [Fact]
    public void ALiveNflEventCarriesItsClockSituationAndLinescore()
    {
        var game = EspnStatsAdapter.ParseScoreboard(Fixtures.Json("espn.nfl.scoreboard.live.json"), "nfl", DateTimeOffset.UtcNow)
            .Single(g => g.SourceGameId == "401873032");

        var live = game.Live;
        Assert.NotNull(live);
        Assert.Equal(2, live.Period);
        Assert.Equal("8:26", live.DisplayClock);
        Assert.Equal(506, live.ClockSeconds);
        Assert.Equal("8:26 - 2nd", live.StatusDetail);
        Assert.Equal([3, 0], live.HomeLinescore);
        Assert.Equal([3, 3], live.AwayLinescore);

        Assert.Equal("24", live.PossessionSourceTeamId);
        Assert.Equal(1, live.Down);
        Assert.Equal(10, live.Distance);
        Assert.Equal(80, live.YardLine);
        Assert.Equal("1st & 10 at LAC 20", live.DownDistanceText);
        Assert.Equal("LAC 20", live.PossessionText);
        Assert.False(live.IsRedZone);
        Assert.Equal(3, live.HomeTimeouts);
        Assert.Equal(2, live.AwayTimeouts);
        Assert.Equal("Official Timeout at 08:26.", live.LastPlay);

        // Football's situation is all columns; nothing sport-specific is left over for the bag.
        Assert.Null(live.SituationJson);
    }

    [Fact]
    public void AFinalCarriesItsPeriodClockAndLinescoreButNoSituation()
    {
        var game = EspnStatsAdapter.ParseScoreboard(Fixtures.Json("espn.nfl.scoreboard.live.json"), "nfl", DateTimeOffset.UtcNow)
            .Single(g => g.SourceGameId == "401873031");

        var live = game.Live;
        Assert.NotNull(live);
        Assert.Equal(5, live.Period);
        Assert.Equal("0:00", live.DisplayClock);
        Assert.Equal("Final/OT", live.StatusDetail);
        Assert.Equal([0, 14, 9, 13, 7], live.HomeLinescore);
        Assert.Equal([13, 0, 8, 15, 0], live.AwayLinescore);

        Assert.Null(live.PossessionSourceTeamId);
        Assert.Null(live.Down);
        Assert.Null(live.Distance);
        Assert.Null(live.YardLine);
        Assert.Null(live.DownDistanceText);
        Assert.Null(live.PossessionText);
        Assert.Null(live.IsRedZone);
        Assert.Null(live.HomeTimeouts);
        Assert.Null(live.AwayTimeouts);
        Assert.Null(live.LastPlay);
        Assert.Null(live.SituationJson);
    }

    [Fact]
    public void AScheduledEventHasNoSituation()
    {
        var game = EspnStatsAdapter.ParseScoreboard(Fixtures.Json("espn.nfl.scoreboard.live.json"), "nfl", DateTimeOffset.UtcNow)
            .Single(g => g.SourceGameId == "401873035");

        var live = game.Live;
        Assert.NotNull(live);
        Assert.Equal("11/1 - 8:20 PM EST", live.StatusDetail);

        // Period 0 and a 0:00 clock before kick-off are placeholders, not a state of play.
        Assert.Null(live.Period);
        Assert.Null(live.DisplayClock);
        Assert.Null(live.ClockSeconds);
        Assert.Null(live.HomeLinescore);
        Assert.Null(live.PossessionSourceTeamId);
        Assert.Null(live.Down);
        Assert.Null(live.LastPlay);
        Assert.Null(live.SituationJson);
    }

    [Fact]
    public void ALiveMlbEventKeepsItsCountRunnersAndMatchupInTheSituationBag()
    {
        var game = EspnStatsAdapter.ParseScoreboard(Fixtures.Json("espn.mlb.scoreboard.live.json"), "mlb", DateTimeOffset.UtcNow).Single();

        var live = game.Live;
        Assert.NotNull(live);
        Assert.Equal(7, live.Period);
        Assert.Equal("Top 7th", live.StatusDetail);
        Assert.Equal([1, 0, 0, 2, 0, 0, 0], live.AwayLinescore);
        Assert.Equal("Pasquantino singled to right, Garcia to third.", live.LastPlay);
        Assert.Null(live.Down);
        Assert.Null(live.PossessionSourceTeamId);

        Assert.NotNull(live.SituationJson);
        var situation = JsonNode.Parse(live.SituationJson)!;
        Assert.Equal(2, (int)situation["balls"]!);
        Assert.Equal(1, (int)situation["strikes"]!);
        Assert.Equal(1, (int)situation["outs"]!);
        Assert.True((bool)situation["onFirst"]!);
        Assert.False((bool)situation["onSecond"]!);
        Assert.True((bool)situation["onThird"]!);
        Assert.Equal("Bobby Witt Jr.", (string)situation["batter"]!);
        Assert.Equal("Tarik Skubal", (string)situation["pitcher"]!);
    }

    [Fact]
    public void ALiveEventWithNoSituationStillParses()
    {
        var root = Edited("espn.nfl.scoreboard.live.json", "401873032", c => c.Remove("situation"));

        var game = EspnStatsAdapter.ParseScoreboard(root, "nfl", DateTimeOffset.UtcNow).Single(g => g.SourceGameId == "401873032");

        Assert.Equal("live", game.Status);
        Assert.Equal(2, game.Live!.Period);
        Assert.Null(game.Live.Down);
        Assert.Null(game.Live.LastPlay);
    }

    [Theory]
    [InlineData("\"not an object\"")]
    [InlineData("null")]
    [InlineData("{\"down\":\"first\",\"yardLine\":null,\"possession\":24,\"isRedZone\":\"no\",\"lastPlay\":\"x\",\"balls\":\"two\",\"batter\":\"Witt\",\"onFirst\":1}")]
    public void AMalformedSituationParsesWithoutThrowing(string situationJson)
    {
        var root = Edited("espn.nfl.scoreboard.live.json", "401873032",
            c =>
            {
                c["situation"] = JsonNode.Parse(situationJson);
                c["competitors"]![0]!["linescores"] = JsonNode.Parse("[{\"value\":\"three\"},7,null]");
                c["status"]!["clock"] = "soon";
                c["status"]!["period"] = "second";
            });

        var game = EspnStatsAdapter.ParseScoreboard(root, "nfl", DateTimeOffset.UtcNow).Single(g => g.SourceGameId == "401873032");

        Assert.NotNull(game.Live);
        Assert.Null(game.Live.Period);
        Assert.Null(game.Live.ClockSeconds);
        Assert.Null(game.Live.Down);
        Assert.Null(game.Live.IsRedZone);
        Assert.Null(game.Live.LastPlay);
    }

    /// <summary>
    /// ESPN documents none of these strings, and the columns that hold them are short. A status
    /// line or situation longer than its column would fail the whole save, so each is cut to fit.
    /// </summary>
    [Fact]
    public void AnOverLongStringIsCutToItsColumn()
    {
        var root = Edited("espn.nfl.scoreboard.live.json", "401873032",
            c =>
            {
                c["status"]!["type"]!["shortDetail"] = new string('d', 200);
                c["status"]!["displayClock"] = new string('c', 40);
                c["situation"]!["downDistanceText"] = new string('x', 200);
                c["situation"]!["possessionText"] = new string('p', 200);
            });

        var live = EspnStatsAdapter.ParseScoreboard(root, "nfl", DateTimeOffset.UtcNow).Single(g => g.SourceGameId == "401873032").Live!;

        Assert.Equal(new string('d', Game.StatusDetailLength), live.StatusDetail);
        Assert.Equal(new string('c', Game.DisplayClockLength), live.DisplayClock);
        Assert.Equal(new string('x', Game.DownDistanceTextLength), live.DownDistanceText);
        Assert.Equal(new string('p', Game.PossessionTextLength), live.PossessionText);
    }

    /// <summary>The lengths the adapter cuts to are the columns' own.</summary>
    [Fact]
    public void TheLiveColumnsAreAsLongAsTheAdapterCutsTo()
    {
        using var db = new XLines.Data.XLinesDbContext(
            new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<XLines.Data.XLinesDbContext>()
                .UseNpgsql("Host=unused").Options);
        var game = db.Model.FindEntityType(typeof(Game))!;

        Assert.Equal(Game.DisplayClockLength, game.FindProperty(nameof(Game.DisplayClock))!.GetMaxLength());
        Assert.Equal(Game.StatusDetailLength, game.FindProperty(nameof(Game.StatusDetail))!.GetMaxLength());
        Assert.Equal(Game.DownDistanceTextLength, game.FindProperty(nameof(Game.DownDistanceText))!.GetMaxLength());
        Assert.Equal(Game.PossessionTextLength, game.FindProperty(nameof(Game.PossessionText))!.GetMaxLength());
    }

    // ---- The players on the last play ------------------------------------------------------------

    private static readonly LastPlayAthlete[] NoAthletes = [];

    private static IReadOnlyList<LastPlayAthlete> Athletes(string? json)
        => json is null
            ? NoAthletes
            : JsonSerializer.Deserialize<List<LastPlayAthlete>>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    /// <summary>
    /// The last play's athletes are kept — id, names, jersey, position and team id, numbers as
    /// strings or not — and the headshot ESPN sends beside them is not: the project neither stores
    /// nor hotlinks ESPN's images. An athlete with no id is passed over.
    /// </summary>
    [Fact]
    public void TheLastPlaysAthletesAreKeptWithoutTheirHeadshots()
    {
        var root = Edited("espn.nfl.scoreboard.live.json", "401873032", c =>
            c["situation"]!["lastPlay"]!["athletesInvolved"] = JsonNode.Parse("""
                [
                  { "id": "4429201", "fullName": "Omarion Hampton", "displayName": "Omarion Hampton", "shortName": "O.Hampton",
                    "jersey": "28", "position": "RB", "team": { "id": "24" },
                    "headshot": "https://a.espncdn.example/i/headshots/nfl/players/full/4429201.png" },
                  { "id": 3916387, "fullName": "Nate Landman", "shortName": "N.Landman", "jersey": 53,
                    "position": { "abbreviation": "LB" }, "team": { "id": 14 } },
                  { "fullName": "Nobody", "jersey": "0" }
                ]
                """));

        var live = EspnStatsAdapter.ParseScoreboard(root, "nfl", DateTimeOffset.UtcNow).Single(g => g.SourceGameId == "401873032").Live!;

        Assert.NotNull(live.LastPlayAthletesJson);
        Assert.DoesNotContain("headshot", live.LastPlayAthletesJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("espncdn", live.LastPlayAthletesJson, StringComparison.OrdinalIgnoreCase);

        var athletes = Athletes(live.LastPlayAthletesJson);
        Assert.Equal(
            [
                new LastPlayAthlete("4429201", "O.Hampton", "Omarion Hampton", "28", "RB", "24"),
                new LastPlayAthlete("3916387", "N.Landman", "Nate Landman", "53", "LB", "14"),
            ],
            athletes);
    }

    /// <summary>A last play that names nobody — the capture's timeout — and an empty list both read as none.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("[]")]
    public void ALastPlayNamingNobodyHasNoAthletes(string? athletesJson)
    {
        var root = Edited("espn.nfl.scoreboard.live.json", "401873032", c =>
        {
            if (athletesJson is not null)
                c["situation"]!["lastPlay"]!["athletesInvolved"] = JsonNode.Parse(athletesJson);
        });

        var live = EspnStatsAdapter.ParseScoreboard(root, "nfl", DateTimeOffset.UtcNow).Single(g => g.SourceGameId == "401873032").Live!;

        Assert.Null(live.LastPlayAthletesJson);
        Assert.Equal("Official Timeout at 08:26.", live.LastPlay);
    }

    // ---- The clubs' colours ---------------------------------------------------------------------

    /// <summary>
    /// A competitor's team carries its colours beside its abbreviation; they ride on the team
    /// reference lower-cased, and anything that is not six hex digits — a '#', a short form, a
    /// name, a number — reads as none.
    /// </summary>
    [Fact]
    public void ATeamsColoursRideOnItsReference_AndAnythingButSixHexDigitsIsNone()
    {
        var root = Edited("espn.nfl.scoreboard.live.json", "401873032", c =>
        {
            var competitors = c["competitors"]!.AsArray();
            var lar = competitors.Single(x => (string?)x!["team"]!["id"] == "14")!["team"]!;
            var lac = competitors.Single(x => (string?)x!["team"]!["id"] == "24")!["team"]!;
            lar["color"] = "003594";
            lar["alternateColor"] = "FFD100";
            lac["color"] = "#0080c6";
            lac["alternateColor"] = 123456;
        });

        var game = EspnStatsAdapter.ParseScoreboard(root, "nfl", DateTimeOffset.UtcNow).Single(g => g.SourceGameId == "401873032");
        var (home, away) = (game.Home!, game.Away!);

        Assert.Equal("LAR", home.Abbrev);
        Assert.Equal(("003594", "ffd100"), (home.Color, home.AlternateColor));
        Assert.Equal(("LAC", (string?)null, (string?)null), (away.Abbrev, away.Color, away.AlternateColor));
    }

    [Theory]
    [InlineData("5a1414", "5a1414")]
    [InlineData("FFB612", "ffb612")]
    [InlineData("#5a1414", null)]
    [InlineData("fff", null)]
    [InlineData("5a14145", null)]
    [InlineData("5a141g", null)]
    [InlineData(" 5a141", null)]
    [InlineData("red", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void AColourIsSixHexDigitsOrNothing(string? given, string? held)
        => Assert.Equal(held, Team.ValidColor(given));

    [Fact]
    public void TheColourColumnsAreAsLongAsAColour()
    {
        using var db = new XLines.Data.XLinesDbContext(
            new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<XLines.Data.XLinesDbContext>()
                .UseNpgsql("Host=unused").Options);
        var team = db.Model.FindEntityType(typeof(Team))!;

        Assert.Equal(Team.ColorLength, team.FindProperty(nameof(Team.Color))!.GetMaxLength());
        Assert.Equal(Team.ColorLength, team.FindProperty(nameof(Team.AlternateColor))!.GetMaxLength());
    }
}
