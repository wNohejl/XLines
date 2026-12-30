using XLines.Core.Entities;
using XLines.Data.Gamecast;

namespace XLines.Web.Tests.Support;

/// <summary>The held games, in memory: the list a test sets, and every save and removal asked for.</summary>
public sealed class FakeReplays : IReplays
{
    public List<ReplayGame> Games { get; } = [];

    public List<int> Saves { get; } = [];

    public List<int> Removals { get; } = [];

    /// <summary>Whether the last list was asked for with the journal's wagers.</summary>
    public bool? WithWagers { get; private set; }

    /// <summary>When set, every read and write throws it.</summary>
    public Exception? Error { get; set; }

    public Task<IReadOnlyList<ReplayGame>> ListAsync(bool withWagers, CancellationToken ct = default)
    {
        WithWagers = withWagers;
        return Error is null
            ? Task.FromResult<IReadOnlyList<ReplayGame>>([.. Games.Where(g => g.Held)])
            : Task.FromException<IReadOnlyList<ReplayGame>>(Error);
    }

    /// <summary>A game the list does not hold is one that is not saved.</summary>
    public Task<ReplayGame?> GameAsync(int gameId, bool withWagers, CancellationToken ct = default)
        => Task.FromResult<ReplayGame?>(Games.FirstOrDefault(g => g.Game.Id == gameId)
                                        ?? new ReplayGame(new Game { Id = gameId }, 0, Saves.LastIndexOf(gameId) > -1 && !Removals.Contains(gameId) ? DateTimeOffset.UnixEpoch : null, 0, null));

    public Task<bool> SaveAsync(int gameId, CancellationToken ct = default)
    {
        if (Error is not null)
            return Task.FromException<bool>(Error);

        Saves.Add(gameId);
        Set(gameId, g => g with { SavedAt = DateTimeOffset.UnixEpoch, HeldUntil = null });
        return Task.FromResult(true);
    }

    public Task UnsaveAsync(int gameId, CancellationToken ct = default)
    {
        if (Error is not null)
            return Task.FromException(Error);

        Removals.Add(gameId);
        Set(gameId, g => g with { SavedAt = null });
        return Task.CompletedTask;
    }

    private void Set(int gameId, Func<ReplayGame, ReplayGame> change)
    {
        var at = Games.FindIndex(g => g.Game.Id == gameId);
        if (at >= 0)
            Games[at] = change(Games[at]);
    }
}
