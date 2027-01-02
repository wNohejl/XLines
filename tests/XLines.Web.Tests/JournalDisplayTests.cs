using XLines.Core.Entities;
using XLines.Desk.Primitives;
using XLines.Web.Components.Panels;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// What a Journal row says, read off the row alone (JournalDisplay): the club a selection backs,
/// the bet in words, the close a CLV was measured against and a result's
/// tag. Pure functions, so pinned here without a render.
/// </summary>
public class JournalDisplayTests
{
    private static Game Game(string sport = "nfl") => new()
    {
        Id = 21,
        Sport = new Sport { Key = sport, Name = sport.ToUpperInvariant() },
        AwayTeam = new Team { Name = "Buffalo Bills", Abbrev = "BUF" },
        HomeTeam = new Team { Name = "Kansas City Chiefs", Abbrev = "KC" },
    };

    [Theory]
    [InlineData("Buffalo Bills", "BUF")]
    [InlineData("kansas city chiefs", "KC")]
    public void A_selection_backs_the_club_it_names(string outcome, string abbrev)
    {
        var club = JournalDisplay.SelectedClub(new JournalEntry { Game = Game(), Outcome = outcome });

        Assert.Equal(abbrev, club?.Abbrev);
    }

    [Fact]
    public void A_total_a_bout_and_an_untracked_bet_back_no_club()
    {
        Assert.Null(JournalDisplay.SelectedClub(new JournalEntry { Game = Game(), Outcome = "Over" }));
        Assert.Null(JournalDisplay.SelectedClub(new JournalEntry { Game = Game("ufc"), Outcome = "Buffalo Bills" }));
        Assert.Null(JournalDisplay.SelectedClub(new JournalEntry { Outcome = "Buffalo Bills" }));
    }

    [Fact]
    public void A_bet_is_described_by_its_side_line_and_market_or_by_its_own_words()
    {
        Assert.Equal("Buffalo Bills -3 Spread",
            JournalDisplay.Describe(new JournalEntry { Outcome = "Buffalo Bills", LineTaken = -3m, Market = Markets.Spread }));
        Assert.Equal("Buffalo Bills ML",
            JournalDisplay.Describe(new JournalEntry { Outcome = "Buffalo Bills", Market = Markets.Moneyline }));
        Assert.Equal("Player X over 1.5 receiving TDs",
            JournalDisplay.Describe(new JournalEntry { Outcome = "—", Market = "other", FreeTextMarket = "Player X over 1.5 receiving TDs" }));
    }

    /// <summary>A total's number carries no sign: "over +47.5" read as a handicap.</summary>
    [Fact]
    public void A_total_reads_as_its_side_and_number()
    {
        var entry = new JournalEntry
        {
            Outcome = "over",
            Market = Markets.Total,
            Book = "draftkings",
            LineTaken = 47.50m,
            PriceTaken = -110m,
            ClosingPoints = 48.5m,
            ClosingPrice = -115,
            ClosingBook = "draftkings",
        };

        Assert.Equal("Over 47.5 Total", JournalDisplay.Describe(entry));
        Assert.StartsWith("Took Over 47.5 -110; closed 48.5 -115", JournalDisplay.ClvTitle(entry));
    }

    [Fact]
    public void A_clv_level_with_the_close_takes_no_sign_and_no_colour()
    {
        var level = new XLines.Core.Analytics.ClvResult(-110m, -110);
        Assert.Equal("0.0%", JournalDisplay.ClvText(level));
        Assert.Null(JournalDisplay.ClvClass(level));

        var beaten = new XLines.Core.Analytics.ClvResult(-110m, -125);
        Assert.Equal("up", JournalDisplay.ClvClass(beaten));
        Assert.StartsWith("+", JournalDisplay.ClvText(beaten));
    }

    [Fact]
    public void The_clv_title_names_the_close_and_the_book_it_came_from()
    {
        var entry = new JournalEntry
        {
            Outcome = "Buffalo Bills",
            Market = Markets.Spread,
            Book = "draftkings",
            LineTaken = -1.5m,
            PriceTaken = -110m,
            ClosingPoints = -2.5m,
            ClosingPrice = -120,
            ClosingBook = "fanduel",
        };

        Assert.StartsWith("Took -1.5 -110; closed -2.5 -120 at FanDuel (no close for DraftKings)", JournalDisplay.ClvTitle(entry));
    }

    [Fact]
    public void The_clv_title_does_not_name_the_book_when_it_closed_there()
    {
        var entry = new JournalEntry
        {
            Outcome = "Buffalo Bills",
            Market = Markets.Moneyline,
            Book = "draftkings",
            PriceTaken = 150m,
            ClosingPrice = 140,
            ClosingBook = "DraftKings",
        };

        Assert.StartsWith("Took +150; closed +140", JournalDisplay.ClvTitle(entry));
        Assert.DoesNotContain(" at ", JournalDisplay.ClvTitle(entry).Split('.')[0]);
    }

    [Theory]
    [InlineData(EntryResult.Win, DeskState.Positive)]
    [InlineData(EntryResult.Loss, DeskState.Negative)]
    [InlineData(EntryResult.Push, DeskState.Info)]
    [InlineData(EntryResult.Void, DeskState.Neutral)]
    [InlineData(EntryResult.Pending, DeskState.Warning)]
    public void Each_result_has_its_tag_state(EntryResult result, DeskState state)
        => Assert.Equal(state, JournalDisplay.ResultState(result));

    [Fact]
    public void A_parlay_with_a_leg_still_pending_is_not_stuck()
    {
        var parlay = new Parlay
        {
            Legs =
            [
                new JournalEntry { Id = 1, Result = EntryResult.Win },
                new JournalEntry { Id = 2, Result = EntryResult.Pending },
            ]
        };

        Assert.Null(JournalDisplay.Stuck(parlay));
    }

    // ---- the ledger's totals ----

    [Fact]
    public void A_ledger_says_its_count_stake_settled_net_and_pending()
    {
        var rows = new List<(decimal Stake, decimal Net, bool Settled)>
        {
            (50m, 45.45m, true),
            (50m, -50m, true),
            (100m, 88.75m, true),
            (25m, 0m, false),
        };

        Assert.Equal("4 bets · $225 staked · 3 settled, net +$84.20 · 1 pending", JournalDisplay.Ledger(rows, capped: false));
    }

    [Fact]
    public void A_ledger_of_one_says_bet_and_leaves_out_an_empty_clause()
    {
        Assert.Equal("1 bet · $50 staked · 1 pending",
            JournalDisplay.Ledger([(50m, 0m, false)], capped: false));
        Assert.Equal("1 bet · $50 staked · 1 settled, net −$50",
            JournalDisplay.Ledger([(50m, -50m, true)], capped: false));
    }

    [Fact]
    public void A_parlays_ledger_counts_parlays()
    {
        Assert.Equal("2 parlays · $35 staked · 2 pending",
            JournalDisplay.Ledger([(25m, 0m, false), (10m, 0m, false)], capped: false, "parlay"));
        Assert.Equal("1 parlay · $25 staked · 1 settled, net +$300",
            JournalDisplay.Ledger([(25m, 300m, true)], capped: false, "parlay"));
    }

    /// <summary>A full page has more behind Show more: it says it is the latest page, not the ledger.</summary>
    [Fact]
    public void A_capped_ledger_says_it_is_the_latest_page()
        => Assert.Equal("The latest 2: 2 bets · $100 staked · 2 settled, net $0",
            JournalDisplay.Ledger([(50m, 50m, true), (50m, -50m, true)], capped: true));

    // ---- the placement under a close ----

    // 23:40 UTC on Sep 23 is 19:40 in New York, the desk's zone (DisplayTime).
    private static readonly DateTimeOffset Close = new(2026, 9, 23, 23, 40, 0, TimeSpan.Zero);

    [Fact]
    public void A_bet_placed_on_the_day_it_closes_says_the_time()
    {
        using var _ = new UsDollars();

        Assert.Equal("placed 10:05", JournalDisplay.Placed(new DateTimeOffset(2026, 9, 23, 14, 5, 0, TimeSpan.Zero), Close));
    }

    /// <summary>The day is the desk's, not UTC's: 02:00 UTC on the 24th is the evening of the 23rd in New York.</summary>
    [Fact]
    public void The_day_is_read_in_the_desks_zone()
    {
        using var _ = new UsDollars();

        Assert.Equal("placed 22:00", JournalDisplay.Placed(new DateTimeOffset(2026, 9, 24, 2, 0, 0, TimeSpan.Zero), Close));
    }

    [Fact]
    public void A_bet_placed_on_an_earlier_day_says_the_day()
    {
        using var _ = new UsDollars();

        Assert.Equal("placed Sep 21", JournalDisplay.Placed(new DateTimeOffset(2026, 9, 21, 15, 0, 0, TimeSpan.Zero), Close));
    }

    // ---- a result said back ----

    [Theory]
    [InlineData(EntryResult.Win, "Buffalo Bills ML settled as a win.")]
    [InlineData(EntryResult.Loss, "Buffalo Bills ML settled as a loss.")]
    [InlineData(EntryResult.Push, "Buffalo Bills ML settled as a push.")]
    [InlineData(EntryResult.Void, "Buffalo Bills ML settled as void.")]
    [InlineData(EntryResult.Pending, "Buffalo Bills ML back to pending.")]
    public void A_result_is_said_back_with_the_bet(EntryResult result, string said)
        => Assert.Equal(said, JournalDisplay.Settled("Buffalo Bills ML", result));
}
