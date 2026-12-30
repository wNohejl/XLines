using XLines.Core.Analytics;
using XLines.Core.Entities;

using XLines.Desk.Windowing;

namespace XLines.Web.Windowing;

/// <summary>
/// The routes between windows, in one place.
///
/// A grid cell naming a game, a player or a source is a reference to data that has its own
/// window, and following it should be one click rather than a trip through the launcher. Each
/// panel could resolve its own catalog entry and call <see cref="WindowManager.Open"/>, and
/// several already did — which is how the slate ended up titling a window "CR @ SFG" while
/// everywhere else spelled the teams out.
///
/// Keeping the routes here means a destination's title, parameters and singleton behaviour are
/// decided once, by the thing that owns them, rather than at each call site.
///
/// <para>
/// The subject routes take <c>from</c>, the window the link sits in. A subject window passes its
/// own id and the destination opens in it, with Back to return (<see cref="WindowManager.Follow"/>);
/// anything else passes nothing and gets a window of its own.
/// </para>
/// </summary>
public static class WindowShortcuts
{
    /// <summary>
    /// The consolidated game view — lines, team data and players for one game. Not a singleton:
    /// comparing two games side by side is the point.
    /// </summary>
    public static void OpenGame(this WindowManager manager, Game game, string? from = null)
    {
        if (manager.Catalog.Find(WindowCatalog.Game) is not { } definition)
            return;

        manager.Follow(
            from,
            definition,
            new Dictionary<string, object> { ["GameId"] = game.Id },
            Describe(game));
    }

    /// <summary>
    /// The Game window by id, for a link that holds a game's id and its name but not the game: a
    /// head-to-head score, a form tag, a row of a season list.
    /// </summary>
    public static void OpenGame(this WindowManager manager, int gameId, string? title, string? from = null)
    {
        if (manager.Catalog.Find(WindowCatalog.Game) is not { } definition)
            return;

        manager.Follow(
            from,
            definition,
            new Dictionary<string, object> { ["GameId"] = gameId },
            title);
    }

    /// <summary>Line movement for one game, opened on its own when the trend is what's wanted.</summary>
    public static void OpenMovement(this WindowManager manager, int gameId, string? name = null)
    {
        if (manager.Catalog.Find(WindowCatalog.Odds) is not { } definition)
            return;

        manager.Open(
            definition,
            new Dictionary<string, object> { ["GameId"] = gameId },
            name);
    }

    /// <summary>
    /// One player's own view — their game log and averages.
    ///
    /// <para>
    /// This used to open the Players <i>list</i> focused on the player, which answers a
    /// different question: a roster view says who is on a team, not how a player has been
    /// going. Following a name should land on the thing the name refers to.
    /// </para>
    /// </summary>
    public static void OpenPlayer(this WindowManager manager, int playerId, string? name = null, string? from = null)
    {
        if (manager.Catalog.Find(WindowCatalog.Player) is not { } definition)
            return;

        manager.Follow(
            from,
            definition,
            new Dictionary<string, object> { ["PlayerId"] = playerId },
            name);
    }

    /// <summary>The Team window, focused on one team's recent record and roster.</summary>
    public static void OpenTeam(this WindowManager manager, int teamId, string? name = null, string? from = null)
    {
        if (manager.Catalog.Find(WindowCatalog.Team) is not { } definition)
            return;

        manager.Follow(
            from,
            definition,
            new Dictionary<string, object> { ["TeamId"] = teamId },
            name);
    }

    /// <summary>
    /// Every previous meeting between the two sides of a game. Takes the game rather than the
    /// teams, because the matchup is what a row on the desk names.
    /// </summary>
    public static void OpenHeadToHead(this WindowManager manager, int gameId, string? name = null, string? from = null)
    {
        if (manager.Catalog.Find(WindowCatalog.HeadToHead) is not { } definition)
            return;

        manager.Follow(
            from,
            definition,
            new Dictionary<string, object> { ["GameId"] = gameId },
            name is null ? null : $"H2H · {name}");
    }

    /// <summary>
    /// One game play by play. A window of its own rather than one followed in place: the window it
    /// is opened from stays beside it, its lines next to the drive they are moving on. The title is
    /// the matchup, as the Game window's is, prefixed so the two chips can be told apart.
    ///
    /// <para>
    /// <paramref name="beside"/> is the window the key sits in, which stays in view (architecture
    /// review 2026-12-09 §5). With every column in use the desk opens a new window as a tab in the
    /// window last selected (<see cref="WindowManager.NextTabTarget"/>) — the one the key was
    /// pressed in — so the Gamecast hid the Game window it came from. Opened beside, it goes to
    /// another column instead, as Line watch keeps Line movement beside the Board (ADR 0029): the
    /// column the desk's own rule would choose with the source avoided (<see cref="RowLayout.Pick"/>),
    /// and never one showing the primary window (<see cref="ColumnBeside"/> has the order).
    /// A Gamecast already on the desk for the game, in the source's column, moves out of it the same
    /// way. On a desk of one column there is nowhere else, and it is a tab as before.
    /// </para>
    ///
    /// <para>
    /// Pressed in a window while a Gamecast is already on the desk for another game, that Gamecast
    /// turns to this game where it stands (owner, 2026-12-20: Gamecast pressed on a second Game
    /// window added a tab over the first Gamecast, and a third and fourth after it). A Gamecast in view before one behind a tab, then the one last
    /// selected is the one turned; its own Back key returns to the game it showed. Two games side by
    /// side are still had by opening the second from the search, which passes no window and so
    /// opens a window of its own.
    /// </para>
    /// </summary>
    /// <param name="beside">The id of the window the key sits in; null to open as any window opens.</param>
    public static void OpenGamecast(this WindowManager manager, int gameId, string? name = null, string? beside = null)
    {
        if (manager.Catalog.Find(WindowCatalog.Gamecast) is not { } definition)
            return;

        var parameters = new Dictionary<string, object> { ["GameId"] = gameId };
        var from = beside is null ? null : manager.Find(beside);
        var elsewhere = from is null ? null : ColumnBeside(manager, from);

        // A new window joins the selected window's column: select the column beside first, so it
        // lands there in one step that Back takes back whole.
        var open = manager.Windows.Any(w => w.Definition.Key == definition.Key && Equals(w.Parameters.GetValueOrDefault("GameId"), gameId));
        var title = name is null ? null : $"Gamecast · {name}";

        // A Gamecast on another game, and the key pressed in a window: that one is turned to this game.
        if (!open && from is not null
            && manager.Windows.Where(w => w != from && w.Definition.Key == definition.Key && w.FollowsInPlace)
                              .OrderByDescending(w => manager.IsShowing(w)).ThenByDescending(w => w.LastFocusedAt).FirstOrDefault() is { } showing)
        {
            var turned = manager.Follow(showing.Id, definition, parameters, title);
            manager.Focus(turned.Id);
            return;
        }
        if (!open && elsewhere is not null && manager.AtCapacity && manager.NextTabTarget?.Id == manager.ColumnOf(from!.Id)?.Id)
            manager.Focus(elsewhere.Showing.Id);

        var gamecast = manager.Open(definition, parameters, title);

        if (from is not null && gamecast != from && manager.ColumnOf(gamecast.Id)?.Tabs.Contains(from) == true
            && ColumnBeside(manager, from) is { } other)
            manager.MoveIntoColumn(gamecast.Id, other.Showing.Id);
    }

    /// <summary>
    /// The column a window opened beside <paramref name="from"/> goes to, or null when there is
    /// none it may cover. The order of precedence for a window opened from another on a full desk
    /// (owner, 2026-12-20: a Gamecast pressed on a game chosen from the Board covered the Board):
    ///
    /// <list type="number">
    /// <item>a free column, which the desk gives it before this is asked;</item>
    /// <item>a column that shows neither the window it was opened from nor the primary window;</item>
    /// <item>the column it was opened from, as a tab over that window (null here).</item>
    /// </list>
    ///
    /// The primary window in view (the Board) is never covered by a window opened from another
    /// column: it is what the operator started from and goes on choosing from, and it stays until
    /// they open something from it or over it themselves. A primary window already behind a tab
    /// is not in view, and its column is taken as any other.
    /// </summary>
    private static WindowColumn? ColumnBeside(WindowManager manager, WindowInstance from)
    {
        var primary = manager.Settings.PrimaryWindowKey;
        var others = manager.Columns
            .Where(c => !c.Tabs.Contains(from) && (primary is null || c.Showing.Definition.Key != primary))
            .ToList();

        return others.Count == 0 ? null : RowLayout.Pick(others, avoid: null, manager.Settings.PrimaryWindowKey);
    }

    /// <summary>Ingestion runs, narrowed to one source.</summary>
    public static void OpenRuns(this WindowManager manager, int sourceId, string? sourceName = null)
    {
        if (manager.Catalog.Find(WindowCatalog.Runs) is not { } definition)
            return;

        manager.Open(
            definition,
            new Dictionary<string, object> { ["SourceId"] = sourceId },
            sourceName is null ? null : $"Runs · {sourceName}");
    }

    /// <summary>
    /// Operations — source health, the open alerts, and the drill.
    ///
    /// <para>
    /// Takes no subject: alerts are about the desk rather than about a game, so there is
    /// nothing to narrow it to. It exists so a panel counting alerts can hand the reader
    /// the window that lists them instead of leaving them to find it on the rail.
    /// </para>
    /// </summary>
    public static void OpenOps(this WindowManager manager)
    {
        if (manager.Catalog.Find(WindowCatalog.Ops) is not { } definition)
            return;

        manager.Open(definition);
    }

    /// <summary>
    /// The history backfill.
    ///
    /// <para>
    /// Takes no subject, for the same reason <see cref="OpenOps"/> does not: the walk is about
    /// the desk's own record rather than about any one game. It exists because three panels
    /// tell the reader in prose that history is gathered elsewhere, and a sentence naming a
    /// window is worse than a key that opens it.
    /// </para>
    /// </summary>
    public static void OpenHistory(this WindowManager manager)
    {
        if (manager.Catalog.Find(WindowCatalog.History) is not { } definition)
            return;

        manager.Open(definition);
    }

    /// <summary>
    /// The journal. Takes no subject — it is the ledger, not one entry in it — and exists so a
    /// panel with nothing settled to report can hand over the window entries are logged in.
    /// </summary>
    public static void OpenJournal(this WindowManager manager)
    {
        if (manager.Catalog.Find(WindowCatalog.Journal) is not { } definition)
            return;

        manager.Open(definition);
    }

    /// <summary>
    /// A new wager window on a bet already made — the Journal's Duplicate, and the wager
    /// window's own. Never re-aims an open window: the copy is a second bet, and the window it
    /// was copied from keeps what it was showing. The title is the matchup where there is one.
    /// </summary>
    public static void OpenWagerCopy(this WindowManager manager, Services.WagerPrefill prefill, string? title = null)
    {
        if (manager.Catalog.Find(WindowCatalog.Wager) is not { } definition)
            return;

        manager.Open(definition, prefill.ToParameters(), title);
    }

    /// <summary>
    /// The wager window preloaded from a game: the game's form, and the side and book when the
    /// door names them (a price pressed in the Game window), else step 1 with every side offered.
    /// The Board's row and its prices open the same window through their follow-up launcher.
    /// </summary>
    public static void OpenWager(this WindowManager manager, Game game,
        string? market = null, string? outcome = null, string? book = null)
    {
        if (manager.Catalog.Find(WindowCatalog.Wager) is not { } definition)
            return;

        var parameters = new Dictionary<string, object> { ["GameId"] = game.Id };
        if (market is not null && outcome is not null)
        {
            parameters["Market"] = market;
            parameters["Outcome"] = outcome;
        }
        if (book is not null)
            parameters["Book"] = book;

        manager.Open(definition, parameters, Describe(game));
    }

    /// <summary>
    /// A logged straight opened for editing in the wager window: the form that logged it, on its
    /// side, book, price and stake, saving over it rather than logging beside it.
    /// </summary>
    public static void OpenWagerEdit(this WindowManager manager, JournalEntry entry, string? title = null)
    {
        if (manager.Catalog.Find(WindowCatalog.Wager) is not { } definition)
            return;

        manager.Open(definition, Services.WagerPrefill.ForEdit(entry), title is null ? "Edit wager" : $"Edit wager · {title}");
    }

    /// <summary>Incidents, opened on one incident.</summary>
    public static void OpenIncident(this WindowManager manager, int incidentId, string? title = null)
    {
        if (manager.Catalog.Find(WindowCatalog.Incidents) is not { } definition)
            return;

        manager.Open(
            definition,
            new Dictionary<string, object> { ["IncidentId"] = incidentId },
            title);
    }

    /// <summary>
    /// A game named in full. Window chips are narrow, but an abbreviation in a title is a
    /// puzzle rather than a label — the chip truncates gracefully, a decoded name does not.
    /// </summary>
    public static string Describe(Game game)
        => FightSports.IsFight(game.Sport?.Key)
            // A fight is billed red corner first, and nobody is at home (ADR 0021).
            ? $"{game.HomeTeam?.Name ?? "Red"} vs {game.AwayTeam?.Name ?? "Blue"}"
            : $"{game.AwayTeam?.Name ?? "Away"} at {game.HomeTeam?.Name ?? "Home"}";
}
