using System.Globalization;
using System.Text;
using XLines.Core.Analytics;
using XLines.Data.Gamecast;

namespace XLines.Web.Components.Snippets;

/// <summary>What a play stands out of the timeline as.</summary>
public enum TimelineMark { None, Score, Turnover, Penalty }

/// <summary>One play on the timeline: its drive or quarter, its period, and what it is marked as.</summary>
public readonly record struct TimelineItem(long Sequence, long? Group, int? Period, TimelineMark Mark);

/// <summary>A period as a run of items: where it starts and how wide it is, of the strip's whole, and its name.</summary>
public sealed record TimelinePeriod(int? Period, double Start, double Width, string Label);

/// <summary>
/// The game timeline's layout (GameTimeline.razor): every play that can be replayed on one strip, each
/// given the same width in play order. The Vue desk's <c>lib/gamecast/timeline.js</c>.
/// </summary>
public static class GameTimelineModel
{
    /// <summary>The strip's drawing: its breadth is stretched to the card's, its height is not.</summary>
    public const double Width = 1000;

    public const double Height = 32;

    public const double Rail = 16;

    public static readonly IReadOnlyList<TimelineMark> Marks = [TimelineMark.Score, TimelineMark.Turnover, TimelineMark.Penalty];

    /// <summary>
    /// A mark is told by where it stands before it is told by its ink: a score rises from the rail, a
    /// turnover hangs under it, and a penalty crosses it, short.
    /// </summary>
    public static (double Top, double Bottom) Reach(TimelineMark mark) => mark switch
    {
        TimelineMark.Score => (1, 16),
        TimelineMark.Turnover => (16, 31),
        _ => (10, 22),
    };

    /// <summary>What a football play is marked as. A score given up by the side with the ball is a turnover.</summary>
    public static TimelineMark MarkOf(GamecastPlay play)
        => play.IsTurnover ? TimelineMark.Turnover
            : play.IsScoring ? TimelineMark.Score
            : play.IsPenalty && !GamecastTelemetry.IsKick(play.Type ?? string.Empty) ? TimelineMark.Penalty
            : TimelineMark.None;

    /// <summary>Where the item at <paramref name="index"/> stands along the strip, from 0 to 1: the middle of its share.</summary>
    public static double PlaceOf(int index, int count) => count > 0 ? (index + 0.5) / count : 0;

    /// <summary>The item nearest a place along the strip, by index; -1 with none. A place past an end is that end.</summary>
    public static int NearestIndex(double place, int count)
        => count > 0 ? (int)Math.Clamp(Math.Floor(place * count), 0, count - 1) : -1;

    /// <summary>A percentage of the strip, for a style.</summary>
    public static string Percent(double share) => N(share * 100) + "%";

    /// <summary>
    /// The items whose periods tell the order the game was played in: the most of them that never go
    /// back a period. The provider files a corrected play where it was corrected, so a shot of the third
    /// quarter can stand among the fourth's; it is then outvoted by those round it.
    /// </summary>
    private static HashSet<int> InOrder(IReadOnlyList<TimelineItem> items, int known)
    {
        // The longest such chain ending in each period, from which any later item goes on; of two as
        // long, the one whose period came first.
        var chains = new List<(int Period, Chain Chain)>();
        for (var i = 0; i < known; i++)
        {
            if (items[i].Period is not { } period)
                continue;

            Chain? before = null;
            foreach (var (ended, chain) in chains)
            {
                if (ended <= period && chain.Length > (before?.Length ?? 0))
                    before = chain;
            }

            var next = (period, new Chain(i, before, (before?.Length ?? 0) + 1));
            var at = chains.FindIndex(c => c.Period == period);
            if (at < 0)
                chains.Add(next);
            else
                chains[at] = next;
        }

        var kept = new HashSet<int>();
        Chain? longest = null;
        foreach (var (_, chain) in chains)
        {
            if (chain.Length > (longest?.Length ?? 0))
                longest = chain;
        }

        for (; longest is not null; longest = longest.Before)
            kept.Add(longest.Index);
        return kept;
    }

    private sealed record Chain(int Index, Chain? Before, int Length);

    /// <summary>
    /// The periods as runs of items, each period once. An item that names no period, or is filed out of
    /// its own, is in the one before it. Only the first <paramref name="known"/> items' are told, where a
    /// game watched unspoiled has come no further: an overtime's mark would say it had one.
    /// </summary>
    public static IReadOnlyList<TimelinePeriod> Periods(IReadOnlyList<TimelineItem> items, string? sport, int? known = null)
    {
        var told = Math.Min(known ?? items.Count, items.Count);
        var kept = InOrder(items, told);
        var runs = new List<(int? Period, int From, int Count)>();
        for (var i = 0; i < told; i++)
        {
            var period = kept.Contains(i) ? items[i].Period : null;
            if (runs.Count == 0 || (period is not null && runs[^1].Period is { } on && period != on))
                runs.Add((period, i, 1));
            else
                runs[^1] = (runs[^1].Period ?? period, runs[^1].From, runs[^1].Count + 1);
        }

        return runs.Select(r => new TimelinePeriod(
            r.Period, (double)r.From / items.Count, (double)r.Count / items.Count,
            r.Period is { } p ? Core.Analytics.Periods.Mark(sport, p) ?? string.Empty : string.Empty)).ToList();
    }

    /// <summary>
    /// The runs with only the labels there is room for on a strip <paramref name="ems"/> wide, in ems of
    /// the labels' type; all of them where that is not known. Of two that would meet, the period that
    /// holds more keeps its label, and the later of two alike.
    /// </summary>
    public static IReadOnlyList<TimelinePeriod> RoomyLabels(IReadOnlyList<TimelinePeriod> runs, double? ems)
    {
        // A label's letter, near enough, and the least space between two labels.
        const double Glyph = 0.6;
        const double Gap = 0.5;

        if (ems is not { } wide)
            return runs;

        var standing = new Dictionary<TimelinePeriod, (double Middle, double Reach)>(ReferenceEqualityComparer.Instance);
        foreach (var run in runs.OrderByDescending(r => r.Width).ThenByDescending(r => r.Start))
        {
            var middle = (run.Start + run.Width / 2) * wide;
            var reach = (run.Label.Length * Glyph + Gap) / 2;
            if (run.Label.Length > 0 && standing.Values.All(o => Math.Abs(o.Middle - middle) >= o.Reach + reach))
                standing[run] = (middle, reach);
        }

        return runs.Select(r => standing.ContainsKey(r) ? r : r with { Label = string.Empty }).ToList();
    }

    /// <summary>One path of upright ticks at each place (0 to 1): one element however many.</summary>
    public static string TicksPath(IEnumerable<double> places, double top, double bottom)
    {
        var path = new StringBuilder();
        foreach (var place in places)
        {
            if (path.Length > 0)
                path.Append(' ');
            path.Append(CultureInfo.InvariantCulture, $"M {N(place * Width)} {N(top)} V {N(bottom)}");
        }

        return path.ToString();
    }

    /// <summary>The marks the first <paramref name="known"/> items hold: one path a kind, and none for a kind not held.</summary>
    public static IReadOnlyList<(TimelineMark Mark, string Path)> MarkPaths(IReadOnlyList<TimelineItem> items, int? known = null)
    {
        var told = Math.Min(known ?? items.Count, items.Count);
        var paths = new List<(TimelineMark, string)>(3);
        foreach (var mark in Marks)
        {
            var places = Enumerable.Range(0, told).Where(i => items[i].Mark == mark).Select(i => PlaceOf(i, items.Count));
            var (top, bottom) = Reach(mark);
            if (TicksPath(places, top, bottom) is { Length: > 0 } path)
                paths.Add((mark, path));
        }

        return paths;
    }

    /// <summary>
    /// Where the cursor stands among the items, by index: on the play chosen, or on the one before it
    /// where the graphic does not draw it (a timeout, a rebound); on the last play of a drive chosen
    /// whole; and at the end with nothing chosen, where a game followed and a final both are.
    /// </summary>
    public static int StandingAt(IReadOnlyList<TimelineItem> items, long? play = null, long? group = null)
    {
        var last = items.Count - 1;
        if (play is { } chosen)
            return Math.Min(last, Math.Max(0, LastIndex(items, i => i.Sequence <= chosen)));
        if (group is null)
            return last;

        var at = LastIndex(items, i => i.Group == group);
        return at < 0 ? last : at;
    }

    private static int LastIndex(IReadOnlyList<TimelineItem> items, Func<TimelineItem, bool> match)
    {
        for (var i = items.Count - 1; i >= 0; i--)
        {
            if (match(items[i]))
                return i;
        }

        return -1;
    }

    /// <summary>
    /// A play as the strip says it: "Q2 13:28, field goal, 45 yards", and a shot with who took it, "Q2
    /// 4:12, Jayson Tatum, 3PT made, 26 ft". Null for a play that says nothing of itself.
    /// </summary>
    public static string? WordsOf(GamecastPlay? play, string? sport)
    {
        if (play is null)
            return null;

        var shot = sport == GamecastSports.Nba;
        var what = (shot ? CourtHeadline.For(play) : PlayHeadline.For(play)) ?? play.Type?.Trim();
        var parts = new[]
        {
            PlayLog.When(sport, play),
            shot ? CourtHeadline.Who(play) : null,
            string.IsNullOrEmpty(what) ? null : Within(what).Replace(" · ", ", ", StringComparison.Ordinal),
        };
        var said = string.Join(", ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
        return said.Length > 0 ? said : null;
    }

    /// <summary>"Field goal" within a sentence; "3PT made" and a name in capitals keep theirs.</summary>
    private static string Within(string words)
        => words.Length > 1 && char.IsAsciiLetterUpper(words[0]) && char.IsAsciiLetterLower(words[1])
            ? char.ToLowerInvariant(words[0]) + words[1..]
            : words;

    public static string N(double value) => FlowChart.N(value);
}
