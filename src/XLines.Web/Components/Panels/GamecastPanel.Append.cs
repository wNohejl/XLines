using XLines.Data.Gamecast;
using XLines.Web.Components.Snippets;

namespace XLines.Web.Components.Panels;

/// <summary>
/// An append applied where it lands (review 2026-12-09 §2.2). A live game's read brings a play or
/// two after the last held, and a few held plays read again by the overlap; nothing earlier moves.
/// Re-sorting the game's plays, re-grouping them by drive and by quarter and re-measuring every
/// swing for that would be most of a render's work, every play. So such an append extends what it
/// touched: the plays list, the open drive's list and the current quarter's, those drives' spans,
/// swings and first downs, and the swings of the plays it added — each a new list or map swapped in,
/// never one changed in place, so a graphic stamped with an untouched list does not redraw. Any read
/// that changes what is already laid out — a play inserted or renumbered below the tail, a play
/// moved between drives or quarters, a probability rewritten, a drive renumbered, a play filed under
/// no drive — is laid out again from the start (<see cref="Reindex"/>), as a load is.
/// </summary>
public partial class GamecastPanel
{
    /// <summary>Whether every play held is filed under a drive held (or no drive is held at all): the incremental path's ground.</summary>
    private bool _filed = true;

    /// <summary>The last probability reading held, in play order: what the next play's swing is measured from.</summary>
    private double? _lastWin;

    /// <summary>The newest stamp among the plays held (wallclock or modified): the title's freshness and the quiet test.</summary>
    private DateTimeOffset? _newest;

    // Which series the plays hold, so the Win probability tab is offered without building the chart.
    private bool _anyWin, _anyCover, _anyOver;

    /// <summary>
    /// The plays and drives read merged into those held: in place of the whole when the read only
    /// added plays after the last (<see cref="TryExtend"/>), else laid out again.
    /// </summary>
    private void Apply(List<GamecastPlay> held, IReadOnlyList<GamecastDrive> heldDrives, GamecastRows changes)
    {
        if (TryExtend(held, heldDrives, changes))
            return;

        _plays = Merge(held, changes.Plays);
        _drives = GamecastDrives.WithSpans(MergeDrives(heldDrives, changes.Drives), _plays);
        Reindex();
    }

    /// <summary>The flags and stamps <see cref="Extend"/> keeps up, measured over every play held after a full layout.</summary>
    private void MeasureAll()
    {
        (_lastWin, _newest, _anyWin, _anyCover, _anyOver) = (null, null, false, false, false);
        foreach (var play in _plays)
            Measure(play);

        _filed = _drives.Count == 0 || _plays.All(p => p.DriveSeq is { } seq && _driveBySequence.ContainsKey(seq));
    }

    private void Measure(GamecastPlay play)
    {
        _lastWin = play.HomeWinPct ?? _lastWin;
        _newest = Later(_newest, Later(play.Wallclock, play.Modified));
        _anyWin |= play.HomeWinPct is not null;
        _anyCover |= play.SpreadCoverPctHome is not null;
        _anyOver |= play.TotalOverPct is not null;
    }

    /// <summary>
    /// Extends what is held by a read that only added plays after the last, and changed nothing laid
    /// out. False, having touched nothing, when the read is not of that shape.
    /// </summary>
    private bool TryExtend(List<GamecastPlay> held, IReadOnlyList<GamecastDrive> heldDrives, GamecastRows changes)
    {
        if (!_filed || held.Count == 0 || !ReferenceEquals(held, _plays) || !ReferenceEquals(heldDrives, _drives))
            return false;

        var tail = held[^1];
        var added = new List<GamecastPlay>();
        var replaced = new Dictionary<long, GamecastPlay>();

        foreach (var play in changes.Plays)
        {
            if (_driveOf.ContainsKey(play.Id))
            {
                // A play held, read again: the overlap. The same play is nothing; one whose place or
                // probability moved is a relayout; one whose words changed is replaced where it is.
                var was = HeldPlay(held, play.Id);
                if (was is null || was == play)
                    continue;
                if (was.Sequence != play.Sequence || was.DriveSeq != play.DriveSeq || was.Period != play.Period
                    || was.HomeWinPct != play.HomeWinPct)
                    return false;

                replaced[play.Id] = play;
            }
            else if (play.Sequence > tail.Sequence && added.TrueForAll(a => a.Id != play.Id && a.Sequence != play.Sequence))
            {
                added.Add(play);
            }
            else
            {
                return false;
            }
        }

        // The drives: the held ones in their places, a new one only after the last. Fewer than were
        // held is one renumbered onto another's number, which only one of the two keeps.
        var drives = MergeDrives(heldDrives, changes.Drives);
        if (drives.Count < heldDrives.Count)
            return false;

        var lastHeld = heldDrives.Count == 0 ? (int?)null : heldDrives[^1].Sequence;
        for (var i = 0; i < drives.Count; i++)
        {
            if (i < heldDrives.Count ? drives[i].Sequence != heldDrives[i].Sequence : lastHeld is { } last && drives[i].Sequence <= last)
                return false;
        }

        var bySequence = drives.ToDictionary(d => d.Sequence);

        // Every play added is filed under a drive read, or there are none to file it under.
        if (drives.Count > 0 && !added.TrueForAll(p => p.DriveSeq is { } seq && bySequence.ContainsKey(seq)))
            return false;

        if (added.Count == 0 && replaced.Count == 0 && changes.Drives.Count == 0)
            return true;

        Extend(held, added, replaced, drives, bySequence, changes.Drives);
        return true;
    }

    /// <summary>A held play by id, looked for from the newest back: the overlap's plays are the latest.</summary>
    private static GamecastPlay? HeldPlay(List<GamecastPlay> held, long id)
    {
        for (var i = held.Count - 1; i >= 0; i--)
        {
            if (held[i].Id == id)
                return held[i];
        }

        return null;
    }

    private void Extend(List<GamecastPlay> held, List<GamecastPlay> added, Dictionary<long, GamecastPlay> replaced,
        List<GamecastDrive> merged, Dictionary<int, GamecastDrive> bySequence, IReadOnlyList<GamecastDrive> readDrives)
    {
        added.Sort((a, b) => a.Sequence != b.Sequence ? a.Sequence.CompareTo(b.Sequence) : a.Id.CompareTo(b.Id));

        // The plays: the held list copied, a replaced play swapped where it stands, the new ones after.
        var plays = new List<GamecastPlay>(held.Count + added.Count);
        foreach (var play in held)
            plays.Add(replaced.GetValueOrDefault(play.Id) ?? play);
        plays.AddRange(added);

        // The groups a play lands in or changes in: only those lists are copied.
        var touchedDrives = new HashSet<int>();
        var touchedPeriods = new HashSet<int>();
        foreach (var play in added.Concat(replaced.Values))
        {
            touchedDrives.Add(merged.Count == 0 ? OtherPlays : play.DriveSeq!.Value);
            touchedPeriods.Add(PeriodKey(play));
        }

        foreach (var drive in readDrives)
            touchedDrives.Add(drive.Sequence);

        var byDrive = new Dictionary<int, List<GamecastPlay>>(_byDrive);
        foreach (var key in touchedDrives)
            byDrive[key] = Regroup(_byDrive.GetValueOrDefault(key), added, replaced, p => (merged.Count == 0 ? OtherPlays : p.DriveSeq) == key);

        var byPeriod = new Dictionary<int, List<GamecastPlay>>(_byPeriod);
        foreach (var key in touchedPeriods)
            byPeriod[key] = Regroup(_byPeriod.GetValueOrDefault(key), added, replaced, p => PeriodKey(p) == key);

        foreach (var play in added)
            _driveOf[play.Id] = merged.Count == 0 ? OtherPlays : play.DriveSeq!.Value;

        // The drives' spans from their lists: every play of a list is filed under its drive.
        var drives = new List<GamecastDrive>(merged.Count);
        foreach (var drive in merged)
        {
            drives.Add(byDrive.TryGetValue(drive.Sequence, out var list) && list.Count > 0
                ? drive with { PlayCount = list.Count, FirstSequence = list[0].Sequence, LastSequence = list[^1].Sequence }
                : drive with { PlayCount = 0, FirstSequence = null, LastSequence = null });
        }

        // The swings of the plays added, measured on from the last reading held.
        var swings = new Dictionary<long, double>(_swings);
        foreach (var play in added)
        {
            if (play.HomeWinPct is { } now && _lastWin is { } before)
                swings[play.Id] = (now - before) * 100;
            Measure(play);
        }

        foreach (var play in replaced.Values)
            _newest = Later(_newest, Later(play.Wallclock, play.Modified));

        (_plays, _drives, _driveBySequence, _byDrive, _byPeriod) = (plays, drives, bySequence, byDrive, byPeriod);
        _swings = swings;
        _hasFlow |= added.Exists(p => p.HomeScore is not null && p.AwayScore is not null);
        if (touchedPeriods.Any(p => !_periods.Contains(p)))
            _periods = byPeriod.Keys.OrderBy(k => k == NoPeriod ? int.MaxValue : k).ToList();

        RemeasureDrives(touchedDrives);
    }

    /// <summary>A group's list again: its held plays with any replaced, and the added plays that belong to it after them.</summary>
    private static List<GamecastPlay> Regroup(List<GamecastPlay>? was, List<GamecastPlay> added,
        Dictionary<long, GamecastPlay> replaced, Func<GamecastPlay, bool> belongs)
    {
        var list = new List<GamecastPlay>((was?.Count ?? 0) + added.Count);
        if (was is not null)
        {
            foreach (var play in was)
                list.Add(replaced.GetValueOrDefault(play.Id) ?? play);
        }

        list.AddRange(added.Where(belongs));
        return list;
    }

    /// <summary>The swing and the first-down spots of the drives an append touched; every other drive's stands.</summary>
    private void RemeasureDrives(HashSet<int> touched)
    {
        if (_header is null || _drives.Count == 0)
            return;

        var swings = new Dictionary<int, double>(_driveSwings);
        var downs = new Dictionary<int, IReadOnlyList<int>>(_driveDowns);

        foreach (var drive in _drives)
        {
            if (!touched.Contains(drive.Sequence))
                continue;

            swings.Remove(drive.Sequence);
            downs.Remove(drive.Sequence);

            // Measured over the plays from the reading before the drive on: the swing reads only the
            // last reading before its first play and the last inside it.
            if (drive.FirstSequence is { } first
                && GamecastTelemetry.DriveSwings(From(first), [drive], _header.Home.Id).TryGetValue(drive.Sequence, out var swing))
                swings[drive.Sequence] = swing;

            if (SideOf(drive) is { } home && _byDrive.TryGetValue(drive.Sequence, out var plays)
                && GamecastTelemetry.FirstDownSpots(plays, home) is { Count: > 0 } spots)
                downs[drive.Sequence] = spots;
        }

        (_driveSwings, _driveDowns) = (swings, downs);
    }

    /// <summary>The plays from the last probability reading before a sequence to the end: a drive near the end's whole context.</summary>
    private IEnumerable<GamecastPlay> From(long sequence)
    {
        var i = _plays.Count - 1;
        while (i > 0 && _plays[i].Sequence >= sequence)
            i--;
        while (i > 0 && _plays[i].HomeWinPct is null)
            i--;

        return _plays.Skip(Math.Max(0, i));
    }
}
