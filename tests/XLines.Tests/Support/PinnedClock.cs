namespace XLines.Tests.Support;

/// <summary>A clock that stands still at one instant until told to move, so a test states the time and no slow query adds to it.</summary>
public sealed class PinnedClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}
