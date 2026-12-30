using XLines.Data.Gamecast;

namespace XLines.Web.Tests.Support;

/// <summary>
/// Whether a game is saved, in memory, for the Gamecast's own key (SaveGameKey). With no
/// <see cref="Game"/> set it knows of none, and the key draws nothing.
/// </summary>
public sealed class FakeReplays : IReplays
{
    public ReplayGame? Game { get; set; }

    /// <summary>Until when a wager holds the game once it is let go; null with no wager on it.</summary>
    public DateTimeOffset? WagerUntil { get; set; }

    public Exception? WriteFails { get; set; }

    public List<string> Writes { get; } = [];

    public Task<IReadOnlyList<ReplayGame>> ListAsync(bool withWagers, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<ReplayGame>>(Game is { Held: true } game ? [game] : []);

    public Task<ReplayGame?> GameAsync(int gameId, bool withWagers, CancellationToken ct = default) => Task.FromResult(Game);

    public Task<bool> SaveAsync(int gameId, CancellationToken ct = default)
    {
        Writes.Add($"save {gameId}");
        if (WriteFails is { } error)
            throw error;

        Game = Game is null ? null : Game with { SavedAt = FakeGamecastData.Epoch, HeldUntil = null };
        return Task.FromResult(Game is not null);
    }

    public Task UnsaveAsync(int gameId, CancellationToken ct = default)
    {
        Writes.Add($"let go {gameId}");
        if (WriteFails is { } error)
            throw error;

        Game = Game is null ? null : Game with { SavedAt = null, HeldUntil = WagerUntil };
        return Task.CompletedTask;
    }
}
