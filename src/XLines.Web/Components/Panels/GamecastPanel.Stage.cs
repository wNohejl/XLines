using XLines.Core.Entities;
using XLines.Data.Gamecast;
using Microsoft.JSInterop;
using XLines.Desk.Primitives;
using XLines.Web.Components.Desk;
using XLines.Web.Components.Snippets;
using XLines.Web.Windowing;

namespace XLines.Web.Components.Panels;

/// <summary>
/// The stage under the scoreboard (review 2026-12-13): the gamecast — the field or the shot chart —
/// on the leading side, and beside it one card whose reading is swapped by a pop-up in its bar: the
/// drive chart or the game flow, the stats, the play by play, the operator's bets, the injuries, the
/// box score. Only the reading chosen is drawn, so one not shown costs nothing — no play log, no
/// chart, no injury report read.
///
/// <para>
/// The choice is the window's, held here for as long as the window is open: a play landing, a
/// scoreboard pass or the game it follows moving keep it. It is not remembered for the kind of window:
/// the Desk keeps a card's fold per kind (DeskSections) and nothing else a window chooses, and a
/// second store beside it for one panel would be a persistence layer of the Gamecast's own.
/// </para>
/// </summary>
public partial class GamecastPanel
{
    /// <summary>A reading of the side card: its key, its name, and what it holds in one line, said in the switch's list.</summary>
    public sealed record Reading(string Key, string Label, string? Detail = null);

    /// <summary>The reading the operator chose, or null until they choose one (<see cref="ReadingOf"/>).</summary>
    private string? _chosenReading;

    /// <summary>
    /// Whether the gamecast itself — the field or the shot chart — has something to draw: football's
    /// field while the game is on or a drive is replayed, basketball's court once a play is held or
    /// the game is on. Without it the side card takes the whole stage.
    /// </summary>
    private bool ViewDrawn(bool isLive)
        => Shape.HasDrives ? isLive || Frame.Replay is not null : _plays.Count > 0 || isLive;

    /// <summary>
    /// The readings this game has, in the switch's order. One with nothing to hold is left out rather
    /// than offered empty: the drive chart before a drive, the game flow before a score, the stats
    /// before a figure, the bets with none on the game (and always for a visitor, ADR 0018), the injuries
    /// where the league's report is not served, the box score before one is held. The play by play is
    /// always offered: it is where the rest fall back to, and empty it says why for the state the game is in.
    /// </summary>
    private IReadOnlyList<Reading> Readings(Game game, GamecastHeader header, bool hasLinescore, bool compared)
    {
        var shape = Shape;
        var list = new List<Reading>(6);

        if (shape.HasDrives ? _drives.Count > 0 : _hasFlow)
            list.Add(new(Sections.Drives, shape.FlowLabel, DrivesDetail()));

        if (hasLinescore || compared || _hasLeaders)
            list.Add(new(Sections.Stats, "Stats", GamePanel.ScoreSummary(game)));

        list.Add(new(Sections.Plays, "Play by play", PlaysLine(_plays)));

        // Placing a wager is a reading of the side card, not a window of its own: the form sits
        // beside the field or the court it is being decided from. Never for a visitor (ADR 0018).
        if (Manager.Access.CanOperate)
            list.Add(new(Sections.Wager, WagerKey.PlaceLabel, "Log a bet on this game, beside the gamecast"));

        if (Manager.Access.CanOperate && _bets.Count > 0)
            list.Add(new(Sections.Bets, "Your bets", GameBetsCard.SummaryOf(BetsShown(), game.Status == GameStatus.Live ? game : null)));

        if (Data.ShowsInjuries(header.SportKey))
            list.Add(new(Sections.Injuries, "Injuries", Unspoiled ? null : InjuriesDetail(header)));

        // Offered while the game is watched unspoiled too, where it waits behind "Show the final".
        if ((_whole is { } whole ? whole.Box : _box) is { IsEmpty: false })
            list.Add(new(Sections.Box, "Box score"));

        return list;
    }

    /// <summary>
    /// The reading shown: the one chosen while the game has it, else the drive chart or the game flow
    /// while it exists, else the play by play. A choice whose reading has gone (a box score withdrawn)
    /// is kept, and comes back with it.
    /// </summary>
    private static Reading ReadingOf(IReadOnlyList<Reading> readings, string? chosen)
        => readings.FirstOrDefault(r => r.Key == chosen)
           ?? readings.FirstOrDefault(r => r.Key == Sections.Drives)
           ?? readings.First(r => r.Key == Sections.Plays);

    /// <summary>A reading chosen in the switch.</summary>
    private void ChooseReading(string key)
    {
        _chosenReading = key;
        _wagerOpened |= key == Sections.Wager;
    }

    /// <summary>
    /// Whether the wager form has been opened in this window. Once it has, it stays in the side
    /// card behind whichever reading is shown, so a bet half made — a side chosen, a stake typed —
    /// is still there after a look at the box score, as it would be in a window of its own.
    /// </summary>
    private bool _wagerOpened;

    /// <summary>Set when Place wager was pressed: the side card is brought into view once the render lands.</summary>
    private bool _revealWager;

    /// <summary>The stage, for bringing the side card into view (reveal.js looks near it).</summary>
    private Microsoft.AspNetCore.Components.ElementReference _stageEl;

    /// <summary>
    /// The scoreboard's Place wager key: the side card turns to the wager form, in this window
    /// (owner, 14 Dec: beside the gamecast, not a separate window). A game of a league the gamecast
    /// does not cover has no stage to hold it, and opens the wager window as before.
    /// </summary>
    private void PlaceWager(Game game)
    {
        if (!GamecastSports.Covers(game.Sport?.Key))
        {
            Manager.OpenWager(game);
            return;
        }

        ChooseReading(Sections.Wager);
        _revealWager = true;
    }

    /// <summary>Brings the wager form into view after Place wager: under the field in a narrow window, it may be below the fold.</summary>
    private async Task RevealWagerAsync()
    {
        if (!_revealWager)
            return;

        _revealWager = false;
        try
        {
            var module = await JS.InvokeAsync<Microsoft.JSInterop.IJSObjectReference>("import", DriveChart.RevealModule);
            if (module is null)
                return;

            await using (module)
                await module.InvokeVoidAsync("revealNear", _stageEl, $"[data-reading=\"{Sections.Wager}\"]", "nearest");
        }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException or InvalidOperationException or OperationCanceledException)
        {
            // A nicety: a page that is not there, or a module that will not load, leaves the form where it is.
        }
    }

    /// <summary>The switch's list: each reading by name, what it holds under the name.</summary>
    private static IReadOnlyList<DeskPopUpOption<string>> SwitchOptions(IReadOnlyList<Reading> readings)
        => readings.Select(r => new DeskPopUpOption<string>(r.Key, r.Label) { Detail = r.Detail }).ToList();

    /// <summary>
    /// The drive the chart marks: the one on the field — held for a moment over a change of
    /// possession (<see cref="HeldDrive"/>), else the one replayed or in progress.
    /// </summary>
    private int? ChartSelected(bool isLive, DateTimeOffset now)
    {
        var frame = Frame;
        var taken = isLive && frame.Replay is null ? frame.Takeaway : null;
        var held = taken is not null ? HeldDrive(frame, now) : null;
        return held?.Sequence ?? frame.FieldSequence;
    }
}
