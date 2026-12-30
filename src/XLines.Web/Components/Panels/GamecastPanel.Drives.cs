using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using MudBlazor;
using XLines.Core.Analytics;
using XLines.Core.Entities;
using XLines.Data.CrossReference;
using XLines.Data.Gamecast;
using XLines.Data.Changes;
using XLines.Desk;
using XLines.Desk.Primitives;
using XLines.Desk.Windowing;
using XLines.Ingestion.Services;
using XLines.Web.Components.Desk;
using XLines.Web.Components.Snippets;
using XLines.Web.Services;
using XLines.Web.Windowing;

namespace XLines.Web.Components.Panels;

/// <summary>The field, the comparison, the drive on the field and the drive log's state and words.</summary>
public partial class GamecastPanel
{
    // ---- The field and the comparison ----------------------------------------------------

    /// <summary>
    /// The drive on the field's plays, in sequence order, and where it started: only that drive's,
    /// since the field lays out one drive. None while no drive is current, and none while the
    /// side with the ball is not the drive's own: after an interception returned for a score ESPN
    /// still calls the beaten drive current until the kickoff, and its plays drawn under the other
    /// side's ball would read as that side's drive, run backwards.
    /// </summary>
    private (IReadOnlyList<GamecastPlay> Plays, int? Start) FieldDrive()
    {
        if (CurrentDrive is not { } drive)
            return ([], null);

        if (DriveOwner(drive) is { } owner && _header?.PossessionTeamId is { } holder && owner != holder)
            return ([], null);

        return (PlaysOf(drive.Sequence), drive.StartYardLine);
    }

    /// <summary>
    /// The side a drive belongs to: the drive's own team, else the side its newest held snap
    /// started with the ball, else that play's own side. A drive ESPN sent with no team is still
    /// told apart from the side the header gives the ball to. A timeout is passed over: it is filed
    /// with the side that called it, often the defence, and would hand the drive to them.
    /// </summary>
    private int? DriveOwner(GamecastDrive drive)
    {
        if (drive.TeamId is { } team)
            return team;

        var plays = PlaysOf(drive.Sequence);
        for (var i = plays.Count - 1; i >= 0; i--)
        {
            if (GamecastTelemetry.IsTimeout(plays[i]))
                continue;

            if ((plays[i].Start?.TeamId ?? plays[i].TeamId) is { } side)
                return side;
        }

        return null;
    }

    /// <summary>
    /// The drive the header has moved past, while the game is live: the drive the field would follow
    /// belongs to one side and the header gives the ball to the other. Null otherwise. Whether its
    /// ending play is in yet is <see cref="AwaitingDrive"/>'s question; <see cref="EndedDrive"/> says
    /// it when it is.
    /// </summary>
    private (GamecastDrive Drive, int Owner)? PassedDrive()
    {
        if (_game?.Status != GameStatus.Live || CurrentDrive is not { } drive
            || DriveOwner(drive) is not { } owner || _header?.PossessionTeamId is not { } holder || owner == holder)
            return null;

        return (drive, owner);
    }

    /// <summary>
    /// Whether the passed drive is still waiting for the play that ended it: ESPN still calls it
    /// current, has given it no result, and its newest play (a timeout aside) is not one that ends a
    /// drive. After a punt, a score and its try, a field goal made or missed, a turnover on downs, a
    /// kickoff already landed or the end of a half, the header gives the ball away before the next
    /// drive exists, and the play is in: nothing is awaited (review, 2026-12-11).
    /// </summary>
    private bool StillOpen(GamecastDrive drive)
    {
        if (!drive.IsCurrent || !string.IsNullOrWhiteSpace(drive.Result))
            return false;

        return EndingPlay(drive) is null;
    }

    /// <summary>
    /// The drive's newest play, a timeout or a two-minute warning aside, when it is one that ends a
    /// drive. With <paramref name="pastPeriodEnd"/> the end of a quarter is passed over as well,
    /// for the play that closed the drive before the whistle (<see cref="ClosingPlay"/>).
    /// </summary>
    private GamecastPlay? EndingPlay(GamecastDrive drive, bool pastPeriodEnd = false)
    {
        var plays = PlaysOf(drive.Sequence);
        for (var i = plays.Count - 1; i >= 0; i--)
        {
            var play = plays[i];
            if (GamecastTelemetry.IsTimeout(play) || Says(play.Type, "Two-minute warning") || (pastPeriodEnd && IsPeriodEnd(play)))
                continue;

            return EndsDrive(play) ? play : null;
        }

        return null;
    }

    /// <summary>
    /// A play after which the ball changes hands or the drive is over: a score or a turnover, a kick
    /// (kickoff, punt, field goal, the try after a touchdown), a turnover on downs, a safety, or the
    /// end of a period, a half or the game, by ESPN's type and, for downs, its sentence.
    /// </summary>
    internal static bool EndsDrive(GamecastPlay play)
        => play.IsScoring
           || play.IsTurnover
           || Says(play.Type, "Kickoff")
           || Says(play.Type, "Punt")
           || Says(play.Type, "Field Goal")
           || Says(play.Type, "Extra Point")
           || Says(play.Type, "Two-Point")
           || Says(play.Type, "Two Point")
           || Says(play.Type, "Touchdown")
           || Says(play.Type, "Safety")
           || Says(play.Type, "Downs")
           || Says(play.Text, "turnover on downs")
           || IsPeriodEnd(play);

    /// <summary>The end of a quarter, a half or the game, as ESPN types it.</summary>
    private static bool IsPeriodEnd(GamecastPlay play)
        => play.Type?.StartsWith("End ", StringComparison.OrdinalIgnoreCase) ?? false;

    private static bool Says(string? text, string part)
        => text is not null && text.Contains(part, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The side whose drive is over and not yet closed in the plays, while the game is live: the
    /// drive ESPN still calls current belongs to one side and the header gives the ball to the other
    /// — an interception, a fumble, a score the summary has not delivered — and the drive holds no
    /// play that ended it (<see cref="StillOpen"/>). Null otherwise, and while the field replays a
    /// drive the operator chose.
    /// </summary>
    private string? AwaitingDrive()
    {
        if (PassedDrive() is not { } passed || !StillOpen(passed.Drive))
            return null;

        return SideWords(passed.Drive, passed.Owner);
    }

    /// <summary>
    /// The drive the header has moved past whose ending play is in, said as finished: its side and
    /// what it came to — its result, else the play that ended it ("Punt", "Field Goal Missed").
    /// Null while the drive still awaits its play, and whenever no drive has been passed.
    /// </summary>
    private (string Side, string Words)? EndedDrive()
    {
        if (PassedDrive() is not { } passed || StillOpen(passed.Drive))
            return null;

        var drive = passed.Drive;
        var words = !string.IsNullOrWhiteSpace(drive.Result) ? drive.Result!
            : EndingPlay(drive)?.Type is { Length: > 0 } type ? type
            : "Drive over";

        return (SideWords(drive, passed.Owner), words);
    }

    private string SideWords(GamecastDrive drive, int owner)
        => TeamAbbrev(owner) is { Length: > 0 } side ? side : drive.TeamAbbrev ?? string.Empty;

    /// <summary>
    /// What the field shows, worked out once per change of what it depends on rather than once per
    /// mention in a render: the drive replayed, the drive in progress's plays and start, and the
    /// drive the chart marks, and the takeaway the game stands on (GamecastPanel.Handover.cs).
    /// Every input is a reference swapped whole or a value, so comparing them is the whole of the
    /// invalidation.
    /// </summary>
    private sealed record FieldFrame(
        object Drives, object Index, object Plays, Game? Game, GamecastHeader? Header, bool Chosen, int? Drive,
        GamecastDrive? Replay, IReadOnlyList<GamecastPlay> FieldPlays, int? FieldStart, int? FieldSequence,
        FieldTakeaway? Takeaway);

    private FieldFrame? _frame;

    private FieldFrame Frame
    {
        get
        {
            if (_frame is { } f
                && ReferenceEquals(f.Drives, _drives) && ReferenceEquals(f.Index, _byDrive)
                && ReferenceEquals(f.Plays, _plays) && ReferenceEquals(f.Game, _game) && ReferenceEquals(f.Header, _header)
                && f.Chosen == _fieldChosen && f.Drive == _fieldDrive)
                return f;

            var replay = ComputeReplayDrive();
            var (plays, start) = FieldDrive();
            var sequence = replay?.Sequence ?? (_game?.Status == GameStatus.Live ? CurrentDrive?.Sequence : null);

            return _frame = new FieldFrame(_drives, _byDrive, _plays, _game, _header, _fieldChosen, _fieldDrive,
                replay, plays, start, sequence, ComputeTakeaway(_frame?.Takeaway));
        }
    }

    /// <summary>The comparison's rows, rebuilt only when the plays, the drives or the box score move.</summary>
    private IReadOnlyList<ComparisonRow> _comparison = [];

    /// <summary>Whether the box score names a leader in any category; rebuilt with the comparison, when the box can have moved.</summary>
    private bool _hasLeaders;

    private void RebuildComparison()
    {
        _comparison = _header is null ? []
            : Shape.Kind == GamecastKind.Basketball ? CourtTelemetry.Compare(_header, _plays, _box)
            : GamecastTelemetry.Compare(_header, _drives, _plays, _box);
        _hasLeaders = GameLeadersModel.For(_box, _header?.SportKey).Count > 0;
    }

    // ---- The drive on the field ----------------------------------------------------------

    /// <summary>
    /// The drive the operator put on the field, from the log or the chart. Null with
    /// <see cref="_fieldChosen"/> false is the window's own choice: the drive in progress while
    /// the game is on, <see cref="FinalDrive"/> once it is over.
    /// </summary>
    private int? _fieldDrive;
    private bool _fieldChosen;

    /// <summary>The drive chosen for the field, while it is still among the drives read.</summary>
    private GamecastDrive? ChosenDrive
        => _fieldChosen && _fieldDrive is { } sequence ? _driveBySequence.GetValueOrDefault(sequence) : null;

    /// <summary>
    /// The drive the field replays, null while it follows the drive in progress: a live game's
    /// past drive the operator chose (choosing the drive in progress is following it), and for a
    /// final the chosen drive or else <see cref="FinalDrive"/>. A game not started replays nothing.
    /// Read through <see cref="Frame"/>, which works it out once per change.
    /// </summary>
    private GamecastDrive? ComputeReplayDrive() => _game?.Status switch
    {
        // Reviewing: whichever drive the cursor is in, the one in progress included once a play
        // of it is pinned (GamecastPanel.Cursor.cs). Choosing that drive whole is still following it.
        GameStatus.Live => ChosenDrive,
        GameStatus.Final => ChosenDrive ?? FinalDrive(),
        _ => null
    };

    /// <summary>
    /// What a final opens the field on: the last drive that scored, the moment a game is usually
    /// remembered by, else the last drive with a play held. None for a game with no drives.
    /// </summary>
    private GamecastDrive? FinalDrive()
        => _drives.LastOrDefault(d => d.IsScore) ?? _drives.LastOrDefault(d => _byDrive.ContainsKey(d.Sequence));

    /// <summary>The drive on the field, for the chart's selection: the replayed one, else the one in progress.</summary>
    private int? FieldSequence => Frame.FieldSequence;

    /// <summary>
    /// One drive chosen, from the chart or the log: it opens in the log and goes on the field.
    /// The drive in progress, chosen while the game is on, is the field following it, so "Back to
    /// live" does not offer to return to where the field already is; once a score has closed it
    /// and the field is cleared, it is chosen as any finished drive is.
    /// </summary>
    private void SelectDrive(int sequence)
    {
        Replay.Pause();
        if (Unspoiled)
        {
            OpenDriveAt(sequence);
            return;
        }

        NotePin();
        _chosenPlay = null;
        _driveFold.Choose(sequence);

        var following = _game?.Status == GameStatus.Live && CurrentDrive is { } current
                        && sequence == current.Sequence && ClosingPlay(current) is null;
        _fieldChosen = !following;
        _fieldDrive = following ? null : sequence;
    }

    /// <summary>Back to the drive in progress: the field follows it again, and the log opens it again.</summary>
    private void FollowLiveDrive()
    {
        // Watched unspoiled there is no game to go back to that does not show how it ended.
        if (Unspoiled)
            return;

        Replay.Stop();
        ResetCursor();
    }

    /// <summary>The cursor on nothing: the field on its own drive, the log as it opens.</summary>
    private void ResetCursor()
    {
        _chosenPlay = null;
        _fieldChosen = false;
        _fieldDrive = null;
        _driveFold.Reset();
    }

    // ---- A play on the field and its row in the log -----------------------------------------

    /// <summary>The play pointed at, on the field or in the log: one for the window, shared by the two.</summary>
    private readonly PlayPointer _pointer = new();

    /// <summary>The play last pressed on the field, by <see cref="GamecastPlay.Sequence"/>: its row in the log is marked.</summary>
    private long? _chosenPlay;

    /// <summary>
    /// A play pressed on the field, the court or the game flow: its row is marked, the side card
    /// swaps to the play by play on its Plays tab, and its drive opens in the log when it is not
    /// already open, so the row is there to be brought into view (the field scrolls to it once this
    /// render lands). The field already shows the drive, so nothing else moves; an enlarged card is
    /// left enlarged, since the operator is looking at it.
    /// </summary>
    private void ChoosePlay(long sequence)
    {
        Replay.Pause();

        // The cursor goes to the play (GamecastPanel.Cursor.cs): its drive is on the field.
        PinPlay(sequence);
        _view = View.Plays;

        // A bet being made is not pulled from under the operator by a play pressed on the field:
        // the play is pinned and marked, and the log shows it when they turn back to it.
        if (_chosenReading != Sections.Wager)
            _chosenReading = Sections.Plays;

        if (_everyPlay || _plays.FirstOrDefault(p => p.Sequence == sequence) is not { } play)
            return;

        OpenGroupOf(play);
    }

    /// <summary>
    /// The play's group in the log opens, if it is not already the one open: its period in
    /// basketball, whose log is grouped by period, else its drive.
    /// </summary>
    private void OpenGroupOf(GamecastPlay play)
    {
        if (Shape.HasDrives)
            _driveFold.OpenTo(DriveKeyOf(play), CurrentDrive?.Sequence);
        else
            OpenPeriodOf(play);
    }

    /// <summary>True when the drive was the home side's, false for the away side's, null for neither.</summary>
    private bool? SideOf(GamecastDrive drive)
        => drive.TeamId is not { } id || _header is null ? null
            : id == _header.Home.Id ? true
            : id == _header.Away.Id ? false
            : null;

    /// <summary>A drive's plays held, in sequence order, from the index; never changed in place.</summary>
    private IReadOnlyList<GamecastPlay> PlaysOf(int drive)
        => _byDrive.TryGetValue(drive, out var plays) ? plays : [];

    /// <summary>The abbreviation of the side whose drive it is; the drive's own where the side is not known.</summary>
    private string? DriveSide(GamecastDrive drive) => SideOf(drive) switch
    {
        true => _header?.Home.Abbrev,
        false => _header?.Away.Abbrev,
        null => drive.TeamAbbrev,
    };

    /// <summary>A replayed drive in words, as its log row says it: "Field: PHI drive, 7 plays, 62 yds, 3:48, TD".</summary>
    private string ReplayLabel(GamecastDrive drive)
    {
        var side = DriveSide(drive);
        var line = DriveLine(drive).Replace(" · ", ", ", StringComparison.Ordinal);
        return string.IsNullOrWhiteSpace(side) ? $"Field: drive, {line}" : $"Field: {side} drive, {line}";
    }

    private Task OpenPlayer((int PlayerId, string Name) player)
    {
        Manager.OpenPlayer(player.PlayerId, player.Name, WindowId);
        return Task.CompletedTask;
    }

    /// <summary>
    /// The drive the operator opened; until they open one, the drive in progress. Every move of the
    /// field's cursor writes it too (<see cref="PinPlay"/>, <see cref="StepDrive"/>,
    /// <see cref="SelectDrive"/>, <see cref="FollowLiveDrive"/>), so the log opens on what the field shows.
    /// </summary>
    private readonly GamecastFold _driveFold = new();

    private int? OpenDrive => _driveFold.Open(CurrentDrive?.Sequence);

    /// <summary>
    /// One drive open at a time, as one row is everywhere on the desk; opening one is choosing it
    /// for the field as well (<see cref="SelectDrive"/>). Pressing the open one closes it: while
    /// the game is on the field goes back to the drive in progress, and once it is over the field
    /// keeps the drive, since there is nothing else for it to follow. "Other plays" is no drive,
    /// so it only opens and closes.
    /// </summary>
    private void ToggleDrive(int sequence)
    {
        // Watched unspoiled a line only folds: going to its drive would move the game on.
        if (sequence == OtherPlays || OpenDrive == sequence || Unspoiled)
        {
            _driveFold.Toggle(sequence, CurrentDrive?.Sequence);

            if (sequence != OtherPlays && _game?.Status == GameStatus.Live)
            {
                Replay.Stop();
                _chosenPlay = null;
                _fieldChosen = false;
                _fieldDrive = null;
            }

            return;
        }

        SelectDrive(sequence);
    }

    /// <summary>
    /// Every drive open at once, so the whole game reads top to bottom without a press per drive.
    /// While it is on a drive's line is a heading rather than a disclosure: there is nothing to fold.
    /// </summary>
    private bool _everyPlay;

    /// <summary>
    /// A game that is on reads newest first, the way it is followed; one that is over reads from
    /// the kickoff down, the way a league's own play-by-play page prints it.
    /// </summary>
    private bool NewestFirst => _game?.Status == GameStatus.Live;

    // ---- The sections --------------------------------------------------------------------

    /// <summary>Which of the play by play's tabs is on screen: one at a time, as the Game window's sections are.</summary>
    private enum View { Plays, Scoring, Probability }

    private View _view = View.Plays;

    /// <summary>
    /// The play by play's tabs this game has. Scoring and the probability wait for a play to draw
    /// from. A basketball game has no Scoring: every other play scores, so it would be most of the log
    /// again. The box score is a reading of its own ("box"), as the Game window's is a card.
    /// </summary>
    private IReadOnlyList<DeskTab<View>> Views() => Shape.HasScoring
        ?
        [
            new(View.Plays, "Plays"),
            new(View.Scoring, "Scoring", _plays.Count > 0),
            new(View.Probability, "Win probability", HasSeries)
        ]
        :
        [
            new(View.Plays, "Plays"),
            new(View.Probability, "Win probability", HasSeries)
        ];

    /// <summary>
    /// Where a drive ran, as a start and a length in hundredths of the field measured from the
    /// away side's goal line — the field's frame (FieldGeometry), with yard lines counted from the home goal
    /// (<see cref="Game.YardLine"/>). The drive in progress ends where the ball is. Null when
    /// either end is unknown; a drive that went nowhere still draws a mark two yards wide.
    /// </summary>
    public static (double From, double Length)? DriveSpan(GamecastDrive drive, int? ballOn)
    {
        var end = drive.EndYardLine ?? (drive.IsCurrent ? ballOn : null);
        return FieldGeometry.Span(drive.StartYardLine, end);
    }

    /// <summary>The score a drive left, away first as the title has it: "PHI 7–3 WSH". Null until a play of it carries one.</summary>
    private string? DriveTally(List<GamecastPlay> held)
    {
        if (_header is null)
            return null;

        for (var i = held.Count - 1; i >= 0; i--)
        {
            if (held[i] is { AwayScore: { } away, HomeScore: { } home })
                return $"{_header.Away.Abbrev} {away}–{home} {_header.Home.Abbrev}";
        }

        return null;
    }

    /// <summary>
    /// A drive closed to one line: "7 plays, 62 yds, 3:48 · Touchdown". Plays are the provider's
    /// offensive count (it leaves out penalties and kicks); a figure ESPN did not send is left out.
    /// </summary>
    public static string DriveLine(GamecastDrive drive)
    {
        var line = DriveFigures(drive) ?? "No plays yet";
        var result = drive.IsCurrent && string.IsNullOrWhiteSpace(drive.Result) ? "In progress" : drive.Result;

        return string.IsNullOrWhiteSpace(result) ? line : $"{line} · {result}";
    }

    /// <summary>
    /// A drive's figures without its result: "7 plays, 75 yds, 4:02" — the front of
    /// <see cref="DriveLine"/>, and a scoring row's second line, where the headline already says
    /// what the drive came to. Null when ESPN sent none of the three.
    /// </summary>
    public static string? DriveFigures(GamecastDrive drive)
    {
        var parts = new List<string>(3);

        if (drive.OffensivePlays is { } n)
            parts.Add(n == 1 ? "1 play" : $"{n} plays");
        if (drive.Yards is { } y)
            parts.Add($"{y} yds");
        if (!string.IsNullOrWhiteSpace(drive.TimeElapsed))
            parts.Add(drive.TimeElapsed!);

        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    private string TeamAbbrev(int? teamId)
        => teamId == _header?.Home.Id ? _header!.Home.Abbrev
            : teamId == _header?.Away.Id ? _header!.Away.Abbrev
            : string.Empty;
}
