using XLines.Data.Gamecast;

namespace XLines.Web.Components.Snippets;

/// <summary>
/// The words a play is read in, worked out once per play and shared by every window and every
/// circuit: the headline (<see cref="PlayHeadline.For"/>) and the line under the field
/// (<see cref="GamecastTelemetry.PlayWords(GamecastPlay)"/>) run a dozen expressions over ESPN's
/// sentence, and the ticker, the log, the field, its scrubber and its wheel each ask for the same
/// play on every render, in as many windows as watch the game.
///
/// <para>
/// Keyed by the play itself, by value: a play ESPN corrects arrives as a record that differs, so
/// it is read afresh and never served stale words. Both functions read nothing but the play, so a
/// value-equal play always has the same words. Concurrent, because circuits render on their own
/// threads, and bounded, because a long-running desk sees many games (<see cref="BoundedCache{TKey,TValue}"/>).
/// </para>
/// </summary>
public static class PlayCallCache
{
    /// <summary>How many plays each cache holds before it starts again: a few weeks of full slates.</summary>
    private const int Capacity = 20_000;

    private static readonly BoundedCache<GamecastPlay, string?> Headlines = new(Capacity);
    private static readonly BoundedCache<GamecastPlay, string?> Lines = new(Capacity);

    /// <summary>The play's headline, read once (<see cref="PlayHeadline.For"/>).</summary>
    public static string? Headline(GamecastPlay play, Func<GamecastPlay, string?> read)
    {
        ArgumentNullException.ThrowIfNull(play);
        return Headlines.Get(play, read);
    }

    /// <summary>The play's line in words, read once (<see cref="GamecastTelemetry.PlayWords(GamecastPlay)"/>).</summary>
    public static string? Line(GamecastPlay play, Func<GamecastPlay, string?> read)
    {
        ArgumentNullException.ThrowIfNull(play);
        return Lines.Get(play, read);
    }
}
