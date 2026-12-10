using Microsoft.Extensions.Options;
using XLines.Ingestion.Configuration;
using XLines.Ingestion.Services;
using XLines.Web.Services;

namespace XLines.Web.Tests;

/// <summary>
/// A tab whose connection drops stops holding the feed's interest in its games, and takes it again
/// when it reconnects (review 2026-12-09 §4.6): the circuit handler suspends and resumes the
/// circuit's one <see cref="GamecastData"/>, which gives its leases back to the lanes and takes
/// exactly as many again, so a window open across a dropped connection neither keeps a watched slot
/// it cannot use nor loses the one it had.
/// </summary>
public sealed class GamecastCircuitHandlerTests
{
    private static (GamecastData Data, GamecastLanes Lanes) Reader()
    {
        var lanes = new GamecastLanes();

        // Only the interest is exercised: the readers behind the seam are never reached.
        var data = new GamecastData(null!, null!, null!, lanes, Options.Create(new IngestionOptions()), TimeProvider.System);
        return (data, lanes);
    }

    [Fact]
    public async Task A_dropped_connection_lets_the_games_go_and_a_reconnect_takes_them_again()
    {
        var (data, lanes) = Reader();
        var handler = new GamecastCircuitHandler(data);

        data.Watch(7);
        data.Watch(7);
        data.Watch(9);
        Assert.Equal(new[] { 7, 9 }, lanes.Watched(DateTimeOffset.UtcNow).Order());

        await handler.OnConnectionDownAsync(null!, CancellationToken.None);
        Assert.Empty(lanes.Watched(DateTimeOffset.UtcNow));

        // Renewed while down: nothing is taken.
        data.Renew(7);
        Assert.Empty(lanes.Watched(DateTimeOffset.UtcNow));

        await handler.OnConnectionUpAsync(null!, CancellationToken.None);
        Assert.Equal(new[] { 7, 9 }, lanes.Watched(DateTimeOffset.UtcNow).Order());

        // The counts came back whole: game 7 was watched twice, so one let-go leaves it held.
        data.Unwatch(7);
        Assert.Contains(7, lanes.Watched(DateTimeOffset.UtcNow));
        data.Unwatch(7);
        data.Unwatch(9);
        Assert.Empty(lanes.Watched(DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task A_window_closed_while_the_connection_is_down_is_not_taken_again()
    {
        var (data, lanes) = Reader();
        var handler = new GamecastCircuitHandler(data);

        data.Watch(7);
        await handler.OnConnectionDownAsync(null!, CancellationToken.None);
        data.Unwatch(7);
        await handler.OnConnectionUpAsync(null!, CancellationToken.None);

        Assert.Empty(lanes.Watched(DateTimeOffset.UtcNow));
    }

    [Fact]
    public void The_handler_is_registered_for_every_circuit()
    {
        var program = File.ReadAllText(Path.Combine(Support.Repo.Root(), "src", "XLines.Web", "Program.cs"));
        Assert.Contains("AddScoped<Microsoft.AspNetCore.Components.Server.Circuits.CircuitHandler, XLines.Web.Services.GamecastCircuitHandler>", program);
    }
}
