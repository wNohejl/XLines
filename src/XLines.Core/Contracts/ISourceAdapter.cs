using XLines.Core.Entities;

namespace XLines.Core.Contracts;

/// <summary>
/// A team as the provider identifies it.
///
/// Name alone is a weak key: providers disagree on punctuation and wording, so resolution has
/// to fall back to fuzzy comparison and occasionally gets it wrong. A provider that also gives
/// a stable id and an official abbreviation should hand both over — the id makes resolution
/// exact, and the abbreviation stops us inventing one from the name.
/// </summary>
public record CanonicalTeamRef(string Name, string? SourceTeamId = null, string? Abbrev = null)
{
    /// <summary>
    /// What tells this side apart from another of the same name, should the name be taken — a
    /// fighter's weight class. Two UFC fighters have been billed "Bruno Silva"; teams never share
    /// a name, so a club sends none.
    /// </summary>
    public string? Qualifier { get; init; }

    /// <summary>
    /// Other names the same club is held under by another provider ("LA Clippers" for "Los Angeles
    /// Clippers"), from the desk's own table, for a source that gives a full name and nothing else.
    /// Read only when the name itself matched no team, and only by a source that sends it — ESPN and
    /// the books send none, so their resolution is exactly what it was.
    /// </summary>
    public IReadOnlyList<string>? KnownAs { get; init; }

    /// <summary>
    /// The abbreviation the desk's own table gives this club: used to recognise a team another
    /// provider created under that abbreviation when no name matched, and as the new team's
    /// abbreviation when none did. Never written over an existing team's (that is <see cref="Abbrev"/>).
    /// </summary>
    public string? DeskAbbrev { get; init; }

    /// <summary>
    /// The club's colour and second colour as the provider states them (ESPN's <c>color</c> and
    /// <c>alternateColor</c>, six hex digits). Taken onto the team only when they read as such
    /// (<c>Team.ValidColor</c>), and never written over a held colour as nothing: a source that
    /// sends none — every one but ESPN's scoreboard — leaves the team's as it was.
    /// </summary>
    public string? Color { get; init; }

    /// <inheritdoc cref="Color"/>
    public string? AlternateColor { get; init; }
}

/// <summary>
/// A fight's card and result, as the provider states them, carried on its <see cref="CanonicalGame"/>
/// (ADR 0021). Home is the red corner. Null on every game that is not a fight.
/// </summary>
public record CanonicalBout(
    string EventId,
    string EventName,
    string? EventShortName,
    string? CardSegment,
    int? MatchNumber,
    string? WeightClass,
    int ScheduledRounds,
    bool TitleFight,
    string? HomeRecord,
    string? AwayRecord,
    BoutOutcome? Outcome,
    string? Method,
    string? MethodDetail,
    int? EndRound,
    int? EndSeconds);

/// <summary>Canonical game as normalised at the adapter boundary.</summary>
public record CanonicalGame(
    string SourceGameId,
    string SportKey,
    string HomeTeamName,
    string AwayTeamName,
    DateTimeOffset StartsAt,
    string? Status = null,
    int? HomeScore = null,
    int? AwayScore = null,
    /// <summary>Richer team identity when the provider supplies it. Falls back to the names above.</summary>
    CanonicalTeamRef? Home = null,
    CanonicalTeamRef? Away = null,
    /// <summary>The season the provider says this game belongs to, when it says. See <c>Game.SeasonYear</c>.</summary>
    int? SeasonYear = null,
    SeasonType? SeasonType = null,
    /// <summary>The card and result, when the game is a fight.</summary>
    CanonicalBout? Bout = null,
    /// <summary>
    /// The state of play as the provider last stated it. Null from a provider that says nothing
    /// about it — a book — which the resolver reads as "no news", never as a reset.
    /// </summary>
    CanonicalLive? Live = null);

/// <summary>
/// A game's state of play, as ESPN's scoreboard states it (spec 2026-10-24 §4.1): the clock and
/// period, the score by period, and — while the game is in play — the situation.
///
/// <para>
/// The scoreboard has always carried all of this; the parser threw it away and the desk showed a
/// score and the word "Live". Every field is optional, because ESPN's are: a situation is present
/// only while the game is in play, a linescore only once a period has started, and a field ESPN
/// sends in a shape we do not expect reads as null rather than failing the slate.
/// </para>
///
/// <para>
/// Football's situation has columns of its own. What is sport-specific beyond that — baseball's
/// count, outs, runners and matchup — travels as <paramref name="SituationJson"/>, a small jsonb
/// bag the way <c>PlayerGameStat.StatLine</c> holds a box score no column set fits.
/// </para>
/// </summary>
/// <param name="Period">Quarter, inning or round. Null before the game starts (ESPN sends 0).</param>
/// <param name="DisplayClock">The game clock as ESPN prints it ("8:26"). Null before the start.</param>
/// <param name="ClockSeconds">The same clock in seconds remaining in the period.</param>
/// <param name="StatusDetail">ESPN's <c>status.type.shortDetail</c>: "8:26 - 2nd", "Halftime", "Final/OT".</param>
/// <param name="HomeLinescore">Points by period, first period first. Null until one has been played.</param>
/// <param name="AwayLinescore">The same, for the away side.</param>
/// <param name="PossessionSourceTeamId">ESPN's own id for the team with the ball.</param>
/// <param name="YardLine">ESPN's <c>situation.yardLine</c> as given; see <c>Game.YardLine</c> for its frame.</param>
/// <param name="LastPlayAthletesJson">
/// The players named on the last play, as <c>Game.LastPlayAthletes</c>' jsonb array; null when the
/// scoreboard names none.
/// </param>
public record CanonicalLive(
    int? Period,
    string? DisplayClock,
    int? ClockSeconds,
    string? StatusDetail,
    IReadOnlyList<int>? HomeLinescore,
    IReadOnlyList<int>? AwayLinescore,
    string? PossessionSourceTeamId = null,
    int? Down = null,
    int? Distance = null,
    int? YardLine = null,
    string? DownDistanceText = null,
    string? PossessionText = null,
    bool? IsRedZone = null,
    int? HomeTimeouts = null,
    int? AwayTimeouts = null,
    string? LastPlay = null,
    string? SituationJson = null,
    string? LastPlayAthletesJson = null);

/// <summary>Canonical priced outcome as normalised at the adapter boundary.</summary>
public record CanonicalOdds(
    string SourceGameId,
    string Book,
    string Market,
    string Outcome,
    decimal? Line,
    int PriceAmerican,
    DateTimeOffset CapturedAt)
{
    /// <summary>
    /// What this side opened at, from a provider that states the open beside the close (ESPN).
    /// Only a stats provider's close carries one: it is stored on the same <c>ClosingLine</c> row,
    /// so the open is always the open of the book and side the close is for. Null from everything
    /// else, and on a side whose open the provider did not state.
    /// </summary>
    public CanonicalOpening? Opening { get; init; }
}

public record CanonicalPlayer(
    string SourcePlayerId,
    string SportKey,
    string FullName,
    string? Position,
    string? SourceTeamId,
    string? TeamName,
    string Status = "active");

/// <summary>
/// One player's line from one game. <paramref name="TeamName"/> is the side the player was on
/// in <i>that</i> game — which a box score states and a roster does not — so a line keeps its
/// team after the player has moved on. Null from a source that does not say.
/// </summary>
public record CanonicalPlayerStat(
    string SourcePlayerId,
    string SourceGameId,
    string StatLineJson,
    string? SourceTeamId = null,
    string? TeamName = null);

/// <summary>
/// What a fetch cost us. Providers meter differently — odds-api.io counts requests,
/// The Odds API bills credits as markets x regions — so adapters report both and the
/// budget guard reconciles against the source's configured ceiling. CreditsRemaining is the
/// provider's own count of what is left on the key, when it reports one.
/// </summary>
public record FetchCost(int Requests, int Credits = 0, int? CreditsRemaining = null);

/// <summary>
/// A fetch that was answered, and billed, but whose answer could not be used — a listed slate
/// none of whose events could be read. It fails the run, as any exception does, but it carries
/// what the call cost, so the failed run records the credits and the provider's reported
/// remainder exactly as a successful one would. Without that the month would read low until the
/// next successful call corrected it, and the budget guard and pacing would spend against it.
/// </summary>
public class OddsFetchFailedException(string message, FetchCost cost, Exception? inner = null)
    : InvalidOperationException(message, inner)
{
    /// <summary>What the provider billed for the call that could not be used.</summary>
    public FetchCost Cost { get; } = cost;
}

public record OddsFetchResult(
    IReadOnlyList<CanonicalGame> Games,
    IReadOnlyList<CanonicalOdds> Odds,
    FetchCost Cost);

public record StatsFetchResult(
    IReadOnlyList<CanonicalGame> Games,
    IReadOnlyList<CanonicalPlayer> Players,
    IReadOnlyList<CanonicalPlayerStat> PlayerStats,
    FetchCost Cost,
    /// <summary>
    /// Lines the stats provider happened to carry, for games that have already closed.
    ///
    /// <para>
    /// A stats port is not a market and must never be read as one (ADR 0011): one book's number
    /// is a price, and the gap between several books is where a line being off shows up. But a
    /// game that has finished is no longer a pricing decision — it is a record — and a provider
    /// that states what the line closed at is a free historical reference for a fixture nobody
    /// was watching at the time.
    /// </para>
    ///
    /// <para>
    /// Empty for providers that carry none. ESPN supplies these on the same box-score response
    /// the walk already fetches, so they cost no additional request.
    /// </para>
    /// </summary>
    IReadOnlyList<CanonicalOdds>? ClosingLines = null)
{
    /// <summary>Never null at the call site, whatever the adapter passed.</summary>
    public IReadOnlyList<CanonicalOdds> Lines => ClosingLines ?? [];

    /// <summary>
    /// The circumstances of the games this fetch read — venue, weather, officials, the provider's
    /// win probability — keyed by the provider's game id (<see cref="CanonicalGameContext"/>). ESPN
    /// states them in the summary the box-score walk already fetches, so they cost no request.
    /// Null from every adapter that says nothing, which is every adapter that does not set it.
    /// </summary>
    public IReadOnlyList<CanonicalGameContext>? GameContexts { get; init; }

    /// <summary>Never null at the call site, whatever the adapter set.</summary>
    public IReadOnlyList<CanonicalGameContext> Contexts => GameContexts ?? [];
}

/// <summary>
/// One external odds provider. Implementations own auth, paging, rate-limit awareness
/// and schema normalisation; everything above this interface is provider-agnostic.
/// </summary>
public interface IOddsSource
{
    /// <summary>Matches <see cref="Entities.Source.Key"/> in the database.</summary>
    string Key { get; }

    /// <summary>Markets this adapter can serve. v1 adapters return moneyline/spread/total.</summary>
    IReadOnlyList<string> SupportedMarkets { get; }

    Task<OddsFetchResult> FetchSlateAsync(
        string sportKey,
        IReadOnlyList<string> markets,
        CancellationToken ct);

    /// <summary>
    /// The markets to request for one sport. Totals matter more in baseball than a spread that
    /// is nearly always ±1.5, so a source can ask for a different list per sport; by default it
    /// is the same list everywhere.
    /// </summary>
    IReadOnlyList<string> MarketsFor(string sportKey) => SupportedMarkets;

    /// <summary>
    /// What one scan of one sport bills, in the provider's credits — zero for a source that bills
    /// in requests or not at all. The adapter says, because the billing rule is its provider's:
    /// a hand-set figure in configuration drifted from the market list the first time someone
    /// added a market.
    /// </summary>
    int CreditsPerScan(string sportKey) => 0;

    /// <summary>
    /// Whether this source can be called at all right now. True for a source registered only
    /// when configured, which is every one but a source whose key may arrive, or leave, while the
    /// host runs: that one is registered regardless and says here whether it holds a key. The
    /// registry lists only the sources that answer yes.
    /// </summary>
    bool IsConfigured => true;
}

/// <summary>
/// Implemented by adapters that can simulate provider faults on demand.
///
/// This exists so the detect → alert → triage → incident → RCA loop can be exercised
/// deliberately rather than only when a real provider happens to break. Only development
/// fixtures implement it; no adapter that talks to a real provider does.
/// </summary>
public interface IFailureInjectable
{
    /// <summary>null = healthy. "error", "timeout" and "empty" simulate the three failure shapes.</summary>
    string? FailureMode { get; set; }
}

/// <summary>One external stats provider: schedules, scores, rosters and box scores.</summary>
public interface IStatsSource
{
    string Key { get; }

    Task<StatsFetchResult> FetchScheduleAsync(string sportKey, DateOnly date, CancellationToken ct);

    Task<StatsFetchResult> FetchRosterAsync(string sportKey, CancellationToken ct);

    Task<StatsFetchResult> FetchBoxScoresAsync(string sportKey, DateOnly date, CancellationToken ct);

    /// <summary>
    /// Whether this source can be called at all right now, as <see cref="IOddsSource.IsConfigured"/>
    /// says for an odds source: true for one registered only when configured, and the source's own
    /// answer for one whose key may arrive or leave while the host runs. The registry lists only the
    /// sources that answer yes.
    /// </summary>
    bool IsConfigured => true;
}

/// <summary>
/// A stats provider whose final scores are a separate, metered call from its free schedule (The Odds
/// API's <c>/scores</c>, ADR 0026). Kept apart from <see cref="IStatsSource.FetchScheduleAsync"/> so
/// that asking for fixtures can never spend a credit: the schedule is one job, the scores another.
/// </summary>
public interface IScoreSource
{
    string Key { get; }

    /// <summary>Whether the provider keeps scores for this league at all (none for a fight).</summary>
    bool CoversScores(string sportKey);

    /// <summary>What one scores call for one league bills, in the provider's credits, before it is made.</summary>
    int CreditsPerScoresCall { get; }

    /// <summary>
    /// How many days back a scores call reaches. A game that started earlier than this and was never
    /// seen final cannot be finished from this source.
    /// </summary>
    int ScoresReachDays { get; }

    /// <summary>The league's live and recently completed games, with their scores.</summary>
    Task<StatsFetchResult> FetchScoresAsync(string sportKey, CancellationToken ct);
}

/// <summary>One figure as ESPN states it: its key, the label it gives it, and the value as written.</summary>
public record FighterStat(string Key, string Label, string Value);

/// <summary>
/// A fighter's career figures (ADR 0021): the rates ESPN computes over the whole career, and the
/// record broken down — wins and losses by knockout and by submission, title fights, no contests.
/// </summary>
public record FighterCareer(IReadOnlyList<FighterStat> Rates, IReadOnlyList<FighterStat> Record);

/// <summary>
/// One fight from a fighter's recorded history, with ESPN's full stat sheet for it where ESPN kept
/// one. <paramref name="Ufc"/> is false for a fight outside the promotion — a regional card before
/// the fighter was signed, which ESPN records without stats.
/// </summary>
public record FighterFight(
    string Id,
    string? EventId,
    string? Event,
    bool Ufc,
    DateTimeOffset? Date,
    string? OpponentId,
    string? Opponent,
    string? Result,
    string? Method,
    string? MethodDetail,
    int? Round,
    string? Clock,
    bool Title,
    IReadOnlyList<FighterStat> Stats);

/// <summary>A fighter as the provider describes them: the few typed facts, and the figures kept whole.</summary>
public record CanonicalFighter(
    string SourceFighterId,
    string FullName,
    string? Nickname,
    string? Country,
    string? Association,
    string? Stance,
    string? WeightClass,
    decimal? HeightInches,
    decimal? ReachInches,
    DateOnly? BornOn,
    string? Record,
    FighterCareer Career,
    IReadOnlyList<FighterFight> History);

public record FighterFetchResult(CanonicalFighter? Fighter, FetchCost Cost);

/// <summary>
/// A provider that can describe one fighter in full — bio, career rates and every recorded fight.
/// ESPN, three requests a fighter. Separate from <see cref="IStatsSource"/> because it is asked per
/// fighter rather than per day, and only for sports that are fought.
/// </summary>
public interface IFighterSource
{
    string Key { get; }

    Task<FighterFetchResult> FetchFighterAsync(string sportKey, string sourceFighterId, CancellationToken ct);
}

/// <summary>A finished game whose closing line is owed, as a stats provider identifies it.</summary>
/// <param name="SourceEventId">
/// The event the game sits in, where that is not the game itself: a fight is one competition of a
/// card (ADR 0021). Null for a team sport, whose event and competition share an id.
/// </param>
public record ClosingLineRequest(
    string SourceGameId, string HomeTeamName, string AwayTeamName, DateTimeOffset StartsAt, string? SourceEventId = null);

/// <summary>
/// A stats provider that can state, for one finished game, what the line closed at — without a
/// box-score walk. Implemented by ESPN, whose summary drops its odds block for older games while
/// its odds endpoint still carries the close; that is how a season with no lines gets them back.
/// </summary>
public interface IClosingLineSource
{
    string Key { get; }

    Task<IReadOnlyList<CanonicalOdds>> FetchClosingLinesAsync(
        string sportKey, ClosingLineRequest game, CancellationToken ct);
}

/// <summary>The league days in a range that hold games, and whether a calendar said so.</summary>
/// <param name="Days">Oldest first, each one a day the provider's scoreboard is addressed by.</param>
/// <param name="FromCalendar">
/// False when the provider's calendar could not be read and every day in the range stands in for
/// it: a walk that asks an empty day costs one request, a calendar misread would cost the games.
/// </param>
public record GameDays(IReadOnlyList<DateOnly> Days, bool FromCalendar, FetchCost Cost);

/// <summary>
/// A stats provider that can say which days of a range have games without fetching each day — so
/// a range pull asks for the days that have something on them. ESPN, from its season calendar.
/// </summary>
public interface IGameDaySource
{
    string Key { get; }

    Task<GameDays> FetchGameDaysAsync(string sportKey, DateOnly from, DateOnly to, CancellationToken ct);
}

/// <summary>
/// One player on a league's injury report, as the provider relays the club's word.
/// </summary>
/// <param name="Status">"Out", "Doubtful", "Questionable", "Injured Reserve", "Active" — as given.</param>
/// <param name="Note">The report's one-line note, cut to its first sentence; null when it has none worth showing.</param>
public record CanonicalInjury(
    string SourcePlayerId,
    string FullName,
    string? Position,
    string? SourceTeamId,
    string TeamName,
    string Status,
    string? Note);

/// <summary>
/// A provider that publishes a league's injury report in one request — who a club has ruled out,
/// and who is back. ESPN, for the NFL. Empty for a league it does not report on.
/// </summary>
public interface IInjurySource
{
    string Key { get; }

    Task<IReadOnlyList<CanonicalInjury>> FetchInjuriesAsync(string sportKey, CancellationToken ct);
}
