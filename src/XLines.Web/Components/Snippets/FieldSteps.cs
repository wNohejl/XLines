namespace XLines.Web.Components.Snippets;

/// <summary>
/// Which of the field's transport keys have somewhere to go (GamecastDeck): the play before and the
/// play after the cursor, and the drive before and the drive after the one on the field. Worked out
/// by the window, which holds the whole game; the field only knows the drive it draws.
/// <c>NextIsLive</c>: the cursor is on the game's newest play, so Next leaves reviewing for live.
/// <c>DriveNextIsLive</c>: the drive after the one on the field is the one in progress, so Next
/// drive does the same.
/// </summary>
public readonly record struct FieldSteps(bool Back, bool Next, bool DriveBack, bool DriveNext, bool NextIsLive = false, bool DriveNextIsLive = false);

/// <summary>
/// One play of the drive under the field, for the scrubber and the play-call wheel: its sequence,
/// its kind (the segment's ink), its line in words, and its call — the headline alone, "8-yard run",
/// short enough for the wheel.
/// </summary>
public sealed record FieldSegment(long Sequence, string Kind, string Words, string Call);
