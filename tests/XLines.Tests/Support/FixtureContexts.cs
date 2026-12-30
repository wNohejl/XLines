using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using XLines.Data;

namespace XLines.Tests.Support;

/// <summary>A context per operation on the fixture's database, the way the web host's factory hands them out, with any interceptors given.</summary>
public sealed class FixtureContexts(PostgresFixture fixture, params IInterceptor[] interceptors) : IDbContextFactory<XLinesDbContext>
{
    public XLinesDbContext CreateDbContext()
        => new(new DbContextOptionsBuilder<XLinesDbContext>()
            .UseNpgsql(fixture.ConnectionString)
            .AddInterceptors(interceptors)
            .Options);
}
