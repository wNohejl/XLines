using Microsoft.EntityFrameworkCore;
using XLines.Core.Entities;
using XLines.Data;
using XLines.Desk.Windowing;
using XLines.Ingestion.Services;
using XLines.Web.Components;
using XLines.Web.Components.Desk;

namespace XLines.Web.Services;

/// <summary>
/// When the desk's data was last brought in. Polling is by hand by default, so a desk opened after
/// three weeks showed three-week-old games as though they were today's, and nothing on it said so.
/// </summary>
/// <param name="Any">The newest run that brought something in, from any source; null when none has.</param>
/// <param name="Prices">The newest lines pull that did.</param>
public sealed record LastPull(DateTimeOffset? Any, DateTimeOffset? Prices)
{
    /// <summary>How old the last pull may be before the desk draws the eye to it.</summary>
    public static readonly TimeSpan OldAfter = TimeSpan.FromDays(1);

    /// <summary>A run that finished, whole or in part. A failed one, or one still going, brought nothing.</summary>
    public static async Task<LastPull> ReadAsync(XLinesDbContext db, CancellationToken ct = default)
    {
        var runs = db.IngestionRuns.AsNoTracking()
            .Where(r => r.Status == RunStatus.Success || r.Status == RunStatus.Partial);

        var any = await runs.MaxAsync(r => (DateTimeOffset?)r.StartedAt, ct);
        var prices = any is null
            ? null
            : await runs.Where(r => r.JobKey.StartsWith(JobKeys.OddsLines)).MaxAsync(r => (DateTimeOffset?)r.StartedAt, ct);

        return new LastPull(any, prices);
    }

    /// <summary>"Last pull Dec 9, 19 days ago." for a place with room for a sentence.</summary>
    public static string Sentence(DateTimeOffset? at, DateTimeOffset now)
        => at is { } pulled ? $"Last pull {DisplayTime.Day(pulled)}, {Ago(now - pulled)}." : "Nothing has been pulled yet.";

    /// <summary>The footer's reading: the day once it is old, the age while it is not.</summary>
    public DeskStatusReading Reading(DateTimeOffset now)
    {
        if (Any is not { } at)
            return new DeskStatusReading("No data pulled yet", "Pull data on the Board fetches games and prices.", Attention: true);

        var age = now - at;
        var old = age >= OldAfter;
        var prices = Prices is { } priced ? $"Prices last pulled {DisplayTime.Stamp(priced)}." : "No prices have been pulled.";

        return new DeskStatusReading(
            old ? $"Last pull {DisplayTime.Day(at)}, {Ago(age)}" : $"Last pull {Ago(age)}",
            $"Data last pulled {DisplayTime.Stamp(at)}. {prices} Pull data on the Board fetches more.",
            old);
    }

    private static string Ago(TimeSpan age)
        => age < TimeSpan.FromMinutes(1) ? "just now" : $"{Checks.Span(age)} ago";
}

/// <summary>The age of the desk's data, on its footer.</summary>
public sealed class LastPullStatus(IDbContextFactory<XLinesDbContext> dbFactory, TimeProvider clock) : IDeskStatus
{
    public async Task<DeskStatusReading?> ReadAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return (await LastPull.ReadAsync(db, ct)).Reading(clock.GetUtcNow());
    }
}
