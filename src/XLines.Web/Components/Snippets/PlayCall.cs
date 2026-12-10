using System.Text.RegularExpressions;
using XLines.Data.Gamecast;

namespace XLines.Web.Components.Snippets;

/// <summary>
/// What the field calls on the turf once a play's ball has landed — "Touchdown", "First down",
/// "Interception" — the way a broadcast or ESPN's Gamecast names the moment, read from the play's
/// type and flags as the telemetry already reads them (<see cref="GamecastTelemetry.DriveArcs"/>,
/// <see cref="GamecastTelemetry.FirstDownOn"/>, <see cref="PlayHeadline"/>), never a new read.
///
/// <para>
/// Only the moments worth stopping on are called: a score, a turnover, a sack, a kick, a flag and
/// a first down. A routine gain or an incompletion is left uncalled, so the call-out keeps its
/// weight. The words are in the desk's sentence case, not a broadcast's capitals (the house rule
/// on type). The order is the order a broadcast would pick when a play is two things: a flag that
/// wiped the play out is the penalty; a score is the score, whoever scored it; then the ball
/// changing hands; then the kicks; then a sack; then a first down earned.
/// </para>
/// </summary>
public static partial class PlayCalls
{
    /// <summary>
    /// The call for <paramref name="play"/>, the offence's ball on the home side's when
    /// <paramref name="homeOffence"/>; null when the play is not one the field calls, or is not
    /// the offence moving the ball (a timeout, the end of a period, a kickoff that did not score).
    /// </summary>
    public static PlayCall? For(GamecastPlay play, bool homeOffence)
    {
        ArgumentNullException.ThrowIfNull(play);

        var type = play.Type?.Trim() ?? string.Empty;
        var text = play.Text ?? string.Empty;

        if (type.Length == 0 && text.Length == 0)
            return null;

        if (Has(type, "Timeout") || Has(type, "Two-minute warning")
            || type.StartsWith("End ", StringComparison.OrdinalIgnoreCase))
            return null;

        // A kickoff is not the offence moving the ball — unless it scored: a kickoff returned for a
        // touchdown is called as the touchdown it was (below).
        if (Has(type, "Kickoff") && !play.IsScoring)
            return null;

        // A flag that wiped the play out is what happened, as the headline says it.
        if (play.IsPenalty && !play.IsScoring && (NoPlay().IsMatch(text) || Nullified().IsMatch(text)))
            return new PlayCall(PlayCallKind.Penalty, "Penalty", PlayCallTone.Plain);

        if (play.IsScoring)
        {
            // Two points to the defence: the offence's loss, so it is called in the turnover's ink.
            if (!Has(type, "Touchdown") && (Has(type, "Safety") || SafetyWord().IsMatch(text)))
                return new PlayCall(PlayCallKind.Safety, "Safety", PlayCallTone.Turnover);

            if (Has(type, "Field Goal") && !Has(type, "Missed") && !Has(type, "Blocked"))
                return new PlayCall(PlayCallKind.FieldGoal, "Field goal", PlayCallTone.Score);

            if (Has(type, "Touchdown") || Has(text, "touchdown"))
                return new PlayCall(PlayCallKind.Touchdown, "Touchdown", PlayCallTone.Score);
        }

        if (Has(type, "Field Goal"))
        {
            return Has(type, "Good")
                ? new PlayCall(PlayCallKind.FieldGoal, "Field goal", PlayCallTone.Score)
                : new PlayCall(PlayCallKind.FieldGoalMissed,
                    Has(type, "Blocked") ? "Field goal blocked" : "Field goal no good", PlayCallTone.Plain);
        }

        if (play.IsTurnover)
        {
            if (Has(type, "Interception") || Intercepted().IsMatch(text))
                return new PlayCall(PlayCallKind.Interception, "Interception", PlayCallTone.Turnover);

            if (Has(type, "Fumble") || Fumbles().IsMatch(text))
                return new PlayCall(PlayCallKind.Fumble, "Fumble", PlayCallTone.Turnover);

            if (Has(type, "Punt"))
                return new PlayCall(PlayCallKind.Punt, Has(type, "Blocked") ? "Punt blocked" : "Muffed punt", PlayCallTone.Turnover);
        }

        if (Has(type, "Punt"))
            return Has(type, "Blocked")
                ? new PlayCall(PlayCallKind.Punt, "Punt blocked", PlayCallTone.Turnover)
                : new PlayCall(PlayCallKind.Punt, "Punt", PlayCallTone.Plain);

        if (TurnedOverOnDowns(play, homeOffence))
            return new PlayCall(PlayCallKind.TurnoverOnDowns, "Turnover on downs", PlayCallTone.Turnover);

        if (play.IsTurnover)
            return new PlayCall(PlayCallKind.Turnover, "Turnover", PlayCallTone.Turnover);

        if (Has(type, "Sack"))
            return new PlayCall(PlayCallKind.Sack, "Sack", PlayCallTone.Plain);

        if (Has(type, "Penalty"))
            return new PlayCall(PlayCallKind.Penalty, "Penalty", PlayCallTone.Plain);

        if (GamecastTelemetry.FirstDownOn(play, homeOffence) is not null)
            return new PlayCall(PlayCallKind.FirstDown, "First down", PlayCallTone.Plain);

        return null;
    }

    /// <summary>
    /// A fourth-down snap that left the offence short and without the ball: the side with it
    /// changed between the snap and the spot when the store says both, else the play gained less
    /// than it needed. A kick, a score, a turnover and a flag are called as what they were first.
    /// </summary>
    private static bool TurnedOverOnDowns(GamecastPlay play, bool homeOffence)
    {
        if (play.Start is not { Down: 4 } from || play.IsScoring || play.IsTurnover || play.IsPenalty)
            return false;

        if (from.TeamId is { } had && play.End?.TeamId is { } has)
            return had != has;

        if (from.Distance is not { } needed || from.YardLine is not { } a || play.End?.YardLine is not { } b)
            return false;

        var gained = homeOffence ? b - a : a - b;
        return gained < needed;
    }

    private static bool Has(string text, string part) => text.Contains(part, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"\bNo Play\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NoPlay();

    [GeneratedRegex(@"\bNULLIFIED\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Nullified();

    // Case-sensitive, as PlayHeadline's: a lower-case "safety" is a position.
    [GeneratedRegex(@"\b(SAFETY|Safety)\b", RegexOptions.CultureInvariant)]
    private static partial Regex SafetyWord();

    [GeneratedRegex(@"\bINTERCEPTED\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Intercepted();

    [GeneratedRegex(@"\bFUMBLES\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Fumbles();
}

/// <summary>What a play is called on the field (<see cref="PlayCalls.For"/>).</summary>
public enum PlayCallKind
{
    Touchdown,
    FieldGoal,
    FieldGoalMissed,
    Safety,
    Interception,
    Fumble,
    Turnover,
    TurnoverOnDowns,
    Punt,
    Sack,
    Penalty,
    FirstDown,
}

/// <summary>
/// The weight a call is set in: a score in the positive state's ink, the ball given away (or two
/// points given up) in the negative's, anything else the primary ink. Words first, ink second.
/// </summary>
public enum PlayCallTone
{
    Plain,
    Score,
    Turnover,
}

/// <summary>A play's call: what it was, the words on the turf, and the weight they are set in.</summary>
public sealed record PlayCall(PlayCallKind Kind, string Text, PlayCallTone Tone);
