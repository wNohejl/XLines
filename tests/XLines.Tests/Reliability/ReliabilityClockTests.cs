using XLines.Core.Entities;
using XLines.Reliability;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace XLines.Tests.Reliability;

/// <summary>
/// The reliability layer on a pinned clock. Before it took a <see cref="TimeProvider"/> its
/// windows were measured from the wall clock, so a test could only seed runs relative to "now"
/// and assert a range; on a fixed instant the freshness, the success-rate window and the alert's
/// own timestamp are exact.
/// </summary>
[Trait("Category", "Integration")]
[Collection(PostgresCollection.Name)]
public class ReliabilityClockTests(PostgresFixture fixture)
{
    private sealed class PinnedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public async Task A_stale_source_is_measured_and_alerted_at_the_pinned_instant()
    {
        // Months behind the wall clock, so every other test's runs are in this clock's future and
        // none of their sources reads as stale here.
        var now = new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);
        var clock = new PinnedClock(now);

        await using var db = fixture.CreateContext();

        var source = new Source
        {
            Key = $"clock-{Guid.NewGuid():N}",
            Name = "Pinned source",
            Kind = SourceKind.Stats,
            BaseUrl = "local://clock",
            Enabled = true
        };
        db.Sources.Add(source);
        await db.SaveChangesAsync();

        IngestionRun Run(RunStatus status, DateTimeOffset at) => new()
        {
            SourceId = source.Id,
            JobKey = "test",
            StartedAt = at,
            FinishedAt = at.AddSeconds(1),
            Status = status,
            RowsIngested = 10
        };

        // Thirty hours since the last success, past the 26-hour SLO; and a failure eight days back,
        // a day outside the seven-day success window, which must not count against the rate.
        db.IngestionRuns.Add(Run(RunStatus.Success, now.AddHours(-30)));
        db.IngestionRuns.Add(Run(RunStatus.Failed, now.AddDays(-8)));
        await db.SaveChangesAsync();

        var options = new ReliabilityOptions
        {
            FreshnessSlo = TimeSpan.FromHours(26),
            SuccessRateWindow = TimeSpan.FromDays(7)
        };

        var kpi = new KpiCalculator(db, clock);

        Assert.Equal(30 * 60, await kpi.GetFreshnessMinutesAsync(source.Id));
        Assert.Equal((1.0, 1), await kpi.GetSuccessRateAsync(source.Id, options.SuccessRateWindow));

        var engine = new AlertEngine(db, kpi, new BudgetCalculator(db, clock),
            new OptionsWrapper<ReliabilityOptions>(options), NullLogger<AlertEngine>.Instance, clock);

        var candidates = await engine.EvaluateAsync();

        var candidate = Assert.Single(candidates, c => c.RuleKey == AlertRules.Freshness && c.SourceId == source.Id);
        Assert.Contains("30.0h", candidate.Message);

        var alert = await db.Alerts.SingleAsync(a => a.RuleKey == AlertRules.Freshness && a.SourceId == source.Id);
        Assert.Equal(now, alert.TriggeredAt);
        Assert.Null(alert.ResolvedAt);
    }
}
