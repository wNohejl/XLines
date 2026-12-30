using Bunit;
using Microsoft.Extensions.DependencyInjection;
using XLines.Data.Gamecast;
using XLines.Desk.Windowing;
using XLines.Web.Components.Panels;
using XLines.Web.Components.Snippets;
using XLines.Web.Services;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The change of possession, shown (2026-12-10, MIN at NE): the takeaway read off the plays held;
/// the drive that ended held on the field so its last play flies and is called; the new drive's
/// empty field marked with where the ball was taken; and the title saying it beside the next snap.
/// </summary>
public sealed class GamecastHandoverTests : DeskTestContext
{
    private const int Home = FakeGamecastData.HomeId;
    private const int Away = FakeGamecastData.AwayId;

    private const string Picked = "(Shotgun) J.Hurts pass deep left intended for A.Brown INTERCEPTED by K.Joseph at WSH 40. K.Joseph to WSH 40 for no gain (A.Brown).";

    /// <summary>An away play on the home-goal frame (the away side attacks toward a lower yard line).</summary>
    private static GamecastPlay Play(long sequence, int? drive, int start, int end, string type = "Rush", string text = "play",
        bool turnover = false, bool scoring = false, int down = 1, int side = Away, int? endSide = null)
        => FakeGamecastData.Play(sequence, drive, text, scoring) with
        {
            Type = type,
            IsTurnover = turnover,
            TeamId = side,
            Start = new GamecastSituation(down, 10, start, null, null, null, side),
            End = new GamecastSituation(1, 10, end, null, null, null, endSide ?? side),
        };

    private static GamecastPlay Interception(long sequence, int? drive = 1)
        => Play(sequence, drive, 62, 40, "Pass Interception Return", Picked, turnover: true, endSide: Home);

    // ---- The takeaway, read off the plays ------------------------------------------------------

    [Fact]
    public void An_interception_is_the_takeaway_the_game_stands_on_and_names_who_took_it()
    {
        var plays = new[] { Play(1, 1, 75, 62), Interception(2) };

        var taken = GamecastTelemetry.TakeawayOf(plays, Home, Away);

        Assert.NotNull(taken);
        Assert.Same(plays[1], taken.Play);
        Assert.False(taken.HomeGave);
        Assert.Equal(PlayCallKind.Interception, taken.Kind);
        Assert.Equal("INT · Joseph", taken.Label);
        Assert.Equal("Interception by Joseph", taken.Words);
    }

    [Theory]
    [InlineData("Timeout")]
    [InlineData("Official Timeout")]
    [InlineData("Two-minute warning")]
    [InlineData("End Period")]
    public void A_stoppage_after_the_takeaway_is_looked_past(string type)
    {
        var plays = new[] { Interception(2), Play(3, 2, 40, 40, type, side: Home) };

        Assert.Equal(2, GamecastTelemetry.TakeawayOf(plays, Home, Away)?.Play.Sequence);
    }

    [Fact]
    public void The_next_snap_makes_the_takeaway_history()
    {
        var plays = new[] { Interception(2), Play(3, 2, 40, 45, side: Home) };

        Assert.Null(GamecastTelemetry.TakeawayOf(plays, Home, Away));
    }

    [Fact]
    public void A_fumble_lost_names_who_recovered_it_and_one_kept_is_no_takeaway()
    {
        const string words = "S.Barkley up the middle to WSH 44 for 3 yards (F.Luvu). FUMBLES (F.Luvu), RECOVERED by WSH-B.Wagner at WSH 44.";
        var lost = Play(2, 1, 47, 44, "Fumble Recovery (Opponent)", words, turnover: true, endSide: Home);

        var taken = GamecastTelemetry.TakeawayOf([lost], Home, Away);

        Assert.Equal("Fumble · Wagner", taken?.Label);
        Assert.Equal("Fumble, recovered by Wagner", taken?.Words);
        Assert.Null(GamecastTelemetry.TakeawayOf([lost with { IsTurnover = false, Type = "Rush" }], Home, Away));
    }

    [Fact]
    public void A_fourth_down_that_came_up_short_is_a_takeaway_on_downs()
    {
        var short4 = Play(2, 1, 42, 41, "Rush", "J.Hurts up the middle to WSH 41 for 1 yard.", down: 4, endSide: Home);

        var taken = GamecastTelemetry.TakeawayOf([short4], Home, Away);

        Assert.Equal(PlayCallKind.TurnoverOnDowns, taken?.Kind);
        Assert.Equal("Downs", taken?.Label);
        Assert.Equal("Turnover on downs", taken?.Words);
    }

    [Fact]
    public void A_turnover_that_scored_a_kick_and_a_play_of_neither_side_are_no_takeaway()
    {
        Assert.Null(GamecastTelemetry.TakeawayOf([Interception(2) with { IsScoring = true }], Home, Away));
        Assert.Null(GamecastTelemetry.TakeawayOf([Play(2, 1, 70, 30, "Punt", turnover: true)], Home, Away));
        Assert.Null(GamecastTelemetry.TakeawayOf([Play(2, 1, 35, 80, "Kickoff", side: Home)], Home, Away));
        Assert.Null(GamecastTelemetry.TakeawayOf([Interception(2)], homeTeamId: 91, awayTeamId: 92));
        Assert.Null(GamecastTelemetry.TakeawayOf([Play(1, 1, 75, 62)], Home, Away));
        Assert.Null(GamecastTelemetry.TakeawayOf([], Home, Away));
    }

    [Fact]
    public void A_sentence_that_names_nobody_leaves_the_call_alone()
    {
        var taken = GamecastTelemetry.TakeawayOf([Interception(2) with { Text = "Pass intercepted." }], Home, Away);

        Assert.Equal("INT", taken?.Label);
        Assert.Equal("Interception", taken?.Words);
    }

    // ---- The field ------------------------------------------------------------------------------

    private IRenderedComponent<FieldGraphic> Field(Action<ComponentParameterCollectionBuilder<FieldGraphic>> more)
        => RenderComponent<FieldGraphic>(p =>
        {
            p.Add(s => s.HomeAbbrev, "WSH").Add(s => s.AwayAbbrev, "PHI").Add(s => s.Sport, "nfl").Add(s => s.Label, "Field: WSH ball");
            more(p);
        });

    [Fact]
    public void A_new_drives_empty_field_marks_where_the_ball_was_taken()
    {
        var taken = GamecastTelemetry.TakeawayOf([Interception(2)], Home, Away)!;

        var cut = Field(p => p.Add(s => s.HomeBall, true).Add(s => s.YardLine, 40).Add(s => s.Distance, 10).Add(s => s.Takeaway, taken));

        // The ring at WSH 40 (x 70), its words by it, the throw faint behind; the ball and the lines over it.
        var ring = cut.Find(".fieldgraphic__takeaway .fieldgraphic__takeaway-ring");
        Assert.Equal("70", ring.GetAttribute("cx"));
        Assert.Equal("INT · Joseph", cut.Find(".fieldgraphic__takeaway-words text").TextContent);
        Assert.Single(cut.FindAll(".fieldgraphic__takeaway-path"));
        Assert.Single(cut.FindAll(".fieldgraphic__ball"));
        Assert.Empty(cut.FindAll(".fieldgraphic__play"));

        // Not a play of this drive: nothing to point at or step to, and it does not fly.
        Assert.Equal("img", cut.Find("svg").GetAttribute("role"));
        Assert.Empty(cut.FindAll(".fieldgraphic__flights"));
        Assert.Equal("Field: WSH ball. Interception by Joseph on the play before", cut.Find("svg").GetAttribute("aria-label"));
    }

    [Fact]
    public void The_mark_goes_once_the_drive_has_a_play_drawn()
    {
        var taken = GamecastTelemetry.TakeawayOf([Interception(2)], Home, Away)!;
        var cut = Field(p => p.Add(s => s.HomeBall, true).Add(s => s.YardLine, 40).Add(s => s.Distance, 10).Add(s => s.Takeaway, taken));

        cut.SetParametersAndRender(p => p.Add(s => s.DrivePlays, [Play(3, 2, 40, 46, side: Home)]).Add(s => s.YardLine, 46));

        Assert.Empty(cut.FindAll(".fieldgraphic__takeaway"));
        Assert.Single(cut.FindAll(".fieldgraphic__play"));
        Assert.Equal("Field: WSH ball", cut.Find("svg").GetAttribute("aria-label"));
    }

    [Fact]
    public void A_drive_held_draws_no_ball_or_lines_and_its_last_play_flies_when_it_lands()
    {
        var opening = new[] { Play(1, 1, 75, 62) };
        var cut = Field(p => p.Add(s => s.HomeBall, false).Add(s => s.YardLine, 62).Add(s => s.Distance, 10)
            .Add(s => s.Drive, 1).Add(s => s.DriveStartYardLine, 75).Add(s => s.DrivePlays, opening));
        Assert.Single(cut.FindAll(".fieldgraphic__ball"));

        // The interception lands and the window holds the drive: the header's spot is the other side's now.
        cut.SetParametersAndRender(p => p.Add(s => s.Over, true).Add(s => s.YardLine, 40)
            .Add(s => s.DrivePlays, [.. opening, Interception(2)]));

        Assert.Empty(cut.FindAll(".fieldgraphic__ball"));
        Assert.Empty(cut.FindAll(".fieldgraphic__scrim"));
        Assert.Empty(cut.FindAll(".fieldgraphic__gain"));
        Assert.Equal(2, cut.FindAll(".fieldgraphic__play").Count);

        // It flies and is called, in the turnover's ink, and the spot is ringed.
        Assert.Equal("2", cut.Find(".fieldgraphic__flights").GetAttribute("data-sequence"));
        Assert.Equal("Interception", cut.Find(".fieldgraphic__call--turnover text").TextContent);
        Assert.Equal("70", cut.Find(".fieldgraphic__takeaway-ring").GetAttribute("cx"));
        Assert.Empty(cut.FindAll(".fieldgraphic__landing"));

        // A live field still: Replay, not a finished drive's stepper.
        Assert.Single(cut.FindAll("button.gamecastdeck__replay"));
        Assert.Empty(cut.FindAll(".gamecastdeck__steps"));
    }

    // ---- The window -----------------------------------------------------------------------------

    /// <summary>The window with no settle to wait out and a clock the test moves.</summary>
    public sealed class Bench : GamecastPanel
    {
        public TimeSpan Ahead { get; set; }

        protected override TimeSpan RefreshSettle => TimeSpan.Zero;

        protected override DateTimeOffset Now => base.Now + Ahead;
    }

    private readonly FakeGamecastData _data = new();

    private static string Id => BoardRows.GameId.ToString();

    private IRenderedComponent<Bench> Window()
    {
        Services.AddSingleton<TimeProvider>(TimeProvider.System);
        Services.AddSingleton<IGamecastData>(_data);
        Services.AddSingleton<IGameWindowData>(new FakeGameWindowData());
        SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Server", true));
        JSInterop.SetupModule("./js/gameclock.js").Mode = JSRuntimeMode.Loose;

        var cut = RenderComponent<Bench>(p => p.Add(g => g.GameId, BoardRows.GameId));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".ptitle")));
        return cut;
    }

    private void Publish(params string[] tokens)
        => Services.GetRequiredService<DeskSignals>().Publish(tokens.ToHashSet());

    /// <summary>PHI's drive in progress, two plays in; the header still has PHI on the ball.</summary>
    private void PhiDriving()
    {
        _data.Plays.AddRange([Play(1, 1, 75, 68), Play(2, 1, 68, 62)]);
        _data.Drives.Add(FakeGamecastData.Drive(1, 1, 2, current: true, plays: 2, yards: 13));
        _data.Header = FakeGamecastData.Live() with { YardLine = 62, DownDistanceText = "1st & 10 at PHI 38" };
    }

    /// <summary>The interception lands: PHI's drive closes, WSH's opens with no play, and the header gives WSH the ball at its 40.</summary>
    private void Intercept()
    {
        _data.Plays.Add(Interception(3));
        _data.Drives[0] = _data.Drives[0] with { IsCurrent = false, Result = "Interception", LastSequence = 3 };
        _data.Drives.Add(FakeGamecastData.Drive(2, 4, 4, current: true) with { TeamId = Home, TeamAbbrev = "WSH", StartYardLine = 40, PlayCount = 0, FirstSequence = null, LastSequence = null });
        _data.Header = _data.Header! with { PossessionTeamId = Home, YardLine = 40, Down = 1, Distance = 10, DownDistanceText = "1st & 10 at WSH 40" };
    }

    [Fact]
    public void A_turnover_that_lands_is_said_in_the_title_and_its_drive_is_held_on_the_field()
    {
        PhiDriving();
        var cut = Window();
        Assert.Empty(cut.FindAll(".gc__turn"));
        Assert.False(cut.FindComponent<FieldGraphic>().Instance.Over);

        Intercept();
        Publish($"plays:{Id}", $"games:{Id}");

        cut.WaitForAssertion(() => Assert.Equal("Interception · WSH ball", cut.Find(".gc__turn").TextContent), TimeSpan.FromSeconds(5));
        Assert.Equal("true", cut.Find(".gc__turn").GetAttribute("aria-hidden"));

        // PHI's drive, over, with the interception its last play: flown and called.
        cut.WaitForAssertion(() =>
        {
            var field = cut.FindComponent<FieldGraphic>().Instance;
            Assert.True(field.Over);
            Assert.Equal(false, field.HomeBall);
            Assert.Equal(3, field.DrivePlays.Count);
            Assert.Equal(1, field.Drive);
        }, TimeSpan.FromSeconds(5));
        Assert.Equal("Interception", cut.Find(".fieldgraphic__call--turnover text").TextContent);
        Assert.Equal("Turnover", cut.Find(".gc__fieldturn .gc__fieldnote").TextContent);
        Assert.Equal("PHI drive over: Interception by Joseph. WSH ball.", cut.Find(".gc__fieldturn .gc__fieldline").TextContent);
        Assert.Empty(cut.FindAll(".gc__fieldawait"));
    }

    [Fact]
    public void After_the_hold_the_new_drives_field_carries_the_takeaway_until_its_first_snap()
    {
        PhiDriving();
        var cut = Window();
        Intercept();
        Publish($"plays:{Id}", $"games:{Id}");
        cut.WaitForAssertion(() => Assert.True(cut.FindComponent<FieldGraphic>().Instance.Over), TimeSpan.FromSeconds(5));

        // The hold runs out; the next thing the window draws is WSH's field, empty, marked.
        cut.Instance.Ahead = GamecastPanel.HandoverHold;
        cut.Render();

        cut.WaitForAssertion(() =>
        {
            var field = cut.FindComponent<FieldGraphic>().Instance;
            Assert.False(field.Over);
            Assert.Equal(true, field.HomeBall);
            Assert.Empty(field.DrivePlays);
            Assert.NotNull(field.Takeaway);
        }, TimeSpan.FromSeconds(5));
        Assert.Equal("INT · Joseph", cut.Find(".fieldgraphic__takeaway-words text").TextContent);
        Assert.Single(cut.FindAll(".fieldgraphic__ball"));
        Assert.Empty(cut.FindAll(".fieldgraphic__play"));
        Assert.Equal(2, cut.FindComponent<FieldGraphic>().Instance.Drive);
        Assert.Equal("PHI drive over: Interception by Joseph. WSH ball.", cut.Find(".gc__fieldturn .gc__fieldline").TextContent);

        // WSH snaps: the takeaway is history, on the field and under it.
        _data.Plays.Add(Play(4, 2, 40, 46, side: Home));
        _data.Drives[1] = _data.Drives[1] with { PlayCount = 1, FirstSequence = 4, LastSequence = 4 };
        Publish($"plays:{Id}");

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".fieldgraphic__takeaway")), TimeSpan.FromSeconds(5));
        Assert.Empty(cut.FindAll(".gc__fieldturn"));
        Assert.Null(cut.FindComponent<FieldGraphic>().Instance.Takeaway);
    }

    [Fact]
    public void A_window_opened_on_a_takeaway_marks_it_and_holds_nothing()
    {
        PhiDriving();
        Intercept();
        var cut = Window();

        // No arrival in this window: nothing is announced in the title and no drive is held.
        Assert.Empty(cut.FindAll(".gc__turn"));
        var field = cut.FindComponent<FieldGraphic>().Instance;
        Assert.False(field.Over);
        Assert.NotNull(field.Takeaway);
        Assert.Single(cut.FindAll(".fieldgraphic__takeaway"));
        Assert.Single(cut.FindAll(".gc__fieldturn"));
    }

    [Fact]
    public void A_drive_the_operator_put_on_the_field_is_not_displaced_by_the_hold()
    {
        _data.Plays.Add(Play(1, 1, 75, 20, side: Home));
        _data.Drives.Add(FakeGamecastData.Drive(1, 1, 1, current: false, result: "Punt") with { TeamId = Home, TeamAbbrev = "WSH" });
        _data.Plays.AddRange([Play(2, 2, 75, 68), Play(3, 2, 68, 62)]);
        _data.Drives.Add(FakeGamecastData.Drive(2, 2, 3, current: true, plays: 2));
        _data.Header = FakeGamecastData.Live() with { YardLine = 62 };
        var cut = Window();

        // The first drive goes on the field from the chart.
        cut.InvokeAsync(() => cut.FindComponent<DriveChart>().Instance.OnSelect.InvokeAsync(1));
        cut.WaitForAssertion(() => Assert.True(cut.FindComponent<FieldGraphic>().Instance.Replay));

        _data.Plays.Add(Interception(4, drive: 2));
        _data.Drives[1] = _data.Drives[1] with { IsCurrent = false, Result = "Interception", LastSequence = 4 };
        Publish($"plays:{Id}");

        // Said in the title; the field stays where the operator put it.
        cut.WaitForAssertion(() => Assert.Single(cut.FindAll(".gc__turn")), TimeSpan.FromSeconds(5));
        var field = cut.FindComponent<FieldGraphic>().Instance;
        Assert.True(field.Replay);
        Assert.False(field.Over);
        Assert.Equal(1, field.Drive);
    }

    [Theory]
    [InlineData("Interception", "MIN", "Interception · MIN ball")]
    [InlineData("Fumble", null, "Fumble")]
    public void The_titles_words(string call, string? taker, string expected)
        => Assert.Equal(expected, GamecastText.HandoverTag(call, taker));

    [Theory]
    [InlineData("NE", "Interception by Demmings", "MIN", "NE drive over: Interception by Demmings. MIN ball.")]
    [InlineData(null, "Turnover on downs", null, "Turnover on downs.")]
    public void The_line_under_the_field(string? gave, string words, string? taker, string expected)
        => Assert.Equal(expected, GamecastText.TakeawayLine(gave, words, taker));

    // ---- Between drives: a drive closed by its own last play (GamecastPanel.DriveEnd.cs) ---------

    /// <summary>PHI scores: the touchdown is the drive's last play, ESPN still calls the drive current, and PHI keeps the ball to kick off.</summary>
    private void Score()
    {
        _data.Plays.Add(Play(3, 1, 62, 0, "Passing Touchdown", "J.Hurts pass deep right to A.Brown for 62 yards, TOUCHDOWN.", scoring: true));
        _data.Drives[0] = _data.Drives[0] with { LastSequence = 3, PlayCount = 3 };
        _data.Header = _data.Header! with { YardLine = 35, DownDistanceText = null };
    }

    [Fact]
    public void A_score_that_lands_is_held_on_the_field_and_then_the_field_is_cleared_of_the_drive()
    {
        PhiDriving();
        var cut = Window();
        Score();
        Publish($"plays:{Id}", $"games:{Id}");

        // Held: the scoring drive with the touchdown its last play, so it flies and is called.
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindComponent<FieldGraphic>().Instance.DrivePlays.Count), TimeSpan.FromSeconds(5));
        Assert.Empty(cut.FindAll("[data-drive-finished]"));

        // The hold runs out: the turf and the ball, and the drive said as finished under it.
        cut.Instance.Ahead = GamecastPanel.HandoverHold;
        cut.Render();

        cut.WaitForAssertion(() => Assert.Empty(cut.FindComponent<FieldGraphic>().Instance.DrivePlays), TimeSpan.FromSeconds(5));
        Assert.Empty(cut.FindAll(".fieldgraphic__play"));
        var line = cut.Find("[data-drive-finished]");
        Assert.Equal("Drive over", line.QuerySelector(".gc__fieldnote")!.TextContent);
        Assert.Equal("PHI", line.QuerySelector(".gc__fieldside")!.TextContent);
        Assert.Equal("Passing Touchdown", line.QuerySelector(".gc__fieldline")!.TextContent);

        // A timeout after the score changes nothing: the field stays cleared.
        _data.Plays.Add(Play(4, 1, 35, 35, "Official Timeout", "Official Timeout"));
        Publish($"plays:{Id}");
        cut.WaitForAssertion(() => Assert.Equal(4, _data.Plays.Count));
        Assert.Empty(cut.FindComponent<FieldGraphic>().Instance.DrivePlays);
        Assert.Single(cut.FindAll("[data-drive-finished]"));
    }

    [Fact]
    public void A_window_opened_after_a_score_finds_the_field_cleared_and_the_next_drive_is_drawn_from_its_first_play()
    {
        PhiDriving();
        Score();
        var cut = Window();

        // Nothing arrived in this window to hold.
        Assert.Empty(cut.FindComponent<FieldGraphic>().Instance.DrivePlays);
        Assert.Single(cut.FindAll("[data-drive-finished]"));

        // Replay under the cleared field is the last play's: its drive goes back on the field
        // and the touchdown flies again; then the field is cleared as before.
        Assert.Equal("Replay", cut.Find(".gamecastdeck__replay").TextContent.Trim());
        cut.Find(".gamecastdeck__replay").Click();
        cut.WaitForAssertion(() =>
        {
            var replayed = cut.FindComponent<FieldGraphic>().Instance;
            Assert.False(replayed.Replay);
            Assert.True(replayed.Over);
            Assert.Equal(3, replayed.DrivePlays.Count);
        });
        Assert.Single(cut.FindAll(".fieldgraphic__play--flying"));
        Assert.Empty(cut.FindAll("[data-drive-finished]"));

        cut.Instance.Ahead = GamecastPanel.HandoverHold;
        cut.Render();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindComponent<FieldGraphic>().Instance.DrivePlays));
        Assert.Single(cut.FindAll("[data-drive-finished]"));

        // The kickoff opens WSH's drive, and its first snap is drawn on a clean field.
        _data.Drives[0] = _data.Drives[0] with { IsCurrent = false, Result = "Touchdown" };
        _data.Plays.AddRange([Play(4, 2, 65, 25, "Kickoff", "Kickoff", side: Home), Play(5, 2, 25, 31, side: Home)]);
        _data.Drives.Add(FakeGamecastData.Drive(2, 4, 5, current: true, plays: 1) with { TeamId = Home, TeamAbbrev = "WSH", StartYardLine = 25 });
        _data.Header = _data.Header! with { PossessionTeamId = Home, YardLine = 31, Down = 2, Distance = 4, DownDistanceText = "2nd & 4 at WSH 31" };
        Publish($"plays:{Id}", $"games:{Id}");

        cut.WaitForAssertion(() =>
        {
            var field = cut.FindComponent<FieldGraphic>().Instance;
            Assert.Equal(2, field.Drive);
            Assert.Equal(2, field.DrivePlays.Count);
        }, TimeSpan.FromSeconds(5));
        Assert.Empty(cut.FindAll("[data-drive-finished]"));
    }

    [Fact]
    public void A_drive_that_opens_with_a_kickoff_is_not_taken_for_one_that_is_over()
    {
        _data.Plays.Add(Play(1, 1, 65, 25, "Kickoff", "Kickoff"));
        _data.Drives.Add(FakeGamecastData.Drive(1, 1, 1, current: true, plays: 0));
        _data.Header = FakeGamecastData.Live() with { YardLine = 75 };
        var cut = Window();

        Assert.Empty(cut.FindAll("[data-drive-finished]"));
        Assert.Single(cut.FindComponent<FieldGraphic>().Instance.DrivePlays);
    }

    // ---- The play cursor (GamecastPanel.Cursor.cs) ---------------------------------------------

    /// <summary>WSH's drive of one play, punted; then PHI's in progress, two plays in.</summary>
    private void TwoDrivesOnTheField()
    {
        _data.Plays.Add(Play(1, 1, 75, 20, side: Home));
        _data.Drives.Add(FakeGamecastData.Drive(1, 1, 1, current: false, result: "Punt") with { TeamId = Home, TeamAbbrev = "WSH" });
        _data.Plays.AddRange([Play(2, 2, 75, 68), Play(3, 2, 68, 62)]);
        _data.Drives.Add(FakeGamecastData.Drive(2, 2, 3, current: true, plays: 2));
        _data.Header = FakeGamecastData.Live() with { YardLine = 62 };
    }

    private static string Mode(IRenderedFragment cut) => cut.Find(".gc__mode").GetAttribute("data-mode")!;

    [Fact]
    public void Previous_and_next_walk_the_game_across_drives_and_past_the_newest_play_is_back_to_live()
    {
        TwoDrivesOnTheField();
        var cut = Window();
        FieldGraphic Field() => cut.FindComponent<FieldGraphic>().Instance;

        // Live: the field follows the game, and there is nothing after the newest play.
        Assert.Equal("live", Mode(cut));
        Assert.False(Field().Replay);
        Assert.True(cut.Find("button[title^='Next play']").HasAttribute("disabled"));

        // Previous pins the play before the newest: the drive in progress is reviewed, on that play.
        cut.Find("button[title='Previous play']").Click();
        cut.WaitForAssertion(() => Assert.Equal("reviewing", Mode(cut)));
        Assert.True(Field().Replay);
        Assert.Equal(2, Field().Drive);
        Assert.Equal(2, Field().Chosen);
        Assert.Contains("Back to live", cut.Find(".gc__backlive").TextContent);

        // And again: across to the drive before, on its last play; there is nothing before that.
        cut.Find("button[title='Previous play']").Click();
        cut.WaitForAssertion(() => Assert.Equal(1, Field().Drive));
        Assert.Equal(1, Field().Chosen);
        Assert.True(cut.Find("button[title='Previous play']").HasAttribute("disabled"));

        // A play lands while reviewing: the field stays put and the way back counts it.
        _data.Plays.Add(Play(4, 2, 62, 55));
        _data.Drives[1] = _data.Drives[1] with { LastSequence = 4, PlayCount = 3 };
        Publish($"plays:{Id}");
        cut.WaitForAssertion(() => Assert.Equal("Back to live · 1 new", cut.Find(".gc__backlive").TextContent.Trim()), TimeSpan.FromSeconds(5));
        Assert.Equal(1, Field().Drive);

        // Next, play by play, to the newest; and once more is live again.
        foreach (var expected in new long[] { 2, 3, 4 })
        {
            cut.Find("button[title^='Next play']").Click();
            cut.WaitForAssertion(() => Assert.Equal(expected, Field().Chosen));
        }

        cut.Find("button[title^='Next play']").Click();
        cut.WaitForAssertion(() => Assert.Equal("live", Mode(cut)));
        Assert.False(Field().Replay);
        Assert.Empty(cut.FindAll(".gc__backlive"));
    }

    [Fact]
    public void The_scrubber_draws_the_drive_a_segment_a_play_and_a_segment_pressed_pins_its_play()
    {
        TwoDrivesOnTheField();
        var cut = Window();

        // The drive in progress: two plays, the newest lit.
        var segments = cut.FindAll(".gamecastdeck__seg");
        Assert.Equal(new[] { "2", "3" }, segments.Select(s => s.GetAttribute("data-seg")));
        Assert.Equal("true", segments[1].GetAttribute("aria-current"));
        Assert.StartsWith("Play 1: ", segments[0].GetAttribute("aria-label"));

        segments[0].Click();
        cut.WaitForAssertion(() => Assert.Equal("reviewing", Mode(cut)));
        var field = cut.FindComponent<FieldGraphic>().Instance;
        Assert.True(field.Replay);
        Assert.Equal(2, field.Chosen);
        Assert.Equal("true", cut.FindAll(".gamecastdeck__seg")[0].GetAttribute("aria-current"));

        // The drive keys. On the drive in progress there is no drive after it: Next drive is
        // greyed, and the way back to live is the card's own key.
        Assert.True(Key(cut, "Next drive").HasAttribute("disabled"));
        Assert.False(Key(cut, "Back to live").HasAttribute("disabled"));

        // The drive before, whole; from it Next drive is the drive in progress, which is live, and says so.
        Key(cut, "Prev drive").Click();
        cut.WaitForAssertion(() => Assert.Equal(1, cut.FindComponent<FieldGraphic>().Instance.Drive));
        Assert.True(Key(cut, "Prev drive").HasAttribute("disabled"));
        Assert.Equal("Next drive: back to live", Key(cut, "Next drive").GetAttribute("title"));
        Key(cut, "Next drive").Click();
        cut.WaitForAssertion(() => Assert.Equal("live", Mode(cut)));
        Assert.Equal(2, cut.FindComponent<FieldGraphic>().Instance.Drive);
        Assert.True(Key(cut, "Next drive").HasAttribute("disabled"));
    }

    [Fact]
    public void On_the_games_first_drive_neither_drive_key_has_anywhere_to_go()
    {
        // Owner, 2026-12-20 (CIN at CAR, Q1): the first drive reviewed, and Next drive was a key.
        PhiDriving();
        var cut = Window();

        cut.Find("button[title='Previous play']").Click();
        cut.WaitForAssertion(() => Assert.Equal("reviewing", Mode(cut)));
        Assert.True(Key(cut, "Prev drive").HasAttribute("disabled"));
        Assert.True(Key(cut, "Next drive").HasAttribute("disabled"));
        Assert.Equal("This drive", cut.Find(".gc__fielddrive .gc__fieldnote").TextContent.Trim());

        // Next play still walks on to the newest, and from there to live.
        Assert.False(cut.Find("button[title^='Next play']").HasAttribute("disabled"));
    }

    [Fact]
    public void A_drive_its_own_last_play_closed_is_reviewed_as_an_earlier_drive_with_its_end()
    {
        // The touchdown is in and the kickoff is not: ESPN still calls the drive current.
        PhiDriving();
        Score();
        var cut = Window();

        cut.Find("button[title='Previous play']").Click();
        cut.WaitForAssertion(() => Assert.Equal("reviewing", Mode(cut)));
        Assert.Equal("Earlier drive", cut.Find(".gc__fielddrive .gc__fieldnote").TextContent.Trim());
        Assert.True(Key(cut, "Next drive").HasAttribute("disabled"));
    }

    [Fact]
    public void The_ticker_follows_the_drive_on_the_field_while_reviewing_and_the_game_again_back_at_live()
    {
        TwoDrivesOnTheField();
        var cut = Window();
        string[] Ticks() => cut.FindAll(".gc__tick").Select(t => t.GetAttribute("data-tick")!).ToArray();

        // Following live: the newest leads, the game's earlier plays after it, newest first.
        Assert.Null(cut.Find(".gc__ticker-list").GetAttribute("data-drive"));
        Assert.Equal(new[] { "2", "1" }, Ticks());

        // WSH's drive reviewed: the band names it and walks its plays, not the game's newest.
        cut.InvokeAsync(() => cut.FindComponent<DriveChart>().Instance.OnSelect.InvokeAsync(1));
        cut.WaitForAssertion(() => Assert.Equal("true", cut.Find(".gc__ticker-list").GetAttribute("data-drive")));
        Assert.Equal("WSH drive", cut.Find(".gc__tick-label").TextContent.Trim());
        Assert.Equal(new[] { "1" }, Ticks());
        Assert.Equal("WSH drive plays", cut.Find(".gc__ticker-list").GetAttribute("aria-label"));

        // The lead stays the game's newest play: where an update lands.
        Assert.Equal("1003", cut.Find(".gc__ticker-lead").GetAttribute("data-play"));

        cut.Find(".gc__backlive").Click();
        cut.WaitForAssertion(() => Assert.Equal(new[] { "2", "1" }, Ticks()));
        Assert.Empty(cut.FindAll(".gc__tick-label"));
    }

    [Fact]
    public void Pinned_on_the_newest_play_the_field_stays_on_it_when_the_next_play_lands()
    {
        TwoDrivesOnTheField();
        var cut = Window();
        string Lit() => cut.Find(".gamecastdeck__seg[aria-current='true']").GetAttribute("data-seg")!;

        // Back a play and on again: reviewing, pinned on the drive's newest play.
        cut.Find("button[title='Previous play']").Click();
        cut.WaitForAssertion(() => Assert.Equal("reviewing", Mode(cut)));
        cut.Find("button[title^='Next play']").Click();
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindComponent<FieldGraphic>().Instance.Chosen));
        Assert.Equal("3", Lit());

        // A play lands after it: the scrubber, the wheel and the field stay on the pinned play.
        _data.Plays.Add(Play(4, 2, 62, 55));
        _data.Drives[1] = _data.Drives[1] with { LastSequence = 4, PlayCount = 3 };
        Publish($"plays:{Id}");
        cut.WaitForAssertion(() => Assert.Equal("Back to live · 1 new", cut.Find(".gc__backlive").TextContent.Trim()), TimeSpan.FromSeconds(5));

        Assert.Equal(3, cut.FindAll(".gamecastdeck__seg").Count);
        Assert.Equal("3", Lit());
        Assert.Equal("reviewing", Mode(cut));
    }

    // ---- The cursor's edges (review, 2026-12-13) -----------------------------------------------

    private static AngleSharp.Dom.IElement Key(IRenderedFragment cut, string words)
        => cut.FindAll("button").First(b => b.TextContent.Trim().StartsWith(words, StringComparison.Ordinal));

    [Fact]
    public void A_drive_chosen_from_the_chart_counts_new_plays_from_when_it_was_chosen()
    {
        TwoDrivesOnTheField();
        var cut = Window();

        cut.InvokeAsync(() => cut.FindComponent<DriveChart>().Instance.OnSelect.InvokeAsync(1));
        cut.WaitForAssertion(() => Assert.Equal("reviewing", Mode(cut)));
        Assert.Equal("Back to live", cut.Find(".gc__backlive").TextContent.Trim());

        _data.Plays.Add(Play(4, 2, 62, 55));
        _data.Drives[1] = _data.Drives[1] with { LastSequence = 4, PlayCount = 3 };
        Publish($"plays:{Id}");
        cut.WaitForAssertion(() => Assert.Equal("Back to live · 1 new", cut.Find(".gc__backlive").TextContent.Trim()), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void A_pinned_play_of_the_drive_in_progress_is_this_drive_not_an_earlier_one_and_Next_names_live_only_at_the_newest()
    {
        TwoDrivesOnTheField();
        var cut = Window();

        cut.FindAll(".gamecastdeck__seg")[0].Click();
        cut.WaitForAssertion(() => Assert.Equal("This drive", cut.Find(".gc__fielddrive .gc__fieldnote").TextContent.Trim()));
        Assert.False(cut.FindComponent<FieldGraphic>().Instance.Over);
        Assert.Null(cut.FindComponent<FieldGraphic>().Instance.DriveResult);

        // On the last play of the drive before, Next goes on to the next drive, not to live.
        cut.Find("button[title='Previous play']").Click();
        cut.WaitForAssertion(() => Assert.Equal(1, cut.FindComponent<FieldGraphic>().Instance.Chosen));
        Assert.Equal("Next play", cut.Find("button[aria-label^='Next play']").GetAttribute("aria-label"));
        Assert.Equal("Earlier drive", cut.Find(".gc__fielddrive .gc__fieldnote").TextContent.Trim());

        // On the newest play, it does, and says so to a screen reader as well.
        cut.Find("button[aria-label^='Next play']").Click();
        cut.Find("button[aria-label^='Next play']").Click();
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindComponent<FieldGraphic>().Instance.Chosen));
        Assert.Equal("Next play: back to live", cut.Find("button[aria-label^='Next play']").GetAttribute("aria-label"));
    }

    [Fact]
    public void On_a_cleared_field_Previous_is_the_play_that_scored_and_Prev_drive_is_the_drive_that_scored()
    {
        PhiDriving();
        Score();
        var cut = Window();
        Assert.Empty(cut.FindComponent<FieldGraphic>().Instance.DrivePlays);

        cut.Find("button[title='Previous play']").Click();
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindComponent<FieldGraphic>().Instance.Chosen));

        Key(cut, "Back to live").Click();
        cut.WaitForAssertion(() => Assert.Equal("live", Mode(cut)));
        Key(cut, "Prev drive").Click();
        cut.WaitForAssertion(() =>
        {
            var field = cut.FindComponent<FieldGraphic>().Instance;
            Assert.True(field.Replay);
            Assert.Equal(1, field.Drive);
            Assert.Equal(3, field.DrivePlays.Count);
        });
    }

    [Fact]
    public void A_score_that_lands_while_reviewing_is_still_held_when_the_operator_comes_back_to_live()
    {
        PhiDriving();
        var cut = Window();
        cut.Find("button[title='Previous play']").Click();
        cut.WaitForAssertion(() => Assert.Equal("reviewing", Mode(cut)));

        Score();
        Publish($"plays:{Id}", $"games:{Id}");
        cut.WaitForAssertion(() => Assert.Contains("1 new", cut.Find(".gc__backlive").TextContent), TimeSpan.FromSeconds(5));

        Key(cut, "Back to live").Click();
        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindComponent<FieldGraphic>().Instance.DrivePlays.Count));
        Assert.Empty(cut.FindAll("[data-drive-finished]"));
    }

    [Fact]
    public void A_live_field_drawn_anew_after_a_replay_of_the_last_play_does_not_fly_its_newest_play()
    {
        PhiDriving();
        Score();
        var cut = Window();
        cut.Find(".gamecastdeck__replay").Click();
        cut.Instance.Ahead = GamecastPanel.HandoverHold;
        cut.Render();

        // The kickoff and WSH's first snap: a new drive on the live field.
        _data.Drives[0] = _data.Drives[0] with { IsCurrent = false, Result = "Touchdown" };
        _data.Plays.AddRange([Play(4, 2, 65, 25, "Kickoff", "Kickoff", side: Home), Play(5, 2, 25, 31, side: Home)]);
        _data.Drives.Add(FakeGamecastData.Drive(2, 4, 5, current: true, plays: 1) with { TeamId = Home, TeamAbbrev = "WSH", StartYardLine = 25 });
        _data.Header = _data.Header! with { PossessionTeamId = Home, YardLine = 31, Down = 2, Distance = 4, DownDistanceText = "2nd & 4 at WSH 31" };
        Publish($"plays:{Id}", $"games:{Id}");
        cut.WaitForAssertion(() => Assert.Equal(2, cut.FindComponent<FieldGraphic>().Instance.Drive), TimeSpan.FromSeconds(5));

        // Away and back: the field drawn again shows the drive as it stands.
        cut.Find("button[title='Previous play']").Click();
        cut.WaitForAssertion(() => Assert.Equal("reviewing", Mode(cut)));
        Key(cut, "Back to live").Click();
        cut.WaitForAssertion(() => Assert.Equal("live", Mode(cut)));
        Assert.Empty(cut.FindAll(".fieldgraphic__play--flying"));
    }
}
