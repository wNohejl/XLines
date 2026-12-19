using XLines.Data.CrossReference;
using XLines.Desk.Windowing;
using XLines.Web.Windowing;
using XLines.Desk;
using XLines.Web.Components.Snippets;

namespace XLines.Web.Services;

/// <summary>
/// What XLines adds to the command palette: teams, players and games, each opening its window.
/// The desk supplies windows and workspaces itself.
/// </summary>
public sealed class AppDeskSearch(IServiceScopeFactory scopes, WindowManager manager) : IDeskSearch
{
    public async Task<IReadOnlyList<DeskSearchResult>> SearchAsync(string text, CancellationToken ct)
    {
        // A scope per search: the palette outlives any one query, and a context per query keeps
        // two quick searches from ever sharing one.
        await using var scope = scopes.CreateAsyncScope();
        var search = scope.ServiceProvider.GetRequiredService<SearchService>();

        var teams = await search.TeamsAsync(text, 5, ct);
        var players = await search.PlayersAsync(text, 6, ct);
        var games = await search.GamesAsync(text, 6, ct: ct);

        return
        [
            .. teams.Select(t => new DeskSearchResult(
                "Teams", t.Name, $"{t.Sport?.Key.ToUpperInvariant()} · {t.Abbrev}",
                DeskIcons.Shield, () => manager.OpenTeam(t.Id, t.Name))),

            .. games.SelectMany(g => GameResults(g, manager)),

            .. players.Select(p => new DeskSearchResult(
                "Players", p.FullName,
                string.Join(" · ", new[] { p.Position, p.Team?.Name, p.Sport?.Key.ToUpperInvariant() }.Where(x => !string.IsNullOrEmpty(x))),
                DeskIcons.Person, () => manager.OpenPlayer(p.Id, p.FullName)))
        ];
    }

    /// <summary>
    /// A game's results: its Game window, and straight after it, for a game that offers one
    /// (<see cref="GamecastOffer"/>), its Gamecast — "Gamecast · Bills at Chiefs" — so the window is
    /// one search away rather than only a key inside the Game window (architecture review
    /// 2026-12-09 §2.5).
    /// </summary>
    public static IEnumerable<DeskSearchResult> GameResults(XLines.Core.Entities.Game g, WindowManager manager)
    {
        var name = WindowShortcuts.Describe(g);
        var detail = $"{XLines.Web.Components.DisplayTime.Format(g.StartsAt, "ddd MMM d, HH:mm")} {XLines.Web.Components.DisplayTime.Label} · {g.Sport?.Key.ToUpperInvariant()} · {g.Status}";

        yield return new DeskSearchResult("Games", name, detail, DeskIcons.Event, () => manager.OpenGame(g));

        if (GamecastOffer.Offered(g))
        {
            yield return new DeskSearchResult(
                "Games", $"Gamecast · {name}", $"{GamecastOffer.Description} · {detail}",
                GamecastSports.Icon(g.Sport?.Key), () => manager.OpenGamecast(g.Id, name));
        }
    }
}
