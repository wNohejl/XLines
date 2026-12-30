using Bunit;
using XLines.Core.Entities;
using XLines.Web.Components.Desk;
using XLines.Web.Services;
using XLines.Web.Tests.Support;

namespace XLines.Web.Tests;

/// <summary>
/// The slip outlives a reload: written to the tab's storage on every change, put back onto an
/// empty slip, and gone from storage once it is logged, so nothing can be logged from it twice.
/// </summary>
public class SlipKeeperTests : WagerTestContext
{
    private static SlipItem Item(decimal stake = 50m, bool leg = false)
        => BoardRowsItem() with { Stake = stake, AsLeg = leg };

    private static SlipItem BoardRowsItem()
        => WagerOffer.Best(Markets.Moneyline, BoardRows.Row().Moneyline.First!)
            .ToSlipItem(BoardRows.Game(), "Buffalo Bills at Kansas City Chiefs", 50m, "a note");

    private BunitJSModuleInterop Storage(string? kept)
    {
        var module = JSInterop.SetupModule(SlipKeeper.Module);
        module.Setup<string?>("load", SlipKeeper.Key).SetResult(kept);
        module.SetupVoid("save", _ => true).SetVoidResult();
        return module;
    }

    private static string? LastSaved(BunitJSModuleInterop module) => (string?)module.Invocations["save"][^1].Arguments[1];

    [Fact]
    public void A_slip_reads_back_as_it_was_written()
    {
        var slip = new WagerSlip();
        slip.Add(Item());
        slip.AddLeg(Item());
        slip.SetMode(SlipMode.Parlay);
        slip.SetParlay(20m, 441m, "draftkings");

        var back = new WagerSlip();
        back.PutBack(SlipState.Read(SlipState.Of(slip)!.Write())!);

        Assert.Equal(slip.Items, back.Items);
        Assert.Equal((SlipMode.Parlay, 20m, 441m, "draftkings"), (back.Mode, back.ParlayStake, back.ParlayPriceQuoted, back.ParlayBook));
    }

    [Fact]
    public void A_kept_slip_is_put_back_onto_an_empty_one()
    {
        var before = new WagerSlip();
        var item = before.Add(Item());
        Storage(SlipState.Of(before)!.Write());

        RenderComponent<SlipKeeper>();

        Assert.Equal(item, Assert.Single(Slip.Items));
    }

    [Fact]
    public void A_slip_with_something_on_it_is_newer_than_the_kept_one()
    {
        var before = new WagerSlip();
        before.Add(Item());
        Storage(SlipState.Of(before)!.Write());
        var now = Slip.Add(Item(stake: 10m));

        RenderComponent<SlipKeeper>();

        Assert.Equal(now.Id, Assert.Single(Slip.Items).Id);
    }

    [Fact]
    public void Logging_the_slip_clears_what_was_kept()
    {
        var module = Storage(null);
        RenderComponent<SlipKeeper>();

        var item = Slip.Add(Item());
        Assert.NotNull(LastSaved(module));

        Slip.Logged([item.Id]);
        Assert.Null(LastSaved(module));
    }

    [Fact]
    public void A_slip_too_long_to_hand_back_is_not_kept()
    {
        var slip = new WagerSlip();
        slip.Add(Item() with { Note = new string('x', SlipState.Longest) });

        Assert.Null(SlipState.Of(slip)!.Write());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{}")]
    [InlineData("not a slip")]
    public void Text_that_is_not_a_slip_reads_as_none(string? text) => Assert.Null(SlipState.Read(text));
}
