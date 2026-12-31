using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Testcontainers.PostgreSql;
using XLines.Data;
using XLines.Tests.Support;

namespace XLines.Tests.Data;

/// <summary>
/// deploy/db-role.sh against a real server: the desk's own role can do all the desk does, migrations
/// included, on a new database and on one a superuser filled, and none of what a superuser can.
/// </summary>
[Trait("Category", "Integration")]
public class DbRoleTests : IAsyncLifetime
{
    private const string AppPassword = "app_test";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("lineops")
        .WithUsername("lineops")
        .WithPassword("super_test")
        .Build();

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    private string AppConnection => new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
    {
        Username = "xlines_app",
        Password = AppPassword
    }.ConnectionString;

    [Fact]
    public async Task On_a_new_database_the_role_migrates_and_seeds_it()
    {
        await RunScriptAsync();

        await using var db = TestDatabases.Context(AppConnection);
        await Initialise(db);

        Assert.NotEmpty(await db.Sources.ToListAsync());
    }

    [Fact]
    public async Task On_a_database_a_superuser_filled_the_role_takes_over_and_is_no_superuser()
    {
        await using (var super = TestDatabases.Context(_container.GetConnectionString()))
            await Initialise(super);

        await RunScriptAsync();
        await RunScriptAsync();

        await using var db = TestDatabases.Context(AppConnection);
        await Initialise(db);
        Assert.NotEmpty(await db.Sources.ToListAsync());

        await using var connection = new NpgsqlConnection(AppConnection);
        await connection.OpenAsync();

        Assert.Equal(0L, await Scalar(connection,
            """
            SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p', 'v', 'm', 'S', 'i', 'I')
              AND c.relowner <> 'xlines_app'::regrole
            """));
        Assert.Equal(false, await Scalar(connection, "SELECT rolsuper FROM pg_roles WHERE rolname = current_user"));

        // What a migration does, and what a superuser could.
        await Scalar(connection, """ALTER TABLE "OddsSnapshots" ADD COLUMN "Probe" int""");
        await Scalar(connection, """ALTER TABLE "OddsSnapshots" DROP COLUMN "Probe" """);
        var refused = await Assert.ThrowsAsync<PostgresException>(
            () => Scalar(connection, "CREATE TEMP TABLE t (l text); COPY t FROM PROGRAM 'id'"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    private async Task RunScriptAsync()
    {
        var script = await File.ReadAllBytesAsync(Path.Combine(Repo.Root(), "deploy", "db-role.sh"));
        await _container.CopyAsync(script, "/db-role.sh");

        var run = await _container.ExecAsync(["sh", "-c",
            $"PGUSER=lineops PGDATABASE=lineops PGPASSWORD=super_test APP_DB_PASSWORD={AppPassword} sh /db-role.sh"]);

        Assert.True(run.ExitCode == 0, run.Stderr);
    }

    // Owned, as every other suite's initializer is: run in the SDK container the database is at
    // host.docker.internal, which the placement guard would otherwise refuse as another machine's.
    private static Task Initialise(XLinesDbContext db)
        => new DatabaseInitializer(db, NullLogger<DatabaseInitializer>.Instance, TestDatabases.Owned).InitialiseAsync();

    private static async Task<object?> Scalar(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync();
    }
}
