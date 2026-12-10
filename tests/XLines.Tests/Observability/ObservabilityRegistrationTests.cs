using XLines.Observability;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace XLines.Tests.Observability;

/// <summary>
/// The KPI publisher samples the reliability layer every thirty seconds — about nine queries a
/// source — for the gauges an exporter reads. With Observability off nothing exports them, so the
/// publisher is not registered at all, and the cache it would fill still is.
/// </summary>
public class ObservabilityRegistrationTests
{
    private static IServiceCollection Register(bool enabled)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{ObservabilityOptions.SectionName}:Enabled"] = enabled ? "true" : "false"
            })
            .Build();

        return new ServiceCollection().AddXLinesObservability(configuration);
    }

    private static bool HasPublisher(IServiceCollection services)
        => services.Any(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(KpiMetricsPublisher));

    [Fact]
    public void With_observability_off_the_publisher_is_not_registered()
    {
        var services = Register(enabled: false);

        Assert.False(HasPublisher(services));
        Assert.Contains(services, d => d.ServiceType == typeof(KpiSnapshotCache));
    }

    [Fact]
    public void With_observability_on_the_publisher_is_registered_once()
        => Assert.Single(Register(enabled: true), d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(KpiMetricsPublisher));

    [Fact]
    public void With_no_section_at_all_the_publisher_is_not_registered()
        => Assert.False(HasPublisher(new ServiceCollection().AddXLinesObservability(new ConfigurationBuilder().Build())));
}
