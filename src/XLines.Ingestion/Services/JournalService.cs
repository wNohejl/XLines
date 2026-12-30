using XLines.Core.Analytics;
using XLines.Core.Entities;
using XLines.Data;
using XLines.Data.CrossReference;
using Microsoft.EntityFrameworkCore;

namespace XLines.Ingestion.Services;

/// <summary>What came of keeping a play against a bet.</summary>
public enum MomentKept
{
    Kept,

    /// <summary>The bet holds that play already.</summary>
    Already,

    /// <summary>The bet is on no game the desk holds, so it has no plays to keep.</summary>
    NoGame,

    /// <summary>The bet's game holds no such play.</summary>
    NoPlay,

    /// <summary>There is no such bet.</summary>
    NoEntry
}

/// <summary>What came of it, and every play the bet then holds, in play order; none where nothing was kept.</summary>
public sealed record MomentKeeping(MomentKept Outcome, IReadOnlyList<KeptMoment> Moments)
{
    public static MomentKeeping Refused(MomentKept why) => new(why, []);
}

/// <summary>
/// The journal's reads and writes: logging, editing and deleting entries and parlays, and the
/// lists the form picks from.
///
/// <para>
/// An edit to a graded entry is re-graded, not left standing: change the line on a spread that
/// was marked a win and the win may no longer be true. The entry goes back to pending with its
/// close cleared, and settlement grades it again from the game — the same path every other
/// entry takes, so an edited result can never disagree with the rule an unedited one follows.
/// A result the operator set by hand on a market nothing grades is theirs and is kept.
/// </para>
/// </summary>
public class JournalService(XLinesDbContext db, SettlementService settlement, TimeProvider clock)
{
    /// <summary>Books every desk knows, before any has been seen in the data.</summary>
    public static readonly IReadOnlyList<string> CommonBooks =
        ["betmgm", "bet365", "caesars", "draftkings", "espnbet", "fanatics", "fanduel", "pinnacle"];

    public async Task<IReadOnlyList<JournalEntry>> EntriesAsync(JournalFilter filter, CancellationToken ct = default)
    {
        var query = db.JournalEntries.AsNoTracking()
            .Include(e => e.Game).ThenInclude(g => g!.HomeTeam)
            .Include(e => e.Game).ThenInclude(g => g!.AwayTeam)
            .Include(e => e.Game).ThenInclude(g => g!.Sport)
            .Where(e => e.ParlayGroupId == null);

        query = filter.Status switch
        {
            JournalStatus.Pending => query.Where(e => e.Result == EntryResult.Pending),
            JournalStatus.Settled => query.Where(e => e.Result != EntryResult.Pending),
            _ => query
        };

        if (filter.SportKey is { Length: > 0 } sport)
            query = query.Where(e => e.Game != null && e.Game.Sport!.Key == sport);

        if (filter.Book is { Length: > 0 } book)
            query = query.Where(e => e.Book.ToLower() == book.ToLower());

        if (filter.Since is { } since)
            query = query.Where(e => e.PlacedAt >= since);

        // Newest game first, not newest placement: a bet placed days ahead on a later game
        // belongs above one placed an hour ago on tonight's. Ordered before the Take, so the
        // hundred kept are the hundred latest games. PlacedAt breaks ties and dates an untracked
        // bet, which has no game. The grid's initial sort is the same key (GameStart).
        return await query
            .OrderByDescending(e => e.Game != null ? e.Game.StartsAt : e.PlacedAt)
            .ThenByDescending(e => e.PlacedAt)
            .Take(filter.Take).ToListAsync(ct);
    }

    /// <summary>When the bet's game starts, or when it was placed if it is not on a tracked game: the Journal's order.</summary>
    public static DateTimeOffset GameStart(JournalEntry entry) => entry.Game?.StartsAt ?? entry.PlacedAt;

    /// <summary>When the parlay's last leg starts (its legs' games loaded), or when it was placed if no leg is on a tracked game.</summary>
    public static DateTimeOffset LastLegStart(Parlay parlay)
        => parlay.Legs.Where(l => l.Game != null).Select(l => l.Game!.StartsAt).DefaultIfEmpty(parlay.PlacedAt).Max();

    /// <summary>Parlays under the same filter, each with its legs and their games.</summary>
    public async Task<IReadOnlyList<Parlay>> ParlaysAsync(JournalFilter filter, CancellationToken ct = default)
    {
        var query = db.Parlays.AsNoTracking()
            .Include(p => p.Legs).ThenInclude(l => l.Game).ThenInclude(g => g!.HomeTeam)
            .Include(p => p.Legs).ThenInclude(l => l.Game).ThenInclude(g => g!.AwayTeam)
            .Include(p => p.Legs).ThenInclude(l => l.Game).ThenInclude(g => g!.Sport)
            .AsSplitQuery()
            .AsQueryable();

        query = filter.Status switch
        {
            JournalStatus.Pending => query.Where(p => p.Result == EntryResult.Pending),
            JournalStatus.Settled => query.Where(p => p.Result != EntryResult.Pending),
            _ => query
        };

        if (filter.SportKey is { Length: > 0 } sport)
            query = query.Where(p => p.Legs.Any(l => l.Game != null && l.Game.Sport!.Key == sport));

        if (filter.Book is { Length: > 0 } book)
            query = query.Where(p => p.Book.ToLower() == book.ToLower());

        if (filter.Since is { } since)
            query = query.Where(p => p.PlacedAt >= since);

        // By the last leg's game, newest first — a parlay is live until its last leg is. Done in
        // SQL, before the Take: the key is a correlated MAX over the legs' games, which Npgsql
        // translates, so the database keeps the latest hundred rather than the client sorting
        // whichever hundred were placed last. A parlay with no leg on a tracked game falls back
        // to its PlacedAt. Same key as LastLegStart, which the grid sorts by.
        return await query
            .OrderByDescending(p => p.Legs.Where(l => l.Game != null)
                                          .Max(l => (DateTimeOffset?)l.Game!.StartsAt) ?? p.PlacedAt)
            .ThenByDescending(p => p.PlacedAt)
            .Take(filter.Take).ToListAsync(ct);
    }

    /// <summary>
    /// What Performance reads, under its filters: the ledger — every bet once, parlays as one row
    /// (see <see cref="ParlayGrading.Ledger"/>) — and the selections CLV is measured on, which are
    /// straight bets and parlay legs alike, since a leg is priced against the close like any bet.
    ///
    /// <para>
    /// Filtered in memory after one load (<see cref="Narrow"/>). A journal is hundreds of rows,
    /// not millions, and the filters cut across straights and parlays in ways one query per shape
    /// would repeat. Virtual so a render test can stand a journal in memory behind the window.
    /// </para>
    /// </summary>
    public virtual async Task<PerformanceSet> PerformanceAsync(PerformanceFilter filter, CancellationToken ct = default)
    {
        var entries = await db.JournalEntries.AsNoTracking()
            .Include(e => e.Game).ThenInclude(g => g!.Sport)
            .ToListAsync(ct);

        var parlays = await db.Parlays.AsNoTracking()
            .Include(p => p.Legs).ThenInclude(l => l.Game).ThenInclude(g => g!.Sport)
            .ToListAsync(ct);

        var whole = new PerformanceSet(
            ParlayGrading.Ledger(entries, parlays),
            entries.Where(e => e.IsGraded).ToList());

        return Narrow(whole, filter);
    }

    /// <summary>
    /// The part of a whole <see cref="PerformanceSet"/> a filter keeps, in the order it was read.
    /// The filter <see cref="PerformanceAsync"/> applies, as a pure step: the Performance window
    /// reads the whole once for its pickers and narrows it here for its figures, rather than
    /// asking the database a second time for a subset of what it already holds.
    /// </summary>
    public static PerformanceSet Narrow(PerformanceSet whole, PerformanceFilter filter)
    {
        bool Keep(JournalEntry e)
            => (filter.SportKey is not { Length: > 0 } sport || e.Game?.Sport?.Key == sport)
               && (filter.SeasonYear is not { } season || e.Game?.SeasonYear == season)
               && (filter.Book is not { Length: > 0 } book || string.Equals(e.Book, book, StringComparison.OrdinalIgnoreCase))
               && (filter.Market is not { Length: > 0 } market || e.Market == market)
               && (filter.Since is not { } since || (e.SettledAt ?? e.PlacedAt) >= since);

        return new PerformanceSet(whole.Ledger.Where(Keep).ToList(), whole.Selections.Where(Keep).ToList());
    }

    /// <summary>The bankroll the curve starts from. Zero until the operator says otherwise. Virtual for the same render tests.</summary>
    public virtual async Task<decimal> StartingBankrollAsync(CancellationToken ct = default)
    {
        var setting = await db.AppSettings.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == AppSetting.StartingBankroll, ct);

        return decimal.TryParse(setting?.Value, System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture, out var amount) ? amount : 0m;
    }

    public async Task SetStartingBankrollAsync(decimal amount, CancellationToken ct = default)
    {
        var value = amount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var setting = await db.AppSettings.FirstOrDefaultAsync(s => s.Key == AppSetting.StartingBankroll, ct);

        if (setting is null)
            db.AppSettings.Add(new AppSetting { Key = AppSetting.StartingBankroll, Value = value });
        else
            setting.Value = value;

        await db.SaveChangesAsync(ct);
    }

    /// <summary>Every entry on one game, straight or a leg — what the Game window lists.</summary>
    public async Task<IReadOnlyList<JournalEntry>> OnGameAsync(int gameId, CancellationToken ct = default)
        => await db.JournalEntries.AsNoTracking()
            .Include(e => e.Parlay)
            .Where(e => e.GameId == gameId)
            .OrderByDescending(e => e.PlacedAt)
            .ToListAsync(ct);

    /// <summary>One straight bet by id, as it stands: the wager window's edit door reads it.</summary>
    public Task<JournalEntry?> EntryAsync(int id, CancellationToken ct = default)
        => db.JournalEntries.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, ct);

    /// <summary>
    /// Logs a straight bet, or edits one when <paramref name="id"/> is given. An edit reads and
    /// writes the entry under its row lock: one that moves the bet to another game empties its kept
    /// plays, and has to see a play another desk is keeping at that moment to empty it too.
    /// </summary>
    public async Task<JournalEntry> SaveEntryAsync(EntryDraft draft, int? id = null, CancellationToken ct = default)
    {
        JournalEntry entry;
        var regrade = false;

        if (id is { } existingId)
        {
            (entry, regrade) = await WithEntryLockedAsync(existingId, async held =>
            {
                if (held is null)
                    throw new InvalidOperationException($"There is no journal entry {existingId}.");

                if (held.IsParlayLeg)
                    throw new InvalidOperationException("A parlay leg is edited with its parlay.");

                var changed = Apply(held, draft);
                await db.SaveChangesAsync(ct);
                return (held, changed);
            }, ct);
        }
        else
        {
            entry = new JournalEntry { PlacedAt = clock.GetUtcNow(), Result = EntryResult.Pending };
            db.JournalEntries.Add(entry);
            Apply(entry, draft);
            await db.SaveChangesAsync(ct);
        }

        ForgetBooks();

        if (regrade)
            await settlement.SettleAsync(ct);

        return entry;
    }

    /// <summary>Logs a parlay with its legs. Each leg is a selection with no stake of its own.</summary>
    public async Task<Parlay> SaveParlayAsync(ParlayDraft draft, CancellationToken ct = default)
    {
        if (draft.Legs.Count < 2)
            throw new InvalidOperationException("A parlay has at least two legs.");

        var placed = clock.GetUtcNow();
        var parlay = new Parlay
        {
            Book = Normalise(draft.Book),
            Stake = draft.Stake,
            PriceQuoted = draft.PriceQuoted is 0 ? null : draft.PriceQuoted,
            Note = Blank(draft.Note),
            PlacedAt = placed
        };

        foreach (var leg in draft.Legs)
        {
            var entry = new JournalEntry { PlacedAt = placed, Result = EntryResult.Pending };
            Apply(entry, leg with { Stake = 0m, Book = draft.Book, Note = null });
            parlay.Legs.Add(entry);
        }

        db.Parlays.Add(parlay);
        await db.SaveChangesAsync(ct);
        ForgetBooks();
        return parlay;
    }

    /// <summary>
    /// Logs several straight bets as one save — the slip's straight mode. One
    /// <c>SaveChangesAsync</c> is one implicit transaction, so a slip is logged whole or not at
    /// all: a half-logged slip would leave the operator guessing which bets reached the journal.
    /// </summary>
    public async Task<IReadOnlyList<JournalEntry>> SaveEntriesAsync(IReadOnlyList<EntryDraft> drafts, CancellationToken ct = default)
    {
        if (drafts.Count == 0)
            return [];

        var placed = clock.GetUtcNow();
        var entries = new List<JournalEntry>(drafts.Count);

        foreach (var draft in drafts)
        {
            var entry = new JournalEntry { PlacedAt = placed, Result = EntryResult.Pending };
            Apply(entry, draft);
            entries.Add(entry);
        }

        db.JournalEntries.AddRange(entries);
        await db.SaveChangesAsync(ct);
        ForgetBooks();
        return entries;
    }

    /// <summary>
    /// The newest straight bet on one side since a moment, at any book — what the wager window's
    /// duplicate check names. Any book, because a second bet on the Bills is the same exposure
    /// whether it went on at DraftKings or at Pinnacle; the check's sentence names the book the
    /// earlier one was at. A parlay leg is left out: it has no stake of its own, and "already $0
    /// on this side" is not a sentence. Outcome compares without case, because the manual form
    /// takes a typed team name.
    /// </summary>
    public async Task<JournalEntry?> LatestOnSideAsync(
        int gameId, string market, string outcome, DateTimeOffset since, CancellationToken ct = default)
    {
        var side = outcome.Trim().ToLower();

        return await db.JournalEntries.AsNoTracking()
            .Where(e => e.ParlayGroupId == null
                        && e.GameId == gameId
                        && e.Market == market
                        && e.PlacedAt >= since
                        && e.Outcome.ToLower() == side)
            .OrderByDescending(e => e.PlacedAt)
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>
    /// Keeps a play of the entry's game against it, a straight bet or a leg. What is said of the
    /// play is read here from the plays held, never taken from the caller.
    /// </summary>
    public Task<MomentKeeping> KeepMomentAsync(int id, long sequence, CancellationToken ct = default)
        => WithEntryLockedAsync(id, async entry =>
        {
            if (entry is null)
                return MomentKeeping.Refused(MomentKept.NoEntry);

            if (entry.KeptMoments.Any(m => m.Sequence == sequence))
                return MomentKeeping.Refused(MomentKept.Already);

            if (entry.GameId is not { } gameId)
                return MomentKeeping.Refused(MomentKept.NoGame);

            // Two rows can share a sequence (one the provider no longer lists); the later is the play,
            // as the Gamecast page draws it.
            var play = await db.GamePlays.AsNoTracking()
                .Where(p => p.GameId == gameId && p.Sequence == sequence)
                .OrderByDescending(p => p.Id)
                .FirstOrDefaultAsync(ct);
            if (play is null)
                return MomentKeeping.Refused(MomentKept.NoPlay);

            entry.KeptMoments = [.. entry.KeptMoments.Append(KeptMoment.Of(play, clock.GetUtcNow())).OrderBy(m => m.Sequence)];
            await db.SaveChangesAsync(ct);
            return new MomentKeeping(MomentKept.Kept, entry.KeptMoments);
        }, ct);

    /// <summary>Lets a kept play go; false when the entry is gone or does not hold it.</summary>
    public Task<bool> DropMomentAsync(int id, long sequence, CancellationToken ct = default)
        => WithEntryLockedAsync(id, async entry =>
        {
            if (entry is null || entry.KeptMoments.All(m => m.Sequence != sequence))
                return false;

            entry.KeptMoments = [.. entry.KeptMoments.Where(m => m.Sequence != sequence)];
            await db.SaveChangesAsync(ct);
            return true;
        }, ct);

    /// <summary>
    /// Reads an entry with its row locked, changes it, and commits: one writer at a time.
    ///
    /// <para>
    /// The kept plays are one jsonb list, written whole. Two desks on the same database (the Blazor
    /// desk and the Vue one, or two windows of either) that each read the list and wrote it back
    /// would leave only the second writer's play. <c>FOR UPDATE</c> makes the second wait for the
    /// first and read what it wrote. An entry the context already held from before the lock is read
    /// again; one it did not is read once, after it.
    /// </para>
    ///
    /// <para>
    /// Inside a caller's transaction the lock joins it and nothing is committed here. Otherwise the
    /// transaction runs under the execution strategy, which a retrying connection requires.
    /// </para>
    /// </summary>
    private Task<T> WithEntryLockedAsync<T>(int id, Func<JournalEntry?, Task<T>> change, CancellationToken ct)
        => InTransactionAsync(async () =>
        {
            await db.Database.ExecuteSqlAsync(
                $"""SELECT 1 FROM "JournalEntries" WHERE "Id" = {id} FOR UPDATE""", ct);

            if (db.JournalEntries.Local.FindEntry(id) is not { } tracked)
                return await change(await db.JournalEntries.FirstOrDefaultAsync(e => e.Id == id, ct));

            // A reload of a row that is gone lets go of the entity.
            await tracked.ReloadAsync(ct);
            return await change(tracked.State == EntityState.Detached ? null : tracked.Entity);
        }, ct);

    /// <summary>Runs work that takes row locks in the caller's transaction, or in one of its own.</summary>
    private async Task<T> InTransactionAsync<T>(Func<Task<T>> locked, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is not null)
            return await locked();

        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var result = await locked();
            await transaction.CommitAsync(ct);
            return result;
        });
    }

    /// <summary>Deletes a straight entry. A leg goes with its parlay, not on its own.</summary>
    public async Task DeleteEntryAsync(int id, CancellationToken ct = default)
    {
        var entry = await db.JournalEntries.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (entry is null)
            return;

        if (entry.IsParlayLeg)
            throw new InvalidOperationException("A parlay leg is deleted with its parlay.");

        db.JournalEntries.Remove(entry);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteParlayAsync(Guid id, CancellationToken ct = default)
    {
        var parlay = await db.Parlays.Include(p => p.Legs).FirstOrDefaultAsync(p => p.Id == id, ct);
        if (parlay is null)
            return;

        db.Parlays.Remove(parlay);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Edits a logged parlay: its stake, the book's price, the book and the note, and the price
    /// taken on any leg.
    ///
    /// <para>
    /// The rule is the one an edited entry follows. A settled parlay whose money changed — the
    /// stake, the book's price or a leg's price — or whose book changed goes back to pending,
    /// and settlement grades it again from its legs: a win paid at the old stake is not what
    /// the new one pays. Each leg is written as the slip wrote it, at no stake and at the
    /// parlay's book, so a graded leg whose price or book changed is re-graded and priced
    /// against the close again, as an edited entry is. A note alone leaves the result standing.
    /// </para>
    ///
    /// <para>
    /// A result the operator set by hand on a parlay settlement cannot grade — a leg that is a
    /// described bet, or on no tracked game — is theirs and is kept, at the new money: a loss
    /// still pays nothing, a push or void returns the stake, and a win is paid at the book's
    /// price. A win with no book's price left has nothing to pay it at, so it goes back to
    /// pending for the operator to settle again, as the Journal's Settle offers no win there.
    /// </para>
    /// </summary>
    public async Task<Parlay> UpdateParlayAsync(Guid id, ParlayEdit edit, CancellationToken ct = default)
    {
        if (edit.Stake <= 0)
            throw new ArgumentOutOfRangeException(nameof(edit), "A parlay's stake is above zero.");

        var parlay = await db.Parlays.Include(p => p.Legs).FirstAsync(p => p.Id == id, ct);
        var prices = edit.LegPrices ?? new Dictionary<int, decimal>();

        if (prices.Keys.Any(legId => parlay.Legs.All(l => l.Id != legId)))
            throw new InvalidOperationException("A leg is edited with its own parlay.");

        if (prices.Values.Any(p => p is > -100m and < 100m))
            throw new ArgumentOutOfRangeException(nameof(edit), "A leg's price is −100 or lower, or +100 or higher.");

        var book = Normalise(edit.Book);
        var quoted = edit.PriceQuoted is 0 ? null : edit.PriceQuoted;

        var changed = parlay.Stake != edit.Stake || parlay.PriceQuoted != quoted || parlay.Book != book;

        parlay.Book = book;
        parlay.Stake = edit.Stake;
        parlay.PriceQuoted = quoted;
        parlay.Note = Blank(edit.Note);

        var legsRegraded = false;

        foreach (var leg in parlay.Legs)
        {
            var price = prices.GetValueOrDefault(leg.Id, leg.PriceTaken);
            var repriced = price != leg.PriceTaken;
            changed |= repriced;

            // A price typed here is the operator's word, not the desk's, as it is on an entry.
            legsRegraded |= Apply(leg, new EntryDraft(
                leg.GameId, leg.Market, leg.FreeTextMarket, leg.Outcome, leg.LineTaken,
                price, 0m, book, leg.Note, leg.ManualPrice || repriced));
        }

        var regrade = false;

        if (changed && parlay.Result != EntryResult.Pending)
        {
            // A result carried at the new money keeps the moment it settled; one sent back to
            // pending loses it, and settlement stamps its own.
            ParlayGrading.Apply(parlay,
                parlay.Legs.All(Gradable) ? new ParlayOutcome(EntryResult.Pending, null) : CarriedByHand(parlay),
                parlay.SettledAt ?? clock.GetUtcNow());

            regrade = parlay.Result == EntryResult.Pending;
        }

        await db.SaveChangesAsync(ct);
        ForgetBooks();

        if (regrade || legsRegraded)
            await settlement.SettleAsync(ct);

        return parlay;
    }

    /// <summary>Sets a parlay's result by hand — for the one a missing price left pending.</summary>
    public async Task SetParlayResultAsync(Guid id, EntryResult result, decimal? payout, CancellationToken ct = default)
    {
        var parlay = await db.Parlays.FirstAsync(p => p.Id == id, ct);

        ParlayGrading.Apply(parlay, new ParlayOutcome(result, result switch
        {
            EntryResult.Win => payout,
            EntryResult.Loss => 0m,
            EntryResult.Push or EntryResult.Void => parlay.Stake,
            _ => null
        }), clock.GetUtcNow());

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// The books to pick from: the common ones, and any the data has seen. A picker rather than a
    /// text box, because "DraftKings", "draftkings" and "DK" are one book to a person and three to
    /// every breakdown and close lookup.
    ///
    /// <para>
    /// Cached for <see cref="BooksTtl"/> per database (<see cref="BooksCache"/>): the query reads
    /// every closing line, and the Journal, the Place wager window and the take's price fields all
    /// ask for it on opening, while the set of books changes a few times a season. A save through
    /// this service drops the cache, so a book just typed is offered at once; a book that arrives
    /// any other way — a closing line ingested, a journal import — is offered within the TTL.
    /// Nothing here differs by reader: the books are not tier-filtered.
    /// </para>
    /// </summary>
    public async Task<IReadOnlyList<string>> KnownBooksAsync(CancellationToken ct = default)
    {
        var key = BooksKey();
        BooksCache.Entry? cached = null;

        if (key is not null)
        {
            cached = BooksCache.Entries.GetOrAdd(key, _ => new BooksCache.Entry(null));
            if (cached.Books is { } fresh && Environment.TickCount64 - cached.At < (long)BooksTtl.TotalMilliseconds)
                return fresh;
        }

        var seen = await db.ClosingLines.Select(c => c.Book.ToLower())
            .Union(db.JournalEntries.Select(e => e.Book.ToLower()))
            .Union(db.Parlays.Select(p => p.Book.ToLower()))
            .Distinct()
            .ToListAsync(ct);

        IReadOnlyList<string> books = seen.Concat(CommonBooks)
            .Where(b => b.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Kept only if no save dropped the cache while the query ran: TryUpdate compares by
        // reference, and a drop replaces the entry, so a list read before a save never outlives it.
        if (key is not null && cached is not null)
            BooksCache.Entries.TryUpdate(key, new BooksCache.Entry(books), cached);

        return books;
    }

    /// <summary>How long the book list stands before it is read again.</summary>
    public static readonly TimeSpan BooksTtl = TimeSpan.FromSeconds(60);

    /// <summary>
    /// The cache's key: the database this context reads. The service is scoped, so the cache is
    /// static and must tell databases apart — the Testcontainers suites each run on their own.
    /// Null for a provider with no connection string, which is never cached.
    /// </summary>
    private string? BooksKey() => db.Database.IsRelational() ? db.Database.GetConnectionString() : null;

    /// <summary>Drops this database's cached book list, after a save that may have written a new book.</summary>
    private void ForgetBooks()
    {
        if (BooksKey() is { } key)
            BooksCache.Entries[key] = new BooksCache.Entry(null);
    }

    /// <summary>The book lists read, per database. Static because the service is scoped; see <see cref="KnownBooksAsync"/>.</summary>
    private static class BooksCache
    {
        /// <summary>A list and when it was read; a class, so TryUpdate compares by reference.</summary>
        internal sealed class Entry(IReadOnlyList<string>? books)
        {
            public IReadOnlyList<string>? Books { get; } = books;
            public long At { get; } = Environment.TickCount64;
        }

        internal static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Entry> Entries = new();
    }

    /// <summary>Games to log a bet against, found by team across the season (see <see cref="SearchService.GamesAsync"/>).</summary>
    public Task<IReadOnlyList<Game>> SearchGamesAsync(string text, int take = 20, bool fromToday = false, CancellationToken ct = default)
        => new SearchService(db, clock: clock).GamesAsync(text, take, fromToday, ct);

    /// <summary>
    /// Writes the draft onto the entry. Returns true when a field the grade depends on changed on
    /// an entry settlement can grade — which sends it back to pending to be graded again.
    /// </summary>
    private static bool Apply(JournalEntry entry, EntryDraft draft)
    {
        var free = !string.IsNullOrWhiteSpace(draft.FreeTextMarket);
        var market = free ? "other" : draft.Market;
        var outcome = string.IsNullOrWhiteSpace(draft.Outcome) ? "—" : draft.Outcome.Trim();

        var gradeChanged = entry.GameId != draft.GameId
                           || entry.Market != market
                           || entry.Outcome != outcome
                           || entry.LineTaken != draft.LineTaken
                           || entry.PriceTaken != draft.PriceTaken
                           || entry.Stake != draft.Stake;

        // A kept play is a play of the game the bet was on: moved to another, the bet holds none. One
        // imported before its game was here keeps them as it is given that game.
        if (entry.GameId is not null && entry.GameId != draft.GameId)
            entry.KeptMoments = [];

        entry.GameId = draft.GameId;
        entry.Market = market;
        entry.FreeTextMarket = free ? draft.FreeTextMarket!.Trim() : null;
        entry.Outcome = outcome;
        entry.LineTaken = draft.LineTaken;
        entry.PriceTaken = draft.PriceTaken;
        entry.ManualPrice = draft.ManualPrice;
        entry.Stake = draft.Stake;
        entry.Note = Blank(draft.Note);

        var book = Normalise(draft.Book);
        var bookChanged = entry.Book != book;
        entry.Book = book;

        var gradable = !free && entry.GameId is not null;

        if (entry.Result == EntryResult.Pending || !gradable || !(gradeChanged || bookChanged))
            return false;

        // Back to pending, close and all: the close was matched on the old book, market and
        // outcome, so it may belong to a different bet now.
        PerformanceAnalytics.ApplyResult(entry, EntryResult.Pending, at: default); // pending stamps no moment
        entry.ClosingSnapshotId = null;
        entry.ClosingCapturedAt = null;
        entry.ClosingPrice = null;
        entry.ClosingPoints = null;
        entry.ClosingBook = null;
        return true;
    }

    /// <summary>Whether settlement can grade this entry from its game: a tracked game and a market it reads.</summary>
    private static bool Gradable(JournalEntry entry)
        => string.IsNullOrWhiteSpace(entry.FreeTextMarket) && entry.GameId is not null;

    /// <summary>
    /// A hand-set result carried to the parlay's new money, under the rule the Journal's Settle
    /// menu pays by: nothing on a loss, the stake back on a push or void, the book's price on a
    /// win — and pending again for a win with no book's price to pay it at.
    /// </summary>
    private static ParlayOutcome CarriedByHand(Parlay parlay) => parlay.Result switch
    {
        EntryResult.Loss => new(EntryResult.Loss, 0m),
        EntryResult.Push or EntryResult.Void => new(parlay.Result, parlay.Stake),
        EntryResult.Win when parlay.PriceQuoted is { } quoted => new(EntryResult.Win, Math.Round(OddsMath.PayoutOnWin(quoted, parlay.Stake), 2, MidpointRounding.AwayFromZero)),
        _ => new(EntryResult.Pending, null)
    };

    private static string Normalise(string book) => book.Trim().ToLowerInvariant();

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
