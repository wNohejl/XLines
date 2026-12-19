using Bunit;
using Microsoft.AspNetCore.Components;
using XLines.Data.Gamecast;
using XLines.Desk.Testing;
using XLines.Web.Components.Panels;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The scoreboard's ticker (GamecastTicker, review 2026-12-13): the newest play leads, with its kind
/// as a tag when it is a score, a turnover or just in; the plays before it follow newest first as
/// keys that choose a play; the play pointed at is lit; nothing is drawn with no plays and nothing
/// to say about the updates; and a redraw of the same play runs no arrival.
/// </summary>
public class GamecastTickerTests : DeskTestContext
{
    private static List<GamecastPlay> Plays(int count)
        => Enumerable.Range(1, count).Select(s => FakeGamecastData.Play(s, 1, $"Play {s}")).ToList();

    private static string Side(int? teamId) => teamId == FakeGamecastData.AwayId ? "PHI" : teamId == FakeGamecastData.HomeId ? "WSH" : string.Empty;

    private IRenderedComponent<GamecastTicker> Render(IReadOnlyList<GamecastPlay> plays, Action<ComponentParameterCollectionBuilder<GamecastTicker>>? more = null)
        => RenderComponent<GamecastTicker>(p =>
        {
            p.Add(t => t.Plays, plays).Add(t => t.Sport, "nfl").Add(t => t.Side, (Func<int?, string>)Side);
            more?.Invoke(p);
        });

    private static string?[] Earlier(IRenderedFragment cut)
        => cut.FindAll(".gc__ticker-list .gc__tick").Select(b => b.GetAttribute("data-tick")).ToArray();

    [Fact]
    public void The_newest_play_leads_with_its_side_when_and_sentence()
    {
        var cut = Render(Plays(3));

        var lead = cut.Find(".gc__ticker-lead");
        Assert.Equal("1003", lead.GetAttribute("data-play"));
        Assert.Contains("PHI", lead.QuerySelector(".gc__ticker-side")!.TextContent);
        Assert.Equal("Q2 5:00", lead.QuerySelector(".gc__ticker-when")!.TextContent);
        Assert.Equal("Pass", lead.QuerySelector(".gc__ticker-headline")!.TextContent);
        Assert.Equal("Play 3", lead.QuerySelector(".gc__ticker-text")!.TextContent);
        Assert.Empty(lead.QuerySelectorAll(".gc__ticker-kind"));
    }

    [Fact]
    public void The_plays_before_it_follow_newest_first_as_a_named_list()
    {
        var cut = Render(Plays(4));

        Assert.Equal(new[] { "3", "2", "1" }, Earlier(cut));
        var list = cut.Find("ol.gc__ticker-list");
        Assert.Equal("Earlier plays", list.GetAttribute("aria-label"));
        Assert.All(list.Children, li => Assert.Equal("LI", li.TagName));
        Assert.Equal("Q2 5:00 · PHI", cut.Find(".gc__tick[data-tick='3'] .gc__tick-meta").TextContent);

        var ticker = cut.Find(".gc__ticker");
        Assert.Equal("Plays, newest first", ticker.GetAttribute("aria-label"));
        Assert.Null(ticker.GetAttribute("aria-live"));
    }

    [Fact]
    public void At_most_the_limit_of_earlier_plays_is_drawn()
    {
        var cut = Render(Plays(30), p => p.Add(t => t.MaxEarlier, 5));

        Assert.Equal(new[] { "29", "28", "27", "26", "25" }, Earlier(cut));
    }

    [Fact]
    public void Pressing_an_earlier_play_chooses_it()
    {
        long? chosen = null;
        var cut = Render(Plays(3), p => p.Add(t => t.OnPlay, (long seq) => chosen = seq));

        var key = cut.Find(".gc__tick[data-tick='2']");
        Assert.Equal("button", key.GetAttribute("type"));
        key.Click();

        Assert.Equal(2, chosen);
    }

    [Fact]
    public void The_play_pointed_at_is_lit_and_the_chosen_one_marked_current()
    {
        var pointer = new PlayPointer();
        var cut = Render(Plays(4), p => p.Add(t => t.Pointer, pointer).Add(t => t.Chosen, 1L));

        Assert.Empty(cut.FindAll(".gc__tick--lit"));
        Assert.Equal("true", cut.Find(".gc__tick[data-tick='1']").GetAttribute("aria-current"));

        pointer.Point(2);
        cut.WaitForAssertion(() => Assert.Equal("2", cut.Find(".gc__tick--lit").GetAttribute("data-tick")));

        // Pointing at one here points at it on the field and in the log too.
        cut.Find(".gc__tick[data-tick='3']").TriggerEvent("onmouseenter", new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        Assert.Equal(3, pointer.Sequence);
        cut.Find(".gc__tick[data-tick='3']").TriggerEvent("onmouseleave", new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        Assert.Null(pointer.Sequence);
    }

    [Fact]
    public void A_score_and_a_turnover_lead_with_their_kind_as_a_tag()
    {
        var plays = Plays(2);
        plays.Add(FakeGamecastData.Play(3, 1, "J.Hurts pass to D.Smith for a touchdown", scoring: true));
        var cut = Render(plays);
        Assert.Equal("Score", cut.Find(".gc__ticker-lead .gc__ticker-kind").TextContent.Trim());
        Assert.Contains("gc__ticker-lead--score", cut.Find(".gc__ticker-lead").ClassList);

        plays = [.. plays, FakeGamecastData.Play(4, 2, "J.Hurts pass intercepted") with { IsTurnover = true }];
        cut.SetParametersAndRender(p => p.Add(t => t.Plays, plays));
        Assert.Equal("Turnover", cut.Find(".gc__ticker-lead .gc__ticker-kind").TextContent.Trim());

        // A score among the earlier plays reads by weight, not by a tag.
        Assert.Contains("gc__tick--score", cut.Find(".gc__tick[data-tick='3']").ClassList);
    }

    [Fact]
    public void A_play_just_in_leads_and_every_held_play_is_earlier()
    {
        var cut = Render(Plays(2), p => p.Add(t => t.JustIn, "J.Hurts pass intercepted by K.Ruiz"));

        var lead = cut.Find(".gc__ticker-lead");
        Assert.Equal("true", lead.GetAttribute("data-just-in"));
        Assert.Equal("Just in", cut.Find(".gc__ticker-justin").TextContent.Trim());
        Assert.Equal("J.Hurts pass intercepted by K.Ruiz", lead.QuerySelector(".gc__ticker-headline")!.TextContent);
        Assert.Equal(new[] { "2", "1" }, Earlier(cut));
    }

    [Fact]
    public void No_plays_and_nothing_about_the_updates_draws_no_band()
    {
        var cut = Render([]);

        Assert.Empty(cut.FindAll(".gc__ticker"));
    }

    [Fact]
    public void A_live_game_with_no_play_yet_still_says_how_fresh_the_updates_are()
    {
        RenderFragment fresh = b => b.AddMarkupContent(0, "<span class=\"probe-fresh\">Plays not arriving</span>");
        var cut = Render([], p => p.Add(t => t.Freshness, fresh));

        Assert.NotNull(cut.Find(".gc__ticker .gc__ticker-fresh .probe-fresh"));
        Assert.Empty(cut.FindAll(".gc__ticker-list"));
        Assert.Null(cut.Find(".gc__ticker-lead").GetAttribute("data-play"));
    }

    [Fact]
    public void The_window_s_callouts_stand_before_the_newest_play()
    {
        RenderFragment callouts = b => b.AddMarkupContent(0, "<span class=\"probe-delta\">+7 PHI</span>");
        var cut = Render(Plays(2), p => p.Add(t => t.Callouts, callouts));

        Assert.NotNull(cut.Find(".gc__ticker-head > .gc__ticker-callouts .probe-delta"));
    }

    [Fact]
    public void A_new_play_arrives_once_and_a_redraw_of_the_same_play_runs_nothing()
    {
        var plays = Plays(2);
        var cut = Render(plays);

        // The first drawing is not an arrival.
        Assert.DoesNotContain("gc__ticker-lead--arrived", cut.Find(".gc__ticker-lead").ClassList);
        Assert.Empty(cut.FindAll(".gc__ticker-list--a, .gc__ticker-list--b"));

        plays = [.. plays, FakeGamecastData.Play(3, 1, "Play 3")];
        cut.SetParametersAndRender(p => p.Add(t => t.Plays, plays));
        Assert.Contains("gc__ticker-lead--arrived", cut.Find(".gc__ticker-lead").ClassList);
        var shift = cut.Find(".gc__ticker-list").ClassList.Single(c => c.StartsWith("gc__ticker-list--", StringComparison.Ordinal));

        // The same play drawn again: the shift keeps its name, so nothing runs again.
        cut.SetParametersAndRender(p => p.Add(t => t.Plays, plays.ToList()));
        Assert.Contains(shift, cut.Find(".gc__ticker-list").ClassList);

        // The next play trades the shift's name, which runs it again on the keys already drawn.
        plays = [.. plays, FakeGamecastData.Play(4, 1, "Play 4")];
        cut.SetParametersAndRender(p => p.Add(t => t.Plays, plays));
        Assert.DoesNotContain(shift, cut.Find(".gc__ticker-list").ClassList);
    }

    [Fact]
    public void A_basketball_play_is_stamped_by_quarter_and_headed_in_basketballs_words()
    {
        var plays = new List<GamecastPlay>
        {
            Hoops.Shot(1, Hoops.Away, true, 11, 14, clock: "11:00", away: 2),
            Hoops.Shot(2, Hoops.Home, true, 25, 26, points: 3, clock: "10:00", home: 3, away: 2,
                text: "Tobin Reyes makes 26-foot three point jumper"),
        };
        var cut = RenderComponent<GamecastTicker>(p => p
            .Add(t => t.Plays, plays).Add(t => t.Sport, "nba")
            .Add(t => t.Headline, (Func<GamecastPlay, string?>)CourtHeadline.For));

        Assert.Equal("3PT made · 26 ft", cut.Find(".gc__ticker-lead .gc__ticker-headline").TextContent);
        Assert.StartsWith("Q", cut.Find(".gc__ticker-lead .gc__ticker-when").TextContent);
        Assert.Equal(new[] { "1" }, Earlier(cut));
    }
}
