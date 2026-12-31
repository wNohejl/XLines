using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using XLines.Core.Entities;
using XLines.Data;

namespace XLines.Tests.Support;

/// <summary>
/// The test's Postgres is the test's own, wherever Docker publishes it.
///
/// <para>
/// <see cref="DatabaseInitializer"/> migrates, seeds and cleans only a database on this machine
/// (ADR 0023); anywhere else it asks the database for its history first and leaves it as it is.
/// On a runner Testcontainers publishes on localhost and that rule never comes up. In the SDK
/// container CLAUDE.md gives for a machine with Smart App Control on, it publishes on
/// <c>host.docker.internal</c>, which the rule rightly reads as another machine: a fresh database
/// then failed with "does not exist" before EF could create it, and the cleanup tests passed over
/// the very steps they test. Initialising through here says, as an operator would with
/// <see cref="Placement.MigrationPlacement.AllowRemoteMigrationKey"/>, that this database is ours.
/// </para>
/// </summary>
public static class TestDatabases
{
    /// <summary>The placement every test database is initialised with.</summary>
    public static readonly MigrationPlacementOptions Owned = new(AllowRemoteMigration: true);

    /// <summary>The initializer as a host would build it, for a database the test owns.</summary>
    public static DatabaseInitializer Initializer(XLinesDbContext db)
        => new(db, NullLogger<DatabaseInitializer>.Instance, Owned);

    /// <summary>
    /// A database of the test's own beside the fixture's, created, migrated and seeded, and its
    /// connection string. Created here rather than by EF, which only creates a database it
    /// already counts as this machine's.
    /// </summary>
    public static async Task<string> FreshAsync(string fixtureConnection, string prefix)
    {
        var name = prefix + "_" + Guid.NewGuid().ToString("N")[..12];

        await using (var admin = new NpgsqlConnection(fixtureConnection))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", admin);
            await create.ExecuteNonQueryAsync();
        }

        var connection = new NpgsqlConnectionStringBuilder(fixtureConnection) { Database = name }.ConnectionString;

        await using var db = Context(connection);
        await Initializer(db).InitialiseAsync();

        return connection;
    }

    /// <summary>A context on a database by its connection string, with nothing added to it.</summary>
    public static XLinesDbContext Context(string connection)
        => new(new DbContextOptionsBuilder<XLinesDbContext>().UseNpgsql(connection).Options);

    /// <summary>A month's spend recorded against The Odds API's prices row, as a run of this month would.</summary>
    public static async Task SpendAsync(string connection, int credits)
    {
        await using var db = Context(connection);
        db.IngestionRuns.Add(new IngestionRun
        {
            SourceId = await db.Sources.Where(s => s.Key == SourceAccounts.TheOddsApi).Select(s => s.Id).SingleAsync(),
            JobKey = "odds:lines:mlb",
            StartedAt = EarlierThisMonth(TimeSpan.FromMinutes(30)),
            FinishedAt = EarlierThisMonth(TimeSpan.FromMinutes(30)),
            Status = RunStatus.Success,
            RequestsMade = 1,
            CreditsSpent = credits
        });
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// A moment roughly <paramref name="ago"/> in the past, but never earlier than the first of
    /// the month: credit budgets reset monthly, so spend seeded at "now minus a while" lands in
    /// last month when the suite runs just after a reset, reads as zero, and the test fails on a
    /// date rather than on a behaviour.
    /// </summary>
    public static DateTimeOffset EarlierThisMonth(TimeSpan ago)
    {
        var now = DateTimeOffset.UtcNow;
        var monthStart = XLines.Data.MonthlyCredits.MonthStart(now);

        return now - ago < monthStart ? monthStart : now - ago;
    }
}
