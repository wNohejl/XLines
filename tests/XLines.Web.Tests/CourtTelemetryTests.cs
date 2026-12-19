using XLines.Core.Entities;
using XLines.Data.CrossReference;
using XLines.Data.Gamecast;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The basketball Gamecast's arithmetic: where ESPN's place lands on the drawn court for either
/// side, kept on the court; what a play is headed in the log; which shots are drawn and how each
/// side shot; the line under the court; the big swings named on it; and the two teams compared
/// and the leaders, from a box in the NBA's keys. Every play and line is invented.
/// </summary>
public class CourtTelemetryTests
{
    private static readonly GamecastHeader Header = FakeGamecastData.Live("nba");

    // ---- Where a shot lands ---------------------------------------------------------------

    [Fact]
    public void The_hoop_lands_on_each_side_s_own_basket()
    {
        // The court starts 5 units in (the strip behind the left baseline) and 1 down.
        Assert.Equal((93.75, 26d), CourtGeometry.Place(25, 0, home: true));
        Assert.Equal((10.25, 26d), CourtGeometry.Place(25, 0, home: false));
    }

    [Fact]
    public void A_corner_three_lands_in_the_corner_on_the_shooter_s_same_hand_for_either_side()
    {
        // (2, 1) is a 23-foot corner three. The home side attacks rightward, so its frame lands as
        // read; the away side's is turned a half turn onto the left basket, not mirrored.
        var home = CourtGeometry.Place(2, 1, home: true);
        var away = CourtGeometry.Place(2, 1, home: false);

        Assert.Equal((92.75, 3d), home);
        Assert.Equal((11.25, 49d), away);

        // The same distance from each side's hoop: a half turn moves nothing nearer.
        static double From((double X, double Y) at, (double X, double Y) hoop) => Math.Round(Math.Sqrt(Math.Pow(at.X - hoop.X, 2) + Math.Pow(at.Y - hoop.Y, 2)), 6);
        Assert.Equal(From(home, (93.75, 26)), From(away, (10.25, 26)));
    }

    [Fact]
    public void A_heave_from_the_back_court_is_brought_to_half_court_and_a_shot_past_the_lines_inside_them()
    {
        Assert.Equal(CourtGeometry.X(CourtGeometry.HalfCourt), CourtGeometry.Place(25, 70, home: true).X);
        Assert.Equal(CourtGeometry.X(CourtGeometry.HalfCourt), CourtGeometry.Place(25, 70, home: false).X);

        var (x, y) = CourtGeometry.Place(-3, -9, home: false);
        Assert.Equal(CourtGeometry.X(CourtGeometry.Inset), x, 6);
        Assert.Equal(CourtGeometry.Y(CourtGeometry.Breadth - CourtGeometry.Inset), y, 6);
    }

    [Theory]
    [InlineData(2, 1, true)]
    [InlineData(25, 60, true)]
    [InlineData(-214748340, -214748365, false)]
    [InlineData(null, 4, false)]
    [InlineData(25, null, false)]
    public void ESPN_s_no_place_sentinel_and_a_missing_figure_are_not_a_place(int? x, int? y, bool located)
        => Assert.Equal(located, CourtGeometry.Located(x, y));

    [Fact]
    public void The_three_point_line_runs_straight_down_each_corner_and_arcs_toward_the_court()
    {
        // Left end: from the baseline (x 5) along y 4 (three feet in from the sideline), the arc
        // drawn clockwise toward the court; the right end is its mirror, counter-clockwise.
        Assert.StartsWith("M 5 4 L ", CourtGeometry.Left.Three);
        Assert.Contains(" 0 0 1 ", CourtGeometry.Left.Three);
        Assert.StartsWith("M 99 4 L ", CourtGeometry.Right.Three);
        Assert.Contains(" 0 0 0 ", CourtGeometry.Right.Three);
        Assert.Equal(19, CourtGeometry.Left.LaneWidth);
        Assert.Equal(CourtGeometry.X(CourtGeometry.Length - CourtGeometry.FreeThrowLine), CourtGeometry.Right.LaneX);
    }

    // ---- What a play is headed --------------------------------------------------------------

    [Theory]
    [InlineData("Jump Shot", "Kit Arden makes 14-foot jumper (Lena Voss assists)", true, 2, true, "Jumper made · 14 ft")]
    [InlineData("Jump Shot", "Tobin Reyes misses 23-foot three point jumper", true, 3, false, "3PT missed · 23 ft")]
    [InlineData("Step Back Jump Shot", "Tobin Reyes makes 26-foot step back jumpshot", true, 3, true, "3PT made · 26 ft")]
    [InlineData("Driving Layup Shot", "Ivo Marsh misses driving layup", true, 2, false, "Layup missed")]
    [InlineData("Cutting Dunk Shot", "Ivo Marsh makes cutting dunk (Kit Arden assists)", true, 2, true, "Dunk made")]
    [InlineData("Driving Floating Jump Shot", "Lena Voss misses 9-foot driving floating jump shot", true, 2, false, "Floater missed · 9 ft")]
    [InlineData("Free Throw - 1 of 2", "Lena Voss makes free throw 1 of 2", true, 1, true, "Free throw 1 of 2 made")]
    [InlineData("Free Throw - 2 of 2", "Lena Voss misses free throw 2 of 2", true, 1, false, "Free throw 2 of 2 missed")]
    [InlineData("Defensive Rebound", "Ivo Marsh defensive rebound", false, 0, false, "Defensive rebound")]
    [InlineData("Offensive Rebound", "Ivo Marsh offensive rebound", false, 0, false, "Offensive rebound")]
    [InlineData("Lost Ball Turnover", "Kit Arden lost ball turnover (Tobin Reyes steals)", false, 0, false, "Turnover · steal")]
    [InlineData("Shot Clock Turnover", "Team shot clock turnover", false, 0, false, "Turnover")]
    [InlineData("Shooting Foul", "Tobin Reyes shooting foul", false, 0, false, "Shooting foul")]
    [InlineData("Substitution", "Ivo Marsh enters the game for Lena Voss", false, 0, false, "Substitution")]
    [InlineData("Full Timeout", "Home full timeout", false, 0, false, "Timeout")]
    [InlineData("End Period", "End of the 1st Quarter", false, 0, false, "End of 1st quarter")]
    [InlineData("Jumpball", "Ivo Marsh vs. Tobin Reyes (Kit Arden gains possession)", false, 0, false, "Jump ball")]
    [InlineData("Something New", "A play no table knows", false, 0, false, null)]
    public void A_basketball_play_is_headed_from_its_type_then_its_flags_then_its_sentence(
        string type, string text, bool shot, int points, bool made, string? headline)
    {
        var play = Hoops.Play(1, type, text, Hoops.Home) with
        {
            IsShot = shot,
            PointsAttempted = points,
            IsScoring = made,
            IsTurnover = type.Contains("Turnover", StringComparison.Ordinal),
        };

        Assert.Equal(headline, CourtHeadline.For(play));
    }

    [Fact]
    public void The_end_of_an_overtime_and_a_blocked_shot_are_said_as_such()
    {
        Assert.Equal("End of overtime", CourtHeadline.For(Hoops.Play(1, "End Period", "End of the 1st Overtime", period: 5)));

        var blocked = Hoops.Shot(2, Hoops.Home, made: false, 25, 2, text: "Ivo Marsh blocks Kit Arden 's 3-foot layup", type: "Layup Shot");
        Assert.Equal("Layup blocked · 3 ft", CourtHeadline.For(blocked));
        Assert.Equal("Kit Arden", CourtHeadline.Who(blocked));
    }

    [Fact]
    public void Who_is_the_name_before_makes_or_misses()
    {
        Assert.Equal("Kit Arden", CourtHeadline.Who(Hoops.Shot(1, Hoops.Away, true, 11, 14, text: "Kit Arden makes 14-foot jumper (Lena Voss assists)")));
        Assert.Null(CourtHeadline.Who(Hoops.Play(2, "Full Timeout", "Home full timeout")));
    }

    // ---- The shots drawn, and how each side shot ------------------------------------------------

    private static List<GamecastPlay> Game() =>
    [
        Hoops.Shot(1, Hoops.Away, made: true, 11, 14, away: 2),                          // away two, made
        Hoops.Shot(2, Hoops.Home, made: false, 3, 4, points: 3, away: 2),                 // home three, missed
        Hoops.Shot(3, Hoops.Home, made: true, 25, 26, points: 3, home: 3, away: 2),       // home three, made
        Hoops.FreeThrow(4, Hoops.Away, made: true, home: 3, away: 3),                      // not drawn, counted
        Hoops.FreeThrow(5, Hoops.Away, made: false, home: 3, away: 3, which: "2 of 2"),
        Hoops.Shot(6, Hoops.Home, made: true, -214748340, -214748365, home: 5, away: 3),   // no place: counted, not drawn
        Hoops.Shot(7, 99, made: true, 20, 10, home: 5, away: 3),                           // neither side
        Hoops.Shot(8, Hoops.Away, made: false, 30, 8, period: 2, clock: "7:30", home: 5, away: 3),
        Hoops.Play(9, "Defensive Rebound", "Ivo Marsh defensive rebound", Hoops.Home, period: 2, home: 5, away: 3),
    ];

    [Fact]
    public void Only_field_goals_ESPN_placed_for_either_side_are_drawn_each_at_its_side_s_basket()
    {
        var shots = CourtTelemetry.Shots(Game(), Hoops.Home, Hoops.Away);

        Assert.Equal(new long[] { 1, 2, 3, 8 }, shots.Select(s => s.Sequence).ToArray());
        Assert.Equal(new[] { false, true, true, false }, shots.Select(s => s.Home).ToArray());
        Assert.Equal(new[] { true, false, true, false }, shots.Select(s => s.Made).ToArray());
        Assert.Equal(new[] { false, true, true, false }, shots.Select(s => s.Three).ToArray());

        // Away at the left basket, home at the right.
        Assert.All(shots.Where(s => s.Home), s => Assert.True(s.X > CourtGeometry.X(CourtGeometry.HalfCourt)));
        Assert.All(shots.Where(s => !s.Home), s => Assert.True(s.X < CourtGeometry.X(CourtGeometry.HalfCourt)));
    }

    [Fact]
    public void Each_side_s_shooting_counts_every_field_goal_and_its_free_throws_over_the_period_shown()
    {
        var (away, home) = CourtTelemetry.Totals(Game(), Hoops.Home, Hoops.Away);

        Assert.Equal(new ShotTotals(1, 2, 0, 0, 1, 2), away);
        Assert.Equal(new ShotTotals(2, 3, 1, 2, 0, 0), home);
        Assert.Equal("FG 1–2 · 3PT 0–0 · FT 1–2", CourtTelemetry.TotalsLine(away));
        Assert.Equal("FG 2–3 · 3PT 1–2", CourtTelemetry.TotalsLine(home));

        var (secondAway, _) = CourtTelemetry.Totals(Game(), Hoops.Home, Hoops.Away, period: 2);
        Assert.Equal(new ShotTotals(0, 1, 0, 0, 0, 0), secondAway);
    }

    [Fact]
    public void The_period_filter_offers_the_quarters_always_and_OT_once_an_overtime_is_played()
    {
        Assert.Equal(new[] { "All", "Q1", "Q2", "Q3", "Q4" }, CourtTelemetry.PeriodOptions(Game()).Select(o => o.Label).ToArray());

        var overtime = Game().Append(Hoops.Play(10, "Jumpball", "Jump ball", period: 6)).ToList();
        Assert.Equal("OT", CourtTelemetry.PeriodOptions(overtime)[^1].Label);

        Assert.True(CourtTelemetry.InPeriod(6, CourtTelemetry.Overtime));
        Assert.True(CourtTelemetry.InPeriod(5, CourtTelemetry.Overtime));
        Assert.False(CourtTelemetry.InPeriod(4, CourtTelemetry.Overtime));
        Assert.True(CourtTelemetry.InPeriod(null, CourtTelemetry.AllPeriods));
    }

    [Fact]
    public void A_shot_in_a_line_says_when_who_what_how_far_the_score_and_a_notable_swing()
    {
        var shot = Hoops.Shot(3, Hoops.Away, made: true, 3, 4, points: 3, text: "Kit Arden makes 23-foot three point jumper",
            clock: "4:12", period: 3, home: 50, away: 54);

        Assert.Equal("Q3 4:12 · Kit Arden · 3PT made · 23 ft · PHI 54–50 WSH · PHI +12 win",
            CourtTelemetry.ShotWords(shot, -12, "WSH", "PHI"));
        Assert.Equal("Q3 4:12 · Kit Arden · 3PT made · 23 ft · PHI 54–50 WSH",
            CourtTelemetry.ShotWords(shot, 2, "WSH", "PHI"));
    }

    [Fact]
    public void At_most_three_big_swings_are_named_on_the_court_the_biggest_the_lead_and_none_on_another()
    {
        var shots = new[]
        {
            new CourtShot(1, 11, 1, false, true, false, 20, 10),
            new CourtShot(2, 12, 1, false, true, false, 20, 40),
            new CourtShot(3, 13, 1, true, true, false, 80, 10),
            new CourtShot(4, 14, 1, true, true, false, 80, 40),
            new CourtShot(5, 15, 1, true, true, false, 80.2, 40.2),   // on the spot of 4, and bigger
            new CourtShot(6, 16, 1, true, true, false, 60, 26),       // a small swing: never named
        };
        var swings = new Dictionary<long, double> { [11] = -11, [12] = -25, [13] = 14, [14] = 28, [15] = 30, [16] = 6 };

        var labels = CourtTelemetry.SwingLabels(shots, swings, "WSH", "PHI");

        Assert.Equal(3, labels.Count);
        Assert.Equal(new long[] { 2, 3, 5 }, labels.Select(l => l.Sequence).ToArray());
        Assert.Equal("WSH +30", Assert.Single(labels, l => l.Lead).Text);

        // The second biggest ended on the spot of the biggest, so it is left off for the next.
        Assert.DoesNotContain(labels, l => l.Sequence == 4);
        Assert.DoesNotContain(labels, l => l.Sequence == 6);
    }

    // ---- The two teams compared, and the leaders ------------------------------------------------

    private static Dictionary<string, string> S(params (string Key, string Value)[] stats) => stats.ToDictionary(s => s.Key, s => s.Value);

    private static readonly BoxScoreLine Arden = new(31, "Kit Arden", "G", false, S(
        ("MIN", "34"), ("FG", "9-17"), ("3PT", "3-8"), ("FT", "2-2"), ("OREB", "1"), ("DREB", "4"), ("REB", "5"),
        ("AST", "7"), ("STL", "2"), ("BLK", "0"), ("TO", "3"), ("PF", "2"), ("PTS", "23")));

    private static readonly BoxScoreLine Voss = new(32, "Lena Voss", "F", false, S(
        ("MIN", "30"), ("FG", "4-10"), ("3PT", "0-2"), ("FT", "5-6"), ("OREB", "3"), ("DREB", "6"), ("REB", "9"),
        ("AST", "2"), ("STL", "0"), ("BLK", "0"), ("TO", "1"), ("PF", "4"), ("PTS", "13")));

    private static readonly BoxScoreLine Reyes = new(41, "Tobin Reyes", "G", true, S(
        ("MIN", "36"), ("FG", "11-20"), ("3PT", "4-9"), ("FT", "4-4"), ("OREB", "0"), ("DREB", "3"), ("REB", "3"),
        ("AST", "5"), ("STL", "1"), ("BLK", "0"), ("TO", "2"), ("PF", "1"), ("PTS", "30")));

    private static readonly BoxScoreLine Marsh = new(42, "Ivo Marsh", "C", true, S(
        ("MIN", "28"), ("FG", "5-8"), ("3PT", "0-0"), ("FT", "1-4"), ("OREB", "4"), ("DREB", "8"), ("REB", "12"),
        ("AST", "1"), ("STL", "0"), ("BLK", "3"), ("TO", "4"), ("PF", "3"), ("PTS", "11")));

    private static GameBoxScore Box() => new(new Game { Id = BoardRows.GameId }, [Reyes, Marsh], [Arden, Voss]);

    [Fact]
    public void The_box_s_shooting_rebounds_assists_and_turnovers_are_compared_away_first()
    {
        var rows = CourtTelemetry.Compare(Header, Game(), Box());

        Assert.Equal(new[] { "Field goals", "Threes", "Free throws", "Rebounds", "Assists", "Turnovers" }, rows.Select(r => r.Label).ToArray());

        var fg = rows[0];
        Assert.Equal("13/27 · 48%", fg.AwayText);
        Assert.Equal("16/28 · 57%", fg.HomeText);
        Assert.True(fg.HomeShare > fg.AwayShare);

        Assert.Equal(("14", "15"), (rows[3].AwayText, rows[3].HomeText));
        Assert.Equal(("9", "6"), (rows[4].AwayText, rows[4].HomeText));
        Assert.Equal(("4", "6"), (rows[5].AwayText, rows[5].HomeText));
        Assert.False(rows[5].HigherIsBetter);
    }

    [Fact]
    public void Without_a_box_the_shooting_and_the_turnovers_are_counted_from_the_plays()
    {
        var plays = Game();
        plays.Add(Hoops.Play(20, "Lost Ball Turnover", "Kit Arden lost ball turnover", Hoops.Away) with { IsTurnover = true });

        var rows = CourtTelemetry.Compare(Header, plays, null);

        Assert.Equal(new[] { "Field goals", "Threes", "Free throws", "Turnovers" }, rows.Select(r => r.Label).ToArray());
        Assert.Equal("1/2 · 50%", rows[0].AwayText);
        Assert.Equal("2/3 · 67%", rows[0].HomeText);
        Assert.Equal(("1", "0"), (rows[3].AwayText, rows[3].HomeText));
    }

    [Fact]
    public void The_leaders_are_points_rebounds_assists_steals_and_blocks_from_the_NBA_box()
    {
        var rows = GameLeadersModel.For(Box(), "nba");

        Assert.Equal(new[] { "Points", "Rebounds", "Assists", "Steals", "Blocks" }, rows.Select(r => r.Label).ToArray());

        var points = rows[0];
        Assert.Equal(("Kit Arden", "23", "9-17 FG, 3-8 3PT"), (points.Away!.Name, points.Away.Value, points.Away.Line));
        Assert.Equal(("Tobin Reyes", "30"), (points.Home!.Name, points.Home.Value));
        Assert.Equal("Ivo Marsh", rows[1].Home!.Name);

        // A count leads only above zero: no one on the away side blocked a shot.
        Assert.Null(rows[4].Away);
        Assert.Equal("Ivo Marsh", rows[4].Home!.Name);
    }

    [Fact]
    public void A_basketball_player_s_figures_are_points_rebounds_and_assists_whatever_the_position()
    {
        Assert.Equal("23 pts, 5 reb, 7 ast", GameLeadersModel.FiguresFor(Arden, "G", "nba"));
        Assert.Equal("11 pts, 12 reb, 1 ast", GameLeadersModel.FiguresFor(Marsh, "C", "nba"));
    }

    private static GamecastPlay Foul(long sequence, int team, string type = "Personal Foul", int period = 1, int? left = 600)
        => Hoops.Play(sequence, type, "foul", team, period) with { ClockSeconds = left, IsPenalty = true };

    [Fact]
    public void Team_fouls_are_counted_in_the_period_being_played_and_after_four_the_other_side_is_in_the_bonus()
    {
        var plays = new List<GamecastPlay>
        {
            Foul(1, Hoops.Home, period: 1), Foul(2, Hoops.Home, period: 1),
            Foul(3, Hoops.Home, period: 2), Foul(4, Hoops.Home, "Shooting Foul", 2), Foul(5, Hoops.Home, "Loose Ball Foul", 2),
            Foul(7, Hoops.Away, period: 2),
        };

        // Three in the second quarter: the first quarter's are not carried, and a foul is still to give.
        Assert.Equal(new TeamFouls(2, Away: 1, Home: 3, AwayBonus: false, HomeBonus: false), CourtTelemetry.Fouls(plays, Hoops.Home, Hoops.Away));

        // The fourth: the next is shot, so the other side is in the bonus.
        plays.Add(Foul(8, Hoops.Home, period: 2));
        Assert.Equal(new TeamFouls(2, Away: 1, Home: 4, AwayBonus: true, HomeBonus: false), CourtTelemetry.Fouls(plays, Hoops.Home, Hoops.Away));
    }

    [Fact]
    public void An_offensive_a_technical_and_a_double_foul_are_not_team_fouls()
    {
        var plays = new List<GamecastPlay>
        {
            Foul(1, Hoops.Away, "Offensive Foul"), Foul(2, Hoops.Away, "Technical Foul"),
            Foul(3, Hoops.Away, "Double Personal Foul"), Foul(4, Hoops.Away, "Flagrant Foul Type 1"),
        };

        Assert.Equal(new TeamFouls(1, Away: 1, Home: 0, AwayBonus: false, HomeBonus: false), CourtTelemetry.Fouls(plays, Hoops.Home, Hoops.Away));
    }

    [Fact]
    public void One_foul_inside_the_last_two_minutes_and_three_in_an_overtime_are_the_bonus_too()
    {
        var late = new List<GamecastPlay> { Foul(1, Hoops.Away, left: 600), Foul(2, Hoops.Away, left: 110) };
        Assert.True(CourtTelemetry.Fouls(late, Hoops.Home, Hoops.Away)!.Value.HomeBonus);
        Assert.False(CourtTelemetry.Fouls(late[..1], Hoops.Home, Hoops.Away)!.Value.HomeBonus);

        var overtime = Enumerable.Range(1, 3).Select(i => Foul(i, Hoops.Home, period: 5)).ToList();
        Assert.True(CourtTelemetry.Fouls(overtime, Hoops.Home, Hoops.Away)!.Value.AwayBonus);
        Assert.False(CourtTelemetry.Fouls(overtime[..2], Hoops.Home, Hoops.Away)!.Value.AwayBonus);

        Assert.Null(CourtTelemetry.Fouls([], Hoops.Home, Hoops.Away));
    }
}
