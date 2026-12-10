using XLines.Core.Entities;
using XLines.Desk.Primitives;

namespace XLines.Web.Components.Desk;

/// <summary>
/// A league a <see cref="SportPicker"/> offers: its key ("nfl"), the name it goes by
/// ("National Football League") and, where the window counts them, how many rows it holds.
/// </summary>
public sealed record SportChoice(string Key, string? Name = null, int? Count = null)
{
    /// <summary>The leagues by key alone, in the order given.</summary>
    public static IReadOnlyList<SportChoice> Of(IEnumerable<string> keys) => [.. keys.Select(k => new SportChoice(k))];

    /// <summary>The leagues as the desk's sports name them, in the order given.</summary>
    public static IReadOnlyList<SportChoice> Of(IEnumerable<Sport> sports) => [.. sports.Select(s => new SportChoice(s.Key, s.Name))];

    /// <summary>
    /// The picker's positions, the one place they are spelled: "All" first where there is one,
    /// then each league by its key in capitals ("NFL"), its count beside it ("NFL · 5") where it
    /// has one, and its name as the title.
    /// </summary>
    public static IReadOnlyList<DeskSwitchOption<string>> Options(IReadOnlyList<SportChoice> sports, bool all = true, int? allCount = null)
    {
        var options = new List<DeskSwitchOption<string>>(sports.Count + 1);

        if (all)
            options.Add(new(SportPicker.All, WithCount("All", allCount), "Every sport"));

        foreach (var sport in sports)
            options.Add(new(sport.Key, WithCount(sport.Key.ToUpperInvariant(), sport.Count), sport.Name));

        return options;
    }

    private static string WithCount(string label, int? count) => count is > 0 ? $"{label} · {count}" : label;
}
