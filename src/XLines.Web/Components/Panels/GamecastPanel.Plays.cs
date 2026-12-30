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

/// <summary>The plays held: a new one announced, reads merged by id, and the play↔drive indexes.</summary>
public partial class GamecastPanel
{
    // ---- A new play, announced -----------------------------------------------------------

    /// <summary>The polite live region's words: the newest play appended, said once. Empty until one lands.</summary>
    private string _announcement = string.Empty;

    /// <summary>The id of the play that has just landed, for the log's reduced-motion wash; null after a load.</summary>
    private long? _freshPlay;

    /// <summary>
    /// Every play the last append added to a live game — two plays can land in one read — so each
    /// row enters with the log's arrival mark, not only the newest. Emptied by a load.
    /// </summary>
    private IReadOnlySet<long> _arrived = NoneArrived;

    private static readonly IReadOnlySet<long> NoneArrived = new HashSet<long>();

    /// <summary>
    /// After an append that added a play to a live game: the newest of the plays not held before is
    /// announced and marked. A final whose plays arrive later (the backport) is a whole game, not a
    /// play that just happened, so it says nothing.
    /// </summary>
    private void Announce(IReadOnlyList<GamecastPlay> held)
    {
        if (_game?.Status != GameStatus.Live)
            return;

        var before = held.Select(p => p.Id).ToHashSet();
        var newest = _plays.LastOrDefault(p => !before.Contains(p.Id));
        if (newest is null)
            return;

        _freshPlay = newest.Id;
        _arrived = _plays.Where(p => !before.Contains(p.Id)).Select(p => p.Id).ToHashSet();
        _announcement = GamecastSports.ShapeOf(_game.Sport?.Key).Announcement(newest, _game);
    }

    /// <summary>
    /// A play in one sentence for the live region: its headline (else its sentence), then the down
    /// and the spot it left — the play's own, else the game's situation as the title words it.
    /// </summary>
    public static string Announcement(GamecastPlay play, Game game)
    {
        var what = (PlayHeadline.For(play) ?? play.Text ?? play.Type ?? "Play").Trim().TrimEnd('.');
        var then = play.End?.DownDistanceText is { Length: > 0 } dd ? dd.Trim() : PlayState.Situation(game);

        return string.IsNullOrWhiteSpace(then) ? $"{what}." : $"{what}. {then}";
    }

    /// <summary>
    /// The plays held with those read merged in by id: a play already held is replaced (its row
    /// keeps its key, so only its text changes, or it moves if its sequence did); one not held is
    /// added. The result is in sequence order and holds each id once, and each sequence once
    /// (<see cref="NewestOfEach"/>): a play ESPN withdrew stays stored beside the one that replaced it.
    /// </summary>
    public static List<GamecastPlay> Merge(IReadOnlyList<GamecastPlay> held, IEnumerable<GamecastPlay> read)
    {
        var byId = new Dictionary<long, GamecastPlay>(held.Count + 8);

        foreach (var play in held)
            byId[play.Id] = play;
        foreach (var play in read)
            byId[play.Id] = play;

        return NewestOfEach(byId.Values.OrderBy(p => p.Sequence).ThenBy(p => p.Id), p => p.Sequence);
    }

    /// <summary>
    /// The drives held with those read merged in by their row's id (a drive built without one, by
    /// its sequence): a drive the provider changed — its result, its flag, its number — replaces
    /// its old self, and a new one is added. In sequence order, each sequence once
    /// (<see cref="NewestOfEach"/>): drives are numbered by their place in the payload, so one ESPN
    /// dropped or re-issued stays stored under a number a newer drive now has. The spans are left as
    /// they come; <see cref="GamecastDrives.WithSpans(IReadOnlyList{GamecastDrive}, IEnumerable{GamecastPlay})"/> sets them.
    /// </summary>
    public static List<GamecastDrive> MergeDrives(IReadOnlyList<GamecastDrive> held, IEnumerable<GamecastDrive> read)
    {
        var byId = new Dictionary<long, GamecastDrive>(held.Count + 2);

        foreach (var drive in held)
            byId[DriveKey(drive)] = drive;
        foreach (var drive in read)
            byId[DriveKey(drive)] = drive;

        return NewestOfEach(byId.Values.OrderBy(d => d.Sequence).ThenBy(d => d.Id), d => d.Sequence);

        static long DriveKey(GamecastDrive d) => d.Id != 0 ? d.Id : -1L - d.Sequence;
    }

    /// <summary>
    /// The rows, in order of sequence then id, with one row to a sequence: the one with the highest
    /// id. Nothing stored keeps a sequence unique, and the writer never deletes, so a row ESPN no
    /// longer lists can share its number with the row that took its place, which was stored later.
    /// Everything downstream is keyed by sequence — the log's folds, the graphics' marks — and two
    /// siblings with one key end the render. The Vue desk keeps the same row (rows.js, newestOfEach).
    /// </summary>
    private static List<T> NewestOfEach<T>(IEnumerable<T> ordered, Func<T, long> sequence)
    {
        var kept = new List<T>();

        foreach (var row in ordered)
        {
            if (kept.Count > 0 && sequence(kept[^1]) == sequence(row))
                kept[^1] = row;
            else
                kept.Add(row);
        }

        return kept;
    }

    // ---- The indexes, built once a load or an append -------------------------------------

    /// <summary>The drive each play held is drawn under (<see cref="DriveOf"/>), by play id.</summary>
    private Dictionary<long, int> _driveOf = [];

    /// <summary>Each drive's plays held, in sequence order, keyed as <see cref="_driveOf"/> answers (<see cref="OtherPlays"/> included).</summary>
    private Dictionary<int, List<GamecastPlay>> _byDrive = [];

    /// <summary>The drives held, by sequence; each number once, the newest row's (<see cref="MergeDrives"/>).</summary>
    private Dictionary<int, GamecastDrive> _driveBySequence = [];

    /// <summary>
    /// Rebuilds the play→drive and drive→plays indexes from <see cref="_plays"/> and
    /// <see cref="_drives"/>: once whenever either is swapped (a load, an append), so a render
    /// looks a play's drive up rather than scanning the drives for it once per play.
    /// </summary>
    private void Reindex()
    {
        var bySequence = _drives.ToDictionary(d => d.Sequence);

        var driveOf = new Dictionary<long, int>(_plays.Count);
        var byDrive = new Dictionary<int, List<GamecastPlay>>();

        foreach (var play in _plays)
        {
            var drive = play.DriveSeq is { } seq && bySequence.ContainsKey(seq) ? seq : DriveOf(play, _drives);
            driveOf[play.Id] = drive;

            if (!byDrive.TryGetValue(drive, out var list))
                byDrive[drive] = list = [];
            list.Add(play);
        }

        (_driveBySequence, _driveOf, _byDrive) = (bySequence, driveOf, byDrive);
        ReindexPeriods();
        RebuildSwings();
        MeasureAll();
    }

    // ---- The plays that moved the game -----------------------------------------------------

    /// <summary>Every play's swing in the home side's win probability, in points, by play id: the field's labels and the log's.</summary>
    private IReadOnlyDictionary<long, double> _swings = new Dictionary<long, double>();

    /// <summary>Each drive's net swing for the side that had the ball, in points, by drive sequence: the drive chart's figure.</summary>
    private IReadOnlyDictionary<int, double> _driveSwings = new Dictionary<int, double>();

    /// <summary>Where each drive earned its first downs, yard lines on the home-goal frame, by drive sequence: the drive chart's ticks.</summary>
    private IReadOnlyDictionary<int, IReadOnlyList<int>> _driveDowns = new Dictionary<int, IReadOnlyList<int>>();

    /// <summary>
    /// The swings and the first-down spots, measured once a load or an append (with the indexes)
    /// over the plays held, so neither the field, the log nor the chart measures them per render.
    /// </summary>
    private void RebuildSwings()
    {
        _swings = GamecastTelemetry.WinSwings(_plays);

        if (_header is null)
        {
            _driveSwings = new Dictionary<int, double>();
            _driveDowns = new Dictionary<int, IReadOnlyList<int>>();
            return;
        }

        _driveSwings = GamecastTelemetry.DriveSwings(_plays, _drives, _header.Home.Id);

        var downs = new Dictionary<int, IReadOnlyList<int>>();
        foreach (var drive in _drives)
        {
            if (SideOf(drive) is { } home && _byDrive.TryGetValue(drive.Sequence, out var plays)
                && GamecastTelemetry.FirstDownSpots(plays, home) is { Count: > 0 } spots)
                downs.TryAdd(drive.Sequence, spots);
        }

        _driveDowns = downs;
    }

    /// <summary>The drive a play held is drawn under, from the index.</summary>
    private int DriveKeyOf(GamecastPlay play) => _driveOf.TryGetValue(play.Id, out var drive) ? drive : DriveOf(play, _drives);

    // ---- The drive log -------------------------------------------------------------------

    /// <summary>The drive in progress: the one ESPN marks current, else the last one there is.</summary>
    private GamecastDrive? CurrentDrive => CurrentOf(_drives);

    private GamecastDrive? CurrentOf(IReadOnlyList<GamecastDrive> drives)
        => drives.LastOrDefault(d => d.IsCurrent) ?? (_game?.Status == GameStatus.Live ? drives.LastOrDefault() : null);

    /// <summary>The disclosure key of the plays no drive holds; no drive is numbered this.</summary>
    private const int OtherPlays = int.MinValue;

    /// <summary>
    /// The drive a play is drawn under: the one ESPN filed it with, else the drive whose sequence
    /// range holds it (a timeout or a two-minute warning between two of the drive's snaps), else
    /// <see cref="OtherPlays"/>. A play is never left undrawn for want of a drive — nor for a
    /// drive number the drives read does not hold yet.
    /// </summary>
    private static int DriveOf(GamecastPlay play, IReadOnlyList<GamecastDrive> drives)
    {
        if (play.DriveSeq is { } drive && drives.Any(d => d.Sequence == drive))
            return drive;

        foreach (var d in drives)
        {
            if (d.FirstSequence is { } first && d.LastSequence is { } last && first <= play.Sequence && play.Sequence <= last)
                return d.Sequence;
        }

        return OtherPlays;
    }

    private static DateTimeOffset? Later(DateTimeOffset? a, DateTimeOffset? b)
        => a is null ? b : b is null ? a : a > b ? a : b;
}
