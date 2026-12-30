using XLines.Core.Entities;
using XLines.Ingestion.Services;
using XLines.Web.Services;

namespace XLines.Web.Tests.Support;

/// <summary>A journal in memory for the windows that keep a play against a bet: the entries, and what was written.</summary>
public sealed class FakeJournalData : IJournalData
{
    /// <summary>A play no game here holds.</summary>
    public const long NoSuchPlay = 999;

    public List<JournalEntry> Entries { get; } = [];
    public List<string> Writes { get; } = [];

    /// <summary>Thrown by the next write, as the service would.</summary>
    public Exception? Throws { get; set; }

    private void Write(string what)
    {
        if (Throws is { } failure)
        {
            Throws = null;
            throw failure;
        }

        Writes.Add(what);
    }

    public Task<JournalRead> ReadAsync(JournalFilter filter, CancellationToken ct = default)
        => Task.FromResult(new JournalRead([.. Entries], [], [], [], 0));

    public async Task<MomentKeeping> KeepMomentAsync(int id, long sequence, CancellationToken ct = default)
    {
        await Task.Yield();

        if (Entries.Find(e => e.Id == id) is not { } entry)
            return MomentKeeping.Refused(MomentKept.NoEntry);
        if (entry.KeptMoments.Any(m => m.Sequence == sequence))
            return MomentKeeping.Refused(MomentKept.Already);
        if (entry.GameId is null)
            return MomentKeeping.Refused(MomentKept.NoGame);
        if (sequence == NoSuchPlay)
            return MomentKeeping.Refused(MomentKept.NoPlay);

        Write($"keep {id} {sequence}");
        entry.KeptMoments = [.. entry.KeptMoments, new KeptMoment
        {
            Sequence = sequence, Period = 2, Clock = "4:12", Words = $"Play {sequence}", AwayScore = 7, HomeScore = 3
        }];
        return new MomentKeeping(MomentKept.Kept, entry.KeptMoments);
    }

    public async Task<bool> DropMomentAsync(int id, long sequence, CancellationToken ct = default)
    {
        await Task.Yield();

        if (Entries.Find(e => e.Id == id) is not { } entry || entry.KeptMoments.All(m => m.Sequence != sequence))
            return false;

        Write($"drop {id} {sequence}");
        entry.KeptMoments = [.. entry.KeptMoments.Where(m => m.Sequence != sequence)];
        return true;
    }

    public Task UpdateParlayAsync(Guid id, ParlayEdit edit) => throw new NotSupportedException();
    public Task DeleteEntryAsync(int id) => throw new NotSupportedException();
    public Task DeleteParlayAsync(Guid id) => throw new NotSupportedException();
    public Task SetResultAsync(int entryId, EntryResult result) => throw new NotSupportedException();
    public Task SetParlayResultAsync(Guid id, EntryResult result, decimal? payout) => throw new NotSupportedException();
    public Task<SettlementSummary> SettleAsync() => throw new NotSupportedException();
    public Task<Game?> GameAsync(int gameId) => Task.FromResult<Game?>(null);
}
