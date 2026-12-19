using Bunit;
using XLines.Data.Gamecast;
using XLines.Desk.Testing;
using XLines.Ingestion.Services;
using XLines.Web.Components.Panels;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// One play state for the card and the graphic (spec 2026-12-10 §3): the newest play, the newest
/// the field or court draws, and whether that one is owed its animation. The card and the line
/// under the graphic name the same newest play; a play the graphic does not draw is named there in
/// the card's words, with the drawn play said as the one before; a window behind by several plays
/// plays the newest alone; and a play corrected in place does not play again.
/// </summary>
public class GamecastNowTests : DeskTestContext
{
    /// <summary>An away play on the field (the away side attacks toward a lower yard line).</summary>
    private static GamecastPlay Snap(long sequence, int start, int end, string type = "Rush", string text = "play")
        => FakeGamecastData.Play(sequence, 1, text) with
        {
            Type = type,
            Start = new GamecastSituation(2, 10, start, null, null, null, FakeGamecastData.AwayId),
            End = new GamecastSituation(3, 10, end, null, null, null, FakeGamecastData.AwayId),
        };

    /// <summary>A timeout: on the drive, at its spot, but not a move.</summary>
    private static GamecastPlay Timeout(long sequence, int spot)
        => Snap(sequence, spot, spot, type: "Timeout", text: "Timeout #1 by PHI at 02:00");

    private IRenderedComponent<FieldGraphic> Field(IReadOnlyList<GamecastPlay> plays, GamecastPlay? newest = null, string? newestWords = null)
        => RenderComponent<FieldGraphic>(p => p
            .Add(s => s.HomeAbbrev, "WSH").Add(s => s.AwayAbbrev, "PHI").Add(s => s.Sport, "nfl")
            .Add(s => s.Label, "Field: PHI ball").Add(s => s.HomeBall, false)
            .Add(s => s.YardLine, plays[^1].End!.YardLine).Add(s => s.Distance, 10)
            .Add(s => s.DriveStartYardLine, 75).Add(s => s.DrivePlays, plays)
            .Add(s => s.Newest, newest).Add(s => s.NewestWords, newestWords));

    // ---- The model ---------------------------------------------------------------------------------

    [Fact]
    public void The_newest_play_and_the_newest_drawn_are_told_apart_and_only_a_later_drawn_play_is_owed()
    {
        var plays = new[] { Snap(1, 75, 71), Snap(2, 71, 60), Timeout(3, 60) };

        var now = GamecastNow.Of(plays, GamecastTelemetry.Draws);

        Assert.Equal(3, now.Newest!.Sequence);
        Assert.Equal(2, now.NewestDrawn!.Sequence);
        Assert.Same(plays[2], now.Undrawn);

        // A first sight owes nothing; a field that last played the first play owes the second only.
        Assert.False(now.Owed(null));
        Assert.True(now.Owed(1));
        Assert.False(now.Owed(2));
    }

    [Fact]
    public void A_newest_play_the_graphic_draws_is_not_undrawn()
    {
        var now = GamecastNow.Of([Snap(1, 75, 71), Snap(2, 71, 60)], GamecastTelemetry.Draws);

        Assert.Null(now.Undrawn);
        Assert.Same(now.Newest, now.NewestDrawn);
    }

    [Theory]
    [InlineData("Timeout", "MIN", "Timeout · MIN")]
    [InlineData("Substitution", "BOS", "Substitution · BOS")]
    [InlineData("End of 1st Quarter", "MIN", "End of 1st Quarter")]
    [InlineData("Two-minute warning", null, "Two-minute warning")]
    [InlineData("Timeout", null, "Timeout")]
    public void A_play_the_graphic_does_not_draw_is_named_by_its_type_and_its_side(string type, string? side, string expected)
        => Assert.Equal(expected, GamecastNow.EventWords(FakeGamecastData.Play(1, 1, "words") with { Type = type }, side));

    [Fact]
    public void The_line_under_a_graphic_names_an_undrawn_newest_with_the_drawn_play_before_it_else_the_play_told()
    {
        var timeout = Timeout(3, 60);
        static string Words(long sequence) => $"play {sequence}";

        // An undrawn newest: its own words, the play drawn last as the one before.
        Assert.Equal(("Timeout · PHI", "play 2"), GamecastNow.Told(timeout, _ => "Timeout · PHI", told: 1, drawn: 2, Words));

        // Nothing drawn yet: the newest alone.
        Assert.Equal(("Timeout · PHI", (string?)null), GamecastNow.Told(timeout, _ => "Timeout · PHI", told: null, drawn: null, Words));

        // Every play drawn: the play told, nothing before it; nothing told, nothing said.
        Assert.Equal(("play 1", (string?)null), GamecastNow.Told(null, _ => "unused", told: 1, drawn: 2, Words));
        Assert.Equal(((string?)null, (string?)null), GamecastNow.Told(null, _ => "unused", told: null, drawn: 2, Words));
    }

    // ---- The field -------------------------------------------------------------------------------

    [Fact]
    public void With_a_drawn_newest_play_the_line_under_the_field_names_it_and_nothing_before_it()
    {
        var plays = new[] { Snap(1, 75, 71), Snap(2, 71, 60, "Pass Reception") };
        var cut = Field(plays);

        Assert.Equal("Last play", cut.Find(".gamecastdeck__wordslabel").TextContent.Trim());
        Assert.Equal(GamecastTelemetry.PlayWords(plays[1], null, "WSH", "PHI"), cut.Find(".gamecastdeck__words").TextContent.Trim());
        Assert.Empty(cut.FindAll(".gamecastdeck__before"));
    }

    [Fact]
    public void A_timeout_after_the_drawn_play_is_named_as_the_card_names_it_and_the_drawn_play_is_said_before_it()
    {
        var plays = new[] { Snap(1, 75, 71), Snap(2, 71, 60, "Pass Reception"), Timeout(3, 60) };
        var cut = Field(plays, newest: plays[2], newestWords: "Timeout · PHI");

        Assert.Equal("Timeout · PHI", cut.Find(".gamecastdeck__words").TextContent.Trim());
        var before = cut.Find(".gamecastdeck__before");
        Assert.Contains("Before that", before.TextContent);
        Assert.Contains(GamecastTelemetry.PlayWords(plays[1], null, "WSH", "PHI")!, before.TextContent);

        // The field keeps the drawn play as its latest: the timeout is not a path.
        Assert.DoesNotContain(cut.FindAll(".fieldgraphic__play"), g => g.GetAttribute("data-sequence") == "3");
    }

    [Fact]
    public void A_window_behind_by_several_plays_jumps_to_the_newest_and_plays_it_alone()
    {
        var cut = Field([Snap(1, 75, 71)]);

        var caught = new[] { Snap(1, 75, 71), Snap(2, 71, 66), Snap(3, 66, 60), Snap(4, 60, 52) };
        cut.SetParametersAndRender(p => p.Add(s => s.DrivePlays, caught).Add(s => s.YardLine, 52));

        var flying = Assert.Single(cut.FindAll(".fieldgraphic__play--flying"));
        Assert.Equal("4", flying.GetAttribute("data-sequence"));
        Assert.Single(cut.FindAll(".fieldgraphic__flights"));
    }

    [Fact]
    public void A_play_corrected_in_place_redraws_without_playing_again()
    {
        var cut = Field([Snap(1, 75, 71)]);
        cut.SetParametersAndRender(p => p.Add(s => s.DrivePlays, new[] { Snap(1, 75, 71), Snap(2, 71, 60, text: "core words") }).Add(s => s.YardLine, 60));
        var flight = cut.Find(".fieldgraphic__flights").GetAttribute("data-flight");

        // The summary's copy of the same play: its words and its spot moved, its sequence did not.
        cut.SetParametersAndRender(p => p.Add(s => s.DrivePlays, new[] { Snap(1, 75, 71), Snap(2, 71, 58, text: "summary words") }).Add(s => s.YardLine, 58));

        Assert.Equal(flight, cut.Find(".fieldgraphic__flights").GetAttribute("data-flight"));
        Assert.Single(cut.FindAll(".fieldgraphic__play--flying"));
    }

    [Fact]
    public void A_penalty_is_flagged_and_a_timeout_ticked_where_they_happened_each_with_a_name()
    {
        var penalty = Snap(2, 71, 76, "Penalty", "PHI-J.Doe False Start, 5 yards, enforced at WSH 29.") with { IsPenalty = true };
        var cut = Field([Snap(1, 75, 71), penalty, Timeout(3, 76), Snap(4, 76, 70)]);

        var flag = cut.Find(".fieldgraphic__flag");
        Assert.Equal("2", flag.GetAttribute("data-sequence"));
        Assert.Equal("img", flag.GetAttribute("role"));
        Assert.StartsWith("Penalty: PHI-J.Doe False Start", flag.GetAttribute("aria-label"));
        Assert.Equal(flag.GetAttribute("aria-label"), flag.QuerySelector("title")!.TextContent);

        var tee = cut.Find(".fieldgraphic__timeout");
        Assert.Equal("3", tee.GetAttribute("data-sequence"));
        Assert.StartsWith("Timeout: Timeout #1 by PHI", tee.GetAttribute("aria-label"));

        // At the ball's spot, where the penalty left it.
        Assert.Contains($"translate({FieldGeometry.X(76).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)} ", tee.GetAttribute("transform"));
    }

    // ---- The court -------------------------------------------------------------------------------

    [Fact]
    public void A_substitution_after_the_last_shot_is_named_under_the_court_with_the_shot_before_it()
    {
        var plays = new List<GamecastPlay>
        {
            Hoops.Shot(1, Hoops.Home, made: true, 25, 26, points: 3, clock: "10:00", home: 3,
                text: "Tobin Reyes makes 26-foot three point jumper"),
            Hoops.Play(2, "Substitution", "Ivo Marsh enters the game for Tobin Reyes", team: Hoops.Home, clock: "9:58"),
        };

        var cut = RenderComponent<CourtGraphic>(p => p
            .Add(c => c.Plays, plays).Add(c => c.HomeTeamId, Hoops.Home).Add(c => c.AwayTeamId, Hoops.Away)
            .Add(c => c.HomeAbbrev, "WSH").Add(c => c.AwayAbbrev, "PHI").Add(c => c.Live, true));

        Assert.Equal("Substitution · WSH", cut.Find(".gamecastdeck__words").TextContent.Trim());
        var before = cut.Find(".gamecastdeck__before");
        Assert.Contains("Before that", before.TextContent);
        Assert.Contains(CourtTelemetry.ShotWords(plays[0], null, "WSH", "PHI"), before.TextContent);
    }

    [Fact]
    public void A_final_court_names_the_last_shot_and_nothing_before_it()
    {
        var plays = new List<GamecastPlay>
        {
            Hoops.Shot(1, Hoops.Home, made: true, 25, 26, points: 3, clock: "0:02", home: 3),
            Hoops.Play(2, "End Game", "End of Game", clock: "0:00"),
        };

        var cut = RenderComponent<CourtGraphic>(p => p
            .Add(c => c.Plays, plays).Add(c => c.HomeTeamId, Hoops.Home).Add(c => c.AwayTeamId, Hoops.Away)
            .Add(c => c.HomeAbbrev, "WSH").Add(c => c.AwayAbbrev, "PHI").Add(c => c.Final, true));

        Assert.Empty(cut.FindAll(".gamecastdeck__before"));
    }

    // ---- The freshness tag -----------------------------------------------------------------------

    private static readonly DateTimeOffset At = new(2026, 12, 10, 2, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(2, "live · plays within 5 s")]
    [InlineData(19, "live · plays about 20 s behind")]
    [InlineData(23, "live · plays about 25 s behind")]
    [InlineData(150, "live · plays about 3 min behind")]
    public void The_freshness_tag_states_how_far_behind_the_plays_land_plainly(int seconds, string expected)
    {
        var latency = new GamecastLatency(TimeSpan.FromSeconds(seconds), TimeSpan.FromSeconds(seconds), GamecastPlaySource.Core, At);

        Assert.Equal(expected, GamecastText.PlaysBehind(latency, At.AddSeconds(10)));
    }

    [Fact]
    public void The_freshness_tag_says_nothing_with_no_measure_or_an_old_one()
    {
        var latency = new GamecastLatency(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(20), GamecastPlaySource.Summary, At);

        Assert.Null(GamecastText.PlaysBehind(null, At));
        Assert.Null(GamecastText.PlaysBehind(latency, At.AddMinutes(6)));
    }

    [Fact]
    public void The_freshness_tag_speaks_of_the_typical_delay_not_one_held_back_play()
    {
        var latency = new GamecastLatency(TimeSpan.FromSeconds(70), TimeSpan.FromSeconds(18), GamecastPlaySource.Summary, At);

        Assert.Equal("live · plays about 20 s behind", GamecastText.PlaysBehind(latency, At));
    }
}
