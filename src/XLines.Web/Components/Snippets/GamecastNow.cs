using XLines.Data.Gamecast;

namespace XLines.Web.Components.Snippets;

/// <summary>
/// The one play state the window's card and its field or court both read, so they never name two
/// different plays as the last: the newest play held (<see cref="Newest"/>, what the card says), the
/// newest the graphic can draw (<see cref="NewestDrawn"/>), and whether that one is still owed its
/// animation (<see cref="Owed"/>).
///
/// <para>
/// When the newest play is not one the graphic draws — a timeout, the end of a quarter, the
/// two-minute warning, a substitution, a review — the graphic keeps the play it drew, and its caption
/// names the newest (<see cref="Undrawn"/>: "Timeout · MIN"), with the drawn play under it as what
/// came before. Behind by more than one play — a window that was asleep, a read that brought three —
/// it jumps to the newest drawable play and plays that one alone, so the card is never more than one
/// animation ahead of the field. A play corrected in place (the core API's copy, written over by the
/// summary's) keeps its sequence, so it is not owed again and nothing replays.
/// </para>
/// </summary>
public sealed record GamecastNow(GamecastPlay? Newest, GamecastPlay? NewestDrawn)
{
    public static readonly GamecastNow None = new(null, null);

    /// <summary>The newest play when the graphic does not draw it; null when it does, or there is none.</summary>
    public GamecastPlay? Undrawn
        => Newest is { } newest && (NewestDrawn is null || newest.Sequence > NewestDrawn.Sequence) ? newest : null;

    /// <summary>
    /// Whether the newest drawn play is owed its animation by a graphic that last played
    /// <paramref name="played"/> (a sequence): only a later one is, and a first sight (null) is not —
    /// the graphic opens on the game as it stands.
    /// </summary>
    public bool Owed(long? played) => NewestDrawn is { } drawn && played is { } seen && drawn.Sequence > seen;

    /// <summary>The state over a game's plays, in any order, with what the graphic draws.</summary>
    public static GamecastNow Of(IReadOnlyList<GamecastPlay> plays, Func<GamecastPlay, bool> draws)
    {
        ArgumentNullException.ThrowIfNull(plays);
        ArgumentNullException.ThrowIfNull(draws);

        GamecastPlay? newest = null;
        GamecastPlay? drawn = null;

        foreach (var play in plays)
        {
            if (newest is null || play.Sequence > newest.Sequence)
                newest = play;

            if (draws(play) && (drawn is null || play.Sequence > drawn.Sequence))
                drawn = play;
        }

        return new GamecastNow(newest, drawn);
    }

    /// <summary>
    /// The line under a graphic and the one under it, worked out the same way for the field and the
    /// court: with an <paramref name="undrawn"/> newest play (the graphic's own rule says when), its
    /// words, and the play the graphic drew last (<paramref name="drawn"/>) said as the one before;
    /// otherwise the play <paramref name="told"/> (pointed at, stepped to, else the latest) and no
    /// line before. Either is null where there is nothing to say.
    /// </summary>
    public static (string? Words, string? Before) Told(
        GamecastPlay? undrawn, Func<GamecastPlay, string?> undrawnWords, long? told, long? drawn, Func<long, string?> words)
    {
        ArgumentNullException.ThrowIfNull(undrawnWords);
        ArgumentNullException.ThrowIfNull(words);

        if (undrawn is not null)
            return (undrawnWords(undrawn), drawn is { } last ? words(last) : null);

        return (told is { } at ? words(at) : null, null);
    }

    /// <summary>
    /// A play the graphic does not draw, in a few words: its type and the side it was the side's
    /// ("Timeout · MIN", "Substitution · BOS"); the type alone for one of nobody's ("End of 1st
    /// Quarter", "Two-minute warning"); its sentence where ESPN typed it not at all.
    /// </summary>
    public static string? EventWords(GamecastPlay play, string? abbrev)
    {
        ArgumentNullException.ThrowIfNull(play);

        var type = string.IsNullOrWhiteSpace(play.Type) ? null : play.Type.Trim();
        var what = type ?? (string.IsNullOrWhiteSpace(play.Text) ? null : play.Text.Trim());

        if (what is null)
            return null;

        var nobodys = type is not null
                      && (type.StartsWith("End ", StringComparison.OrdinalIgnoreCase)
                          || type.Contains("warning", StringComparison.OrdinalIgnoreCase));

        return string.IsNullOrWhiteSpace(abbrev) || nobodys ? what : $"{what} · {abbrev}";
    }
}
