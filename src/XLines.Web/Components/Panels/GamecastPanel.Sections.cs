using System.Globalization;
using XLines.Data.Gamecast;
using XLines.Web.Components.Snippets;
using XLines.Web.Services;

namespace XLines.Web.Components.Panels;

/// <summary>
/// The Gamecast's cards (ADR 0032, addendum 2026-12-10, and the stage of review 2026-12-13): the
/// gamecast's own card (<see cref="Sections.View"/>) and the side card beside it
/// (<see cref="Sections.Side"/>), and the readings the side card swaps between, each saying in the
/// switch's list what it holds in one line. The keys are the same in both leagues where the thing is
/// the same, and the order the readings are offered in is <c>GamecastPanel.Stage.cs</c>'s.
/// </summary>
public partial class GamecastPanel
{
    /// <summary>The cards' and the readings' keys, one place for the markup, the tests and the spec to agree on.</summary>
    public static class Sections
    {
        /// <summary>The field or the shot chart: a card that enlarges.</summary>
        public const string View = "view";

        /// <summary>The side card beside it, whose reading is swapped: a card that enlarges.</summary>
        public const string Side = "side";

        // The side card's readings.
        public const string Drives = "drives";
        public const string Stats = "stats";
        public const string Plays = "plays";
        public const string Wager = "wager";
        public const string Bets = "bets";
        public const string Injuries = "injuries";
        public const string Box = "box";
    }

    /// <summary>The injury reports the Injuries reading last read, and for which two clubs.</summary>
    private (int Away, int Home, GameInjuries Read)? _injuries;

    /// <summary>The largest lead's line, held per list of plays: the list is swapped whole, never changed in place.</summary>
    private (List<GamecastPlay> Of, string? Line) _leadLine;

    /// <summary>
    /// The game's shape (<see cref="GamecastSports.ShapeOf"/>), by the header's league: the nouns,
    /// flags and play words the window reads instead of asking which league it holds in each place.
    /// The header's and not the game's key, though the two are one (the game is built from the header),
    /// so every part of the window reads the shape from the same field.
    /// </summary>
    private GamecastShape Shape => GamecastSports.ShapeOf(_header?.SportKey);

    /// <summary>The drive chart's line in the switch: <see cref="DrivesLine"/> for a game in drives, the largest lead for one without.</summary>
    private string? DrivesDetail()
        => Shape.HasDrives ? DrivesLine(_drives, _header?.Away, _header?.Home) : LeadLine();

    /// <summary>
    /// "14 drives · MIN 2 scores, NE 1": how many drives, and how many each side scored on, away
    /// first as the title reads. Null with no drives.
    /// </summary>
    public static string? DrivesLine(IReadOnlyList<GamecastDrive> drives, GamecastTeam? away, GamecastTeam? home)
    {
        if (drives.Count == 0)
            return null;

        var count = drives.Count == 1 ? "1 drive" : $"{drives.Count} drives";
        if (away is null || home is null)
            return count;

        var awayScores = drives.Count(d => d.IsScore && d.TeamId == away.Id);
        var homeScores = drives.Count(d => d.IsScore && d.TeamId == home.Id);
        if (awayScores + homeScores == 0)
            return $"{count} · no scores";

        return $"{count} · {away.Abbrev} {Scores(awayScores)}, {home.Abbrev} {homeScores.ToString(CultureInfo.InvariantCulture)}";

        static string Scores(int n) => n == 1 ? "1 score" : $"{n.ToString(CultureInfo.InvariantCulture)} scores";
    }

    /// <summary>The largest lead's line for the plays held, worked out once per list.</summary>
    private string? LeadLine()
    {
        if (!ReferenceEquals(_leadLine.Of, _plays))
            _leadLine = (_plays, LargestLead(_plays, _header?.Away.Abbrev, _header?.Home.Abbrev));

        return _leadLine.Line;
    }

    /// <summary>
    /// "Largest lead MIA 31": the biggest margin either side held, by the score each play left —
    /// the figure the game flow's own story tells (GameFlowModel). "Level throughout" when the
    /// scores moved and nobody led; null before a score.
    /// </summary>
    public static string? LargestLead(IReadOnlyList<GamecastPlay> plays, string? awayAbbrev, string? homeAbbrev)
    {
        int home = 0, away = 0;
        var scored = false;

        foreach (var play in plays)
        {
            if (play.HomeScore is not { } h || play.AwayScore is not { } a)
                continue;

            scored |= h + a > 0;
            home = Math.Max(home, h - a);
            away = Math.Max(away, a - h);
        }

        if (!scored)
            return null;

        if (home == 0 && away == 0)
            return "Level throughout";

        return away > home
            ? $"Largest lead {awayAbbrev ?? "Away"} {away.ToString(CultureInfo.InvariantCulture)}"
            : $"Largest lead {homeAbbrev ?? "Home"} {home.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>"142 plays · last: punt": how many plays are held and what the newest was, by its type.</summary>
    public static string? PlaysLine(IReadOnlyList<GamecastPlay> plays)
    {
        if (plays.Count == 0)
            return null;

        var count = plays.Count == 1 ? "1 play" : $"{plays.Count.ToString(CultureInfo.InvariantCulture)} plays";
        var last = plays[^1];
        var what = last.Type is { Length: > 0 } type ? type.ToLowerInvariant() : last.Text?.Trim();

        return what is { Length: > 0 } ? $"{count} · last: {what}" : count;
    }

    /// <summary>
    /// The Injuries reading's line in the switch: "MIN 4 · NE 6", once it has read the reports for
    /// these two clubs. Before it has, nothing: the reports are read only when the reading is chosen,
    /// so a Gamecast whose injuries were never shown has nothing to count — and costs nothing.
    /// </summary>
    private string? InjuriesDetail(GamecastHeader header)
        => _injuries is { } held && held.Away == header.Away.Id && held.Home == header.Home.Id
            ? $"{header.Away.Abbrev} {held.Read.Away.Count} · {header.Home.Abbrev} {held.Read.Home.Count}"
            : null;

    /// <summary>The Injuries reading read its reports: kept, so the switch can count them.</summary>
    private void InjuriesRead(GameInjuries read)
    {
        if (_header is { } header)
            _injuries = (header.Away.Id, header.Home.Id, read);
    }
}
