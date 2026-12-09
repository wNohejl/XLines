using System.Text.RegularExpressions;

namespace XLines.Web.Components.Snippets;

/// <summary>
/// Where across the field a play went, read from ESPN's sentence: the field graphic's play map
/// bends each play toward it, so a drive reads as the ball moving down the field and across it.
///
/// <para>
/// ESPN's play-by-play names the direction of nearly every snap, in the gamebook's own words and
/// from the <b>offence's</b> point of view: a pass is "pass short left", "pass deep middle", "pass
/// incomplete short right"; a carry is "left end", "left tackle", "left guard", "up the middle",
/// "right guard", "right tackle", "right end", a scramble "scrambles left end"; a kneel "kneels".
/// In the final checked (game 2049) every pass and every run carried one. The first of them in the
/// sentence is the play's: the words after it are a penalty's or a return's.
/// </para>
///
/// <para>
/// The lane is a lateral in [−1, 1] across the field's width, −1 the offence's left sideline and 1
/// its right, so which way is up on the screen is the drawing's business
/// (<see cref="GamecastTelemetry.LaneY"/>), not this. A pass to either side sits outside the
/// numbers (<see cref="PassWide"/>); a carry by its gap, the end widest. A pass also says how far
/// it was thrown, short or deep — what an incompletion, which has no end spot, is drawn by. Null
/// when the sentence names no direction: a sack, a punt, a penalty, a play described in other
/// words; the map then keeps the play on its snap's row.
/// </para>
/// </summary>
public static partial class PlayLanes
{
    /// <summary>A pass thrown left or right: outside the numbers.</summary>
    public const double PassWide = 0.75;

    /// <summary>A carry round either end.</summary>
    public const double EndLane = 0.7;

    /// <summary>A carry off either tackle.</summary>
    public const double TackleLane = 0.42;

    /// <summary>A carry off either guard.</summary>
    public const double GuardLane = 0.2;

    /// <summary>The lane the sentence names, or null when it names none.</summary>
    public static PlayLane? Of(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var match = Direction().Match(text);
        if (!match.Success)
            return null;

        if (match.Groups["pside"].Success)
        {
            var depth = match.Groups["depth"].Value.Equals("deep", StringComparison.OrdinalIgnoreCase) ? PassDepth.Deep : PassDepth.Short;
            return new PlayLane(Signed(match.Groups["pside"].Value, PassWide), depth);
        }

        if (match.Groups["rside"].Success)
        {
            var width = match.Groups["gap"].Value.ToLowerInvariant() switch
            {
                "end" => EndLane,
                "tackle" => TackleLane,
                _ => GuardLane,
            };

            return new PlayLane(Signed(match.Groups["rside"].Value, width), null);
        }

        // "up the middle", "kneels": the centre of the field.
        return new PlayLane(0, null);
    }

    private static double Signed(string side, double width)
        => side.ToLowerInvariant() switch
        {
            "left" => -width,
            "right" => width,
            _ => 0,
        };

    [GeneratedRegex(
        @"\b(?:pass(?:\s+incomplete)?\s+(?<depth>short|deep)\s+(?<pside>left|middle|right)|(?<rside>left|right)\s+(?<gap>end|tackle|guard)|up\s+the\s+middle|kneels)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Direction();
}

/// <summary>How far a pass was thrown, as ESPN's sentence says it.</summary>
public enum PassDepth
{
    /// <summary>"pass short …": under about fifteen yards in the air.</summary>
    Short,

    /// <summary>"pass deep …": beyond it.</summary>
    Deep,
}

/// <summary>
/// A play's lane: <see cref="Lateral"/> in [−1, 1] from the offence's left sideline to its right,
/// and for a pass how far it was thrown (null for anything else).
/// </summary>
public sealed record PlayLane(double Lateral, PassDepth? Depth);
