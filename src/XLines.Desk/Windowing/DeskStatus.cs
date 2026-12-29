namespace XLines.Desk.Windowing;

/// <summary>
/// One standing fact about the application, for the desk's footer: how old its data is, which
/// site it serves. A line of text, a sentence behind it, and whether it needs noticing. The text
/// says what is wrong in words; the colour only draws the eye to it.
/// </summary>
public sealed record DeskStatusReading(string Text, string Title, bool Attention = false);

/// <summary>
/// Supplies the footer's reading. Optional: a desk whose application registers none shows its own
/// figures and nothing else. The footer asks again when the application says its data moved
/// (<see cref="DeskSignals"/>) and every few minutes, so a reading that ages keeps its age right.
/// Null is nothing to say.
/// </summary>
public interface IDeskStatus
{
    Task<DeskStatusReading?> ReadAsync(CancellationToken ct = default);
}
