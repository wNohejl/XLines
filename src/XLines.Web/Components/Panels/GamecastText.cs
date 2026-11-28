using XLines.Core.Analytics;
using XLines.Core.Entities;
using XLines.Data.Gamecast;

namespace XLines.Web.Components.Panels;

/// <summary>
/// What the Gamecast window says and reads off a game, as functions of the game alone: the title's
/// period and clock, the field's label and the side with the ball, a span in words, a side's
/// timeouts, and whether the clock names a break. Nothing here reads the panel.
/// </summary>
public static class GamecastText
{
    /// <summary>
    /// The period and the clock as two tags — "Q3", "4:12" — when PlayState's reading ends in
    /// the clock; one tag otherwise ("Halftime", "End of 3rd"), as the period, with no clock to run.
    /// </summary>
    public static (string? Period, string? Clock) ClockParts(Game game)
    {
        if (PlayState.Clock(game) is not { } reading)
            return (null, null);

        var clock = game.DisplayClock?.Trim();
        if (!string.IsNullOrEmpty(clock) && reading.EndsWith(" " + clock, StringComparison.Ordinal))
            return (reading[..^(clock.Length + 1)], clock);

        return (reading, null);
    }

    public static bool? HomeBall(GamecastHeader h)
        => h.PossessionTeamId is not { } id ? null
            : id == h.Home.Id ? true
            : id == h.Away.Id ? false
            : null;

    /// <summary>The field in words: "PHI ball, 2nd and 6 at WSH 34", or what the field shows when nobody has the ball.</summary>
    public static string FieldLabel(Game game, string? situation)
        => situation is not null
            ? $"Field: {situation.Replace("&", "and", StringComparison.Ordinal)}"
            : $"Field: {game.AwayTeam?.Abbrev} on the left, {game.HomeTeam?.Abbrev} on the right; no ball spotted";

    /// <summary>"45 seconds", "2 minutes".</summary>
    public static string Span(TimeSpan span)
    {
        if (span < TimeSpan.FromSeconds(90))
        {
            var seconds = (int)Math.Round(span.TotalSeconds);
            return seconds == 1 ? "second" : $"{seconds} seconds";
        }

        return $"{(int)Math.Round(span.TotalMinutes)} minutes";
    }

    /// <summary>"WSH, 2 timeouts left", "WSH, 1 timeout left", "WSH, no timeouts left".</summary>
    public static string TimeoutsLabel(string abbrev, int left) => left switch
    {
        0 => $"{abbrev}, no timeouts left",
        1 => $"{abbrev}, 1 timeout left",
        _ => $"{abbrev}, {left} timeouts left"
    };

    /// <summary>A stoppage the detail line names — halftime, the end of a quarter — when nothing is meant to be happening.</summary>
    public static bool IsBreak(Game game)
        => game.StatusDetail is { } d
           && (d.Contains("Halftime", StringComparison.OrdinalIgnoreCase)
               || d.StartsWith("End", StringComparison.OrdinalIgnoreCase)
               || d.Contains("Delayed", StringComparison.OrdinalIgnoreCase));
}
