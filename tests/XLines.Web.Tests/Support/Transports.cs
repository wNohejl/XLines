using XLines.Web.Components.Snippets;

namespace XLines.Web.Tests.Support;

/// <summary>The window's replay as a graphic rendered on its own is handed it.</summary>
public static class Transports
{
    /// <summary>A replay with something to run, at rest: Play is offered.</summary>
    public static readonly ReplayTransport Ready = new([], null, 1, Playing: false, Ready: true, Take: 0, At: null, Running: null, Moment: null, Unspoiled: false, More: false);

    /// <summary>A replay running on the play at <paramref name="at"/> of its list, put up as its next take.</summary>
    public static ReplayTransport On(int at, string? running = null, bool playing = true)
        => Ready with { List = ReplayList.Game, Playing = playing, Take = at + 1, At = at, Running = running };
}
