using XLines.Core.Entities;
using XLines.Data.CrossReference;
using XLines.Data.Gamecast;
using XLines.Desk.Windowing;
using XLines.Web.Components.Snippets;

namespace XLines.Web.Components.Panels;

/// <summary>
/// A final watched unspoiled (<see cref="UnspoiledGame"/>). The whole game is put aside
/// (<see cref="_whole"/>) and the window's own header, plays and drives are cut to the play stood on, so
/// the score, the log, the charts, the stats, the ticker, the window's status and every name read out are
/// all handed that game and none has anything to hide. Only what walks the game reads the whole: the
/// steps, the timeline and the replay. What cannot be cut (the box score, today's injuries, the wager
/// form's score) waits behind "Show the final".
/// </summary>
public partial class GamecastPanel
{
    /// <summary>The game as it is held in full, with its indexes, while the window's own fields hold it cut.</summary>
    private sealed class WholeGame(GamecastHeader header)
    {
        public GamecastHeader Header { get; set; } = header;
        public GameBoxScore? Box { get; set; }
        public List<GamecastPlay> Plays { get; init; } = [];
        public IReadOnlyList<GamecastDrive> Drives { get; init; } = [];
        public Dictionary<long, int> DriveOf { get; init; } = [];
        public Dictionary<int, List<GamecastPlay>> ByDrive { get; init; } = [];
        public Dictionary<int, GamecastDrive> DriveBySequence { get; init; } = [];
        public List<GamecastPlay> Steppable { get; init; } = [];
        public List<GamecastDrive> SteppableDrives { get; init; } = [];
    }

    private WholeGame? _whole;

    private bool Unspoiled => _whole is not null;

    private GamecastHeader? WholeHeader => _whole?.Header ?? _header;

    private List<GamecastPlay> WholePlays => _whole?.Plays ?? _plays;

    private Dictionary<int, GamecastDrive> WholeDrives => _whole?.DriveBySequence ?? _driveBySequence;

    private int WholeDriveOf(GamecastPlay play)
        => _whole is { } whole ? whole.DriveOf.GetValueOrDefault(play.Id, OtherPlays) : DriveKeyOf(play);

    private IReadOnlyList<GamecastPlay> WholePlaysOf(int drive)
        => _whole is { } whole ? whole.ByDrive.TryGetValue(drive, out var plays) ? plays : [] : PlaysOf(drive);

    /// <summary>The last play there is to know of: the one stood on, unspoiled, else no last.</summary>
    private long Until => Unspoiled ? _chosenPlay ?? FirstPlay ?? long.MinValue : long.MaxValue;

    /// <summary>Whether this load is of a game to be watched unspoiled: asked for so, or already.</summary>
    private bool OpensUnspoiled(GamecastHeader? header)
        => header is { Status: GameStatus.Final } && GamecastSports.Covers(header.SportKey)
           && (_whole?.Header.GameId == header.GameId || Cue.Waiting(GameId) is { Unspoiled: true });

    /// <summary>The window's fields, which hold the whole game now, put aside; the caller cuts them.</summary>
    private void PutAside(GamecastHeader header)
    {
        _whole = null;
        _whole = new WholeGame(header)
        {
            Box = _box,
            Plays = _plays,
            Drives = _drives,
            DriveOf = _driveOf,
            ByDrive = _byDrive,
            DriveBySequence = _driveBySequence,
            Steppable = Steppable(),
            SteppableDrives = SteppableDrives(),
        };
    }

    /// <summary>The window's own header, plays and drives as they stood at the cursor.</summary>
    private void Cut()
    {
        if (_whole is not { } whole)
            return;

        var held = _playsOf == GameId;
        (_plays, _drives) = held
            ? UnspoiledGame.Until(whole.Plays, whole.Drives, whole.DriveOf, _chosenPlay ?? FirstPlay)
            : ([], []);
        _box = null;
        Reindex();
        SetHeader(whole.Header);
        RebuildComparison();
    }

    /// <summary>Turns a final to its first play with nothing later shown. Nothing for any other game, or one already so.</summary>
    private void HideEnding()
    {
        if (Unspoiled || _game?.Status != GameStatus.Final || _header is not { } header)
            return;

        Replay.Stop();
        PutAside(header);
        ResetCursor();
        if (FirstPlay is { } first)
            PinPlay(first);
        else
            Cut();
    }

    /// <summary>The game as it ended: out of watching unspoiled, or, on a final, off the play stood on.</summary>
    private void ShowFinal()
    {
        Replay.Stop();
        if (_whole is not { } whole)
        {
            ResetCursor();
            return;
        }

        _whole = null;
        (_plays, _drives, _box) = (whole.Plays, whole.Drives, whole.Box);
        ResetCursor();
        Reindex();
        SetHeader(whole.Header);
        RebuildComparison();
        ReportStanding();
    }

    private void WatchUnspoiled(bool on)
    {
        if (on)
            HideEnding();
        else
            ShowFinal();
        ReportStanding();
    }

    /// <summary>Rows written since, for a game watched unspoiled: merged into the whole of it, and cut again.</summary>
    private void MergeAside(WholeGame whole, GamecastRows changes)
    {
        if (changes.Plays.Count == 0 && changes.Drives.Count == 0)
            return;

        _plays = Merge(whole.Plays, changes.Plays);
        _drives = GamecastDrives.WithSpans(MergeDrives(whole.Drives, changes.Drives), _plays);
        _box = whole.Box;
        Reindex();
        PutAside(whole.Header);
        Cut();
    }

    /// <summary>A drive chosen in a game watched unspoiled: at its last play where that has been seen, else at its first.</summary>
    private void OpenDriveAt(int drive)
    {
        var plays = WholePlaysOf(drive).Where(GamecastTelemetry.Draws).ToList();
        if (plays.Count == 0)
            return;

        var over = plays[^1].Sequence <= Until;
        PinPlay((over ? plays[^1] : plays[0]).Sequence);
    }

    // ---- What the window says of itself --------------------------------------------------------

    /// <summary>The window's status on its tab and in its bar: the score as of the play stood on while unspoiled.</summary>
    private string Standing()
    {
        if (_whole is null || _header is not { } header)
            return Pulse(_game!);

        if (AsOf is not { } asOf)
            return _playsOf == GameId ? NothingToWatch : "Unspoiled";

        return asOf is { Home: { } home, Away: { } away }
            ? $"{asOf.Words} · {header.Away.Abbrev} {away}–{home} {header.Home.Abbrev}"
            : asOf.Words;
    }

    private const string NothingToWatch = "No plays to watch";

    private void ReportStanding()
    {
        if (_game is not null && !Failed)
            Report(PulseState.Healthy, Standing());
    }

    // ---- What waits for the end ----------------------------------------------------------------

    /// <summary>Why a reading waits while the game is watched unspoiled; null for one that is shown.</summary>
    private string? HeldBack(string reading) => !Unspoiled ? null : reading switch
    {
        Sections.Box => "The box score is the whole game's, so it shows how the game ended.",
        Sections.Injuries => "The injury report is today's, so it can name what happened later in this game.",
        Sections.Wager => "The wager form shows the final score beside the two teams.",
        _ => null,
    };
}
