namespace XLines.Web.Components.Snippets;

/// <summary>
/// The play the operator is pointing at — under the pointer on the field or in the drive log, or
/// under the keyboard on the field — shared by the two, so a play's path on the field and its row
/// in the log light together. One per window.
///
/// <para>
/// A notice rather than a parameter, so that a pointer passing over the rows redraws the field and
/// the log and not the whole window around them: each part listens to <see cref="Changed"/> and
/// redraws itself. Pointing is fleeting and nothing else hangs on it; choosing a play (pressing it)
/// is the window's state, not this.
/// </para>
/// </summary>
public sealed class PlayPointer
{
    /// <summary>The <see cref="XLines.Data.Gamecast.GamecastPlay.Sequence"/> of the play pointed at; null when none is.</summary>
    public long? Sequence { get; private set; }

    /// <summary>Raised whenever <see cref="Sequence"/> changes.</summary>
    public event Action? Changed;

    /// <summary>Points at a play, or at none.</summary>
    public void Point(long? sequence)
    {
        if (Sequence == sequence)
            return;

        Sequence = sequence;
        Changed?.Invoke();
    }

    /// <summary>
    /// The pointer leaves a play: points at none, unless it has already moved to another. Browsers
    /// fire the old row's mouseleave before the next row's mouseenter, but the two cross the circuit
    /// as separate events and the keyboard and a log letting go of a removed row point too, so the
    /// guard is defensive: a late or stray leave never clears a play pointed at since.
    /// </summary>
    public void Leave(long sequence)
    {
        if (Sequence == sequence)
            Point(null);
    }
}
