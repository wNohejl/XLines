using XLines.Core.Entities;
using XLines.Data.Gamecast;
using XLines.Desk;
using XLines.Web.Components.Panels;

namespace XLines.Web.Components.Snippets;

/// <summary>Which of the two games the Gamecast draws: one in drives on a field, or one of shots on a court.</summary>
public enum GamecastKind
{
    Football,
    Basketball
}

/// <summary>
/// A game's shape in the Gamecast: the nouns, the flags and the play's words that differ between a
/// game in drives on a field and one of shots on a court, picked once for the game
/// (<see cref="GamecastSports.ShapeOf"/>) so the window reads them off the shape rather than asking
/// which league it holds in each place it draws. What is genuinely drawn differently — the field or
/// the court, the drive chart or the game flow, the log by drive or by quarter — stays a choice on
/// <see cref="Kind"/> in the window; what is only said differently is here.
/// </summary>
/// <param name="Kind">Which of the two games it is, for the parts each draws its own way.</param>
/// <param name="ViewTitle">The gamecast card's title: "Field" or "Shot chart".</param>
/// <param name="ViewClass">The gamecast card's own class, beside the shared gc__viewcard.</param>
/// <param name="FlowLabel">The side card's reading of the game's course: the drive chart or the game flow.</param>
/// <param name="LogTitle">The play log's groups, by drive or by quarter.</param>
/// <param name="EveryPlayTitle">The title of the key that opens every group of the log.</param>
/// <param name="StartsWord">What the game does when it starts: it kicks off, or it tips off.</param>
/// <param name="BackToLiveTitle">The title of the card's "Back to live" key while a play is reviewed.</param>
/// <param name="SituationIsNext">
/// Whether the title's situation is the next snap and is said as "Next: …": football's is, between
/// plays; basketball's possession is now, and is left as it is.
/// </param>
/// <param name="HasScoring">
/// Whether the play by play has a Scoring tab: not for basketball, where every other play scores and
/// it would be most of the log.
/// </param>
/// <param name="HasDrives">
/// Whether the game is played in drives: the drive chart, the field's takeaways and closed drives,
/// and the ticker's drive are football's alone.
/// </param>
/// <param name="Icon">
/// The key's icon: football's ball, and for basketball the scoreboard — the Desk carries no
/// basketball glyph, and the board is true of any game followed play by play.
/// </param>
/// <param name="Headline">A play's headline in its league's words (PlayHeadline, CourtHeadline), or null.</param>
/// <param name="Announcement">A play that has just landed, in one sentence for the window's live region.</param>
public sealed record GamecastShape(
    GamecastKind Kind,
    string ViewTitle,
    string ViewClass,
    string FlowLabel,
    string LogTitle,
    string EveryPlayTitle,
    string StartsWord,
    string BackToLiveTitle,
    bool SituationIsNext,
    bool HasScoring,
    bool HasDrives,
    string Icon,
    Func<GamecastPlay, string?> Headline,
    Func<GamecastPlay, Game, string> Announcement)
{
    /// <summary>A game in drives on a field: the NFL, and college football where a part is shared with it.</summary>
    public static readonly GamecastShape Football = new(
        Kind: GamecastKind.Football,
        ViewTitle: "Field",
        ViewClass: "gc__fieldcard",
        FlowLabel: "Drive chart",
        LogTitle: "Drives",
        EveryPlayTitle: "Open every drive, so the whole game reads top to bottom",
        StartsWord: "kicks off",
        BackToLiveTitle: "Put the drive in progress back on the field",
        SituationIsNext: true,
        HasScoring: true,
        HasDrives: true,
        Icon: DeskIcons.SportsFootball,
        Headline: PlayHeadline.For,
        Announcement: GamecastPanel.Announcement);

    /// <summary>A game of shots on a court, in possessions too short to draw one by one: the NBA.</summary>
    public static readonly GamecastShape Basketball = new(
        Kind: GamecastKind.Basketball,
        ViewTitle: "Shot chart",
        ViewClass: "gc__courtcard",
        FlowLabel: "Game flow",
        LogTitle: "Quarters",
        EveryPlayTitle: "Open every quarter, so the whole game reads top to bottom",
        StartsWord: "tips off",
        BackToLiveTitle: "Follow the game on the court again",
        SituationIsNext: false,
        HasScoring: false,
        HasDrives: false,
        Icon: DeskIcons.Scoreboard,
        Headline: CourtHeadline.For,
        Announcement: GamecastPanel.CourtAnnouncement);
}
