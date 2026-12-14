namespace XLines.Ingestion.Configuration;

public class IngestionOptions
{
    public const string SectionName = "Ingestion";

    /// <summary>
    /// Sports polled by the scheduler, by <see cref="Core.Entities.Sport.Key"/>.
    ///
    /// Empty by default, and read through <see cref="EffectiveSports"/>. That is not a style
    /// choice: the configuration binder <i>appends</i> to an array that already holds a default
    /// rather than replacing it, so a non-empty default cannot be narrowed from config —
    /// asking for just MLB would silently give you all four leagues back. An empty default is
    /// the only one config can fully control.
    /// </summary>
    public string[] Sports { get; set; } = [];

    /// <summary>The leagues to poll, falling back to the majors when config names none.</summary>
    public string[] EffectiveSports => Sports.Length > 0 ? Sports : DefaultSports;

    public static readonly string[] DefaultSports = ["nfl", "nba", "mlb", "nhl"];

    /// <summary>
    /// The leagues a lines pull can price. Every configured league with ESPN on; without it a fought
    /// league is left out, because a book's fight is only ever attached to a bout ESPN created
    /// (ADR 0021) — a UFC scan with ESPN off would bill its credits and attach nothing (ADR 0026).
    /// </summary>
    public string[] PricedSports => PricedSportsWith(espnRegistered: false);

    /// <summary>
    /// <see cref="PricedSports"/>, counting a registered ESPN-like stats source as ESPN on — which is
    /// what the registry knows and configuration may not (a host or a test that registers its own).
    /// </summary>
    public string[] PricedSportsWith(bool espnRegistered) => Espn.Enabled || espnRegistered
        ? EffectiveSports
        : EffectiveSports.Where(s => !Core.Analytics.FightSports.IsFight(s)).ToArray();

    /// <summary>Only snapshot games starting inside this window, to conserve free-tier requests.</summary>
    public TimeSpan MovementWindow { get; set; } = TimeSpan.FromHours(36);

    /// <summary>How often the scheduler loop wakes to check for due jobs.</summary>
    public TimeSpan TickInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>When true the worker runs every job once at startup — useful for drills.</summary>
    public bool RunOnStartup { get; set; }

    public SourceOptions OddsApiIo { get; set; } = new();
    public SourceOptions TheOddsApi { get; set; } = new();
    public SourceOptions BallDontLie { get; set; } = new();

    /// <summary>
    /// The second, separate price source for books The Odds API's free plan does not carry —
    /// Caesars (ADR 0033). Its key is its switch; on request only.
    /// </summary>
    public SportsGameOddsOptions SportsGameOdds { get; set; } = new();

    /// <summary>
    /// The stats source, off until the operator opts in (<see cref="EspnOptIn"/>): its terms
    /// prohibit automated access, so turning it on is a person's decision, never a default.
    /// </summary>
    public SourceOptions Espn { get; set; } = new() { Enabled = false };

    /// <summary>
    /// MLB's own schedule API: free, unauthenticated, and the issuer of the ids baseball runs on.
    /// Its own switch defaults on, but it registers only when <see cref="Espn"/> is on too: it
    /// annotates games ESPN has written and is useless without them, and its data is licensed for
    /// personal use as ESPN's is, so it rides the same opt-in rather than asking a second time.
    /// </summary>
    public SourceOptions MlbStatsApi { get; set; } = new()
    {
        Enabled = true,
        // Unmetered and unpublished, which is a reason for more care rather than less.
        RequestDelay = TimeSpan.FromMilliseconds(250)
    };

    public BackfillOptions Backfill { get; set; } = new();

    public OddsRetentionOptions OddsRetention { get; set; } = new();

    public LinePollingOptions LinePolling { get; set; } = new();

    /// <summary>When to ask ESPN for schedules and results — distinct from <see cref="Espn"/>,
    /// which is the adapter's own connection settings.</summary>
    public EspnScheduleOptions GamePasses { get; set; } = new();

    /// <summary>The feed that follows games in play play by play — see <c>GamecastFeed</c>.</summary>
    public GamecastOptions Gamecast { get; set; } = new();
}

/// <summary>
/// How the gamecast feed follows games in play (spec 2026-10-24 §6.3).
///
/// <para>
/// Only ESPN is spent, and ESPN is unmetered — which is a reason for a ceiling rather than an
/// excuse to go without one. The summary is up to half a megabyte, one per followed game every
/// <see cref="Poll"/>; a full NFL Sunday afternoon is a dozen games at once, and one address
/// asking for all of them every fifteen seconds for hours is the profile that gets blocked
/// (spec §7). So the feed reads in two lanes: the fast lane, <see cref="MaxFollowedGames"/> games
/// read every poll, watched games first and then the earliest; and the slow lane, every other game
/// in play read in rotation, <see cref="SlowLanePerPoll"/> a poll, so no game on is left without
/// plays. A poll asks at most <c>MaxFollowedGames + SlowLanePerPoll</c> summaries, about 47 KB each
/// gzipped (measured 2026-11-22).
/// </para>
///
/// <para>
/// Conditional requests would not lower that. ESPN serves the summary with
/// <c>Cache-Control: max-age=4</c> and no <c>ETag</c> or <c>Last-Modified</c>, so there is nothing
/// to revalidate against: every read is the whole document. The ceiling is the only lever.
/// </para>
///
/// <para>
/// One exception to the fifteen seconds: a game a window has open is read every
/// <see cref="WatchedPoll"/>, for at most <see cref="MaxWatchedFast"/> games at once, so the
/// window shows a play ahead of the broadcast. That is the only pace that changes; it adds
/// <see cref="Poll"/> ÷ <see cref="WatchedPoll"/> − 1 summaries a poll for each of those games —
/// two each every fifteen seconds at the defaults, four in all — and only while someone is looking.
/// </para>
/// </summary>
public class GamecastOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Gap between summaries for each followed game. Fifteen seconds, the live scoreboard's own
    /// cadence: ESPN caches both for about ten, so faster reads the same document twice.
    /// </summary>
    public TimeSpan Poll { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Gap between the core API's per-play probabilities for each followed game. Slower than
    /// <see cref="Poll"/> because it is a second request for context — spread cover, total over —
    /// that moves with the plays rather than ahead of them; the last rows fetched are laid onto
    /// every write in between, so a play keeps its numbers between asks.
    /// </summary>
    public TimeSpan ProbabilityPoll { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Gap between live box-score writes for each followed game. The box rides on the summary
    /// <see cref="Poll"/> already reads, so it costs no request; it is slower because a write is
    /// a run row and a notice to every open Game window, and a player's line moves by the drive,
    /// not by the play. Zero or less reads as the default, as <see cref="Poll"/> does.
    /// </summary>
    public TimeSpan BoxPoll { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// How long one gamecast request may take before it is given up on. Asked once, never retried
    /// inside the poll: the next poll, <see cref="Poll"/> away, is the retry, and a game that keeps
    /// failing is backed off. Zero or less reads as the default.
    /// </summary>
    public TimeSpan ReadTimeout { get; set; } = TimeSpan.FromSeconds(8);

    /// <summary>
    /// Gap between reads of a live game no window is watching. A watched game is read every
    /// <see cref="Poll"/> whatever this says; nobody is looking at this one, so it can wait a
    /// poll and leave ESPN's patience to the game someone has open. Never less than
    /// <see cref="Poll"/>; zero or less reads as the default.
    /// </summary>
    public TimeSpan UnwatchedPoll { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gap between reads of a game no window is watching while its header says it is at a break —
    /// halftime, the end of a quarter — when nothing is played and the document barely moves.
    /// Never less than <see cref="Poll"/>; zero or less reads as the default.
    /// </summary>
    public TimeSpan BreakPoll { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Gap between reads of a game a Gamecast window has open, while it is being played: the
    /// watched fast lane. Five seconds by default, because the window exists to show a play before
    /// the broadcast does — cable runs seven to ten seconds behind the stadium, streams twenty and
    /// more — and at <see cref="Poll"/>'s fifteen a play waited seven and a half on average for the
    /// read alone. ESPN serves the summary with <c>max-age=4</c>, so five is the fastest that reads
    /// a fresh document each time; faster reads the same one twice. Never less than three seconds
    /// (refused below that, and read as three by the feed) and never more than <see cref="Poll"/>,
    /// at which it switches itself off. Only <see cref="MaxWatchedFast"/> games ride it; at a
    /// break, while its reads fail, or once it leaves play a watched game drops back to
    /// <see cref="Poll"/>. Every other game keeps the cadences above exactly. Zero or less is refused
    /// at start, as every cadence here is (<see cref="IngestionOptionsValidator"/>); turn the lane
    /// off with <see cref="MaxWatchedFast"/> instead.
    /// </summary>
    public TimeSpan WatchedPoll { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>The least <see cref="WatchedPoll"/> configuration may ask for.</summary>
    public static readonly TimeSpan MinWatchedPoll = TimeSpan.FromSeconds(3);

    /// <summary>
    /// The most watched games read every <see cref="WatchedPoll"/> at once, earliest start first;
    /// any more watched are read every <see cref="Poll"/>, first in it, as before. Two by default:
    /// a desk with six Gamecast windows open would otherwise ask for six summaries every five
    /// seconds, which is the request profile that gets an address blocked (spec 2026-10-24 §7).
    /// Zero switches the watched fast lane off.
    /// </summary>
    public int MaxWatchedFast { get; set; } = 2;

    /// <summary>
    /// Whether a watched game being played is also read from ESPN's core API: its <c>situation</c>,
    /// one small document that names the last play, and that one play when it is new to the store.
    /// Measured 2026-12-10, the core API names a play a median of 16 seconds (NFL) to 24 (NBA)
    /// before the summary lists it, so the window has the play that much sooner; the summary still
    /// writes every field of it when it lands (<c>GamecastWriter.WriteNewPlaysAsync</c>). Watched
    /// games only, through the pacer as any read; nothing is asked for a game nobody watches. The
    /// kill switch: false asks the core API for nothing but the probabilities, as before.
    /// </summary>
    public bool CoreLead { get; set; } = true;

    /// <summary>
    /// The host a game's summary is read from. ESPN serves the same document from
    /// <c>site.web.api.espn.com</c> (checked 2026-12-10 for both leagues: drives, plays,
    /// winprobability, boxscore and header the same shape) a few seconds sooner than from
    /// <c>site.api.espn.com</c>, where every other request goes; a read that fails on this host is
    /// asked once more there. Empty reads from <c>site.api.espn.com</c> alone. Only an
    /// <c>espn.com</c> host is accepted (<see cref="IngestionOptionsValidator"/>).
    /// </summary>
    public string SummaryHost { get; set; } = DefaultSummaryHost;

    /// <summary>The faster of ESPN's two summary hosts (<see cref="SummaryHost"/>).</summary>
    public const string DefaultSummaryHost = "site.web.api.espn.com";

    /// <summary>Whether <paramref name="host"/> may stand as <see cref="SummaryHost"/>: empty, or a bare host name under <c>espn.com</c>.</summary>
    public static bool IsSummaryHost(string? host)
        => string.IsNullOrEmpty(host)
           || (Uri.CheckHostName(host) == UriHostNameType.Dns
               && (host.Equals("espn.com", StringComparison.OrdinalIgnoreCase)
                   || host.EndsWith(".espn.com", StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// The fast lane: the most games read every poll. Games a window is watching come first
    /// (<c>GamecastLanes</c>), then the healthy before the ones in trouble, earliest start first.
    /// A watched game is never left out by this ceiling: every one is read every poll, and only
    /// the slots they leave go to the rest.
    /// </summary>
    public int MaxFollowedGames { get; set; } = 4;

    /// <summary>
    /// The slow lane: games past <see cref="MaxFollowedGames"/> read each poll, in turn by game id,
    /// so with N of them each is read once every N ÷ this polls, rounded up. One by default — on a
    /// seven-game window each of the three past the ceiling is read every forty-five seconds — and
    /// zero switches the slow lane off, leaving the games past the ceiling unread.
    /// </summary>
    public int SlowLanePerPoll { get; set; } = 1;

    /// <summary>
    /// Leagues followed, by <see cref="Core.Entities.Sport.Key"/>. Empty by default and read
    /// through <see cref="EffectiveSports"/>, for the binder-append reason on
    /// <see cref="IngestionOptions.Sports"/>.
    /// </summary>
    public string[] Sports { get; set; } = [];

    /// <summary>
    /// The leagues to follow, falling back to the two ESPN narrates play by play: football in drives,
    /// basketball as one run of plays with each shot's place on the court. Baseball's summary is
    /// at-bats and UFC has none, so neither is a default.
    /// </summary>
    public string[] EffectiveSports => Sports.Length > 0 ? Sports : DefaultSports;

    public static readonly string[] DefaultSports = ["nfl", "nba"];

    /// <summary>
    /// Finished games one backport run fills (<c>GamecastBackport</c>), newest first: two requests
    /// each, the summary and the probabilities, at the adapter's own pace. Forty is a few minutes
    /// of ESPN's patience; a season is a few hours of runs. Zero switches the backport off.
    /// </summary>
    public int BackportBatch { get; set; } = 40;

    /// <summary>
    /// Gap between backport runs while finished games are still owed their plays. Slow on
    /// purpose: the history is not going anywhere, and the live feed has first call on ESPN.
    /// </summary>
    public TimeSpan BackportInterval { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// How long a game whose summary held no play-by-play waits before the backport asks again.
    /// Early history often has none, and asking every ten minutes would not change that. A
    /// request that failed waits a day, doubling, up to this. Read when the miss is written.
    /// </summary>
    public TimeSpan BackportRetryAfter { get; set; } = TimeSpan.FromDays(30);
}

/// <summary>Who decides when lines are fetched.</summary>
public enum LinePollingMode
{
    /// <summary>Only when an operator presses <b>Pull lines</b>. Nothing is spent unasked.</summary>
    Manual,

    /// <summary>The scheduler scans on the derived cadence as well as on request.</summary>
    Scheduled
}

/// <summary>
/// How the line-scan cadence is derived from the provider's allowance.
///
/// The numbers here are the safety margins, not the cadence itself — see
/// <c>LinePollPlanner</c>, which computes the interval from what the day has left.
/// </summary>
public class LinePollingOptions
{
    /// <summary>
    /// Whether the scheduler may spend on lines by itself.
    ///
    /// <para>
    /// A named mode rather than a bool, because <c>Enabled = false</c> reads as "line polling is
    /// off" when the operator can still pull lines whenever they like — it is only the
    /// <i>unattended</i> spending that stops. The distinction is the whole point on a metered
    /// feed, so the setting says which it means.
    /// </para>
    ///
    /// <para>
    /// <b>Manual by default.</b> On a 500-credit month, a scheduler that polls on its own spends
    /// the allowance on whatever happens to be on the slate rather than on what an operator is
    /// actually working — and does it silently, in the background, including overnight and while
    /// nobody is at the desk. Automatic spending should be something switched on deliberately by
    /// someone who has read the price, not the state a fresh clone starts in.
    /// </para>
    /// </summary>
    public LinePollingMode Mode { get; set; } = LinePollingMode.Manual;

    /// <summary>True when the scheduler is permitted to scan without being asked.</summary>
    public bool RunsUnattended => Mode == LinePollingMode.Scheduled;

    /// <summary>
    /// Requests one scan costs per sport, per source. Two for odds-api.io: one <c>/events</c>
    /// and one batched <c>/odds/multi</c>, which is why the cost does not grow with the slate.
    /// </summary>
    public int RequestsPerSportPerScan { get; set; } = 2;

    /// <summary>
    /// Daily requests held back from the pacing maths.
    ///
    /// Without a reserve the cadence spends the quota to the last request, and the first manual
    /// pull or retry of the evening is refused. This is what makes the guard a backstop rather
    /// than a routine outcome.
    /// </summary>
    public int DailyReserve { get; set; } = 50;

    /// <summary>Hourly equivalent of <see cref="DailyReserve"/>.</summary>
    public int HourlyReserve { get; set; } = 10;

    /// <summary>
    /// Credits one scan costs per sport, per source, for providers that bill in credits rather
    /// than requests.
    ///
    /// The Odds API charges <c>markets x regions</c> per call, so a moneyline-and-spread scan of
    /// one region is two — which is why the market list is kept short deliberately. This is a
    /// separate number from <see cref="RequestsPerSportPerScan"/> because they measure different
    /// things: that one is HTTP calls, this one is what the provider bills for them.
    /// </summary>
    public int CreditsPerSportPerScan { get; set; } = 2;

    /// <summary>
    /// Credits held back from the monthly pacing maths, for the same reason as
    /// <see cref="DailyReserve"/> — an operator pressing <b>Pull lines</b> on the last day of the
    /// month should not find the allowance already spent to the last credit by the scheduler.
    /// </summary>
    public int MonthlyCreditReserve { get; set; } = 100;

    /// <summary>
    /// Never scan faster than this, however generous the tier. Books do not reprice every few
    /// seconds, so past a point the extra requests buy sampling noise rather than movement.
    /// </summary>
    public TimeSpan MinimumInterval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Back-off when the budget is spent, or when nothing is metered.</summary>
    public TimeSpan MaximumInterval { get; set; } = TimeSpan.FromHours(3);

    /// <summary>The one scan taken just before a start, so the close is priced from a fresh read.</summary>
    public ClosingScanOptions ClosingScan { get; set; } = new();
}

/// <summary>Which games earn a closing scan.</summary>
public enum ClosingScanScope
{
    /// <summary>Only games carrying an unsettled journal entry, a parlay leg included: the closes CLV is measured on.</summary>
    Wagered,

    /// <summary>Every game in a priced league.</summary>
    All
}

/// <summary>
/// A scan of one league just before its games start, taken because CLV is measured against the
/// close and the paced cadence does not know when the close is.
///
/// <para>
/// Paced scans land wherever the budget puts them, which on a 500-credit month can be hours
/// apart — so the last price before first pitch, the one a closing line is promoted from, was
/// often taken mid-afternoon for an evening game. One scan inside <see cref="Lead"/> of a start
/// fixes that for every game in the league starting in that window, since a league scan prices
/// the whole slate.
/// </para>
///
/// <para>
/// It runs only while lines run unattended, through the same job as any scan, so the budget
/// guard and the reserve still apply; and it is capped a league a day, because a slate of
/// staggered starts would otherwise ask for one every few minutes all evening.
/// </para>
/// </summary>
public class ClosingScanOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>How long before a start the closing scan is taken: late enough to be the close, early enough to land before it.</summary>
    public TimeSpan Lead { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Wagered by default: a close nobody bet against is a number for the history, and the
    /// paced scans already give it one; a close a bet is graded against is worth the credits.
    /// </summary>
    public ClosingScanScope Scope { get; set; } = ClosingScanScope.Wagered;

    /// <summary>
    /// The most closing scans one league is given in a league day, counted from the runs table so
    /// a restart or a second host does not start the count again.
    /// </summary>
    public int MaxPerLeaguePerDay { get; set; } = 3;
}

/// <summary>
/// When to ask ESPN for schedules and results.
///
/// Driven by game state rather than a fixed hour: what makes a slate worth refreshing is a
/// game about to start, and what makes results worth fetching is a game that should have
/// finished. A clock-based job either runs when nothing has changed or misses the change.
/// </summary>
public class EspnScheduleOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Refresh the day's slate when the next game starts within this. Catches late start-time
    /// moves, postponements and scratches while they still matter.
    /// </summary>
    public TimeSpan PreGameLead { get; set; } = TimeSpan.FromHours(3);

    /// <summary>Don't re-scrape the slate more often than this, however many games are due.</summary>
    public TimeSpan SlateRefresh { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// How long after a start to expect a result. Long enough to cover a normal game plus
    /// extras, so the results pass is not asking for box scores that do not exist yet.
    /// </summary>
    public TimeSpan ResultsAfterStart { get; set; } = TimeSpan.FromHours(4);

    /// <summary>Gap between results sweeps while games are still outstanding.</summary>
    public TimeSpan ResultsRetry { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// How far back a results sweep looks for games that never went final.
    ///
    /// This used to be a fixed three days, which is one day shorter than the outage that
    /// exposed it: the host was down from 31 August to 3 September, and by the time it came
    /// back the 30 August games had aged out of the window, so they were never owed again
    /// and sat at Live for good. A self-healing sweep has to look back further than any
    /// outage it is meant to heal. The cost of a wide window is nothing when the desk is up
    /// to date — a final game is not owed — and a query when it is not.
    /// </summary>
    public TimeSpan ResultsLookback { get; set; } = TimeSpan.FromDays(45);

    /// <summary>
    /// Gap between score refreshes while a game is live. Tighter than <see cref="SlateRefresh"/>
    /// because a live score is stale in minutes, not hours — and separate from it because "a
    /// game is in progress" is a different reason to poll than "a game is about to start", with
    /// its own cadence.
    ///
    /// <para>
    /// Fifteen seconds: ESPN serves the scoreboard with <c>max-age=10</c>, so anything faster
    /// reads the same cached board twice. It was ninety, which left a score change waiting
    /// forty-five seconds on average before the desk saw it. The scheduler ticks at this
    /// interval while a game is in play and at <see cref="IngestionOptions.TickInterval"/>
    /// otherwise, so the cost — one request per league-day in play — is paid only during games.
    /// </para>
    /// </summary>
    public TimeSpan LivePoll { get; set; } = TimeSpan.FromSeconds(15);
}

/// <summary>
/// How long scanned odds are kept before the closing line replaces them.
///
/// The shape of the policy is the point: odds are working state until first pitch and a single
/// permanent number afterwards. Nothing here decides <i>what</i> is kept — that is
/// <c>ClosingLine</c> — only when the scans behind it stop being useful.
/// </summary>
public class OddsRetentionOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// No odds scan is kept from before this date, promoted or not.
    ///
    /// This is the date the two-tier policy took effect. Scans older than it predate the
    /// closing-line record and cannot be promoted into one, so they are neither live market
    /// nor history — just cost.
    /// </summary>
    public DateOnly HistoryFloor { get; set; } = new(2026, 7, 25);

    /// <summary>
    /// Wait this long after a game's start before taking its close.
    ///
    /// A book still being scanned as the game begins would otherwise have a line a few seconds
    /// stale promoted over the one that lands moments later. The close is only read from scans
    /// taken at or before the start either way, so this delays the decision rather than
    /// widening what counts.
    /// </summary>
    public TimeSpan PromoteAfterStart { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Games promoted per pass, so a first run over a backlog stays bounded.</summary>
    public int PromoteBatchSize { get; set; } = 250;

    /// <summary>How often the scheduler runs promotion and pruning.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(15);
}

/// <summary>
/// History backfill: walking past days to build a record the scheduler alone would take
/// months of real time to accumulate.
///
/// Every setting here is about spending someone else's free service politely. The one thing
/// that is <i>not</i> configurable is which providers may be used — see
/// <c>HistoryBackfillService</c>, which admits unmetered sources only and refuses metered
/// ones whatever this section says.
/// </summary>
public class BackfillOptions
{
    /// <summary>Start the backfill automatically once the host is up.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// How far back to reach, as a day count. Ignored when <see cref="Since"/> is set.
    /// </summary>
    public int Days { get; set; } = 180;

    /// <summary>
    /// Reach back to a fixed date instead of a rolling window.
    ///
    /// A season has a start date, not a length, and a rolling count silently changes what it
    /// covers every day it runs — "180 days" reaches opening day in July and misses it in
    /// September. Setting this pins the target so the walk finishes and stays finished.
    /// </summary>
    public DateOnly? Since { get; set; }

    /// <summary>
    /// Where each sport's walk starts, by sport key — its season's opening day.
    ///
    /// One <see cref="Since"/> cannot describe two leagues: MLB from late March and NFL from
    /// the previous September are both true at once, and a single date either walks half a
    /// year of empty football days or misses the start of the baseball season. A sport not
    /// named here falls back to <see cref="Since"/>, then to <see cref="Days"/>.
    /// </summary>
    public Dictionary<string, DateOnly> Seasons { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Sources to walk, by key. Metered providers are rejected regardless of what appears
    /// here, so naming one is a no-op rather than a way to start spending.
    ///
    /// Empty by default for the binder-append reason described on
    /// <see cref="IngestionOptions.Sports"/>; read through <see cref="EffectiveSources"/>.
    /// </summary>
    public string[] Sources { get; set; } = [];

    /// <summary>The sources to walk, falling back to ESPN — the only free stats port today.</summary>
    public string[] EffectiveSources => Sources.Length > 0 ? Sources : ["espn"];

    /// <summary>
    /// Sports to walk. Defaults to <see cref="IngestionOptions.Sports"/> when left empty.
    /// </summary>
    public string[] Sports { get; set; } = [];

    /// <summary>
    /// Pause between day fetches. ESPN publishes no rate limit, which is a reason to be more
    /// careful rather than less: this is an unofficial endpoint being used as a courtesy.
    /// </summary>
    public TimeSpan RequestDelay { get; set; } = TimeSpan.FromMilliseconds(600);

    /// <summary>
    /// Consecutive failures against one source before the walk gives up on it. A provider
    /// that has started refusing us should be left alone, not retried 1,400 times.
    /// </summary>
    public int AbortAfterConsecutiveFailures { get; set; } = 8;

    /// <summary>
    /// Re-walk days that previously failed. Off by default so the ordinary case — resuming an
    /// interrupted backfill — never re-fetches a day that already succeeded.
    /// </summary>
    public bool RetryFailedDays { get; set; }
}
