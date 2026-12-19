using XLines.Data.Gamecast;

namespace XLines.Web.Components.Panels;

/// <summary>
/// One fold of the Gamecast's play log (<see cref="GamecastPlayGroups"/>): a drive, a quarter, or the
/// plays filed under neither.
/// </summary>
/// <param name="Key">What the window toggles it by: the drive's sequence, the period, or a key of its own.</param>
/// <param name="Attribute">The attribute it is found by, <c>data-drive</c> or <c>data-period</c>.</param>
/// <param name="Value">That attribute's value.</param>
/// <param name="Heading">A period's heading drawn before it (the drives of a quarter sit under one), or null.</param>
/// <param name="Side">The side with the ball, by its short name, for a drive; null otherwise.</param>
/// <param name="Name">A quarter's name, where a drive's side sits; null otherwise.</param>
/// <param name="Line">Its line: the drive's figures and result, the quarter's count of plays.</param>
/// <param name="Span">Where on the field a drive ran (GamecastPanel.DriveSpan), or null.</param>
/// <param name="Scored">Whether the drive scored: its span and its tag say so.</param>
/// <param name="Tag">The tag at its trailing edge — the drive's result when it scored, "On the field" for the one in progress — or null.</param>
/// <param name="Tally">The score it left, away first, or null.</param>
/// <param name="TallyQuiet">Whether the score is said quietly: a drive that did not score left it where it was.</param>
/// <param name="Plays">Its plays held, in sequence order: never changed in place (GamecastLists).</param>
/// <param name="Open">Whether it is open.</param>
/// <param name="Empty">What an open group with no plays says, or null for the default.</param>
public sealed record GamecastPlayGroup(
    int Key,
    string Attribute,
    string Value,
    string? Heading,
    string? Side,
    string? Name,
    string Line,
    (double From, double Length)? Span,
    bool Scored,
    string? Tag,
    string? Tally,
    bool TallyQuiet,
    List<GamecastPlay> Plays,
    bool Open,
    string? Empty = null);
