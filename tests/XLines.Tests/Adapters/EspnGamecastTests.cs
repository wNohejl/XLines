using System.Text.Json;
using XLines.Core.Contracts;
using XLines.Ingestion.Adapters;
using XLines.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace XLines.Tests.Adapters;

/// <summary>
/// The gamecast parse, pinned against a summary and a probabilities page captured during a
/// live NFL game (LAC @ LAR, 1 Nov 2026, second quarter).
///
/// <para>
/// The capture's shape is the point. While a drive is the latest one ESPN sends it twice — as
/// <c>drives.current</c> and again as the last of <c>drives.previous</c> — so the parse has to
/// come out with one drive and one copy of each play, not two. Win probability arrives in a
/// separate array paired by <c>playId</c>, and the core API's spread and total probabilities
/// name their play only by a <c>$ref</c> URL.
/// </para>
/// </summary>
public class EspnGamecastTests
{
    private const string GameId = "401873032";

    private static CanonicalGamecast Live()
        => EspnStatsAdapter.ParseGamecast(Fixtures.Json("espn.summary.live.json"), GameId);

    [Fact]
    public void ParseGamecast_StampsTheGameAndItsState()
    {
        var cast = Live();

        Assert.Equal(GameId, cast.SourceGameId);
        Assert.Equal("live", cast.State);
    }

    [Fact]
    public void ParseGamecast_ListsDrivesInOrderWithTheCurrentOneOnce()
    {
        var drives = Live().Drives;

        // Four drives, not five: the current drive is also the last of the previous ones.
        Assert.Equal(["4018730321", "4018730322", "4018730326", "40187303210"],
            drives.Select(d => d.SourceDriveId));
        Assert.Equal([1, 2, 3, 4], drives.Select(d => d.Sequence));
        Assert.Equal(["40187303210"], drives.Where(d => d.IsCurrent).Select(d => d.SourceDriveId));
    }

    [Fact]
    public void ParseGamecast_ReadsADrivesSummaryAndItsEnds()
    {
        var drive = Live().Drives.Single(d => d.SourceDriveId == "4018730326");

        Assert.Equal("14", drive.SourceTeamId);
        Assert.Equal("Field Goal", drive.Result);
        Assert.True(drive.IsScore);
        Assert.False(drive.IsCurrent);
        Assert.Equal(1, drive.StartPeriod);
        Assert.Equal("7:11", drive.StartClock);
        Assert.Equal(1, drive.EndPeriod);
        Assert.Equal("5:42", drive.EndClock);
        Assert.Equal(8, drive.Yards);
        Assert.Equal(4, drive.OffensivePlays);
        Assert.Equal("1:29", drive.TimeElapsed);
        Assert.Equal("4 plays, 8 yards, 1:29", drive.Description);
        Assert.Equal(81, drive.StartYardLine);
        Assert.Equal(89, drive.EndYardLine);
    }

    [Fact]
    public void ParseGamecast_EmitsEachPlayOnceInSequenceOrder()
    {
        var plays = Live().Plays;

        Assert.Equal(9, plays.Count);
        Assert.Equal(plays.Count, plays.Select(p => p.SourcePlayId).Distinct().Count());
        Assert.Equal(plays.OrderBy(p => p.Sequence).Select(p => p.SourcePlayId),
            plays.Select(p => p.SourcePlayId));
    }

    [Fact]
    public void ParseGamecast_ReadsAPlayInFull()
    {
        var play = Live().Plays.Single(p => p.SourcePlayId == "4018730321318");

        // Sequence numbers arrive as strings.
        Assert.Equal(131800L, play.Sequence);
        Assert.Equal("40187303210", play.SourceDriveId);
        Assert.Equal(2, play.Period);
        Assert.Equal("10:06", play.Clock);
        Assert.Equal(606, play.ClockSeconds);
        Assert.Equal("53", play.TypeId);
        Assert.Equal("Kickoff", play.Type);
        Assert.StartsWith("C.Dicker kicks 59 yards", play.Text);
        Assert.Equal(3, play.HomeScore);
        Assert.Equal(6, play.AwayScore);
        Assert.Equal(22, play.Yardage);
        Assert.False(play.IsScoring);
        Assert.False(play.IsPenalty);
        Assert.False(play.IsTurnover);

        // The receiving side is the offence on a kickoff, though the kicking side starts it.
        Assert.Equal("14", play.SourceTeamId);
        Assert.Equal(new DateTimeOffset(2026, 11, 1, 21, 56, 56, TimeSpan.Zero), play.Wallclock);
        Assert.Equal(new DateTimeOffset(2026, 11, 1, 21, 59, 0, TimeSpan.Zero), play.Modified);
    }

    /// <summary>
    /// A reception carries its yards after the catch beside its yards: the capture's screen gained
    /// three, six of them after the catch (caught behind the line). A play that is not a reception
    /// states none.
    /// </summary>
    [Fact]
    public void ParseGamecast_ReadsAReceptionsYardsAfterTheCatch()
    {
        var plays = Live().Plays;

        var screen = plays.Single(p => p.SourcePlayId == "40187303286");
        Assert.Equal("Pass Reception", screen.Type);
        Assert.Equal(3, screen.Yardage);
        Assert.Equal(6, screen.YardsAfterCatch);

        Assert.Null(plays.Single(p => p.SourcePlayId == "4018730321318").YardsAfterCatch);
    }

    /// <summary>A hand-written play with the field as a string, as ESPN sometimes states numbers, and with none.</summary>
    [Fact]
    public void ParseGamecast_ReadsYardsAfterTheCatchStatedAsAString_AndNoneAsNull()
    {
        const string summary = """
            {
              "drives": { "previous": [ { "id": "d1", "plays": [
                { "id": "p1", "sequenceNumber": "1", "type": { "text": "Pass Reception" }, "statYardage": 16, "yardsAfterCatch": "7",
                  "start": { "yardLine": 75 }, "end": { "yardLine": 59 } },
                { "id": "p2", "sequenceNumber": "2", "type": { "text": "Rush" }, "statYardage": 3,
                  "start": { "yardLine": 59 }, "end": { "yardLine": 56 } }
              ] } ] }
            }
            """;

        var plays = EspnStatsAdapter.ParseGamecast(JsonDocument.Parse(summary).RootElement, GameId).Plays;

        Assert.Equal(7, plays.Single(p => p.SourcePlayId == "p1").YardsAfterCatch);
        Assert.Null(plays.Single(p => p.SourcePlayId == "p2").YardsAfterCatch);
    }

    [Fact]
    public void ParseGamecast_ReadsTheSituationBeforeAndAfterAPlay()
    {
        var play = Live().Plays.Single(p => p.SourcePlayId == "4018730321318");

        Assert.Equal(new CanonicalPlaySituation(0, 0, 65, 65, null, null, "24"), play.Start);
        Assert.Equal(new CanonicalPlaySituation(1, 10, 28, 72, "1st & 10 at LAR 28", "LAR 28", "14"), play.End);
    }

    [Fact]
    public void ParseGamecast_CarriesTheFlagsEspnSets()
    {
        var plays = Live().Plays.ToDictionary(p => p.SourcePlayId);

        Assert.True(plays["401873032207"].IsPenalty);
        Assert.True(plays["401873032242"].IsTurnover);
        Assert.True(plays["401873032689"].IsScoring);
        Assert.Equal(-5, plays["401873032207"].Yardage);
    }

    [Fact]
    public void ParseGamecast_PairsWinProbabilityByPlayId()
    {
        var plays = Live().Plays.ToDictionary(p => p.SourcePlayId);

        Assert.Equal(0.7331m, plays["40187303240"].HomeWinPct);
        Assert.Equal(0.7481m, plays["40187303263"].HomeWinPct);

        // The summary states only the win probability; the rest comes from the core API.
        Assert.All(plays.Values, p => Assert.Null(p.SpreadCoverPctHome));
        Assert.All(plays.Values, p => Assert.Null(p.TotalOverPct));
    }

    [Fact]
    public void ParseGamecast_ASummaryWithNoDrivesAndNoPlaysIsAnEmptyGamecast()
    {
        // The box-score fixture: no drives, no plays at the top, no win probability, no header.
        var cast = EspnStatsAdapter.ParseGamecast(Fixtures.Json("espn.summary.json"), "game-1");

        Assert.Equal("game-1", cast.SourceGameId);
        Assert.Empty(cast.Drives);
        Assert.Empty(cast.Plays);
    }

    /// <summary>
    /// Drives win where a summary states both: a top-level <c>plays[]</c> beside football's drives is
    /// not read, so the NFL's parse is what it was.
    /// </summary>
    [Fact]
    public void ParseGamecast_ReadsTheDrivesAndNotTheTopLevelPlaysWhereASummaryHasBoth()
    {
        const string summary = """
            {
              "drives": { "previous": [ { "id": "d1", "plays": [ { "id": "p1", "sequenceNumber": "1", "type": { "text": "Rush" } } ] } ] },
              "plays": [ { "id": "loose", "sequenceNumber": "2", "type": { "text": "Jump Shot" }, "shootingPlay": true } ]
            }
            """;

        var cast = EspnStatsAdapter.ParseGamecast(JsonDocument.Parse(summary).RootElement, GameId);

        Assert.Equal(["p1"], cast.Plays.Select(p => p.SourcePlayId));
        Assert.Equal("d1", cast.Plays[0].SourceDriveId);
    }

    // ---- Basketball: no drives, one run of plays ------------------------------------------------

    /// <summary>The synthetic NBA summary (invented teams, players and ids; ESPN's shape).</summary>
    private static CanonicalGamecast Court()
        => EspnStatsAdapter.ParseGamecast(Fixtures.Json("espn.nba.summary.json"), "900000001");

    [Fact]
    public void ParseGamecast_ReadsABasketballSummarysPlaysWithNoDrivesInSequenceOrder()
    {
        var cast = Court();

        Assert.Equal("live", cast.State);
        Assert.Empty(cast.Drives);
        Assert.Equal(10, cast.Plays.Count);
        Assert.Equal(Enumerable.Range(101, 10).Select(n => (long)n), cast.Plays.Select(p => p.Sequence));
        Assert.All(cast.Plays, p => Assert.Null(p.SourceDriveId));

        // Nothing of football's is stated on a basketball play.
        Assert.All(cast.Plays, p => Assert.Null(p.Yardage));
        Assert.All(cast.Plays, p => Assert.Null(p.Start));
        Assert.All(cast.Plays, p => Assert.Null(p.YardsAfterCatch));

        Assert.Equal([0, 0, 0, 2], cast.HomeLinescore);
        Assert.Equal("0:45 - 4th", cast.StatusDetail);
    }

    [Fact]
    public void ParseGamecast_ReadsAMadeTwoWithItsPlaceShooterAndAssist()
    {
        var play = Court().Plays.Single(p => p.SourcePlayId == "900000001102");

        Assert.Equal("Jump Shot", play.Type);
        Assert.Equal("902", play.SourceTeamId);
        Assert.True(play.IsShot);
        Assert.True(play.IsScoring);
        Assert.Equal(2, play.ScoreValue);
        Assert.Equal(2, play.PointsAttempted);
        Assert.Equal((11, 14), (play.CoordX, play.CoordY));
        Assert.Equal(("9100021", "9100022"), (play.SourceAthleteId, play.AssistAthleteId));
        Assert.Equal((0, 2), (play.HomeScore, play.AwayScore));
        Assert.Equal(1, play.Period);
        Assert.Equal(701, play.ClockSeconds);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 0, 10, 52, TimeSpan.Zero), play.Wallclock);
    }

    /// <summary>A missed three: no points, worth three, from the corner, one player named.</summary>
    [Fact]
    public void ParseGamecast_ReadsAMissedThreeAsAShotWorthThreeThatScoredNothing()
    {
        var play = Court().Plays.Single(p => p.SourcePlayId == "900000001103");

        Assert.True(play.IsShot);
        Assert.False(play.IsScoring);
        Assert.Equal(0, play.ScoreValue);
        Assert.Equal(3, play.PointsAttempted);
        Assert.Equal((3, 4), (play.CoordX, play.CoordY));
        Assert.Equal(("9100011", (string?)null), (play.SourceAthleteId, play.AssistAthleteId));
    }

    /// <summary>
    /// A free throw is a shot worth one with no place on the court: ESPN's sentinel coordinate is
    /// read as none, made or missed.
    /// </summary>
    [Fact]
    public void ParseGamecast_ReadsAFreeThrowsSentinelCoordinateAsNoPlace()
    {
        var plays = Court().Plays.ToDictionary(p => p.SourcePlayId);

        var made = plays["900000001107"];
        Assert.True(made.IsShot);
        Assert.True(made.IsScoring);
        Assert.Equal((1, 1), (made.ScoreValue, made.PointsAttempted));
        Assert.Equal(((int?)null, (int?)null), (made.CoordX, made.CoordY));

        var missed = plays["900000001108"];
        Assert.True(missed.IsShot);
        Assert.False(missed.IsScoring);
        Assert.Equal((0, 1), (missed.ScoreValue, missed.PointsAttempted));
        Assert.Null(missed.CoordX);
    }

    /// <summary>
    /// No turnover or penalty flag is set on a basketball play, so both are read from the type: a
    /// turnover's names it (over two lines, which the type is read as one), a foul's names a foul.
    /// Neither is a shot, and a rebound is neither.
    /// </summary>
    [Fact]
    public void ParseGamecast_ReadsATurnoverAndAFoulFromTheirTypes()
    {
        var plays = Court().Plays.ToDictionary(p => p.SourcePlayId);

        var turnover = plays["900000001105"];
        Assert.True(turnover.IsTurnover);
        Assert.False(turnover.IsPenalty);
        Assert.False(turnover.IsShot);
        Assert.Equal("Bad Pass Turnover", turnover.Type);
        Assert.Equal(("9100021", "9100012"), (turnover.SourceAthleteId, turnover.AssistAthleteId));

        var foul = plays["900000001106"];
        Assert.True(foul.IsPenalty);
        Assert.False(foul.IsTurnover);
        Assert.Equal("901", foul.SourceTeamId);

        var rebound = plays["900000001104"];
        Assert.False(rebound.IsTurnover || rebound.IsPenalty || rebound.IsShot);
        Assert.Equal((6, 5), (rebound.CoordX, rebound.CoordY));
        Assert.Equal(0, rebound.PointsAttempted);
    }

    /// <summary>Where a play does state the flags, they stand over its type.</summary>
    [Fact]
    public void ParseGamecast_TakesAStatedTurnoverFlagOverTheType()
    {
        const string summary = """
            { "plays": [
              { "id": "a", "sequenceNumber": "1", "type": { "text": "Lost Ball Turnover" }, "isTurnover": false },
              { "id": "b", "sequenceNumber": "2", "type": { "text": "Kicked Ball Violation" }, "isTurnover": true, "isPenalty": true }
            ] }
            """;

        var plays = EspnStatsAdapter.ParseGamecast(JsonDocument.Parse(summary).RootElement, GameId).Plays.ToDictionary(p => p.SourcePlayId);

        Assert.False(plays["a"].IsTurnover);
        Assert.True(plays["b"].IsTurnover);
        Assert.True(plays["b"].IsPenalty);
    }

    /// <summary>The last minute is stated in seconds and tenths: "45.2" is 45 seconds left.</summary>
    [Fact]
    public void ParseGamecast_ReadsASubMinuteClockAsItsWholeSeconds()
    {
        var play = Court().Plays.Single(p => p.SourcePlayId == "900000001109");

        Assert.Equal(4, play.Period);
        Assert.Equal("45.2", play.Clock);
        Assert.Equal(45, play.ClockSeconds);
        Assert.Equal((2, 3), (play.HomeScore, play.AwayScore));
    }

    /// <summary>
    /// The m:ss reading is unchanged, and the seconds-and-tenths reading takes nothing that is not a
    /// clock under a minute.
    /// </summary>
    [Theory]
    [InlineData("10:06", 606)]
    [InlineData("0:07", 7)]
    [InlineData("45.2", 45)]
    [InlineData("0.0", 0)]
    [InlineData("9.95", 9)]
    [InlineData("75.0", null)]
    [InlineData("-3.1", null)]
    [InlineData("45", null)]
    [InlineData("1:2:3", null)]
    [InlineData("", null)]
    public void ParseGamecast_ReadsAClockToTheSecondsLeftOrToNothing(string clock, int? seconds)
    {
        var summary = $$"""{ "plays": [ { "id": "c", "sequenceNumber": "1", "clock": { "displayValue": "{{clock}}" } } ] }""";

        var play = Assert.Single(EspnStatsAdapter.ParseGamecast(JsonDocument.Parse(summary).RootElement, GameId).Plays);

        Assert.Equal(seconds, play.ClockSeconds);
    }

    /// <summary>
    /// A play that acts for nobody — the jump ball here, an end of period — has no <c>team</c>, and
    /// reads as no side; a timeout names no player.
    /// </summary>
    [Fact]
    public void ParseGamecast_ReadsAPlayWithoutATeamAsNoSide_AndATimeoutAsNamingNobody()
    {
        var plays = Court().Plays.ToDictionary(p => p.SourcePlayId);

        var jump = plays["900000001101"];
        Assert.Null(jump.SourceTeamId);
        Assert.Null(jump.CoordX);
        Assert.Equal("9100021", jump.SourceAthleteId);

        var timeout = plays["900000001110"];
        Assert.Equal("902", timeout.SourceTeamId);
        Assert.Equal(((string?)null, (string?)null), (timeout.SourceAthleteId, timeout.AssistAthleteId));
        Assert.False(timeout.IsShot);
    }

    /// <summary>Win probability is paired by play id, as football's is; a play without a row has none.</summary>
    [Fact]
    public void ParseGamecast_PairsABasketballPlaysWinProbabilityByPlayId()
    {
        var plays = Court().Plays.ToDictionary(p => p.SourcePlayId);

        Assert.Equal(0.463m, plays["900000001102"].HomeWinPct);
        Assert.Equal(0.318m, plays["900000001109"].HomeWinPct);
        Assert.Null(plays["900000001104"].HomeWinPct);
        Assert.DoesNotContain("900000009999", plays.Keys);
    }

    /// <summary>The NBA's summary and probabilities are asked at basketball's path, one request each.</summary>
    [Fact]
    public async Task FetchGamecastAsync_ReadsAnNbaSummaryAtBasketballsPath()
    {
        var summary = Fixtures.Text("espn.nba.summary.json");
        var handler = new StubHttp(url => url.Contains("/probabilities") ? """{ "count": 0, "items": [] }""" : summary);
        IGamecastSource source = new EspnStatsAdapter(
            handler.Client("https://site.api.espn.com/apis/site/v2/sports/"), NullLogger<EspnStatsAdapter>.Instance, TimeProvider.System);

        var cast = await source.FetchGamecastAsync("nba", "900000001", CancellationToken.None);
        var rows = await source.FetchProbabilitiesAsync("nba", "900000001", CancellationToken.None);

        Assert.Equal(
            [
                "https://site.api.espn.com/apis/site/v2/sports/basketball/nba/summary?event=900000001",
                "https://sports.core.api.espn.com/v2/sports/basketball/leagues/nba/events/900000001/competitions/900000001/probabilities?limit=1000"
            ],
            handler.Urls);
        Assert.Equal(10, cast!.Plays.Count);
        Assert.Empty(rows);

        // Nothing from the core page: the summary's own win probability stands.
        Assert.Equal(0.463m, EspnStatsAdapter.MergeProbabilities(cast, rows).Plays.Single(p => p.SourcePlayId == "900000001102").HomeWinPct);
    }

    [Fact]
    public void ParseProbabilities_KeysEachRowByThePlayInItsRef()
    {
        var rows = EspnStatsAdapter.ParseProbabilities(Fixtures.Json("espn.probabilities.json"));

        Assert.Equal(5, rows.Count);

        var row = rows["40187303240"];
        Assert.Equal("40187303240", row.SourcePlayId);
        Assert.Equal(0.7331m, row.HomeWinPct);
        Assert.Equal(0.5211m, row.SpreadCoverPctHome);
        Assert.Equal(0.4998m, row.TotalOverPct);
    }

    [Fact]
    public void MergeProbabilities_FillsTheSpreadAndTotalOntoTheirPlays()
    {
        var rows = EspnStatsAdapter.ParseProbabilities(Fixtures.Json("espn.probabilities.json"));
        var plays = EspnStatsAdapter.MergeProbabilities(Live(), rows).Plays.ToDictionary(p => p.SourcePlayId);

        Assert.Equal(0.5211m, plays["40187303240"].SpreadCoverPctHome);
        Assert.Equal(0.4998m, plays["40187303240"].TotalOverPct);
        Assert.Equal(0.5119m, plays["40187303263"].SpreadCoverPctHome);
        Assert.Equal(0.7331m, plays["40187303240"].HomeWinPct);

        // A play the page did not cover keeps what it had.
        Assert.Null(plays["4018730321318"].SpreadCoverPctHome);
    }

    [Fact]
    public void ParseProbabilities_AnEmptyPageIsAnEmptyMap()
    {
        using var doc = JsonDocument.Parse("""{ "count": 0, "items": [] }""");

        Assert.Empty(EspnStatsAdapter.ParseProbabilities(doc.RootElement));
    }

    private static (IGamecastSource Source, StubHttp Handler) Adapter()
    {
        var summary = Fixtures.Text("espn.summary.live.json");
        var probs = Fixtures.Text("espn.probabilities.json");
        var handler = new StubHttp(url => url.Contains("/probabilities") ? probs : summary);
        var http = handler.Client("https://site.api.espn.com/apis/site/v2/sports/");

        return (new EspnStatsAdapter(http, NullLogger<EspnStatsAdapter>.Instance, TimeProvider.System), handler);
    }

    [Fact]
    public async Task FetchGamecastAsync_ReadsTheSummaryForTheGame()
    {
        var (source, handler) = Adapter();

        var cast = await source.FetchGamecastAsync("nfl", GameId, CancellationToken.None);

        Assert.Equal(["https://site.api.espn.com/apis/site/v2/sports/football/nfl/summary?event=401873032"], handler.Urls);
        Assert.NotNull(cast);
        Assert.Equal(9, cast.Plays.Count);
    }

    /// <summary>
    /// One summary, read once, for both the plays and the live box score — the box parsed by the
    /// results pass's own parse, and stating no game: a live summary's status and score are the
    /// scoreboard pass's, not the box's.
    /// </summary>
    [Fact]
    public async Task FetchGamecastWithBoxAsync_ReadsOneSummaryForThePlaysAndTheBox()
    {
        var (source, handler) = Adapter();

        var read = await source.FetchGamecastWithBoxAsync("nfl", GameId, CancellationToken.None);

        Assert.Equal(["https://site.api.espn.com/apis/site/v2/sports/football/nfl/summary?event=401873032"], handler.Urls);
        Assert.NotNull(read);
        Assert.Equal(9, read.Gamecast.Plays.Count);

        Assert.Empty(read.Box.Games);
        Assert.Empty(read.Box.Lines);
        Assert.Equal(0, read.Box.Cost.Requests);
        Assert.Equal(4, read.Box.Players.Count);
        Assert.Equal(4, read.Box.PlayerStats.Count);
        Assert.All(read.Box.PlayerStats, st => Assert.Equal(GameId, st.SourceGameId));

        var herbert = read.Box.PlayerStats.Single(st => st.SourcePlayerId == "4038941");
        Assert.Equal("24", herbert.SourceTeamId);
        Assert.Contains("\"YDS\":\"76\"", herbert.StatLineJson);
    }

    [Fact]
    public async Task FetchProbabilitiesAsync_ReadsTheCorePageWhole()
    {
        var (source, handler) = Adapter();

        var rows = await source.FetchProbabilitiesAsync("nfl", GameId, CancellationToken.None);

        Assert.Equal(
            ["https://sports.core.api.espn.com/v2/sports/football/leagues/nfl/events/401873032/competitions/401873032/probabilities?limit=1000"],
            handler.Urls);
        Assert.Equal(5, rows.Count);
    }

    /// <summary>The day's board, then the one game's summary — never every final on the day.</summary>
    [Fact]
    public async Task FetchBoxScoreAsync_ReadsTheBoardThenOnlyThatGamesSummary()
    {
        var board = Fixtures.Text("espn.scoreboard.json");
        var summary = Fixtures.Text("espn.summary.json");
        var handler = new StubHttp(url => url.Contains("/scoreboard") ? board : summary);
        var http = handler.Client("https://site.api.espn.com/apis/site/v2/sports/");
        IGamecastSource source = new EspnStatsAdapter(http, NullLogger<EspnStatsAdapter>.Instance, TimeProvider.System);

        var final = await source.FetchBoxScoreAsync("mlb", new DateOnly(2026, 9, 20), "401816200", CancellationToken.None);

        Assert.Equal("401816200", Assert.Single(final.Games).SourceGameId);
        Assert.Contains("baseball/mlb/scoreboard?dates=20260920", handler.Urls[0]);
        Assert.Contains("baseball/mlb/summary?event=401816200", handler.Urls[1]);
        Assert.DoesNotContain(handler.Urls, u => u.Contains("summary?event=401816201"));

        handler.Asked.Clear();

        // Not final on the board: nothing to write, and no summary asked for.
        var scheduled = await source.FetchBoxScoreAsync("mlb", new DateOnly(2026, 9, 20), "401816201", CancellationToken.None);

        Assert.Empty(scheduled.Games);
        Assert.Single(handler.Urls);
    }

    [Fact]
    public async Task Fetch_ALeagueThePortCannotAddressCostsNoRequest()
    {
        var (source, handler) = Adapter();

        Assert.Null(await source.FetchGamecastAsync("cricket", GameId, CancellationToken.None));
        Assert.Empty(await source.FetchProbabilitiesAsync("cricket", GameId, CancellationToken.None));
        Assert.Empty(handler.Urls);
    }

    [Fact]
    public void ParseGamecast_ReadsAFinalsLinescoreAndStatusLineFromTheHeader()
    {
        var cast = EspnStatsAdapter.ParseGamecast(Fixtures.Json("espn.summary.final.json"), "401872999");

        // The summary states a period's points as a string, and overtime is a fifth period.
        Assert.Equal("final", cast.State);
        Assert.Equal([7, 3, 0, 10, 0], cast.HomeLinescore);
        Assert.Equal([0, 10, 7, 3, 3], cast.AwayLinescore);
        Assert.Equal("Final/OT", cast.StatusDetail);
        Assert.DoesNotContain(cast.Drives, d => d.IsCurrent);
        Assert.Equal(4, cast.Plays.Count);
    }

    [Fact]
    public void ParseGamecast_HasNoLinescoreWhereTheHeaderCarriesNone()
    {
        // The live capture's header names the score but not the periods.
        var cast = Live();

        Assert.Null(cast.HomeLinescore);
        Assert.Null(cast.AwayLinescore);
        Assert.Equal("8:26 - 2nd", cast.StatusDetail);
    }
}
