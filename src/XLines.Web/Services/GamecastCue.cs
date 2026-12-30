namespace XLines.Web.Services;

/// <summary>
/// "Replay this game": asked by the Replays window as it opens a finished game's Gamecast, and taken
/// by that Gamecast once it holds the plays. One per desk (circuit).
///
/// <para>
/// Not a parameter of the window: a window is one per subject, matched on its parameters
/// (<see cref="XLines.Desk.Windowing.DeskHistory.SameSubject(XLines.Desk.Windowing.WindowInstance, Dictionary{string, object}?)"/>),
/// so a game opened to be replayed would be a second Gamecast beside the one the Board opened, and a
/// desk reopened later would jump back to the first play.
/// </para>
/// </summary>
public sealed class GamecastCue
{
    /// <param name="GameId">The game to replay.</param>
    /// <param name="Unspoiled">Whether nothing later than the play stood on may be shown.</param>
    public sealed record Request(int GameId, bool Unspoiled);

    private Request? _asked;

    /// <summary>A replay was asked for: a Gamecast already showing the game takes the cue now.</summary>
    public event Action<int>? Asked;

    /// <summary>Asks for a game from its first play. The latest asked is the only one waiting.</summary>
    public void Ask(int gameId, bool unspoiled = false)
    {
        _asked = new(gameId, unspoiled);
        Asked?.Invoke(gameId);
    }

    /// <summary>
    /// What is waiting for this game, left waiting: a Gamecast still loading must know it is to be
    /// unspoiled before it says anything of how the game ended.
    /// </summary>
    public Request? Waiting(int gameId) => _asked?.GameId == gameId ? _asked : null;

    /// <summary>What was asked for this game, given once; null when nothing was.</summary>
    public Request? Take(int gameId)
    {
        var asked = Waiting(gameId);
        if (asked is not null)
            _asked = null;

        return asked;
    }
}
