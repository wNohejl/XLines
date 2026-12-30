namespace XLines.Web.Services;

/// <summary>
/// "Stand at the first play": asked by the Replays window as it opens a finished game's Gamecast,
/// and taken by that Gamecast once it holds the plays. One per desk (circuit).
///
/// <para>
/// Not a parameter of the window: a window is one per subject, matched on its parameters
/// (<see cref="XLines.Desk.Windowing.DeskHistory.SameSubject(XLines.Desk.Windowing.WindowInstance, Dictionary{string, object}?)"/>),
/// so a game opened "from the start" would be a second Gamecast beside the one the Board opened, and a
/// desk reopened later would jump back to the first play.
/// </para>
/// </summary>
public sealed class GamecastCue
{
    private int? _asked;

    /// <summary>A game was asked for from its first play: a Gamecast already showing it takes the cue now.</summary>
    public event Action<int>? Asked;

    /// <summary>Asks for a game from its first play. The latest asked is the only one waiting.</summary>
    public void FromTheStart(int gameId)
    {
        _asked = gameId;
        Asked?.Invoke(gameId);
    }

    /// <summary>Whether this game was asked for from its first play; true once, and then the cue is spent.</summary>
    public bool Take(int gameId)
    {
        if (_asked != gameId)
            return false;

        _asked = null;
        return true;
    }
}
