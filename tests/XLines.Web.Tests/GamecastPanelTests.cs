using Bunit;
using XLines.Core.Entities;
using XLines.Data.CrossReference;
using XLines.Desk.Primitives;
using XLines.Desk.Windowing;
using XLines.Ingestion.Services;
using XLines.Web.Components.Panels;
using XLines.Web.Components.Snippets;
using XLines.Web.Services;
using XLines.Web.Tests.Support;
using XLines.Web.Windowing;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;

namespace XLines.Web.Tests;

/// <summary>
/// The Gamecast window (spec 2026-10-24 §6.1, §6.4): it appends the plays after the last one it
/// holds rather than reloading, matches plays by id, never draws a play twice however its loads
/// overlap, hears only its own game, opens the drive in progress and folds the rest to their
/// result lines, draws the field from the home goal line, and is reached from a live NFL game's
/// window and the catalogue.
/// </summary>
public partial class GamecastPanelTests : DeskTestContext
{
    /// <summary>The window with no settle to wait out: a notice is heard at once.</summary>
    public sealed class Bench : GamecastPanel
    {
        protected override TimeSpan RefreshSettle => TimeSpan.Zero;
    }

    /// <summary>
    /// A clock the test can set, registered as this test's own <see cref="TimeProvider"/>: the box
    /// score's throttle can be stepped past without waiting half a minute. Unset, it is the system
    /// clock. One per test, never a static: a static was shared with every class running beside
    /// this one (HoverOnlyTitleTests reset it to null mid-test).
    /// </summary>
    private sealed class SteppedClock : TimeProvider
    {
        public DateTimeOffset? At { get; set; }

        public override DateTimeOffset GetUtcNow() => At ?? System.GetUtcNow();
    }

    private readonly SteppedClock _time = new();
    private readonly FakeGamecastData _data = new();
    private readonly FakeGameWindowData _window = new();
    private readonly BunitJSModuleInterop _clock;

    public GamecastPanelTests()
    {
        Services.AddSingleton<TimeProvider>(_time);
        Services.AddSingleton<IGamecastData>(_data);
        Services.AddSingleton<IGameWindowData>(_window);

        // The wager form the side card embeds (GamecastPanelWagerTests): its data seam, the slip and the toasts.
        Services.AddSingleton<XLines.Web.Services.IWagerData>(_wagers);
        Services.AddScoped<XLines.Web.Services.WagerSlip>();
        Services.AddScoped<XLines.Desk.Primitives.DeskToasts>();

        // The window hands the clock to the browser only once it is interactive; this bench is.
        SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Server", true));
        _clock = JSInterop.SetupModule("./js/gameclock.js");
        _clock.Mode = JSRuntimeMode.Loose;
    }

    private static string Id => BoardRows.GameId.ToString();

    /// <summary>
    /// The window, drawn and loaded; with <paramref name="reading"/>, that reading chosen in the side
    /// card's switch, by its name ("Play by play", "Stats", "Box score"), as the operator would.
    /// </summary>
    private IRenderedComponent<Bench> Render(string? windowId = null, string? reading = null)
    {
        var cut = RenderComponent<Bench>(p =>
        {
            p.Add(g => g.GameId, BoardRows.GameId);
            if (windowId is not null)
                p.AddCascadingValue("WindowId", windowId);
        });
        cut.WaitForAssertion(() => Assert.True(cut.FindAll(".ptitle").Count > 0 || cut.Markup.Contains("did not load")));
        if (reading is not null)
            Read(cut, reading);
        return cut;
    }

    /// <summary>The side card's reading on screen, by its key.</summary>
    private static string? Reading(IRenderedFragment cut) => cut.Find(".gc__sidecard").GetAttribute("data-reading");

    /// <summary>The readings the side card's switch offers, by name, in its order.</summary>
    private static string[] Offered(IRenderedFragment cut)
    {
        // One reading is a statement, not a key: nothing to open.
        if (cut.FindAll(".gc__switch .popup__key").Count == 0)
            return cut.FindAll(".gc__switch .popup__label").Select(l => l.TextContent.Trim()).ToArray();

        cut.Find(".gc__switch .popup__key").Click();
        var names = cut.FindAll(".gc__switch [role='menuitemradio'] .menu__label").Select(l => l.TextContent.Trim()).ToArray();
        cut.Find(".gc__switch .popup__key").Click();
        return names;
    }

    /// <summary>What each reading says it holds in the switch's list, by name.</summary>
    private static Dictionary<string, string?> Details(IRenderedFragment cut)
    {
        cut.Find(".gc__switch .popup__key").Click();
        var details = cut.FindAll(".gc__switch [role='menuitemradio']").ToDictionary(
            i => i.QuerySelector(".menu__label")!.TextContent.Trim(),
            i => i.QuerySelector(".menu__desc")?.TextContent.Trim());
        cut.Find(".gc__switch .popup__key").Click();
        return details;
    }

    /// <summary>Chooses a reading in the side card's switch, by its name, as the operator would.</summary>
    private static void Read(IRenderedFragment cut, string reading)
    {
        if (cut.FindAll(".gc__switch .popup__key").Count == 0)
        {
            Assert.Equal(reading, cut.Find(".gc__switch .popup__label").TextContent.Trim());
            return;
        }

        cut.Find(".gc__switch .popup__key").Click();
        cut.FindAll(".gc__switch [role='menuitemradio']")
            .Single(i => i.QuerySelector(".menu__label")!.TextContent.Trim() == reading)
            .Click();
        cut.WaitForAssertion(() => Assert.Equal(reading, cut.Find(".gc__switch .popup__label").TextContent.Trim()));
    }

    private void Publish(params string[] tokens)
        => Services.GetRequiredService<DeskSignals>().Publish(tokens.ToHashSet());

    private static string?[] Seqs(IRenderedFragment cut, string rows = ".gc__play")
        => cut.FindAll(rows).Select(r => r.GetAttribute("data-seq")).ToArray();

    private static string?[] Ids(IRenderedFragment cut)
        => cut.FindAll(".gc__play").Select(r => r.GetAttribute("data-play")).ToArray();

    /// <summary>Presses one of the window's sections, by its label.</summary>
    private static Task Show(IRenderedFragment cut, string section)
        => cut.FindAll("[role='tab']").Single(t => t.TextContent.Trim() == section).ClickAsync(new());

    /// <summary>Drive 1 is done (PHI touchdown); drive 2 is on the field with plays 3 and 4.</summary>
    private void TwoDrives()
    {
        _data.Plays.AddRange([
            FakeGamecastData.Play(1, 1, "J.Hurts run for 4 yards"),
            FakeGamecastData.Play(2, 1, "J.Hurts pass to D.Smith for a touchdown", scoring: true),
            FakeGamecastData.Play(3, 2, "S.Barkley run for 3 yards"),
            FakeGamecastData.Play(4, 2, "J.Hurts pass incomplete")
        ]);
        _data.Drives.AddRange([
            FakeGamecastData.Drive(1, 1, 2, current: false, result: "TD", plays: 7, yards: 62, elapsed: "3:48", score: true),
            FakeGamecastData.Drive(2, 3, 4, current: true, plays: 2, yards: 3)
        ]);
    }

    /// <summary>Four plays and no drives: the log is one flat list of every play held.</summary>
    private void FourPlays()
    {
        for (var s = 1; s <= 4; s++)
            _data.Plays.Add(FakeGamecastData.Play(s, null, $"Play {s}"));
    }

    // ---- Append, not reload ----------------------------------------------------------------

    [Fact]
    public void A_plays_notice_for_this_game_appends_the_plays_after_the_last_one_held()
    {
        TwoDrives();
        var cut = Render(reading: "Play by play");
        Assert.Equal(2, cut.FindAll("[data-drive='2'] .gc__plays .gc__play").Count);
        var headers = _data.TitleReads;

        _data.Plays.Add(FakeGamecastData.Play(5, 2, "S.Barkley run for 11 yards"));
        _data.Drives[1] = FakeGamecastData.Drive(2, 3, 5, current: true, plays: 3, yards: 14);
        Signal("plays", Id);

        cut.WaitForAssertion(() => Assert.Equal(3, cut.FindAll(".gc__plays .gc__play").Count), TimeSpan.FromSeconds(5));

        // The opening read was the snapshot; the notice made one read, of what was written since
        // the newest stamp the snapshot held. Nothing read the whole game again, and the header
        // waits for its own notice.
        Assert.Equal(1, _data.SnapshotReads);
        var since = Assert.Single(_data.ChangeReadsSince);
        Assert.NotNull(since);
        Assert.Equal(headers, _data.TitleReads);

        // Newest first, and the rows already drawn are the same rows, keyed by the play.
        Assert.Equal(new string?[] { "5", "4", "3" }, Seqs(cut, ".gc__plays .gc__play"));
    }

    [Fact]
    public void Each_play_row_is_keyed_by_its_play_so_an_append_inserts_rather_than_rewrites()
    {
        var source = File.ReadAllText(Path.Combine(Repo.Root(), "src", "XLines.Web", "Components", "Snippets", "PlayLog.razor"));

        Assert.Contains("<li class=\"gc__play @(play.IsScoring ? \"gc__play--score\" : null) @(play.Id == Fresh ? \"gc__play--new\" : null)", source);
        Assert.Contains("@key=\"play.Id\" data-seq=\"@play.Sequence\"", source);
    }

    [Fact]
    public void Plays_stored_at_sequence_zero_are_drawn_when_the_window_opens()
    {
        _data.Plays.Add(FakeGamecastData.Play(0, null, "Kickoff, no sequence sent"));
        _data.Plays.Add(FakeGamecastData.Play(1, null, "J.Hurts run for 4 yards"));

        var cut = Render();

        Assert.Equal(new string?[] { "1", "0" }, Seqs(cut));
    }

    [Fact]
    public void A_play_rewritten_in_place_replaces_its_row_on_the_next_notice()
    {
        TwoDrives();
        var cut = Render(reading: "Play by play");

        // ESPN keeps the sequence across a review; only the text changes.
        _data.Plays[3] = FakeGamecastData.Play(4, 2, "J.Hurts pass short left to A.Brown for 12 yards (reversed on review)");
        Signal("plays", Id);

        cut.WaitForAssertion(() => Assert.Contains("reversed on review", cut.Find("[data-seq='4']").TextContent), TimeSpan.FromSeconds(5));
        Assert.Equal(2, cut.FindAll(".gc__plays .gc__play").Count);
    }

    /// <summary>
    /// GamecastWriter updates a stored play's sequence when ESPN renumbers it. The window matches
    /// by id: the play moves to its new place and is drawn once, never once per sequence.
    /// </summary>
    [Fact]
    public void A_play_whose_sequence_changes_is_matched_by_its_id_and_drawn_once()
    {
        FourPlays();
        var cut = Render();

        // Play 4 (id 1004) is renumbered to 6, and a new play 5 lands before it.
        _data.Plays[3] = FakeGamecastData.Play(6, null, "Play 4, renumbered", id: 1004);
        _data.Plays.Add(FakeGamecastData.Play(5, null, "Play 5"));
        Signal("plays", Id);

        cut.WaitForAssertion(() => Assert.Contains("renumbered", cut.Markup), TimeSpan.FromSeconds(5));
        Assert.Equal(new string?[] { "6", "5", "3", "2", "1" }, Seqs(cut));
        Assert.Equal(Ids(cut).Distinct().Count(), Ids(cut).Length);
    }

    /// <summary>
    /// The correction read takes the drive in progress again from its first play. A play in it
    /// the window did not hold — inserted late, below the last sequence held — is added in its
    /// place rather than skipped because its sequence is not past the last.
    /// </summary>
    [Fact]
    public void A_correction_read_adds_a_play_below_the_last_sequence_it_did_not_hold()
    {
        TwoDrives();
        _data.Plays.Add(FakeGamecastData.Play(6, 2, "S.Barkley run for 11 yards"));
        var cut = Render(reading: "Play by play");

        _data.Plays.Add(FakeGamecastData.Play(5, 2, "Timeout PHI, inserted late", id: 2000));
        Signal("plays", Id);

        cut.WaitForAssertion(() => Assert.Contains("inserted late", cut.Markup), TimeSpan.FromSeconds(5));
        Assert.Equal(new string?[] { "6", "5", "4", "3" }, Seqs(cut, ".gc__plays .gc__play"));
    }

    [Fact]
    public void A_notice_for_another_game_does_nothing()
    {
        TwoDrives();
        var cut = Render();
        var (rows, states) = (_data.RowReads, _data.StateReads);

        Signal("plays", "4123");
        Signal("games", "4123");

        // A notice for this game afterwards is heard: once it has been read, the other game's
        // would have been too, had the window heard them.
        _data.Header = FakeGamecastData.Live() with { AwayScore = 14 };
        Signal("games", Id);
        cut.WaitForAssertion(() => Assert.Contains("14", cut.Find(".ptitle").TextContent), TimeSpan.FromSeconds(5));

        Assert.Equal((rows, states + 1), (_data.RowReads, _data.StateReads));
    }

    /// <summary>
    /// Each notice reads its own part (review 2026-12-09 §3.1): the window's load reads the whole
    /// title once, a <c>games</c> notice the game's state row alone (the close carried from the last
    /// read of the line), and an <c>odds</c> notice the close alone — never the board row per pass.
    /// </summary>
    [Fact]
    public void A_games_notice_reads_the_state_alone_and_an_odds_notice_the_close_alone()
    {
        TwoDrives();
        var cut = Render();
        Assert.Equal((1, 0, 0), (_data.HeaderReads, _data.StateReads, _data.CloseReads));
        var rows = _data.RowReads;
        Assert.Contains("Closed", cut.Find(".gc__close").TextContent);

        _data.Header = FakeGamecastData.Live() with { AwayScore = 14 };
        Signal("games", Id);

        cut.WaitForAssertion(() => Assert.Contains("14", cut.Find(".ptitle").TextContent), TimeSpan.FromSeconds(5));
        Assert.Equal((1, 1, 0), (_data.HeaderReads, _data.StateReads, _data.CloseReads));
        Assert.Equal(rows, _data.RowReads);

        // The close survives the state read, which carries none of its own.
        Assert.Contains("Closed", cut.Find(".gc__close").TextContent);

        _data.Header = _data.Header with { Close = new XLines.Data.Gamecast.GamecastClose(-6.5m, 47.5m, true) };
        Signal("odds", Id);

        cut.WaitForAssertion(() => Assert.Contains("47.5", cut.Find(".gc__close").TextContent), TimeSpan.FromSeconds(5));
        Assert.Equal((1, 1, 1), (_data.HeaderReads, _data.StateReads, _data.CloseReads));
        Assert.Equal(rows, _data.RowReads);
    }

    // ---- Overlapping loads -----------------------------------------------------------------

    /// <summary>
    /// Try again pressed while a refresh's load is in flight: both loads are past their first
    /// await before either has its plays. Only the later applies, and every play is drawn once —
    /// a duplicate row key would end the circuit.
    /// </summary>
    [Fact]
    public async Task Try_again_during_a_refresh_draws_each_play_once()
    {
        FourPlays();
        _data.HeaderError = new InvalidOperationException("database restarting");
        var cut = Render();
        Assert.Contains("did not load", cut.Markup);

        _data.HeaderError = null;
        _data.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Signal("games", Id);
        cut.WaitForState(() => _data.Waiting == 1, TimeSpan.FromSeconds(5));

        var retry = cut.FindAll("button").First(b => b.TextContent.Contains("Try again"));
        var click = retry.ClickAsync(new MouseEventArgs());
        cut.WaitForState(() => _data.Waiting == 2, TimeSpan.FromSeconds(5));

        _data.Gate.SetResult();
        await click;

        cut.WaitForAssertion(() => Assert.Equal(new string?[] { "4", "3", "2", "1" }, Seqs(cut)), TimeSpan.FromSeconds(5));
        Assert.Equal(Ids(cut).Distinct().Count(), Ids(cut).Length);
    }

    /// <summary>Two appends in flight at once: the play both see is drawn once.</summary>
    [Fact]
    public void Two_appends_in_flight_at_once_draw_a_new_play_once()
    {
        FourPlays();
        var cut = Render();

        _data.Plays.Add(FakeGamecastData.Play(5, null, "Play 5"));
        _data.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Signal("plays", Id);
        cut.WaitForState(() => _data.Waiting == 1, TimeSpan.FromSeconds(5));
        Signal("plays", Id);
        cut.WaitForState(() => _data.Waiting == 2, TimeSpan.FromSeconds(5));

        _data.Gate.SetResult();

        cut.WaitForAssertion(() => Assert.Equal(new string?[] { "5", "4", "3", "2", "1" }, Seqs(cut)), TimeSpan.FromSeconds(5));
    }

    /// <summary>
    /// A plays notice that lands while a full load is in flight waits for it, then appends onto
    /// what it drew: the play it brings is drawn once, after the load.
    /// </summary>
    [Fact]
    public async Task An_append_during_a_full_load_waits_for_it_and_draws_each_play_once()
    {
        FourPlays();
        _data.HeaderError = new InvalidOperationException("database restarting");
        var cut = Render();

        _data.HeaderError = null;
        _data.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var retry = cut.FindAll("button").First(b => b.TextContent.Contains("Try again"));
        var click = retry.ClickAsync(new MouseEventArgs());
        cut.WaitForState(() => _data.Waiting == 1, TimeSpan.FromSeconds(5));

        _data.Plays.Add(FakeGamecastData.Play(5, null, "Play 5"));
        Signal("plays", Id);

        _data.Gate.SetResult();
        await click;

        cut.WaitForAssertion(() => Assert.Equal(new string?[] { "5", "4", "3", "2", "1" }, Seqs(cut)), TimeSpan.FromSeconds(5));
    }

    // ---- Independent reads ------------------------------------------------------------------

    [Fact]
    public void A_header_read_that_fails_still_appends_the_plays_and_says_the_refresh_failed()
    {
        TwoDrives();
        var window = Services.GetRequiredService<WindowManager>().Open(WindowCatalog.Find(WindowCatalog.Gamecast)!,
            new Dictionary<string, object> { ["GameId"] = BoardRows.GameId });
        var cut = Render(window.Id);

        _data.HeaderError = new InvalidOperationException("header timed out");
        _data.Plays.Add(FakeGamecastData.Play(5, 2, "S.Barkley run for 11 yards"));
        Publish(DeskSignals.Address("games", Id), DeskSignals.Address("plays", Id));

        cut.WaitForAssertion(() => Assert.Contains("S.Barkley run for 11 yards", cut.Markup), TimeSpan.FromSeconds(5));
        cut.WaitForAssertion(() => Assert.Equal(PulseState.Warn, window.Pulse), TimeSpan.FromSeconds(5));
        Assert.DoesNotContain("did not load", cut.Markup);
    }

    [Fact]
    public void A_plays_read_that_fails_still_moves_the_header()
    {
        TwoDrives();
        var window = Services.GetRequiredService<WindowManager>().Open(WindowCatalog.Find(WindowCatalog.Gamecast)!,
            new Dictionary<string, object> { ["GameId"] = BoardRows.GameId });
        var cut = Render(window.Id, "Play by play");

        _data.PlaysError = new InvalidOperationException("plays timed out");
        _data.Header = FakeGamecastData.Live() with { AwayScore = 14 };
        Publish(DeskSignals.Address("games", Id), DeskSignals.Address("plays", Id));

        cut.WaitForAssertion(() => Assert.Contains("14", cut.Find(".ptitle").TextContent), TimeSpan.FromSeconds(5));
        cut.WaitForAssertion(() => Assert.Equal(PulseState.Warn, window.Pulse), TimeSpan.FromSeconds(5));
        Assert.Equal(2, cut.FindAll(".gc__plays .gc__play").Count);
    }

    // ---- The drive log ---------------------------------------------------------------------

    [Fact]
    public void The_drive_in_progress_is_open_and_the_previous_one_is_folded_to_its_result()
    {
        TwoDrives();
        var cut = Render(reading: "Play by play");

        Assert.Equal("true", cut.Find("[data-drive='2'] > summary").GetAttribute("aria-expanded"));
        Assert.Equal("false", cut.Find("[data-drive='1'] > summary").GetAttribute("aria-expanded"));
        Assert.Contains("7 plays, 62 yds, 3:48 · TD", cut.Find("[data-drive='1']").TextContent);
        Assert.Single(cut.FindAll(".gc__plays"));

        // The current drive's plays, newest first; the folded drive's are not drawn.
        Assert.Equal(new string?[] { "4", "3" }, Seqs(cut, ".gc__plays .gc__play"));
    }

    [Fact]
    public async Task One_drive_is_open_at_a_time()
    {
        TwoDrives();
        var cut = Render(reading: "Play by play");

        await cut.Find("[data-drive='1'] > summary").ClickAsync(new());

        Assert.Equal("true", cut.Find("[data-drive='1'] > summary").GetAttribute("aria-expanded"));
        Assert.Equal("false", cut.Find("[data-drive='2'] > summary").GetAttribute("aria-expanded"));
        Assert.Single(cut.FindAll(".gc__plays"));
        Assert.Equal(new string?[] { "2", "1" }, Seqs(cut, ".gc__plays .gc__play"));

        // Pressed again, it closes, and nothing is open.
        await cut.Find("[data-drive='1'] > summary").ClickAsync(new());
        Assert.Empty(cut.FindAll(".gc__plays"));
    }

    /// <summary>
    /// A play ESPN filed under no drive is still drawn: inside the drive whose sequence range
    /// holds it, or else in an "Other plays" group, as it is in the scoring and the chart.
    /// </summary>
    [Fact]
    public async Task A_play_with_no_drive_is_drawn_in_the_drive_that_holds_it_or_under_other_plays()
    {
        _data.Plays.AddRange([
            FakeGamecastData.Play(1, 1, "J.Hurts run for 4 yards"),
            FakeGamecastData.Play(3, 2, "S.Barkley run for 3 yards"),
            FakeGamecastData.Play(4, null, "Timeout Washington"),
            FakeGamecastData.Play(5, 2, "J.Hurts pass incomplete"),
            FakeGamecastData.Play(9, null, "Two-minute warning")
        ]);
        _data.Drives.AddRange([
            FakeGamecastData.Drive(1, 1, 1, current: false, result: "Punt"),
            FakeGamecastData.Drive(2, 3, 5, current: true)
        ]);

        var cut = Render(reading: "Play by play");

        Assert.Equal(new string?[] { "5", "4", "3" }, Seqs(cut, ".gc__plays .gc__play"));

        var other = cut.Find("[data-drive='other']");
        Assert.Contains("Other plays", other.TextContent);
        await other.QuerySelector("summary")!.ClickAsync(new());
        Assert.Equal(new string?[] { "9" }, Seqs(cut, ".gc__plays .gc__play"));
    }

    [Fact]
    public void A_long_drive_virtualises_its_rows_with_list_item_spacers()
    {
        for (var s = 1; s <= PlayLog.DefaultVirtualizeAt + 5; s++)
            _data.Plays.Add(FakeGamecastData.Play(s, null, $"Play {s}"));

        var cut = Render();

        // Every child of the list is a list item, the spacers included.
        var log = cut.Find("ol.gc__log");
        Assert.NotEmpty(log.Children);
        Assert.All(log.Children, c => Assert.Equal("LI", c.TagName));
    }

    [Fact]
    public void A_drive_line_leaves_out_what_the_provider_did_not_send()
    {
        Assert.Equal("7 plays, 62 yds, 3:48 · TD",
            GamecastPanel.DriveLine(FakeGamecastData.Drive(1, 1, 2, false, "TD", 7, 62, "3:48")));
        Assert.Equal("2 plays, 3 yds · In progress",
            GamecastPanel.DriveLine(FakeGamecastData.Drive(2, 3, 4, true, null, 2, 3)));
        Assert.Equal("No plays yet · Punt", GamecastPanel.DriveLine(FakeGamecastData.Drive(3, 5, 5, false, "Punt")));
    }

    [Fact]
    public void The_drives_sit_under_a_heading_for_their_period()
    {
        TwoDrives();
        var cut = Render(reading: "Play by play");

        var heading = Assert.Single(cut.FindAll(".gc__period"));
        Assert.Equal("2nd quarter", heading.TextContent.Trim());
        Assert.Equal("Overtime", XLines.Core.Analytics.Periods.Name("nfl", 5));
    }

    /// <summary>A game that is over reads as a league's play-by-play does: from the kickoff down.</summary>
    [Fact]
    public async Task A_final_reads_from_the_kickoff_down()
    {
        _data.Header = FakeGamecastData.Live(status: GameStatus.Final);
        TwoDrives();
        var cut = Render(reading: "Play by play");

        Assert.Equal(new string?[] { "1", "2" }, cut.FindAll(".gc__drive").Select(d => d.GetAttribute("data-drive")).ToArray());

        await cut.Find("[data-drive='1'] > summary").ClickAsync(new());
        Assert.Equal(new string?[] { "1", "2" }, Seqs(cut, ".gc__plays .gc__play"));
    }

    [Fact]
    public void Every_play_opens_each_drive_and_leaves_nothing_to_fold()
    {
        TwoDrives();
        var cut = Render(reading: "Play by play");

        cut.Find("label[title^='Open every drive'] input").Change(true);

        Assert.Equal(new string?[] { "4", "3", "2", "1" }, Seqs(cut, ".gc__plays .gc__play"));
        Assert.Empty(cut.FindAll(".gc__drive summary"));
        Assert.Contains("7 plays, 62 yds, 3:48 · TD", cut.Find("[data-drive='1']").TextContent);
    }

    [Fact]
    public void A_drive_row_says_the_score_it_left_away_side_first()
    {
        TwoDrives();
        var cut = Render(reading: "Play by play");

        Assert.Equal("PHI 7–3 WSH", cut.Find("[data-drive='1'] .gc__tally").TextContent);
    }

    /// <summary>
    /// The field line is the strip's frame: away's goal on the left, yard lines counted from the
    /// home goal. A drive from the 75 with the ball now on the 34 ran from 25 to 66.
    /// </summary>
    [Fact]
    public void A_drives_field_line_runs_from_its_start_to_its_end_or_to_the_ball()
    {
        var current = FakeGamecastData.Drive(2, 3, 4, current: true);
        Assert.Equal((25d, 41d), GamecastPanel.DriveSpan(current, ballOn: 34));

        var done = FakeGamecastData.Drive(1, 1, 2, current: false) with { EndYardLine = 0 };
        Assert.Equal((25d, 75d), GamecastPanel.DriveSpan(done, ballOn: 34));

        // A drive that went nowhere still draws a mark; one with no end known draws none.
        Assert.Equal((25d, 2d), GamecastPanel.DriveSpan(done with { EndYardLine = 75 }, null));
        Assert.Null(GamecastPanel.DriveSpan(FakeGamecastData.Drive(1, 1, 2, current: false), ballOn: 34));
    }

    // ---- The line score --------------------------------------------------------------------

    [Fact]
    public void The_line_score_is_away_over_home_with_the_total_last_and_the_side_ahead_marked()
    {
        _data.Header = FakeGamecastData.Live() with { AwayLinescore = [7, 0], HomeLinescore = [0, 3] };
        var cut = Render(reading: "Stats");

        var rows = cut.FindAll(".linescore__table tbody tr");
        Assert.Equal(new string?[] { "PHI", "WSH" }, rows.Select(r => r.GetAttribute("data-line")).ToArray());
        Assert.Equal(new[] { "7", "0", "7" }, rows[0].QuerySelectorAll("td").Select(c => c.TextContent).ToArray());
        Assert.Equal(new[] { "0", "3", "3" }, rows[1].QuerySelectorAll("td").Select(c => c.TextContent).ToArray());
        Assert.Contains("linescore__ahead", rows[0].ClassName);
        Assert.DoesNotContain("linescore__ahead", rows[1].ClassName ?? string.Empty);
    }

    [Fact]
    public void A_game_not_yet_started_has_no_line_score()
    {
        _data.Header = FakeGamecastData.Live(status: GameStatus.Scheduled) with { AwayLinescore = [], HomeLinescore = [] };
        var cut = Render();

        Assert.Empty(cut.FindAll(".linescore"));
    }

    // ---- The field strip -------------------------------------------------------------------

    /// <summary>
    /// LAC (away) at its own 20 in LAC @ LAR read yardLine 80 (Game.YardLine): 20 yards from the
    /// left end zone's goal line, going right, needing 10 — the line of gain at its own 30 — and
    /// the red zone the home side's 20, on the right.
    /// </summary>
    [Fact]
    public void An_away_possession_is_drawn_from_the_left_going_right()
    {
        var marks = FieldGeometry.Marks(yardLine: 80, distance: 10, homeBall: false)!;

        Assert.Equal(30, marks.Spot);
        Assert.Equal(40, marks.Gain);
        Assert.Equal((90d, 110d), (marks.RedFrom, marks.RedTo));
        Assert.False(marks.Leftward);
        Assert.False(marks.InRedZone);
    }

    /// <summary>MIA (home) at its own 29 in NE @ MIA read 29: near the right end zone, going left.</summary>
    [Fact]
    public void A_home_possession_is_drawn_from_the_right_going_left()
    {
        var marks = FieldGeometry.Marks(yardLine: 29, distance: 7, homeBall: true)!;

        Assert.Equal(81, marks.Spot);
        Assert.Equal(74, marks.Gain);
        Assert.Equal((10d, 30d), (marks.RedFrom, marks.RedTo));
        Assert.True(marks.Leftward);
        Assert.False(marks.InRedZone);

        // At the away 15 (85 from home), inside the red zone; goal to go stops at the goal line.
        var close = FieldGeometry.Marks(yardLine: 85, distance: 15, homeBall: true)!;
        Assert.True(close.InRedZone);
        Assert.Equal(FieldGeometry.EndZone, close.Gain);
    }

    // The field's own marks — the ball, the line to gain, the red zone, no outline, the field
    // alone with nobody on the ball — are FieldGraphicTests'. Here: what the window hands it.

    [Fact]
    public void A_live_games_field_card_draws_the_field_with_the_situation_as_its_name()
    {
        var cut = Render("gc-1");

        var card = cut.Find("section.wsection.gc__fieldcard");
        Assert.Equal("Field", card.QuerySelector(".wgroup__bar .wgroup__title")!.TextContent.Trim());

        // The gamecast leads the stage, keyed "view", beside the side card; it enlarges and does not fold.
        Assert.Equal("view", card.GetAttribute("data-section-key"));
        Assert.Contains("gc__fieldcard", cut.Find(".gc__stage > .gc__pair").FirstElementChild!.ClassList);
        Assert.NotNull(card.QuerySelector(".wgroup__bar > button.wgroup__enlarge"));
        Assert.Null(card.QuerySelector("button.wgroup__disclose"));

        var graphic = cut.FindComponent<FieldGraphic>().Instance;
        Assert.Equal("Field: PHI ball, 2nd and 6 at WSH 34", graphic.Label);
        Assert.Equal((34, 6, (bool?)false), (graphic.YardLine, graphic.Distance, graphic.HomeBall));
        Assert.Equal(("WSH", "PHI"), (graphic.HomeAbbrev, graphic.AwayAbbrev));
        Assert.Equal("img", card.QuerySelector(".fieldgraphic svg")!.GetAttribute("role"));
    }

    [Fact]
    public void The_field_is_handed_the_drive_on_the_field_and_only_its_plays()
    {
        TwoDrives();
        var cut = Render();

        var graphic = cut.FindComponent<FieldGraphic>().Instance;
        Assert.Equal(new long[] { 3, 4 }, graphic.DrivePlays.Select(p => p.Sequence).ToArray());
        Assert.Equal(75, graphic.DriveStartYardLine);
    }

    /// <summary>
    /// After a pick-six ESPN keeps the beaten drive current until the kickoff, with the ball the
    /// other side's: its plays are not drawn under that side's ball.
    /// </summary>
    [Fact]
    public void A_current_drive_that_is_not_the_side_with_the_balls_gives_the_field_no_plays()
    {
        TwoDrives();
        _data.Drives[1] = _data.Drives[1] with { TeamId = FakeGamecastData.AwayId };
        _data.Header = FakeGamecastData.Live() with { PossessionTeamId = FakeGamecastData.HomeId };
        var cut = Render();

        var graphic = cut.FindComponent<FieldGraphic>().Instance;
        Assert.Empty(graphic.DrivePlays);
        Assert.Null(graphic.DriveStartYardLine);
    }

    [Fact]
    public void With_no_drive_on_the_field_the_field_gets_no_plays()
    {
        FourPlays();
        var cut = Render();

        var graphic = cut.FindComponent<FieldGraphic>().Instance;
        Assert.Empty(graphic.DrivePlays);
        Assert.Null(graphic.DriveStartYardLine);
    }

    [Theory]
    [InlineData(GameStatus.Final)]
    [InlineData(GameStatus.Scheduled)]
    public void A_game_not_started_or_a_final_with_no_drives_has_no_field_card(GameStatus status)
    {
        _data.Header = FakeGamecastData.Live(status: status);
        var cut = Render();

        Assert.Empty(cut.FindAll(".gc__fieldcard"));
        Assert.Empty(cut.FindComponents<FieldGraphic>());
    }

    /// <summary>
    /// Live, the players on the last play are set under the field and the clubs' colours reach the
    /// field and the chart; the window hands them on as the header has them.
    /// </summary>
    [Fact]
    public void Live_the_last_plays_players_sit_under_the_field_and_the_clubs_colours_reach_it()
    {
        var header = FakeGamecastData.Live();
        _data.Header = header with
        {
            Home = header.Home with { Color = "5a1414" },
            Away = header.Away with { Color = "004c54" },
            LastPlayAthletes = [new XLines.Data.Gamecast.GamecastAthlete("4040715", "J.Hurts", "Jalen Hurts", "1", "QB", FakeGamecastData.AwayId, null)]
        };
        var cut = Render();

        Assert.Equal("4040715", cut.Find(".gc__fieldcard .lastplayers__who").GetAttribute("data-athlete"));
        Assert.Equal(("5a1414", "004c54"), (Field(cut).HomeColor, Field(cut).AwayColor));
    }

    [Fact]
    public void A_final_draws_no_players_on_a_last_play()
    {
        ThreeFinishedDrives();
        _data.Header = _data.Header! with
        {
            LastPlayAthletes = [new XLines.Data.Gamecast.GamecastAthlete("4040715", "J.Hurts", "Jalen Hurts", "1", "QB", FakeGamecastData.AwayId, null)]
        };
        var cut = Render();

        Assert.Empty(cut.FindAll(".lastplayers"));
    }

    // ---- One drive selected: the log, the chart and the field ------------------------------

    /// <summary>
    /// A final in three drives: PHI's touchdown (plays 1–2, from its 25 to the end zone), WSH's
    /// punt (3–4), and PHI's last drive, run out on downs (5). None is current.
    /// </summary>
    private void ThreeFinishedDrives()
    {
        _data.Header = FakeGamecastData.Live(status: GameStatus.Final);
        _data.Plays.AddRange([
            FakeGamecastData.Play(1, 1, "J.Hurts run for 4 yards"),
            FakeGamecastData.Play(2, 1, "J.Hurts pass to D.Smith for a touchdown", scoring: true),
            FakeGamecastData.Play(3, 2, "B.Robinson run for 2 yards"),
            FakeGamecastData.Play(4, 2, "T.Way punts 48 yards"),
            FakeGamecastData.Play(5, 3, "J.Hurts pass incomplete")
        ]);
        _data.Drives.AddRange([
            FakeGamecastData.Drive(1, 1, 2, current: false, result: "TD", plays: 7, yards: 62, elapsed: "3:48", score: true) with { EndYardLine = 0 },
            FakeGamecastData.Drive(2, 3, 4, current: false, result: "Punt", plays: 2, yards: 2)
                with { TeamId = FakeGamecastData.HomeId, TeamAbbrev = "WSH", StartYardLine = 25, EndYardLine = 27 },
            FakeGamecastData.Drive(3, 5, 5, current: false, result: "Downs", plays: 1, yards: 0) with { EndYardLine = 75 }
        ]);
    }

    private FieldGraphic Field(IRenderedFragment cut) => cut.FindComponent<FieldGraphic>().Instance;

    private static long[] FieldSeqs(FieldGraphic graphic) => graphic.DrivePlays.Select(p => p.Sequence).ToArray();

    private static IReadOnlyList<AngleSharp.Dom.IElement> LiveDriveKeys(IRenderedFragment cut)
        => cut.FindAll(".gc__fieldcard .wgroup__bar button").Where(b => b.TextContent.Trim().StartsWith("Back to live", StringComparison.Ordinal)).ToList();

    [Fact]
    public void A_final_replays_its_last_scoring_drive_on_the_field()
    {
        ThreeFinishedDrives();
        var cut = Render();

        var card = cut.Find("section.wsection.gc__fieldcard");
        Assert.Equal("Field", card.QuerySelector(".wgroup__bar .wgroup__title")!.TextContent.Trim());

        var graphic = Field(cut);
        Assert.True(graphic.Replay);
        Assert.Equal(new long[] { 1, 2 }, FieldSeqs(graphic));
        Assert.Equal((false, 75, 0, "TD"), (graphic.HomeBall!.Value, graphic.DriveStartYardLine!.Value, graphic.DriveEndYardLine!.Value, graphic.DriveResult));
        Assert.Equal("Field: PHI drive, 7 plays, 62 yds, 3:48, TD", graphic.Label);

        // The card says which drive it is, in the drive log's own words.
        var caption = card.QuerySelector(".gc__fielddrive")!;
        Assert.Contains("PHI", caption.TextContent);
        Assert.Contains("7 plays, 62 yds, 3:48 · TD", caption.TextContent);

        // A final has no live drive to return to; the chart marks the drive on the field.
        Assert.Empty(LiveDriveKeys(cut));
        Assert.Equal("true", cut.Find(".drivechart__row[data-sequence='1']").GetAttribute("aria-pressed"));
    }

    /// <summary>
    /// A play pressed on the field is chosen: its drive opens in the log, its row is marked as the
    /// current one, and the field and the log share the window's one pointer. Choosing another
    /// drive lets the play go.
    /// </summary>
    [Fact]
    public void Pressing_an_earlier_play_in_the_ticker_puts_its_drive_on_the_field_and_marks_its_row()
    {
        TwoDrives();
        var cut = Render();

        // The drive in progress is on the field; the touchdown before it is in the ticker's keys. The
        // side card opens on the drive chart, so no log is drawn yet.
        Assert.Equal(2, cut.FindComponent<FieldGraphic>().Instance.Drive);
        var ticker = cut.FindComponent<GamecastTicker>();
        Assert.Same(cut.FindComponent<FieldGraphic>().Instance.Pointer, ticker.Instance.Pointer);
        Assert.Equal("drives", Reading(cut));
        Assert.Empty(cut.FindComponents<PlayLog>());

        cut.Find(".gc__head .gc__tick[data-tick='2']").Click();

        // The play goes on the field, and the side card swaps to the play by play with its row marked.
        cut.WaitForAssertion(() => Assert.Equal(1, cut.FindComponent<FieldGraphic>().Instance.Drive));
        Assert.Equal("plays", Reading(cut));
        Assert.Same(ticker.Instance.Pointer, cut.FindComponent<PlayLog>().Instance.Pointer);
        var row = cut.Find(".gc__play--chosen");
        Assert.Equal("2", row.GetAttribute("data-seq"));
        Assert.Equal("true", cut.Find(".gc__head .gc__tick[data-tick='2']").GetAttribute("aria-current"));
    }

    [Fact]
    public void Pressing_a_play_on_the_field_opens_its_drive_in_the_log_and_marks_its_row()
    {
        ThreeFinishedDrives();
        var cut = Render();

        var field = cut.FindComponent<FieldGraphic>();
        Assert.NotNull(field.Instance.Pointer);
        Assert.Equal(1, field.Instance.Drive);

        Assert.Equal("drives", Reading(cut));
        cut.InvokeAsync(() => field.Instance.OnPlay.InvokeAsync(2));

        // The side card swaps from the drive chart to the play by play, the row marked in it.
        var row = cut.WaitForElement(".gc__play--chosen");
        Assert.Equal("plays", Reading(cut));
        Assert.Equal("2", row.GetAttribute("data-seq"));
        Assert.Equal("true", row.GetAttribute("aria-current"));
        Assert.Same(field.Instance.Pointer, cut.FindComponent<PlayLog>().Instance.Pointer);

        // Another drive chosen on the chart lets the play go.
        Read(cut, "Drive chart");
        cut.Find(".drivechart__row[data-sequence='2']").Click();
        Read(cut, "Play by play");
        Assert.Empty(cut.FindAll(".gc__play--chosen"));
    }

    [Fact]
    public void A_final_with_no_score_replays_its_last_drive_with_plays()
    {
        ThreeFinishedDrives();
        _data.Drives[0] = _data.Drives[0] with { IsScore = false, Result = "Punt" };
        _data.Drives.Add(FakeGamecastData.Drive(4, 9, 9, current: false, result: "End of Game"));
        var cut = Render();

        // Drive 4 holds no play, so the field replays drive 3.
        Assert.Equal(new long[] { 5 }, FieldSeqs(Field(cut)));
        Assert.Equal("Downs", Field(cut).DriveResult);
    }

    [Fact]
    public async Task Pressing_a_drive_on_the_chart_moves_the_field_and_opens_it_in_the_log()
    {
        ThreeFinishedDrives();
        var cut = Render();

        await cut.Find(".drivechart__row[data-sequence='2']").ClickAsync(new());

        var graphic = Field(cut);
        Assert.True(graphic.Replay);
        Assert.Equal(new long[] { 3, 4 }, FieldSeqs(graphic));
        Assert.Equal((true, "Punt"), (graphic.HomeBall!.Value, graphic.DriveResult));
        Assert.Contains("WSH", cut.Find(".gc__fielddrive").TextContent);

        // The chart stays the reading shown, the drive marked on it; the field shows the drive.
        Assert.Equal("drives", Reading(cut));
        Assert.Equal("true", cut.Find(".drivechart__row[data-sequence='2']").GetAttribute("aria-pressed"));
        Assert.Equal("false", cut.Find(".drivechart__row[data-sequence='1']").GetAttribute("aria-pressed"));

        // The play by play, swapped in, has the drive open.
        Read(cut, "Play by play");
        Assert.Equal("true", cut.Find("[data-drive='2'] > summary").GetAttribute("aria-expanded"));
        Assert.Equal(new string?[] { "3", "4" }, Seqs(cut, ".gc__plays .gc__play"));
    }

    [Fact]
    public async Task Pressing_a_drive_in_the_log_moves_the_field_and_closing_it_keeps_it_there_once_the_game_is_over()
    {
        ThreeFinishedDrives();
        var cut = Render(reading: "Play by play");

        await cut.Find("[data-drive='3'] > summary").ClickAsync(new());
        Assert.Equal(new long[] { 5 }, FieldSeqs(Field(cut)));

        // Closed in the log, the drive stays on the field: a final has nothing else to follow.
        await cut.Find("[data-drive='3'] > summary").ClickAsync(new());
        Assert.Empty(cut.FindAll(".gc__plays"));
        Assert.Equal(new long[] { 5 }, FieldSeqs(Field(cut)));

        // The chart, swapped in, marks the drive the field shows.
        Read(cut, "Drive chart");
        Assert.Equal("true", cut.Find(".drivechart__row[data-sequence='3']").GetAttribute("aria-pressed"));
    }

    [Fact]
    public async Task Every_play_still_opens_every_drive_with_a_drive_on_the_field()
    {
        ThreeFinishedDrives();
        var cut = Render();

        await cut.Find(".drivechart__row[data-sequence='2']").ClickAsync(new());
        Read(cut, "Play by play");
        cut.Find("label[title^='Open every drive'] input").Change(true);

        Assert.Equal(new string?[] { "1", "2", "3", "4", "5" }, Seqs(cut, ".gc__plays .gc__play"));

        // The chart still moves the field while every drive is open, and the log keeps them open.
        Read(cut, "Drive chart");
        await cut.Find(".drivechart__row[data-sequence='3']").ClickAsync(new());
        Assert.Equal(new long[] { 5 }, FieldSeqs(Field(cut)));
        Read(cut, "Play by play");
        Assert.Equal(5, cut.FindAll(".gc__plays .gc__play").Count);
    }

    [Fact]
    public async Task A_live_game_follows_the_drive_in_progress_until_another_is_chosen()
    {
        TwoDrives();
        var cut = Render(reading: "Play by play");

        Assert.False(Field(cut).Replay);
        Assert.Equal(new long[] { 3, 4 }, FieldSeqs(Field(cut)));
        Assert.Empty(LiveDriveKeys(cut));
        Assert.Empty(cut.FindAll(".gc__fielddrive"));

        // A past drive chosen in the log: replayed, and the card offers the way back.
        await cut.Find("[data-drive='1'] > summary").ClickAsync(new());
        var graphic = Field(cut);
        Assert.True(graphic.Replay);
        Assert.Equal(new long[] { 1, 2 }, FieldSeqs(graphic));
        Assert.Contains("Earlier drive", cut.Find(".gc__fielddrive").TextContent);
        var back = Assert.Single(LiveDriveKeys(cut));

        await back.ClickAsync(new());
        Assert.False(Field(cut).Replay);
        Assert.Equal(new long[] { 3, 4 }, FieldSeqs(Field(cut)));
        Assert.Empty(LiveDriveKeys(cut));
        Assert.Equal("true", cut.Find("[data-drive='2'] > summary").GetAttribute("aria-expanded"));
        Assert.Equal("false", cut.Find("[data-drive='1'] > summary").GetAttribute("aria-expanded"));
    }

    [Fact]
    public async Task Live_closing_the_chosen_drive_in_the_log_returns_the_field_to_the_drive_in_progress()
    {
        TwoDrives();
        var cut = Render();

        await cut.Find(".drivechart__row[data-sequence='1']").ClickAsync(new());
        Assert.True(Field(cut).Replay);

        Read(cut, "Play by play");
        await cut.Find("[data-drive='1'] > summary").ClickAsync(new());
        Assert.False(Field(cut).Replay);
        Assert.Equal(new long[] { 3, 4 }, FieldSeqs(Field(cut)));
        Assert.Empty(LiveDriveKeys(cut));
    }

    [Fact]
    public async Task Live_choosing_the_drive_in_progress_is_following_it()
    {
        TwoDrives();
        var cut = Render();

        await cut.Find(".drivechart__row[data-sequence='1']").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.True(Field(cut).Replay), TimeSpan.FromSeconds(10));
        await cut.Find(".drivechart__row[data-sequence='2']").ClickAsync(new());

        cut.WaitForAssertion(() =>
        {
            Assert.False(Field(cut).Replay);
            Assert.Equal(new long[] { 3, 4 }, FieldSeqs(Field(cut)));
            Assert.Empty(LiveDriveKeys(cut));
            Assert.Equal("true", cut.Find(".drivechart__row[data-sequence='2']").GetAttribute("aria-pressed"));
        }, TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void A_final_with_no_drives_has_no_field_and_no_drive_chart()
    {
        _data.Header = FakeGamecastData.Live(status: GameStatus.Final);
        FourPlays();
        var cut = Render();

        Assert.Empty(cut.FindAll(".gc__fieldcard"));
        Assert.Empty(cut.FindAll(".gc__drivecard"));
        Assert.Empty(cut.FindComponents<DriveChart>());
    }

    [Fact]
    public void The_drive_chart_card_follows_the_field_and_is_handed_the_sides()
    {
        TwoDrives();
        var cut = Render();

        // The side card opens on the drive chart while there is one: one card under its bar, named by the switch.
        var side = cut.Find("section.wsection.gc__sidecard");
        Assert.Equal("drives", side.GetAttribute("data-reading"));
        Assert.Equal("Drive chart", side.QuerySelector(".wgroup__bar .wgroup__title")!.TextContent.Trim());
        Assert.Equal("Drive chart", side.QuerySelector(".gc__switch .popup__label")!.TextContent.Trim());
        Assert.NotNull(side.QuerySelector(".wsection__cards > section.gc__drivecard > .wgroup"));
        var chart = cut.FindComponent<DriveChart>().Instance;
        Assert.Equal((FakeGamecastData.HomeId, "WSH", "PHI", (int?)2), (chart.HomeTeamId, chart.HomeAbbrev, chart.AwayAbbrev, chart.Selected));
    }

    /// <summary>
    /// The plays that moved the game, measured once from the plays held: every play's swing goes to
    /// the field and the log alike, and each drive's net swing for its side and its first downs'
    /// spots to the chart. PHI's opening drive has nothing before it to measure from; WSH's moved
    /// its chance from .40 to .60, and converted a third down at its 40.
    /// </summary>
    [Fact]
    public void The_window_measures_the_swings_once_and_hands_them_to_the_field_the_log_and_the_chart()
    {
        _data.Header = FakeGamecastData.Live(status: GameStatus.Final);
        _data.Plays.AddRange([
            FakeGamecastData.Play(1, 1, "J.Hurts run for 4 yards", win: .50),
            FakeGamecastData.Play(2, 1, "J.Hurts pass incomplete", win: .40),
            FakeGamecastData.Play(3, 2, "B.Robinson run for 2 yards", win: .45) with { TeamId = FakeGamecastData.HomeId },
            FakeGamecastData.Play(4, 2, "J.Daniels pass short left to T.McLaurin for 12 yards", win: .60) with
            {
                TeamId = FakeGamecastData.HomeId,
                Start = new XLines.Data.Gamecast.GamecastSituation(3, 4, 28, null, "3rd & 4 at WSH 28", null, FakeGamecastData.HomeId),
                End = new XLines.Data.Gamecast.GamecastSituation(1, 10, 40, null, "1st & 10 at WSH 40", null, FakeGamecastData.HomeId),
            },
        ]);
        _data.Drives.AddRange([
            FakeGamecastData.Drive(1, 1, 2, current: false, result: "Punt", plays: 2, yards: 4),
            FakeGamecastData.Drive(2, 3, 4, current: false, result: "Punt", plays: 2, yards: 14)
                with { TeamId = FakeGamecastData.HomeId, TeamAbbrev = "WSH", StartYardLine = 26, EndYardLine = 40 },
        ]);
        var cut = Render();

        var chart = cut.FindComponent<DriveChart>().Instance;
        Assert.False(chart.Swings!.ContainsKey(1));
        Assert.Equal(20, chart.Swings[2], 6);
        Assert.Equal(new[] { 40 }, chart.FirstDowns![2]);
        Assert.False(chart.FirstDowns.ContainsKey(1));

        var swings = Field(cut).Swings!;
        Assert.Equal(-10, swings[1002], 6);
        Assert.Equal(15, swings[1004], 6);

        cut.Find(".drivechart__row[data-sequence='2']").Click();
        Read(cut, "Play by play");
        Assert.Same(swings, cut.FindComponent<PlayLog>().Instance.Swings);
    }

    // ---- Game leaders ----------------------------------------------------------------------

    private static GameBoxScore LeadersBox() => new(new Game { Id = BoardRows.GameId },
        [new BoxScoreLine(21, "Jayden Daniels", "QB", true, new Dictionary<string, string> { ["passing.YDS"] = "289", ["C/ATT"] = "23/35" })],
        [new BoxScoreLine(11, "Jalen Hurts", "QB", false, new Dictionary<string, string> { ["passing.YDS"] = "250", ["C/ATT"] = "20/30" })]);

    [Fact]
    public void The_game_leaders_card_sits_beside_the_comparison_when_the_box_has_leaders()
    {
        _data.Header = FakeGamecastData.Live(status: GameStatus.Final);
        TwoDrives();
        _data.Box = LeadersBox();
        var cut = Render(reading: "Stats");

        var titles = cut.FindAll(".gc__stats .wgroup__title").Select(t => t.TextContent.Trim()).ToList();
        Assert.Equal(titles.IndexOf("Team comparison") + 1, titles.IndexOf("Game leaders"));
        Assert.Contains("Jayden Daniels", cut.Find(".gc__leaderscard").TextContent);
    }

    [Fact]
    public void A_leaders_name_opens_the_player()
    {
        _data.Header = FakeGamecastData.Live(status: GameStatus.Final);
        TwoDrives();
        _data.Box = LeadersBox();
        var cut = Render(reading: "Stats");

        Assert.True(cut.FindComponent<GameLeaders>().Instance.OnPlayer.HasDelegate);
    }

    [Fact]
    public void No_box_score_no_game_leaders_card()
    {
        _data.Header = FakeGamecastData.Live(status: GameStatus.Final);
        TwoDrives();
        var cut = Render();

        Assert.Empty(cut.FindAll(".gc__leaderscard"));
        Assert.Empty(cut.FindComponents<GameLeaders>());
    }

    // ---- Empty states and the box score ----------------------------------------------------

    [Fact]
    public void A_game_with_no_plays_yet_says_when_they_appear()
    {
        _data.Header = FakeGamecastData.Live(status: GameStatus.Scheduled);
        var cut = Render();

        // No field, no drive chart: the side card takes the stage on the play by play, which says
        // why it is empty; a box score not yet held is not offered.
        Assert.Contains("Plays appear once the game kicks off.", cut.Markup);
        Assert.Contains("gc__pair--alone", cut.Find(".gc__pair").ClassList);
        Assert.Equal("plays", Reading(cut));
        Assert.DoesNotContain("Box score", Offered(cut));
    }

    [Fact]
    public void Another_league_says_what_the_gamecast_covers_and_reads_no_plays()
    {
        _data.Header = FakeGamecastData.Live(sport: "mlb");
        var cut = Render();

        Assert.Contains("The gamecast covers NFL and NBA games.", cut.Markup);
        Assert.Equal(0, _data.RowReads);
    }

    [Fact]
    public void A_live_game_whose_plays_stopped_says_so_in_plain_words()
    {
        _data.Plays.Add(FakeGamecastData.Play(1, 1, "Kickoff") with { Wallclock = DateTimeOffset.UtcNow.AddMinutes(-9) });
        var cut = Render();

        var note = cut.Find(".gc__quiet");
        Assert.Contains("Plays are not arriving.", note.TextContent);
        Assert.Contains("The feed runs in the Worker or on the desk that schedules", note.TextContent);

        // The configuration keys are on the note, in a line of their own, not in the sentence.
        var keys = cut.Find(".gc__quiet .gc__quiet-keys");
        Assert.Contains("Ingestion:HostScheduler", keys.TextContent);
        Assert.DoesNotContain("Ingestion:", note.TextContent.Replace(keys.TextContent, ""));
        Assert.Null(note.GetAttribute("title"));

        // It is the field card's notice: inside the card, under the field.
        Assert.Single(cut.FindAll(".gc__quiet"));
        Assert.Single(cut.FindAll(".gc__fieldcard > .wgroup > .wgroup__tail > .gc__quiet"));
    }

    // ---- How the plays are arriving --------------------------------------------------------

    private static readonly TimeSpan Poll = TimeSpan.FromSeconds(15);

    private static GamecastFeedReading Here(GamecastLane? lane, int inPlay = 7, int fast = 4, int slow = 3,
        int perPoll = 1, bool promoted = false)
        => new(true, lane, inPlay, fast, slow, Poll, perPoll, promoted);

    private static readonly Dictionary<string, GamecastFeedReading> Readings = new()
    {
        ["elsewhere"] = GamecastFeedReading.NotHere(Poll, 1),
        ["fast"] = Here(GamecastLane.Fast),
        ["slow"] = Here(GamecastLane.Slow),                    // 3 in turn, 1 a poll: every 45 s
        ["slow8"] = Here(GamecastLane.Slow, inPlay: 12, slow: 8), // every 2 minutes
        ["backedoff"] = Here(GamecastLane.BackedOff),
        ["nolane"] = Here(null)
    };

    public static TheoryData<GameStatus, string, int, bool, GamecastPanel.FeedState> States => new()
    {
        // By status, whatever the feed says.
        { GameStatus.Final, "fast", 5, false, GamecastPanel.FeedState.Final },
        { GameStatus.Final, "elsewhere", 6000, false, GamecastPanel.FeedState.Final },
        { GameStatus.Scheduled, "nolane", 6000, false, GamecastPanel.FeedState.NotStarted },
        { GameStatus.Postponed, "elsewhere", 6000, false, GamecastPanel.FeedState.NotStarted },

        // The feed elsewhere: the newest play's age is all there is to go by.
        { GameStatus.Live, "elsewhere", 30, false, GamecastPanel.FeedState.Live },
        { GameStatus.Live, "elsewhere", 119, false, GamecastPanel.FeedState.Live },
        { GameStatus.Live, "elsewhere", 120, false, GamecastPanel.FeedState.Quiet },
        { GameStatus.Live, "elsewhere", 900, true, GamecastPanel.FeedState.Live },

        // The fast lane here: live, unless nothing has come in outside a break.
        { GameStatus.Live, "fast", 30, false, GamecastPanel.FeedState.Live },
        { GameStatus.Live, "fast", 600, false, GamecastPanel.FeedState.Quiet },
        { GameStatus.Live, "fast", 600, true, GamecastPanel.FeedState.Live },

        // In turn every 45 s: quiet only past two minutes and two turns (210 s).
        { GameStatus.Live, "slow", 30, false, GamecastPanel.FeedState.Slow },
        { GameStatus.Live, "slow", 150, false, GamecastPanel.FeedState.Slow },
        { GameStatus.Live, "slow", 209, false, GamecastPanel.FeedState.Slow },
        { GameStatus.Live, "slow", 210, false, GamecastPanel.FeedState.Quiet },
        { GameStatus.Live, "slow", 900, true, GamecastPanel.FeedState.Slow },

        // In turn every two minutes: the threshold scales with the turn (360 s).
        { GameStatus.Live, "slow8", 300, false, GamecastPanel.FeedState.Slow },
        { GameStatus.Live, "slow8", 360, false, GamecastPanel.FeedState.Quiet },

        // Backing off, or here and reading the game in no lane: quiet however fresh the last play.
        { GameStatus.Live, "backedoff", 5, false, GamecastPanel.FeedState.Quiet },
        { GameStatus.Live, "backedoff", 5, true, GamecastPanel.FeedState.Quiet },
        { GameStatus.Live, "nolane", 5, false, GamecastPanel.FeedState.Quiet },
    };

    [Theory]
    [MemberData(nameof(States))]
    public void The_feed_state_follows_the_status_the_lane_and_the_newest_plays_age(
        GameStatus status, string reading, int seconds, bool isBreak, GamecastPanel.FeedState expected)
        => Assert.Equal(expected, GamecastPanel.StateOf(status, Readings[reading], TimeSpan.FromSeconds(seconds), isBreak));

    [Theory]
    [InlineData("fast", 150, GamecastPanel.FeedState.Live)]
    [InlineData("fast", 269, GamecastPanel.FeedState.Live)]
    [InlineData("fast", 270, GamecastPanel.FeedState.Quiet)]
    [InlineData("slow", 300, GamecastPanel.FeedState.Slow)]
    [InlineData("backedoff", 5, GamecastPanel.FeedState.Quiet)]
    public void After_a_play_a_stoppage_follows_the_feed_is_quiet_only_once_the_stoppage_has_had_its_time(
        string reading, int seconds, GamecastPanel.FeedState expected)
        => Assert.Equal(expected, GamecastPanel.StateOf(GameStatus.Live, Readings[reading], TimeSpan.FromSeconds(seconds), isBreak: false, stoppage: true));

    [Fact]
    public void A_game_in_turn_is_read_every_ceiling_of_the_games_in_turn_over_the_games_a_poll()
    {
        Assert.Equal(TimeSpan.FromSeconds(45), Here(GamecastLane.Slow, slow: 3).SlowEvery);
        Assert.Equal(TimeSpan.FromSeconds(60), Here(GamecastLane.Slow, slow: 7, perPoll: 2).SlowEvery);
        Assert.Null(Here(null, perPoll: 0).SlowEvery);
        Assert.Equal(TimeSpan.FromSeconds(210), GamecastPanel.SlowQuietAfter(Here(GamecastLane.Slow, slow: 3)));
    }

    /// <summary>A live game with a play landed just now, read by the feed as given.</summary>
    private IRenderedComponent<Bench> RenderFresh(GamecastFeedReading reading)
    {
        _data.Reading = reading;
        _data.Plays.Add(FakeGamecastData.Play(1, null, "Kickoff"));
        return Render();
    }

    [Fact]
    public void A_game_read_in_turn_says_how_often_under_the_field_and_that_it_moves_up()
    {
        var cut = RenderFresh(Here(GamecastLane.Slow, promoted: true));

        var foot = cut.Find(".gc__fieldcard > .wgroup > .wgroup__tail > .wgroup__foot");
        Assert.Equal("7 games are on. This one is read about every 45 seconds; with this window open it moves to every 15 seconds.",
            foot.TextContent.Trim());
        Assert.Empty(cut.FindAll(".gc__quiet"));
    }

    [Fact]
    public void A_game_read_in_turn_that_will_not_move_up_does_not_say_it_will()
    {
        var cut = RenderFresh(Here(GamecastLane.Slow, inPlay: 12, slow: 8, promoted: false));

        Assert.Equal("12 games are on. This one is read about every 2 minutes.",
            cut.Find(".gc__fieldcard > .wgroup > .wgroup__tail > .wgroup__foot").TextContent.Trim());
    }

    [Theory]
    [InlineData("fast")]
    [InlineData("elsewhere")]
    public void A_game_whose_plays_arrive_at_full_pace_says_nothing_extra(string reading)
    {
        var cut = RenderFresh(Readings[reading]);

        Assert.Empty(cut.FindAll(".gc__fieldcard .wgroup__foot"));
        Assert.Empty(cut.FindAll(".gc__quiet"));
    }

    [Fact]
    public void A_quiet_game_the_feed_here_is_reading_names_no_settings()
    {
        _data.Reading = Here(GamecastLane.Fast);
        _data.Plays.Add(FakeGamecastData.Play(1, 1, "Kickoff") with { Wallclock = DateTimeOffset.UtcNow.AddMinutes(-9) });
        var cut = Render();

        var note = cut.Find(".gc__quiet");
        Assert.Equal("Plays are not arriving. The newest is 9m old. The game is being read, and no new play has come in.",
            note.TextContent.Trim());
        Assert.Empty(cut.FindAll(".gc__quiet-keys"));
        Assert.DoesNotContain("Ingestion:", cut.Markup);
        Assert.DoesNotContain("The feed runs in the Worker", cut.Markup);
    }

    [Fact]
    public void A_game_the_feed_here_is_backing_off_is_quiet_and_names_no_settings()
    {
        var cut = RenderFresh(Here(GamecastLane.BackedOff));

        var note = cut.Find(".gc__quiet");
        Assert.Equal("Plays are not arriving. The newest is under a minute old. The last reads of this game did not succeed; it is tried again shortly.",
            note.TextContent.Trim());
        Assert.Empty(cut.FindAll(".gc__quiet-keys"));
    }

    [Fact]
    public void A_game_the_feed_here_reads_in_no_lane_is_quiet()
    {
        var cut = RenderFresh(Here(null));

        Assert.Contains("This game is not being read.", cut.Find(".gc__quiet").TextContent);
        Assert.Empty(cut.FindAll(".gc__quiet-keys"));

        // With the turn switched off and the fast lane full, the note says so with its numbers.
        Assert.Equal(
            "Plays are not arriving. The newest is under a minute old. 7 games are on and 4 are read at a time; this one is not among them.",
            RenderFresh(Here(null, perPoll: 0)).Find(".gc__quiet").TextContent.Trim());
    }

    // ---- The empty plays tab ---------------------------------------------------------------

    [Fact]
    public void A_live_game_with_no_plays_says_none_has_landed_not_that_it_has_yet_to_kick_off()
    {
        var cut = Render();

        Assert.Contains("No plays have landed yet.", cut.Markup);
        Assert.DoesNotContain("Plays appear once the game kicks off.", cut.Markup);
        Assert.Contains("The game kicked off 40m ago and none has landed.", cut.Find(".gc__quiet").TextContent);
    }

    [Fact]
    public void A_final_with_no_plays_says_none_is_held()
    {
        _data.Header = FakeGamecastData.Live(status: GameStatus.Final);
        var cut = Render();

        Assert.Contains("No play-by-play is held for this game.", cut.Markup);
        Assert.Empty(cut.FindAll(".gc__quiet"));
    }

    [Fact]
    public void Each_empty_plays_tab_is_said_for_its_state()
    {
        Assert.Equal("Plays appear once the game kicks off.", GamecastPanel.NoPlays(GamecastPanel.FeedState.NotStarted));
        Assert.Equal("Plays appear once the game kicks off.", GamecastPanel.NoPlays(GamecastPanel.FeedState.NotStarted, "nfl"));

        // A basketball game is not kicked off (review §4.6).
        Assert.Equal("Plays appear once the game tips off.", GamecastPanel.NoPlays(GamecastPanel.FeedState.NotStarted, "nba"));
        Assert.Equal("No play-by-play is held for this game.", GamecastPanel.NoPlays(GamecastPanel.FeedState.Final));
        Assert.All(new[] { GamecastPanel.FeedState.Live, GamecastPanel.FeedState.Slow, GamecastPanel.FeedState.Quiet },
            s => Assert.Equal("No plays have landed yet.", GamecastPanel.NoPlays(s)));
    }

    // ---- The cards -------------------------------------------------------------------------

    [Fact]
    public void A_live_game_stages_the_field_beside_one_side_card_whose_readings_are_the_drive_chart_the_stats_and_the_plays_then_the_injuries_and_the_box()
    {
        TwoDrives();
        _data.Box = LeadersBox();
        var cut = Render();

        // Two keyed cards (GamecastPanel.Sections): the field leading, the side card beside it.
        var pair = cut.Find(".gc__stage > .gc__pair");
        Assert.DoesNotContain("gc__pair--alone", pair.ClassList);
        Assert.Equal(new[] { "view", "side" }, pair.Children.Select(c => c.GetAttribute("data-section-key")).ToArray());
        Assert.Contains("gc__fieldcard", pair.Children[0].ClassList);
        Assert.Contains("gc__sidecard", pair.Children[1].ClassList);
        Assert.Empty(cut.FindAll(".wflow"));

        // The readings this game has, in the switch's order; no bets on the game, so none offered.
        Assert.Equal(new[] { "Drive chart", "Stats", "Play by play", "Place wager", "Injuries", "Box score" }, Offered(cut));

        // The stats: three readings of the game, each a card under the side card's bar.
        Read(cut, "Stats");
        Assert.Equal(new[] { "Score by quarter", "Team comparison", "Game leaders" },
            cut.FindAll(".gc__sidecard .gc__stats > section > .wgroup > .wgroup__bar > h4.wgroup__title").Select(t => t.TextContent.Trim()).ToArray());

        // The play by play keeps its own tabs inside the side card.
        Read(cut, "Play by play");
        Assert.NotEmpty(cut.Find(".gc__sidecard").QuerySelectorAll("[role='tab']"));
    }

    [Fact]
    public void The_line_score_sits_in_its_card_inset_as_the_game_window_places_it()
    {
        var cut = Render(reading: "Stats");

        var linescore = cut.Find(".gc__scorecard > .wgroup > .linescore");
        Assert.Contains("linescore--inset", linescore.ClassList);
    }

    [Fact]
    public void The_comparison_card_is_left_out_when_there_is_nothing_to_compare()
    {
        var cut = Render();

        Assert.Empty(cut.FindAll(".gc__comparecard"));
        Assert.Empty(cut.FindAll(".teamcmp"));
    }

    [Fact]
    public void The_comparison_card_compares_the_sides_from_the_drives_for_a_final_too()
    {
        _data.Header = FakeGamecastData.Live(status: GameStatus.Final);
        TwoDrives();
        var cut = Render(reading: "Stats");

        var card = cut.Find(".gc__comparecard");
        Assert.Contains(cut.FindComponent<TeamComparison>().Instance.Rows, r => r.Label == "Total yards");
        Assert.NotNull(card.QuerySelector(".teamcmp"));
    }

    [Fact]
    public void A_game_not_started_has_no_comparison_card_however_much_is_held()
    {
        _data.Header = FakeGamecastData.Live(status: GameStatus.Scheduled);
        TwoDrives();
        var cut = Render();

        Assert.Empty(cut.FindAll(".gc__comparecard"));
    }

    [Fact]
    public void The_comparison_is_rebuilt_when_the_drives_move_not_on_every_render()
    {
        TwoDrives();
        var cut = Render(reading: "Stats");
        var rows = cut.FindComponent<TeamComparison>().Instance.Rows;

        cut.Render();
        Assert.Same(rows, cut.FindComponent<TeamComparison>().Instance.Rows);

        _data.Drives[1] = FakeGamecastData.Drive(2, 3, 4, current: true, plays: 2, yards: 20);
        Signal("plays", Id);
        cut.WaitForAssertion(() => Assert.NotSame(rows, cut.FindComponent<TeamComparison>().Instance.Rows), TimeSpan.FromSeconds(5));
    }

    // ---- Telling the feed the window is open ------------------------------------------------

    [Fact]
    public void A_live_nfl_game_is_watched_once_when_the_window_opens()
    {
        Render();

        Assert.Equal(new[] { $"watch:{Id}" }, _data.Interest.ToArray());
    }

    [Fact]
    public void A_notice_renews_the_interest_without_watching_again()
    {
        var cut = Render();

        Signal("plays", Id);
        cut.WaitForAssertion(() => Assert.True(_data.Count("renew") >= 1), TimeSpan.FromSeconds(5));
        Signal("games", Id);
        cut.WaitForAssertion(() => Assert.True(_data.Count("renew") >= 2), TimeSpan.FromSeconds(5));

        Assert.Equal(1, _data.Count("watch"));
        Assert.Equal(0, _data.Count("unwatch"));
    }

    [Fact]
    public void Closing_the_window_lets_the_game_go_once()
    {
        Render();

        DisposeComponents();

        Assert.Equal(1, _data.Count("watch"));
        Assert.Equal(1, _data.Count("unwatch"));
        Assert.Equal($"unwatch:{Id}", _data.Interest[^1]);
    }

    [Fact]
    public void The_final_whistle_lets_the_game_go_and_nothing_renews_it_after()
    {
        var cut = Render();

        _data.Header = FakeGamecastData.Live(status: GameStatus.Final);
        Signal("games", Id);
        cut.WaitForAssertion(() => Assert.Equal(1, _data.Count("unwatch")), TimeSpan.FromSeconds(5));
        var calls = _data.Interest.Count;

        // Waited for on what the window draws, not on a read counter (review finding e).
        _data.Header = FakeGamecastData.Live(status: GameStatus.Final) with { HomeScore = 31 };
        Signal("games", Id);
        cut.WaitForAssertion(() => Assert.Contains("31", cut.Find(".gc__scoreline").TextContent), TimeSpan.FromSeconds(5));
        DisposeComponents();

        Assert.Equal(calls, _data.Interest.Count);
        Assert.Equal(1, _data.Count("watch"));
    }

    [Theory]
    [InlineData("nfl", GameStatus.Final)]
    [InlineData("mlb", GameStatus.Live)]
    [InlineData("nfl", GameStatus.Postponed)]
    public void A_game_not_on_is_not_watched(string sport, GameStatus status)
    {
        _data.Header = FakeGamecastData.Live(sport: sport, status: status);
        Render();
        DisposeComponents();

        Assert.Empty(_data.Interest);
    }

    [Fact]
    public void A_game_starting_within_the_hour_is_watched_and_one_further_off_is_not()
    {
        var now = DateTimeOffset.UtcNow;
        var soon = FakeGamecastData.Live(status: GameStatus.Scheduled) with { StartsAt = now.AddMinutes(40) };
        var later = soon with { StartsAt = now.AddHours(3) };

        Assert.True(GamecastPanel.Interested(soon, now));
        Assert.False(GamecastPanel.Interested(later, now));
        Assert.True(GamecastPanel.Interested(FakeGamecastData.Live(), now));
        Assert.False(GamecastPanel.Interested(null, now));

        _data.Header = soon;
        Render();
        Assert.Equal(1, _data.Count("watch"));
    }

    private static GameBoxScore Box(string yards) => new(new Game { Id = BoardRows.GameId },
        [new BoxScoreLine(7, "Jayden Daniels", "QB", true, new Dictionary<string, string> { ["YDS"] = yards })], []);

    /// <summary>
    /// The feed writes the box from the summary about once a minute while the game is live; a
    /// games notice reads it, at most once per half minute, and a final's notice always does.
    /// </summary>
    [Fact]
    public void A_live_games_notice_reads_the_box_score_at_most_once_per_half_minute()
    {
        var t0 = DateTimeOffset.UtcNow;
        _time.At = t0;
        _data.Box = Box("120");
        var cut = Render(reading: "Box score");
        Assert.Contains("Jayden Daniels", cut.Find(".gc__sidecard .gc__box").TextContent);
        Assert.Equal(1, _data.BoxReads);

        // Ten seconds on: the header moves, the box waits.
        _time.At = t0.AddSeconds(10);
        _data.Box = Box("181");
        _data.Header = FakeGamecastData.Live() with { HomeScore = 10 };
        Signal("games", Id);
        cut.WaitForAssertion(() => Assert.Contains("10", cut.Find(".gc__scoreline").TextContent), TimeSpan.FromSeconds(5));
        Assert.Equal(1, _data.BoxReads);

        // Past the half minute: read again.
        _time.At = t0.AddSeconds(31);
        Signal("games", Id);
        cut.WaitForAssertion(() => Assert.Contains("181", cut.Markup), TimeSpan.FromSeconds(5));
        Assert.Equal(2, _data.BoxReads);

        // The final whistle reads it however recently it was read.
        _time.At = t0.AddSeconds(33);
        _data.Header = FakeGamecastData.Live(status: GameStatus.Final);
        _data.Box = Box("240");
        Signal("games", Id);
        cut.WaitForAssertion(() => Assert.Contains("240", cut.Markup), TimeSpan.FromSeconds(5));
        Assert.Equal(3, _data.BoxReads);
    }

    // ---- Win probability -------------------------------------------------------------------

    private static double[] Values(DeskChart chart, string name)
        => chart.Series.Single(s => s.Name == name).Data.Values.ToArray();

    private void Probabilities()
    {
        _data.Plays.AddRange([
            FakeGamecastData.Play(1, null, "Kickoff", win: 0.40),
            FakeGamecastData.Play(2, null, "Run", win: 0.45) with { SpreadCoverPctHome = 0.60 },
            FakeGamecastData.Play(3, null, "Pass", win: 0.55) with { SpreadCoverPctHome = 0.70 }
        ]);
    }

    [Fact]
    public async Task The_chart_draws_the_pre_game_win_probability_as_a_flat_reference()
    {
        Probabilities();
        var cut = Render();
        await Show(cut, "Win probability");
        var chart = cut.FindComponent<DeskChart>().Instance;

        Assert.Equal([40d, 45d, 55d], Values(chart, "WSH win"));
        Assert.Equal([40d, 40d, 40d], Values(chart, "WSH pre-game"));
        Assert.Equal("Closed PHI -3, total 44.5", chart.Takeaway);

        // No cover or over is drawn, so neither is their even line.
        Assert.DoesNotContain(chart.Series, s => s.Name == GamecastPanel.EvenSeries);
    }

    /// <summary>
    /// The cover line starts at its first real reading — DeskChart draws no gaps, so the chart
    /// starts there — and a flat 50% line is drawn as its reference. Nothing before the first
    /// reading is drawn at an invented 50%.
    /// </summary>
    [Fact]
    public async Task The_cover_line_starts_at_its_first_reading_with_an_even_line_beside_it()
    {
        Probabilities();
        var cut = Render();
        await Show(cut, "Win probability");

        cut.Find("label[title^='Add the chance the home side covers'] input").Change(true);

        var chart = cut.FindComponent<DeskChart>().Instance;
        Assert.Equal([60d, 70d], Values(chart, "WSH cover"));
        Assert.Equal([50d, 50d], Values(chart, GamecastPanel.EvenSeries));
        Assert.Equal([45d, 55d], Values(chart, "WSH win"));
        Assert.Equal([40d, 40d], Values(chart, "WSH pre-game"));
        Assert.Equal(2, chart.Labels.Length);
    }

    [Fact]
    public void The_close_is_named_under_the_chart_for_the_favourite()
    {
        Assert.Equal("Closed PHI -3, total 44.5", GamecastPanel.CloseCaption(FakeGamecastData.Live()));
        Assert.Equal("Closed WSH -2.5", GamecastPanel.CloseCaption(FakeGamecastData.Live() with
        {
            Close = new XLines.Data.Gamecast.GamecastClose(-2.5m, null, true)
        }));
    }

    // ---- The clock -------------------------------------------------------------------------

    private static GamecastPanel.ClockReading Reading(int seconds, DateTimeOffset at, int period = 2) => new(period, seconds, at);

    [Fact]
    public void The_clock_runs_only_when_the_last_two_readings_show_it_moving()
    {
        var now = DateTimeOffset.UtcNow;
        var game = GamecastPanel.AsGame(FakeGamecastData.Live() with { LiveUpdatedAt = now.AddSeconds(-10) });

        // 267 fifteen seconds before 252: the clock ran with the wall clock. It counts on from
        // the reading less its age, for what is left of eighteen seconds past the reading.
        Assert.Equal((242, true, 8), GamecastPanel.ClockRun(game, Reading(267, now.AddSeconds(-25)), now));

        // One reading alone says nothing about whether the clock is running.
        Assert.False(GamecastPanel.ClockRun(game, null, now).Running);

        // The same seconds twice: stopped.
        Assert.Equal((252, false, 0), GamecastPanel.ClockRun(game, Reading(252, now.AddSeconds(-25)), now));

        // Two seconds off over fifteen: an incompletion between snaps, not a running clock.
        Assert.False(GamecastPanel.ClockRun(game, Reading(254, now.AddSeconds(-25)), now).Running);

        // Another period: the readings are not of one run.
        Assert.False(GamecastPanel.ClockRun(game, Reading(267, now.AddSeconds(-25), period: 1), now).Running);
    }

    [Fact]
    public void The_clock_never_runs_past_one_poll_and_its_slack()
    {
        var now = DateTimeOffset.UtcNow;
        var game = GamecastPanel.AsGame(FakeGamecastData.Live() with { LiveUpdatedAt = now.AddSeconds(-20) });

        Assert.False(GamecastPanel.ClockRun(game, Reading(267, now.AddSeconds(-35)), now).Running);
        Assert.Equal(TimeSpan.FromSeconds(18), GamecastPanel.ClockRunsFor);

        // Never past 0:00: a count of 5 runs five seconds at most.
        var late = GamecastPanel.AsGame(FakeGamecastData.Live() with { ClockSeconds = 5, DisplayClock = "0:05", LiveUpdatedAt = now });
        Assert.Equal((5, true, 5), GamecastPanel.ClockRun(late, Reading(20, now.AddSeconds(-15)), now));

        game.LiveUpdatedAt = now;
        game.StatusDetail = "Halftime";
        Assert.False(GamecastPanel.ClockRun(game, Reading(267, now.AddSeconds(-15)), now).Running);
    }

    [Fact]
    public void The_window_keeps_the_previous_reading_and_runs_the_clock_on_the_second()
    {
        var now = DateTimeOffset.UtcNow;
        _time.At = now;
        _data.Header = FakeGamecastData.Live() with
        {
            ClockSeconds = 267,
            DisplayClock = "4:27",
            StatusDetail = "4:27 - 2nd",
            LiveUpdatedAt = now.AddSeconds(-15)
        };
        FourPlays();
        var cut = Render();

        cut.WaitForAssertion(() => Assert.NotEmpty(_clock.Invocations["startClock"]));
        Assert.False((bool)_clock.Invocations["startClock"][^1].Arguments[2]!);

        _data.Header = FakeGamecastData.Live() with { ClockSeconds = 252, DisplayClock = "4:12", LiveUpdatedAt = now };
        Signal("games", Id);
        cut.WaitForAssertion(() => Assert.True((bool)_clock.Invocations["startClock"][^1].Arguments[2]!), TimeSpan.FromSeconds(5));

        // The next reading repeats the seconds: the clock stopped.
        _time.At = now.AddSeconds(15);
        _data.Header = FakeGamecastData.Live() with { ClockSeconds = 252, DisplayClock = "4:12", LiveUpdatedAt = now.AddSeconds(15) };
        Signal("games", Id);
        cut.WaitForAssertion(() => Assert.False((bool)_clock.Invocations["startClock"][^1].Arguments[2]!), TimeSpan.FromSeconds(5));
    }

    /// <summary>A live game whose title draws the clock tag, so there is a clock to hand the browser.</summary>
    private IRenderedComponent<Bench> RenderLiveClock()
    {
        var now = DateTimeOffset.UtcNow;
        _time.At = now;
        _data.Header = FakeGamecastData.Live() with
        {
            ClockSeconds = 267,
            DisplayClock = "4:27",
            StatusDetail = "4:27 - 2nd",
            LiveUpdatedAt = now.AddSeconds(-15)
        };
        FourPlays();
        return Render();
    }

    /// <summary>An exception out of OnAfterRenderAsync ends the whole desk circuit; the renderer holds it here.</summary>
    private void AssertCircuitStands()
        => Assert.False(Renderer.UnhandledException.IsCompleted,
            Renderer.UnhandledException.IsCompleted ? Renderer.UnhandledException.Result.ToString() : null);

    /// <summary>The clock module's import, failing as a stale deployment's would.</summary>
    private sealed class FailingImport() : JSRuntimeInvocationHandlerBase<IJSObjectReference>(
        i => i.Identifier == "import" && i.Arguments.FirstOrDefault() as string == "./js/gameclock.js", false)
    {
        public void SetException(Exception exception) => SetExceptionBase(exception);
    }

    [Fact]
    public void A_clock_module_that_will_not_load_leaves_the_window_drawn_and_retries_once()
    {
        var import = new FailingImport();
        import.SetException(new JSException("Failed to fetch dynamically imported module"));
        JSInterop.AddInvocationHandler(import);

        var cut = RenderLiveClock();
        cut.WaitForAssertion(() => Assert.Single(import.Invocations));
        AssertCircuitStands();

        // Later renders may ask once more, and then the clock gives up quietly: a clock that
        // does not tick is acceptable, a window re-importing every pulse is not.
        for (var n = 0; n < 3; n++)
            cut.Render();

        cut.WaitForAssertion(() => Assert.Equal(2, import.Invocations.Count));
        AssertCircuitStands();
        Assert.Equal(4, cut.FindAll(".gc__play").Count);
        Assert.Contains("4:27", cut.Find(".gc__clock").TextContent);
    }

    [Fact]
    public void A_clock_the_browser_refuses_to_start_leaves_the_window_drawn()
    {
        _clock.SetupVoid("startClock", _ => true).SetException(new JSException("startClock is not a function"));

        var cut = RenderLiveClock();
        cut.WaitForAssertion(() => Assert.NotEmpty(_clock.Invocations["startClock"]));

        AssertCircuitStands();
        Assert.Equal(4, cut.FindAll(".gc__play").Count);
    }

    // ---- How it is reached -----------------------------------------------------------------

    [Fact]
    public void The_catalogue_holds_the_gamecast_and_opens_it_on_a_game()
    {
        var definition = WindowCatalog.Find(WindowCatalog.Gamecast);

        Assert.NotNull(definition);
        Assert.Equal(typeof(GamecastPanel), definition.ComponentType);
        Assert.True(definition.RequiresSubject);
        Assert.False(definition.Singleton);

        var manager = new WindowManager(new AppWindowCatalog());
        manager.OpenGamecast(BoardRows.GameId, "Philadelphia Eagles at Washington Commanders");

        var window = Assert.Single(manager.Windows, w => w.Definition.Key == WindowCatalog.Gamecast);
        Assert.Equal(BoardRows.GameId, window.Parameters["GameId"]);
        Assert.Equal("Gamecast · Philadelphia Eagles at Washington Commanders", window.Title);
    }

    [Theory]
    [InlineData("nfl", GameStatus.Live, true)]
    [InlineData("nfl", GameStatus.Final, true)]
    [InlineData("nfl", GameStatus.Scheduled, false)]
    [InlineData("nba", GameStatus.Live, true)]
    [InlineData("nba", GameStatus.Final, true)]
    [InlineData("nba", GameStatus.Scheduled, false)]
    [InlineData("mlb", GameStatus.Live, false)]
    [InlineData("ufc", GameStatus.Live, false)]
    public void The_gamecast_is_offered_for_an_nfl_or_nba_game_once_it_has_started(string sport, GameStatus status, bool offered)
    {
        var game = BoardRows.Game();
        game.Sport = new Sport { Key = sport };
        game.Status = status;

        Assert.Equal(offered, GamecastPanel.Offered(game));
    }

    [Fact]
    public void A_live_nfl_game_window_has_a_gamecast_key_and_an_mlb_one_does_not()
    {
        var data = _window;

        var nfl = BoardRows.Game();
        nfl.Status = GameStatus.Live;
        data.Row = BoardRows.Row() with { Game = nfl };

        var cut = RenderComponent<GamePanel>(p => p.Add(g => g.GameId, BoardRows.GameId));
        cut.WaitForAssertion(() => Assert.NotEmpty(cut.FindAll(".ptitle")));
        Assert.Contains(cut.FindAll(".ptitle button"), b => b.TextContent.Trim() == "Gamecast");

        var mlb = BoardRows.Game();
        mlb.Status = GameStatus.Live;
        mlb.Sport = new Sport { Key = "mlb", Name = "MLB" };
        data.Row = BoardRows.Row() with { Game = mlb };

        var other = RenderComponent<GamePanel>(p => p.Add(g => g.GameId, BoardRows.GameId));
        other.WaitForAssertion(() => Assert.NotEmpty(other.FindAll(".ptitle")));
        Assert.DoesNotContain(other.FindAll(".ptitle button"), b => b.TextContent.Trim() == "Gamecast");
    }

    /// <summary>The Game window draws its box score with the Gamecast's component, not a copy of it.</summary>
    [Fact]
    public void The_game_window_draws_its_box_score_with_the_shared_side()
    {
        var final = BoardRows.Game();
        final.Status = GameStatus.Final;
        _window.Row = BoardRows.Row() with { Game = final };
        _window.Detail = GameWindowDetail.Empty with
        {
            Box = new GameBoxScore(final,
                [new BoxScoreLine(7, "Drake Maye", "QB", true, new Dictionary<string, string> { ["YDS"] = "281" })], [])
        };

        var cut = RenderComponent<GamePanel>(p => p.Add(g => g.GameId, BoardRows.GameId));
        // The box score is the Game window's one wide block, beneath the overview: no tab to press.
        cut.WaitForAssertion(() => Assert.Contains("Drake Maye", cut.Markup));
        Assert.Equal("Box score", cut.Find(".gameroster__block > .wgroup__bar .wgroup__title").TextContent.Trim());
        Assert.Equal(2, cut.FindComponents<BoxScoreSide>().Count);
        var source = PanelSource.Of("GamePanel");
        Assert.DoesNotContain("RenderBoxSide", source);
    }
}

/// <summary>
/// The clock module's import, held open: the window is closed before the browser answers, and
/// the module that arrives afterwards is disposed rather than leaked.
/// </summary>
public class GamecastClockImportTests : DeskTestContext
{
    private sealed class Module : IJSObjectReference
    {
        public TaskCompletionSource Disposed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ValueTask DisposeAsync()
        {
            Disposed.TrySetResult();
            return ValueTask.CompletedTask;
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => ValueTask.FromResult(default(TValue)!);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
            => ValueTask.FromResult(default(TValue)!);
    }

    /// <summary>
    /// The browser, held: the clock module's import waits for the test; every other call answers
    /// at once (bunit refuses to plan an import by hand, so this stands in for its interop).
    /// </summary>
    private sealed class HeldJs : IJSRuntime
    {
        public TaskCompletionSource<IJSObjectReference> Clock { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// Set when the window asks for the module. A task, not a flag a render-driven wait reads:
        /// the window asks from OnAfterRenderAsync, after the render a WaitForAssertion checks on, and
        /// no render follows it, so such a wait saw the flag false and sat out its whole timeout.
        /// </summary>
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
            => InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            if (identifier == "import" && args is ["./js/gameclock.js"])
            {
                Asked.TrySetResult();
                return (TValue)await Clock.Task;
            }

            return typeof(TValue) == typeof(IJSObjectReference) ? (TValue)(object)new Module() : default!;
        }
    }

    [Fact]
    public async Task A_module_that_arrives_after_the_window_closed_is_disposed()
    {
        var data = new FakeGamecastData();
        var js = new HeldJs();
        Services.AddSingleton<IGamecastData>(data);
        Services.AddSingleton<IGameWindowData>(new FakeGameWindowData());
        Services.AddSingleton<IJSRuntime>(js);
        SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Server", true));

        RenderComponent<GamecastPanel>(p => p.Add(g => g.GameId, BoardRows.GameId));
        await js.Asked.Task.WaitAsync(TimeSpan.FromSeconds(10));

        DisposeComponents();
        var module = new Module();
        js.Clock.SetResult(module);

        // The window is gone, so nothing renders again: wait on the module itself.
        await module.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
