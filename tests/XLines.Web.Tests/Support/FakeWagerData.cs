using XLines.Core.Entities;
using XLines.Data.CrossReference;
using XLines.Ingestion.Services;
using XLines.Web.Services;

namespace XLines.Web.Tests.Support;

/// <summary>The data seam, in memory: a row to price, a journal reading, and a record of what was written.</summary>
public sealed class FakeWagerData : IWagerData
{
    public BoardRow? Row { get; set; } = BoardRows.Row();

    /// <summary>Set to hold <see cref="RowAsync"/> open, so a test can see the loading state.</summary>
    public TaskCompletionSource? RowGate { get; set; }

    public int RowReads { get; private set; }
    public JournalEntry? Latest { get; set; }

    /// <summary>Set to make the duplicate check's journal read fail with this.</summary>
    public Exception? LatestFailWith { get; set; }
    public IngestionJob? LinesJob { get; set; }
    public List<string> JobsRun { get; } = [];
    public List<EntryDraft> Straights { get; } = [];
    public List<ParlayDraft> Parlays { get; } = [];

    /// <summary>Set to make the next writes fail with this.</summary>
    public Exception? FailWith { get; set; }

    public async Task<BoardRow?> RowAsync(int gameId, CancellationToken ct = default)
    {
        RowReads++;

        if (RowGate is { } gate)
            await gate.Task;

        if (RowFailWith is { } ex)
            throw ex;

        return Row;
    }

    public Task<JournalEntry?> LatestOnSideAsync(int gameId, string market, string outcome, DateTimeOffset since, CancellationToken ct = default)
        => LatestFailWith is { } ex ? Task.FromException<JournalEntry?>(ex) : Task.FromResult(Latest);

    public Task LogStraightsAsync(IReadOnlyList<EntryDraft> bets, CancellationToken ct = default)
    {
        if (FailWith is { } ex)
            return Task.FromException(ex);

        Straights.AddRange(bets);
        return Task.CompletedTask;
    }

    public Task LogParlayAsync(ParlayDraft parlay, CancellationToken ct = default)
    {
        if (FailWith is { } ex)
            return Task.FromException(ex);

        Parlays.Add(parlay);
        return Task.CompletedTask;
    }

    /// <summary>The logged entries the edit door reads, by id.</summary>
    public Dictionary<int, JournalEntry> Entries { get; } = [];

    /// <summary>What the edit door saved, and over which entry.</summary>
    public List<(int Id, EntryDraft Draft)> Saved { get; } = [];

    public Task<JournalEntry?> EntryAsync(int id, CancellationToken ct = default)
        => Task.FromResult(Entries.GetValueOrDefault(id));

    public Task SaveEntryAsync(int id, EntryDraft draft, CancellationToken ct = default)
    {
        if (FailWith is { } ex)
            return Task.FromException(ex);

        Saved.Add((id, draft));
        return Task.CompletedTask;
    }

    public Task<IngestionJob?> LinesJobAsync(string sportKey, CancellationToken ct = default)
        => Task.FromResult(LinesJob);

    /// <summary>What the game search returns, whatever is typed.</summary>
    public List<Game> Games { get; set; } = [];
    public List<string> Searches { get; } = [];

    /// <summary>Set to make the next searches fail with this.</summary>
    public Exception? SearchFailWith { get; set; }

    /// <summary>Set to hold the next searches open.</summary>
    public TaskCompletionSource? SearchGate { get; set; }

    private async Task<IReadOnlyList<Game>> GatedAsync(TaskCompletionSource gate)
    {
        await gate.Task;
        return Games;
    }

    /// <summary>Set to make the next row reads fail with this.</summary>
    public Exception? RowFailWith { get; set; }

    public List<string> Books { get; set; } = ["betmgm", "draftkings", "fanduel", "pinnacle"];
    public Task<IReadOnlyList<Game>> SearchGamesAsync(string text, CancellationToken ct = default)
    {
        Searches.Add(text);

        if (SearchFailWith is { } ex)
            return Task.FromException<IReadOnlyList<Game>>(ex);

        return SearchGate is { } gate ? GatedAsync(gate) : Task.FromResult<IReadOnlyList<Game>>(Games);
    }

    public Task<IReadOnlyList<string>> KnownBooksAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<string>>(Books);

    public Task<JobOutcome> RunJobAsync(string key, CancellationToken ct = default)
    {
        JobsRun.Add(key);
        return Task.FromResult(new JobOutcome(key, true, 12, 0, null));
    }
}
