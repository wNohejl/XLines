namespace XLines.Desk.Primitives;

/// <summary>
/// What a section card tells what it holds: its key, whether it is enlarged to fill its window, and
/// how deep it sits among cards. Cascaded by <see cref="FormGroup"/> to its content, so a chart or a
/// table that can use the room grows when its card is enlarged — the same answer the card's
/// <c>data-enlarged</c> attribute gives a stylesheet.
/// </summary>
/// <param name="Key">The card's key in its window; null for a card that keeps no state.</param>
/// <param name="Enlarged">The card fills its window's content area, the other cards set aside.</param>
/// <param name="Depth">0 for a card straight in a window; one more for each card it sits inside.</param>
public sealed record DeskSectionState(string? Key, bool Enlarged, int Depth);
