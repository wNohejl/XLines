using Bunit;
using Microsoft.Extensions.DependencyInjection;
using XLines.Core.Entities;
using XLines.Desk.Windowing;
using XLines.Web.Components.Panels;
using XLines.Web.Services;
using XLines.Web.Tests.Support;
using XLines.Web.Windowing;

namespace XLines.Web.Tests;

/// <summary>
/// A bet half made in the Place wager window outlives a reload: the window leaves it with the
/// desk as a draft, the desk's layout carries it, and the window built from that layout is where
/// the operator was. A window nobody has touched keeps nothing, and neither does a bet once logged.
/// </summary>
public class WagerDraftTests : WagerTestContext
{
    public WagerDraftTests() => Services.AddSingleton<XLines.Desk.IWindowCatalog, AppWindowCatalog>();

    private WindowManager Manager => Services.GetRequiredService<WindowManager>();

    private static Dictionary<string, object> Door(bool side = true)
        => side
            ? new() { ["GameId"] = BoardRows.GameId, ["Market"] = Markets.Moneyline, ["Outcome"] = BoardRows.Home }
            : new() { ["GameId"] = BoardRows.GameId };

    private WindowInstance OpenWindow(Dictionary<string, object>? door = null)
        => Manager.Open(WindowCatalog.Find(WindowCatalog.Wager)!, door ?? Door());

    private IRenderedComponent<BoardWager> Render(WindowInstance window)
        => RenderComponent<BoardWager>(p =>
        {
            p.AddCascadingValue("WindowId", window.Id);
            foreach (var (key, value) in window.Parameters)
                p.TryAdd(key, value);
        });

    /// <summary>The page reloaded: the desk written down, read back, and its one window built again.</summary>
    private (WindowInstance Window, IRenderedComponent<BoardWager> Cut) Reload()
    {
        var layout = DeskLayout.Parse(Manager.Capture().Serialise())!;
        DisposeComponents();
        Manager.CloseAll();
        Manager.Restore(layout);

        var window = Manager.Windows.Single();
        return (window, Render(window));
    }

    private static void Stake(IRenderedFragment cut, string amount)
        => cut.Find("input[aria-label*='take' i], .stake input").Input(amount);

    [Fact]
    public void A_window_nobody_has_touched_keeps_nothing()
    {
        var window = OpenWindow();
        Render(window);

        Assert.Null(window.Draft);
    }

    [Fact]
    public void The_stake_comes_back_after_a_reload_and_the_door_is_unchanged()
    {
        var window = OpenWindow();
        Stake(Render(window), "55");

        Assert.NotNull(window.Draft);
        // The window is still the one that game and side open: asking again finds it.
        Assert.Same(window, OpenWindow());

        var (_, again) = Reload();

        Assert.Equal(55m, WagerDraft.Read(Manager.Windows.Single().Draft)!.Stake);
        Assert.Contains("Log $55", again.Markup);
    }

    [Fact]
    public void A_logged_bet_does_not_come_back()
    {
        var window = OpenWindow(new() { ["GameId"] = BoardRows.GameId, ["Market"] = Markets.Moneyline, ["Outcome"] = BoardRows.Home, ["Stake"] = "55" });
        var cut = Render(window);

        cut.FindAll("button").Single(b => b.TextContent.Trim().StartsWith("Log $55")).Click();
        Assert.Single(Data.Straights);

        var (_, again) = Reload();

        Assert.DoesNotContain("$55", again.Markup);
        Assert.Equal(0m, WagerDraft.Read(Manager.Windows.Single().Draft)!.Stake);
    }

    [Fact]
    public void A_price_typed_over_a_close_by_the_window_is_not_kept_as_the_operators()
    {
        Data.Row = BoardRows.Row(closing: true, startsAt: DateTimeOffset.UtcNow.AddDays(-2));
        var window = OpenWindow();
        Stake(Render(window), "20");

        var draft = WagerDraft.Read(window.Draft)!;
        Assert.False(draft.Manual);
        Assert.Null(draft.Price);

        // Typed again from the close, and said again.
        Assert.Contains("starts from its closing line", Reload().Cut.Markup);
    }

    [Fact]
    public void A_bet_banked_before_the_reload_is_still_the_card_on_the_slip()
    {
        var window = OpenWindow();
        var cut = Render(window);
        Stake(cut, "25");
        cut.FindAll("button").Single(b => b.TextContent.Trim().StartsWith("Add to slip")).Click();
        var card = Slip.Items.Single();

        var (_, again) = Reload();
        Assert.Contains("On the slip", again.Markup);

        again.FindAll("button").Single(b => b.TextContent.Trim().StartsWith("Log $25")).Click();

        Assert.Single(Data.Straights);
        Assert.DoesNotContain(Slip.Items, i => i.Id == card.Id);
    }

    [Fact]
    public void A_game_that_could_not_be_read_does_not_cost_the_draft()
    {
        var window = OpenWindow();
        Stake(Render(window), "55");
        Data.Row = null;

        var (restored, _) = Reload();

        Assert.Equal(55m, WagerDraft.Read(restored.Draft)!.Stake);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a draft")]
    [InlineData("[1]")]
    public void Text_that_is_not_a_draft_reads_as_none(string? text) => Assert.Null(WagerDraft.Read(text));
}
