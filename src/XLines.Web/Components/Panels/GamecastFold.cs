namespace XLines.Web.Components.Panels;

/// <summary>
/// Which group of the play log is open — a drive in football, a period in basketball — kept once
/// for both: one group open at a time, the latest open by default, and the operator's choice wins.
/// The default is not held here but asked for (<c>fallback</c>), since it moves as plays land: the
/// drive in progress, the period being played. Football's coupling of the open drive to the field
/// stays in the window; this knows nothing of a field.
/// </summary>
public sealed class GamecastFold
{
    /// <summary>Whether the operator has chosen, so the open group no longer follows the default.</summary>
    public bool Chosen { get; private set; }

    /// <summary>The group the operator chose; null for every group closed. Read only while <see cref="Chosen"/>.</summary>
    public int? Key { get; private set; }

    /// <summary>The group open: the operator's, else <paramref name="fallback"/>.</summary>
    public int? Open(int? fallback) => Chosen ? Key : fallback;

    /// <summary>The operator's press on a group's heading: it opens, and pressing the open one closes it.</summary>
    public void Toggle(int key, int? fallback) => Choose(Open(fallback) == key ? null : key);

    /// <summary>A play chosen elsewhere: its group opens, unless it is already the one open, which is left as it stands.</summary>
    public void OpenTo(int key, int? fallback)
    {
        if (Open(fallback) != key)
            Choose(key);
    }

    /// <summary>A group put open by the window itself (the field's cursor moved to it), whichever was open before.</summary>
    public void Choose(int? key)
    {
        Chosen = true;
        Key = key;
    }

    /// <summary>Back to following the default, as on another game or the way back to live.</summary>
    public void Reset()
    {
        Chosen = false;
        Key = null;
    }
}
