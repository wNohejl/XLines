using System.Globalization;

namespace XLines.Web.Components.Snippets;

/// <summary>
/// What a Gamecast graphic's svg says to the accessibility tree, written once for the field, the
/// court and the game flow: a slider over the plays it draws while it has one to move over, an
/// image with its name while it has none. Each graphic keeps its own rule for whether it is a Tab
/// stop (the field stays one while live, so focus held on it is not dropped when a drive ends; the
/// court is one only as a slider; the game flow always), and its own value text.
///
/// <para>
/// The attributes are splatted with <c>@attributes</c>; <c>@ref</c>, <c>@onkeydown</c> and
/// <c>@onblur</c> stay on the element. An attribute the graphic would leave off is absent from the
/// map, not null in it, so an image carries no slider state and a graphic that is no Tab stop no
/// <c>tabindex</c>.
/// </para>
/// </summary>
public static class SliderAria
{
    /// <summary>
    /// The svg's role, name and slider state: <paramref name="interactive"/> a horizontal slider from
    /// 1 to <paramref name="count"/>, on <paramref name="value"/> (an index) said as
    /// <paramref name="valueText"/>; otherwise an image named <paramref name="name"/>.
    /// <paramref name="tabStop"/> gives it <c>tabindex="0"</c> either way.
    /// </summary>
    public static IReadOnlyDictionary<string, object> For(bool interactive, string name, bool tabStop, int count, int value, string? valueText)
    {
        var attributes = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["role"] = interactive ? "slider" : "img",
            ["aria-label"] = name,
        };

        if (tabStop)
            attributes["tabindex"] = "0";

        if (!interactive)
            return attributes;

        attributes["aria-orientation"] = "horizontal";
        attributes["aria-valuemin"] = "1";
        attributes["aria-valuemax"] = Count(count);
        attributes["aria-valuenow"] = Count(value + 1);

        if (valueText is not null)
            attributes["aria-valuetext"] = valueText;

        return attributes;
    }

    /// <summary>
    /// A slider's value in words: "Play 3 of 9", and what that one was after a colon when there are
    /// words for it ("Play 3 of 9: 3rd &amp; 4 at PHI 34 · 16-yard pass").
    /// </summary>
    public static string ValueText(string noun, int index, int count, string? words)
    {
        var at = $"{noun} {Count(index + 1)} of {Count(count)}";
        return words is null ? at : $"{at}: {words}";
    }

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);
}
