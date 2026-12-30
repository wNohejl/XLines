using Bunit;
using XLines.Core.Entities;
using XLines.Data.Gamecast;
using XLines.Ingestion.Services;
using XLines.Web.Components.Panels;
using XLines.Web.Components.Snippets;
using XLines.Web.Services;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The window kept in step with the scoreboard (2026-12-11, MIN at NE): a play the scoreboard has
/// and the plays do not yet is shown "Just in" until the summary's arrives; the next snap and the
/// last play are each labelled; a field whose drive the header has moved past says it is awaiting
/// the play; and a watched game is not tagged "Read in turn".
/// </summary>
public sealed partial class GamecastPanelLiveTests
{
    private const string Interception = "J.Hurts pass short left intended for A.Brown INTERCEPTED by K.Joseph at WSH 40.";

    // ---- Just in -------------------------------------------------------------------------------

    [Fact]
    public void A_play_the_scoreboard_has_and_the_plays_do_not_is_shown_just_in()
    {
        ThreePlays();
        _data.Header = FakeGamecastData.Live() with { LastPlay = Interception };
        var cut = Render();

        var hero = cut.Find(".gc__ticker-lead");
        Assert.Equal("true", hero.GetAttribute("data-just-in"));
        Assert.Null(hero.GetAttribute("data-play"));
        Assert.Equal("Just in", cut.Find(".gc__ticker-justin").TextContent.Trim());
        Assert.Equal(Interception, cut.Find(".gc__ticker-headline").TextContent);

        // Said once, in the head: not again as the title's last play.
        Assert.Empty(cut.FindAll(".gc__last"));
    }

    [Fact]
    public void The_summarys_play_replaces_the_one_just_in_when_it_lands()
    {
        ThreePlays();
        _data.Header = FakeGamecastData.Live() with { LastPlay = Interception };
        var cut = Render();
        Assert.Single(cut.FindAll(".gc__ticker-justin"));

        // The summary's words for it: the same play, spaced and stopped a little differently.
        _data.Plays.Add(FakeGamecastData.Play(4, null, "J.Hurts pass short left intended for A.Brown  INTERCEPTED by K.Joseph at WSH 40 (A.Brown)"));
        Publish($"plays:{Id}");

        cut.WaitForAssertion(() => Assert.Equal("1004", cut.Find(".gc__ticker-lead").GetAttribute("data-play")), TimeSpan.FromSeconds(5));
        Assert.Empty(cut.FindAll(".gc__ticker-justin"));
        Assert.Null(cut.Find(".gc__ticker-lead").GetAttribute("data-just-in"));
    }

    [Fact]
    public void A_play_the_list_already_holds_is_never_shown_just_in()
    {
        ThreePlays();
        _data.Plays.Add(FakeGamecastData.Play(4, null, "(4:12 - 2nd) " + Interception));
        _data.Plays.Add(FakeGamecastData.Play(5, null, "Timeout #2 by WSH at 04:12."));
        _data.Header = FakeGamecastData.Live() with { LastPlay = Interception };
        var cut = Render();

        Assert.Empty(cut.FindAll(".gc__ticker-justin"));
        Assert.Equal("1005", cut.Find(".gc__ticker-lead").GetAttribute("data-play"));
    }

    [Fact]
    public void A_basketball_play_just_in_takes_the_head_too()
    {
        _data.Header = FakeGamecastData.Live("nba") with { LastPlay = "Ivo Marsh makes driving layup" };
        _data.Plays.Add(Hoops.Shot(1, Hoops.Away, true, 11, 14, clock: "11:00", away: 2));
        var cut = Render();

        Assert.Equal("Just in", cut.Find(".gc__ticker-justin").TextContent.Trim());
        Assert.Equal("Ivo Marsh makes driving layup", cut.Find(".gc__ticker-headline").TextContent);
        Assert.Equal("true", cut.Find(".gc__ticker-lead").GetAttribute("data-just-in"));
    }

    // ---- GamecastJustIn, the decision ------------------------------------------------------------

    private static readonly DateTimeOffset Seen = new(2026, 12, 11, 1, 44, 1, TimeSpan.Zero);

    [Fact]
    public void Just_in_lasts_no_longer_than_its_expiry_and_does_not_come_back()
    {
        var plays = new List<GamecastPlay> { FakeGamecastData.Play(1, 1, "Play 1") };
        var justIn = new GamecastJustIn();

        Assert.Equal(Interception, justIn.Read(1, Interception, plays, Seen));
        Assert.Equal(Interception, justIn.Read(1, Interception, plays, Seen + GamecastJustIn.ExpireAfter - TimeSpan.FromSeconds(1)));
        Assert.Null(justIn.Read(1, Interception, plays, Seen + GamecastJustIn.ExpireAfter));

        // Stale, not restarted by asking again later.
        Assert.Null(justIn.Read(1, Interception, plays, Seen + GamecastJustIn.ExpireAfter + TimeSpan.FromMinutes(5)));
    }

    /// <summary>A play of the second period at a clock, in seconds left, and stamped by ESPN when said.</summary>
    private static GamecastPlay At(long sequence, string text, int clockSeconds, DateTimeOffset? stamped = null)
        => FakeGamecastData.Play(sequence, 1, text) with { Period = 2, ClockSeconds = clockSeconds, Wallclock = stamped };

    private const string Three = "Ivo Marsh makes 26-foot three point jumper";

    /// <summary>
    /// The review's fault (a), 2026-12-11: the summary two plays behind, routine in the NBA. The
    /// scoreboard says a made three; the next play the summary brings is the one before it. That
    /// play is older, so the three stays "Just in" until its own play lands, rather than the head
    /// stepping back to the older play as the last.
    /// </summary>
    [Fact]
    public void Just_in_holds_while_the_summary_brings_the_plays_before_it_and_goes_when_its_own_lands()
    {
        var plays = new List<GamecastPlay> { At(1, "Kit Arden misses 12-foot jumper", 352) };
        var justIn = new GamecastJustIn();

        // First seen with the scoreboard at 5:22 of the 2nd; the three was hit at 5:30.
        Assert.Equal(Three, justIn.Read(1, Three, plays, Seen, period: 2, clockSeconds: 322));

        plays.Add(At(2, "Ivo Marsh defensive rebound", 345));
        Assert.Equal(Three, justIn.Read(1, Three, plays, Seen.AddSeconds(4), period: 2, clockSeconds: 318));

        plays.Add(At(3, "Ivo Marsh makes 26-foot three point jumper (Kit Arden assists)", 330));
        Assert.Null(justIn.Read(1, Three, plays, Seen.AddSeconds(8), period: 2, clockSeconds: 314));
    }

    [Fact]
    public void Just_in_is_let_go_once_a_play_plainly_later_arrives_that_is_not_it()
    {
        var plays = new List<GamecastPlay> { At(1, "Play 1", 400) };
        var justIn = new GamecastJustIn();
        Assert.NotNull(justIn.Read(1, Interception, plays, Seen, period: 2, clockSeconds: 322));

        // Later in the game than the scoreboard's clock when the sentence was first seen: the summary
        // has moved past it under words of its own, and the list is the better word now.
        plays.Add(At(2, "Something else entirely", 300));
        Assert.Null(justIn.Read(1, Interception, plays, Seen.AddSeconds(5), period: 2, clockSeconds: 300));
        Assert.Null(justIn.Read(1, Interception, plays, Seen.AddSeconds(10), period: 2, clockSeconds: 300));

        // A new sentence from the scoreboard is a new play just in.
        Assert.Equal("Timeout #1 by NE at 08:23.", justIn.Read(1, "Timeout #1 by NE at 08:23.", plays, Seen.AddSeconds(15), period: 2, clockSeconds: 300));
    }

    [Fact]
    public void A_play_with_no_clock_lets_just_in_go_only_if_espn_stamped_it_after_the_sentence_was_seen()
    {
        var plays = new List<GamecastPlay> { At(1, "Play 1", 400) };
        var justIn = new GamecastJustIn();
        Assert.NotNull(justIn.Read(1, Interception, plays, Seen));

        plays.Add(FakeGamecastData.Play(2, 1, "Kickoff") with { Period = null, ClockSeconds = null, Wallclock = Seen.AddSeconds(-20) });
        Assert.Equal(Interception, justIn.Read(1, Interception, plays, Seen.AddSeconds(5)));

        plays.Add(FakeGamecastData.Play(3, 1, "Penalty") with { Period = null, ClockSeconds = null, Wallclock = Seen.AddSeconds(6) });
        Assert.Null(justIn.Read(1, Interception, plays, Seen.AddSeconds(10)));
    }

    /// <summary>
    /// The review's fault (b), 2026-12-11: the summary ahead of the scoreboard, as the core API's lead
    /// makes it. The header's last play is held further back than the newest six, so it is found and
    /// never shown "Just in" over the newer play at the head.
    /// </summary>
    [Fact]
    public void A_scoreboard_play_held_well_back_in_the_list_is_not_just_in()
    {
        var plays = Enumerable.Range(1, 12)
            .Select(n => At(n, n == 3 ? Interception : $"Play {n}", 600 - n * 10))
            .ToList();

        Assert.Null(new GamecastJustIn().Read(1, Interception, plays, Seen));
    }

    [Fact]
    public void A_sentence_first_seen_when_the_list_already_holds_a_later_play_is_stale()
    {
        // The scoreboard's clock still says 5:30 with its last play; the summary already holds 5:10.
        var plays = new List<GamecastPlay> { At(1, "Play 1", 340), At(2, "Kit Arden makes free throw 1 of 2", 310) };
        var justIn = new GamecastJustIn();

        Assert.Null(justIn.Read(1, Interception, plays, Seen, period: 2, clockSeconds: 330));
        Assert.Null(justIn.Read(1, Interception, plays, Seen.AddSeconds(5), period: 2, clockSeconds: 330));

        // A scoreboard in step with the plays: just in, as ever.
        Assert.Equal(Three, new GamecastJustIn().Read(1, Three, plays, Seen, period: 2, clockSeconds: 305));
    }

    [Fact]
    public void Just_in_says_when_it_expires_and_nothing_once_it_is_let_go()
    {
        var plays = new List<GamecastPlay> { At(1, "Play 1", 400) };
        var justIn = new GamecastJustIn();
        Assert.Null(justIn.ExpiresAt);

        justIn.Read(1, Interception, plays, Seen, period: 2, clockSeconds: 322);
        Assert.Equal(Seen + GamecastJustIn.ExpireAfter, justIn.ExpiresAt);

        justIn.Read(1, Interception, plays, Seen + GamecastJustIn.ExpireAfter);
        Assert.Null(justIn.ExpiresAt);
    }

    [Theory]
    [InlineData("J.Hurts pass short left to A.Brown for 9 yards", "J.Hurts pass short left to A.Brown for 9 yards.", true)]
    [InlineData("J.Hurts  pass short left to A.Brown for 9 yards", "(4:12 - 2nd) J.Hurts pass short left to A.Brown for 9 yards (K.Joseph).", true)]
    [InlineData("END QUARTER 2", "End Quarter 2", true)]
    [InlineData("Timeout #1 by NE at 08:23.", "Timeout #2 by NE at 05:00.", false)]
    [InlineData("J.Hurts sacked", "J.Hurts sacked at WSH 40 for -7 yards", false)]
    public void The_same_play_is_found_under_the_scoreboards_and_the_summarys_words(string scoreboard, string summary, bool same)
    {
        var plays = new List<GamecastPlay> { FakeGamecastData.Play(1, 1, summary) };

        Assert.Equal(same, GamecastJustIn.Holds(GamecastJustIn.Normalise(scoreboard)!, plays));
    }

    [Fact]
    public void Only_the_newest_few_plays_are_looked_among()
    {
        var plays = Enumerable.Range(1, GamecastJustIn.Recent + 1)
            .Select(n => FakeGamecastData.Play(n, 1, n == 1 ? Interception : $"Play {n}"))
            .ToList();

        Assert.False(GamecastJustIn.Holds(GamecastJustIn.Normalise(Interception)!, plays));
        Assert.True(GamecastJustIn.Holds(GamecastJustIn.Normalise(Interception)!, plays.Take(GamecastJustIn.Recent).ToList()));
    }

    // ---- Next and last -------------------------------------------------------------------------

    [Fact]
    public void The_title_says_the_next_snap_and_the_head_the_last_play()
    {
        ThreePlays();
        var cut = Render();

        Assert.Equal("Next: PHI ball, 2nd & 6 at WSH 34", cut.Find(".gc__situation").TextContent);
        Assert.Equal("1003", cut.Find(".gc__head .gc__ticker .gc__ticker-lead").GetAttribute("data-play"));
        Assert.Empty(cut.FindAll(".gc__last"));
    }

    [Fact]
    public void With_no_play_drawn_the_titles_line_says_last_play()
    {
        _data.Header = FakeGamecastData.Live("mlb") with { LastPlay = "Single to left." };
        var cut = Render();

        Assert.Contains("Last play: Single to left.", cut.Find(".gc__last").TextContent);
    }

    /// <summary>
    /// The interception the scoreboard has and the summary does not: the header gives WSH the ball
    /// while the drive ESPN still calls current is PHI's. The field draws none of PHI's drive as
    /// current, says it is awaiting the play, and the head shows the interception just in.
    /// </summary>
    [Fact]
    public void A_field_whose_drive_the_header_has_moved_past_says_it_is_awaiting_the_play()
    {
        _data.Plays.AddRange([
            FakeGamecastData.Play(1, 1, "S.Barkley run for 3 yards"),
            FakeGamecastData.Play(2, 1, "J.Hurts pass incomplete")
        ]);
        _data.Drives.Add(FakeGamecastData.Drive(1, 1, 2, current: true, plays: 2, yards: 3) with { TeamId = null });
        _data.Header = FakeGamecastData.Live() with
        {
            PossessionTeamId = FakeGamecastData.HomeId,
            DownDistanceText = "1st & 10 at WSH 40",
            YardLine = 40,
            LastPlay = Interception
        };
        var cut = Render();

        // The drive ESPN sent with no side is still known as PHI's, from its plays.
        Assert.Empty(cut.FindComponent<FieldGraphic>().Instance.DrivePlays);
        Assert.Equal("Awaiting the play", cut.Find(".gc__fieldawait .gc__fieldnote").TextContent);
        Assert.Equal("PHI drive over, WSH ball. The play that ended it is not in yet.", cut.Find(".gc__fieldawait .gc__fieldline").TextContent);
        Assert.Equal("Next: WSH ball, 1st & 10 at WSH 40", cut.Find(".gc__situation").TextContent);
        Assert.Equal("true", cut.Find(".gc__ticker-lead").GetAttribute("data-just-in"));

        // The summary brings the interception and the new drive: the note goes.
        _data.Plays.Add(FakeGamecastData.Play(3, 1, Interception) with { IsTurnover = true });
        _data.Drives[0] = _data.Drives[0] with { IsCurrent = false, Result = "Interception" };
        _data.Drives.Add(FakeGamecastData.Drive(2, 4, 4, current: true) with { TeamId = FakeGamecastData.HomeId });
        Publish($"plays:{Id}");

        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll(".gc__fieldawait")), TimeSpan.FromSeconds(5));
        Assert.Empty(cut.FindAll(".gc__ticker-justin"));
    }

    /// <summary>
    /// The review's fault, 2026-12-11: after a punt, a score and its try, a missed field goal, a
    /// turnover on downs or a kickoff already landed, the header gives the ball to the other side
    /// before the next drive exists. The play is in, so nothing is awaited: the drive is said as
    /// finished, by what ended it. (A turnover on downs ESPN calls as such is the takeaway's, said
    /// as "Turnover" already.)
    /// </summary>
    [Theory]
    [InlineData("Punt", "B.Mann punts 45 yards to WSH 20", false, "Punt")]
    [InlineData("Extra Point Good", "J.Elliott extra point is GOOD", true, "Extra Point Good")]
    [InlineData("Field Goal Missed", "J.Elliott 52 yard field goal is No Good, Wide Right", false, "Field Goal Missed")]
    [InlineData("Kickoff", "J.Elliott kicks 65 yards from PHI 35 to end zone, Touchback", false, "Kickoff")]
    [InlineData("End of Half", "END QUARTER 2", false, "End of Half")]
    public void A_drive_whose_ending_play_is_in_is_said_as_finished_not_awaited(string type, string text, bool scoring, string words)
    {
        _data.Plays.AddRange([
            FakeGamecastData.Play(1, 1, "S.Barkley run for 3 yards"),
            FakeGamecastData.Play(2, 1, text, scoring) with { Type = type },
            // A timeout after it, filed under the same drive, is no play of the drive's.
            FakeGamecastData.Play(3, 1, "Timeout #1 by WSH at 04:12.") with { Type = "Timeout", TeamId = FakeGamecastData.HomeId }
        ]);
        _data.Drives.Add(FakeGamecastData.Drive(1, 1, 3, current: true, plays: 2, yards: 3));
        _data.Header = FakeGamecastData.Live() with { PossessionTeamId = FakeGamecastData.HomeId, DownDistanceText = "1st & 10 at WSH 25", YardLine = 25 };
        var cut = Render();

        Assert.Empty(cut.FindAll(".gc__fieldawait"));
        Assert.Equal("Drive over", cut.Find(".gc__fieldended .gc__fieldnote").TextContent);
        Assert.Equal("PHI", cut.Find(".gc__fieldended .gc__fieldside").TextContent);
        Assert.Equal(words, cut.Find(".gc__fieldended .gc__fieldline").TextContent);
    }

    [Fact]
    public void A_drive_with_a_result_or_no_longer_current_is_said_by_its_result_not_awaited()
    {
        _data.Plays.AddRange([FakeGamecastData.Play(1, 1, "S.Barkley run for 3 yards"), FakeGamecastData.Play(2, 1, "J.Hurts pass incomplete")]);
        _data.Drives.Add(FakeGamecastData.Drive(1, 1, 2, current: false, result: "Downs", plays: 2, yards: 3));
        _data.Header = FakeGamecastData.Live() with { PossessionTeamId = FakeGamecastData.HomeId, DownDistanceText = "1st & 10 at WSH 40", YardLine = 40 };
        var cut = Render();

        Assert.Empty(cut.FindAll(".gc__fieldawait"));
        Assert.Equal("Downs", cut.Find(".gc__fieldended .gc__fieldline").TextContent);
    }

    /// <summary>
    /// A drive ESPN sent with no side, whose newest play is the defence's timeout: the drive stays the
    /// offence's, so the field follows it and nothing is awaited.
    /// </summary>
    [Fact]
    public void A_defensive_timeout_does_not_hand_a_team_less_drive_to_the_defence()
    {
        _data.Plays.AddRange([
            FakeGamecastData.Play(1, 1, "S.Barkley run for 3 yards"),
            FakeGamecastData.Play(2, 1, "Timeout #1 by WSH at 04:12.") with { Type = "Timeout", TeamId = FakeGamecastData.HomeId }
        ]);
        _data.Drives.Add(FakeGamecastData.Drive(1, 1, 2, current: true, plays: 1, yards: 3) with { TeamId = null });
        var cut = Render();

        Assert.Empty(cut.FindAll(".gc__fieldawait"));
        Assert.Empty(cut.FindAll(".gc__fieldended"));
        Assert.NotEmpty(cut.FindComponent<FieldGraphic>().Instance.DrivePlays);
    }

    [Fact]
    public void A_field_on_the_drive_of_the_side_with_the_ball_awaits_nothing()
    {
        _data.Plays.AddRange([FakeGamecastData.Play(1, 1, "S.Barkley run for 3 yards")]);
        _data.Drives.Add(FakeGamecastData.Drive(1, 1, 1, current: true));
        var cut = Render();

        Assert.Empty(cut.FindAll(".gc__fieldawait"));
    }

    // ---- A watched game is read fast, and says so ------------------------------------------------

    [Fact]
    public void A_watched_game_the_last_poll_dealt_to_the_slow_lane_reads_as_live_not_in_turn()
    {
        const int game = 43;
        var lanes = new GamecastLanes();
        var data = DataOver(lanes, personalUse: true);
        lanes.Report(new GamecastFeedSnapshot(DateTimeOffset.UtcNow, 9, 4, new Dictionary<int, GamecastLane> { [game] = GamecastLane.Slow },
            new Dictionary<int, DateTimeOffset>(), new HashSet<int>(), TimeSpan.FromSeconds(5)));

        Assert.Equal(GamecastLane.Slow, data.Feed(game).Lane);

        // The window opens on it: read on the feed's next beat and every poll, so in the fast lane now.
        data.Watch(game);
        var reading = data.Feed(game);

        Assert.Equal(GamecastLane.Fast, reading.Lane);
        Assert.True(reading.WatchedFast);
        Assert.Equal(GamecastPanel.FeedState.Live,
            GamecastPanel.StateOf(GameStatus.Live, reading, TimeSpan.FromSeconds(10), isBreak: false));
    }

    [Fact]
    public void A_promoted_game_shows_its_freshness_not_read_in_turn()
    {
        _data.Reading = new GamecastFeedReading(true, GamecastLane.Fast, 9, 4, 5, TimeSpan.FromSeconds(15), 1, Promoted: true,
            WatchedPoll: TimeSpan.FromSeconds(5), WatchedFast: true);
        ThreePlays();
        var cut = Render();

        Assert.Empty(cut.FindAll(".gc__fresh--slow"));
        Assert.DoesNotContain("games are on", cut.Markup);
        Assert.Single(cut.FindAll(".gc__fresh-words"));
    }
}
