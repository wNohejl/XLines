using Microsoft.EntityFrameworkCore;
using Npgsql;
using XLines.Core.Contracts;
using XLines.Core.Entities;
using XLines.Data.CrossReference;

namespace XLines.Data.Gamecast;

/// <summary>
/// The games held for review in the Gamecast's replay, and the operator's saving and letting go of
/// one. An interface so the API's tests stand a list in memory behind the controller.
///
/// <para>
/// The operator's bets are the journal's, which is theirs alone (ADR 0018). A read for anyone else
/// passes <c>withWagers: false</c> and never asks the journal: no game is held by a bet, and none
/// says it has one.
/// </para>
/// </summary>
public interface IReplays
{
    /// <summary>Every game started and held (<see cref="ReplayGame.Held"/>), the latest start first.</summary>
    Task<IReadOnlyList<ReplayGame>> ListAsync(bool withWagers, CancellationToken ct = default);

    /// <summary>One game as it stands, held or not; null when there is no such game.</summary>
    Task<ReplayGame?> GameAsync(int gameId, bool withWagers, CancellationToken ct = default);

    /// <summary>Saves a game, or leaves it saved as it was; false when there is no such game.</summary>
    Task<bool> SaveAsync(int gameId, CancellationToken ct = default);

    /// <summary>Lets a saved game go; nothing to do when it was not saved.</summary>
    Task UnsaveAsync(int gameId, CancellationToken ct = default);
}

/// <summary>
/// A game and why it is held for review. Saved, it is kept until it is let go; with a bet on it, it
/// is held until <see cref="ReplayService.HeldForWager"/> after its start; otherwise it is not held,
/// which says only that the list leaves it out: its plays are where they were.
/// </summary>
/// <param name="Game">The game with its sport and both teams.</param>
/// <param name="Plays">The plays held that this reader may see. None means there is nothing to replay.</param>
/// <param name="SavedAt">When the operator saved it, or null.</param>
/// <param name="Wagers">The journal's entries on the game, straight bets and parlay legs alike.</param>
/// <param name="HeldUntil">When a bet's hold runs out; null for a saved game and for one not held.</param>
public sealed record ReplayGame(Game Game, int Plays, DateTimeOffset? SavedAt, int Wagers, DateTimeOffset? HeldUntil)
{
    public bool Saved => SavedAt is not null;

    public bool Held => Saved || HeldUntil is not null;
}

/// <summary>
/// Reads and writes over <see cref="SavedGame"/>. Which games are held is worked out on each read
/// from the saves, the journal and the clock: nothing is stamped on a game and nothing sweeps, so a
/// bet deleted or logged late changes the answer by itself.
///
/// <para>
/// A context per call, from the factory, as <see cref="GamecastService"/> takes its own.
/// </para>
/// </summary>
public sealed class ReplayService(IDbContextFactory<XLinesDbContext> contexts, TimeProvider clock, IDataTier? tier = null) : IReplays
{
    /// <summary>How long after its start a game with a bet on it is held without being saved.</summary>
    public static readonly TimeSpan HeldForWager = TimeSpan.FromDays(7);

    private IDataTier Tier { get; } = tier ?? FullDataTier.Instance;

    public async Task<IReadOnlyList<ReplayGame>> ListAsync(bool withWagers, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);

        var now = clock.GetUtcNow();
        var since = now - HeldForWager;

        // The few games held, by id, and then those rows: asked of every game in turn ("saved, or
        // recent with a bet on it"), the two halves of the or read the whole table. A visitor's
        // statement never names the journal.
        var held = db.SavedGames.Select(s => s.GameId);
        if (withWagers)
            held = held.Union(db.JournalEntries
                .Where(e => e.GameId != null && e.Game!.StartsAt > since)
                .Select(e => e.GameId!.Value));

        // Started by the clock, or by the provider's word where it began ahead of its listed time.
        var games = await WithSides(db)
            .Where(g => held.Contains(g.Id))
            .Where(g => g.StartsAt <= now || g.Status == GameStatus.Live || g.Status == GameStatus.Final)
            .OrderByDescending(g => g.StartsAt)
            .ThenByDescending(g => g.Id)
            .ToListAsync(ct);

        // Read after the games, on their own: one let go in between is dropped rather than listed as
        // held for no reason.
        return [.. (await DescribeAsync(db, games, now, withWagers, ct)).Where(g => g.Held)];
    }

    public async Task<ReplayGame?> GameAsync(int gameId, bool withWagers, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);

        var game = await WithSides(db).FirstOrDefaultAsync(g => g.Id == gameId, ct);
        return game is null ? null : (await DescribeAsync(db, [game], clock.GetUtcNow(), withWagers, ct))[0];
    }

    /// <summary>
    /// A tracked insert, not an upsert in SQL: only a tracked save is announced to the open pages
    /// (<see cref="Changes.ChangeNotifier"/>). The key decides between two desks saving at once, and
    /// the one it refuses has what it asked for.
    /// </summary>
    public async Task<bool> SaveAsync(int gameId, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);

        if (!await db.Games.AnyAsync(g => g.Id == gameId, ct))
            return false;

        if (await db.SavedGames.AnyAsync(s => s.GameId == gameId, ct))
            return true;

        db.SavedGames.Add(new SavedGame { GameId = gameId, SavedAt = clock.GetUtcNow() });

        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException refused) when (refused.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return true;
        }
        // The game went between the look and the insert.
        catch (DbUpdateException refused) when (refused.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            return false;
        }
    }

    public async Task UnsaveAsync(int gameId, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);

        if (await db.SavedGames.FirstOrDefaultAsync(s => s.GameId == gameId, ct) is not { } saved)
            return;

        db.SavedGames.Remove(saved);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // The other desk let it go first: it is as it was asked to be.
        }
    }

    private static IQueryable<Game> WithSides(XLinesDbContext db)
        => db.Games.AsNoTracking().Include(g => g.Sport).Include(g => g.HomeTeam).Include(g => g.AwayTeam);

    /// <summary>The games given, in their order, each with its save, its bets and its plays: one read of each for all of them.</summary>
    private async Task<IReadOnlyList<ReplayGame>> DescribeAsync(
        XLinesDbContext db, IReadOnlyList<Game> games, DateTimeOffset now, bool withWagers, CancellationToken ct)
    {
        if (games.Count == 0)
            return [];

        var ids = games.Select(g => g.Id).ToList();

        var saves = await db.SavedGames.AsNoTracking()
            .Where(s => ids.Contains(s.GameId))
            .ToDictionaryAsync(s => s.GameId, s => s.SavedAt, ct);

        var wagers = withWagers
            ? await db.JournalEntries
                .Where(e => e.GameId != null && ids.Contains(e.GameId.Value))
                .GroupBy(e => e.GameId!.Value)
                .Select(g => new { GameId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(g => g.GameId, g => g.Count, ct)
            : [];

        // Only the plays the Gamecast would serve this reader (ADR 0024): a count of plays withheld
        // would offer a replay of nothing.
        var visible = await db.VisibleSourceIdsAsync(Tier, ct);
        var plays = await db.GamePlays.FromVisible(visible)
            .Where(p => ids.Contains(p.GameId))
            .GroupBy(p => p.GameId)
            .Select(g => new { GameId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.GameId, g => g.Count, ct);

        return
        [
            .. games.Select(game =>
            {
                DateTimeOffset? savedAt = saves.TryGetValue(game.Id, out var at) ? at : null;
                var bets = wagers.GetValueOrDefault(game.Id);
                var until = game.StartsAt + HeldForWager;

                return new ReplayGame(
                    game.ForTier(Tier), plays.GetValueOrDefault(game.Id), savedAt, bets,
                    savedAt is null && bets > 0 && until > now ? until : null);
            })
        ];
    }
}
