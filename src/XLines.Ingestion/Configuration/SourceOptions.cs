namespace XLines.Ingestion.Configuration;

/// <summary>
/// SportsGameOdds (ADR 0033): a free key's books beside The Odds API's, billed in "objects" — one
/// per event a response returns — over a rolling 30 days rather than in credits over a calendar
/// month, so its budget is its own and never shares The Odds API's.
/// </summary>
public class SportsGameOddsOptions : SourceOptions
{
    /// <summary>
    /// Whether a key is held. The key is the switch: <see cref="SourceOptions.Enabled"/> is not read,
    /// so a key supplied in the environment needs nothing beside it, and no key registers nothing.
    /// </summary>
    public bool HasKey => !string.IsNullOrWhiteSpace(ApiKey);

    /// <summary>The free Amateur plan's allowance: 2,500 objects in a rolling 30 days (sportsgameodds.com/pricing).</summary>
    public int MonthlyObjects { get; set; } = 2500;

    /// <summary>The window the provider counts objects over: 30 days from first use, not the calendar month.</summary>
    public TimeSpan BudgetWindow { get; set; } = TimeSpan.FromDays(30);

    /// <summary>
    /// Objects never spent by a pull: a run is cut to what is left above this, and refused when
    /// nothing is. A tenth of the month, so a miscount here or a second machine's pulls cannot run
    /// the key dry before this desk notices.
    /// </summary>
    public int ObjectReserve { get; set; } = 250;

    /// <summary>
    /// The most events one pull may return, and so the most objects it may cost. A league's
    /// week ahead is 16 NFL games, about 50 NBA and about 90 MLB; 50 keeps one press under a
    /// fiftieth of the month and one request (the provider pages at up to 100).
    /// </summary>
    public int MaxEventsPerPull { get; set; } = 50;

    /// <summary>How far ahead a pull asks for games. A week: the board's horizon, and the books'.</summary>
    public TimeSpan LookAhead { get; set; } = TimeSpan.FromDays(7);

    /// <summary>Pause between pages: the free plan allows 10 requests a minute.</summary>
    public TimeSpan PageDelay { get; set; } = TimeSpan.FromSeconds(6.5);

    /// <summary>
    /// The provider's bookmaker ids to request, falling back to Caesars — the book this source is
    /// here for. The others it carries on the free plan (FanDuel, DraftKings, BetMGM, ESPN BET,
    /// Bovada) already come from The Odds API, and a second copy of a book under another source is
    /// a second row of the same price.
    /// </summary>
    public string[] RequestedBooks => Bookmakers.Length > 0 ? Bookmakers : DefaultRequestedBooks;

    public static readonly string[] DefaultRequestedBooks = ["caesars"];
}

public class SourceOptions
{
    public bool Enabled { get; set; }
    public string? ApiKey { get; set; }

    /// <summary>
    /// How this client identifies itself to the provider.
    ///
    /// <para>
    /// <see cref="HttpClient"/> sends no <c>User-Agent</c> at all by default, and on 2 August
    /// 2026 ESPN began refusing exactly that with <c>403</c>. Every run failed for three weeks
    /// against an endpoint that had not otherwise changed. This is here so the next policy
    /// change is a configuration edit rather than a rebuild.
    /// </para>
    ///
    /// <para>
    /// It must name a <i>real</i> HTTP client. Probing ESPN showed an absent header, a bespoke
    /// token such as <c>XLines/1.0</c>, and a full Chrome string are all refused alike, while
    /// the product tokens of ordinary clients — <c>curl</c>, <c>python-requests</c>,
    /// <c>Go-http-client</c>, <c>.NET</c> — are served. So a made-up name looks like a fix and
    /// restores nothing, and impersonating a browser is both a lie and, as it happens, blocked.
    /// </para>
    ///
    /// <para>
    /// Empty by default and read through <see cref="EffectiveUserAgent"/>, so the fallback lives
    /// in code with the reasoning rather than in a default that configuration has to fight.
    /// </para>
    /// </summary>
    public string? UserAgent { get; set; }

    /// <summary>
    /// The identification to send, falling back to the client we actually are.
    ///
    /// Honest rather than clever: we are a .NET HTTP client, ESPN serves .NET HTTP clients, and
    /// the truthful answer is also the working one.
    /// </summary>
    public string EffectiveUserAgent
        => string.IsNullOrWhiteSpace(UserAgent) ? DefaultUserAgent : UserAgent!;

    /// <summary>The product token for the runtime actually executing, e.g. <c>.NET/10.0</c>.</summary>
    public static string DefaultUserAgent => ".NET/" + Environment.Version.ToString(2);

    /// <summary>
    /// Books to request.
    ///
    /// <para>
    /// Variety is the point of paying attention to more than one: a single book's number is a
    /// price, several books' numbers are a market, and the gap between them is where a line
    /// being off shows up. Requesting more books does not cost more requests on odds-api.io —
    /// the whole slate is one <c>/odds/multi</c> call whatever the list — so the ceiling here
    /// is the provider's free tier rather than our budget.
    /// </para>
    ///
    /// <para>
    /// Free tiers do cap this, and a book the tier does not include is quietly absent from the
    /// response rather than an error, so an over-long list degrades instead of failing.
    /// </para>
    ///
    /// <para>
    /// Empty by default and read through <see cref="EffectiveBookmakers"/>, because the binder
    /// appends to a non-empty default instead of replacing it — so a config asking for only
    /// BetMGM would quietly get DraftKings and FanDuel as well.
    /// </para>
    /// </summary>
    public string[] Bookmakers { get; set; } = [];

    /// <summary>The books to request, falling back to two recreational ones.</summary>
    public string[] EffectiveBookmakers
        => Bookmakers.Length > 0 ? Bookmakers : DefaultBookmakers;

    public static readonly string[] DefaultBookmakers = ["draftkings", "fanduel"];

    /// <summary>
    /// Markets to request, by <see cref="Core.Entities.Markets"/> key.
    ///
    /// <para>
    /// This is a cost control, not a preference. A credit-billed provider charges
    /// <c>markets x regions</c> per call, so asking for totals as well as moneyline and spread is
    /// a standing 50% surcharge on every scan for the rest of the month. Narrowing the list is
    /// the single most effective way to make a small allowance last.
    /// </para>
    ///
    /// <para>
    /// Empty by default and read through <see cref="EffectiveMarkets"/>, for the binder-append
    /// reason described on <see cref="IngestionOptions.Sports"/>.
    /// </para>
    /// </summary>
    public string[] Markets { get; set; } = [];

    /// <summary>
    /// Markets per sport, overriding <see cref="Markets"/> for the sports named — e.g.
    /// <c>{ "mlb": ["moneyline", "total"], "nfl": ["moneyline", "spread", "total"] }</c>. A
    /// credit-billed provider charges each market on every call, so this is where the price of a
    /// scan is decided sport by sport. Ops shows what the list costs before anything is spent.
    /// </summary>
    public Dictionary<string, string[]> MarketsBySport { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The markets to request for one sport: its own list if it has one, else the common one.</summary>
    public string[] MarketsFor(string sportKey)
        => MarketsBySport.TryGetValue(sportKey, out var own) && own.Length > 0
            ? own.Select(NormaliseMarket).OfType<string>().Distinct().ToArray()
            : EffectiveMarkets;

    /// <summary>The markets to request, falling back to every market the platform models.</summary>
    public string[] EffectiveMarkets
        => Markets.Length > 0
            ? Markets.Select(NormaliseMarket).OfType<string>().Distinct().ToArray()
            : Core.Entities.Markets.V1.ToArray();

    /// <summary>
    /// Accepts what someone editing a config file would actually write.
    ///
    /// The canonical moneyline key is <c>h2h</c> — the provider's own term — which is not the
    /// word anyone reaches for. Left strict, "moneyline" would bind cleanly, reach the adapter
    /// unrecognised, and be sent verbatim: a request that still bills a credit and comes back
    /// with nothing in it. An unknown market is dropped instead, so a typo costs the market
    /// rather than the money.
    /// </summary>
    private static string? NormaliseMarket(string market) => market.Trim().ToLowerInvariant() switch
    {
        "h2h" or "moneyline" or "ml" or "money-line" => Core.Entities.Markets.Moneyline,
        "spread" or "spreads" or "handicap" or "line" => Core.Entities.Markets.Spread,
        "total" or "totals" or "overunder" or "over-under" or "ou" => Core.Entities.Markets.Total,
        _ => null
    };

    /// <summary>
    /// Pause between individual HTTP calls this adapter makes.
    ///
    /// Metered providers do not need this — their ceiling is published and the budget guard
    /// enforces it. An unmetered one does: a single day's box scores is one request per
    /// finished game, which for a full MLB slate is fifteen calls fired back to back. That is
    /// fine once a day and rude several hundred times over during a backfill.
    /// </summary>
    public TimeSpan RequestDelay { get; set; } = TimeSpan.Zero;
}
