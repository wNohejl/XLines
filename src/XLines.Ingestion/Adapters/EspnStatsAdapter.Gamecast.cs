using System.Globalization;
using System.Text.Json;
using XLines.Core.Analytics;
using XLines.Core.Contracts;
using Microsoft.Extensions.Logging;

namespace XLines.Ingestion.Adapters;

/// <summary>
/// A provider of play-by-play for one game in progress: the gamecast, and the per-play
/// probabilities that go with it.
///
/// <para>
/// Its own port rather than two more methods on <see cref="IStatsSource"/>: the stats source
/// is a slate-at-a-time job's port, and this is a one-game-at-a-time feed's (spec §6.3). The
/// feed depends on this, so a test can hand it a fake that states any game it likes.
/// </para>
/// </summary>
public interface IGamecastSource
{
    string Key { get; }

    /// <summary>
    /// The game's drives and plays as the provider states them now, with win probability on
    /// each play it has one for. Null when this source cannot address the league.
    /// </summary>
    Task<CanonicalGamecast?> FetchGamecastAsync(string sportKey, string sourceGameId, CancellationToken ct);

    /// <summary>
    /// The gamecast and the game's live box score, both from the one document — the request
    /// <see cref="FetchGamecastAsync"/> makes, and no other. The box is the players and their
    /// lines only: it states no game, because a live summary's status and score are the
    /// scoreboard pass's to write, and no closing line, because the game has not closed. Null
    /// when this source cannot address the league.
    /// </summary>
    Task<GamecastRead?> FetchGamecastWithBoxAsync(string sportKey, string sourceGameId, CancellationToken ct);

    /// <summary>
    /// Every per-play probability row the provider holds for the game, keyed by play id —
    /// what <see cref="EspnStatsAdapter.MergeProbabilities"/> lays onto a gamecast. Empty when
    /// this source cannot address the league.
    /// </summary>
    Task<IReadOnlyDictionary<string, CanonicalPlayProbability>> FetchProbabilitiesAsync(
        string sportKey, string sourceGameId, CancellationToken ct);

    /// <summary>
    /// One game's box score, exactly as <see cref="IStatsSource.FetchBoxScoresAsync"/> states a
    /// day's — the game's scoreboard row, its players' lines and the line it closed at — for the
    /// feed to write once when the game it was following goes final, without walking the slate.
    /// Empty when the game is not final on the provider, or this source cannot address the league.
    /// </summary>
    Task<StatsFetchResult> FetchBoxScoreAsync(
        string sportKey, DateOnly date, string sourceGameId, CancellationToken ct);

    /// <summary>
    /// The game's situation as the provider's fastest document states it: which play was the last.
    /// Null when this source has no such document, or cannot address the league — then the feed
    /// waits for the summary, as it did before there was one. A default, so a port that has no lead
    /// need not say so.
    /// </summary>
    Task<CoreSituation?> FetchSituationAsync(string sportKey, string sourceGameId, CancellationToken ct)
        => Task.FromResult<CoreSituation?>(null);

    /// <summary>
    /// One play, by the provider's id, read on its own ahead of the summary that will list it: the
    /// fields the summary states, as far as the play's own document states them (no win
    /// probability). Null when this source cannot read one play alone.
    /// </summary>
    Task<CanonicalPlay?> FetchPlayAsync(string sportKey, string sourceGameId, string playId, CancellationToken ct)
        => Task.FromResult<CanonicalPlay?>(null);
}

/// <summary>
/// The core API's situation for a game in play, as far as the feed reads it: the last play it names
/// (<c>lastPlay.$ref</c>, by its id), or null when it names none yet.
/// </summary>
public sealed record CoreSituation(string? LastPlayId);

/// <summary>
/// One summary read two ways: the drives and plays, and the box score as the results pass parses
/// it — players and their lines, with no game rows and no lines (see
/// <see cref="IGamecastSource.FetchGamecastWithBoxAsync"/>). The box's cost is nought: its one
/// request is the gamecast's.
/// </summary>
public record GamecastRead(CanonicalGamecast Gamecast, StatsFetchResult Box);

/// <summary>
/// One play's probabilities from ESPN's core API.
///
/// <para>
/// Every value is a fraction from 0 to 1, as ESPN states it (0.7331, not 73.31), and is kept
/// that way: a percentage is a rendering. <see cref="SpreadCoverPctHome"/> is the chance the
/// home side covers the spread ESPN's book has posted, and <see cref="TotalOverPct"/> the
/// chance the game goes over its total — closing-line context nothing else on the desk has
/// (spec §4.3).
/// </para>
/// </summary>
public record CanonicalPlayProbability(
    string SourcePlayId,
    decimal? HomeWinPct,
    decimal? SpreadCoverPctHome,
    decimal? TotalOverPct);

/// <summary>
/// The gamecast half of the ESPN port: the summary's drives, plays and win probability, and
/// the core API's per-play probabilities (spec §4.2, §4.3).
///
/// <para>
/// The summary is the whole game in one document, so one request draws everything the window
/// shows. It is also heavy — over half a megabyte for a finished NFL game — which is why it is
/// fetched for the game the operator has open and never for the slate.
/// </para>
///
/// <para>
/// Two quirks of the live shape the parse has to absorb. While a drive is the latest one ESPN
/// sends it twice, as <c>drives.current</c> and again as the last of <c>drives.previous</c>;
/// the drive and its plays are emitted once, marked current. And a play's win probability is
/// not on the play: it is in <c>winprobability[]</c>, paired by <c>playId</c>.
/// </para>
///
/// <para>
/// Basketball's summary has no drives. Its plays are one flat <c>plays[]</c> at the top, each with
/// the place on the court it happened, what the shot was worth and who took it, and its win
/// probability in the same <c>winprobability[]</c>; so one summary is still the whole game.
/// </para>
/// </summary>
public partial class EspnStatsAdapter : IGamecastSource
{
    public async Task<CanonicalGamecast?> FetchGamecastAsync(
        string sportKey, string sourceGameId, CancellationToken ct)
    {
        // MMA has no summary; a card has no drives.
        if (FightSports.IsFight(sportKey) || MapPath(sportKey) is not { } path)
            return null;

        using var doc = await GetSummaryAsync(path, sourceGameId, ct);

        return ParseGamecast(doc.RootElement, sourceGameId);
    }

    public async Task<GamecastRead?> FetchGamecastWithBoxAsync(
        string sportKey, string sourceGameId, CancellationToken ct)
    {
        if (FightSports.IsFight(sportKey) || MapPath(sportKey) is not { } path)
            return null;

        using var doc = await GetSummaryAsync(path, sourceGameId, ct);

        // The results pass's own parse, on the same document it would read at the final.
        var players = new List<CanonicalPlayer>();
        var stats = new List<CanonicalPlayerStat>();
        ParseBoxScore(doc.RootElement, sportKey, sourceGameId, players, stats);

        // The game's context rides with the box, from the same document, as the final's does. A
        // summary read mid-game may still state what a final has dropped — the weather, the
        // predictor — and the writer keeps whatever an earlier read stored that a later one omits.
        var context = ParseGameContext(doc.RootElement, sportKey, sourceGameId);

        return new GamecastRead(
            ParseGamecast(doc.RootElement, sourceGameId),
            new StatsFetchResult([], players, stats, new FetchCost(0))
            {
                GameContexts = context is null ? null : [context]
            });
    }

    public async Task<IReadOnlyDictionary<string, CanonicalPlayProbability>> FetchProbabilitiesAsync(
        string sportKey, string sourceGameId, CancellationToken ct)
    {
        if (FightSports.IsFight(sportKey)
            || MapPath(sportKey) is not { } path
            || path.Split('/') is not [var sport, var league])
            return new Dictionary<string, CanonicalPlayProbability>();

        // One page, whole: a long NFL game is under two hundred plays and an NBA game about five
        // hundred, and the default page of twenty-five would make a game a dozen requests or twenty.
        var url = $"https://sports.core.api.espn.com/v2/sports/{sport}/leagues/{league}"
                  + $"/events/{sourceGameId}/competitions/{sourceGameId}/probabilities?limit=1000";

        using var doc = await GetJsonAsync(url, ct);

        return ParseProbabilities(doc.RootElement);
    }

    /// <summary>
    /// The summary, from <see cref="SummaryHost"/> when one is set and from the client's own host
    /// when it is not, or while that host is passed over after a failure.
    ///
    /// <para>
    /// A failure there falls back to the client's own host. A feed read (<see cref="GamecastRequest"/>)
    /// is asked once with a short timeout, and asking a second host straight away would be the retry
    /// it is promised it does not get, and twice its timeout: so it fails as it would have, and the
    /// host is passed over for <see cref="SummaryHostRest"/>, the feed's next reads going to the
    /// client's own. Any other read asks the client's own host at once. A caller's cancellation is
    /// not a failure.
    /// </para>
    /// </summary>
    private async Task<JsonDocument> GetSummaryAsync(string path, string sourceGameId, CancellationToken ct)
    {
        var relative = $"{path}/summary?event={sourceGameId}";
        var now = clock.GetUtcNow();

        if (SummaryHost is not { } host || (DownUntil is { } down && now < down))
            return await GetJsonAsync(relative, ct);

        try
        {
            return await GetJsonAsync($"https://{host}/apis/site/v2/sports/{relative}", ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            DownUntil = now + SummaryHostRest;
            logger.LogWarning("{Source}: summary {GameId} from {Host} failed ({Error}); the summary is read from {Fallback} for {Rest}",
                SourceKey, sourceGameId, host, ex.Message, http.BaseAddress?.Host, SummaryHostRest);

            if (GamecastRequest.Current is not null)
                throw;

            return await GetJsonAsync(relative, ct);
        }
    }

    /// <summary>How long the configured summary host is passed over after it failed.</summary>
    internal static readonly TimeSpan SummaryHostRest = TimeSpan.FromMinutes(5);

    /// <summary>Until when the configured summary host is passed over: the pacer's, process-wide, where there is one.</summary>
    private DateTimeOffset? DownUntil
    {
        get => pacer is not null ? pacer.SummaryHostDownUntil : _downUntil;
        set
        {
            if (pacer is not null)
                pacer.SummaryHostDownUntil = value;
            else
                _downUntil = value;
        }
    }

    private DateTimeOffset? _downUntil;

    public async Task<CoreSituation?> FetchSituationAsync(string sportKey, string sourceGameId, CancellationToken ct)
    {
        if (CoreCompetition(sportKey, sourceGameId) is not { } competition)
            return null;

        using var doc = await GetJsonAsync($"{competition}/situation", ct);

        return ParseSituation(doc.RootElement);
    }

    public async Task<CanonicalPlay?> FetchPlayAsync(string sportKey, string sourceGameId, string playId, CancellationToken ct)
    {
        if (CoreCompetition(sportKey, sourceGameId) is not { } competition
            || playId.Length == 0 || !playId.All(char.IsAsciiDigit))
            return null;

        using var doc = await GetJsonAsync($"{competition}/plays/{playId}", ct);

        return ParseCorePlay(doc.RootElement, court: MapPath(sportKey)!.StartsWith("basketball/", StringComparison.Ordinal));
    }

    /// <summary>The core API's address for a game: <c>…/events/{id}/competitions/{id}</c>, or null for a league it does not narrate.</summary>
    private string? CoreCompetition(string sportKey, string sourceGameId)
        => !FightSports.IsFight(sportKey)
           && MapPath(sportKey) is { } path
           && path.Split('/') is [var sport, var league]
           && sourceGameId.Length > 0 && sourceGameId.All(char.IsAsciiDigit)
            ? $"https://sports.core.api.espn.com/v2/sports/{sport}/leagues/{league}/events/{sourceGameId}/competitions/{sourceGameId}"
            : null;

    /// <summary>The situation's last play, by the id its <c>lastPlay.$ref</c> ends in.</summary>
    internal static CoreSituation ParseSituation(JsonElement root)
        => new(root.TryGetProperty("lastPlay", out var last) ? GamecastJson.RefTail(GamecastJson.Str(last, "$ref")) : null);

    /// <summary>
    /// One play from the core API (<c>…/competitions/{id}/plays/{playId}</c>), read as the summary's
    /// copy of it is (<see cref="ReadPlay"/>, <see cref="ReadCourtPlay"/>). The core document names a
    /// team, an athlete or a drive by a <c>$ref</c> where the summary gives an id, so the id is taken
    /// from the link's last segment rather than the link followed: one request a play, never three.
    /// Football's drive is the one its <c>drive.$ref</c> names; win probability is not on the play,
    /// and its <c>modified</c> is to the minute, so neither is read — the summary brings both.
    /// </summary>
    internal static CanonicalPlay? ParseCorePlay(JsonElement p, bool court)
    {
        if (p.ValueKind != JsonValueKind.Object || ReadCommonPlay(p, new Dictionary<string, decimal>(), new HashSet<string>()) is not { } play)
            return null;

        play = play with { Modified = null };

        if (court)
        {
            var type = GamecastJson.OneLine(play.Type);
            var (x, y) = GamecastJson.Coordinate(p);
            var (athlete, assist) = GamecastJson.Participants(p);

            return play with
            {
                Type = type,
                IsTurnover = GamecastJson.Flag(p, "isTurnover")
                             ?? type?.Contains("Turnover", StringComparison.OrdinalIgnoreCase) == true,
                IsPenalty = GamecastJson.Flag(p, "isPenalty")
                            ?? type?.Contains("Foul", StringComparison.OrdinalIgnoreCase) == true,
                SourceTeamId = GamecastJson.TeamId(p, "team"),
                CoordX = x,
                CoordY = y,
                ScoreValue = GamecastJson.Int(p, "scoreValue"),
                PointsAttempted = GamecastJson.Int(p, "pointsAttempted"),
                IsShot = GamecastJson.Bool(p, "shootingPlay"),
                SourceAthleteId = athlete,
                AssistAthleteId = assist
            };
        }

        return play with
        {
            SourceDriveId = p.TryGetProperty("drive", out var drive) ? GamecastJson.RefTail(GamecastJson.Str(drive, "$ref")) : null,
            IsTurnover = GamecastJson.Bool(p, "isTurnover"),
            IsPenalty = GamecastJson.Bool(p, "isPenalty"),
            Yardage = GamecastJson.Int(p, "statYardage"),
            SourceTeamId = GamecastJson.Offence(p),
            Start = GamecastJson.Situation(p, "start"),
            End = GamecastJson.Situation(p, "end"),
            YardsAfterCatch = GamecastJson.Int(p, "yardsAfterCatch")
        };
    }

    /// <summary>
    /// The drives, in the order ESPN lists them, and every play in them once, in sequence
    /// order. Basketball has no drives: its summary lists every play at the top, in
    /// <c>plays[]</c>, and those are read instead, each under no drive (<see cref="ReadCourtPlay"/>).
    /// Drives win where a summary states both, so football reads exactly as it did. A summary with
    /// neither — a game not started, or a sport ESPN does not narrate play by play — is an empty
    /// gamecast rather than an error.
    /// </summary>
    internal static CanonicalGamecast ParseGamecast(JsonElement root, string sourceGameId)
    {
        var competition = root.TryGetProperty("header", out var header)
                          && header.TryGetProperty("competitions", out var comps)
                          && comps.ValueKind == JsonValueKind.Array
                          && comps.GetArrayLength() > 0
            ? comps[0]
            : default;

        var state = competition.ValueKind == JsonValueKind.Object ? ReadStatus(competition) : null;

        var winPct = new Dictionary<string, decimal>();

        if (root.TryGetProperty("winprobability", out var wp) && wp.ValueKind == JsonValueKind.Array)
        {
            foreach (var row in wp.EnumerateArray())
            {
                if (GamecastJson.Str(row, "playId") is { } id && GamecastJson.Dec(row, "homeWinPercentage") is { } pct)
                    winPct[id] = pct;
            }
        }

        // ESPN's own scoring list, which a play's scoringPlay flag should agree with; either is
        // enough to mark it.
        var scoringIds = new HashSet<string>();

        if (root.TryGetProperty("scoringPlays", out var scoring) && scoring.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in scoring.EnumerateArray())
            {
                if (GamecastJson.Str(s, "id") is { } id)
                    scoringIds.Add(id);
            }
        }

        var driveNodes = new List<JsonElement>();
        string? currentId = null;

        if (root.TryGetProperty("drives", out var drives) && drives.ValueKind == JsonValueKind.Object)
        {
            if (drives.TryGetProperty("previous", out var previous) && previous.ValueKind == JsonValueKind.Array)
                driveNodes.AddRange(previous.EnumerateArray());

            if (drives.TryGetProperty("current", out var current) && current.ValueKind == JsonValueKind.Object)
            {
                currentId = GamecastJson.Str(current, "id");

                // The current drive is usually also the last previous one; read it from
                // current, which is the fresher copy, in the place previous gave it.
                var at = driveNodes.FindIndex(d => currentId is not null && GamecastJson.Str(d, "id") == currentId);

                if (at >= 0)
                    driveNodes[at] = current;
                else
                    driveNodes.Add(current);
            }
        }

        var parsedDrives = new List<CanonicalDrive>();
        var plays = new Dictionary<string, CanonicalPlay>();

        foreach (var node in driveNodes)
        {
            if (GamecastJson.Str(node, "id") is not { } driveId || parsedDrives.Any(d => d.SourceDriveId == driveId))
                continue;

            parsedDrives.Add(ReadDrive(node, driveId, parsedDrives.Count + 1, driveId == currentId));

            if (!node.TryGetProperty("plays", out var playNodes) || playNodes.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var p in playNodes.EnumerateArray())
            {
                if (ReadPlay(p, driveId, winPct, scoringIds) is { } play)
                    plays[play.SourcePlayId] = play;
            }
        }

        // No drives read: the driveless shape, basketball's, with its plays at the top. A play
        // listed twice keeps its later listing, as a drive's plays do.
        if (parsedDrives.Count == 0
            && root.TryGetProperty("plays", out var courtPlays)
            && courtPlays.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in courtPlays.EnumerateArray())
            {
                if (ReadCourtPlay(p, winPct, scoringIds) is { } play)
                    plays[play.SourcePlayId] = play;
            }
        }

        var (homeLines, awayLines) = HeaderLinescores(competition);

        return new CanonicalGamecast(
            sourceGameId,
            state,
            parsedDrives,
            plays.Values.OrderBy(p => p.Sequence).ToList(),
            homeLines,
            awayLines,
            HeaderStatusDetail(competition));
    }

    /// <summary>
    /// Each side's points by period from the header. The summary states a period as
    /// <c>{"displayValue":"7"}</c> where the scoreboard states <c>{"value":7.0}</c>, so either is
    /// read. A side with no periods, or one it cannot read whole, is null, as
    /// <see cref="ReadLinescore"/> has it: a hole would put one period's points under another.
    /// </summary>
    private static (IReadOnlyList<int>? Home, IReadOnlyList<int>? Away) HeaderLinescores(JsonElement competition)
    {
        if (competition.ValueKind != JsonValueKind.Object
            || !competition.TryGetProperty("competitors", out var competitors)
            || competitors.ValueKind != JsonValueKind.Array)
            return (null, null);

        IReadOnlyList<int>? home = null, away = null;

        foreach (var c in competitors.EnumerateArray())
        {
            if (!c.TryGetProperty("linescores", out var lines) || lines.ValueKind != JsonValueKind.Array || lines.GetArrayLength() == 0)
                continue;

            var values = lines.EnumerateArray()
                .Select(line => GamecastJson.Dec(line, "value") ?? GamecastJson.Dec(line, "displayValue"))
                .ToList();

            IReadOnlyList<int>? points = values.All(v => v is not null)
                ? values.Select(v => (int)Math.Round(v!.Value)).ToList()
                : null;

            switch (GamecastJson.Str(c, "homeAway"))
            {
                case "home": home = points; break;
                case "away": away = points; break;
            }
        }

        return (home, away);
    }

    /// <summary>The header's short status line — "Final/OT" — cut to the column, or null.</summary>
    private static string? HeaderStatusDetail(JsonElement competition)
        => competition.ValueKind == JsonValueKind.Object
           && competition.TryGetProperty("status", out var status)
           && status.ValueKind == JsonValueKind.Object
           && status.TryGetProperty("type", out var type)
            ? Fit(GamecastJson.Str(type, "shortDetail"), Core.Entities.Game.StatusDetailLength)
            : null;

    /// <summary>
    /// The core API's probability rows, keyed by play. A row names its play only by
    /// <c>play.$ref</c> (<c>…/plays/4018730321?lang=en</c>), so the id is that URL's last path
    /// segment. Values are kept as ESPN's 0–1 fractions.
    /// </summary>
    internal static IReadOnlyDictionary<string, CanonicalPlayProbability> ParseProbabilities(JsonElement root)
    {
        var rows = new Dictionary<string, CanonicalPlayProbability>();

        if (!root.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            return rows;

        foreach (var item in items.EnumerateArray())
        {
            if (!item.TryGetProperty("play", out var play) || GamecastJson.RefTail(GamecastJson.Str(play, "$ref")) is not { } playId)
                continue;

            rows[playId] = new CanonicalPlayProbability(
                playId,
                GamecastJson.Dec(item, "homeWinPercentage"),
                GamecastJson.Dec(item, "spreadCoverProbHome"),
                GamecastJson.Dec(item, "totalOverProb"));
        }

        return rows;
    }

    /// <summary>
    /// The gamecast with the core API's spread-cover and total-over probabilities laid onto the
    /// plays they belong to. The summary's win probability stands where it has one; the core
    /// row's fills it where it does not. A play with no row keeps what it had.
    /// </summary>
    public static CanonicalGamecast MergeProbabilities(
        CanonicalGamecast gamecast, IReadOnlyDictionary<string, CanonicalPlayProbability> probabilities)
    {
        if (probabilities.Count == 0)
            return gamecast;

        var plays = gamecast.Plays
            .Select(p => probabilities.TryGetValue(p.SourcePlayId, out var row)
                ? p with
                {
                    HomeWinPct = p.HomeWinPct ?? row.HomeWinPct,
                    SpreadCoverPctHome = row.SpreadCoverPctHome ?? p.SpreadCoverPctHome,
                    TotalOverPct = row.TotalOverPct ?? p.TotalOverPct
                }
                : p)
            .ToList();

        return gamecast with { Plays = plays };
    }

    private static CanonicalDrive ReadDrive(JsonElement node, string driveId, int sequence, bool isCurrent)
    {
        var start = node.TryGetProperty("start", out var s) ? s : default;
        var end = node.TryGetProperty("end", out var e) ? e : default;

        return new CanonicalDrive(
            driveId,
            sequence,
            node.TryGetProperty("team", out var team) ? GamecastJson.Str(team, "id") : null,
            GamecastJson.Str(node, "description"),
            // "Field Goal" reads where "FG" does not; the code is the fallback.
            GamecastJson.Str(node, "displayResult") ?? GamecastJson.Str(node, "result"),
            GamecastJson.Int(node, "yards"),
            GamecastJson.Int(node, "offensivePlays"),
            node.TryGetProperty("timeElapsed", out var elapsed) ? GamecastJson.Str(elapsed, "displayValue") : null,
            GamecastJson.Bool(node, "isScore"),
            isCurrent,
            GamecastJson.Period(start),
            GamecastJson.Clock(start),
            GamecastJson.Int(start, "yardLine"),
            GamecastJson.Period(end),
            GamecastJson.Clock(end),
            GamecastJson.Int(end, "yardLine"));
    }

    /// <summary>A play in a drive: football's, with its yardage, the side with the ball and the situation either side.</summary>
    private static CanonicalPlay? ReadPlay(
        JsonElement p, string driveId, Dictionary<string, decimal> winPct, HashSet<string> scoringIds)
    {
        if (ReadCommonPlay(p, winPct, scoringIds) is not { } play)
            return null;

        return play with
        {
            SourceDriveId = driveId,
            IsTurnover = GamecastJson.Bool(p, "isTurnover"),
            IsPenalty = GamecastJson.Bool(p, "isPenalty"),
            Yardage = GamecastJson.Int(p, "statYardage"),
            SourceTeamId = GamecastJson.Offence(p),
            Start = GamecastJson.Situation(p, "start"),
            End = GamecastJson.Situation(p, "end"),
            // On a completed pass, beside statYardage: the yards run after the catch.
            YardsAfterCatch = GamecastJson.Int(p, "yardsAfterCatch")
        };
    }

    /// <summary>
    /// A play from the top-level <c>plays[]</c>: basketball's, under no drive. Where it differs from
    /// football's it is read here — the acting side is <c>team.id</c> (absent on a timeout or the end
    /// of a period, which act for nobody); the shot's place, worth and points; the players it names
    /// (shooter first, the assist second). ESPN sets no turnover or penalty flag on these, so they
    /// are read from the type where it does not: a type naming a turnover is one ("Lost Ball
    /// Turnover", "Traveling Turnover"), and one naming a foul is the court's penalty.
    /// </summary>
    private static CanonicalPlay? ReadCourtPlay(
        JsonElement p, Dictionary<string, decimal> winPct, HashSet<string> scoringIds)
    {
        if (ReadCommonPlay(p, winPct, scoringIds) is not { } play)
            return null;

        // ESPN breaks a long type over two lines ("Bad Pass\nTurnover"); a type is one line.
        var type = GamecastJson.OneLine(play.Type);
        var (x, y) = GamecastJson.Coordinate(p);
        var (athlete, assist) = GamecastJson.Participants(p);

        return play with
        {
            Type = type,
            IsTurnover = GamecastJson.Flag(p, "isTurnover")
                         ?? type?.Contains("Turnover", StringComparison.OrdinalIgnoreCase) == true,
            IsPenalty = GamecastJson.Flag(p, "isPenalty")
                        ?? type?.Contains("Foul", StringComparison.OrdinalIgnoreCase) == true,
            SourceTeamId = GamecastJson.TeamId(p, "team"),
            CoordX = x,
            CoordY = y,
            ScoreValue = GamecastJson.Int(p, "scoreValue"),
            PointsAttempted = GamecastJson.Int(p, "pointsAttempted"),
            IsShot = GamecastJson.Bool(p, "shootingPlay"),
            SourceAthleteId = athlete,
            AssistAthleteId = assist
        };
    }

    /// <summary>
    /// What every play states however its sport groups them: id and order, period and clock, type
    /// and words, the score after it, whether it scored, its win probability and its times. The
    /// sport's own reading (<see cref="ReadPlay"/>, <see cref="ReadCourtPlay"/>) lays the rest on.
    /// </summary>
    private static CanonicalPlay? ReadCommonPlay(
        JsonElement p, Dictionary<string, decimal> winPct, HashSet<string> scoringIds)
    {
        if (GamecastJson.Str(p, "id") is not { } id)
            return null;

        var clock = GamecastJson.Clock(p);
        var type = p.TryGetProperty("type", out var t) ? t : default;

        return new CanonicalPlay(
            id,
            GamecastJson.Long(p, "sequenceNumber") ?? 0,
            SourceDriveId: null,
            GamecastJson.Period(p),
            clock,
            GamecastJson.ClockSeconds(clock),
            GamecastJson.Str(type, "id"),
            GamecastJson.Str(type, "text"),
            GamecastJson.Str(p, "text"),
            GamecastJson.Int(p, "homeScore"),
            GamecastJson.Int(p, "awayScore"),
            GamecastJson.Bool(p, "scoringPlay") || scoringIds.Contains(id),
            IsTurnover: false,
            IsPenalty: false,
            Yardage: null,
            SourceTeamId: null,
            Start: null,
            End: null,
            winPct.TryGetValue(id, out var pct) ? pct : null,
            SpreadCoverPctHome: null,
            TotalOverPct: null,
            GamecastJson.Time(p, "wallclock"),
            GamecastJson.Time(p, "modified"));
    }

    /// <summary>
    /// Readers for the gamecast's JSON, kept apart from the adapter's own so a helper added to
    /// the box-score parse cannot collide with one here. Every one of them tolerates a missing
    /// or wrongly typed field (spec §7): ESPN states numbers as numbers in one place and as
    /// strings in the next.
    ///
    /// <para>
    /// They are not <see cref="JsonRead"/>'s, on purpose: <c>Str</c> reads a number where a string
    /// was asked for, <c>Bool</c> reads a missing flag as false rather than unstated, and <c>Dec</c>
    /// takes an exponent. A play is either a scoring play or it is not; a context's flag that was
    /// never stated is neither.
    /// </para>
    /// </summary>
    private static class GamecastJson
    {
        public static string? Str(JsonElement e, string name)
            => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
                ? v.ValueKind switch
                {
                    JsonValueKind.String => v.GetString(),
                    JsonValueKind.Number => v.GetRawText(),
                    _ => null
                }
                : null;

        public static int? Int(JsonElement e, string name)
            => int.TryParse(Str(e, name), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)
                ? n
                : null;

        public static long? Long(JsonElement e, string name)
            => long.TryParse(Str(e, name), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)
                ? n
                : null;

        public static decimal? Dec(JsonElement e, string name)
            => decimal.TryParse(Str(e, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
                ? n
                : null;

        public static bool Bool(JsonElement e, string name)
            => e.ValueKind == JsonValueKind.Object
               && e.TryGetProperty(name, out var v)
               && v.ValueKind == JsonValueKind.True;

        public static DateTimeOffset? Time(JsonElement e, string name)
            => DateTimeOffset.TryParse(Str(e, name), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at)
                ? at
                : null;

        /// <summary><c>{ "period": { "number": 2 } }</c>.</summary>
        public static int? Period(JsonElement e)
            => e.ValueKind == JsonValueKind.Object && e.TryGetProperty("period", out var period)
                ? Int(period, "number")
                : null;

        /// <summary><c>{ "clock": { "displayValue": "10:06" } }</c>.</summary>
        public static string? Clock(JsonElement e)
            => e.ValueKind == JsonValueKind.Object && e.TryGetProperty("clock", out var clock)
                ? Str(clock, "displayValue")
                : null;

        /// <summary>A flag as stated — true or false — or null where the play does not state it at all.</summary>
        public static bool? Flag(JsonElement e, string name)
            => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
                ? v.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => null
                }
                : null;

        /// <summary>
        /// "10:06" is 606 seconds left in the period. Basketball's last minute is stated in seconds
        /// and tenths — "45.2" — which is 45: the whole seconds left, as a clock under a minute
        /// reads before it shows its tenths. Anything else is unknown.
        /// </summary>
        public static int? ClockSeconds(string? clock)
        {
            if (clock?.Split(':') is [var m, var s])
            {
                return int.TryParse(m, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes)
                       && int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
                    ? minutes * 60 + seconds
                    : null;
            }

            return clock is { Length: > 0 } && clock.Contains('.')
                   && decimal.TryParse(clock, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var left)
                   && left < 60
                ? (int)Math.Floor(left)
                : null;
        }

        /// <summary>Text with every run of whitespace, line breaks included, as one space; null stays null.</summary>
        public static string? OneLine(string? text)
            => text is null ? null : string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        /// <summary>
        /// The furthest a real court coordinate can be from the hoop, in feet, with room to spare for a
        /// heave from the far baseline. ESPN marks a play with no place by a value near
        /// <see cref="int.MinValue"/> (x −214748340, y −214748365), far past this.
        /// </summary>
        private const decimal CourtReach = 1000m;

        /// <summary>
        /// Basketball's <c>{ "coordinate": { "x": 25, "y": 18 } }</c>, rounded to the foot; both null
        /// when either is missing or is ESPN's no-place sentinel, as on a free throw or a timeout.
        /// </summary>
        public static (int? X, int? Y) Coordinate(JsonElement p)
        {
            if (p.ValueKind != JsonValueKind.Object
                || !p.TryGetProperty("coordinate", out var at)
                || Dec(at, "x") is not { } x
                || Dec(at, "y") is not { } y
                || Math.Abs(x) > CourtReach
                || Math.Abs(y) > CourtReach)
                return (null, null);

            return ((int)Math.Round(x, MidpointRounding.AwayFromZero), (int)Math.Round(y, MidpointRounding.AwayFromZero));
        }

        /// <summary>
        /// The first two athletes named in <c>participants[]</c> — on a shot, the shooter and the
        /// assist — by ESPN's id. A play naming nobody, as a timeout does, is neither.
        /// </summary>
        public static (string? First, string? Second) Participants(JsonElement p)
        {
            if (p.ValueKind != JsonValueKind.Object
                || !p.TryGetProperty("participants", out var parts)
                || parts.ValueKind != JsonValueKind.Array)
                return (null, null);

            var ids = parts.EnumerateArray()
                .Select(part => part.ValueKind == JsonValueKind.Object && part.TryGetProperty("athlete", out var athlete)
                    ? Id(athlete)
                    : null)
                .Take(2)
                .ToList();

            return (ids.ElementAtOrDefault(0), ids.ElementAtOrDefault(1));
        }

        /// <summary>
        /// The side with the ball on the play, which ESPN names as the offence among the play's
        /// participants — the receiving side on a kickoff, though the kicking side starts it.
        /// Without participants, the side the play started with.
        /// </summary>
        public static string? Offence(JsonElement p)
        {
            if (p.TryGetProperty("teamParticipants", out var parts) && parts.ValueKind == JsonValueKind.Array)
            {
                foreach (var part in parts.EnumerateArray())
                {
                    if (Str(part, "type") == "offense" && Str(part, "id") is { } id)
                        return id;
                }
            }

            return p.TryGetProperty("start", out var start) && start.ValueKind == JsonValueKind.Object
                ? TeamId(start, "team")
                : null;
        }

        /// <summary>
        /// What a node names by id: its <c>id</c> where the summary states one, else the last segment
        /// of its <c>$ref</c>, as the core API names a team or an athlete
        /// (<c>…/seasons/2026/teams/17?lang=en</c> is 17).
        /// </summary>
        public static string? Id(JsonElement node)
            => node.ValueKind == JsonValueKind.Object
                ? Str(node, "id") ?? RefTail(Str(node, "$ref"))
                : null;

        /// <summary>The team a node names under <paramref name="name"/>, by <see cref="Id"/>.</summary>
        public static string? TeamId(JsonElement e, string name)
            => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var team) ? Id(team) : null;

        public static CanonicalPlaySituation? Situation(JsonElement p, string name)
        {
            if (!p.TryGetProperty(name, out var s) || s.ValueKind != JsonValueKind.Object)
                return null;

            return new CanonicalPlaySituation(
                Int(s, "down"),
                Int(s, "distance"),
                Int(s, "yardLine"),
                Int(s, "yardsToEndzone"),
                Str(s, "downDistanceText"),
                Str(s, "possessionText"),
                TeamId(s, "team"));
        }

        /// <summary>The last path segment of a <c>$ref</c>, query dropped.</summary>
        public static string? RefTail(string? href)
        {
            if (string.IsNullOrEmpty(href))
                return null;

            var path = href.Split('?', 2)[0].TrimEnd('/');
            var slash = path.LastIndexOf('/');
            var tail = slash >= 0 ? path[(slash + 1)..] : path;

            return tail.Length > 0 ? tail : null;
        }
    }
}
