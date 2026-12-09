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

        if (drive.TeamId is { } owner && _header?.PossessionTeamId is { } holder && owner != holder)
            return ([], null);

        return (PlaysOf(drive.Sequence), drive.StartYardLine);
    }

    /// <summary>
    /// What the field shows, worked out once per change of what it depends on rather than once per
    /// mention in a render: the drive replayed, the drive in progress's plays and start, and the
    /// drive the chart marks. Every input is a reference swapped whole or a value, so comparing
    /// them is the whole of the invalidation.
    /// </summary>
    private sealed record FieldFrame(
        object Drives, object Index, Game? Game, GamecastHeader? Header, bool Chosen, int? Drive,
        GamecastDrive? Replay, IReadOnlyList<GamecastPlay> FieldPlays, int? FieldStart, int? FieldSequence);

    private FieldFrame? _frame;

    private FieldFrame Frame
    {
        get
        {
            if (_frame is { } f
                && ReferenceEquals(f.Drives, _drives) && ReferenceEquals(f.Index, _byDrive)
                && ReferenceEquals(f.Game, _game) && ReferenceEquals(f.Header, _header)
                && f.Chosen == _fieldChosen && f.Drive == _fieldDrive)
                return f;

            var replay = ComputeReplayDrive();
            var (plays, start) = FieldDrive();
            var sequence = replay?.Sequence ?? (_game?.Status == GameStatus.Live ? CurrentDrive?.Sequence : null);

            return _frame = new FieldFrame(_drives, _byDrive, _game, _header, _fieldChosen, _fieldDrive,
                replay, plays, start, sequence);
        }
    }

    /// <summary>The comparison's rows, rebuilt only when the plays, the drives or the box score move.</summary>
    private IReadOnlyList<ComparisonRow> _comparison = [];

    /// <summary>Whether the box score names a leader in any category; rebuilt with the comparison, when the box can have moved.</summary>
    private bool _hasLeaders;

    private void RebuildComparison()
    {
        _comparison = _header is null ? []
            : Basketball ? CourtTelemetry.Compare(_header, _plays, _box)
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
        GameStatus.Live => ChosenDrive is { } chosen && chosen.Sequence != CurrentDrive?.Sequence ? chosen : null,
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
    /// The drive in progress, chosen while the game is on, is the field following it, so the
    /// "Live drive" key does not offer to return to where the field already is.
    /// </summary>
    private void SelectDrive(int sequence)
    {
        _chosenPlay = null;
        _driveChosen = true;
        _openDrive = sequence;

        var following = _game?.Status == GameStatus.Live && sequence == CurrentDrive?.Sequence;
        _fieldChosen = !following;
        _fieldDrive = following ? null : sequence;
    }

    /// <summary>Back to the drive in progress: the field follows it again, and the log opens it again.</summary>
    private void FollowLiveDrive()
    {
        _chosenPlay = null;
        _fieldChosen = false;
        _fieldDrive = null;
        _driveChosen = false;
        _openDrive = null;
    }

    // ---- A play on the field and its row in the log -----------------------------------------

    /// <summary>The play pointed at, on the field or in the log: one for the window, shared by the two.</summary>
    private readonly PlayPointer _pointer = new();

    /// <summary>The play last pressed on the field, by <see cref="GamecastPlay.Sequence"/>: its row in the log is marked.</summary>
    private long? _chosenPlay;

    /// <summary>
    /// A play pressed on the field: its row is marked, the Plays tab comes up, and its drive opens
    /// in the log when it is not already open, so the row is there to be brought into view (the
    /// field scrolls to it once this render lands). The field already shows the drive, so nothing
    /// else moves.
    /// </summary>
    private void ChoosePlay(long sequence)
    {
        _chosenPlay = sequence;
        _view = View.Plays;

        if (_everyPlay || _plays.FirstOrDefault(p => p.Sequence == sequence) is not { } play)
            return;

        // Basketball's log is grouped by period, not drive: the play's period opens.
        if (Basketball)
        {
            OpenPeriodOf(play);
            return;
        }

        var drive = DriveKeyOf(play);
        if (OpenDrive != drive)
        {
            _driveChosen = true;
            _openDrive = drive;
        }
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

    /// <summary>A replayed drive in words, as its log row says it: "Field: PHI drive, 7 plays, 62 yds, 3:48, TD".</summary>
    private string ReplayLabel(GamecastDrive drive)
    {
        var side = SideOf(drive) switch
        {
            true => _header!.Home.Abbrev,
            false => _header!.Away.Abbrev,
            null => drive.TeamAbbrev
        };

        var line = DriveLine(drive).Replace(" · ", ", ", StringComparison.Ordinal);
        return string.IsNullOrWhiteSpace(side) ? $"Field: drive, {line}" : $"Field: {side} drive, {line}";
    }

    private Task OpenPlayer((int PlayerId, string Name) player)
    {
        Manager.OpenPlayer(player.PlayerId, player.Name, WindowId);
        return Task.CompletedTask;
    }

    /// <summary>The drive the operator opened; until they open one, the drive in progress.</summary>
    private int? _openDrive;
    private bool _driveChosen;

    private int? OpenDrive => _driveChosen ? _openDrive : CurrentDrive?.Sequence;

    /// <summary>
    /// One drive open at a time, as one row is everywhere on the desk; opening one is choosing it
    /// for the field as well (<see cref="SelectDrive"/>). Pressing the open one closes it: while
    /// the game is on the field goes back to the drive in progress, and once it is over the field
    /// keeps the drive, since there is nothing else for it to follow. "Other plays" is no drive,
    /// so it only opens and closes.
    /// </summary>
    private void ToggleDrive(int sequence)
    {
        var open = OpenDrive;

        if (sequence == OtherPlays || open == sequence)
        {
            _driveChosen = true;
            _openDrive = open == sequence ? null : sequence;

            if (sequence != OtherPlays && _game?.Status == GameStatus.Live)
            {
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

    /// <summary>Which reading is on screen: one at a time, as the Game window's sections are.</summary>
    private enum View { Plays, Scoring, Probability, Box }

    private View _view = View.Plays;

    /// <summary>
    /// The sections this game has. Scoring and the probability wait for a play to draw from. A
    /// basketball game has no Scoring: every other play scores, so it would be most of the log again.
    /// </summary>
    private IReadOnlyList<DeskTab<View>> Views() => Basketball
        ?
        [
            new(View.Plays, "Plays"),
            new(View.Probability, "Win probability", _series.Count > 0),
            new(View.Box, "Box score")
        ]
        :
        [
            new(View.Plays, "Plays"),
            new(View.Scoring, "Scoring", _plays.Count > 0),
            new(View.Probability, "Win probability", _series.Count > 0),
            new(View.Box, "Box score")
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
