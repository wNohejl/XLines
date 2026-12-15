using XLines.Core.Entities;
using XLines.Data.Gamecast;
using XLines.Web.Components.Snippets;

namespace XLines.Web.Components.Panels;

/// <summary>
/// Between drives (2026-12-13, LAR at SF: the 49ers scored, the ball stood at the kickoff spot, and
/// the scoring drive's nine plays still covered the field until the kickoff landed).
///
/// <para>
/// ESPN calls a drive current until the next one exists, and after a score the scoreboard leaves
/// the ball with the side that scored until it kicks off, so neither of the signs the field already
/// reads — the header handing the ball to the other side (<see cref="PassedDrive"/>), a takeaway
/// (GamecastPanel.Handover.cs) — says the drive is over. Its own last play does
/// (<see cref="ClosingPlay"/>): a score, a field goal made or missed, the try after a touchdown, a
/// punt, a safety, the ball given up on downs.
/// </para>
///
/// <para>
/// So the change of drives is a sequence, the same one a turnover has: the play that ended the
/// drive lands and is <b>held</b> on the field with the drive it ended for <see cref="HandoverHold"/>,
/// long enough to fly and be called; then the field is <b>cleared</b> — the turf, the ball at the
/// spot the scoreboard gives, and under it the drive said as finished ("Drive over · SF ·
/// Touchdown") — until the next drive's first play, which is drawn on a clean field. Replay
/// under the cleared field plays the game's last play again (<see cref="ReplayLastPlay"/>). A window
/// opened between the two finds the field already cleared: nothing arrived in it to hold.
/// </para>
/// </summary>
public partial class GamecastPanel
{
    /// <summary>The drive-ending play that landed in this window, when, and a number of its own for the redraw that ends its hold.</summary>
    private sealed record DriveEnd(long PlayId, DateTimeOffset Since, int Key);

    private DriveEnd? _driveEnd;
    private int _driveEnds;

    /// <summary>The cleared field's plays: one instance, so the field's stamp does not move while it stays cleared.</summary>
    private static readonly IReadOnlyList<GamecastPlay> NoFieldPlays = [];

    /// <summary>
    /// The play that closed a drive: its newest, passing over what is filed after the whistle (a
    /// timeout, the two-minute warning, the end of a quarter), when that play ends a drive
    /// (<see cref="EndsDrive"/>) and is not a kickoff, which opens the drive it is filed under.
    /// </summary>
    private GamecastPlay? ClosingPlay(GamecastDrive drive)
        => EndingPlay(drive, pastPeriodEnd: true) is { } play && !Says(play.Type, "Kickoff") ? play : null;

    /// <summary>
    /// The drive in progress, closed by its own last play while the scoreboard has not yet moved
    /// on, for a live football game whose field follows the game; null otherwise. A drive the
    /// header has passed and a takeaway are the other two readings' (<see cref="EndedDrive"/>,
    /// <see cref="HeldDrive"/>), and are left to them.
    /// </summary>
    private (GamecastDrive Drive, GamecastPlay Play)? ClosedDrive(FieldFrame frame, bool reviewingToo = false)
    {
        if (_game?.Status != GameStatus.Live || !Shape.HasDrives || (frame.Replay is not null && !reviewingToo) || frame.Takeaway is not null
            || CurrentDrive is not { } drive || PassedDrive() is not null
            || ClosingPlay(drive) is not { } play)
            return null;

        return (drive, play);
    }

    /// <summary>
    /// The closed drive once its hold is over, said as finished — its side and what it came to (its
    /// result, else the play that closed it) — which is when the field is cleared of it. Null while
    /// the closing play is still held on the field, and whenever no drive is closed.
    /// </summary>
    private (string Side, string Words)? FinishedDrive(FieldFrame frame, DateTimeOffset now)
    {
        if (ClosedDrive(frame) is not { } closed)
            return null;

        if (_driveEnd is { } end && end.PlayId == closed.Play.Id && now - end.Since < HandoverHold)
            return null;

        var words = !string.IsNullOrWhiteSpace(closed.Drive.Result) ? closed.Drive.Result!
            : closed.Play.Type is { Length: > 0 } type ? type
            : "Drive over";

        var side = DriveOwner(closed.Drive) is { } owner ? SideWords(closed.Drive, owner) : closed.Drive.TeamAbbrev ?? string.Empty;
        return (side, words);
    }

    /// <summary>
    /// After an append that added plays to a live game: when the drive in progress has just been
    /// closed by a play this window did not hold before, its hold starts, and the window is drawn
    /// again when it ends so the field clears without waiting for the feed's next notice.
    /// </summary>
    private void MarkDriveEnd(IReadOnlyList<GamecastPlay> held)
    {
        // While reviewing too: a score that lands then is held as any, so Back to live within the
        // hold still sees it fly (FinishedDrive keeps the field's own check).
        if (ClosedDrive(Frame, reviewingToo: true) is not { } closed || _driveEnd?.PlayId == closed.Play.Id)
            return;

        for (var i = held.Count - 1; i >= 0; i--)
        {
            if (held[i].Id == closed.Play.Id)
                return;
        }

        var end = new DriveEnd(closed.Play.Id, Now, ++_driveEnds);
        _driveEnd = end;
        _ = RedrawAfterHoldAsync(() => _driveEnd?.Key == end.Key);
    }

    // ---- Replay, with no play on the field --------------------------------------------------

    /// <summary>The last play asked for again on a field that draws none: the play, its drive, when, and a number of its own.</summary>
    private sealed record LastReplay(long PlayId, int Drive, DateTimeOffset Since, int Key);

    private LastReplay? _lastReplay;

    /// <summary>Raised with each such replay, and handed to the field so the play flies (FieldGraphic's Again).</summary>
    private int _replays;

    /// <summary>The game's last play the field can draw, filed under a drive that is held; null when there is none.</summary>
    private GamecastPlay? LastDrawnPlay() => Steppable().LastOrDefault();

    /// <summary>
    /// Replay pressed on a live field with no play on it — between drives, at the half: the drive
    /// of the game's last play goes back on the field for <see cref="HandoverHold"/> and the play
    /// flies again, then the field is as it was. Only ever the last play: any other is replayed by
    /// selecting it.
    /// </summary>
    private void ReplayLastPlay()
    {
        if (LastDrawnPlay() is not { } play)
            return;

        var replay = new LastReplay(play.Id, DriveKeyOf(play), Now, ++_replays);
        _lastReplay = replay;
        _ = RedrawAfterHoldAsync(() => _lastReplay?.Key == replay.Key);
    }

    /// <summary>The drive put back on the field for the last play's replay, while it lasts and that play is still the last.</summary>
    private GamecastDrive? ReplayedDrive(FieldFrame frame, DateTimeOffset now)
        => _lastReplay is { } replay && frame.Replay is null
           && now - replay.Since < HandoverHold
           && LastDrawnPlay()?.Id == replay.PlayId
           && _driveBySequence.TryGetValue(replay.Drive, out var drive)
           && SideOf(drive) is not null
            ? drive
            : null;
}
