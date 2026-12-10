using System.Globalization;
using XLines.Data.Gamecast;
using XLines.Web.Components.Snippets;

namespace XLines.Web.Components.Panels;

/// <summary>
/// The play log's folds and the scoring list, worked out for <see cref="GamecastPlayGroups"/> and
/// <see cref="GamecastScoring"/>, which draw them: the window holds the state (which fold is open,
/// which drive is on the field), the children the markup.
/// </summary>
public partial class GamecastPanel
{
    /// <summary>
    /// The drives, each a fold, under a heading per period: newest first while the game is on, from
    /// the kickoff down once it is over (<see cref="NewestFirst"/>). A play no drive holds
    /// (<see cref="DriveOf"/>) closes the log as "Other plays", so every play held is in the log, as
    /// it is in the scoring and the chart.
    /// </summary>
    private List<GamecastPlayGroup> DriveGroups()
    {
        var open = OpenDrive;
        var groups = new List<GamecastPlayGroup>(_drives.Count + 1);
        var headed = new HashSet<int>();

        foreach (var drive in NewestFirst ? _drives.Reverse() : _drives)
        {
            var held = _byDrive.GetValueOrDefault(drive.Sequence) ?? [];
            var heading = drive.StartPeriod is { } period && headed.Add(period) ? Periods.Name(_header?.SportKey, period) : null;
            var tag = drive.IsScore ? drive.Result ?? "Score" : drive.IsCurrent ? "On the field" : null;

            groups.Add(new GamecastPlayGroup(
                Key: drive.Sequence,
                Attribute: "data-drive",
                Value: drive.Sequence.ToString(CultureInfo.InvariantCulture),
                Heading: heading,
                Side: drive.TeamAbbrev ?? GamecastPlayGroups.NoSide,
                Name: null,
                Line: DriveLine(drive),
                Span: DriveSpan(drive, _header?.YardLine),
                Scored: drive.IsScore,
                Tag: tag,
                Tally: DriveTally(held),
                TallyQuiet: !drive.IsScore,
                Plays: held,
                Open: _everyPlay || open == drive.Sequence,
                Empty: "No plays held for this drive yet."));
        }

        if (_byDrive.GetValueOrDefault(OtherPlays) is { Count: > 0 } others)
        {
            var count = others.Count == 1 ? "1 play" : $"{others.Count} plays";
            groups.Add(new GamecastPlayGroup(OtherPlays, "data-drive", "other", null, null, null,
                $"Other plays · {count} filed under no drive", null, false, null, null, false, others,
                _everyPlay || open == OtherPlays));
        }

        return groups;
    }

    /// <summary>
    /// A basketball game's quarters, each a fold — four hundred and more plays have no drives to
    /// fold them into — the latest open until another is chosen, so a tick redraws the open
    /// quarter's rows and not the game's; closed, its name, its count of plays and the score it left.
    /// </summary>
    private List<GamecastPlayGroup> PeriodGroups()
    {
        var open = OpenPeriod;
        var groups = new List<GamecastPlayGroup>(_periods.Count);

        foreach (var period in NewestFirst ? _periods.Reverse() : _periods)
        {
            var held = _byPeriod.GetValueOrDefault(period) ?? [];
            groups.Add(new GamecastPlayGroup(
                Key: period,
                Attribute: "data-period",
                Value: period.ToString(CultureInfo.InvariantCulture),
                Heading: null,
                Side: null,
                Name: PeriodName(period),
                Line: held.Count == 1 ? "1 play" : $"{held.Count} plays",
                Span: null,
                Scored: false,
                Tag: null,
                Tally: PeriodTally(held),
                TallyQuiet: false,
                Plays: held,
                Open: _everyPlay || open == period));
        }

        return groups;
    }

    /// <summary>The scoring plays, in order: from the plays held, so an append moves them with no query of its own.</summary>
    private List<GamecastPlay> ScoringPlays => _plays.Where(p => p.IsScoring).ToList();

    /// <summary>The drive a score was made on, when the window holds it; null for a play filed under none.</summary>
    private GamecastDrive? ScoreDrive(GamecastPlay play)
        => DriveKeyOf(play) is var sequence && sequence != OtherPlays ? _driveBySequence.GetValueOrDefault(sequence) : null;
}
