using System.Globalization;

namespace XLines.Web.Components.Snippets;

/// <summary>The lists a replay runs, in the menu's order.</summary>
public enum ReplayList
{
    /// <summary>The drive on the field, or the quarter of the shot stood on.</summary>
    Group,

    /// <summary>The scoring plays; on the court the shots that went in.</summary>
    Scoring,

    /// <summary>The turnovers: the field's alone, since the court draws shots.</summary>
    Turnovers,

    /// <summary>The plays that turned one of the operator's bets, and those kept against one.</summary>
    Mine,

    /// <summary>Every play, on from the cursor.</summary>
    Game,
}

/// <summary>One play that can be replayed: its drive or its period, and what it is marked as.</summary>
public readonly record struct ReplayItem(long Sequence, long? Group, bool Scoring = false, bool Turnover = false, bool Mine = false);

/// <summary>A list as the game now stands, and where in it a replay sets off.</summary>
public sealed record ReplayPlaylist(ReplayList Kind, IReadOnlyList<long> Sequences, int Start);

/// <summary>A row of the lists' menu. One with nothing in it is shut and not left out.</summary>
public sealed record ReplayRow(ReplayList Kind, string Label, string Detail, bool Disabled);

/// <summary>How long the graphic takes over a play, in seconds: in the air, and held after.</summary>
public readonly record struct ReplayTime(double Flight, double Hold);

/// <summary>
/// What can be replayed on the Gamecast's graphic, and in what words and time: the Vue desk's
/// <c>lib/gamecast/replay.js</c>, case for case. Nothing here holds state or keeps time; that is
/// <see cref="ReplayRun"/>.
/// </summary>
public static class ReplayLists
{
    /// <summary>The paces offered; at 1 a play is held as long as the graphic itself holds it.</summary>
    public static readonly IReadOnlyList<double> Speeds = [0.5, 1, 2];

    /// <summary>The seconds every play is given at rest, whatever the pace: enough to see where it ended.</summary>
    private const double Rest = 0.25;

    public static bool Takes(ReplayList kind, ReplayItem item, long? group) => kind switch
    {
        ReplayList.Group => item.Group == group,
        ReplayList.Scoring => item.Scoring,
        ReplayList.Turnovers => item.Turnover,
        ReplayList.Mine => item.Mine,
        _ => true,
    };

    /// <summary>Whether a list holds any play at all.</summary>
    public static bool HoldsAny(ReplayList kind, IReadOnlyList<ReplayItem> items, long? group = null)
        => items.Any(i => Takes(kind, i, group));

    /// <summary>Whether there are plays after the cursor's, so that a replay of the game goes on from there.</summary>
    public static bool IsMidway(IReadOnlyList<ReplayItem> items, long? at)
        => at is { } a && items.Count > 0 && a < items[^1].Sequence;

    /// <summary>
    /// One list as the game now stands. It sets off at the first of its plays after the cursor's, so
    /// Play goes on rather than showing the same play twice; with none after it, from its top.
    /// </summary>
    public static ReplayPlaylist PlaylistOf(ReplayList kind, IReadOnlyList<ReplayItem> items, long? at = null, long? group = null)
    {
        var sequences = new List<long>();
        foreach (var item in items)
        {
            if (Takes(kind, item, group))
                sequences.Add(item.Sequence);
        }

        var onward = at is { } a ? sequences.FindIndex(s => s > a) : 0;
        return new ReplayPlaylist(kind, sequences, Math.Max(0, onward));
    }

    /// <summary>
    /// How many of the court's shots can be watched back, counted from the first. A final's all can;
    /// while the game is on only a period that is over holds still, so it is the shots before the
    /// period under way, and none when the court shows the whole game.
    /// </summary>
    public static int WatchableShots(IReadOnlyList<int?> shownPeriods, IEnumerable<int?> playPeriods, bool live, bool final, bool whole)
    {
        if (final && !live)
            return shownPeriods.Count;
        if (!live || whole)
            return 0;

        var underWay = playPeriods.Aggregate(0, (latest, p) => Math.Max(latest, p ?? 0));
        for (var i = 0; i < shownPeriods.Count; i++)
        {
            if ((shownPeriods[i] ?? 0) >= underWay)
                return i;
        }

        return shownPeriods.Count;
    }

    /// <summary>
    /// The menu's rows. Watched unspoiled, the items are those the game has come to: a count then says
    /// "so far", and no row is shut, since a shut one would say that no score is to come.
    /// </summary>
    /// <param name="none">Why nothing at all can be replayed, where there is a reason.</param>
    public static IReadOnlyList<ReplayRow> Rows(
        IReadOnlyList<ReplayItem> items, bool midway = false, long? group = null, bool court = false,
        bool mine = false, bool filtered = false, bool unspoiled = false, string? none = null)
    {
        var unit = court ? "shot" : "play";
        var goesOn = unspoiled || midway;
        var everything = filtered ? $"The {unit}s shown" : goesOn ? "The game" : "The whole game";

        var rows = new List<ReplayRow>(5);
        Add(ReplayList.Group, court ? "This quarter" : "This drive", unit);
        Add(ReplayList.Scoring, court ? "Made shots" : "Scoring plays", court ? unit : "score");
        if (!court)
            Add(ReplayList.Turnovers, "Turnovers", "turnover");
        if (mine)
            Add(ReplayList.Mine, "My moments", "moment");
        Add(ReplayList.Game, goesOn ? $"{everything} from here" : everything, unit);
        return rows;

        void Add(ReplayList kind, string label, string noun)
        {
            var held = items.Count(i => Takes(kind, i, group));
            var said = held > 0 ? $"{Count(held)} {noun}{(held == 1 ? string.Empty : "s")}" : $"No {noun}s";
            rows.Add(unspoiled
                ? new ReplayRow(kind, label, $"{said} so far", false)
                : new ReplayRow(kind, label, items.Count == 0 && none is not null ? none : said, held == 0));
        }
    }

    /// <summary>"0.5×", "2×".</summary>
    public static string SpeedLabel(double speed) => speed.ToString("0.#", CultureInfo.InvariantCulture) + "×";

    /// <summary>
    /// From one play being put up to the next. The pace stretches or squeezes the whole of it, but the
    /// graphic flies a play at one speed only, so however fast the replay the play lands and rests
    /// before it is taken away.
    /// </summary>
    public static TimeSpan Dwell(ReplayTime time, double speed = 1)
        => TimeSpan.FromMilliseconds(Math.Round(
            1000 * Math.Max((time.Flight + time.Hold) / speed, time.Flight + Rest), MidpointRounding.AwayFromZero));

    /// <summary>
    /// Where a replay stands in its list: "Scoring play 3 of 9". Null where there is nothing to add to
    /// the deck's own count, which goes by the drive or the quarter. <paramref name="open"/> is a game
    /// watched unspoiled, where "of 9" would say how many scores there are to be.
    /// </summary>
    public static string? RunningWords(ReplayList kind, int index, int length, bool court = false, bool open = false)
    {
        var deckSaysIt = kind == ReplayList.Group && !(open && court);
        if (deckSaysIt || index < 0 || index >= length)
            return null;

        var called = kind switch
        {
            ReplayList.Scoring => court ? "Made shot" : "Scoring play",
            ReplayList.Turnovers => "Turnover",
            ReplayList.Mine => "Moment",
            _ => court ? "Shot" : "Play",
        };
        return open ? $"{called} {Count(index + 1)}" : $"{called} {Count(index + 1)} of {Count(length)}";
    }

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);
}
