using XLines.Core.Analytics;
using XLines.Core.Contracts;
using XLines.Core.Entities;
using XLines.Data;
using Microsoft.EntityFrameworkCore;

namespace XLines.Ingestion.Services;

/// <summary>
/// Resolves provider-specific identifiers onto our canonical rows.
///
/// This is the genuinely hard part of multi-source ingestion: ESPN's game id is not
/// odds-api.io's game id, and team names differ in punctuation and abbreviation. We match
/// on the source's own id first (cheap and exact), then fall back to normalised team names
/// plus start date, and record the discovered id so the next run takes the fast path.
/// </summary>
public partial class EntityResolver(XLinesDbContext db, TimeProvider clock, GamecastLanes? lanes = null)
{
    /// <summary>
    /// How far two providers' start times for the <i>same</i> fixture may differ.
    ///
    /// A book and a stats feed disagree by minutes about first pitch; nothing about one game
    /// puts them six hours apart. The next game in a series is a day away and a doubleheader's
    /// second game is about four hours away, so both fall outside this by construction — which
    /// is the whole point. The old window was 24 hours, and no status-keyed special case could
    /// make that safe: a neighbour left Live or Scheduled after an outage was still inside it.
    /// </summary>
    public static readonly TimeSpan SameFixtureDrift = TimeSpan.FromHours(6);

    /// <summary>
    /// The same, for the NFL. The league moves a kickoff after the books have listed it: an
    /// afternoon game to that night, a Sunday game to Saturday, Monday or Thursday. A club hosts
    /// the same opponent once a season, and the soonest a playoff could repeat a week 18 pairing is
    /// over five days later, so two sightings of one pairing within four days are one game. At six
    /// hours, Raiders at Browns moved from 1:00 to 8:20pm and became two (2026-11-29).
    /// </summary>
    public static readonly TimeSpan SameNflFixtureDrift = TimeSpan.FromDays(4);

    private static TimeSpan SameFixtureDriftFor(string sportKey)
        => string.Equals(sportKey, "nfl", StringComparison.OrdinalIgnoreCase) ? SameNflFixtureDrift : SameFixtureDrift;

    private readonly Dictionary<string, SourceKind?> _sourceKindCache = [];

    private readonly Dictionary<string, Sport> _sportCache = [];

    /// <summary>
    /// Teams already resolved in this scope, keyed by sport, source and the provider's own
    /// reference. A slate is thirty teams playing fifteen games, so without this the identity
    /// refresh below would re-query the same handful of rows for every game on the card.
    /// </summary>
    private readonly Dictionary<(int SportId, string SourceKey, string Reference), Team> _teamCache = [];

    public async Task<Sport> ResolveSportAsync(string sportKey, CancellationToken ct)
    {
        if (_sportCache.TryGetValue(sportKey, out var cached))
            return cached;

        var sport = await db.Sports.FirstOrDefaultAsync(s => s.Key == sportKey, ct);
        if (sport is null)
        {
            sport = new Sport { Key = sportKey, Name = sportKey.ToUpperInvariant() };
            db.Sports.Add(sport);
            await db.SaveChangesAsync(ct);
        }

        _sportCache[sportKey] = sport;
        return sport;
    }

    public Task<Team> ResolveTeamAsync(
        Sport sport, string sourceKey, string teamName, CancellationToken ct)
        => ResolveTeamAsync(sport, sourceKey, new CanonicalTeamRef(teamName), ct);

    /// <summary>
    /// Finds or creates a team, preferring the provider's own identifiers over its wording.
    ///
    /// <para>
    /// Three attempts, strongest first: the provider's team id, an exact name, then a
    /// normalised name. The id match matters because names are a weak key — providers disagree
    /// on punctuation and wording — and a wrong match here silently merges two franchises.
    /// </para>
    ///
    /// <para>
    /// The provider's abbreviation is taken when offered. We used to derive one from the name,
    /// which produced "CR" for the Colorado Rockies and "SFG" for the Giants where ESPN itself
    /// says "COL" and "SF" — invented identifiers that then appeared throughout the UI. A
    /// derived abbreviation is now only the fallback for a source that gives none.
    /// </para>
    /// </summary>
    public async Task<Team> ResolveTeamAsync(
        Sport sport, string sourceKey, CanonicalTeamRef reference, CancellationToken ct)
    {
        var cacheKey = (sport.Id, sourceKey, reference.SourceTeamId ?? reference.Name);

        if (_teamCache.TryGetValue(cacheKey, out var hit))
            return hit;

        var normalised = Normalise(reference.Name);
        var known = await db.Teams.Where(t => t.SportId == sport.Id).ToListAsync(ct);

        // Strongest: this source has told us its id for a team before.
        var team = reference.SourceTeamId is { } sourceTeamId
            ? known.FirstOrDefault(t => t.ExternalIds.TryGetValue(sourceKey, out var id) && id == sourceTeamId)
            : null;

        // Then the name — exact, then normalised, since providers differ on punctuation ("St. Louis"
        // vs "St Louis") and casing. Never onto a row this source already knows under another id:
        // that is someone else with the same name. Clubs do not share names; fighters do — two
        // "Bruno Silva"s have fought in the UFC — and taking the first would merge two careers.
        var unclaimed = known.Where(t => !ClaimedByAnother(t, sourceKey, reference.SourceTeamId)).ToList();

        team ??= unclaimed.FirstOrDefault(t => t.Name == reference.Name)
                 ?? unclaimed.FirstOrDefault(t => Normalise(t.Name) == normalised);

        // A source that gives only a full name says, from the desk's own table, what else the club
        // is called and its abbreviation, so it lands on the team another provider created rather
        // than beside it (ADR 0026). Only such a source sends these; nothing about the matched team
        // is changed but the id this source knows it by, below.
        team ??= KnownAsMatch(unclaimed, reference);

        if (team is null)
        {
            team = new Team
            {
                SportId = sport.Id,
                Name = UnusedName(known, reference),
                Abbrev = reference.Abbrev ?? reference.DeskAbbrev ?? Abbreviate(reference.Name),
                Color = Team.ValidColor(reference.Color),
                AlternateColor = Team.ValidColor(reference.AlternateColor)
            };
            db.Teams.Add(team);
            await db.SaveChangesAsync(ct);
        }
        else
        {
            var moved = false;

            if (reference.Abbrev is { Length: > 0 } official && team.Abbrev != official)
            {
                // A team first seen through a source with no abbreviation carries a derived one;
                // the first source that knows the real one corrects it.
                team.Abbrev = official;
                moved = true;
            }

            // The club's colours, from the one source that states them (ESPN's scoreboard). Taken
            // only when they read as six hex digits, and a source that sends none — a book, The
            // Odds API, a player upsert by name — never clears the ones held.
            if (Team.ValidColor(reference.Color) is { } colour && team.Color != colour)
            {
                team.Color = colour;
                moved = true;
            }

            if (Team.ValidColor(reference.AlternateColor) is { } alternate && team.AlternateColor != alternate)
            {
                team.AlternateColor = alternate;
                moved = true;
            }

            if (moved)
                await db.SaveChangesAsync(ct);
        }

        // The external id is the provider's id when there is one. Storing the name here — which
        // is what happened before — made the map useless for exactly the lookup it exists for.
        //
        // Crucially this never *downgrades*. The same source reaches this method by two routes
        // within one ingest: game resolution, which carries the provider's team id, and player
        // upsert, which has only a team name. Writing unconditionally meant the second route
        // overwrote the id with the name microseconds after the first stored it, so the ids
        // never survived a run and the improvement looked like it had not shipped.
        var hasEntry = team.ExternalIds.TryGetValue(sourceKey, out var existing);

        var write = reference.SourceTeamId is { } id
            ? !hasEntry || existing != id          // a real id always wins
            : !hasEntry;                           // a name only fills a gap

        if (write)
        {
            team.ExternalIds = new Dictionary<string, string>(team.ExternalIds)
            {
                [sourceKey] = reference.SourceTeamId ?? reference.Name
            };

            await db.SaveChangesAsync(ct);
        }

        _teamCache[cacheKey] = team;
        return team;
    }

    /// <summary>
    /// The UFC bout a book's fight is, or null when the desk holds none (ADR 0021).
    ///
    /// <para>
    /// A book lists every promotion under one MMA key and does not say which, so a fight is only
    /// ever <i>attached</i> to a bout ESPN created — never created from a book, which would put
    /// regional cards and other promotions on the desk. A bout is found by its two fighters, in
    /// either corner (books do not keep ESPN's red and blue), within a day and a half of the
    /// book's start: two fighters do not meet twice in a week, and a book's start for a card's
    /// fight is often the card's rather than the bout's. Both fighters by name, or one by name and
    /// the other by surname — a fighter billed under a new first name.
    /// </para>
    /// </summary>
    /// <returns>The bout's game with its fighters loaded, and whether the book's home is the bout's away.</returns>
    public async Task<(Game Game, bool Swapped)?> FindBoutAsync(
        Sport sport, string sourceKey, CanonicalGame canonical, CancellationToken ct)
    {
        var candidates = await db.Games
            .Include(g => g.HomeTeam)
            .Include(g => g.AwayTeam)
            .Where(g => g.SportId == sport.Id
                        && g.StartsAt > canonical.StartsAt - BoutDrift
                        && g.StartsAt < canonical.StartsAt + BoutDrift)
            .ToListAsync(ct);

        // This book has named the bout before: only which way round is left to read.
        var known = candidates.FirstOrDefault(g =>
            g.ExternalIds.TryGetValue(sourceKey, out var id) && id == canonical.SourceGameId);

        if (known is not null)
            return (known, Orientation(known, canonical)?.Swapped ?? false);

        var best = candidates
            .Where(g => !ClaimedByAnotherGameFrom(g, sourceKey, canonical.SourceGameId))
            .Select(g => (Game: g, Fit: Orientation(g, canonical)))
            .Where(x => x.Fit is not null)
            .OrderByDescending(x => x.Fit!.Value.Strength)
            .ThenBy(x => (x.Game.StartsAt - canonical.StartsAt).Duration())
            .FirstOrDefault();

        if (best.Game is not { } game)
            return null;

        game.ExternalIds = new Dictionary<string, string>(game.ExternalIds) { [sourceKey] = canonical.SourceGameId };
        await db.SaveChangesAsync(ct);

        return (game, best.Fit!.Value.Swapped);
    }

    public async Task<Game> ResolveGameAsync(
        Sport sport, string sourceKey, CanonicalGame canonical, CancellationToken ct)
    {
        var drift = SameFixtureDriftFor(sport.Key);
        var reach = drift > TimeSpan.FromDays(2) ? drift : TimeSpan.FromDays(2);
        var (earliest, latest) = (canonical.StartsAt - reach, canonical.StartsAt + reach);

        // Fast path: we have seen this provider id before.
        var candidates = await db.Games
            .Where(g => g.SportId == sport.Id && g.StartsAt > earliest && g.StartsAt < latest)
            .ToListAsync(ct);

        var game = candidates.FirstOrDefault(g =>
            g.ExternalIds.TryGetValue(sourceKey, out var id) && id == canonical.SourceGameId);

        // Whether the provider is talking about a fixture it has already named. Only then is
        // it authoritative about when that fixture starts — see the refresh below.
        var knownToThisProvider = game is not null;

        // Or about one another provider named at a time the league has since moved it from.
        var moved = false;

        // The same provider under another row of its account (SourceAccounts): The Odds API's events
        // and its odds name one game by one id, so a game the schedule created is the game the book
        // prices — exactly, even for a doubleheader's two games four hours apart. Only an account
        // with two rows has a sibling; every other source skips this.
        if (game is null)
        {
            var siblings = SourceAccounts.Sharing(sourceKey).Where(k => k != sourceKey).ToList();

            var sibling = siblings.Count == 0
                ? null
                : candidates.FirstOrDefault(g =>
                    siblings.Any(k => g.ExternalIds.TryGetValue(k, out var id) && id == canonical.SourceGameId)
                    && !ClaimedByAnotherGameFrom(g, sourceKey, canonical.SourceGameId));

            if (sibling is not null)
            {
                sibling.ExternalIds = new Dictionary<string, string>(sibling.ExternalIds) { [sourceKey] = canonical.SourceGameId };
                await db.SaveChangesAsync(ct);
                game = sibling;
            }
        }

        // Team identity is refreshed even when the game is already known.
        //
        // It used to happen only while creating a game, which meant a provider that started
        // supplying ids and official abbreviations improved nothing on a database that already
        // had its fixtures — every team kept the abbreviation we invented for it and the name
        // we had stored in place of an id. Teams are a bounded set and cached per scope, so on
        // a fifteen-game slate this is thirty lookups once and free thereafter.
        if (game is not null && (canonical.Home is not null || canonical.Away is not null))
        {
            var homeSide = canonical.Home is { } homeRef ? await ResolveTeamAsync(sport, sourceKey, homeRef, ct) : null;
            var awaySide = canonical.Away is { } awayRef ? await ResolveTeamAsync(sport, sourceKey, awayRef, ct) : null;

            // A bout's fighters follow the card (ADR 0021). A short-notice replacement keeps the
            // bout and changes a corner, and a corner read the wrong way round would put the
            // result's 1–0 on the loser. A club never changes its fixture's sides, so only a
            // fight is corrected, and only by the schedule's authority.
            if (FightSports.IsFight(sport.Key)
                && homeSide is not null && awaySide is not null
                && (game.HomeTeamId != homeSide.Id || game.AwayTeamId != awaySide.Id)
                && await IsScheduleAuthorityAsync(sourceKey, ct))
            {
                game.HomeTeamId = homeSide.Id;
                game.AwayTeamId = awaySide.Id;
                await db.SaveChangesAsync(ct);
            }
        }

        if (game is null)
        {
            // Use the provider's team identity when it gave one; otherwise the name is all
            // there is to go on.
            var home = await ResolveTeamAsync(
                sport, sourceKey, canonical.Home ?? new CanonicalTeamRef(canonical.HomeTeamName), ct);

            var away = await ResolveTeamAsync(
                sport, sourceKey, canonical.Away ?? new CanonicalTeamRef(canonical.AwayTeamName), ct);

            // Slow path: the same fixture as a *different* provider named it.
            //
            // This exists to unify one game across sources, so it must never merge two games
            // from the same source. A candidate already carrying a different id from this
            // provider is, by that provider's own reckoning, a different fixture — and the
            // fast path above has already ruled out it being this one.
            //
            // Without that exclusion the time window decides, and no window is safe: a series
            // puts the same two teams eighteen hours apart, a doubleheader puts them four.
            // Both are inside any window wide enough to absorb the scheduling drift this is
            // meant to tolerate, and the result was one fixture per series silently overwritten
            // by the next — its start time, its score and its identifier all replaced.
            //
            // The window is the drift two providers can show for one fixture, not a day: a
            // 24-hour window held both today's final and tomorrow's game when a book named
            // tomorrow's, and whichever row came first took the book's id and had its start
            // "corrected" a day forward. Within the window the nearest start time wins.
            game = candidates
                .Where(g => g.HomeTeamId == home.Id
                            && g.AwayTeamId == away.Id
                            && (g.StartsAt - canonical.StartsAt).Duration() < drift
                            && !ClaimedByAnotherGameFrom(g, sourceKey, canonical.SourceGameId))
                .OrderBy(g => (g.StartsAt - canonical.StartsAt).Duration())
                .FirstOrDefault();

            moved = game is not null && (game.StartsAt - canonical.StartsAt).Duration() >= SameFixtureDrift;

            if (game is null)
            {
                game = new Game
                {
                    SportId = sport.Id,
                    HomeTeamId = home.Id,
                    AwayTeamId = away.Id,
                    StartsAt = canonical.StartsAt,
                    Status = MapStatus(canonical.Status),
                    // The provider's stamp when it gives one; the calendar's rule when it does not.
                    SeasonYear = canonical.SeasonYear ?? SeasonCalendar.YearOf(sport.Key, canonical.StartsAt),
                    SeasonType = canonical.SeasonType ?? SeasonCalendar.TypeOf(sport.Key, canonical.StartsAt)
                };
                db.Games.Add(game);
            }

            game.ExternalIds = new Dictionary<string, string>(game.ExternalIds)
            {
                [sourceKey] = canonical.SourceGameId
            };

            await db.SaveChangesAsync(ct);
        }

        // Scores and status arrive later than the fixture itself, so always refresh them.
        var changed = false;

        // So does the schedule. A game can be moved, and the stats feed correcting the start
        // time of a fixture it has already named is the most reliable statement about it
        // available — so it is taken. A book is not a schedule authority: its commence time
        // differs from the feed's by minutes, and letting both write meant one UPDATE per game
        // per run for ever, with every start-time cutoff downstream depending on which
        // provider ran last.
        if ((knownToThisProvider || moved)
            && game!.StartsAt != canonical.StartsAt
            && await IsScheduleAuthorityAsync(sourceKey, ct))
        {
            game.StartsAt = canonical.StartsAt;
            changed = true;
        }

        if (canonical.HomeScore is not null && game.HomeScore != canonical.HomeScore)
        {
            game.HomeScore = canonical.HomeScore;
            changed = true;
        }

        if (canonical.AwayScore is not null && game.AwayScore != canonical.AwayScore)
        {
            game.AwayScore = canonical.AwayScore;
            changed = true;
        }

        var status = MapStatus(canonical.Status);
        if (canonical.Status is not null && game.Status != status)
        {
            game.Status = status;
            changed = true;
        }

        // The provider's season stamp outranks the rule that filled the column for rows written
        // before it existed, so a game ESPN sees again corrects itself.
        if (canonical.SeasonYear is { } seasonYear && game.SeasonYear != seasonYear)
        {
            game.SeasonYear = seasonYear;
            changed = true;
        }

        if (canonical.SeasonType is { } seasonType && game.SeasonType != seasonType)
        {
            game.SeasonType = seasonType;
            changed = true;
        }

        var happened = false;

        if (canonical.Live is { } live && await ApplyLiveAsync(game, sourceKey, live, ct) is { Moved: true } applied)
        {
            game.LiveUpdatedAt = clock.GetUtcNow();
            changed = true;
            happened = applied.Happened;
        }

        if (changed)
            await db.SaveChangesAsync(ct);

        // Something happened on the field, as the scoreboard tells it, and the scoreboard usually
        // hears of a play before the summary holds it: the gamecast feed in this process is asked
        // for a read of the game now rather than at its next turn. Asked once the row is saved, so
        // a window woken by the feed's write already reads the header that announced the play. The
        // feed decides whether it reads the game at all (its leagues, in play) and how soon.
        if (happened && game.Status == GameStatus.Live)
            lanes?.AskRead(game.Id, clock.GetUtcNow(), played: true);

        return game;
    }

    /// <summary>
    /// Writes the state of play onto the game, change-only, and says whether anything moved.
    ///
    /// <para>
    /// The live poll runs every few seconds while a game is on, and a saved row is what raises the
    /// desk's change notice. So a property is assigned only when its value differs — exactly as the
    /// score and status are above — and a poll that saw nothing new leaves the row unmodified and
    /// fires nothing. The two jsonb columns are compared as json, not as text: Postgres hands jsonb
    /// back re-spaced and with its keys reordered, and a string comparison called the linescore
    /// changed on every poll.
    /// </para>
    ///
    /// <para>
    /// A canonical game with no live state (a book's) never reaches here: silence is not a reset.
    /// One that is no longer in play clears the situation whatever the provider left on it — a
    /// final has no down and distance — and keeps the period, clock, status line and linescore,
    /// which are still true of it.
    /// </para>
    ///
    /// <para>
    /// Says apart whether a play happened: the last play's words, the side with the ball, or the
    /// down, distance and spot moved. The clock running, a timeout count or the linescore alone is
    /// not a play the gamecast has to go and read.
    /// </para>
    /// </summary>
    private async Task<(bool Moved, bool Happened)> ApplyLiveAsync(Game game, string sourceKey, CanonicalLive live, CancellationToken ct)
    {
        var moved = false;

        void Set<T>(T current, T value, Action<T> assign)
        {
            if (EqualityComparer<T>.Default.Equals(current, value))
                return;

            assign(value);
            moved = true;
        }

        var before = (game.LastPlay, game.PossessionTeamId, game.Down, game.Distance, game.YardLine, game.DownDistanceText);

        void SetJson(string? current, string? value, Action<string?> assign)
        {
            if (JsonColumns.Same(current, value))
                return;

            assign(value);
            moved = true;
        }

        Set(game.Period, live.Period, v => game.Period = v);
        Set(game.DisplayClock, live.DisplayClock, v => game.DisplayClock = v);
        Set(game.ClockSeconds, live.ClockSeconds, v => game.ClockSeconds = v);
        Set(game.StatusDetail, live.StatusDetail, v => game.StatusDetail = v);
        SetJson(game.Linescore, JsonColumns.Linescore(live.HomeLinescore, live.AwayLinescore), v => game.Linescore = v);

        var inPlay = game.Status == GameStatus.Live;

        var possession = inPlay && live.PossessionSourceTeamId is { } espnTeam
            ? await PossessionAsync(game, sourceKey, espnTeam, ct)
            : null;

        Set(game.PossessionTeamId, possession, v => game.PossessionTeamId = v);
        Set(game.Down, inPlay ? live.Down : null, v => game.Down = v);
        Set(game.Distance, inPlay ? live.Distance : null, v => game.Distance = v);
        Set(game.YardLine, inPlay ? live.YardLine : null, v => game.YardLine = v);
        Set(game.DownDistanceText, inPlay ? live.DownDistanceText : null, v => game.DownDistanceText = v);
        Set(game.PossessionText, inPlay ? live.PossessionText : null, v => game.PossessionText = v);
        Set(game.IsRedZone, inPlay ? live.IsRedZone : null, v => game.IsRedZone = v);
        Set(game.HomeTimeouts, inPlay ? live.HomeTimeouts : null, v => game.HomeTimeouts = v);
        Set(game.AwayTimeouts, inPlay ? live.AwayTimeouts : null, v => game.AwayTimeouts = v);
        Set(game.LastPlay, inPlay ? live.LastPlay : null, v => game.LastPlay = v);
        SetJson(game.LastPlayAthletes, inPlay ? live.LastPlayAthletesJson : null, v => game.LastPlayAthletes = v);
        SetJson(game.Situation, inPlay ? live.SituationJson : null, v => game.Situation = v);

        var happened = inPlay
                       && before != (game.LastPlay, game.PossessionTeamId, game.Down, game.Distance, game.YardLine, game.DownDistanceText);

        return (moved, happened);
    }

    /// <summary>
    /// Our team for ESPN's possession id — this game's home or away, by the id the provider gave
    /// each when they were resolved. Never a lookup across the league and never a new team: a
    /// possession naming neither side is a payload we do not understand, and reads as no one.
    /// </summary>
    private async Task<int?> PossessionAsync(Game game, string sourceKey, string sourceTeamId, CancellationToken ct)
    {
        foreach (var teamId in (int[])[game.HomeTeamId, game.AwayTeamId])
        {
            var team = await db.Teams.FindAsync([teamId], ct);

            if (team is not null && team.ExternalIds.TryGetValue(sourceKey, out var id) && id == sourceTeamId)
                return team.Id;
        }

        return null;
    }

    /// <summary>
    /// Whether a provider's start time is believed over the one on record: stats feeds are,
    /// odds feeds are not. A key with no source row — a test double, a provider seeded later —
    /// is taken at its word, which is the behaviour a lone provider always had.
    /// </summary>
    private async Task<bool> IsScheduleAuthorityAsync(string sourceKey, CancellationToken ct)
    {
        if (!_sourceKindCache.TryGetValue(sourceKey, out var kind))
        {
            kind = await db.Sources
                .Where(s => s.Key == sourceKey)
                .Select(s => (SourceKind?)s.Kind)
                .FirstOrDefaultAsync(ct);

            _sourceKindCache[sourceKey] = kind;
        }

        return kind != SourceKind.Odds;
    }
}
