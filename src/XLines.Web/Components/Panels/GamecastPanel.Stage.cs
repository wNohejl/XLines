using XLines.Core.Entities;
using XLines.Data.Gamecast;
using XLines.Desk.Primitives;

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
        => Basketball ? _plays.Count > 0 || isLive : isLive || Frame.Replay is not null;

    /// <summary>
    /// The readings this game has, in the switch's order. One with nothing to hold is left out rather
    /// than offered empty: the drive chart before a drive, the game flow before a score, the stats
    /// before a figure, the bets with none on the game (and always for a visitor, ADR 0018), the injuries
    /// where the league's report is not served, the box score before one is held. The play by play is
    /// always offered: it is where the rest fall back to, and empty it says why for the state the game is in.
    /// </summary>
    private IReadOnlyList<Reading> Readings(Game game, GamecastHeader header, bool hasLinescore, bool compared)
    {
        var basketball = Basketball;
        var list = new List<Reading>(6);

        if (basketball ? _hasFlow : _drives.Count > 0)
            list.Add(new(Sections.Drives, basketball ? "Game flow" : "Drive chart", DrivesDetail()));

        if (hasLinescore || compared || _hasLeaders)
            list.Add(new(Sections.Stats, "Stats", GamePanel.ScoreSummary(game)));

        list.Add(new(Sections.Plays, "Play by play", PlaysLine(_plays)));

        if (Manager.Access.CanOperate && _bets.Count > 0)
            list.Add(new(Sections.Bets, "Your bets", GameBetsCard.SummaryOf(_bets, game.Status == GameStatus.Live ? game : null)));

        if (Data.ShowsInjuries(header.SportKey))
            list.Add(new(Sections.Injuries, "Injuries", InjuriesDetail(header)));

        if (_box is { IsEmpty: false })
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
    private void ChooseReading(string key) => _chosenReading = key;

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
