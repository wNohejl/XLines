using System.Globalization;
using System.Text.RegularExpressions;
using XLines.Core.Analytics;
using XLines.Data.Gamecast;

namespace XLines.Web.Components.Snippets;

/// <summary>
/// The short label a basketball play's row leads with — "3PT made · 23 ft", "Layup missed",
/// "Free throw 1 of 2 made", "Defensive rebound", "Turnover", "Shooting foul", "Timeout" — so the
/// log scans down its first words as football's does (<see cref="PlayHeadline"/>), with ESPN's
/// sentence beneath for who.
///
/// <para>
/// Read from ESPN's type text first ("Jump Shot", "Driving Layup Shot", "Cutting Dunk Shot",
/// "Free Throw - 1 of 2", "Defensive Rebound", "Lost Ball Turnover", "Shooting Foul",
/// "Full Timeout", "End Period", "Jumpball"), the play's flags second (<see cref="GamecastPlay.IsShot"/>,
/// <see cref="GamecastPlay.PointsAttempted"/>, <see cref="GamecastPlay.IsScoring"/>), and the
/// sentence only for what neither says: the distance ("23-foot"), a three ESPN typed as a jump
/// shot ("three point jumper"), a block ("X blocks Y's layup") and whether a shot went in when the
/// flags are silent ("makes", "misses"). A shot's kind is named by the most telling word in the
/// type — a dunk before a layup, a layup before a jumper — because ESPN stacks them ("Driving
/// Floating Jump Shot"). Sentence case, the desk's own voice. Null for a type this does not know,
/// and the row then draws no headline rather than a guess.
/// </para>
/// </summary>
public static partial class CourtHeadline
{
    /// <summary>The play's headline, or null when there is nothing worth heading it with.</summary>
    public static string? For(GamecastPlay play)
    {
        ArgumentNullException.ThrowIfNull(play);

        var type = play.Type?.Trim() ?? string.Empty;
        var text = play.Text ?? string.Empty;
        var lower = type.ToLowerInvariant();

        if (IsFreeThrow(play))
        {
            var which = FreeThrowOf().Match(type) is { Success: true } m ? $" {m.Groups["n"].Value} of {m.Groups["of"].Value}" : null;
            var technical = lower.Contains("technical", StringComparison.Ordinal) ? "Technical free throw" : "Free throw";
            return $"{technical}{which} {(Made(play) ? "made" : "missed")}";
        }

        if (IsFieldGoal(play))
        {
            var kind = ShotKind(play);
            var outcome = Blocked().IsMatch(text) ? "blocked" : Made(play) ? "made" : "missed";
            return Distance(play) is { } feet
                ? $"{kind} {outcome} · {feet.ToString(CultureInfo.InvariantCulture)} ft"
                : $"{kind} {outcome}";
        }

        if (type.Length == 0)
            return null;

        if (lower.Contains("rebound", StringComparison.Ordinal))
        {
            return lower.Contains("offensive", StringComparison.Ordinal) ? "Offensive rebound"
                : lower.Contains("defensive", StringComparison.Ordinal) ? "Defensive rebound"
                : "Rebound";
        }

        if (lower.Contains("turnover", StringComparison.Ordinal) || play.IsTurnover)
            return Steal().IsMatch(text) ? "Turnover · steal" : "Turnover";

        if (lower.Contains("foul", StringComparison.Ordinal))
            return Sentence(type);

        if (lower.Contains("timeout", StringComparison.Ordinal))
            return "Timeout";

        if (lower.Contains("jumpball", StringComparison.Ordinal) || lower.Contains("jump ball", StringComparison.Ordinal))
            return "Jump ball";

        if (lower.StartsWith("end period", StringComparison.Ordinal) || lower.StartsWith("end game", StringComparison.Ordinal))
        {
            if (lower.StartsWith("end game", StringComparison.Ordinal))
                return "End of game";
            return play.Period is { } p ? $"End of {Lower(Periods.Name(GamecastSports.Nba, p))}" : "End of period";
        }

        if (lower.Contains("substitution", StringComparison.Ordinal))
            return "Substitution";

        if (lower.Contains("violation", StringComparison.Ordinal))
            return Sentence(type);

        return null;
    }

    /// <summary>A free throw: ESPN types it "Free Throw - 1 of 2", "Free Throw - Technical", and worth one.</summary>
    public static bool IsFreeThrow(GamecastPlay play)
    {
        ArgumentNullException.ThrowIfNull(play);
        return (play.Type?.TrimStart().StartsWith("Free Throw", StringComparison.OrdinalIgnoreCase) ?? false)
               || (play.IsShot && play.PointsAttempted == 1);
    }

    /// <summary>A field goal: a shot that is not a free throw — flagged by the feed, or a shot's type where the flag is not set.</summary>
    public static bool IsFieldGoal(GamecastPlay play)
    {
        ArgumentNullException.ThrowIfNull(play);
        if (IsFreeThrow(play))
            return false;

        if (play.IsShot)
            return true;

        // A "Shot Clock Turnover" names a shot and is none.
        var type = play.Type ?? string.Empty;
        return play.PointsAttempted is 2 or 3
               || (ShotWord().IsMatch(type) && !NotAShot().IsMatch(type));
    }

    /// <summary>Whether a field goal was worth three: what it was attempted for, else the sentence's "three point".</summary>
    public static bool IsThree(GamecastPlay play)
    {
        ArgumentNullException.ThrowIfNull(play);
        return play.PointsAttempted == 3
               || (play.PointsAttempted is null or 0 && ThreeWords().IsMatch(play.Text ?? string.Empty));
    }

    /// <summary>Whether a shot went in: the scoring flag, else the sentence's "makes".</summary>
    public static bool Made(GamecastPlay play)
    {
        ArgumentNullException.ThrowIfNull(play);
        return play.IsScoring || (play.ScoreValue is > 0) || Makes().IsMatch(play.Text ?? string.Empty);
    }

    /// <summary>
    /// Whether a field goal was blocked: a miss whose sentence has the word "blocks" ("Ivo Marsh
    /// blocks Kit Arden 's 20-foot jumper"). The one test the court's flight and its call-out share
    /// (<see cref="CourtFlight"/>, <see cref="CourtCall"/>), so the ball is stopped short exactly
    /// when the block is called.
    /// </summary>
    public static bool IsBlocked(GamecastPlay play)
    {
        ArgumentNullException.ThrowIfNull(play);
        return IsFieldGoal(play) && !Made(play) && BlocksWord().IsMatch(play.Text ?? string.Empty);
    }

    /// <summary>The distance the sentence gives a shot, in feet: "23-foot" is 23. Null where it gives none.</summary>
    public static int? Distance(GamecastPlay play)
    {
        ArgumentNullException.ThrowIfNull(play);
        return Feet().Match(play.Text ?? string.Empty) is { Success: true } m
               && int.TryParse(m.Groups["ft"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var feet)
            ? feet
            : null;
    }

    /// <summary>Who took the shot, as the sentence names them before "makes" or "misses"; null where it names nobody that way.</summary>
    public static string? Who(GamecastPlay play)
    {
        ArgumentNullException.ThrowIfNull(play);
        var text = play.Text ?? string.Empty;

        if (Blocked().Match(text) is { Success: true } b)
            return b.Groups["who"].Value.Trim();

        return Shooter().Match(text) is { Success: true } m ? m.Groups["who"].Value.Trim() : null;
    }

    /// <summary>
    /// A shot's kind, by the most telling word in its type: "3PT" for a three whatever its type,
    /// then a dunk, a layup, a hook, a tip, a floater, an alley-oop, a jumper; "Shot" otherwise.
    /// </summary>
    public static string ShotKind(GamecastPlay play)
    {
        ArgumentNullException.ThrowIfNull(play);
        if (IsThree(play))
            return "3PT";

        var words = $"{play.Type} {play.Text}".ToLowerInvariant();
        return words switch
        {
            _ when words.Contains("dunk", StringComparison.Ordinal) => "Dunk",
            _ when words.Contains("alley oop", StringComparison.Ordinal) => "Alley-oop",
            _ when words.Contains("layup", StringComparison.Ordinal) => "Layup",
            _ when words.Contains("hook", StringComparison.Ordinal) => "Hook shot",
            _ when words.Contains("tip", StringComparison.Ordinal) => "Tip shot",
            _ when words.Contains("floating", StringComparison.Ordinal) || words.Contains("floater", StringComparison.Ordinal) => "Floater",
            _ when words.Contains("jump", StringComparison.Ordinal) || words.Contains("fadeaway", StringComparison.Ordinal) => "Jumper",
            _ => "Shot",
        };
    }

    private static string Sentence(string type)
    {
        var lower = type.Trim().ToLowerInvariant();
        return lower.Length == 0 ? lower : char.ToUpperInvariant(lower[0]) + lower[1..];
    }

    private static string Lower(string words)
        => words.Length == 0 ? words : char.ToLowerInvariant(words[0]) + words[1..];

    [GeneratedRegex(@"(?<n>\d+)\s+of\s+(?<of>\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex FreeThrowOf();

    [GeneratedRegex(@"(?<ft>\d{1,2})-foot", RegexOptions.IgnoreCase)]
    private static partial Regex Feet();

    [GeneratedRegex(@"\bthree[- ]point", RegexOptions.IgnoreCase)]
    private static partial Regex ThreeWords();

    [GeneratedRegex(@"\bmakes\b", RegexOptions.IgnoreCase)]
    private static partial Regex Makes();

    [GeneratedRegex(@"^(?<who>.+?)\s+(makes|misses)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Shooter();

    [GeneratedRegex(@"\bblocks\s+(?<who>.+?)\s*'s\b", RegexOptions.IgnoreCase)]
    private static partial Regex Blocked();

    [GeneratedRegex(@"\bsteals?\b", RegexOptions.IgnoreCase)]
    private static partial Regex Steal();

    [GeneratedRegex(@"\bblocks\b", RegexOptions.IgnoreCase)]
    private static partial Regex BlocksWord();

    [GeneratedRegex(@"\b(shot|dunk|layup|jumper|hook|tip)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ShotWord();

    [GeneratedRegex(@"turnover|foul|violation|rebound|timeout|clock", RegexOptions.IgnoreCase)]
    private static partial Regex NotAShot();
}
