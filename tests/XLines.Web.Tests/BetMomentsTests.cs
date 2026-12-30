using XLines.Core.Entities;
using XLines.Data.Gamecast;
using XLines.Web.Components.Snippets;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>The plays that turned a bet.</summary>
public sealed class BetMomentsTests
{
    private static OwnBet Bet(string? side = "home", string market = Markets.Spread, decimal? line = 3, params long[] kept)
        => new(new JournalEntry
        {
            Id = 1,
            Market = market,
            Outcome = "Washington Commanders",
            Book = "draftkings",
            LineTaken = line,
            KeptMoments = [.. kept.Select(s => new KeptMoment { Sequence = s })],
        }, side);

    private static OwnBet Total(string side, decimal? line) => Bet(side, Markets.Total, line);

    private static OwnBet Moneyline(string side) => Bet(side, Markets.Moneyline, null);

    /// <summary>Plays from (away, home) scores, numbered 10, 20, 30…; null for a play with no score.</summary>
    private static List<GamecastPlay> Plays(params (int Away, int Home)?[] scores)
        => [.. scores.Select((s, i) => FakeGamecastData.Play((i + 1) * 10, 1, "A play") with { AwayScore = s?.Away, HomeScore = s?.Home })];

    private static (long, string)[] Told(OwnBet[] bets, params (int, int)?[] scores)
        => [.. BetMoments.Of(bets, Plays(scores), "WSH", "PHI").Select(m => (m.Sequence, m.Words))];

    [Fact]
    public void A_spread_starts_and_stops_covering_at_the_line_taken()
    {
        Assert.Equal(
            [(20, "WSH +3 goes from covering to not covering"), (40, "WSH +3 goes from not covering to covering")],
            Told([Bet()], (0, 0), (7, 0), (7, 3), (7, 7)));
        Assert.Equal(
            [(10, "WSH +3 goes from covering to a push"), (20, "WSH +3 goes from a push to covering")],
            Told([Bet()], (3, 0), (3, 3)));
        Assert.Equal(
            [(10, "PHI -3 goes from not covering to a push"), (20, "PHI -3 goes from a push to covering")],
            Told([Bet("away", line: -3)], (3, 0), (10, 0)));
    }

    [Theory]
    [InlineData("over")]
    [InlineData("under")]
    public void A_total_passes_its_number_the_same_for_either_side_of_it(string side)
        => Assert.Equal([(20, "The total passes 44.5")], Told([Total(side, 44.5m)], (21, 20), (28, 20), (31, 20)));

    [Fact]
    public void A_whole_number_is_reached_before_it_is_passed_and_a_correction_takes_it_back()
        => Assert.Equal(
            [(10, "The total reaches 10, a push"), (20, "The total passes 10"), (30, "The total falls back under 10")],
            Told([Total("over", 10)], (7, 3), (10, 3), (7, 0)));

    [Fact]
    public void The_lead_changes_hands_for_the_side_taken_or_is_tied()
    {
        Assert.Equal(
            [(10, "WSH takes the lead"), (20, "The game is tied"), (30, "WSH falls behind"), (40, "WSH takes the lead")],
            Told([Moneyline("home")], (0, 3), (3, 3), (10, 3), (10, 17)));
        // A play that came with no score is passed over.
        Assert.Equal([(10, "WSH takes the lead")], Told([Moneyline("home")], (0, 3), null, (0, 3)));
    }

    [Fact]
    public void Nothing_is_guessed_at_with_no_side_no_line_or_another_market()
        => Assert.Empty(Told([Bet(null), Bet(line: null), Total("over", null), Bet(market: "player_pass_yds")], (7, 0), (30, 40)));

    [Fact]
    public void What_two_bets_have_in_common_is_said_once_in_the_games_order()
        => Assert.Equal(
            [(10, "PHI takes the lead"), (20, "The total passes 6.5")],
            Told([Total("over", 6.5m), Total("under", 6.5m), Moneyline("away")], (3, 0), (7, 0)));

    [Fact]
    public void A_bet_is_named_by_its_team_or_its_side_of_the_number()
    {
        Assert.Equal("WSH +3", BetMoments.NameOf(Bet(), "WSH", "PHI"));
        Assert.Equal("PHI ML", BetMoments.NameOf(Moneyline("away"), "WSH", "PHI"));
        Assert.Equal("Under 44.5", BetMoments.NameOf(Total("under", 44.5m), "WSH", "PHI"));

        var described = Bet(null);
        described.Entry.FreeTextMarket = "First score a safety";
        Assert.Equal("First score a safety", BetMoments.NameOf(described, "WSH", "PHI"));
        Assert.Null(BetMoments.StandsAt(Bet(), null, 3));
    }

    [Fact]
    public void A_moment_is_shown_on_its_own_play_else_the_next_drawn_else_the_last()
    {
        BetMoment[] moments = [new(10, "at 10"), new(20, "at 20"), new(40, "at 40")];
        var placed = BetMoments.Place(moments, [10, 30]);
        Assert.Equal([10L, 30L], placed.Keys.Order());
        Assert.Equal(["at 20", "at 40"], placed[30].Select(m => m.Words));
        Assert.Empty(BetMoments.Place(moments, []));

        Assert.Equal("at 20 · at 40", BetMoments.WordsAt(placed, 30));
        // Nothing not yet come to, and an undrawn play's own.
        Assert.Equal("at 20", BetMoments.WordsAt(placed, 30, 30));
        Assert.Equal("at 20", BetMoments.WordsAt(placed, 20));
        Assert.Null(BetMoments.WordsAt(placed, 11));
        Assert.Null(BetMoments.WordsAt(placed, null));
    }

    [Fact]
    public void The_plays_kept_say_the_bet_each_is_kept_on()
        => Assert.Equal([new BetMoment(30, "Kept on WSH +3", true)], BetMoments.KeptOf([Bet(kept: 30), Bet()], "WSH", "PHI"));
}
