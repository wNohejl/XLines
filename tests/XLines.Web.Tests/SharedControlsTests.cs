using Bunit;
using XLines.Core.Analytics;
using XLines.Core.Entities;
using XLines.Desk.Primitives;
using XLines.Web.Components.Desk;
using XLines.Web.Services;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>The selection strip and the stake row: one definition each, shared by every window that logs.</summary>
public class SharedControlsTests : DeskTestContext
{
    [Fact]
    public void The_strip_lists_every_side_and_tints_the_chosen_one()
    {
        var cut = RenderComponent<SelectionChips>(p => p
            .Add(x => x.Row, BoardRows.Row())
            .Add(x => x.Market, Markets.Spread)
            .Add(x => x.Outcome, BoardRows.Away));

        var chips = cut.FindAll(".selection-chips button");
        Assert.Equal(6, chips.Count);

        var chosen = Assert.Single(cut.FindAll(".selection-chip--on"));
        Assert.Equal("Spread · Bills +2.5", chosen.GetAttribute("aria-label"));
        Assert.Equal("+2.5", chosen.QuerySelector(".selection-chip__side")!.TextContent.Trim());
        Assert.Equal("true", chosen.GetAttribute("aria-checked"));
    }

    [Fact]
    public void Pressing_a_chip_reports_the_side()
    {
        SelectionChoice? picked = null;
        var cut = RenderComponent<SelectionChips>(p => p
            .Add(x => x.Row, BoardRows.Row())
            .Add(x => x.OnChoose, (SelectionChoice c) => picked = c));

        var over = cut.FindAll(".selection-chip").First(b => b.GetAttribute("aria-label") == "Total · Over o47.5");
        Assert.Equal("Over 47.5", over.QuerySelector(".selection-chip__side")!.TextContent.Trim());
        over.Click();

        Assert.NotNull(picked);
        Assert.Equal(Markets.Total, picked.Market);
        Assert.Equal("Over", picked.Outcome);
    }

    [Fact]
    public void A_quick_key_sets_the_stake()
    {
        decimal? stake = null;
        var cut = RenderComponent<StakeRow>(p => p
            .Add(x => x.Stake, 0m)
            .Add(x => x.StakeChanged, (decimal s) => stake = s)
            .Add(x => x.PriceAmerican, -110));

        cut.FindAll("button").First(b => b.TextContent.Trim() == OddsText.Dollars(50m)).Click();

        Assert.Equal(50m, stake);
    }

    /// <summary>
    /// The placeholder said "Stake" until a stake was typed, and then nothing did: the field is
    /// named for a screen reader, which the row label beside it in a grouped form is not bound to.
    /// </summary>
    [Fact]
    public void The_stake_field_is_named()
    {
        var cut = RenderComponent<StakeRow>(p => p.Add(x => x.Stake, 25m));

        Assert.Equal("Stake", cut.Find("input.stake-row__field").GetAttribute("aria-label"));
    }

    [Fact]
    public void The_quick_amount_matching_the_stake_shows_as_chosen()
    {
        using var dollars = new UsDollars();
        var cut = RenderComponent<StakeRow>(p => p.Add(x => x.Stake, 50m));

        var keys = cut.FindAll("button").Where(b => b.TextContent.Trim().StartsWith('$')).ToList();
        Assert.Equal(["false", "true", "false"], keys.Select(k => k.GetAttribute("aria-pressed")));
        // Plain keys: the chosen one reads by its pressed state, not by the accent tint.
        Assert.All(keys, k => Assert.Contains("desk-btn--plain", k.ClassName));

        // A typed amount that is none of them leaves all three unchosen.
        var typed = RenderComponent<StakeRow>(p => p.Add(x => x.Stake, 40m));
        Assert.All(typed.FindAll("button").Where(b => b.TextContent.Trim().StartsWith('$')),
            k => Assert.Equal("false", k.GetAttribute("aria-pressed")));
    }

    [Fact]
    public void Returns_sit_beside_the_stake_once_there_is_one()
    {
        using var dollars = new UsDollars();
        var none = RenderComponent<StakeRow>(p => p.Add(x => x.Stake, 0m).Add(x => x.PriceAmerican, -110));
        Assert.Empty(none.FindAll(".stake-row__returns"));

        // To the cent, as the book pays it: $100 at -110 returns $190.91, not "$191".
        var some = RenderComponent<StakeRow>(p => p.Add(x => x.Stake, 100m).Add(x => x.PriceAmerican, -110));
        Assert.Contains("$190.91", some.Find(".stake-row__returns").TextContent);
        Assert.Contains("$90.91 profit", some.Find(".stake-row__returns").TextContent);

        var whole = RenderComponent<StakeRow>(p => p.Add(x => x.Stake, 100m).Add(x => x.PriceAmerican, 150));
        Assert.Contains("$250", whole.Find(".stake-row__returns").TextContent);
        Assert.DoesNotContain("$250.00", whole.Find(".stake-row__returns").TextContent);
    }

    [Fact]
    public void The_stake_field_is_immediate_numeric_and_named()
    {
        var cut = RenderComponent<StakeRow>(p => p.Add(x => x.Stake, 0m));
        var input = cut.Find("input[placeholder='Stake']");

        Assert.Equal("number", input.GetAttribute("type"));
        Assert.Equal("5", input.GetAttribute("step"));
    }

    /// <summary>
    /// What is wrong with the stake sits under the stake, and the field points at it, as every
    /// other field's error does (DeskField). The row draws it, so no host hangs its own after it.
    /// </summary>
    [Fact]
    public void The_stake_row_says_what_is_wrong_under_its_field()
    {
        var clean = RenderComponent<StakeRow>(p => p.Add(x => x.Stake, 0m));
        Assert.Empty(clean.FindAll(".field-err"));
        Assert.Null(clean.Find("input[placeholder='Stake']").GetAttribute("aria-describedby"));

        var cut = RenderComponent<StakeRow>(p => p
            .Add(x => x.Stake, 0m)
            .Add(x => x.Error, "Enter a stake above zero."));

        var error = cut.Find(".field-err");
        Assert.Equal("Enter a stake above zero.", error.TextContent.Trim());
        Assert.Equal("alert", error.GetAttribute("role"));

        var input = cut.Find("input[placeholder='Stake']");
        Assert.Equal(error.GetAttribute("id"), input.GetAttribute("aria-describedby"));
        Assert.Equal("true", input.GetAttribute("aria-invalid"));
    }

    /// <summary>
    /// A confirm names what it does — "Delete run", "Discard" — never "OK" (HIG alerts). The
    /// label is required and comes second, so a call site cannot leave it to a default.
    /// </summary>
    [Fact]
    public void Every_confirm_names_its_consequence()
    {
        var parameters = typeof(IDeskAlerts).GetMethod(nameof(IDeskAlerts.ConfirmAsync))!.GetParameters();

        Assert.Equal(["heading", "confirmLabel", "message", "cancelLabel", "destructive"], parameters.Select(p => p.Name));
        Assert.False(parameters[1].HasDefaultValue);

        var sources = Directory.EnumerateFiles(Path.Combine(Repo.Root(), "src"), "*.razor", SearchOption.AllDirectories)
            .Select(File.ReadAllText);
        Assert.DoesNotContain(sources, s => s.Contains("confirmLabel: \"OK\""));
    }

    [Theory]
    [InlineData("Boston Red Sox", "ML · Red Sox")]
    [InlineData("Chicago White Sox", "ML · White Sox")]
    [InlineData("Khalil Rountree Jr.", "ML · Rountree Jr.")]
    [InlineData("Kansas City Chiefs", "ML · Chiefs")]
    public void A_side_is_named_as_the_board_names_it(string outcome, string said)
        => Assert.Equal(said, SelectionText.Of(Markets.Moneyline, outcome, null));

    [Fact]
    public void A_door_lands_on_its_side_and_its_book()
    {
        var row = BoardRows.Row();

        // A door that names no side lands on none: the operator chooses the bet.
        Assert.Null(SelectionChoice.Land(row, null, null, null));

        Assert.Equal(-105, SelectionChoice.Land(row, Markets.Spread, BoardRows.Away, null)!.PriceAmerican);
        Assert.Equal(-135, SelectionChoice.Land(row, Markets.Moneyline, BoardRows.Home, "fanduel")!.PriceAmerican);
        // A book that does not quote the side falls back to the best, not to nothing.
        Assert.Equal(-128, SelectionChoice.Land(row, Markets.Moneyline, BoardRows.Home, "caesars")!.PriceAmerican);
    }
}
