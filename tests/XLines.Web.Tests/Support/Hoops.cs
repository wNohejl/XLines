using XLines.Data.Gamecast;

namespace XLines.Web.Tests.Support;

/// <summary>
/// Basketball plays for the Gamecast's tests, in the shape the feed stores ESPN's NBA plays:
/// invented players and scores, no drives, a shot's place in feet in its side's own half
/// (<see cref="GamecastPlay.CoordX"/> across, <see cref="GamecastPlay.CoordY"/> out from the hoop),
/// and a free throw with no place. The sides are <see cref="FakeGamecastData"/>'s: home 1, away 2.
/// </summary>
public static class Hoops
{
    public const int Home = FakeGamecastData.HomeId;
    public const int Away = FakeGamecastData.AwayId;

    /// <summary>A field goal: two points unless <paramref name="points"/> says three.</summary>
    public static GamecastPlay Shot(long sequence, int team, bool made, int? x, int? y,
        int points = 2, string? text = null, string type = "Jump Shot", int period = 1, string? clock = "10:00",
        int home = 0, int away = 0, double? win = null)
        => Play(sequence, type, text ?? $"Kit Arden {(made ? "makes" : "misses")} {(points == 3 ? "24-foot three point jumper" : "12-foot jumper")}",
            team, period, clock, home, away, win) with
        {
            IsShot = true,
            IsScoring = made,
            ScoreValue = made ? points : 0,
            PointsAttempted = points,
            CoordX = x,
            CoordY = y,
        };

    /// <summary>A free throw, which ESPN places nowhere.</summary>
    public static GamecastPlay FreeThrow(long sequence, int team, bool made, int period = 1, string? clock = "9:00",
        int home = 0, int away = 0, string which = "1 of 2")
        => Play(sequence, $"Free Throw - {which}", $"Lena Voss {(made ? "makes" : "misses")} free throw {which}",
            team, period, clock, home, away, null) with
        {
            IsShot = true,
            IsScoring = made,
            ScoreValue = made ? 1 : 0,
            PointsAttempted = 1,
        };

    /// <summary>Any other play: a rebound, a turnover, a timeout.</summary>
    public static GamecastPlay Play(long sequence, string type, string text, int? team = null, int period = 1, string? clock = "10:00",
        int? home = 0, int? away = 0, double? win = null)
        => FakeGamecastData.Play(sequence, null, text) with
        {
            Type = type,
            Period = period,
            Clock = clock,
            ClockSeconds = null,
            TeamId = team,
            HomeScore = home,
            AwayScore = away,
            HomeWinPct = win,
            Yardage = null,
            IsScoring = false,
        };
}
