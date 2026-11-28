namespace XLines.Web.Tests.Support;

/// <summary>
/// A clock that stands still at one instant, registered as the container's
/// <see cref="TimeProvider"/> so a window that asks the injected clock for "now" reads the same
/// instant the test built its prices against. A text measured from now — "Price captured 40 min
/// ago" — then reads the same however long a loaded run takes to reach the assertion.
/// </summary>
public sealed class PinnedClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}
