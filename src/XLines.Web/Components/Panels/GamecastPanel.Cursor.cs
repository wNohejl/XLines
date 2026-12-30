using XLines.Core.Entities;
using XLines.Data.Gamecast;
using XLines.Web.Components.Snippets;

namespace XLines.Web.Components.Panels;

/// <summary>
/// The window's play cursor (2026-12-13): one answer to "which play am I looking at", where the
/// ticker, the field's stepper and the log each used to hold their own.
///
/// <para>
/// Two modes. <b>Live</b>: nothing is pinned and the field follows the newest play. <b>Reviewing</b>:
/// the cursor is pinned to a play (<see cref="_chosenPlay"/>) and its drive is on the field
/// (<see cref="_fieldDrive"/>), whichever drive that is, the one in progress included; the field
/// steps to the play, the log marks its row and the ticker its cell. The field card's bar says the
/// mode, and while reviewing offers the way back with a count of what has landed since.
/// </para>
///
/// <para>
/// Every way of moving is the same move. A play pressed in the ticker, on the field or in the
/// scrubber, Previous and Next under the field, the field's own arrows and its playing back all
/// come to <see cref="PinPlay"/>; Previous and Next walk the game's plays in order across drives
/// (<see cref="StepPlay"/>), and stepping past the newest play of a live game is going back to live.
/// A final has no live: it opens reviewing its last scoring drive, as before.
/// </para>
/// </summary>
public partial class GamecastPanel
{
    /// <summary>How many plays were held when the cursor was pinned, for "Back to live · 2 new".</summary>
    private int _pinnedAt;

    /// <summary>Whether a live game's view is on a pinned play or drive rather than following the game.</summary>
    private bool Reviewing => _game?.Status == GameStatus.Live && ViewPinned;

    /// <summary>
    /// Whether the view is pinned, whatever the game's state: the field while it replays a drive,
    /// the court while the play chosen is a shot it places.
    /// </summary>
    /// <remarks>
    /// Basketball has no drive to put on a field: its court pins a shot it places itself
    /// (CourtGraphic.Chosen). A rebound or a free throw chosen in the log marks its row and leaves
    /// the court following the game, so the bar goes on saying Live.
    /// </remarks>
    private bool ViewPinned => Shape.HasDrives ? Frame.Replay is not null : _chosenPlay is { } chosen && PlacedShot(chosen);

    /// <summary>The plays that have landed since the cursor was pinned.</summary>
    private int NewSincePinned => Reviewing ? Math.Max(0, _plays.Count - _pinnedAt) : 0;

    /// <summary>
    /// Notes how many plays are held as a live game goes from following to reviewing, so "Back to
    /// live · 2 new" counts from there. Called before every move that can pin the field
    /// (<see cref="PinPlay"/>, <see cref="StepDrive"/>, <see cref="SelectDrive"/>); a move made while
    /// already reviewing keeps the first count.
    /// </summary>
    private void NotePin()
    {
        if (!Reviewing)
            _pinnedAt = _plays.Count;
    }

    /// <summary>
    /// Whether a live game's field, following the game, draws no play of the drive in progress:
    /// cleared after its own last play closed it (GamecastPanel.DriveEnd.cs), or a drive opened by
    /// a kickoff with no snap yet. The cursor then stands just past the plays and drives held, so
    /// Previous is the play that ended the drive before and Prev drive is that drive.
    /// </summary>
    private bool FollowingNothing()
    {
        if (_game?.Status != GameStatus.Live || Reviewing)
            return false;

        var frame = Frame;
        return FinishedDrive(frame, Now) is not null || !frame.FieldPlays.Any(GamecastTelemetry.Draws);
    }

    /// <summary>The game's plays the field can draw, under a drive that is held, in order: what Previous and Next walk.</summary>
    private List<GamecastPlay> Steppable()
    {
        // Every render asks (the transport's keys), and a step asks again: the list is built once
        // per index of plays by drive, which every change to the plays or the drives replaces.
        if (_whole is { } whole)
            return whole.Steppable;
        if (_steppable is { } kept && ReferenceEquals(_steppableOf, _byDrive))
            return kept;

        var plays = new List<GamecastPlay>();
        foreach (var play in _plays)
        {
            if (GamecastTelemetry.Draws(play) && _driveBySequence.ContainsKey(DriveKeyOf(play)))
                plays.Add(play);
        }

        _steppableDrives = null;
        _steppableOf = _byDrive;
        return _steppable = plays;
    }

    private object? _steppableOf;
    private List<GamecastPlay>? _steppable;
    private List<GamecastDrive>? _steppableDrives;

    /// <summary>
    /// The cursor pinned to a play: its drive goes on the field and opens in the log, and the play
    /// is the one marked. Nothing else moves — the side card keeps its reading (pressing a play,
    /// <see cref="ChoosePlay"/>, is what swaps it to the log). A play of no held drive only marks.
    /// </summary>
    /// <remarks>
    /// The court pins a shot itself (CourtGraphic's Chosen), so in basketball every play pinned is
    /// noted and nothing more is done; on the field a play with a drive to put there is noted and its
    /// drive pinned (<see cref="PinDrive"/>), and one of no held drive only marks, leaving the count.
    /// The count is noted before the play is chosen, since choosing it is what can start reviewing.
    /// </remarks>
    private void PinPlay(long sequence)
    {
        var drive = Shape.HasDrives ? HeldDriveOf(sequence) : null;
        if (!Shape.HasDrives || drive is not null)
            NotePin();

        _chosenPlay = sequence;

        // Watched unspoiled the game is cut to the play, and the play, drawn for the first time, flies.
        if (Unspoiled)
        {
            _take++;
            Cut();
        }

        if (drive is { } held)
            PinDrive(held);
        if (Unspoiled)
            ReportStanding();
    }

    /// <summary>The drive the field would put a play on: its drive, when the window holds it; null for a play it does not hold or a drive it does not.</summary>
    private int? HeldDriveOf(long sequence)
        => WholePlays.FirstOrDefault(p => p.Sequence == sequence) is { } play && WholeDriveOf(play) is var drive
           && WholeDrives.ContainsKey(drive)
            ? drive
            : null;

    /// <summary>A pinned play's drive goes on the field and opens in the log.</summary>
    private void PinDrive(int drive)
    {
        _fieldChosen = true;
        _fieldDrive = drive;
        _driveFold.Choose(drive);
    }

    /// <summary>Where the cursor is among <paramref name="plays"/>: the pinned play, else the last play of the drive on the field, else the newest.</summary>
    private int CursorIn(List<GamecastPlay> plays)
    {
        if (FollowingNothing())
            return plays.Count;

        if (_chosenPlay is { } chosen)
        {
            var at = Unspoiled ? plays.FindLastIndex(p => p.Sequence <= chosen) : plays.FindIndex(p => p.Sequence == chosen);
            if (at >= 0)
                return at;
        }

        if (Frame.Replay is { } replay)
        {
            var at = plays.FindLastIndex(p => DriveKeyOf(p) == replay.Sequence);
            if (at >= 0)
                return at;
        }

        return plays.Count - 1;
    }

    /// <summary>
    /// Previous (-1) and Next (+1): the cursor moves one play through the game, across drives.
    /// Past the newest play of a live game is back to live; before the first, nothing.
    /// </summary>
    private void StepPlay(int delta)
    {
        Replay.Pause();

        var plays = Steppable();
        if (plays.Count == 0)
            return;

        var to = CursorIn(plays) + delta;
        if (to < 0)
            return;

        if (to >= plays.Count)
        {
            if (_game?.Status == GameStatus.Live)
                FollowLiveDrive();
            return;
        }

        PinPlay(plays[to].Sequence);
    }

    /// <summary>The drives that hold a play the field draws, in order: what the drive keys walk.</summary>
    private List<GamecastDrive> SteppableDrives()
    {
        if (_whole is { } whole)
            return whole.SteppableDrives;

        Steppable();
        return _steppableDrives ??= _drives.Where(d => PlaysOf(d.Sequence).Any(GamecastTelemetry.Draws)).ToList();
    }

    /// <summary>
    /// The drive before (-1) or after (+1) the one on the field, shown whole. Onto the drive in
    /// progress of a live game is back to live; past the last drive there is nothing, live or not
    /// (owner, 2026-12-20: on the game's first drive Next drive led nowhere and was a key all the
    /// same) — "Back to live" in the card's bar is the way back from there.
    /// </summary>
    private void StepDrive(int delta)
    {
        Replay.Pause();

        var drives = SteppableDrives();
        if (drives.Count == 0)
            return;

        var at = DriveIn(drives);
        var to = at + delta;
        if (to < 0 || to >= drives.Count)
            return;

        if (Unspoiled)
        {
            OpenDriveAt(drives[to].Sequence);
            return;
        }

        // Onto the drive in progress shown whole (still open, not one its own last play has
        // closed) is following the game.
        if (InProgress(drives[to]))
        {
            FollowLiveDrive();
            return;
        }

        NotePin();
        _chosenPlay = null;
        _driveFold.Choose(drives[to].Sequence);
        _fieldChosen = true;
        _fieldDrive = drives[to].Sequence;
    }

    /// <summary>
    /// Whether a drive is the one a live game is on: the drive ESPN calls current, with no result,
    /// not closed by its own last play and not one the header has taken the ball from. A drive that
    /// has ended is an earlier drive from then on, though the next has no play yet.
    /// </summary>
    private bool InProgress(GamecastDrive drive)
        => _game?.Status == GameStatus.Live && drive.Sequence == CurrentDrive?.Sequence
           && string.IsNullOrWhiteSpace(drive.Result) && ClosingPlay(drive) is null
           && PassedDrive()?.Drive.Sequence != drive.Sequence;

    /// <summary>Where the field stands among <paramref name="drives"/>: the drive on it, else just past them while it draws nothing.</summary>
    private int DriveIn(List<GamecastDrive> drives)
    {
        if (FollowingNothing())
            return drives.Count;

        var on = FieldSequence;
        var at = drives.FindIndex(d => d.Sequence == on);
        return at < 0 ? drives.Count - 1 : at;
    }

    /// <summary>
    /// Which of the transport's four moves have somewhere to go, and whether Next or Next drive
    /// leaves for live. Next drive goes only to a drive that is there: on the last one held it is
    /// greyed, the game on or not.
    /// </summary>
    private FieldSteps StepsNow()
    {
        var plays = Steppable();
        var live = _game?.Status == GameStatus.Live;
        if (plays.Count == 0)
            return default;

        var at = CursorIn(plays);
        var drives = SteppableDrives();
        var drive = DriveIn(drives);

        var following = live && !Reviewing;
        return new FieldSteps(
            Back: at > 0,
            Next: !following && (at < plays.Count - 1 || live),
            DriveBack: drive > 0,
            DriveNext: !following && drive < drives.Count - 1,
            NextIsLive: live && !following && at >= plays.Count - 1,
            DriveNextIsLive: !following && drive < drives.Count - 1 && InProgress(drives[drive + 1]));
    }

    /// <summary>Whether Replay on a cleared field has a play to put back: the last drawable play, under a drive of a side.</summary>
    private bool CanReplayLast()
        => LastDrawnPlay() is { } play && _driveBySequence.TryGetValue(DriveKeyOf(play), out var drive) && SideOf(drive) is not null;

    /// <summary>"Q3 4:13", when the pinned play was; null when no play is pinned or it has no time.</summary>
    private string? PinnedWhen()
        => _chosenPlay is { } chosen && _plays.FirstOrDefault(p => p.Sequence == chosen) is { } play
           && PlayLog.When(_header?.SportKey, play) is { Length: > 0 } when
            ? when
            : null;
}
