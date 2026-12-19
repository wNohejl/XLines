using Microsoft.AspNetCore.Components.Server.Circuits;

namespace XLines.Web.Services;

/// <summary>
/// Gives a circuit's Gamecast interest back while its connection is down, and takes it again when
/// the connection returns (review 2026-12-09 §4.6). A window renews its lease on a timer and on every
/// notice; a tab that dropped off the network kept doing both until the server evicted its circuit,
/// minutes later, holding a watched fast-lane seat — read every five seconds — for nobody. The
/// connection's own events say when nobody can be watching, so the lease follows them rather than the
/// circuit's lifetime.
///
/// <para>
/// Scoped, so it shares the circuit's <see cref="IGamecastData"/>; a reader that holds no leases of
/// its own (a test's fake) is left alone. Nothing here throws: a handler that throws ends the circuit.
/// </para>
/// </summary>
public sealed class GamecastCircuitHandler(IGamecastData data) : CircuitHandler
{
    public override Task OnConnectionDownAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        (data as IGamecastConnection)?.Suspend();
        return Task.CompletedTask;
    }

    public override Task OnConnectionUpAsync(Circuit circuit, CancellationToken cancellationToken)
    {
        (data as IGamecastConnection)?.Resume();
        return Task.CompletedTask;
    }
}
